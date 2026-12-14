using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation
{
    public sealed partial class RoadNetwork
    {
        internal bool PublishingFarmAccess {get;private set;}
        internal event Action<RoadRecord[],FarmRecord> FarmAccessBuilt;
        internal const int MaxFarmAccessLegs=384;

        internal bool BuildFarmAccess(TerrainMap map,IReadOnlyList<RoadRequest> legs,int connectedRoad,
            Func<MapPoint,bool> wet,Func<Path,bool> acceptable,Func<int,FarmRecord> farmRecord,bool terrainFollowing=false,
            IReadOnlyList<RoadRecord> surveyed=null)
        {
            int count=surveyed?.Count??legs.Count;
            if(count==0||count>MaxFarmAccessLegs)return false;
            var staged=new List<Path>(count);
            int previousNextId=nextId,entry=connectedRoad;
            bool committed=false;
            try
            {
                for(int i=0;i<count;i++)
                {
                    Blueprint blueprint;
                    if(surveyed!=null)
                    {
                        // Recheck against live edits and buildings. Re-snapping a surveyed
                        // curve here would discard its controls and elevation profile.
                        var leg=surveyed[i];
                        leg.startRoadId=entry;
                        leg.farmConnector=true;
                        if(!ValidShape(leg))return false;
                        blueprint=Check(map,new Path(leg),wet);
                    }
                    else
                    {
                        var request=legs[i];
                        blueprint=terrainFollowing&&i<count-1?PlanFarmConnector(map,request,wet):Plan(map,request,wet);
                        if(blueprint.CanBuild&&Distance(blueprint.Path.Road.End,new MapPoint(request.x1,request.z1))>2)return false;
                    }
                    if(!blueprint.CanBuild||nextId==int.MaxValue||!acceptable(blueprint.Path)||
                        blueprint.Path.Road.startRoadId==0||
                        map.Towns.BlocksRoad(blueprint.Path)||map.Farms.BlocksRoad(blueprint.Path)||
                        map.Farms.PlanCuts(blueprint.Path).Length!=0)return false;
                    var road=blueprint.Path.Road;
                    road.id=nextId;
                    if(!StageFarmLeg(road,entry,staged))return false;
                    entry=road.id;
                }
                var farm=farmRecord(entry);
                if(surveyed!=null&&!map.Farms.CanWork(farm))return false;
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

        Blueprint PlanFarmConnector(TerrainMap map,RoadRequest request,Func<MapPoint,bool> wet)
        {
            var start=FindConnection(new MapPoint(request.x0,request.z0));
            if(start.Id==0)return new Blueprint(null,"The farm connector has no road access.");
            var target=new MapPoint(request.x1,request.z1);
            var end=FindConnection(target);
            if(end.Id!=0)target=end.Point;
            double length=Distance(start.Point,target);
            if(length<12||length>14000)return new Blueprint(null,"Farm connector segment is outside the supported length.");
            int count=(int)Math.Ceiling(length/96)+1;
            var profile=new float[count];
            profile[0]=start.Height;
            for(int i=1;i<count;i++)
            {
                double t=i/(double)(count-1);
                var point=new MapPoint(start.Point.X+(target.X-start.Point.X)*t,
                    start.Point.Z+(target.Z-start.Point.Z)*t);
                profile[i]=map.GroundHeight(point)+.45f;
            }
            if(end.Id!=0)profile[^1]=end.Height;
            for(int i=1;i<count;i++)
                if(Math.Abs(profile[i]-profile[i-1])>length/(count-1)*.21)
                    return new Blueprint(null,"The gravel route encounters a steep slope.");
            var record=new RoadRecord{type=RoadType.RuralGravel,farmConnector=true,startRoadId=start.Id,endRoadId=end.Id,
                x0=start.Point.X,z0=start.Point.Z,x1=target.X,z1=target.Z,y0=profile[0],y1=profile[^1],groundProfile=profile};
            return ValidShape(record)?Check(map,new Path(record),wet):new Blueprint(null,"The farm connector cannot fit here.");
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
            if(staged.Count>0)Revision++;
            for(int i=staged.Count-1;i>=0;i--)
            {
                var path=staged[i];
                roads.Remove(path.Road.id);
                Index(path,false);
                RegisterJunctions(path,false,false);
            }
            nextId=previousNextId;
        }

        bool OnlyExtendsConnectedNetwork(HashSet<Path> affected,int newRoads)
        {
            int connectedRoads=0;
            foreach(var path in affected)if(connected.Contains(path.Road.id))connectedRoads++;
            return connectedRoads>0&&affected.Count-connectedRoads==newRoads;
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
                // Keep the cached network when a farm only extends its existing component.
                if(networkRevision==Revision-staged.Count&&connected.Count>0&&
                    OnlyExtendsConnectedNetwork(affected,staged.Count))
                {
                    foreach(var path in staged)connected.Add(path.Road.id);
                    networkRevision=Revision;
                }
                JunctionsChanged?.Invoke(affected,junctions);
                foreach(var path in staged)Changed?.Invoke(path,true);
            }
            finally {PublishingFarmAccess=false;}
        }
    }
}
