using System;
using System.Linq;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using RoadLab;
using Lab=RoadLab.Tuning;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    // A district is a group of contiguous catchments. Each connected spine
    // and its branches form one phase. Planned exits are soft reservations
    // and never convey title or reserve room for a later widening.
    sealed class RuralDistrict
    {
        internal int Id,Start;
        internal double Mix,Acres;
        internal string Layout;
        internal Paths64 Shape=new();
        internal XY[][] Display;
        internal readonly HashSet<PlanSite> Cells=new(),Opened=new();
    }
    RuralDistrict DistrictFor(PlanSite first)
    {
        if(catchments.TryGetValue(first,out var earlier))return earlier;
        double Draw(int n)=>grid.Noise(first.X,739,n);
        var result=new RuralDistrict{Id=districts.Count+1,Start=countyTurn,Mix=Draw(1),
            Layout=Draw(3)<.32?"Farm roads":Draw(3)<.65?"Branching lanes":"Country loops"};
        districts.Add(result);
        double target=Lab.D("districtAcres")*(.72+.56*Draw(2));
        var origin=FlowLand(first).Center;
        var options=new HashSet<PlanSite>{first};
        while(options.Count>0&&result.Acres<target)
        {
            var at=options.MinBy(site=>SpanLength(origin,FlowLand(site).Center)*(.65+Draw(site.X+5)));
            options.Remove(at);
            var cell=FlowLand(at);
            var land=new Paths64{Land.Path(cell.Sides.Select(e=>new FarmVertex(e.B)))};
            result.Cells.Add(at);
            catchments[at]=result;
            result.Shape.AddRange(land);
            result.Acres+=Land.Acres(land);
            foreach(var side in cell.Sides)
                if(side.Length>120&&side.Other.X>=0&&!catchments.ContainsKey(side.Other)&&
                    !platted.ContainsKey(side.Other)&&!ruralVisited.Contains(side.Other)&&!arrivals.ContainsKey(side.Other))
                    options.Add(side.Other);
        }
        result.Shape=Clipper.Union(result.Shape,FillRule.NonZero);
        return result;
    }

    IEnumerable<(Border b,MapPoint goal,double score)> Exits(Tip tip)
    {
        var site=tip.Site;
        var group=DistrictFor(site);
        foreach(var edge in FlowLand(site).Sides)
        {
            var next=edge.Other;
            if(next.X<0||edge.Length<120||platted.ContainsKey(next)||ruralVisited.Contains(next)||
                countyTips.Any(t=>t.Site==next)||arrivals.ContainsKey(next))continue;
            var goal=edge.At(.35+grid.Noise(site.X,61,810+next.X)*.30);
            if(SpanLength(tip.At,goal)<280)continue;
            var dir=Axis(tip.At,goal);
            double forward=Vector2.Dot(tip.Bearing,dir);
            if(forward<=.32)continue;
            double grade=Math.Abs(map.GroundHeight(goal)-map.GroundHeight(tip.At))/SpanLength(tip.At,goal);
            double score=forward+.6*Vector2.Dot(dir,Axis(goal,FlowLand(next).Center))+.24*grid.Noise(site.X,61,321+next.X)
                +(group.Cells.Contains(next)?.39:0)-grade*5;
            yield return (edge,goal,score);
        }
    }
    void QueuePhase(Tip tip)
    {
        countyTips.Enqueue(tip);
        if(tip.Depth<2||grid.Noise(tip.Site.X,42,243)>=Lab.Fraction("ruralProtect"))return;
        var plan=Exits(tip).OrderByDescending(c=>c.score).FirstOrDefault();
        if(plan.b.Length<1)return;
        var strip=new Paths64{StripOutline(tip.At,plan.goal,22,false)};
        plannedLinks[tip.Site]=(tip.At,plan.goal,strip,Land.Bounds(strip));
    }

    // Complete an accessible loop along the side of a spine. If the far
    // approach cannot be granted, keep the independently usable branch.
    bool ReturnLane(PlanSite site,Road spine,Road spur,GrowthReview work)
    {
        if(spine.Length<530||spur.Length<175)return false;
        var junction=spine.Nearest(spur.Road.Start);
        float station=junction.Distance<spine.Length*.5?spine.Length*.83f:spine.Length*.17f;
        if(Math.Abs(station-junction.Distance)<230)return false;
        var destination=spine.At(station);
        var direction=Axis(junction.Point,spur.Road.End);
        var corner=new MapPoint(destination.Point.X+direction.x*spur.Length*.82,destination.Point.Z+direction.y*spur.Length*.82);
        if(SpanLength(corner,spur.Road.End)<180)return false;
        var outer=OpenCounty(site,spur.Road.End,corner,null,"Rural road",work);
        if(outer==null)return false;
        OfferBanks(outer);
        var join=OpenCounty(site,corner,destination.Point,null,"Rural road",work);
        if(join!=null)OfferBanks(join);
        return true;
    }

}
