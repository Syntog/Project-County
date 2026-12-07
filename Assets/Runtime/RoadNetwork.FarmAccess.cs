using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation
{
    public sealed partial class RoadNetwork
    {
        internal bool PublishingFarmAccess {get;private set;}
        internal event Action<RoadRecord[],FarmRecord> FarmAccessBuilt;

        internal bool BuildFarmAccess(TerrainMap map,IReadOnlyList<RoadRequest> legs,int connectedRoad,
            Func<MapPoint,bool> wet,Func<Path,bool> acceptable,Func<int,FarmRecord> farmRecord)
        {
            var staged=new List<Path>(legs.Count);
            int previousNextId=nextId,entry=connectedRoad;
            bool committed=false;
            try
            {
                foreach(var request in legs)
                {
                    var blueprint=Plan(map,request,wet);
                    if(!blueprint.CanBuild||nextId==int.MaxValue||!acceptable(blueprint.Path)||
                        blueprint.Path.Road.startRoadId==0||
                        Distance(blueprint.Path.Road.End,new MapPoint(request.x1,request.z1))>2||
                        map.Towns.BlocksRoad(blueprint.Path)||map.Farms.BlocksRoad(blueprint.Path)||
                        map.Farms.PlanCuts(blueprint.Path).Length!=0)return false;
                    var road=blueprint.Path.Road;
                    road.id=nextId;
                    if(!StageFarmLeg(road,entry,staged))return false;
                    entry=road.id;
                }
                var farm=farmRecord(entry);
                if(staged.Count==0||map.Farms.Farms.ContainsKey(farm.id)||!FarmSimulation.ValidSnapshot(new[]{farm}))
                    return false;
                committed=true;
                PublishFarmAccess(map,staged,farm);
                var records=new RoadRecord[staged.Count];
                for(int i=0;i<records.Length;i++)records[i]=staged[i].Road;
                FarmAccessBuilt?.Invoke(records,farm);
                return true;
            }
            finally
            {
                if(!committed)RollbackFarmAccess(staged,previousNextId);
            }
        }

        internal bool ReceiveFarmAccess(TerrainMap map,RoadRecord[] records,FarmRecord farm)
        {
            if(records==null||records.Length==0||farm==null||records[^1].id!=farm.accessRoad||
                map.Farms.Farms.ContainsKey(farm.id)||!FarmSimulation.ValidSnapshot(new[]{farm}))return false;
            var staged=new List<Path>(records.Length);
            int previousNextId=nextId,entry=records[0].startRoadId;
            bool committed=false;
            try
            {
                foreach(var road in records)
                {
                    if(!StageFarmLeg(road,entry,staged))return false;
                    entry=road.id;
                }
                committed=true;
                PublishFarmAccess(map,staged,farm);
                return true;
            }
            finally
            {
                if(!committed)RollbackFarmAccess(staged,previousNextId);
            }
        }

        bool StageFarmLeg(RoadRecord road,int connectedRoad,List<Path> staged)
        {
            if(!roads.TryGetValue(connectedRoad,out var other)||!Add(road,false))return false;
            Path path=roads[road.id];
            staged.Add(path);
            foreach(var junction in path.Junctions)
                if(junction.Roads.ContainsKey(other))return true;
            return false;
        }

        void RollbackFarmAccess(List<Path> staged,int previousNextId)
        {
            for(int i=staged.Count-1;i>=0;i--)
            {
                var path=staged[i];
                roads.Remove(path.Road.id);
                Index(path,false);
                RegisterJunctions(path,false,false);
            }
            nextId=previousNextId;
        }

        void PublishFarmAccess(TerrainMap map,List<Path> staged,FarmRecord farm)
        {
            PublishingFarmAccess=true;
            try
            {
                map.Farms.Receive(farm);
                var affected=new HashSet<Path>(staged);
                var junctions=new HashSet<Junction>();
                foreach(var path in staged)
                foreach(var junction in path.Junctions)
                {
                    junctions.Add(junction);
                    affected.UnionWith(junction.Roads.Keys);
                }
                JunctionsChanged?.Invoke(affected,junctions);
                foreach(var path in staged)Changed?.Invoke(path,true);
            }
            finally {PublishingFarmAccess=false;}
        }
    }
}
