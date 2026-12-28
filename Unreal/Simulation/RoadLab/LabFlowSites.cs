using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Lab=RoadLab.Tuning;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    // A boundary is a change of ownership, not a proposed road. A neighbor
    // inherits the endpoint, class and outbound tangent of each real approach.
    internal sealed record Approach(PlanSite To,MapPoint Point,Vector2 Heading,
        RoadType Type,int Route,PlannedStreet Line);
    readonly record struct Border(PlanSite Other,MapPoint A,MapPoint B)
    {
        internal double Length=>SpanLength(A,B);
        internal MapPoint At(double u)=>BetweenPoints(A,B,u);
    }
    sealed record FlowSite(MapPoint Center,MapPoint[] Land,Border[] Sides);

    // A low-discrepancy spiral has roughly constant density without fixed rows
    // or axes. Nearby sample indices can be found from radius alone. Build the
    // local Voronoi polygon on demand so extending the survey never shifts an
    // earlier boundary and there is no outer ring or preallocated map.
    FlowSite FlowLand(PlanSite site)
    {
        if(flowSites.TryGetValue(site,out var saved))return saved;
        double acres=Lab.I("planAcres");
        double spread=Math.Min(Lab.Fraction("planVariation"),
            2*Math.Min(1-100/acres,500/acres-1));
        double pitch=Math.Sqrt(4046.8564224*acres*(1+.18*Math.Max(0,1-2*spread)));
        double bearing=2*Math.PI*grid.Noise(0,0,741);
        double angle=Math.PI*(3-Math.Sqrt(5))*(grid.Noise(0,0,742)<.5?1:-1);
        double Radius(int n)=>n==0?0:Math.Sqrt((n+.9)/Math.PI);
        MapPoint Sample(int n)
        {
            if(n==0)return grid.FromStation(0,0);
            double r=Radius(n),a=bearing+angle*n;
            double j=spread*.36;
            return grid.FromStation(pitch*(r*Math.Cos(a)+j*(grid.Noise(n,0,743)-.5)),
                                    pitch*(r*Math.Sin(a)+j*(grid.Noise(n,0,744)-.5)));
        }
        int index=site.X;
        var center=Sample(index);
        double radius=Radius(index);
        int low=(int)(Math.PI*Math.Pow(Math.Max(0,radius-3),2));
        int high=(int)Math.Ceiling(Math.PI*Math.Pow(radius+3,2));
        // An edge is labeled by the sample across it. Keep the label on
        // the *end* vertex when clipping a polygon against another bisector.
        var poly=new List<(MapPoint p,int other)>();
        foreach(var (x,z) in new[]{(-2,-2),(2,-2),(2,2),(-2,2)})
            poly.Add((new(center.X+x*pitch,center.Z+z*pitch),-1));
        var cut=new List<(MapPoint p,int other)>();
        for(int i=low;i<=high;i++)
        {
            if(i==index)continue;
            var other=Sample(i);
            double dx=other.X-center.X,dz=other.Z-center.Z;
            if(dx*dx+dz*dz>5.3*pitch*pitch)continue;
            var mid=Middle(center,other);
            double Side(MapPoint p)=>(p.X-mid.X)*dx+(p.Z-mid.Z)*dz;
            cut.Clear();
            var prev=poly[^1].p;
            double a=Side(prev);
            foreach(var (p,owner) in poly)
            {
                double b=Side(p);
                if((a>0)!=(b>0))
                    cut.Add((BetweenPoints(prev,p,a/(a-b)),b>0?owner:i));
                if(b<=0)cut.Add((p,owner));
                prev=p;a=b;
            }
            (cut,poly)=(poly,cut);
        }
        var sides=poly.Select((v,i)=>new Border(new(v.other,0),poly[(i+poly.Count-1)%poly.Count].p,v.p)).ToArray();
        var land=poly.Select(v=>v.p).ToArray();
        double gross=GrossArea(land);
        // At a fixed acreage leave a strip of unreserved land between plats.
        // The two roads still meet at the original common survey line.
        double cap=acres*(1+.5*spread);
        if(gross>cap)
        {
            double scale=Math.Sqrt(cap/gross);
            land=land.Select(p=>BetweenPoints(center,p,scale)).ToArray();
        }
        return flowSites[site]=new FlowSite(center,land,sides);
    }

    bool FlowReady(PlanSite site)=>site.X==0||arrivals.TryGetValue(site,out var list)&&
        list.All(a=>a.Line.builtId>0&&(a.Line.project==0||tracts[a.Line.project-1].Opened>=tracts[a.Line.project-1].Framework));

    void RegisterFlow(Tract q)
    {
        foreach(var passage in q.Passages.Values)
        {
            crossings.Add(passage);
            LabReplan(passage.Box,"Connecting street reserved",passage.Strip);
        }
        foreach(var next in q.Exits)
        {
            if(platted.ContainsKey(next.To)||deferredSites.Contains(next.To))continue;
            if(!arrivals.TryGetValue(next.To,out var list))arrivals.Add(next.To,list=new());
            list.Add(next);
            frontier.Add(next.To);
        }
    }

    void ShortlistFlow(GrowthReview work,int turn,Lab.Batch batch,List<(Tract q,double cost)> shortlist)
    {
        foreach(var site in frontier.OrderBy(s=>s.X))
        {
            if(!FlowReady(site))continue;
            var place=FlowLand(site);
            var q=new Tract(site,place.Land,tracts.Count+1,turn,place.Center);
            var center=place.Center;
            var ties=arrivals.GetValueOrDefault(site);
            var start=ties?.First().Point??grid.Access.Road.Start;
            var type=ties?.First().Type??RoadType.Collector;
            double nearest=JobDistance(work.Town,center);
            double distance=ties?.Sum(a=>SpanLength(a.Point,center))??grid.HalfAccess;
            var trace=new Lab.Breakdown(batch);
            double cost=OwnershipCost(site,start,center,type,trace)+trace.Term("location",SpanLength(center,work.Town.Center)*Lab.D("centerCost"))+
                trace.Term("approaches",distance*Lab.D("lengthCost")*.25)+
                trace.Term("job access",-900*Lab.D("jobPull")/(1+nearest/700))+
                trace.Term("connections",-(ties?.Count??0)*Lab.D("link"))+
                trace.Term("tie break",grid.Noise(site.X,0,91)*16);
            trace.Record(start,center,type,cost);
            shortlist.Add((q,cost));
        }
    }
}
