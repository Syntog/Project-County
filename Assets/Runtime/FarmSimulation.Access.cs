using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Clipper2Lib;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class FarmSimulation
    {
        Task<RemoteAccess> remoteSurvey;
        CancellationTokenSource remoteSurveyCancellation;
        sealed class RemoteAccess
        {
            public MapPoint Home,Entry;
            public RoadNetwork.Path Target;
            public List<RoadRequest> Route;
            public List<RoadRecord> Surveyed;
        }

        bool CanFoundAt(MapPoint home,Func<MapPoint,bool> wet)
        {
            if(home.X<YardHalf||home.Z<YardHalf||home.X>map.ExtentMetres-YardHalf||home.Z>map.ExtentMetres-YardHalf)
                return false;
            while(foundingCooldowns.TryPeek(out var cooled)&&cooled.until<=now)foundingCooldowns.Dequeue();
            foreach(var recent in foundingCooldowns)
                if(Distance(home,recent.home)<900)return false;
            return nextId<int.MaxValue&&YardAt(home,440)==null&&SuitableYard(home,wet);
        }


        bool StartRemoteSurvey(Func<MapPoint,bool> wet)
        {
            var candidates=map.IsProcedural?new List<(int score,MapPoint home)>(3):null;
            for(int attempt=0;attempt<3;attempt++)
            {
                uint seed=unchecked((uint)++regionSite*2654435761u+(uint)nextId*2246822519u+(uint)(map.World?.Recipe.seed??0));
                var home=SampleFarmSite(seed,out double spacing,out int nearbyLimit,map.ExtentMetres);
                if(!RoomForFarmGroup(home,spacing,nearbyLimit))continue;
                if(candidates==null)
                {
                    if(QueueRemoteSurvey(home,wet))return true;
                }
                else if(CanFoundAt(home,wet))
                {
                    int score=map.Suitability.AgricultureAt(home.X,home.Z);
                    int index=0;
                    while(index<candidates.Count&&candidates[index].score>=score)index++;
                    candidates.Insert(index,(score,home));
                }
            }
            if(candidates!=null)
                foreach(var candidate in candidates)
                    if(QueueRemoteSurvey(candidate.home,wet))return true;
            return false;
        }

        internal static MapPoint SampleFarmSite(uint seed,out double spacing,out int nearbyLimit,double extent=TerrainMap.Extent)
        {
            double roll=FarmPlotGeometry.Roll(seed^0xb414405bu);
            if(roll<.28)
            {
                spacing=5500+6500*FarmPlotGeometry.Roll(seed^0xf3d42ab1u);
                nearbyLimit=1;
                return new MapPoint(FarmPlotGeometry.Roll(seed^0xf991fd97u)*extent,
                    FarmPlotGeometry.Roll(seed^0x51a47125u)*extent);
            }

            const int regionsPerSide=14;
            double regionSize=extent/regionsPerSide;
            int x=(int)(FarmPlotGeometry.Roll(seed^0x329b7e47u)*regionsPerSide);
            int z=(int)(FarmPlotGeometry.Roll(seed^0xd235a1ebu)*regionsPerSide);
            uint region=unchecked((uint)(1+x+z*regionsPerSide)*2654435761u);
            if(roll<.47)
            {
                int pair=(int)(FarmPlotGeometry.Roll(seed^0x131a1d37u)*4);
                var small=InRegion(region^unchecked((uint)(pair+1)*31636373u));
                spacing=5200;
                nearbyLimit=2+Math.Min(1,(int)(FarmPlotGeometry.Roll(region^(uint)pair^0xde93147bu)*2));
                return Offset(small,seed^0x869cd16bu,380,2400);
            }

            var district=InRegion(region);
            int communities=2+(int)(FarmPlotGeometry.Roll(region^0xc597622du)*3);
            int community=(int)(FarmPlotGeometry.Roll(seed^0xe32ab86du)*communities);
            uint communitySeed=region^unchecked((uint)(community+1)*32452843u);
            var communityCenter=Offset(district,communitySeed,6000,37000);
            int pockets=2+(int)(FarmPlotGeometry.Roll(communitySeed^0x791afb03u)*3);
            int pocket=(int)(FarmPlotGeometry.Roll(seed^0x6251297bu)*pockets);
            var pocketCenter=Offset(communityCenter,communitySeed^unchecked((uint)(pocket+1)*49979687u),1250,7800);
            spacing=620+FarmPlotGeometry.Roll(seed^0x97d33e91u)*1200;
            nearbyLimit=1;
            return Offset(pocketCenter,seed^0xda4b68afu,0,3400);

            MapPoint InRegion(uint key)=>new(
                (x+.10+.80*FarmPlotGeometry.Roll(key^0x9c8ce8c5u))*regionSize,
                (z+.10+.80*FarmPlotGeometry.Roll(key^0x272442a7u))*regionSize);

            static MapPoint Offset(MapPoint center,uint key,double near,double far)
            {
                double angle=2*Math.PI*FarmPlotGeometry.Roll(key^0x715e464fu);
                double distance=near+(far-near)*Math.Sqrt(FarmPlotGeometry.Roll(key^0x3d591db5u));
                return new MapPoint(center.X+Math.Cos(angle)*distance,center.Z+Math.Sin(angle)*distance);
            }
        }

        internal bool NearFarmhouse(MapPoint site,double radius)=>!RoomForFarmGroup(site,radius,1);

        bool RoomForFarmGroup(MapPoint site,double radius,int limit)
        {
            if(farms.Count<limit)return true;
            int count=0;
            double squared=radius*radius;
            foreach(long key in Buckets(Around(site,radius)))
                if(yards.TryGetValue(key,out var nearby))
                    foreach(var farm in nearby)
                    {
                        double dx=farm.Home.X-site.X,dz=farm.Home.Z-site.Z;
                        if(dx*dx+dz*dz<squared&&++count>=limit)return false;
                    }
            return true;
        }

        bool CanReachNetwork(RoadNetwork.Path road)=>map.Roads.Roads.Count==1
            ?!road.Road.farmConnector:map.Roads.HasNetworkAccess(road);

        bool OpenFarmEntrance(RoadNetwork.Path road,RoadNetwork.Station entry)
        {
            // A long last leg can still carry a branch, but never take the
            // private end by the yard, an abutment, or an existing junction.
            if(YardAt(entry.Point,460)!=null)return false;
            foreach(var junction in road.Junctions)
            {
                if(!junction.Roads.TryGetValue(road,out float travel))continue;
                float gap=Mathf.Abs(travel-entry.Distance);
                if(gap<105)return false;
                if(gap<270)
                    foreach(var arm in junction.Roads.Keys)
                        if(arm!=road&&arm.Road.farmConnector&&arm.Road.startRoadId==road.Road.id)return false;
            }
            return true;
        }

        internal bool QueueRemoteSurvey(MapPoint home,Func<MapPoint,bool> wet)
        {
            if(remoteSurvey!=null||!CanFoundAt(home,wet))return false;
            var targets=AccessTargets(home);
            if(targets.Count==0)return false;
            var edits=map.Export();
            remoteSurveyCancellation=new CancellationTokenSource();
            var token=remoteSurveyCancellation.Token;
            var world=map.World;
            remoteSurvey=Task.Run(()=>PlanRemoteAccess(home,targets,edits,world,token),token);
            return true;
        }

        internal bool FinishRemoteSurvey(Func<MapPoint,bool> wet)
        {
            if(remoteSurvey==null||!remoteSurvey.IsCompleted||now<nextFounding)return false;
            var task=remoteSurvey;
            remoteSurvey=null;
            remoteSurveyCancellation?.Dispose();
            remoteSurveyCancellation=null;
            if(task.IsFaulted){_ = task.Exception;return false;}
            if(!task.IsCompletedSuccessfully||task.Result is not { } plan||
                !map.Roads.Roads.TryGetValue(plan.Target.Road.id,out var road)||road!=plan.Target||
                !CanReachNetwork(road)||!CanFoundAt(plan.Home,wet)||!OpenFarmEntrance(road,road.Nearest(plan.Entry)))return false;
            if(livePlanning){QueueSite(plan);return false;}
            return TryFoundWithAccess(plan.Home,road,plan.Entry,wet,plan.Route,plan.Surveyed);
        }

        void CancelRemoteSurvey()
        {
            remoteSurveyCancellation?.Cancel();
            remoteSurveyCancellation?.Dispose();
            remoteSurveyCancellation=null;
            remoteSurvey=null;
        }

        static RemoteAccess PlanRemoteAccess(MapPoint home,
            List<(RoadNetwork.Path road,MapPoint entry,double distance)> targets,TerrainMap.SavedSample[] edits,
            GeneratedWorld world,CancellationToken token)
        {
            var terrain=new TerrainMap(world:world);
            terrain.ApplyRemote(edits);
            if(world!=null)return PlanFarmLanes(terrain,home,targets,token);
            const double grid=3600,legLength=10500;
            var heights=new Dictionary<(double x,double z),float>();
            foreach(var target in targets)
            {
                token.ThrowIfCancellationRequested();
                var facing=Direction(home,target.entry);
                var approach=FarmPlotGeometry.Move(home,facing,62);
                var waypoints=DryLine(target.entry,approach)?new List<MapPoint>{target.entry,approach}:
                    Detour(target.entry,approach);
                if(waypoints==null)continue;
                var requests=new List<RoadRequest>();
                for(int i=1;i<waypoints.Count;i++)
                {
                    var a=waypoints[i-1];var b=waypoints[i];
                    double distance=Distance(a,b);
                    if(distance<14)continue;
                    int legs=(int)Math.Ceiling(distance/legLength);
                    for(int j=0;j<legs;j++)
                        requests.Add(RoadRequest.Between(Mix(a,b,j/(double)legs),Mix(a,b,(j+1)/(double)legs),
                            null,type:RoadType.RuralGravel));
                }
                if(requests.Count==0||requests.Count>=RoadNetwork.MaxFarmAccessLegs)continue;
                requests.Add(RoadRequest.Between(approach,FarmPlotGeometry.Move(home,facing,22),null,type:RoadType.RuralGravel));
                return new RemoteAccess{Home=home,Entry=target.entry,Target=target.road,Route=requests};
            }
            return null;

            float Height(MapPoint point)
            {
                var key=(point.X,point.Z);
                if(heights.TryGetValue(key,out float result))return result;
                if(heights.Count>=120000)heights.Clear();
                return heights[key]=terrain.GroundHeight(point);
            }

            bool DryLine(MapPoint a,MapPoint b)
            {
                double distance=Distance(a,b);
                int steps=Math.Max(1,(int)Math.Ceiling(distance/105));
                float previous=Height(a);
                for(int i=0;i<=steps;i++)
                {
                    if((i&127)==0)token.ThrowIfCancellationRequested();
                    var point=Mix(a,b,i/(double)steps);
                    if(point.X<10||point.Z<10||point.X>terrain.ExtentMetres-10||point.Z>terrain.ExtentMetres-10)return false;
                    float height=Height(point);
                    if(height<2||terrain.InitialWater(point.X,point.Z)==1&&height<terrain.WaterLevel(point.X,point.Z)||
                        i>0&&Math.Abs(height-previous)>Math.Max(3,distance/steps*.19))return false;
                    previous=height;
                }
                return true;
            }

            List<MapPoint> Detour(MapPoint a,MapPoint b)
            {
                var open=new SortedSet<(double score,int order,int x,int z)>();
                var costs=new Dictionary<(int x,int z),double>();
                var previous=new Dictionary<(int x,int z),(int x,int z)>();
                var visited=new HashSet<(int x,int z)>();
                int order=0,ax=(int)Math.Round(a.X/grid),az=(int)Math.Round(a.Z/grid);
                for(int x=ax-1;x<=ax+1;x++)
                for(int z=az-1;z<=az+1;z++)
                {
                    var cell=(x,z);
                    var point=At(cell);
                    if(!DryLine(a,point))continue;
                    double cost=Distance(a,point);
                    costs[cell]=cost;
                    open.Add((cost+Distance(point,b),order++,x,z));
                }
                while(open.Count!=0&&visited.Count<6500)
                {
                    token.ThrowIfCancellationRequested();
                    var item=open.Min;
                    open.Remove(item);
                    var cell=(x:item.x,z:item.z);
                    if(!visited.Add(cell))continue;
                    var point=At(cell);
                    if(Distance(point,b)<grid*2.2&&DryLine(point,b))
                    {
                        var route=new List<MapPoint>{b,point};
                        while(previous.TryGetValue(cell,out var from)){cell=from;route.Add(At(cell));}
                        route.Add(a);route.Reverse();
                        var smooth=new List<MapPoint>{a};
                        for(int i=0;i<route.Count-1;)
                        {
                            int next=Math.Min(i+5,route.Count-1);
                            while(next>i+1&&!DryLine(route[i],route[next]))next--;
                            smooth.Add(route[next]);i=next;
                        }
                        return smooth;
                    }
                    for(int x=-1;x<=1;x++)
                    for(int z=-1;z<=1;z++)
                    {
                        if(x==0&&z==0)continue;
                        var next=(x:cell.x+x,z:cell.z+z);
                        if(visited.Contains(next))continue;
                        var dest=At(next);
                        double cost=costs[cell]+Distance(point,dest);
                        if(costs.TryGetValue(next,out double old)&&old<=cost||!DryLine(point,dest))continue;
                        costs[next]=cost;previous[next]=cell;
                        open.Add((cost+Distance(dest,b),order++,next.x,next.z));
                    }
                }
                return null;

                static MapPoint At((int x,int z) cell)=>new(cell.x*grid,cell.z*grid);
            }

            static MapPoint Mix(MapPoint a,MapPoint b,double t)=>new(a.X+(b.X-a.X)*t,a.Z+(b.Z-a.Z)*t);
        }

        internal bool TryGrowAcrossRoad(Farm farm,FarmPlotGeometry.WorkableGround land,Func<MapPoint,bool> wet)
        {
            var piece=FindAcrossRoad(farm,land);
            if(piece==null)return false;
            float angle=Mathf.Atan2(farm.FieldAxis.y,farm.FieldAxis.x);
            var parcel=NewParcel(farm.Id,farm.NextParcel,piece,angle);
            if(draft!=null){draft.Expansion=parcel;return true;}
            if(map.IsProcedural&&!CanExtend(farm,parcel,piece))return false;
            Claim(farm,parcel);
            Changed?.Invoke(farm,new[]{parcel});
            AddGravelAccess(farm,parcel,wet);
            return true;
        }

        internal Paths64 FindAcrossRoad(Farm farm,FarmPlotGeometry.WorkableGround land)
        {
            var frontier=farm.Frontier??=BuildFrontier(farm);
            int count=Math.Min(20,frontier.Count);
            for(int i=0;i<count;i++)
            {
                var (start,end)=frontier[i];
                double length=Distance(start,end);
                if(length<58)continue;
                var axis=Direction(start,end);
                Vector2 outward=new(axis.y,-axis.x);
                var middle=FarmPlotGeometry.Move(start,axis,length*.5);
                foreach(var road in FieldRoads(middle,42))
                {
                    if(!PublicAccess(road)||!(draft?.Connected.Contains(road.Road.id)??map.Roads.HasNetworkAccess(road)))continue;
                    var entry=road.Nearest(middle);
                    if(Mathf.Abs(Vector2.Dot(axis,entry.Direction))<.94f||
                        Distance(entry.Point,middle)>road.Profile.HalfWidth+22||
                        FarmPlotGeometry.Project(middle,entry.Point,outward)<1)continue;
                    if(Distance(road.Nearest(FarmPlotGeometry.Move(start,axis,length*.20)).Point,
                            FarmPlotGeometry.Move(start,axis,length*.20))>road.Profile.HalfWidth+26||
                        Distance(road.Nearest(FarmPlotGeometry.Move(start,axis,length*.80)).Point,
                            FarmPlotGeometry.Move(start,axis,length*.80))>road.Profile.HalfWidth+26)continue;
                    Vector2 left=new(-entry.Direction.y,entry.Direction.x);
                    int side=Vector2.Dot(left,outward)>0?1:-1;
                    float half=(float)Math.Clamp(length*.6,51,125);
                    var piece=Roadside(road,entry.Distance-half,entry.Distance+half,side,
                        Math.Clamp(length*1.26,120,280),farm.Home,entry.Direction,land,minAcres:4);
                    if(piece!=null&&FarmPlotGeometry.Contains(piece,entry.Offset(side*(road.Profile.HalfWidth+15))))
                        return piece;
                }
            }
            return null;
        }

        internal bool TryFoundOffRoad(MapPoint home,Func<MapPoint,bool> wet)
        {
            if(!CanFoundAt(home,wet))return false;
            if(map.IsProcedural)
            {
                var plan=PlanRemoteAccess(home,AccessTargets(home),map.Export(),map.World,CancellationToken.None);
                return plan!=null&&TryFoundWithAccess(home,plan.Target,plan.Entry,wet,surveyed:plan.Surveyed);
            }
            foreach(var target in AccessTargets(home))
                if(TryFoundWithAccess(home,target.road,target.entry,wet))return true;
            return false;
        }


        List<(RoadNetwork.Path road,MapPoint entry,double distance)> AccessTargets(MapPoint home)
        {
            const int limit=3;
            var nearby=new List<(RoadNetwork.Path road,MapPoint entry,double distance)>(limit+1);
            foreach(var road in NearbyFarmLanes(home,nearby,limit))
            {
                double penalty=road.Road.type switch
                {
                    RoadType.NarrowLane=>850,
                    RoadType.LocalStreet=>1800,
                    RoadType.RegionalHighway=>1500,
                    RoadType.Arterial=>2500,
                    RoadType.Collector=>road.Road.generated?1050:620,
                    _=>0
                };
                var area=road.Area;
                double dx=home.X-Math.Clamp(home.X,area.MinX*TerrainMap.Spacing,area.MaxX*TerrainMap.Spacing);
                double dz=home.Z-Math.Clamp(home.Z,area.MinZ*TerrainMap.Spacing,area.MaxZ*TerrainMap.Spacing);
                if(nearby.Count==limit&&Math.Sqrt(dx*dx+dz*dz)+penalty>nearby[^1].distance)continue;
                if(!CanReachNetwork(road))continue;
                var station=road.Nearest(home);
                if(road.Road.farmConnector)
                {
                    if(road.Length<220)continue;
                    station=road.At(Mathf.Clamp(station.Distance,108,road.Length-108));
                }
                if(Consider(station))continue;
                // A usable branch point can lie in a short gap between the
                // last junction and the protected end of a farm driveway.
                int steps=road.Road.farmConnector?12:4;
                float stride=road.Road.farmConnector?150:310;
                for(int i=1;i<=steps;i++)
                {
                    float meters=station.Distance+((i+1)/2)*(i%2==1?stride:-stride);
                    if(meters>=28&&meters<=road.Length-28)Consider(road.At(meters));
                }

                bool Consider(RoadNetwork.Station entry)
                {
                    double distance=Distance(home,entry.Point);
                    double score=distance+penalty+BranchCost(road,entry,distance);
                    int position=0;
                    while(position<nearby.Count&&(nearby[position].distance<score||
                        nearby[position].distance==score&&nearby[position].road.Road.id<road.Road.id))position++;
                    if(position==limit||distance<75||!OpenFarmEntrance(road,entry))return false;
                    // A field can run right up to the shoulder. Try another
                    // junction before sending a blocked departure to the worker.
                    var approach=FarmPlotGeometry.Move(entry.Point,Direction(entry.Point,home),
                        road.Profile.HalfWidth+15);
                    if(PlotAt(approach)!=null||map.Towns.OwnsPoint(approach))return false;
                    int existing=nearby.FindIndex(candidate=>candidate.road==road);
                    if(existing>=0)
                    {
                        if(existing<position)return true;
                        nearby.RemoveAt(existing);
                    }
                    nearby.Insert(position,(road,entry.Point,score));
                    if(nearby.Count>limit)nearby.RemoveAt(limit);
                    return true;
                }
            }
            return nearby;
        }

        bool TryFoundWithAccess(MapPoint home,RoadNetwork.Path road,MapPoint entry,Func<MapPoint,bool> wet,
            List<RoadRequest> prepared=null,List<RoadRecord> surveyed=null)
        {
            var land=WorkableLand(wet);
            Vector2 facing=Direction(home,entry);
            Vector2 across=new(facing.y,-facing.x);
            MapPoint approach=FarmPlotGeometry.Move(home,facing,62);
            MapPoint driveway=FarmPlotGeometry.Move(home,facing,22);
            if(!Dry(approach,wet)||!Dry(driveway,wet))return false;
            uint seed=unchecked((uint)nextId*997u+(uint)(home.X+home.Z));
            double depth=235+FarmPlotGeometry.Roll(seed)*65;
            var clear=FarmPlotGeometry.Homestead(home,across,facing);
            var left=StarterField(-215,27,depth);
            var right=StarterField(27,231,depth*.93);
            if(left==null||right==null||FarmPlotGeometry.Acres(left)+FarmPlotGeometry.Acres(right)<24||
                FarmPlotGeometry.Overlaps(left,right))return false;

            float angle=Mathf.Atan2(across.y,across.x);
            if(draft!=null)
            {
                draft.Facing=facing;draft.Angle=angle;draft.First=left;draft.Second=right;
                return true;
            }
            if(prepared!=null||surveyed!=null)return CommitFarm(home,facing,angle,left,right,road.Road.id,prepared,wet,true,surveyed);
            double reach=Distance(entry,approach);
            for(int route=0;route<3;route++)
            {
                double bend=route==0?0:Math.Min(reach*.27,460)*(route==1?1:-1);
                var requests=AccessRoute(entry,approach,driveway,bend,wet);
                if(requests==null)continue;
                if(CommitFarm(home,facing,angle,left,right,road.Road.id,requests,wet))
                    return true;
            }

            Paths64 StarterField(double min,double max,double length)
            {
                MapPoint leftEdge=FarmPlotGeometry.Move(home,across,min),rightEdge=FarmPlotGeometry.Move(home,across,max);
                var shape=new Paths64{FarmPlotGeometry.Path(new[]{
                    new FarmVertex(FarmPlotGeometry.Move(leftEdge,facing,-length)),
                    new FarmVertex(FarmPlotGeometry.Move(rightEdge,facing,-length)),
                    new FarmVertex(FarmPlotGeometry.Move(rightEdge,facing,34)),
                    new FarmVertex(FarmPlotGeometry.Move(leftEdge,facing,34))})};
                var site=map.IsProcedural?OutsideTowns(shape,clear):Clipper.Difference(shape,clear,FillRule.NonZero);
                foreach(var piece in Available(site,home,land,protectHomesteads:map.IsProcedural))
                    if(FarmPlotGeometry.Acres(piece)>=8&&CanClaim(piece))return piece;
                return null;
            }
            return false;
        }

        List<RoadRequest> AccessRoute(MapPoint entry,MapPoint approach,MapPoint driveway,double bend,Func<MapPoint,bool> wet)
        {
            // Map-wide surveys occasionally reach farther than local surveys. Use
            // longer legs for those sites to keep one proposal's road count bounded.
            const double localLegLength=1800,remoteLegLength=4500;
            const int legBudget=6;
            double length=Distance(entry,approach);
            double legLength=length<=localLegLength*legBudget?localLegLength:remoteLegLength;
            int legs=Math.Max(bend==0?1:2,(int)Math.Ceiling(length/legLength));
            if(legs>legBudget)return null;
            var tangent=Direction(entry,approach);
            Vector2 normal=new(-tangent.y,tangent.x);
            var requests=new List<RoadRequest>(legs+1);
            MapPoint previous=entry;
            float previousHeight=map.GroundHeight(previous);
            for(int i=1;i<=legs;i++)
            {
                MapPoint next=RoutePoint(i/(double)legs);
                float height=map.GroundHeight(next);
                double leg=Distance(previous,next);
                if(leg<12||Math.Abs(previousHeight-height)>.13*leg)return null;
                int samples=Math.Max(2,(int)Math.Ceiling(leg/92));
                for(int j=1;j<=samples;j++)
                {
                    double t=j/(double)samples;
                    MapPoint p=new(previous.X+(next.X-previous.X)*t,previous.Z+(next.Z-previous.Z)*t);
                    if(!Dry(p,wet)||Math.Abs(map.GroundHeight(p)-Mathf.Lerp(previousHeight,height,(float)t))>12)
                        return null;
                }
                requests.Add(RoadRequest.Between(previous,next,null,type:RoadType.RuralGravel));
                previous=next;
                previousHeight=height;
            }
            requests.Add(RoadRequest.Between(approach,driveway,null,type:RoadType.RuralGravel));
            return requests;

            MapPoint RoutePoint(double t)=>
                FarmPlotGeometry.Move(new MapPoint(entry.X+(approach.X-entry.X)*t,entry.Z+(approach.Z-entry.Z)*t),
                    normal,4*t*(1-t)*bend);
        }

        bool CommitFarm(MapPoint home,Vector2 facing,float angle,Paths64 first,Paths64 second,int road,
            IReadOnlyList<RoadRequest> requests,Func<MapPoint,bool> wet,bool terrainFollowing=false,List<RoadRecord> surveyed=null)
        {
            if(map.Towns.DriveCrossesReservation(home,FarmPlotGeometry.Move(home,facing,22),3.3f))return false;
            int id=nextId;
            float heading=Mathf.Atan2(facing.x,facing.y)*Mathf.Rad2Deg;
            var parcels=StarterParcels(id,first,second,angle);
            var left=FarmPlotGeometry.Bounds(first).Samples;
            var right=FarmPlotGeometry.Bounds(second).Samples;
            bool built=map.Roads.BuildFarmAccess(map,requests,road,wet,SuitableAccess,
                access=>new FarmRecord{id=id,accessRoad=access,x=home.X,z=home.Z,heading=heading,
                    wait=GrowthInterval,parcels=parcels},terrainFollowing,surveyed);
            if(built)foundingCooldowns.Enqueue((home,now+5));
            return built;

            bool SuitableAccess(RoadNetwork.Path path)
            {
                bool shortDrive=requests?.Count==1;
                double limit=shortDrive?4:14;
                if(path.GradePercent>(surveyed!=null?12.4:shortDrive?9:14)||map.Towns.FarmLaneReserved(path))return false;
                foreach(var point in path.Stations)
                    if(!path.OnSpan(point.Distance)&&(!Dry(point.Point,wet)||Math.Abs(point.Height-map.GroundHeight(point.Point))>limit))
                        return false;
                return Clear(first,left)&&Clear(second,right);

                bool Clear(Paths64 field,TerrainMap.SampleArea area)
                {
                    var roadArea=path.Area;
                    if(area.MaxX<roadArea.MinX||area.MinX>roadArea.MaxX||
                        area.MaxZ<roadArea.MinZ||area.MinZ>roadArea.MaxZ)return true;
                    return FarmPlotGeometry.Acres(Clipper.Intersect(field,FarmPlotGeometry.Road(path),FillRule.NonZero))<=.002;
                }
            }
        }
    }
}
