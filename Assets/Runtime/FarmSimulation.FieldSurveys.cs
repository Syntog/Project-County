using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Clipper2Lib;
using UnityEngine;
using Stopwatch=System.Diagnostics.Stopwatch;

namespace ProjectCounty.Foundation
{
    public sealed partial class FarmSimulation
    {
        // Clip fields off the game thread. Jobs never enumerate the live map or
        // write its caches. Commits run in review order, on the host only.
        const int MaxFieldSurveys=3;
        readonly Queue<FieldSurvey> pendingFields=new();
        FieldSurvey draft;
        bool livePlanning,pendingSite;
        WaterWorld liveWater;
        long farmDeadline;
        bool FarmBudgetSpent=>livePlanning&&(pendingFields.Count>=MaxFieldSurveys||Stopwatch.GetTimestamp()>=farmDeadline);

        sealed class FieldSurvey
        {
            public readonly List<Plot> Neighbors=new();
            public readonly List<Farm> Yards=new();
            public readonly Paths64 Properties=new();
            public readonly List<RoadRecord> Roads=new();
            public readonly List<RoadNetwork.Path> Paths=new();
            public readonly HashSet<int> Connected=new();
            public readonly Dictionary<WaterFlow.TileKey,WaterWorld.Surface> Water=new();
            public TerrainMap.SavedSample[] Edits;
            public TerrainMap.SampleArea Area;
            public GeneratedWorld World;
            public JurisdictionMap Limits;
            public FarmRecord Holding;
            public int NextId;
            public bool Invalidated;
            public Task Work;
            // Exactly one proposal. Only the game thread inspects it after Work completes.
            public FarmParcel Expansion;
            public RemoteAccess Route;
            public FarmRecord Roadside;
            public Vector2 Facing;
            public float Angle;
            public Paths64 First,Second;
        }

        internal void AdvanceFrame(double time,Func<MapPoint,bool> wet,bool simulate,WaterWorld water)
        {
            livePlanning=map.IsProcedural&&map.ManualRoadsOnly;
            liveWater=water;
            farmDeadline=Stopwatch.GetTimestamp()+Stopwatch.Frequency/600;
            try{Advance(time,wet,simulate);}
            finally{livePlanning=false;liveWater=null;}
        }

        internal void InvalidateFields(TerrainMap.SampleArea area)
        {
            foreach(var job in pendingFields)
            {
                var box=job.Area;
                if(box.MinX<=area.MaxX&&box.MaxX>=area.MinX&&box.MinZ<=area.MaxZ&&box.MaxZ>=area.MinZ)
                    job.Invalidated=true;
            }
        }

        void ForgetFields()
        {
            pendingFields.Clear();
            pendingSite=false;
        }

        void QueueGrowth(Farm farm,uint seed)
        {
            double left=farm.Home.X,right=left,bottom=farm.Home.Z,top=bottom;
            foreach(var field in farm.fields)
            {
                var b=field.Bounds;
                left=Math.Min(left,b.Left);right=Math.Max(right,b.Right);
                bottom=Math.Min(bottom,b.Bottom);top=Math.Max(top,b.Top);
            }
            // Includes a full frontier proposal and its road and slope setbacks.
            var job=Snapshot(new FarmBounds(left,bottom,right,top).Expanded(550),farm);
            Submit(job,(sim,wet)=>sim.PlanGrowth(sim.farms[job.Holding.id],seed,wet));
        }

        void QueueSite(RemoteAccess plan,int side=0,bool both=false)
        {
            var job=Snapshot(Around(plan.Home,side==0?540:1100),null);
            job.Route=plan;
            pendingSite=true;
            Submit(job,(sim,wet)=>{
                if(side==0)
                {
                    sim.TryFoundWithAccess(plan.Home,plan.Target,plan.Entry,wet,plan.Route,plan.Surveyed);
                    return;
                }
                var path=job.Paths.Find(p=>p.Road.id==plan.Target.Road.id);
                if(path==null)return;
                var station=path.Nearest(plan.Entry);
                if(!sim.FoundRoadside(path,station,side,plan.Home,wet)&&both)
                    sim.FoundRoadside(path,station,-side,station.Offset(-side*35),wet);
            });
        }

        FieldSurvey Snapshot(FarmBounds bounds,Farm source)
        {
            var job=new FieldSurvey{Area=bounds.Samples,World=map.World,Limits=map.Jurisdictions,
                Holding=source==null?null:Export(source),NextId=nextId,Edits=map.LocalEdits(bounds.Samples)};
            map.Towns.CollectSiteBlockers(bounds,job.Properties);
            foreach(var plot in PlotsIn(bounds.Left,bounds.Bottom,bounds.Right,bounds.Top))
                if(plot.Owner!=source)job.Neighbors.Add(plot);
            foreach(long key in Buckets(bounds.Expanded(66)))
                if(yards.TryGetValue(key,out var homes))
                    foreach(var home in homes)if(home!=source)job.Yards.Add(home);
            foreach(var path in map.Roads.PathsNear(bounds.Center,Math.Max(bounds.Width,bounds.Height)*.5+40))
            {
                job.Roads.Add(path.Road);
                if(source!=null&&map.Roads.HasNetworkAccess(path))job.Connected.Add(path.Road.id);
            }
            if(liveWater!=null)
            {
                int count=map.SampleCount/WaterFlow.Side;
                var start=WaterWorld.TileAt(bounds.Left,bounds.Bottom,count);
                var end=WaterWorld.TileAt(bounds.Right,bounds.Top,count);
                for(int z=start.Z;z<=end.Z;z++)
                for(int x=start.X;x<=end.X;x++)
                {
                    var key=new WaterFlow.TileKey(x,z);
                    liveWater.Surfaces.TryGetValue(key,out var surface);
                    job.Water.Add(key,surface);
                }
            }
            return job;
        }

