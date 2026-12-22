using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectCounty.Foundation
{
    internal sealed class ForestRenderer : IDisposable
    {
        const int BatchSize=480;
        const int N=ForestPatch.Size;
        const float Unit=(float)TerrainMap.Spacing;
        const int CrownCapacity=81920;
        const int GroupSize=16;

        sealed class Batch
        {
            public readonly Mesh Mesh;
            public readonly Material Material;
            public readonly int Cost;
            public readonly List<Matrix4x4> Matrices=new();
            public List<Matrix4x4> Casters;
            public MaterialPropertyBlock Properties;
            public Batch(Mesh mesh,Material material)
            {
                Mesh=mesh;Material=material;
                Cost=(int)mesh.GetIndexCount(0)/3;
            }
        }

        readonly struct Request : IComparable<Request>
        {
            public readonly Mesh Land;
            public readonly Vector3 Corner;
            public readonly int X,Z,Step,Build;
            public readonly float Distance;
            public readonly int ClipPlanes;
            public Request(Mesh land,Vector3 corner,int x,int z,int step,float distance,int clipPlanes,int build)
            {ClipPlanes=clipPlanes;Land=land;Corner=corner;X=x;Z=z;Step=step;Distance=distance;Build=build;}
            public int CompareTo(Request other)
            {
                int d=Distance.CompareTo(other.Distance);
                if(d!=0)return d;
                return X!=other.X?X.CompareTo(other.X):Z.CompareTo(other.Z);
            }
        }

        struct Crown
        {
            public Vector4 Center,Shape;
        }
        readonly TerrainMap map;
        readonly WaterWorld water;
        readonly Batch[][] models=new Batch[128][];
        readonly Vector3[] sizes=new Vector3[128];
        readonly Batch shadow;
        readonly ForestSun sun=new();
        readonly List<Batch> casting=new();
        int sunDraws;
        public int SunTriangles {get;private set;}
        public int Casters {get;private set;}
        readonly Mesh group;
        readonly Material canopy;
        readonly Crown[] crowns=new Crown[CrownCapacity];
        readonly GraphicsBuffer buffer;
        const int PatchLimit=1024;
        readonly Dictionary<(int,int),(ForestPatch patch,int build)> patches=new();
        readonly List<(int,int)> stale=new();
        readonly List<Request> queue=new(),drawn=new();
        readonly List<(int x,int z)> waiting=new();
        readonly HashSet<(int,int)> dirty=new(),recut=new(),wanted=new();
        ForestStream stream;
        Vector3 focus;
        Matrix4x4 cameraMatrix;
        bool reusable;
        readonly List<Vector3> vertices=new();
        readonly List<Vector2> blend=new();
        readonly Plane[] planes=new Plane[6];
        RenderParams parameters;
        MapPoint origin;
        Vector3 eye;
        float projection,range,horizon,threshold;
        int budget,frame,crownCount,groupLimit,paused;
        bool fine;
        public int Count {get;private set;}
        public int Groups {get;private set;}
        public int Triangles {get;private set;}
        public int Draws {get;private set;}
        public int Shadows {get;private set;}
        public int PendingPatches {get;private set;}
        public int CachedPatches=>patches.Count;
        public int CanopyCount=>crownCount;

        public ForestRenderer(TerrainMap map,WaterWorld water)
        {
            this.map=map;
            this.water=water;
            if(water!=null){water.Changed+=WaterChanged;water.Reset+=ClearDraws;}
            Shader.SetGlobalTexture("_ForestBarkNormal",Resources.Load<Texture2D>("CountyForest/BarkNormal"));
            var leaves=Resources.Load<Material>("CountyForest/Canopy");
            var palm=Resources.Load<Material>("CountyForest/Palm");
            var bark=Resources.Load<Material>("CountyForest/Timber");
            for(int model=0;model<models.Length;model++)
            {
                string id=$"CountyForest/MC_{(char)('A'+model/32)}{model/4%8+1:D2}_{model%4+1:D2}";
                var levels=models[model]=new Batch[model<64?4:3];
                for(int lod=0;lod<levels.Length;lod++)
                {
                    var material=lod>=2||model>=72?bark:model/4==13?palm:leaves;
                    levels[lod]=new Batch(Resources.Load<Mesh>(id+"_LOD"+lod),material);
                }
                var size=sizes[model]=levels[0].Mesh.bounds.size;
                // All detail levels of a model share one crown envelope.
                var props=new MaterialPropertyBlock();
                float middle=model/4==13?.86f:model>=32&&model<52?.56f:.67f;
                props.SetVector("_ForestShape",new Vector4(2/size.x,1/size.y,2/size.z,middle));
                foreach(var level in levels)level.Properties=props;
            }
            shadow=new Batch(new Mesh{name="Tree contact",vertices=new[]{
                new Vector3(-.5f,0,-.5f),new Vector3(-.5f,0,.5f),new Vector3(.5f,0,.5f),new Vector3(.5f,0,-.5f)},
                triangles=new[]{0,1,2,0,2,3}},Resources.Load<Material>("GroundContact"));
            if(SystemInfo.graphicsShaderLevel<45)return;
            canopy=new Material(Resources.Load<Shader>("CountyCanopy"));
            group=CreateGroup();
            buffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,CrownCapacity,32);
            canopy.SetBuffer("_Crowns",buffer);
        }

        void ClearDraws()=>reusable=false;
        void WaterChanged(WaterFlow.TileKey key)=>ClearDraws();

        public void Invalidate(TerrainMap.SampleArea area)
        {
            // Keep each patch drawable until its replacement is complete.
            // Multiple notifications for the same road coalesce in recut.
            foreach(var id in patches.Keys)
                if(area.Overlaps(id.Item1-2,id.Item2-2,N+4))
                {
                    dirty.Add(id);recut.Add(id);
                    reusable=false;
                }
        }

        public void Pause()
        {
            sun.Disable();
            SunTriangles=Casters=Count=Groups=Triangles=Draws=Shadows=crownCount=PendingPatches=0;
            reusable=false;
            // A brief zoom out keeps the return trip warm. A long stay at
            // regional scale releases the old growth jobs and their maps.
            if(++paused==240)ReleasePatches();
        }

        public void Reset()
        {
            ReleasePatches();
            Pause();
        }

        void ReleasePatches()
        {
            // Any unfinished jobs own only their original world's immutable
            // inputs. Discard the queue so they cannot publish after a load.
            stream=null;
            dirty.Clear();recut.Clear();patches.Clear();drawn.Clear();queue.Clear();
        }

        public void Begin(Camera view,MapPoint renderOrigin,MapPoint target,float distance,bool high)
        {
            paused=0;
            var matrix=view.projectionMatrix*view.worldToCameraMatrix;
            float pixels=.5f*view.pixelHeight/Mathf.Tan(.5f*view.fieldOfView*Mathf.Deg2Rad);
            reusable&=origin.X==renderOrigin.X&&origin.Z==renderOrigin.Z&&fine==high&&range==distance&&
                projection==pixels&&cameraMatrix.Equals(matrix);
            cameraMatrix=matrix;
            focus=target.RelativeTo(renderOrigin);
            frame++;
            fine=high;
            origin=renderOrigin;
            eye=view.transform.position;
            sun.Begin(eye,view.transform.forward,origin,distance,high);
            GeometryUtility.CalculateFrustumPlanes(view,planes);
            projection=pixels;
            float screen=Mathf.Clamp(projection/1180,.65f,1.1f);
            horizon=(fine?3930:2950)*screen;
            threshold=(fine?1510:1040)*screen;
            range=distance;
            parameters=new RenderParams(shadow.Material){camera=view,shadowCastingMode=ShadowCastingMode.Off,
                receiveShadows=false,lightProbeUsage=LightProbeUsage.Off};
            Draws=0;
            PendingPatches=0;
            budget=fine?1750000:820000;
            groupLimit=fine?CrownCapacity:40960;
            queue.Clear();
        }

        public void Submit(int sx,int sz,int step,Mesh land,int build)
        {
            Vector3 anchor=new MapPoint(sx*TerrainMap.Spacing,sz*TerrainMap.Spacing).RelativeTo(origin);
            var bounds=land.bounds;
            bounds.center+=anchor;
            // A tree outside the camera can still cast into the near view.
            bounds.Expand(sun.Active?136:72);
            if(bounds.SqrDistance(eye)>horizon*horizon||!GeometryUtility.TestPlanesAABB(planes,bounds))return;
            float w=Unit*N;
            var extent=new Vector3(w+45,bounds.size.y,w+45);
            int end=step*TerrainMap.TileResolution;
            int Start(float offset)=>Math.Max(0,(int)((offset-horizon-32)/w)*N);
            int End(float offset)=>Math.Min(end,((int)((offset+horizon+32)/w)+1)*N);
            var delta=eye-anchor;
            int x0=Start(delta.x),x1=End(delta.x),z1=End(delta.z);
            for(int z=Start(delta.z);z<z1;z+=N)
            for(int x=x0;x<x1;x+=N)
            {
                var corner=anchor+new Vector3(x*Unit,0,z*Unit);
                var center=corner+new Vector3(w*.5f,bounds.center.y,w*.5f);
                var box=new Bounds(center,extent);
                float d=box.SqrDistance(eye);
                if(d>=horizon*horizon)continue;
                int mask=ClipPlanes(center,box.extents);
                if(mask>=0)queue.Add(new Request(land,corner,sx+x,sz+z,step,d,mask,build));
            }
        }

        // Prioritize the place the user is looking at when populating the
        // cache. Keep the original nearest-first order for spending triangles.
        float Priority((int x,int z) key)
        {
            float dx=(float)((key.x+N/2)*TerrainMap.Spacing-origin.X);
            float dz=(float)((key.z+N/2)*TerrainMap.Spacing-origin.Z);
            float x=dx-focus.x,z=dz-focus.z;
            dx-=eye.x;dz-=eye.z;
            return x*x+z*z+.22f*(dx*dx+dz*dz);
        }

        void Populate()
        {
            waiting.Clear();wanted.Clear();
            foreach(var request in queue)
            {
                var id=(request.X,request.Z);
                if(patches.TryGetValue(id,out var cached))
                {
                    var patch=cached.patch;
                    patch.LastFrame=frame;
                    if(!dirty.Contains(id))continue;
                    // Hide only newly blocked roots right away, before even
                    // one frame can draw them through a road or a building.
                    if(recut.Remove(id))patch.CullOccupied(map);
                }
                waiting.Add(id);wanted.Add(id);
            }
            stream?.Collect();
            if(waiting.Count==0)
            {
                stream?.Dispatch(waiting,wanted);
                return;
            }
            stream??=new ForestStream(map.World,sizes);
            waiting.Sort((a,b)=>Priority(a).CompareTo(Priority(b)));
            stream.Dispatch(waiting,wanted);
            // Filtering and projecting are independent of the time already
            // spent emitting visible geometry. Never wait for a worker here.
            long end=System.Diagnostics.Stopwatch.GetTimestamp()+System.Diagnostics.Stopwatch.Frequency/600;
            int added=0;
            foreach(var id in waiting)
            {
                if(!stream.Take(id,out var patch))continue;
                patch.ApplyLandUse(map,sizes);
                patch.LastFrame=frame;
                patches[id]=(patch,0);dirty.Remove(id);
                added++;
                if(added>=32||System.Diagnostics.Stopwatch.GetTimestamp()>end)break;
            }
            PendingPatches=waiting.Count-added;
        }

        bool SameSurface()
        {
            if(!reusable||queue.Count!=drawn.Count)return false;
            for(int i=0;i<queue.Count;i++)
            {
                var a=queue[i];var b=drawn[i];
                if(a.X!=b.X||a.Z!=b.Z||a.Build!=b.Build||a.Land!=b.Land)return false;
            }
            return true;
        }

        public void Draw()
        {
            queue.Sort();
            if(SameSurface())
            {
                // Re-submit the same GPU batches when only the simulation or
                // UI changed. This avoids revisiting every tree while at rest.
                foreach(var r in queue)patches[(r.X,r.Z)].patch.LastFrame=frame;
                SubmitBatches(false);
                Trim();
                return;
            }
            Populate();
            SunTriangles=Casters=sunDraws=Count=Groups=Triangles=Shadows=crownCount=0;
            foreach(var batch in casting)batch.Casters.Clear();
            casting.Clear();
            foreach(var levels in models)
                foreach(var batch in levels)batch.Matrices.Clear();
            shadow.Matrices.Clear();
            Mesh last=null;
            foreach(var request in queue)
            {
                var id=(request.X,request.Z);
                if(!patches.TryGetValue(id,out var cached)||cached.patch.Plants.Count==0)continue;
                var patch=cached.patch;
                // A mesh can return to the pool and later cover this patch
                // again with a different grade or seam. Reproject its roots.
                if(cached.build!=request.Build||patch.Surface!=request.Land)
                {
                    if(last!=request.Land)
                    {
                        last=request.Land;
                        last.GetVertices(vertices);last.GetUVs(1,blend);
                    }
                    int side=TerrainMap.TileResolution*request.Step;
                    patch.Project(request.X/side*side,request.Z/side*side,request.Step,
                        request.Step==1&&map.World?.Recipe.version>=15,vertices,blend);
                    patch.Surface=request.Land;
                    patches[id]=(patch,request.Build);
                }
                float morph=Mathf.SmoothStep(0,1,(range/(8*TerrainMap.TileResolution*request.Step*Unit)-.78f)/.22f);
                Emit(patch,request.Corner,morph,request.ClipPlanes);
            }
            reusable=PendingPatches==0;
            drawn.Clear();
            if(reusable)drawn.AddRange(queue);
            SubmitBatches(true);
            Trim();
        }

        void SubmitBatches(bool upload)
        {
            if(sun.Active&&Casters>0)
            {
                if(upload)
                {
                    sun.Record();
                    foreach(var b in casting)sunDraws+=sun.Cast(b.Mesh,b.Material,b.Casters);
                }
                sun.Draw();
                Draws+=sunDraws;
            }
            else sun.Disable();
            foreach(var levels in models)
                foreach(var batch in levels)Flush(batch);
            Flush(shadow);
            if(crownCount==0)return;
            Groups=(crownCount+GroupSize-1)/GroupSize;
            if(upload)
            {
                int used=Groups*GroupSize;
                Array.Clear(crowns,crownCount,used-crownCount);
                buffer.SetData(crowns,0,0,used);
            }
            parameters.matProps=null;
            parameters.material=canopy;
            parameters.worldBounds=new Bounds(eye,Vector3.one*(2*horizon+128));
            Graphics.RenderMeshPrimitives(parameters,group,0,Groups);
            Draws++;
        }

        void Trim()
        {
            // The active frustum is already bounded by the fixed horizon.
            // Never evict a visible patch to satisfy the travel cache.
            bool pressure=patches.Count>Math.Max(PatchLimit,queue.Count);
            if(!pressure&&frame%24!=0)return;
            stale.Clear();
            foreach(var pair in patches)
            {
                int age=frame-pair.Value.patch.LastFrame;
                if(age>240||patches.Count>900&&age>24||pressure&&age>0)stale.Add(pair.Key);
            }
            if(pressure)stale.Sort((a,b)=>patches[a].patch.LastFrame.CompareTo(patches[b].patch.LastFrame));
            foreach(var id in stale)
            {
                if(pressure&&patches.Count<=PatchLimit-64&&frame-patches[id].patch.LastFrame<=24)break;
                patches.Remove(id);dirty.Remove(id);recut.Remove(id);
            }
        }

        void Emit(ForestPatch patch,Vector3 corner,float morph,int clipPlanes)
        {
            const int side=WaterFlow.Side;
            // A forest patch fits in exactly one simulation page. Only visit
            // the live water samples for patches with an active or saved page.
            bool active=water!=null&&water.Surfaces.ContainsKey(new WaterFlow.TileKey(patch.X/side,patch.Z/side));
            foreach(var stand in patch.Stands)
            {
                float limit=threshold*stand.Switch;
                float outer=horizon*(.5f+.43f*stand.Switch);
                for(int i=stand.Start;i<stand.End;i++)
                {
                    var tree=patch.Plants[i];
                    int model=tree.Model;
                    Vector3 root=corner+tree.Root;
                    root.y+=tree.Blend*morph;
                    float d2=(root-eye).sqrMagnitude;
                    bool small=model>=64;
                    if(d2>=horizon*horizon||small&&d2>340*340||root.y<.35f||tree.Normal.y<.78f)continue;
                    bool grouped=!small&&buffer!=null&&d2>limit*limit&&model/4!=7;
                    if(grouped&&(crownCount>=groupLimit||d2>=outer*outer))continue;
                    Vector3 size=Vector3.Scale(sizes[model],tree.Scale);
                    float projected=tree.Span*projection;
                    if(projected*projected<d2*(small?36:1))continue;
                    Vector3 center=root;center.y+=size.y*.5f;
                    bool cast=sun.Active&&model<72&&d2<550*550&&sun.Contains(center,tree.Span);
                    bool visible=clipPlanes==0||Visible(center,tree.Span,clipPlanes);
                    if(!visible&&!cast)continue;
                    if(active&&float.IsFinite(TerrainSession.SurfaceAt(map,water.Surfaces,
                        new MapPoint(patch.X*TerrainMap.Spacing+tree.Root.x,patch.Z*TerrainMap.Spacing+tree.Root.z),false)))continue;
                    float distance=Mathf.Sqrt(d2);
                    float pixels=projected/Math.Max(1,distance);
                    if(grouped)
                    {
                        float edge=Mathf.SmoothStep(0,1,(outer-distance)/(.26f*horizon));
                        if(edge<=0)continue;
                        // Pack only surviving crowns. No group can fill a gap
                        // left by a river, divided field, road or brush edit.
                        if(crownCount%GroupSize==0)
                        {
                            if(Triangles+GroupSize*8>budget)continue;
                            Triangles+=GroupSize*8;
                        }
                        crowns[crownCount++]=new Crown{
                            Center=new Vector4(root.x,root.y,root.z,size.y*edge),
                            Shape=new Vector4(size.x*edge,size.z*edge,model>=32&&model<52?1:0,tree.Turn.w<0?-tree.Turn.y:tree.Turn.y)};
                        continue;
                    }
                    float detail=pixels*(fine?1:.63f);
                    int lod=small?(detail>=76?0:detail>=24?1:2):
                        detail>=168?0:detail>=64?1:detail>=19?2:3;
                    var levels=models[model];
                    while(lod<levels.Length-1&&Triangles+levels[lod].Cost>budget)lod++;
                    var batch=levels[lod];
                    if(Triangles+batch.Cost>budget)continue;
                    float fade=small?Mathf.SmoothStep(0,1,(pixels-6)/5)*Mathf.SmoothStep(0,1,(340-distance)/80):
                        Mathf.SmoothStep(0,1,(pixels-1)/2)*Mathf.SmoothStep(0,1,(horizon-distance)/(horizon*.2f));
                    var rotation=tree.Turn;
                    if(small)
                    {
                        bool log=model>=100&&model<104||model>=112;
                        var up=log?tree.Normal:Vector3.Lerp(Vector3.up,tree.Normal,.38f).normalized;
                        rotation=Quaternion.FromToRotation(Vector3.up,up)*rotation;
                    }
                    float sink=small?.028f:.14f;
                    var matrix=Matrix4x4.TRS(root-Vector3.up*sink,rotation,tree.Scale*fade);
                    if(cast)
                    {
                        // Close leaves self-shadow with their actual cutouts.
                        // For smaller trees use the lighter cutout mesh, never
                        // render a solid silhouette across the holes in a crown.
                        var caster=levels[lod==0&&distance<(fine?54:34)?0:1];
                        if(SunTriangles+caster.Cost<=sun.CostLimit&&Triangles+batch.Cost+caster.Cost<=budget)
                        {
                            caster.Casters??=new List<Matrix4x4>();
                            if(caster.Casters.Count==0)casting.Add(caster);
                            caster.Casters.Add(matrix);
                            SunTriangles+=caster.Cost;Triangles+=caster.Cost;Casters++;
                        }
                    }
                    if(!visible)continue;
                    if(!small&&pixels>23&&distance<390&&Shadows<(fine?480:220)&&Triangles+batch.Cost+2<=budget)
                    {
                        float width=Math.Max(size.x,size.z);
                        float shade=Mathf.SmoothStep(0,1,(390-distance)/120);
                        // Keep a small contact patch at the root. Distant
                        // crowns retain the cheaper broad ground shade.
                        float footprint=Mathf.SmoothStep(.32f,1,(distance-48)/145);
                        width*=footprint;
                        var tangent=Quaternion.FromToRotation(Vector3.up,tree.Normal);
                        var foot=root+tree.Normal*.035f+tangent*new Vector3(width*.19f,0,-width*.1f);
                        Add(shadow,Matrix4x4.TRS(foot,tangent*Quaternion.Euler(0,29,0),
                            new Vector3(width*2.12f*shade,1,width*1.68f*shade)));
                        Shadows++;
                    }
                    Add(batch,matrix);
                    if(!small)Count++;
                }
            }
        }

        // Use the expanded patch bounds once. Only test individual crowns
        // against planes that actually intersect their patch.
        int ClipPlanes(Vector3 center,Vector3 half)
        {
            int mask=0;
            for(int i=0;i<planes.Length;i++)
            {
                var plane=planes[i];var n=plane.normal;
                float span=Mathf.Abs(n.x)*half.x+Mathf.Abs(n.y)*half.y+Mathf.Abs(n.z)*half.z;
                float d=plane.GetDistanceToPoint(center);
                if(d<-span&&(!sun.Active||d<-span-32))return -1;
                if(d<span)mask|=1<<i;
            }
            return mask;
        }

        bool Visible(Vector3 center,float radius,int mask)
        {
            for(int i=0;i<planes.Length;i++)
                if((mask&(1<<i))!=0&&planes[i].GetDistanceToPoint(center)<-radius)return false;
            return true;
        }

        void Add(Batch batch,Matrix4x4 transform)
        {
            batch.Matrices.Add(transform);
            Triangles+=batch.Cost;
        }
        void Flush(Batch batch)
        {
            if(batch.Matrices.Count==0)return;
            parameters.material=batch.Material;
            parameters.matProps=batch.Properties;
            for(int start=0;start<batch.Matrices.Count;start+=BatchSize)
            {
                int count=Math.Min(BatchSize,batch.Matrices.Count-start);
                Graphics.RenderMeshInstanced(parameters,batch.Mesh,0,batch.Matrices,count,start);
                Draws++;
            }
        }

        // Six vertices per crown. The per-frame buffer supplies actual stem
        // positions and crown dimensions from the same library as close trees.
        static Mesh CreateGroup()
        {
            var vertices=new List<Vector3>();
            var triangles=new List<int>();
            for(int i=0;i<GroupSize;i++)
            {
                int a=vertices.Count;
                vertices.Add(Vector3.up);
                vertices.Add(Vector3.zero);
                vertices.Add(new Vector3(-.48f,.62f,-.24f));
                vertices.Add(new Vector3(-.23f,.53f,.48f));
                vertices.Add(new Vector3(.5f,.59f,.29f));
                vertices.Add(new Vector3(.25f,.48f,-.48f));
                for(int j=0;j<4;j++)
                {
                    int b=a+2+j,c=a+2+(j+1)%4;
                    triangles.Add(a);triangles.Add(b);triangles.Add(c);
                    triangles.Add(a+1);triangles.Add(c);triangles.Add(b);
                }
            }
            var mesh=new Mesh{name="Shared canopy crowns"};
            mesh.SetVertices(vertices);mesh.SetTriangles(triangles,0);
            mesh.RecalculateNormals();
            return mesh;
        }
        public void Dispose()
        {
            if(water!=null){water.Changed-=WaterChanged;water.Reset-=ClearDraws;}
            Reset();
            sun.Dispose();buffer?.Dispose();
            Destroy(canopy);Destroy(group);Destroy(shadow.Mesh);
            static void Destroy(UnityEngine.Object obj)
            {
                if(!obj)return;
                if(Application.isPlaying)UnityEngine.Object.Destroy(obj);
                else UnityEngine.Object.DestroyImmediate(obj);
            }
        }
    }
}
