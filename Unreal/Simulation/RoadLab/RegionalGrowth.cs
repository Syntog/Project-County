using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Clipper2Lib;
using UnityEngine;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    // One whole Road Lab review per tick. The 10x game clock requests 25
    // reviews per real second, subject to the host's shared work budget.
    const double ReviewSeconds=.4;
    internal int RoadSeed=>map.World?.Recipe.seed??482951;
    Func<MapPoint,bool> plannerWater;
    internal RoadLab.TrafficView[] TrafficFor(Town town)=>PlannerFor(town)?.Traffic??[];
    double tenureClock;
    bool planningReleasedLots;

    // A directory target is independent of jobs, including in a city with
    // no employers. Existing workplaces still attract better connected sites.
    static double JobDistance(Town town,MapPoint center)=>town.Employers.Length==0?
        SpanLength(town.Center,center):town.Employers.Min(w=>SpanLength(w.Point,center));

    internal string SetHouseholdTarget(MapPoint site,int target,double time,Func<MapPoint,bool> wet)
    {
        if(target is <0 or >99999)throw new InvalidOperationException("Choose 0 to 99,999 households.");
        var town=At(site);
        if(town==null)throw new InvalidOperationException("Place the city before setting a target.");
        town.policy.manualDemand=true;
        town.policy.targetHouseholds=target;
        town.Due=time+ReviewSeconds;
        town.Stalled=false;
        PublishPolicy(town);
        return $"{town.Name} | {town.HouseholdCount:N0} households | Target {target:N0}"+
            (town.HouseholdCount>=target?" | Growth paused":"");
    }

    internal string PlacePlannedCity(MapPoint site,int count,double time,Func<MapPoint,bool> wet)
    {
        if(count is <0 or >99999)throw new InvalidOperationException("Choose 0 to 99,999 households.");
        if(!Dry(site,wet))throw new InvalidOperationException("Place a city on dry ground.");
        if(At(site)!=null)throw new InvalidOperationException("A city is already growing here.");
        var town=StartSettlement(site,count,time,wet);
        return count==0?$"{town.Name} founded | Set a household target in the city directory.":
            $"{town.Name} founded | Target {count:N0} households";
    }

    Town StartSettlement(MapPoint center,int target,double time,Func<MapPoint,bool> wet,Road existing=null)
    {
        if(!ValidPoint(center)||nextId==int.MaxValue)throw new InvalidOperationException("Invalid settlement location.");
        var limits=map.BaseJurisdictions.TownLimits(nextId,center);
        if(InArea(limits.Id)!=null||map.Jurisdictions.Areas.Any(a=>a.IsCity&&a.Id!=limits.Id&&a.Overlaps(limits)))
            throw new InvalidOperationException("Choose a site away from other city limits.");
        var access=existing??StarterAccess(center,limits,wet);
        if(access==null)throw new InvalidOperationException("Could not find dry, buildable street access for "+limits.Name+".");
        RecordExistingTitle(Land.Road(access));
        var id=nextId++;
        var record=new TownRecord{id=id,x=center.X,z=center.Z,automatic=true,halfSize=200,wait=ReviewSeconds,
            homes=[],roads=[access.Road.id],municipality=new MunicipalRecord{manualDemand=true,targetHouseholds=target},
            decision=new TownGrowthDecision{townId=id,roadId=access.Road.id,action="Founded",reason="City access established"}};
        var town=new Town(record,time,limits,map);
        towns.Add(id,town);
        schedule.Add(town);
        Changed?.Invoke(town);
        RefreshEconomy();
        return town;
    }

    // This fixed scenario has residents before the player starts. Keep the
    // north and south sites free for its farm, bridge and industry tutorials.
    // All subsequent development goes through the regular city scheduler.
    internal void InitializeCedarWorks(MapPoint center,Func<MapPoint,bool> wet)
    {
        var street=map.Roads.Roads.Values.Single(r=>r.Road.type==RoadType.LocalStreet);
        var town=StartSettlement(center,0,0,wet,street);
        foreach(var site in LotSites(street,town.Limits,center,town.LayoutSeed).OrderBy(s=>s.Score))
        {
            if(!FitHome(site,town.Limits,wet,null,out var home)||!ValidatePrepared(site,home,wet))continue;
            town.Add(home);
            IndexHome(town,home);
            if(town.HouseholdCount>=24)break;
        }
        town.policy.targetHouseholds=town.HouseholdCount;
        town.Development.roadsFirst=true;
        foreach(var claim in town.Claims)
            RecordExistingTitle(claim.Shape);
        foreach(var job in workplaces)RecordExistingTitle(Land.Paths(job.site.parcel.boundary));
        foreach(var r in map.Roads.Roads.Values)RecordExistingTitle(Land.Road(r));
        Changed?.Invoke(town);
        RefreshEconomy();
    }

    void RecordExistingTitle(Paths64 shape)
    {
        foreach(var h in InBox(Land.Bounds(shape)))
            if(Intersects(h.Available,shape))
            {
                h.Available=Clipper.Difference(h.Available,shape,FillRule.NonZero);
                h.Released=Land.Acres(h.Available)<.001;
                MarkTitle(h);
            }
    }

    Road StarterAccess(MapPoint center,JurisdictionMap.Area area,Func<MapPoint,bool> wet)
    {
        // The plat's origin is the midpoint of a straight access street. A
        // distant midpoint on a long highway would move the entire town.
        // Reuse a suitable street or tie a local feeder into the actual road.
        const int reach=640;
        var nearby=map.Roads.PathsNear(center,reach)
            .Where(r=>!r.Structured&&!r.Road.farmConnector&&!r.Road.turnaround&&r.Road.type!=RoadType.NarrowLane)
            .Select(r=>(road:r,at:r.Nearest(center)))
            .Where(p=>DistanceSquared(p.at.Point,center)<=reach*reach)
            .OrderBy(p=>DistanceSquared(p.at.Point,center)).ThenBy(p=>p.road.Road.id)
            .Take(12).ToArray();
        foreach(var (road,at) in nearby)
            if(road.Length is >=150 and <=2200&&HasFrontage(road)&&!road.Road.curved&&
                area.Contains(at.Point)&&DistanceSquared(road.At(road.Length*.5f).Point,center)<=480*480&&
                !ConflictingCity(area,road))return road;

        foreach(var (road,nearest) in nearby)
        foreach(float offset in new[]{0f,78f,-78f,155f,-155f})
        {
            float station=nearest.Distance+offset;
            if(station<0||station>road.Length)continue;
            var at=road.At(station);
            var toward=Axis(at.Point,center);
            var normal=LeftOf(at.Direction);
            if(Vector2.Dot(normal,toward)<0)normal=-normal;
            // At a dead end the new street can also continue the old one.
            var direction=(station<1&&Vector2.Dot(at.Direction,toward)<-.8f||
                station>road.Length-1&&Vector2.Dot(at.Direction,toward)>.8f)?toward:normal;
            float distance=(float)SpanLength(at.Point,center);
            foreach(float length in new[]{Math.Clamp(distance*2,464,1000),Math.Max(158,distance+62)})
            {
                var end=Move(at.Point,direction,length);
                if(!Dry(end,wet))continue;
                var access=Open(at.Point,end,road);
                if(access!=null)return access;
            }
        }

        // Terrain and water are sampled by the real game planner, including
        // the final snap, farm and workplace clearances, cut and fill.
        int angle=(int)(SiteSeed(center)%180);
        for(int offset=0;offset<=24;offset++)
        {
            var at=Move(center,Rotate(Vector2.right,offset*137.5f),offset==0?0:95*Mathf.Sqrt(offset));
            if(!area.Contains(at)||!Dry(at,wet))continue;
            foreach(float length in new[]{232f,135f,76f})
            for(int k=0;k<12;k++)
            {
                var d=Rotate(Vector2.right,angle+k*75);
                var access=Open(Move(at,d,-length),Move(at,d,length));
                if(access!=null)return access;
            }
        }
        return null;

        Road Open(MapPoint start,MapPoint end,Road parent=null)
        {
            var request=PlannedStreet.Surveyed(start,end,null,RoadType.LocalStreet);
            if(!TryStreet(request,area,wet,out var proposal,labStage:"City access")||
                parent!=null&&proposal.Road.startRoadId!=parent.Road.id||!FitsJunctions(proposal))return null;
            return map.Roads.Build(map,request,wet,out _,out int id)?map.Roads.Roads[id]:null;
        }
    }

    bool AvailableDistrict(Town t,Tract q)
    {
        if(q.Corners.Any(p=>!ValidPoint(p)))return false;
        var other=CompetingCities(t,q.District.Bounds);
        return other.Count==0||!Land.Overlaps(q.District.Shape,other);
    }

    bool ConflictingCity(JurisdictionMap.Area limits,Road path)
    {
        var bounds=path.LabCorridorBounds;
        if(bounds.Left<0||bounds.Bottom<0||bounds.Right>map.ExtentMetres||bounds.Top>map.ExtentMetres)return true;
        foreach(var a in map.Jurisdictions.Areas)
            if(a.IsCity&&a.Id!=limits.Id&&a.minX<bounds.Right&&a.maxX>bounds.Left&&
                a.minZ<bounds.Top&&a.maxZ>bounds.Bottom&&Land.Overlaps(Land.Road(path),MunicipalShape(a)))return true;
        return false;
    }

    // A block survey may be suspended while another city takes its turn.
    // Only the owning planner may resume it, even with the HUD layer open.
    bool StepReleasedPlan(Block b,Func<MapPoint,bool> wet)
    {
        planningReleasedLots=true;
        try{return StepPlan(b,wet);}
        finally{planningReleasedLots=false;}
    }

    void AdvanceRegion(double time,Func<MapPoint,bool> wet,long deadline,int stepLimit)
    {
        // A host update can contain several ticks. Visit the next city after
        // each review, stopping when a full lap has no due work. Carry the
        // cursor across updates even if one expensive survey uses the budget.
        int remaining=schedule.Count;
        while(remaining-->0&&LastFrameEvaluationCount<stepLimit&&
            (LastFrameEvaluationCount==0||Stopwatch.GetTimestamp()<deadline))
        {
            var town=schedule[nextTurn];
            nextTurn=(nextTurn+1)%schedule.Count;
            if(town.Due>time+1e-8||town.HouseholdCount>=town.HouseholdTarget)continue;
            AgeRegion(town.Due);
            ReviewRegion(town,wet);
            LastFrameEvaluationCount++;
            CompletedReviews++;
            if(deadline!=long.MaxValue)serviced++;
            // Retain up to one full five-second host update of overdue work.
            town.Due=Math.Max(town.Due+ReviewSeconds,time-5);
            remaining=schedule.Count;
        }
        AgeRegion(time);

        // Land succession follows the simulation clock even when all towns
        // have met demand. Simultaneous reviews share a single regional tick.
        void AgeRegion(double through)
        {
            int elapsed=(int)Math.Min(10000,Math.Floor((through-tenureClock+1e-8)/ReviewSeconds));
            if(elapsed<=0)return;
            AdvanceTenure(elapsed);
            tenureClock+=ReviewSeconds*elapsed;
        }
    }

    void ReviewRegion(Town town,Func<MapPoint,bool> wet)
    {
        var work=new GrowthReview{Town=town};
        activeRoadPlanner=town;
        plannerWater=wet;
        try
        {
            if(!map.Roads.Roads.ContainsKey(town.roads[0]))
            {
                var access=StarterAccess(town.Center,town.Limits,wet);
                if(access==null){town.Stalled=true;return;}
                town.roads[0]=access.Road.id;
                RecordExistingTitle(Land.Road(access));
            }
            if(!ActivatePlanner(town))
            {
                // Clear the old street forecast. Keep all built properties,
                // work sites, regional connections and original road IDs.
                if(!town.Development.roadsFirst)
                {
                    // Old subdivision numbers refer to the retired survey, not
                    // the parcel boundary. Keep owners, addresses and driveways.
                    foreach(var home in town.Homes)
                        if(home.parcel!=null)home.parcel.subdivisionId=home.parcel.lotId=0;
                    foreach(var claim in town.Claims)RecordExistingTitle(claim.Shape);
                }
                town.plans=[];
                town.Development=new CityDevelopment{roadsFirst=true,revision=town.Development.revision};
                RefreshReservations(town);
                BeginCounty(town);
            }
            if(town.Redesign)
            {
                // A player road or grading edit can unblock an approach.
                // Retry only unbuilt work. Deed refusals keep their own dates.
                town.Redesign=false;
                foreach(var q in tracts)if(!q.Ready)q.Hold=null;
                foreach(var site in deferredSites.ToArray())
                    if(!refusedSites.ContainsKey(site)&&(site.X==0||
                        arrivals.TryGetValue(site,out var entries)&&entries.Count>0))
                    {
                        deferredSites.Remove(site);
                        frontier.Add(site);
                    }
                ruralStalls=0;
                planner.LastApproachSearch=-1;
            }
            LabBegin(town);
            foreach(var step in GrowPlanned(work,wet))work.Report.steps++;
            FollowNetwork(town);
            AssignTraffic();
            town.Stalled=!work.Grew;
            town.Development.revision++;
            town.RecordReview(work.Report,currentTime);
            Changed?.Invoke(town);
        }
        finally{activeRoadPlanner=null;plannerWater=null;}
    }
}
