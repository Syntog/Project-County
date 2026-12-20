using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace ProjectCounty.Foundation
{
    [Serializable] public sealed class WaterFrame
    {
        public int x,z;
        public string samples;
        internal WaterFlow.TileKey Key=>new(x,z);

        internal static WaterFrame Pack(WaterFlow.TileKey key,float[] bed,float[] depth)
        {
            int length=WaterFlow.Count*sizeof(float);
            var bytes=new byte[length*2];
            Buffer.BlockCopy(bed,0,bytes,0,length);
            Buffer.BlockCopy(depth,0,bytes,length,length);
            return new WaterFrame{x=key.X,z=key.Z,samples=Convert.ToBase64String(bytes)};
        }

        internal static bool ValidSnapshot(WaterFrame[] frames,int tileCount=WaterFlow.TileCount)
        {
            if(frames==null)return true;
            var keys=new HashSet<WaterFlow.TileKey>();
            foreach(var frame in frames)
                if(frame==null||!frame.Key.InBounds(tileCount)||!keys.Add(frame.Key)||!frame.Unpack(out _,out _))return false;
            return true;
        }

        internal bool Unpack(out float[] bed,out float[] depth)
        {
            bed=null;depth=null;
            int length=WaterFlow.Count*sizeof(float);
            if(!Key.Valid||samples==null||samples.Length!=(length*2+2)/3*4)return false;
            var bytes=new byte[length*2];
            if(!Convert.TryFromBase64String(samples,bytes,out int size)||size!=bytes.Length)return false;
            bed=new float[WaterFlow.Count];depth=new float[WaterFlow.Count];
            Buffer.BlockCopy(bytes,0,bed,0,length);
            Buffer.BlockCopy(bytes,length,depth,0,length);
            for(int i=0;i<bed.Length;i++)
                if(!float.IsFinite(bed[i])||!float.IsFinite(depth[i])||depth[i]<0)return false;
            return true;
        }
    }

    public sealed class WaterWorld : IDisposable
    {
        public const float TileMeters=(float)(TerrainMap.Spacing*WaterFlow.Side);
        internal const float MaxPourVolume=20000;
        public readonly struct Surface
        {
            public readonly float[] Bed,Depth;
            public readonly WaterFrame Frame;
            public Surface(float[] bed,float[] depth,WaterFrame frame){Bed=bed;Depth=depth;Frame=frame;}
        }

        sealed class SampleJob
        {
            public WaterFlow.TileKey Key;
            public int Cursor;
            public float[] Bed=new float[WaterFlow.Count];
            public readonly float[] East=new float[WaterFlow.Count],North=new float[WaterFlow.Count];
            public byte[] Source=new byte[WaterFlow.Count];
            public float[] Restore,RestoreBed;
            public float[] Initial,NaturalHead;
            public readonly float[] Corners=new float[(WaterFlow.Side+1)*(WaterFlow.Side+1)];
            public readonly bool[] Sampled=new bool[(WaterFlow.Side+1)*(WaterFlow.Side+1)];
            public bool ReuseSource;
        }

        readonly TerrainMap terrain;
        int TilesPerSide=>terrain.SampleCount/WaterFlow.Side;
        readonly WaterFlow solver=new();
        readonly AutoResetEvent signal=new(false);
        readonly ConcurrentQueue<Action> commands=new();
        readonly ConcurrentQueue<(int epoch,WaterFlow.TileKey key)> needed=new();
        readonly ConcurrentDictionary<WaterFlow.TileKey,(int epoch,Surface surface)> finished=new();
        readonly ConcurrentQueue<WaterFlow.TileKey> finishedOrder=new();
        readonly Dictionary<WaterFlow.TileKey,(float[] bed,float[] depth)> workerSurfaces=new();
        readonly Queue<WaterFlow.TileKey> workerSurfaceOrder=new();
        readonly Queue<WaterFlow.TileKey> sampling=new();
        readonly Queue<IEnumerator<byte>> farmEdits=new();
        readonly HashSet<WaterFlow.TileKey> queued=new(),known=new();
        readonly Dictionary<WaterFlow.TileKey,Surface> surfaces=new();
        readonly Dictionary<WaterFlow.TileKey,Surface> restored=new();
        readonly Dictionary<WaterFlow.TileKey,(byte[] source,float[] naturalHead)> sources=new();
        readonly Dictionary<WaterFlow.TileKey,Dictionary<int,float>> pendingPours=new();
        readonly Dictionary<WaterFlow.TileKey,WaterFrame> remotePending=new();
        readonly Queue<WaterFlow.TileKey> remoteOrder=new();
        SampleJob job;
        volatile bool stopped;
        volatile bool publishFrames;
        bool authoritative=true;
        int revision,workerRevision,activeCount;
        long tickCount,lastSolverBatchTicks;
        public int ActiveCount=>Volatile.Read(ref activeCount);
        public long Steps=>Interlocked.Read(ref tickCount);
        internal double LastSolverBatchMilliseconds=>Interlocked.Read(ref lastSolverBatchTicks)*1000d/Stopwatch.Frequency;
        public SimulationClock Clock {get;}
        public IReadOnlyDictionary<WaterFlow.TileKey,Surface> Surfaces=>surfaces;
        public event Action<WaterFlow.TileKey> Changed;
        public event Action Reset;
        public event Action<WaterFrame> Published;
        public bool PublishFrames {set=>publishFrames=value;}

        void WakeWorker()=>signal.Set();

        public WaterWorld(TerrainMap terrain,SimulationClock clock=null)
        {
            this.terrain=terrain;
            solver.TilesPerSide=TilesPerSide;
            Clock=clock??new SimulationClock();
            Clock.SpeedChanged+=WakeWorker;
            terrain.Changed+=TerrainEdited;
            solver.TerrainNeeded+=key=>needed.Enqueue((workerRevision,key));
            solver.SurfaceChanged+=(key,bed,depth)=>{
                if(!workerSurfaces.ContainsKey(key))workerSurfaceOrder.Enqueue(key);
                workerSurfaces[key]=(bed,depth);
            };
            Task.Factory.StartNew(Worker,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        }

        void CaptureSurfaces()
        {
            int budget=Math.Min(12,workerSurfaceOrder.Count);
            for(int i=0;i<budget;i++)
            {
                var key=workerSurfaceOrder.Dequeue();
                if(finished.ContainsKey(key))
                {
                    workerSurfaceOrder.Enqueue(key);
                    continue;
                }
                var (bed,depth)=workerSurfaces[key];
                workerSurfaces.Remove(key);
                var copy=(float[])depth.Clone();
                WaterFrame frame=publishFrames?WaterFrame.Pack(key,bed,copy):null;
                finished[key]=(workerRevision,new Surface(bed,copy,frame));
                finishedOrder.Enqueue(key);
            }
        }

        void Worker()
        {
            var deliveryClock=Stopwatch.StartNew();
            double next=0;
            long nextCapture=0;
            bool wasActive=false;
            try
            {
                while(!stopped)
                {
                    int epoch=workerRevision,n=0;
                    while(n++<24&&commands.TryDequeue(out Action action))action();
                    // A loaded game's clock can predate the previous world's next tick.
                    if(workerRevision!=epoch){next=0;wasActive=false;}
                    double now=Clock.Seconds;
                    int speed=Clock.Speed;
                    const double interval=WaterFlow.TickSeconds;
                    if(speed>0&&solver.ActiveCount>0&&now>=next)
                    {
                        int catchUp=speed==1?1:4;
                        if(!wasActive)next=now;
                        // A Windows timer wake may span several high-speed ticks.
                        next=Math.Max(next,now-interval*(catchUp-1));
                        long started=Stopwatch.GetTimestamp();
                        for(int i=0;i<catchUp&&now>=next&&solver.ActiveCount>0&&Clock.Speed>0;i++)
                        {
                            solver.Tick(24,Stopwatch.GetTimestamp()+Stopwatch.Frequency/250);
                            next+=interval;
                        }
                        Interlocked.Exchange(ref lastSolverBatchTicks,Stopwatch.GetTimestamp()-started);
                        Interlocked.Exchange(ref tickCount,solver.Steps);
                    }
                    int active=solver.ActiveCount;
                    wasActive=active>0;
                    Volatile.Write(ref activeCount,active);
                    // At high speeds, present the latest state without encoding every solver step.
                    long deliveryTime=deliveryClock.ElapsedMilliseconds;
                    if(workerSurfaces.Count>0&&deliveryTime>=nextCapture)
                    {
                        CaptureSurfaces();
                        nextCapture=deliveryTime+25;
                    }
                    if(commands.IsEmpty)
                    {
                        // Speed changes signal this worker. While paused, only wake for commands and pending surface delivery.
                        int wait=active==0||speed==0?int.MaxValue:Math.Max(1,(int)Math.Ceiling((next-Clock.Seconds)*1000d/speed));
                        if(workerSurfaces.Count>0)
                            wait=Math.Min(wait,Math.Max(1,(int)(nextCapture-deliveryClock.ElapsedMilliseconds)));
                        signal.WaitOne(wait==int.MaxValue?Timeout.Infinite:wait);
                    }
                }
            }
            finally { signal.Dispose(); }
        }

        void Submit(Action action)
        {
            if(stopped)return;
            commands.Enqueue(action);signal.Set();
        }

        public static WaterFlow.TileKey TileAt(double x,double z,int count=WaterFlow.TileCount) =>
            new(Math.Min(count-1,(int)(x/TileMeters)),Math.Min(count-1,(int)(z/TileMeters)));

        void Request(WaterFlow.TileKey key)
        {
            if(key.InBounds(TilesPerSide)&&queued.Add(key))sampling.Enqueue(key);
        }

        void TerrainEdited(TerrainMap.SampleArea area)
        {
            if(!authoritative)return;
            // Whole-map replacement is handled by the save/session restore path.
            if(area.MinX==0&&area.MinZ==0&&area.MaxX==terrain.SampleCount&&area.MaxZ==terrain.SampleCount)return;
            // A farm can publish dozens of legs at once. Survey their wet
            // perimeters on the water sampling budget, including on save.
            if(terrain.Roads.PublishingFarmAccess&&terrain.IsProcedural)
            {
                farmEdits.Enqueue(RequestTerrain(area));
                return;
            }
            using var edit=RequestTerrain(area);
            while(edit.MoveNext()){}
        }

        IEnumerator<byte> RequestTerrain(TerrainMap.SampleArea area)
        {
            int x0=Math.Max(0,(area.MinX-2)/WaterFlow.Side),x1=Math.Min(TilesPerSide-1,(area.MaxX+2)/WaterFlow.Side);
            int z0=Math.Max(0,(area.MinZ-2)/WaterFlow.Side),z1=Math.Min(TilesPerSide-1,(area.MaxZ+2)/WaterFlow.Side);
            if(terrain.IsProcedural)
            {
                // A shoreline or channel can approach an edit from any side.
                // Include only wet neighbors along its perimeter, without
                // waking a ring of dry tiles for every inland excavation.
                for(int z=z0;z<=z1;z++)
                {
                    WetEdge(x0-1,z,1,0);
                    WetEdge(x1+1,z,-1,0);
                    yield return 0;
                }
                for(int x=x0;x<=x1;x++)
                {
                    WetEdge(x,z0-1,0,1);
                    WetEdge(x,z1+1,0,-1);
                    yield return 0;
                }
            }
            else for(int z=z0;z<=z1;z++)
            {
                double row=(z+.5)*TileMeters;
                var sea=new WaterFlow.TileKey(x0-1,z);
                if(!known.Contains(sea)&&TerrainMap.CoastDistance((x0-.5)*TileMeters,row)<0)
                    Request(sea);
                int anchor=(int)((TerrainMap.ShoreX(row)-220)/TileMeters);
                if(anchor>=x0-2&&anchor<x0-1)
                {
                    var west=new WaterFlow.TileKey(anchor,z);
                    if(!known.Contains(west))Request(west);
                }
            }
            for(int z=z0;z<=z1;z++)
            {
                for(int x=x0;x<=x1;x++)Request(new WaterFlow.TileKey(x,z));
                yield return 0;
            }

            void WetEdge(int x,int z,int dx,int dz)
            {
                var key=new WaterFlow.TileKey(x,z);
                if(!key.InBounds(TilesPerSide)||known.Contains(key)||queued.Contains(key))return;
                const double edge=.5-.5/WaterFlow.Side;
                for(int i=0;i<WaterFlow.Side;i++)
                {
                    double offset=(i+.5)/WaterFlow.Side-.5;
                    double px=(x+.5+dx*edge+dz*offset)*TileMeters;
                    double pz=(z+.5+dz*edge+dx*offset)*TileMeters;
                    if(terrain.WaterKind(px,pz)==0)continue;
                    Request(key);
                    break;
                }
            }
        }

        public void Pour(double x,double z,float cubicMeters)
        {
            if(!authoritative||!double.IsFinite(x)||!double.IsFinite(z)||!float.IsFinite(cubicMeters)||
                x<0||x>=terrain.ExtentMetres||z<0||z>=terrain.ExtentMetres||cubicMeters<=0||cubicMeters>MaxPourVolume)return;
            int gx=(int)(x/TerrainMap.Spacing),gz=(int)(z/TerrainMap.Spacing);
            var key=new WaterFlow.TileKey(gx/WaterFlow.Side,gz/WaterFlow.Side);
            int cx=gx%WaterFlow.Side,cz=gz%WaterFlow.Side;
            float depth=cubicMeters/(float)(TerrainMap.Spacing*TerrainMap.Spacing);
            if(known.Contains(key))
            {
                Submit(()=>solver.Pour(key,cx,cz,depth));
                return;
            }
            if(!pendingPours.TryGetValue(key,out var pending))pendingPours[key]=pending=new();
            int index=cz*WaterFlow.Side+cx;
            pending.TryGetValue(index,out float accumulated);
            pending[index]=accumulated+depth;
            Request(key);
        }

        void SampleTerrain(long deadline,bool flush=false,bool saving=false)
        {
            // Reserve the second half of this frame's budget for existing
            // sample jobs and player pours, even during a long road survey.
            long until=deadline-Stopwatch.Frequency/2700;
            while(farmEdits.TryPeek(out var edit)&&(flush||Stopwatch.GetTimestamp()<until))
            {
                if(!edit.MoveNext())farmEdits.Dequeue().Dispose();
            }
            while(job!=null||sampling.Count>0)
            {
                if(job==null)
                {
                    WaterFlow.TileKey key=sampling.Dequeue();queued.Remove(key);
                    restored.Remove(key,out var saved);
                    job=new SampleJob{Key=key,Restore=saved.Depth,RestoreBed=saved.Bed};
                    if(sources.TryGetValue(key,out var profile))
                    {job.Source=profile.source;job.NaturalHead=profile.naturalHead;job.ReuseSource=true;}
                    else if(terrain.IsProcedural)job.NaturalHead=new float[WaterFlow.Count];
                }
                SampleJob current=job;
                for(int i=0;i<768&&current.Cursor<WaterFlow.Count;i++)
                {
                    int n=current.Cursor++;
                    int sx=current.Key.X*WaterFlow.Side+n%WaterFlow.Side;
                    int sz=current.Key.Z*WaterFlow.Side+n/WaterFlow.Side;
                    double x=(sx+.5)*TerrainMap.Spacing,z=(sz+.5)*TerrainMap.Spacing;
                    int index=(n/WaterFlow.Side)*(WaterFlow.Side+1)+n%WaterFlow.Side;
                    float b=Corner(current,index+1,sx+1,sz);
                    float c=Corner(current,index+WaterFlow.Side+1,sx,sz+1);
                    float d=Corner(current,index+WaterFlow.Side+2,sx+1,sz+1);
                    current.Bed[n]=(b+c)*.5f;
                    current.East[n]=(b+d)*.5f;
                    current.North[n]=(c+d)*.5f;
                    float originalBed=0,level=WaterFlow.SeaLevel;
                    if(!current.ReuseSource)
                    {
                        byte source=current.Source[n]=terrain.InitialWater(x,z);
                        if(source==1)level=terrain.WaterLevel(x,z);
                        if(current.NaturalHead!=null||source==1||source==3)
                            originalBed=(terrain.UneditedSample(sx+1,sz)+terrain.UneditedSample(sx,sz+1))*.5f;
                        if(current.NaturalHead!=null)
                            current.NaturalHead[n]=source==0?originalBed:Math.Max(originalBed,level);
                    }
                    if(current.Restore!=null)
                    {
                        current.Initial??=new float[WaterFlow.Count];
                        current.Initial[n]=WaterFlow.TrimDepth(current.Restore[n],current.RestoreBed[n],current.Bed[n]);
                    }
                    else if(!current.ReuseSource&&(current.Source[n]==1||current.Source[n]==3))
                    {
                        current.Initial??=new float[WaterFlow.Count];
                        current.Initial[n]=Math.Max(0,level-Math.Max(originalBed,current.Bed[n]));
                    }
                    if(i%16==15&&Stopwatch.GetTimestamp()>=deadline)break;
                }
                if(current.Cursor==WaterFlow.Count)
                {
                    job=null;
                    known.Add(current.Key);
                    sources[current.Key]=(current.Source,current.NaturalHead);
                    pendingPours.TryGetValue(current.Key,out var pending);pendingPours.Remove(current.Key);
                    Submit(()=>{
                        solver.SetTerrain(current.Key,current.Bed,current.Source,current.Initial,current.East,current.North,
                            originalWater:current.Restore==null,naturalHead:current.NaturalHead);
                        if(pending!=null)foreach(var (index,depth) in pending)
                            solver.Pour(current.Key,index%WaterFlow.Side,index/WaterFlow.Side,depth);
                    });
                }
                if(!flush&&(!saving||Stopwatch.GetTimestamp()>=deadline))break;
            }
        }

        public void Update(bool saving=false)
        {
            long start=Stopwatch.GetTimestamp();
            long budget=Math.Max(1,Stopwatch.Frequency/(saving?250:1350));
            for(int i=0;i<8&&needed.TryDequeue(out var request);i++)
                if(authoritative&&request.epoch==revision&&!known.Contains(request.key))Request(request.key);
            if(authoritative)SampleTerrain(start+budget,saving:saving);
            int accepted=0;
            while(accepted<4&&finishedOrder.TryDequeue(out var completed))
            {
                if(finished.TryRemove(completed,out var snapshot)&&authoritative&&snapshot.epoch==revision)
                {
                    surfaces[completed]=snapshot.surface;Changed?.Invoke(completed);
                    if(snapshot.surface.Frame!=null)Published?.Invoke(snapshot.surface.Frame);
                }
                accepted++;
                if(Stopwatch.GetTimestamp()-start>=budget)break;
            }
            for(int i=0;i<4&&remoteOrder.TryDequeue(out var key);i++)
            {
                remotePending.Remove(key,out var frame);
                if(frame.Unpack(out var bed,out var depth))
                {
                    surfaces[key]=new Surface(bed,depth,frame);Changed?.Invoke(key);
                }
                if(Stopwatch.GetTimestamp()-start>=budget)break;
            }
        }

        float Corner(SampleJob current,int index,int x,int z)
        {
            if(current.Sampled[index])return current.Corners[index];
            current.Sampled[index]=true;
            return current.Corners[index]=terrain.Sample(x,z);
        }

        // The render surfaces can trail the solver, especially just after a pour.
        // Finish queued terrain and pours, then snapshot between ticks on the worker.
        public WaterFrame[] CaptureSave()
        {
            if(stopped)throw new ObjectDisposedException(nameof(WaterWorld));
            if(!authoritative)throw new InvalidOperationException("Only the host can save water.");
            SampleTerrain(long.MaxValue,true);
            var capture=new TaskCompletionSource<WaterFrame[]>();
            Submit(()=>
            {
                try {capture.SetResult(solver.CaptureSave());}
                catch(Exception error){capture.SetException(error);}
            });
            if(!capture.Task.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("The water simulation did not finish saving.");
            return capture.Task.Result;
        }

        internal bool SaveTerrainReady=>farmEdits.Count==0&&job==null&&sampling.Count==0&&needed.IsEmpty;

        internal Task WriteSave(GameSaves.PendingWrite save)
        {
            if(stopped)throw new ObjectDisposedException(nameof(WaterWorld));
            if(!authoritative)throw new InvalidOperationException("Only the host can save water.");
            var result=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Submit(()=>{
                try {save.Write(solver.WriteSave);result.SetResult(true);}
                catch(Exception error){result.SetException(error);}
            });
            return result.Task;
        }

        public WaterFrame[] Export()
        {
            var frames=new WaterFrame[surfaces.Count];
            int i=0;
            foreach(var (key,surface) in surfaces)
                frames[i++]=surface.Frame??WaterFrame.Pack(key,surface.Bed,surface.Depth);
            return frames;
        }

        public void Receive(WaterFrame frame)
        {
            if(authoritative||frame==null||!frame.Key.InBounds(TilesPerSide))return;
            if(!remotePending.ContainsKey(frame.Key))remoteOrder.Enqueue(frame.Key);
            remotePending[frame.Key]=frame;
        }

        public void SetAuthority(bool value)
        {
            if(authoritative==value)return;
            WaterFrame[] snapshot=value?Export():null;
            authoritative=value;
            Replace(snapshot);
        }

        public void Replace(WaterFrame[] frames)
        {
            int epoch=++revision;
            while(farmEdits.TryDequeue(out var edit))edit.Dispose();
            sampling.Clear();queued.Clear();known.Clear();restored.Clear();sources.Clear();pendingPours.Clear();job=null;
            surfaces.Clear();remotePending.Clear();remoteOrder.Clear();
            int tileCount=TilesPerSide;
            Submit(()=>{solver.Clear();solver.TilesPerSide=tileCount;workerSurfaces.Clear();workerSurfaceOrder.Clear();workerRevision=epoch;});
            Reset?.Invoke();
            if(frames==null)return;
            foreach(WaterFrame frame in frames)
            {
                if(frame==null||!frame.Key.InBounds(TilesPerSide)||!frame.Unpack(out var bed,out var depth))continue;
                var surface=new Surface(bed,depth,frame);
                surfaces[frame.Key]=surface;Changed?.Invoke(frame.Key);
                if(authoritative){restored[frame.Key]=surface;Request(frame.Key);}
            }
        }

        public void Dispose()
        {
            terrain.Changed-=TerrainEdited;
            Clock.SpeedChanged-=WakeWorker;
            stopped=true;
            try {signal.Set();}
            catch(ObjectDisposedException) {}
        }
    }
}
