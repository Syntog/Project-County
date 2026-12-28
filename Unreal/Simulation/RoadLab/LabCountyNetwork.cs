using System;
using System.Linq;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using Lab=RoadLab.Tuning;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    readonly record struct Tip(PlanSite Site,MapPoint At,Vector2 Bearing,int Depth,double SinceFork);
    readonly record struct Spine(int Id,Border Exit);

    internal void BeginCounty(Town town)
    {
        if(!Lab.County)return;
        countyTown=town;
        grid=new PlanGrid(RoadSeed,map.Roads.Roads[town.roads[0]]);
        SurveyCounty();
    }

    // Only the two ends of the access street need to be settled before
    // surveying the first neighborhood. The regular rural crews pick up
    // the queued branches on later reviews, including after a save.
    void BeginCountyAccess(GrowthReview work,List<int> built)
    {
        ruralVisited.Add(new(0,0));
        var access=grid.Access;
        foreach(int sign in new[]{-1,1})
        {
            var p=sign<0?access.Road.Start:access.Road.End;
            var dir=access.Stations[0].Direction*sign;
            PlanSite site=new(0,0);
            for(int k=0;k<32;k++)
            {
                var cell=FlowLand(site);
                var cut=cell.Sides.Select(b=>
                {
                    var z=LeftOf(dir);
                    double Side(MapPoint a)=>(a.X-p.X)*z.x+(a.Z-p.Z)*z.y;
                    double l=Side(b.A),r=Side(b.B);
                    var x=b.At(l==r?0:l/(l-r));
                    return (b,x,ok:(l>0)!=(r>0),station:grid.Station(x)*sign);
                }).Where(v=>v.ok&&v.b.Other.X>=0).OrderByDescending(v=>v.station).FirstOrDefault();
                if(!cut.ok)break;
                var next=cut.b.Other;
                if(cut.station<grid.HalfAccess-3)
                {
                    if(!ruralVisited.Add(next))break;
                    site=next;continue;
                }
                if(cut.station>grid.HalfAccess+48)
                {
                    var end=BetweenPoints(cut.x,cut.b.At(.5),.13);
                    var first=OpenCounty(site,p,end,null,"County road",work);
                    if(first==null)break;
                    starterEnds[sign]=first.Road.id;
                    built.Add(first.Road.id);
                    p=first.Road.End;dir=first.Stations[^1].Direction;
                }
                QueuePhase(new(next,p,dir,1,0));
                break;
            }
        }
    }

    // Approved alignments are fixed until the street opens. Use the
    // original footprint for both driveway and county-road checks.
    bool CrossesSurvey(Paths64 candidate)
    {
        var box=Land.Bounds(candidate);
        foreach(var q in tracts)
        foreach(var (line,record) in q.SurveyRecords)
        {
            if(!q.SurveyStrips.TryGetValue(line,out var planned))
            {
                var strip=Land.Road(new Road(record));
                q.SurveyStrips[line]=planned=(Land.Bounds(strip),strip);
            }
            if(box.Overlaps(planned.bounds)&&Intersects(candidate,planned.strip))return true;
        }
        return false;
    }

    Road OpenCounty(PlanSite site,MapPoint a,MapPoint b,MapPoint? via,string kind,GrowthReview work)
    {
        var type=kind=="Shared lane"?RoadType.NarrowLane:RoadType.RuralGravel;
        var request=PlannedStreet.Surveyed(a,b,via,type);
        if(!TryStreet(request,countyTown.Limits,plannerWater,out var path,diagnostic:work?.Report,labStage:"County survey"))return null;
        if(path.Road.startRoadId<=0||DistanceSquared(path.Road.End,b)>1||DistanceSquared(path.Road.Start,a)>1||
            !FitsJunctions(path)||!map.Roads.HasStreetRoom(path,30))return null;
        var strip=Land.Road(path);
        if(kind=="Shared lane"&&Lab.D("laneWidth")*.1524>path.LandHalfWidth)
            strip=Clipper.InflatePaths(strip,(Lab.D("laneWidth")*.1524-path.LandHalfWidth)*Land.Units,JoinType.Round,EndType.Polygon);
        if(ClaimsIn(Land.Bounds(strip)).Any(claim=>Intersects(claim.Shape,strip)))return null;
        var box=Land.Bounds(strip);
        if(tracts.Any(q=>q.District.Bounds.Overlaps(box)&&Intersects(strip,q.District.Shape)&&
            Land.Acres(Clipper.Intersect(strip,q.District.Shape,FillRule.NonZero))>.13))return null;
        if(crossings.Any(c=>c.Box.Overlaps(box)&&Intersects(strip,c.Strip)))return null;
        if(CrossesSurvey(strip))return null;
        List<Grant> permits=null;
        if(!Rights(site,path,null,false,out permits,strip))return null;
        var record=path.Road;
        record.id=map.Roads.NextId;
        if(!map.Roads.Add(record))return null;
        var opened=map.Roads.Roads[record.id];
        if(kind=="Shared lane")opened.ParcelCorridor=strip;
        countyTown.roads.Add(record.id);
        countryRoads[record.id]=new(site,kind,countyTown.Development.review);
        if(permits!=null)foreach(var permit in permits){ReserveStrip(permit);PayStrip(permit,record.id);}
        foreach(var h in InBox(box))
            if(h.Box.Overlaps(box))
            {
                h.Available=Clipper.Difference(h.Available,strip,FillRule.NonZero);
                MarkTitle(h);
                // Existing access brings a potential owner sooner. Never
                // backdate a claim when extending a road into remote land.
                if(h.Since>countyTurn)h.Since=countyTurn+(int)Math.Ceiling((h.Since-countyTurn)*.84);
            }
        return opened;
    }

    bool ExtendCounty(GrowthReview work)
    {
        if(work!=null&&(countyTips.Count==0||countyTips.Count<4&&countySpines.Count%5==0))
        {
            // A prior tip may have been absorbed by the city. Only start
            // from a finished approach on the unbuilt side of the survey.
            foreach(var site in frontier.Where(s=>!ruralVisited.Contains(s)&&FlowReady(s)&&!countyTips.Any(t=>t.Site==s)).OrderBy(s=>s.X))
            {
                var entry=arrivals.GetValueOrDefault(site)?.FirstOrDefault(a=>a.Type==RoadType.Collector&&a.Line.builtId>0);
                if(entry==null||!feederAttempts.Add(entry.Line.builtId))continue;
                QueuePhase(new(site,entry.Point,entry.Heading,2,0));
                if(countyTips.Count>=3)break;
            }
        }
        if(countyTips.Count==0&&work!=null)
        {
            // If the road ran into an unwilling owner, return to an earlier
            // junction and try a different bank once. Never retry a failed tip.
            foreach(var pair in countySpines.OrderBy(pair=>SpanLength(FlowLand(pair.Key).Center,countyTown.Center)))
            {
                if(platted.ContainsKey(pair.Key)||!feederAttempts.Add(pair.Value.Id))continue;
                var path=map.Roads.Roads[pair.Value.Id];
                var at=path.At(path.Length*.5f);
                foreach(var edge in FlowLand(pair.Key).Sides.Where(b=>b.Other.X>=0&&b.Length>120&&
                    !ruralVisited.Contains(b.Other)&&!platted.ContainsKey(b.Other)&&!arrivals.ContainsKey(b.Other))
                    .OrderBy(b=>Math.Abs(Vector2.Dot(at.Direction,Axis(at.Point,b.At(.5))))).Take(2))
                {
                    var p=edge.At(.5);
                    if(Math.Abs(Vector2.Dot(at.Direction,Axis(at.Point,p)))>.55)continue;
                    var road=OpenCounty(pair.Key,at.Point,p,null,"County road",work);
                    if(road==null)continue;
                    OfferBanks(road);
                    QueuePhase(new(edge.Other,p,road.Stations[^1].Direction,2,0));
                    return true;
                }
                break;
            }
        }
        if(countyTips.Count==0)return false;
        // Prefer shorter commutes while keeping a mix of access points.
        if(countyTips.Count>1)
        {
            var nearest=countyTips.MinBy(t=>SpanLength(t.At,countyTown.Center));
            while(countyTips.Peek()!=nearest)countyTips.Enqueue(countyTips.Dequeue());
        }
        var tip=countyTips.Dequeue();
        var siteId=tip.Site;
        plannedLinks.Remove(siteId);
        if(platted.ContainsKey(siteId)||!ruralVisited.Add(siteId))return false;
        var cell=FlowLand(siteId);
        bool Open(Border s)=>s.Other.X>=0&&s.Length>120&&!platted.ContainsKey(s.Other)&&
            !ruralVisited.Contains(s.Other)&&!countyTips.Any(t=>t.Site==s.Other)&&!arrivals.ContainsKey(s.Other);
        double Roll(int salt)=>grid.Noise(siteId.X,61,salt);
        var choices=Exits(tip).OrderByDescending(c=>c.score).ToArray();
        foreach(var (edge,end,_) in choices)
        {
            var center=Middle(tip.At,end);
            double bend=Lab.Fraction("countyBend");
            MapPoint? via=bend>0?BetweenPoints(center,cell.Center,Math.Min(.84,bend*1.6)):null;
            var path=OpenCounty(siteId,tip.At,end,via,"County road",work);
            if(path==null)continue;
            var district=DistrictFor(siteId);
            district.Opened.Add(siteId);
            countySpines.Add(siteId,new(path.Road.id,edge));
            double dist=tip.SinceFork+path.Length;
            bool fork=dist>1609.344*Lab.D("countySpacing")*(.68+.64*Roll(61));
            double branches=Lab.Fraction("ruralCluster")*(district.Layout=="Farm roads"?.45:1.7);
            if(fork||tip.Depth>1&&Roll(62)<branches)
            {
                var at=path.At(path.Length*(float)(.32+.36*Roll(65)));
                var options=cell.Sides.Where(b=>b.Other!=edge.Other&&Open(b))
                    .Select(b=>(b,pos:b.At(.5))).Where(x=>SpanLength(at.Point,x.pos)>215)
                    .OrderBy(x=>Math.Abs(Vector2.Dot(at.Direction,Axis(at.Point,x.pos))));
                foreach(var (branch,p) in options.Take(2))
                {
                    if(Math.Abs(Vector2.Dot(at.Direction,Axis(at.Point,p)))>.55)continue;
                    bool shared=!fork&&Roll(66)<Lab.Fraction("sharedLane");
                    var stop=fork?p:BetweenPoints(at.Point,p,shared?.54:.75);
                    var spur=OpenCounty(siteId,at.Point,stop,null,fork?"County road":shared?"Shared lane":"Rural road",work);
                    if(spur==null)continue;
                    if(fork)
                    {
                        QueuePhase(new(branch.Other,stop,spur.Stations[^1].Direction,tip.Depth+1,0));
                        dist=0;
                    }
                    else if((shared||district.Layout!="Country loops"||!ReturnLane(siteId,path,spur,work))&&
                        Roll(67)<Lab.Fraction("ruralProtect"))
                    {
                        var land=new Paths64{StripOutline(stop,p,22,false)};
                        reserves.Add((stop,p,land,Land.Bounds(land)));
                    }
                    if(tip.Depth>=2)OfferBanks(spur);
                    break;
                }
            }
            QueuePhase(new(edge.Other,end,path.Stations[^1].Direction,tip.Depth+1,dist));
            if(tip.Depth>=2)OfferBanks(path);
            return true;
        }
        return false;
    }

    // A refusal near the employers must not strand an otherwise viable
    // county. Try an existing access road farther out. Promote its continuous
    // approach only after a complete new neighborhood has been approved.
    bool FindAlternative()
    {
        foreach(var pair in countySpines)
        {
            var site=pair.Key;
            if(platted.ContainsKey(site)||deferredSites.Contains(site)||arrivals.ContainsKey(site)||
                !countyAlternatives.Add(site))continue;
            var spine=map.Roads.Roads[pair.Value.Id];
            if(!map.Roads.Roads.TryGetValue(spine.Road.startRoadId,out var parent))continue;
            if(parent.Road.id!=grid.Access.Road.id&&!countryRoads.ContainsKey(parent.Road.id)&&
                !parent.CollectorRoute&&parent.Road.type is not (RoadType.Collector or RoadType.Arterial))continue;
            var link=LineBetween(parent.Road.Start,parent.Road.End,RoadType.Collector,"County approach",parent.Road.id);
            arrivals[site]=[new(site,spine.Road.Start,spine.Stations[0].Direction,RoadType.Collector,10000000+spine.Road.id,link)];
            frontier.Add(site);
            return true;
        }
        return FindRoadApproach();
    }

    // Beyond the lab's isolated starter street, a player or the region may
    // already have built a way around a refusal. Use the nearest connected
    // public approach to an adjacent cell. The normal survey still has to
    // secure the land, fit the junction and connect every street.
    bool FindRoadApproach()
    {
        var roads=map.Roads;
        if(!Lab.FlowPlans||planner.LastApproachSearch==roads.Revision)return false;
        var own=countyTown.roads.ToHashSet();
        var sites=tracts.Select(q=>q.Site).Prepend(new PlanSite(0,0))
            .SelectMany(site=>FlowLand(site).Sides.Select(edge=>edge.Other))
            .Where(s=>s.X>0&&!platted.ContainsKey(s)&&!deferredSites.Contains(s)&&
                (!arrivals.TryGetValue(s,out var links)||links.Count==0))
            .Distinct().OrderBy(s=>DistanceSquared(FlowLand(s).Center,countyTown.Center)).ThenBy(s=>s.X);
        foreach(var site in sites)
        {
            var cell=FlowLand(site);
            double radius=cell.Land.Max(p=>SpanLength(p,cell.Center));
            var options=roads.PathsNear(cell.Center,radius)
                .Where(p=>!own.Contains(p.Road.id)&&!p.Structured&&!p.Road.farmConnector&&
                    p.Road.type!=RoadType.NarrowLane&&!p.Road.turnaround)
                .Select(p=>(road:p,at:p.Nearest(cell.Center)))
                .Where(p=>DistanceSquared(p.at.Point,cell.Center)<=radius*radius)
                .OrderBy(p=>DistanceSquared(p.at.Point,cell.Center)).ThenBy(p=>p.road.Road.id);
            foreach(var (road,at) in options)
            {
                if(!roads.SameNetwork(grid.Access,road))continue;
                var heading=LeftOf(at.Direction);
                if(Vector2.Dot(heading,Axis(at.Point,cell.Center))<0)heading=-heading;
                var line=LineBetween(road.Road.Start,road.Road.End,RoadType.Collector,"Existing approach",road.Road.id);
                arrivals[site]=[new(site,at.Point,heading,RoadType.Collector,10000000+road.Road.id,line)];
                frontier.Add(site);
                return true;
            }
        }
        planner.LastApproachSearch=roads.Revision;
        return false;
    }

    void Adopt(Tract q)
    {
        if(countyAlternatives.Contains(q.Site))
        {
            int id=map.Roads.Roads[countySpines[q.Site].Id].Road.startRoadId;
            while(countryRoads.TryGetValue(id,out var source)&&source.Route==0&&!q.Reused.ContainsKey(id))
            {
                q.Reused[id]=10000000+id;
                if(!q.Shared.Contains(id))q.Shared.Add(id);
                id=map.Roads.Roads[id].Road.startRoadId;
            }
        }
        foreach(var pair in q.Reused)
        {
            var path=map.Roads.Roads[pair.Key];
            path.CollectorRoute=true;
            countryRoads[pair.Key]=countryRoads[pair.Key] with{Route=pair.Value,Area=q.Id};
        }
    }
}
