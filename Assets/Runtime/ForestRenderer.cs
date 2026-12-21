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
            public readonly int X,Z,Step;
            public readonly float Distance;
            public Request(Mesh land,Vector3 corner,int x,int z,int step,float distance)
            {Land=land;Corner=corner;X=x;Z=z;Step=step;Distance=distance;}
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
        readonly Mesh group;
        readonly Material canopy;
        readonly Crown[] crowns=new Crown[CrownCapacity];
        readonly GraphicsBuffer buffer;
        readonly Dictionary<(int,int),ForestPatch> patches=new();
        readonly List<(int,int)> stale=new();
        readonly List<Request> queue=new();
        readonly List<Vector3> vertices=new();
        readonly List<Vector2> blend=new();
        readonly Plane[] planes=new Plane[6];
        RenderParams parameters;
        MapPoint origin;
        Vector3 eye;
        float projection,range,horizon,threshold;
        int budget,frame,crownCount,groupLimit;
        bool fine;
        public int Count {get;private set;}
        public int Groups {get;private set;}
        public int Triangles {get;private set;}
        public int Draws {get;private set;}
        public int Shadows {get;private set;}
        public bool Pending {get;private set;}

        public ForestRenderer(TerrainMap map,WaterWorld water)
        {
            this.map=map;
            this.water=water;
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
                sizes[model]=levels[0].Mesh.bounds.size;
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

        public void Invalidate(TerrainMap.SampleArea area)
        {
            stale.Clear();
            foreach(var id in patches.Keys)
                if(area.Overlaps(id.Item1-2,id.Item2-2,N+4))stale.Add(id);
            foreach(var id in stale)patches.Remove(id);
        }

        public void Reset()
        {
            patches.Clear();
            Count=Groups=Triangles=Draws=Shadows=0;
            Pending=false;
        }

        public void Begin(Camera view,MapPoint renderOrigin,float distance,bool high)
        {
            frame++;
            fine=high;
            origin=renderOrigin;
            eye=view.transform.position;
            GeometryUtility.CalculateFrustumPlanes(view,planes);
            projection=.5f*view.pixelHeight/Mathf.Tan(.5f*view.fieldOfView*Mathf.Deg2Rad);
            float screen=Mathf.Clamp(projection/1180,.65f,1.1f);
            horizon=(fine?3930:2950)*screen;
            threshold=(fine?1510:1040)*screen;
            range=distance;
            parameters=new RenderParams(shadow.Material){camera=view,shadowCastingMode=ShadowCastingMode.Off,
                receiveShadows=false,lightProbeUsage=LightProbeUsage.Off};
            Count=Groups=Triangles=Draws=Shadows=crownCount=0;
            Pending=false;
            budget=fine?1750000:820000;
            groupLimit=fine?CrownCapacity:40960;
            queue.Clear();
        }

        public void Submit(int sx,int sz,int step,Mesh land)
        {
            Vector3 anchor=new MapPoint(sx*TerrainMap.Spacing,sz*TerrainMap.Spacing).RelativeTo(origin);
            var bounds=land.bounds;
            bounds.center+=anchor;
            bounds.Expand(72);
            if(bounds.SqrDistance(eye)>horizon*horizon||!GeometryUtility.TestPlanesAABB(planes,bounds))return;
            float w=Unit*N;
            var extent=new Vector3(w+45,bounds.size.y,w+45);
            int end=step*TerrainMap.TileResolution;
            for(int z=0;z<end;z+=N)
            for(int x=0;x<end;x+=N)
            {
                var corner=anchor+new Vector3(x*Unit,0,z*Unit);
                var center=corner+new Vector3(w*.5f,bounds.center.y,w*.5f);
                var box=new Bounds(center,extent);
                float d=box.SqrDistance(eye);
                if(d<horizon*horizon&&GeometryUtility.TestPlanesAABB(planes,box))
                    queue.Add(new Request(land,corner,sx+x,sz+z,step,d));
            }
        }

        public void Draw()
        {
            queue.Sort();
            Mesh last=null;
            int added=0;
            long end=System.Diagnostics.Stopwatch.GetTimestamp()+System.Diagnostics.Stopwatch.Frequency/750;
            foreach(var request in queue)
            {
                var id=(request.X,request.Z);
                if(!patches.TryGetValue(id,out var patch))
                {
                    // Bound planting work per frame, even after a teleport.
                    if(added>=8||added>=1&&System.Diagnostics.Stopwatch.GetTimestamp()>end)
                    {Pending=true;continue;}
                    patch=new ForestPatch(map,request.X,request.Z,sizes);
                    patches.Add(id,patch);added++;
                }
                patch.LastFrame=frame;
                if(patch.Plants.Count==0)continue;
                if(patch.Surface!=request.Land)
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
                }
                float morph=Mathf.SmoothStep(0,1,(range/(8*TerrainMap.TileResolution*request.Step*Unit)-.78f)/.22f);
                Emit(patch,request.Corner,morph);
            }
            foreach(var levels in models)
                foreach(var batch in levels)Flush(batch);
            Flush(shadow);
            if(crownCount>0)
            {
                Groups=(crownCount+GroupSize-1)/GroupSize;
                int used=Groups*GroupSize;
                Array.Clear(crowns,crownCount,used-crownCount);
                buffer.SetData(crowns,0,0,used);
                parameters.material=canopy;
                parameters.worldBounds=new Bounds(eye,Vector3.one*(2*horizon+128));
                Graphics.RenderMeshPrimitives(parameters,group,0,Groups);
                Draws++;
            }
            if(frame%24!=0)return;
            stale.Clear();
            foreach(var pair in patches)
                if(frame-pair.Value.LastFrame>120)stale.Add(pair.Key);
            foreach(var id in stale)patches.Remove(id);
        }

        void Emit(ForestPatch patch,Vector3 corner,float morph)
        {
            const int side=WaterFlow.Side;
            // A forest patch fits in exactly one simulation page. Only visit
            // the live water samples for patches with an active or saved page.
            bool active=water!=null&&water.Surfaces.ContainsKey(new WaterFlow.TileKey(patch.X/side,patch.Z/side));
            foreach(var stand in patch.Stands)
            {
                float limit=threshold*stand.Switch;
                for(int i=stand.Start;i<stand.End;i++)
                {
                    var tree=patch.Plants[i];
                    int model=tree.Model;
                    Vector3 root=corner+tree.Root;
                    root.y+=tree.Blend*morph;
                    float d2=(root-eye).sqrMagnitude;
                    bool small=model>=64;
                    if(d2>=horizon*horizon||small&&d2>340*340||root.y<.35f||tree.Normal.y<.78f)continue;
                    Vector3 size=Vector3.Scale(sizes[model],tree.Scale);
                    float projected=tree.Span*projection;
                    if(projected*projected<d2*(small?36:1))continue;
                    Vector3 center=root;center.y+=size.y*.5f;
                    if(!Visible(center,tree.Span))continue;
                    if(active&&float.IsFinite(TerrainSession.SurfaceAt(map,water.Surfaces,
                        new MapPoint(patch.X*TerrainMap.Spacing+tree.Root.x,patch.Z*TerrainMap.Spacing+tree.Root.z),false)))continue;
                    float distance=Mathf.Sqrt(d2);
                    float pixels=projected/Math.Max(1,distance);
                    if(!small&&buffer!=null&&distance>limit&&model/4!=7)
                    {
                        if(crownCount>=groupLimit)continue;
                        float edge=Mathf.SmoothStep(0,1,(horizon*(.5f+.43f*stand.Switch)-distance)/(.26f*horizon));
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
                            Shape=new Vector4(size.x*edge,size.z*edge,model>=32&&model<52?1:0,tree.Turn.y)};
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
                    if(!small&&pixels>23&&distance<390&&Shadows<(fine?480:220)&&Triangles+batch.Cost+2<=budget)
                    {
                        float width=Math.Max(size.x,size.z);
                        float shade=Mathf.SmoothStep(0,1,(390-distance)/120);
                        var tangent=Quaternion.FromToRotation(Vector3.up,tree.Normal);
                        var foot=root+tree.Normal*.035f+tangent*new Vector3(width*.19f,0,-width*.1f);
                        Add(shadow,Matrix4x4.TRS(foot,tangent*Quaternion.Euler(0,29,0),
                            new Vector3(width*2.12f*shade,1,width*1.68f*shade)));
                        Shadows++;
                    }
                    float sink=small?.028f:.14f;
                    Add(batch,Matrix4x4.TRS(root-Vector3.up*sink,rotation,tree.Scale*fade));
                    if(!small)Count++;
                }
            }
        }

        bool Visible(Vector3 center,float radius)
        {
            foreach(var plane in planes)if(plane.GetDistanceToPoint(center)<-radius)return false;
            return true;
        }

        void Add(Batch batch,Matrix4x4 transform)
        {
            batch.Matrices.Add(transform);
            Triangles+=batch.Cost;
            if(batch.Matrices.Count==BatchSize)Flush(batch);
        }
        void Flush(Batch batch)
        {
            if(batch.Matrices.Count==0)return;
            parameters.material=batch.Material;
            Graphics.RenderMeshInstanced(parameters,batch.Mesh,0,batch.Matrices);
            batch.Matrices.Clear();
            Draws++;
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
            buffer?.Dispose();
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
