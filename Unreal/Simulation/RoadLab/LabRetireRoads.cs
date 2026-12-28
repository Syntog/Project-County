using System;
using System.Collections.Generic;
using System.Linq;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    // At release, public roads with actual junctions on the finished plan
    // become local streets. Keep the same pavement, driveways, service
    // capacity and title history. Private lanes never become public.
    void IntegrateAccess(Tract q)
    {
        var urban=q.Lines.Select(l=>l.builtId).Concat(q.Reused.Keys).ToHashSet();
        foreach(int id in q.Shared)
        {
            if(!countryRoads.TryGetValue(id,out var road)||road.Site!=q.Site||
               road.Area!=0||road.Kind=="Shared lane")continue;
            if(!map.Roads.Roads.TryGetValue(id,out var path))continue;
            if(path.Junctions.Any(j=>j.Roads.Keys.Any(p=>urban.Contains(p.Road.id))))
                countryRoads[id]=road with{Area=q.Id};
        }
    }

    // Work on sets: two vacant legs of a farm loop can go together even
    // when its occupied entrance must stay. Never orphan the snap point
    // of a retained road, including a chain of dependent branches.
    List<Road> RetireCandidates(Tract q,IEnumerable<Road> nearby)
    {
        var candidates=nearby.Where(p=>CanRetireForDevelopment(q,p)).ToHashSet();
        if(candidates.Count==0)return [];
        var live=map.Roads.Roads;
        foreach(var road in live.Values)
            if(!candidates.Contains(road))ProtectParents(road);
        if(candidates.Count==0)return [];

        // Actual junctions include crossings made after a road opened.
        // The entire remaining network must still reach the workplaces
        // immediately, before the first replacement street is available.
        var seen=new HashSet<Road>{grid.Access};
        var queue=new Queue<Road>();
        queue.Enqueue(grid.Access);
        while(queue.TryDequeue(out var current))
            foreach(var junction in current.Junctions)
                foreach(var next in junction.Roads.Keys)
                    if(!candidates.Contains(next)&&seen.Add(next))queue.Enqueue(next);
        if(seen.Count+candidates.Count!=RoadNetwork.ConnectedTo(grid.Access).Count)return [];
        return candidates.OrderByDescending(p=>p.Road.id).ToList();

        void ProtectParents(Road road)
        {
            if(live.TryGetValue(road.Road.startRoadId,out var start)&&candidates.Remove(start))ProtectParents(start);
            if(live.TryGetValue(road.Road.endRoadId,out var end)&&candidates.Remove(end))ProtectParents(end);
        }
    }

    bool CanRetireForDevelopment(Tract q,Road path)
    {
        var r=path.Road;
        int id=r.id;
        if(!countryRoads.TryGetValue(id,out var source)||source.Site!=q.Site||
            source.Route!=0||source.Area!=0||source.Review>=countyTown.Development.review||
            r.type is not (RoadType.RuralGravel or RoadType.NarrowLane)||path.CollectorRoute||
            !map.Roads.Roads.TryGetValue(id,out var live)||live!=path||!countyTown.roads.Contains(id)||
            source.Kind=="County road"&&path.Junctions.Count>1||
            starterEnds.ContainsValue(id)||RequiresRoad(id)||map.Farms.Farms.Values.Any(f=>f.AccessRoad==id))return false;

        // Protect existing and approved access, including an approach that
        // will turn this county road into a collector during this survey.
        if(q.Shared.Contains(id)||q.Reused.ContainsKey(id)||
            countyTown.Development.promoted.Contains(id)||
            countyTown.Development.corridors.Exists(c=>c.line.builtId==id)||
            tracts.Exists(t=>t.Shared.Contains(id)||t.Reused.ContainsKey(id))||
            arrivals.Values.Any(list=>list.Exists(a=>a.Line.builtId==id)))return false;
        if(countySpines.TryGetValue(q.Site,out var spine)&&spine.Id==id&&
            (countyAlternatives.Contains(q.Site)||arrivals.TryGetValue(q.Site,out var incoming)&&
            incoming.Exists(a=>a.Type==RoadType.Collector&&SpanLength(a.Point,r.Start)<.51)))return false;

        // End-to-end approaches touch at a point and can have no overlap
        // between the two pavement polygons. Check those landings directly.
        bool OnRoad(MapPoint p)=>DistanceSquared(path.Nearest(p).Point,p)<1;
        if(countyTips.Any(t=>OnRoad(t.At))||
            tracts.Any(t=>t.SurveyRecords.Values.Any(s=>OnRoad(s.Start)||OnRoad(s.End))))return false;
        var strip=Land.Road(path);
        if(CrossesSurvey(strip)||crossings.Exists(c=>c.Box.Overlaps(path.LabCorridorBounds)&&Intersects(c.Strip,strip)))
            return false;
        return true;
    }

    // Only an accepted survey may call this. A vacated right of way goes
    // into the new plat. Do not put already-purchased land back up for sale.
    void RetireForDevelopment(Tract q,List<Road> roads)
    {
        if(roads.Count==0)return;
        var accepted=RetireCandidates(q,roads);
        if(accepted.Count!=roads.Count)throw new InvalidOperationException("The rural road is still needed.");
        foreach(var path in accepted)
        {
            int id=path.Road.id;
            // Detach first. The usual player-edit handler would otherwise replace
            // the live development plan, breaking references held by other crews.
            int index=countyTown.roads.IndexOf(id);
            countyTown.roads.RemoveAt(index);
            if(!map.Roads.Remove(id))throw new InvalidOperationException("The rural road is missing.");
            countryRoads.Remove(id);
            if(countySpines.TryGetValue(q.Site,out var spine)&&spine.Id==id)
            {
                countySpines.Remove(q.Site);
                if(catchments.TryGetValue(q.Site,out var district))district.Opened.Remove(q.Site);
            }
            feederAttempts.Remove(id);
            laneSales.Remove(id);
            services.Remove(id);
            reserves.RemoveAll(s=>DistanceSquared(s.Start,path.Road.End)<1);
        }
        traffic=Array.FindAll(traffic,t=>map.Roads.Roads.ContainsKey(t.Road));
        for(int n=banks.Count;n>0;n--)
        {
            var bank=banks.Dequeue();
            if(!accepted.Contains(bank.Road))banks.Enqueue(bank);
        }
    }
}