        void Submit(FieldSurvey job,Action<FarmSimulation,Func<MapPoint,bool>> plan)
        {
            pendingFields.Enqueue(job);
            job.Work=Task.Run(()=>{
                var terrain=new TerrainMap(job.Limits,true,job.World);
                terrain.ApplyRemote(job.Edits);
                var sim=terrain.Farms;
                sim.draft=job;
                sim.nextId=job.NextId;
                if(job.Holding!=null)sim.Receive(job.Holding);
                // Plot geometry, home positions and axes are immutable. Only
                // the owner under review needs a private copy of its field list.
                foreach(var plot in job.Neighbors)
                foreach(long key in Buckets(plot.Bounds))
                {
                    if(!sim.spatial.TryGetValue(key,out var list))sim.spatial.Add(key,list=new());
                    list.Add(plot);
                }
                foreach(var home in job.Yards)
                {
                    long key=Key(Bucket(home.Home.X),Bucket(home.Home.Z));
                    if(!sim.yards.TryGetValue(key,out var list))sim.yards.Add(key,list=new());
                    list.Add(home);
                }
                foreach(var record in job.Roads)job.Paths.Add(new RoadNetwork.Path(record));
                plan(sim,p=>float.IsFinite(TerrainSession.SurfaceAt(terrain,job.Water,p,true)));
            });
        }

        IEnumerable<RoadNetwork.Path> FieldRoads(MapPoint point,double radius)=>
            draft==null?map.Roads.PathsNear(point,radius):draft.Paths;

        bool StillAvailable(FieldSurvey job,Paths64 field)
        {
            if(!CanClaim(field))return false;
            if(liveWater==null)return true;
            // The solver republishes a whole tile when even one cell changes.
            // Only a change in water cover on the field's sampling grid matters.
            var bounds=FarmPlotGeometry.Bounds(field).Samples;
            foreach(var (key,surface) in job.Water)
            {
                liveWater.Surfaces.TryGetValue(key,out var current);
                if(current.Depth==surface.Depth&&current.Bed==surface.Bed)continue;
                int left=key.X*WaterFlow.Side,bottom=key.Z*WaterFlow.Side;
                int right=Math.Min(bounds.MaxX,left+WaterFlow.Side-1);
                int top=Math.Min(bounds.MaxZ,bottom+WaterFlow.Side-1);
                for(int z=Math.Max(bottom,bounds.MinZ);z<=top;z++)
                for(int x=Math.Max(left,bounds.MinX);x<=right;x++)
                {
                    var p=new MapPoint(x*TerrainMap.Spacing,z*TerrainMap.Spacing);
                    if(float.IsFinite(TerrainSession.SurfaceAt(map,liveWater.Surfaces,p,true))!=
                        float.IsFinite(TerrainSession.SurfaceAt(map,job.Water,p,true)))return false;
                }
            }
            return true;
        }

        bool FinishFields(Func<MapPoint,bool> wet)
        {
            if(!pendingFields.TryPeek(out var job)||!job.Work.IsCompleted)return false;
            pendingFields.Dequeue();
            if(job.Route!=null)pendingSite=false;
            job.Work.GetAwaiter().GetResult();
            if(job.Invalidated||map.World!=job.World||map.Jurisdictions!=job.Limits)return false;
            if(job.Expansion==null&&job.First==null&&job.Roadside==null)return false;
            if(job.Holding!=null)
            {
                var original=job.Holding;
                if(!farms.TryGetValue(original.id,out var farm)||farm.Review!=original.review||
                    farm.NextParcel!=original.nextParcel||!AccessFor(farm).Complete)return false;
                var piece=FarmPlotGeometry.Paths(job.Expansion.rings);
                if(!StillAvailable(job,piece)||!CanExtend(farm,job.Expansion,piece))return false;
                Claim(farm,job.Expansion);
                Changed?.Invoke(farm,new[]{job.Expansion});
                return false;
            }

            var plan=job.Route;
            if(nextId!=job.NextId||!map.Roads.Roads.TryGetValue(plan.Target.Road.id,out var road)||
                road!=plan.Target||!CanReachNetwork(road)||!OpenFarmEntrance(road,road.Nearest(plan.Entry)))return false;
            if(job.Roadside is { } site)
            {
                var home=new MapPoint(site.x,site.z);
                if(!CanFoundAt(home,wet)||map.Towns.DriveCrossesReservation(home,plan.Entry,3.3f)||
                    !LandAccess.ClearDriveway(map,home,plan.Entry,road.Profile.HalfWidth,wet)||
                    !CanWork(site))return false;
                foreach(var parcel in site.parcels)if(!StillAvailable(job,FarmPlotGeometry.Paths(parcel.rings)))return false;
                Receive(site);
                foundingCooldowns.Enqueue((home,now+5));
                return true;
            }
            return CanFoundAt(plan.Home,wet)&&StillAvailable(job,job.First)&&StillAvailable(job,job.Second)&&
                CommitFarm(plan.Home,job.Facing,job.Angle,job.First,job.Second,road.Road.id,plan.Route,wet,true,plan.Surveyed);
        }
    }
}
