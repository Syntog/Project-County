using System;
using System.Collections.Generic;
using System.Linq;
using Lab=RoadLab.Tuning;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    // The four sides of adjoining tracts use the same address and the same
    // junctions. Coordinates are derived from the seed, never the visit order.
    internal readonly record struct PlanSide(int X,int Z,bool Northbound);
    internal readonly record struct PlanSite(int X,int Z)
    {
        internal PlanSide South=>new(X,Z,false);
        internal PlanSide North=>new(X,Z+1,false);
        internal PlanSide West=>new(X,Z,true);
        internal PlanSide East=>new(X+1,Z,true);
        internal PlanSide[] Sides=>[South,North,West,East];
        internal PlanSite[] Neighbors=>[new(X,Z-1),new(X,Z+1),new(X-1,Z),new(X+1,Z)];
    }

    internal sealed class Tract
    {
        internal readonly PlanSite Site;
        internal NeighborhoodPlan District;
        internal readonly MapPoint[] Corners;
        internal readonly List<PlannedStreet> Lines=new();
        internal readonly List<Block> Blocks=new();
        internal readonly List<int> Shared=new();
        internal readonly List<int> Retired=new();
        internal readonly Dictionary<PlanSide,List<PlannedStreet>> Edges=new();
        internal readonly List<Approach> Exits=new();
        internal readonly Dictionary<PlannedStreet,int> Routes=new();
        internal readonly Dictionary<PlannedStreet,RoadRecord> SurveyRecords=new();
        internal readonly Dictionary<PlannedStreet,(FarmBounds bounds,Clipper2Lib.Paths64 strip)> SurveyStrips=new();
        internal readonly Dictionary<PlannedStreet,Passage> Passages=new();
        internal int TestBlocks,TestLots,InfillStreets;
        internal double TestCoverage;
        internal Clipper2Lib.Paths64 Excluded=new();
        internal readonly HashSet<Holding> Refusals=new();
        internal readonly Dictionary<PlannedStreet,List<Grant>> Grants=new();
        internal readonly Dictionary<int,int> Reused=new();
        internal int Framework,Opened,Released,FirstHome,LastSale,Vacant,Pending;
        internal int Id=>District.id;
        internal string Pattern,Hold;
        internal int Count=>Lines.Count+Shared.Count;
        internal bool Ready=>Released>0;
        internal int RoadsLeft=>Lines.Count-Opened;
        internal int Yield;
        internal Tract(PlanSite site,MapPoint[] corners,int id,int review,MapPoint? center=null)
        {
            Site=site;
            Corners=corners;
            District=new NeighborhoodPlan{id=id,formed=review,designed=review,
                boundary=[new FarmRing{points=corners.Select(p=>new FarmVertex(p)).ToArray()}],
                focus=new FarmVertex(center??BetweenPoints(corners[0],corners[2],.5)),
                origin="Neighborhood plan",status="Roads first",lotAcres=Lab.F("planLots")};
            District.acres=Math.Round(GrossArea(corners),6);
            District.targetAcres=Lab.I("planAcres");
            District.minimumLot=District.maximumLot=District.lotAcres;
            District.depthRatio=1.6f;
        }
        internal MapPoint At(double u,double v)=>BetweenPoints(
            BetweenPoints(Corners[0],Corners[1],u),BetweenPoints(Corners[3],Corners[2],u),v);
    }

    void ReconsiderSites(int turn)
    {
        if(refusedSites.Count==0||turn%10!=0)return;
        foreach(var (site,refusal) in refusedSites.ToArray())
        {
            if(turn<refusal.due)continue;
            var owners=refusal.owners;
            if(!owners.Any(h=>h.WillSell(Pressure(h),countyTurn)||h.RoadConsent(Pressure(h),countyTurn)))
            {
                refusedSites[site]=(turn+Lab.I("offerDelay"),owners);
                continue;
            }
            refusedSites.Remove(site);
            deferredSites.Remove(site);
            frontier.Add(site);
        }
    }
    static MapPoint BetweenPoints(MapPoint a,MapPoint b,double t)=>
        new(a.X+(b.X-a.X)*t,a.Z+(b.Z-a.Z)*t);
    static double SpanLength(MapPoint a,MapPoint b)=>Math.Sqrt(DistanceSquared(a,b));
    static double GrossArea(MapPoint[] points)
    {
        // Work relative to an actual vertex, even at large world coordinates.
        var o=points[0];
        double twice=0;
        for(int i=1;i+1<points.Length;i++)
        {
            var a=points[i];var b=points[i+1];
            twice+=(a.X-o.X)*(b.Z-o.Z)-(a.Z-o.Z)*(b.X-o.X);
        }
        return Math.Abs(twice)*.5/4046.8564224;
    }

    sealed class PlanGrid
    {
        readonly int seed;
        readonly MapPoint origin;
        readonly double dx,dz,width,depth,jitter,shift;
        internal readonly double HalfAccess;
        // The survey stays fixed even if the founding connection changes.
        internal readonly RoadRecord Anchor;
        internal Road Access;
        internal PlanGrid(int seed,Road access)
        {
            this.seed=seed;
            Access=access;
            Anchor=access.Road;
            var a=access.Road.Start;var b=access.Road.End;
            origin=Middle(a,b);
            HalfAccess=SpanLength(a,b)*.5;
            dx=(b.X-a.X)/(2*HalfAccess);dz=(b.Z-a.Z)/(2*HalfAccess);
            double acres=Lab.I("planAcres");
            double side=Math.Sqrt(acres*4046.8564224);
            width=side*(1.03+.17*Noise(0,0,42));
            depth=side*side/width;
            // A bilinear cell's signed area depends on its two diagonals.
            // Offsetting each normalized corner by j changes area by at most
            // 4j + 4j². Pull the variance inward at the 100/500-acre limits.
            jitter=Lab.Fraction("planVariation")*Math.Min(.16,Math.Min(1-100/acres,500/acres-1)/4.8);
            // When the user moves the jobs far apart the access can span
            // several tracts. Keep seams off both end caps and both job lots.
            for(int k=0;k<=48;k++)
            {
                shift=(k%2==0?1:-1)*((k+1)/2)/60d;
                if(Clear(HalfAccess,42)&&Clear(-HalfAccess,42)&&
                    Clear(HalfAccess-110,65)&&Clear(110-HalfAccess,65))break;
            }
            bool Clear(double x,double margin)=>
                Math.Abs(Math.IEEERemainder(x/width+.5-shift,1))*width>=margin;
        }

        internal double Noise(int x,int z,int salt)
        {
            uint h=unchecked((uint)seed^((uint)x*0x9e3779b9u)^((uint)z*0x85ebca6bu)^((uint)salt*0xc2b2ae35u));
            h=unchecked((h^(h>>16))*0x7feb352du);
            h=unchecked((h^(h>>15))*0x846ca68bu);
            return (h^(h>>16))/4294967296d;
        }

        internal MapPoint Corner(int x,int z)
        {
            double u=(x-.5+shift+(z==0?0:jitter*(2*Noise(x,z,17)-1)))*width;
            double v=(z+(z==0?0:jitter*(2*Noise(x,z,31)-1)))*depth;
            return new MapPoint(origin.X+u*dx-v*dz,origin.Z+u*dz+v*dx);
        }
        internal double Station(MapPoint p)=>(p.X-origin.X)*dx+(p.Z-origin.Z)*dz;
        internal MapPoint FromStation(double x,double z)=>new(origin.X+x*dx-z*dz,origin.Z+x*dz+z*dx);
        internal IEnumerable<PlanSite> OtherStarts()
        {
            // Both sides of every segment of a long employment road are
            // legitimate starts. Try them only if the preferred site failed.
            int low=(int)Math.Floor(-HalfAccess/width+.5-shift);
            int high=(int)Math.Floor(HalfAccess/width+.5-shift);
            for(int i=low;i<=high;i++)
            {
                if(i!=0)yield return new(i,0);
                yield return new(i,-1);
            }
        }
        internal MapPoint[] Corners(PlanSite q)=>
            [Corner(q.X,q.Z),Corner(q.X+1,q.Z),Corner(q.X+1,q.Z+1),Corner(q.X,q.Z+1)];
        internal (MapPoint a,MapPoint b) Ends(PlanSide s)=>
            (Corner(s.X,s.Z),Corner(s.X+(s.Northbound?0:1),s.Z+(s.Northbound?1:0)));
        internal RoadType Role(PlanSide s)
        {
            if(!s.Northbound&&s.Z==0)return RoadType.Collector;
            int index=s.Northbound?s.X:s.Z;
            double pitch=s.Northbound?width:depth;
            double miles=.42*Lab.D("arterialCore")+.58*Lab.D("arterialEdge");
            int interval=Math.Max(1,(int)Math.Round(1609.344*miles/pitch));
            return (index+(s.Northbound?0:1))%interval==0?RoadType.Arterial:RoadType.Collector;
        }
    }

    // Keep a compact, connected frontier. When several sites are viable,
    // charge only for new perimeter work and reward sharing built streets.
    // A shared road has one owner and must exist before a neighbor can use it.
    Tract ChooseTract(GrowthReview work,int turn,Func<MapPoint,bool> wet)
    {
        var t=work.Town;
        grid??=new PlanGrid(RoadSeed,map.Roads.Roads[t.roads[0]]);
        var batch=new Lab.Batch(turn,"Neighborhood location");
        var shortlist=new List<(Tract q,double cost)>();
        if(Lab.FlowPlans)ShortlistFlow(work,turn,batch,shortlist);
        else foreach(var site in frontier.OrderBy(x=>x.Z).ThenBy(x=>x.X))
        {
            if(deferredSites.Contains(site)||platted.ContainsKey(site))continue;
            bool waiting=false;
            int ties=0;
            double newLength=0;
            foreach(var side in site.Sides)
            {
                if(planEdges.TryGetValue(side,out var owner))
                {
                    if(owner.Opened<owner.Framework){waiting=true;break;}
                    ties++;
                }
                else {var (a,b)=grid.Ends(side);newLength+=SpanLength(a,b);}
            }
            if(waiting)continue;
            var q=new Tract(site,grid.Corners(site),tracts.Count+1,turn);
            var center=q.District.focus.Point;
            var trace=new Lab.Breakdown(batch);
            double nearest=JobDistance(t,center);
            double cost=trace.Term("location",SpanLength(center,t.Center)*Lab.D("centerCost"))+
                trace.Term("new main roads",newLength*Lab.D("lengthCost")*.25)+
                trace.Term("job access",-900*Lab.D("jobPull")/(1+nearest/700))+
                trace.Term("connections",-ties*Lab.D("link"))+
                trace.Term("tie break",grid.Noise(site.X,site.Z,91)*16);
            var (start,end)=grid.Ends(site.West);
            trace.Record(start,end,grid.Role(site.West),cost);
            shortlist.Add((q,cost));
        }
        foreach(var (candidate,_) in shortlist.OrderBy(c=>c.cost).Take(2))
        {
            var q=candidate;
            if(Lab.County)OfferNeighborhood(q);
            var survey=new PlanSurvey(this,q,work,wet);
            bool approved=survey.Draw();
            while(survey.Retiring.Count>0)
            {
                // Restore every unneeded deletion and redraw with those
                // junctions in place. Each retry strictly shrinks the set.
                var conflicts=approved?survey.Conflicts():new HashSet<int>();
                if(conflicts.Count==survey.Retiring.Count)break;
                q=new Tract(q.Site,q.Corners,q.Id,turn,q.District.focus.Point){Excluded=q.Excluded};
                survey=new PlanSurvey(this,q,work,wet,conflicts);
                approved=survey.Draw();
            }
            if(!approved)
            {
                if(ExistingBlocks(t,q,turn) is { } existing)return RegisterTract(t,existing);
                lastSiteFailure=survey.Problem??"No feasible road layout";
                if(Lab.County)
                {
                    var refused=q.Refusals.Where(h=>h.Claimed(countyTurn)&&h.Personality!=0&&
                        !h.WillSell(Pressure(h),countyTurn)&&!h.RoadConsent(Pressure(h),countyTurn)).ToArray();
                    if(refused.Length>0)refusedSites[q.Site]=(turn+Lab.I("offerDelay"),refused);
                }
                deferredSites.Add(q.Site);
                frontier.Remove(q.Site);
                if(!Lab.FlowPlans&&tracts.Count==0&&q.Site==new PlanSite(0,0))
                    foreach(var other in grid.OtherStarts())frontier.Add(other);
                continue;
            }
            // Occupied frontage and through routes remain live. Make those
            // connections part of the release check for the new neighborhood.
            foreach(var r in survey.Retained)
                if(!q.Shared.Contains(r.Road.id))q.Shared.Add(r.Road.id);
            if(survey.Retiring.Count>0)
            {
                RetireForDevelopment(q,survey.Retiring);
                q.Retired.AddRange(survey.Retiring.Select(p=>p.Road.id));
            }
            return RegisterTract(t,q);
        }
        return null;
    }

    // A town center can already contain a complete street grid. When that
    // grid prevents a new collector, offer the enclosed blocks themselves
    // before looking for a distant approach. They still need a connected
    // release, landowner agreement and the standard lot and driveway survey.
    Tract ExistingBlocks(Town t,Tract candidate,int turn)
    {
        if(!Lab.FlowPlans||candidate.Site!=default||tracts.Count!=0)return null;
        var faces=Blocks.Select(b=>b.Face).Where(f=>f.Area>=.2&&
            f.Edges.Any(e=>e.Street==grid.Access)&&f.Edges.All(e=>map.Roads.SameNetwork(grid.Access,e.Street))&&
            f.Box.Width<=400&&f.Box.Height<=400&&DistanceSquared(f.Box.Center,t.Center)<=400*400).ToArray();
        if(faces.Length==0)return null;
        double left=faces.Min(f=>f.Box.Left),right=faces.Max(f=>f.Box.Right);
        double bottom=faces.Min(f=>f.Box.Bottom),top=faces.Max(f=>f.Box.Top);
        MapPoint[] corners=[new(left,bottom),new(right,bottom),new(right,top),new(left,top)];
        if(!corners.All(candidate.District.Contains))return null;
        var q=new Tract(candidate.Site,corners,candidate.Id,turn)
        {
            Excluded=candidate.Excluded,Pattern="Existing connected blocks",
            Yield=Math.Max(1,(int)(faces.Sum(f=>f.Area)/Lab.D("planLots")))
        };
        if(!AvailableDistrict(t,q))return null;
        q.Shared.AddRange(faces.SelectMany(f=>f.Edges).Select(e=>e.Street.Road.id).Distinct());
        return q;
    }

    Tract RegisterTract(Town t,Tract q)
    {
        var d=q.District;
        d.streets=q.Lines.ToArray();
        d.origin=q.Pattern;
        t.Development.districts.Add(d);
        t.Development.nextDistrict=d.id+1;
        tracts.Add(q);
        platted.Add(q.Site,q);
        frontier.Remove(q.Site);
        if(Lab.County){Adopt(q);AcquireNeighborhood(q);ReleaseSurplus(q);}
        if(Lab.FlowPlans)RegisterFlow(q);
        else
        {
            foreach(var side in q.Site.Sides)planEdges.TryAdd(side,q);
            foreach(var neighbor in q.Site.Neighbors)
                if(!platted.ContainsKey(neighbor)&&!deferredSites.Contains(neighbor))frontier.Add(neighbor);
        }
        // The starter road keeps its existing pavement and both driveways.
        grid.Access.CollectorRoute=true;
        t.Development.promoted=[grid.Access.Road.id];
        lastSiteFailure=null;
        return q;
    }
}
