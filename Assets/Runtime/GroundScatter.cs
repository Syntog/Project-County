using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectCounty.Foundation
{
    // Close ground cover lives on the finest visible surface only. There are
    // no per-object transforms, colliders, saved entities or far-view meshes.
    internal sealed class GroundScatter
    {
        const int N=TerrainMap.TileResolution;
        const float Spacing=(float)TerrainMap.Spacing;
        const int BatchSize=512;
        enum Kind
        {
            Stone,Erratic,Granite,Sandstone,Basalt,Talus,Outcrop,Shelf,
            Prairie,Switchgrass,Flowers,Cattails,Sedge,Dune,Gravel,Litter
        }

        sealed class Batch
        {
            public readonly Mesh Mesh;
            public readonly int Triangles;
            public readonly List<Matrix4x4> Transforms=new();
            public Batch(string id)
            {
                Mesh=Resources.Load<Mesh>("CountyGround/"+id);
                Triangles=(int)Mesh.GetIndexCount(0)/3;
            }
        }

        internal readonly struct Item
        {
            public readonly Vector3 Position,Normal;
            public readonly Quaternion Rotation;
            public readonly float Scale;
            public readonly int Model;
            public Item(Vector3 position,Vector3 normal,Quaternion rotation,float size,int model)
            {Position=position;Normal=normal;Rotation=rotation;Scale=size;Model=model;}
        }
        internal sealed class Patch
        {
            public readonly List<Item> Items=new();
        }

        readonly TerrainMap map;
        readonly Material material,contact;
        internal readonly Mesh Footprint;
        readonly List<Matrix4x4> shadows=new();
        readonly List<(Item item,Vector3 point,float distance)>[] visible=new List<(Item,Vector3,float)>[16];
        readonly Batch[][] models=new Batch[64][];
        readonly float[] spans=new float[64];
        readonly List<Vector3> positions=new(),work=new();
        readonly List<Vector4> masks=new();
        readonly List<Color32> colors=new();
        readonly Plane[] planes=new Plane[6];
        RenderParams parameters,shade;
        MapPoint origin;
        Vector3 eye;
        float projection;
        int remaining;
        public int Count {get;private set;}
        public int Triangles {get;private set;}

        internal GroundScatter(TerrainMap map)
        {
            this.map=map;
            material=Resources.Load<Material>("CountyGround/Field");
            contact=Resources.Load<Material>("GroundContact");
            Footprint=new Mesh{name="Ground contact",vertices=new[]{
                new Vector3(-.5f,0,-.5f),new Vector3(-.5f,0,.5f),new Vector3(.5f,0,-.5f),new Vector3(.5f,0,.5f)},
                triangles=new[]{0,1,2,2,1,3}};
            for(int i=0;i<visible.Length;i++)visible[i]=new();
            for(int i=0;i<models.Length;i++)
            {
                int family=i/4;
                string id=$"MC_{(i<32?'E':'F')}{family%8+1:D2}_{i%4+1:D2}";
                int count=family==0||family>=8?2:family<5?3:4;
                var levels=models[i]=new Batch[count];
                for(int k=0;k<count;k++)levels[k]=new Batch(id+"_LOD"+k);
                var bounds=levels[0].Mesh.bounds.size;
                spans[i]=Math.Max(bounds.x,Math.Max(bounds.y,bounds.z));
            }
        }

        internal void Begin(Camera view,MapPoint renderOrigin,bool fine)
        {
            origin=renderOrigin;
            eye=view.transform.position;
            GeometryUtility.CalculateFrustumPlanes(view,planes);
            projection=.5f*view.pixelHeight/Mathf.Tan(.5f*view.fieldOfView*Mathf.Deg2Rad)*(fine?1:.65f);
            parameters=new RenderParams(material){camera=view,shadowCastingMode=ShadowCastingMode.Off,
                receiveShadows=false,lightProbeUsage=LightProbeUsage.Off};
            shade=parameters;
            shade.material=contact;
            remaining=fine?95000:42000;
            Count=Triangles=0;
        }

        internal bool InView(int sx,int sz,Mesh land,out Vector3 anchor,out float square)
        {
            anchor=new MapPoint(sx*TerrainMap.Spacing,sz*TerrainMap.Spacing).RelativeTo(origin);
            var bounds=land.bounds;
            bounds.center+=anchor;
            bounds.Expand(28);
            square=bounds.SqrDistance(eye);
            return square<=520*520&&GeometryUtility.TestPlanesAABB(planes,bounds);
        }

        internal void Submit(Vector3 anchor,Patch patch)
        {
            foreach(var item in patch.Items)
            {
                Vector3 point=anchor+item.Position;
                float square=(point-eye).sqrMagnitude;
                if(square>=520*520)continue;
                float size=spans[item.Model]*item.Scale;
                float limit=size*projection*.2f;
                if(square>limit*limit||!Visible(point,size))continue;
                float distance=Mathf.Sqrt(square);
                visible[(int)(distance/32.5f)].Add((item,point,distance));
            }
        }

        bool Visible(Vector3 p,float size)
        {
            foreach(var plane in planes)if(plane.GetDistanceToPoint(p)<-size)return false;
            return true;
        }

        // Work outward from the player. Distant fragments can never take
        // the triangle allowance away from a nearby patch of grass.
        internal void Draw()
        {
            foreach(var band in visible)
            {
                if(remaining>0)Emit(band);
                band.Clear();
            }
            foreach(var levels in models)
                foreach(var batch in levels)if(batch.Transforms.Count!=0)Flush(batch);
            if(shadows.Count>0)FlushContacts();
        }
        void Emit(List<(Item item,Vector3 point,float distance)> band)
        {
            foreach(var (item,point,distance) in band)
            {
                float size=spans[item.Model]*item.Scale;
                float pixels=size*projection/Math.Max(1,distance);
                var levels=models[item.Model];
                int lod=Math.Min(levels.Length-1,pixels>=53?0:pixels>=24?1:pixels>=11?2:3);
                var bucket=levels[lod];
                int cost=bucket.Triangles+(pixels>=9?2:0);
                if(remaining<cost)continue;
                float fade=Math.Min(Mathf.SmoothStep(0,1,(pixels-5)/4),Mathf.SmoothStep(0,1,(520-distance)/80));
                float scale=item.Scale*fade;
                bool rock=item.Model<32;
                float sink=Math.Min(.4f,size*(rock?.066f:.021f))*fade;
                bucket.Transforms.Add(Matrix4x4.TRS(point-item.Normal*sink,item.Rotation,Vector3.one*scale));
                if(bucket.Transforms.Count==BatchSize)Flush(bucket);
                if(pixels>=9)
                {
                    var b=levels[0].Mesh.bounds;
                    var rotation=rock?item.Rotation:Quaternion.FromToRotation(Vector3.up,item.Normal);
                    var contactPoint=point+item.Normal*.009f;
                    if(rock)contactPoint+=rotation*new Vector3(b.center.x,0,b.center.z)*scale;
                    var shape=rock?new Vector3(b.size.x*1.9f,1,b.size.z*1.9f):Vector3.one*spans[item.Model];
                    shadows.Add(Matrix4x4.TRS(contactPoint,rotation,shape*scale));
                    if(shadows.Count==BatchSize)FlushContacts();
                }
                remaining-=cost;
                Triangles+=cost;
                Count++;
            }
        }
        void FlushContacts()
        {
            Graphics.RenderMeshInstanced(shade,Footprint,0,shadows);
            shadows.Clear();
        }
        void Flush(Batch batch)
        {
            Graphics.RenderMeshInstanced(parameters,batch.Mesh,0,batch.Transforms);
            batch.Transforms.Clear();
        }

        // Do not consume the simulation's random sequence. Each survey cell
        // has its own repeatable clump, including across a save or origin shift.
        static float Roll(uint seed,int salt)
        {
            uint v=unchecked(seed+0x9e3779b9u*(uint)salt);
            v=unchecked((v^(v>>16))*0x7feb352du);
            v=unchecked((v^(v>>15))*0x846ca68bu);
            return (v^(v>>16))*(1f/4294967296f);
        }

        internal Patch Plant(int sx,int sz,Mesh mesh)
        {
            var patch=new Patch();
            mesh.GetVertices(positions);
            mesh.GetUVs(2,masks);
            mesh.GetUVs(3,work);
            mesh.GetColors(colors);
            const int k=N+1;
            bool islands=map.World.Recipe.type=="AR";
            for(int z=0;z<N;z++)
            for(int x=0;x<N;x++)
            {
                int a=z*k+x,m=k*k+4*N+z*N+x;
                if(work[m].sqrMagnitude>.09f||positions[m].y>8100)continue;
                uint seed=unchecked((uint)((sx+x)*374761393+(sz+z)*668265263)^map.Atlas.DetailKey);
                float cx=.08f+.84f*Roll(seed,1),cz=.08f+.84f*Roll(seed,2);
                var cover=masks[m];
                float forest=colors[m].g/255f;
                float stone=cover.z,shore=cover.w;
                float marsh=0,rock=0;
                if(map.World.Coasts!=null&&(shore>.06f||positions[m].y<6))
                {
                    double east=(sx+x+cx)*TerrainMap.Spacing,north=(sz+z+cz)*TerrainMap.Spacing;
                    var bank=map.World.Coasts.Sample(east,north);
                    if(bank.Weight>0)
                    {
                        float inland=-map.World.Shores.MainBank(east,north)*(float)map.World.CellSize;
                        // Fade out on the dry shoulder. The broader survey
                        // also covers inland flats below six metres.
                        rock=bank.Rock*bank.Weight*Mathf.Clamp01((34-inland)/25)*.64f;
                        marsh=bank.Marsh*bank.Weight*Mathf.Clamp01((66-inland)/45);
                    }
                }
                float density=.82f+.24f*shore+.18f*stone;
                if(Roll(seed,3)>density)continue;
                int count=5+(int)((10+8*shore)*Roll(seed,4));
                for(int j=0;j<count;j++)
                {
                    int salt=12+j*9;
                    float u=cx,v=cz;
                    if(j>0)
                    {
                        float dir=Roll(seed,salt)*6.283185f,r=.047f+.36f*Roll(seed,salt+1);
                        u+=Mathf.Sin(dir)*r;
                        v+=Mathf.Cos(dir)*r;
                        if(u<=0||u>=1||v<=0||v>=1)continue;
                    }
                    // Match the four centre triangles of TerrainTiles.Land.
                    // A bilinear height can float above a saddle in close view.
                    int b,c;
                    if(u<v){if(u+v<1){b=a;c=a+k;}else{b=a+k;c=a+k+1;}}
                    else if(u+v>1){b=a+k+1;c=a+1;}
                    else{b=a+1;c=a;}
                    Vector3 n=Vector3.Cross(positions[c]-positions[b],positions[m]-positions[b]).normalized;
                    if(n.y<.39f)continue;
                    Vector3 p=new Vector3((x+u)*Spacing,positions[m].y,(z+v)*Spacing);
                    p.y-=Vector3.Dot(p-positions[m],n)/n.y;
                    float slope=Mathf.Sqrt(n.x*n.x+n.z*n.z);
                    var address=new MapPoint(sx*TerrainMap.Spacing+p.x,sz*TerrainMap.Spacing+p.z);
                    float habitat=Roll(seed,6),choice=Roll(seed,salt+2);
                    Kind kind;
                    if(shore>.13f||p.y<6)
                    {
                        if(slope<.15f&&habitat<marsh)kind=choice<.36f?Kind.Cattails:Kind.Sedge;
                        else if(slope>.29f||j==0&&habitat<rock)kind=p.y<10?Kind.Shelf:Kind.Granite;
                        else if(p.y<7)kind=choice<.48f?Kind.Dune:Kind.Gravel;
                        else if(habitat<.47f)kind=choice<.38f?Kind.Stone:Kind.Gravel;
                        else if(cover.x>.58f)kind=habitat>.78f?Kind.Cattails:Kind.Sedge;
                        else kind=choice<.5f?Kind.Switchgrass:Kind.Stone;
                    }
                    else if(slope>.35f||stone>.28f||p.y>4800)
                    {
                        if(j>2||j>0&&choice<.58f)continue;
                        if(j==0&&habitat>.73f)kind=stone>.32f?Kind.Talus:Kind.Outcrop;
                        else if(islands)kind=Kind.Basalt;
                        else if(map.World.Recipe.type=="MX"&&cover.y>.3f)kind=Kind.Sandstone;
                        else kind=choice>.72f?Kind.Erratic:Kind.Granite;
                    }
                    else if(forest>.34f&&habitat<forest)kind=Kind.Litter;
                    else if(cover.x>.50f)kind=choice<.40f?Kind.Sedge:Kind.Switchgrass;
                    else if(habitat>.986f&&j==0)kind=Kind.Erratic;
                    else if(habitat<.19f)kind=Kind.Flowers;
                    else kind=choice<.2f?Kind.Switchgrass:Kind.Prairie;

                    int model=4*(int)kind+Math.Min(3,(int)(Roll(seed,salt+3)*4));
                    float scale=.74f+.55f*Roll(seed,salt+4);
                    if(kind>=Kind.Prairie&&kind<=Kind.Dune)scale*=1.16f;
                    float span=scale*spans[model];
                    if(map.World.Shores.Signed(address.X,address.Z)*map.World.CellSize>-.35f*span||
                        map.Roads.ClearsTrees(address)||map.Towns.ClearsTrees(address)||
                        map.Towns.OnBuildingPad(address)||map.Farms.OnFarmPad(address)||
                        map.Farms.HasPlots&&map.Farms.PlotAt(address)!=null)continue;
                    if(span>3&&(!Clear(address,span*.53f,0)||!Clear(address,0,span*.53f)||
                        !Clear(address,-span*.53f,0)||!Clear(address,0,-span*.53f)))continue;
                    bool plant=kind>=Kind.Prairie&&kind<=Kind.Dune;
                    var tilt=Quaternion.FromToRotation(Vector3.up,plant?Vector3.Lerp(Vector3.up,n,.42f).normalized:n);
                    var rotation=tilt*Quaternion.Euler(0,Roll(seed,salt+5)*360,0);
                    patch.Items.Add(new Item(p,n,rotation,scale,model));
                    if(span>4)break;
                }
            }
            return patch;
        }

        bool Clear(MapPoint p,float x,float z)
        {
            var q=new MapPoint(p.X+x,p.Z+z);
            return !map.Roads.ClearsTrees(q)&&!map.Towns.ClearsTrees(q)&&!map.Farms.OnFarmPad(q)&&
                (!map.Farms.HasPlots||map.Farms.PlotAt(q)==null);
        }
    }
}
