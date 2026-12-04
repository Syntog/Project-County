using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    public sealed class TerrainTiles : IDisposable
    {
        readonly struct Tile : IEquatable<Tile>
        {
            public readonly int X, Z, Level;
            public int Step => 1 << (TerrainMap.Depth-Level);
            public int Size => Step*TerrainMap.TileResolution;
            public Tile(int x,int z,int level) { X=x; Z=z; Level=level; }
            public bool Equals(Tile other) => X==other.X && Z==other.Z && Level==other.Level;
            public override bool Equals(object obj) => obj is Tile other && Equals(other);
            public override int GetHashCode() => (X*397^Z)*397^Level;
        }

        sealed class Surface
        {
            public GameObject Root;
            public MeshFilter Land, Grove;
            public bool Dirty;
            public bool TreesDirty;
            public float RefreshTreesAt;
            public int LastUsed;
        }

        readonly Transform root;
        readonly TerrainMap map;
        readonly Material ground, water;
        readonly Texture2D surfaceDetail;
        readonly Dictionary<Tile,Surface> tiles = new();
        readonly HashSet<Tile> displayed = new(), next = new();
        readonly List<Tile> stale = new();
        MapPoint origin;
        int budget, frame;
        public int VisibleCount => displayed.Count;
        public bool Contours { set => ground.SetFloat("_Contours",value?1:0); }

        public TerrainTiles(Transform root,TerrainMap map)
        {
            this.root=root;this.map=map;
            ground=new Material(Resources.Load<Shader>("CountyLand"));
            surfaceDetail=MakeSurfaceDetail();
            ground.SetTexture("_Detail",surfaceDetail);
            water=new Material(Resources.Load<Shader>("CountyWater"));
            map.Changed+=Invalidate;
        }

        static double AxisDistance(double coordinate,double minimum,double span) =>
            Math.Max(0,Math.Max(minimum-coordinate,coordinate-(minimum+span)));

        public void Update(MapPoint focus,MapPoint renderOrigin,float distance)
        {
            frame++;
            budget=5;
            bool moved=origin.X!=renderOrigin.X||origin.Z!=renderOrigin.Z;
            origin=renderOrigin;
            if(moved) foreach(var (tile,surface) in tiles)
                surface.Root.transform.localPosition=Anchor(tile);
            next.Clear();
            Select(new Tile(0,0,0),focus,distance);
            foreach(Tile tile in displayed)
                if(!next.Contains(tile))tiles[tile].Root.SetActive(false);
            displayed.Clear();
            foreach(Tile tile in next)
            {
                displayed.Add(tile);
                var surface=tiles[tile];
                if(surface.Dirty && budget>0)
                {
                    Object.Destroy(surface.Land.sharedMesh);
                    surface.Land.sharedMesh=Land(tile);
                    surface.Dirty=false;
                    budget--;
                }
                if(surface.TreesDirty&&budget>0&&Time.unscaledTime>=surface.RefreshTreesAt)
                {
                    Object.Destroy(surface.Grove.sharedMesh);
                    surface.Grove.sharedMesh=Trees(tile);
                    surface.TreesDirty=false;
                    budget--;
                }
                surface.Root.SetActive(true);
            }
            if(frame%60!=0)return;
            stale.Clear();
            foreach(var (tile,surface) in tiles)
                if(frame-surface.LastUsed>150 && !displayed.Contains(tile)) stale.Add(tile);
            foreach(Tile tile in stale)
            {
                DestroySurface(tiles[tile]);
                tiles.Remove(tile);
            }
        }

        bool Ensure(Tile tile)
        {
            if(tiles.TryGetValue(tile,out Surface existing)){existing.LastUsed=frame;return true;}
            if(budget<=0)return false;
            budget--;
            var surface=new Surface {LastUsed=frame};
            Build(tile,surface);
            tiles.Add(tile,surface);
            return true;
        }

        void Select(Tile tile,MapPoint focus,float distance)
        {
            if(!Ensure(tile))return;
            double span=tile.Size*TerrainMap.Spacing;
            double dx=AxisDistance(focus.X,tile.X*TerrainMap.Spacing,span), dz=AxisDistance(focus.Z,tile.Z*TerrainMap.Spacing,span);
            double threshold=Math.Max(distance*.44,Math.Sqrt(dx*dx+dz*dz)*.68);
            if(tile.Level==TerrainMap.Depth || span<=threshold)
            { next.Add(tile);return; }
            int h=tile.Size/2, level=tile.Level+1;
            var a=new Tile(tile.X,tile.Z,level);
            var b=new Tile(tile.X+h,tile.Z,level);
            var c=new Tile(tile.X,tile.Z+h,level);
            var d=new Tile(tile.X+h,tile.Z+h,level);
            if(!Ensure(a)||!Ensure(b)||!Ensure(c)||!Ensure(d))
            { next.Add(tile);return; }
            Select(a,focus,distance);Select(b,focus,distance);
            Select(c,focus,distance);Select(d,focus,distance);
        }

        Vector3 Anchor(Tile tile) =>
            new MapPoint(tile.X*TerrainMap.Spacing,tile.Z*TerrainMap.Spacing).RelativeTo(origin);

        void Build(Tile tile,Surface surface)
        {
            var node=new GameObject("Terrain "+tile.Level+" / "+tile.X+" / "+tile.Z);
            node.SetActive(false);
            node.transform.SetParent(root,false);
            node.transform.localPosition=Anchor(tile);
            surface.Root=node;
            surface.Dirty=false;
            surface.Land=AddMesh(node,Land(tile),ground,"Land");
            Mesh ocean=Water(tile);
            if(ocean)AddMesh(node,ocean,water,"Water");
            if(tile.Level>=TerrainMap.Depth-2)
            {
                surface.Grove=AddMesh(node,Trees(tile),ground,"Woodland");
            }
        }

        static MeshFilter AddMesh(GameObject parent,Mesh mesh,Material material,string name)
        {
            var child=new GameObject(name,typeof(MeshFilter),typeof(MeshRenderer));
            child.transform.SetParent(parent.transform,false);
            child.GetComponent<MeshFilter>().sharedMesh=mesh;
            child.GetComponent<MeshRenderer>().sharedMaterial=material;
            return child.GetComponent<MeshFilter>();
        }

        static void DestroySurface(Surface surface)
        {
            surface.Root.SetActive(false);
            foreach(MeshFilter filter in surface.Root.GetComponentsInChildren<MeshFilter>(true))
                Object.Destroy(filter.sharedMesh);
            Object.Destroy(surface.Root);
        }

        void Invalidate(TerrainMap.SampleArea area)
        {
            foreach(var (tile,surface) in tiles)
            {
                if(!area.Overlaps(tile.X-tile.Step,tile.Z-tile.Step,tile.Size+2*tile.Step))continue;
                surface.Dirty=true;
                if(surface.Grove)
                {
                    surface.TreesDirty=true;
                    surface.RefreshTreesAt=Time.unscaledTime+.22f;
                }
            }
        }

        Mesh Land(Tile tile)
        {
            int n=TerrainMap.TileResolution,k=n+1,step=tile.Step;
            int count=k*k, border=4*n;
            float meters=(float)(step*TerrainMap.Spacing);
            var vertices=new Vector3[count+border];
            var normals=new Vector3[vertices.Length];
            var colors=new Color[vertices.Length];
            var triangles=new int[(n*n+border)*6];
            int at=0;
            for(int z=0;z<k;z++)
            for(int x=0;x<k;x++)
            {
                int sx=tile.X+x*step,sz=tile.Z+z*step, index=z*k+x;
                float height=map.Sample(sx,sz);
                float dx=(map.Sample(sx+step,sz)-map.Sample(sx-step,sz))/(meters*2);
                float dz=(map.Sample(sx,sz+step)-map.Sample(sx,sz-step))/(meters*2);
                vertices[index]=new Vector3(x*meters,height,z*meters);
                normals[index]=new Vector3(-dx,1,-dz).normalized;
                colors[index]=LandColor(sx*TerrainMap.Spacing,sz*TerrainMap.Spacing,height,normals[index].y);
                if(x<n && z<n)Quad(triangles,ref at,index,index+k,index+1,index+k+1);
            }
            var edge=new int[border];
            for(int i=0;i<n;i++)
            {
                edge[i]=i;
                edge[n+i]=i*k+n;
                edge[2*n+i]=n*k+n-i;
                edge[3*n+i]=(n-i)*k;
            }
            float depth=Mathf.Max(3,meters*2f);
            for(int i=0;i<border;i++)
            {
                int nextIndex=(i+1)%border;
                vertices[count+i]=vertices[edge[i]]-Vector3.up*depth;
                normals[count+i]=normals[edge[i]];
                colors[count+i]=colors[edge[i]];
                Quad(triangles,ref at,edge[i],edge[nextIndex],count+i,count+nextIndex);
            }
            return new Mesh {name="Elevation tile",vertices=vertices,normals=normals,colors=colors,triangles=triangles};
        }

        static void Quad(int[] indices,ref int at,int a,int b,int c,int d)
        {
            indices[at++]=a;indices[at++]=b;indices[at++]=c;
            indices[at++]=c;indices[at++]=b;indices[at++]=d;
        }

        static Color LandColor(double x,double z,float height,float up)
        {
            float shade=Mathf.PerlinNoise((float)(x/1300),(float)(z/1500));
            Color open=Color.Lerp(new Color(.29f,.42f,.24f),new Color(.60f,.64f,.35f),shade);
            float forest=TerrainMap.TreeDensity(x,z);
            Color land=Color.Lerp(open,new Color(.19f,.34f,.24f),forest*.66f);
            land=Color.Lerp(land,new Color(.53f,.48f,.41f),Mathf.Clamp01((.87f-up)*4));
            var beach=new Color(.73f,.67f,.50f);
            if(height<8)land=Color.Lerp(beach,land,Mathf.Clamp01(height/8));
            return land;
        }

        Mesh Water(Tile tile)
        {
            var verts=new List<Vector3>();
            var tris=new List<int>();
            var colors=new List<Color>();
            float side=(float)(tile.Size*TerrainMap.Spacing);
            const int cells=16;
            float unit=side/cells;
            double x0=tile.X*TerrainMap.Spacing,z0=tile.Z*TerrainMap.Spacing;
            for(int z=0;z<cells;z++)
            for(int x=0;x<cells;x++)
            {
                double gx=x0+(x+.5)*unit,gz=z0+(z+.5)*unit;
                bool sea=TerrainMap.CoastDistance(gx,gz)<unit*1.6;
                bool lake=unit<1000 && TerrainMap.LakeDistance(gx,gz)<1.15+unit/1700;
                if(!sea&&!lake)continue;
                float h=sea?.22f:TerrainMap.LakeHeight;
                int a=verts.Count;
                verts.Add(new Vector3(x*unit,h,z*unit));verts.Add(new Vector3(x*unit,h,(z+1)*unit));
                verts.Add(new Vector3((x+1)*unit,h,z*unit));verts.Add(new Vector3((x+1)*unit,h,(z+1)*unit));
                AddWaterColor(x,z);AddWaterColor(x,z+1);AddWaterColor(x+1,z);AddWaterColor(x+1,z+1);
                tris.Add(a);tris.Add(a+1);tris.Add(a+2);tris.Add(a+2);tris.Add(a+1);tris.Add(a+3);

                void AddWaterColor(int column,int row)
                {
                    double px=x0+column*unit,pz=z0+row*unit;
                    float depth=Mathf.Max(0,h-TerrainMap.BaseHeight(px,pz));
                    float coverage=sea?1:(float)((1.18-TerrainMap.LakeDistance(px,pz))*4);
                    colors.Add(new Color(1-Mathf.Exp(-depth*.5f),coverage,0,1));
                }
            }
            if(verts.Count==0)return null;
            var mesh=new Mesh {name="Water tile"};
            mesh.SetVertices(verts);mesh.SetColors(colors);mesh.SetTriangles(tris,0);mesh.RecalculateNormals();
            return mesh;
        }

        static float Roll(int x,int z)
        {
            uint h=unchecked((uint)x*374761393u+(uint)z*668265263u+461u);
            h=unchecked((h^(h>>13))*1274126177u);
            return (h>>8)/16777216f;
        }

        static float SurfaceNoise(float u,float v,int frequency,int seed)
        {
            float x=u*frequency,z=v*frequency;
            int ix=(int)x,iz=(int)z;
            float sx=x-ix,sz=z-iz;
            sx=sx*sx*(3-2*sx);sz=sz*sz*(3-2*sz);
            int right=(ix+1)%frequency, top=(iz+1)%frequency;
            return Mathf.Lerp(Mathf.Lerp(Roll(ix+seed,iz),Roll(right+seed,iz),sx),
                Mathf.Lerp(Roll(ix+seed,top),Roll(right+seed,top),sx),sz);
        }

        static Texture2D MakeSurfaceDetail()
        {
            const int size=1024;
            var detail=new Texture2D(size,size,TextureFormat.RGBA32,true,true) {
                name="Meadow and rock surface variation",wrapMode=TextureWrapMode.Repeat,
                filterMode=FilterMode.Trilinear,anisoLevel=8
            };
            var pixels=new Color32[size*size];
            for(int z=0;z<size;z++)
            for(int x=0;x<size;x++)
            {
                float u=(float)x/size,v=(float)z/size;
                float grass=.47f*SurfaceNoise(u,v,13,4)+.36f*SurfaceNoise(u,v,41,21)+.17f*Roll(x,z);
                float rock=.62f*SurfaceNoise(u,v,23,58)+.25f*SurfaceNoise(u,v,67,19)+.13f*Roll(z,x+99);
                float grit=.65f*SurfaceNoise(u,v,100,43)+.35f*Roll(x+240,z);
                pixels[z*size+x]=new Color32((byte)(255*grass),(byte)(255*rock),(byte)(255*grit),255);
            }
            detail.SetPixels32(pixels);
            detail.Apply(true,true);
            return detail;
        }

        Mesh Trees(Tile tile)
        {
            var v=new List<Vector3>();var triangles=new List<int>();var colors=new List<Color>();
            int stride=2*tile.Step;
            double unit=TerrainMap.Spacing*stride;
            for(int j=0;j<TerrainMap.TileResolution/2;j++)
            for(int i=0;i<TerrainMap.TileResolution/2;i++)
            {
                int sx=tile.X/stride+i,sz=tile.Z/stride+j;
                float roll=Roll(sx,sz);
                if(roll<.30f)continue;
                double x=(sx+.12+.76*roll)*unit,z=(sz+.12+.76*Roll(sz,sx+83))*unit;
                if(roll>TerrainMap.TreeDensity(x,z)*.86f || x<TerrainMap.ShoreX(z)+85 || TerrainMap.LakeDistance(x,z)<1.15)continue;
                double tx=x-tile.X*TerrainMap.Spacing,tz=z-tile.Z*TerrainMap.Spacing;
                float h=map.Height(new MapPoint(x,z));
                if(h<4 || map.Gradient(new MapPoint(x,z)).magnitude>.78f)continue;
                Vector3 point=new Vector3((float)tx,h,(float)tz);
                float size=(6+7*roll)*Mathf.Sqrt(tile.Step), radius=(2+2.5f*roll)*tile.Step;
                var tone=Color.Lerp(new Color(.12f,.25f,.14f),new Color(.31f,.43f,.23f),Roll(sx+49,sz));
                TreeCone(v,triangles,colors,point+Vector3.up*size*.24f,radius,size*.73f,tone);
                TreeCone(v,triangles,colors,point+Vector3.up*size*.49f,radius*.74f,size*.65f,tone*1.10f);
            }
            if(v.Count==0)return null;
            var mesh=new Mesh {name="Woodland canopy"};
            mesh.SetVertices(v);mesh.SetTriangles(triangles,0);mesh.SetColors(colors);mesh.RecalculateNormals();
            return mesh;
        }

        static void TreeCone(List<Vector3> vertices,List<int> triangles,List<Color> colors,Vector3 point,float width,float height,Color tone)
        {
            const int sides=5;
            int start=vertices.Count;
            vertices.Add(point+Vector3.up*height);
            tone.a=.3f;
            colors.Add(tone);
            for(int i=0;i<sides;i++)
            {
                float angle=i*2*Mathf.PI/sides;
                vertices.Add(point+new Vector3(Mathf.Cos(angle)*width,0,Mathf.Sin(angle)*width));
                colors.Add(tone);
                triangles.Add(start);triangles.Add(start+1+(i+1)%sides);triangles.Add(start+1+i);
            }
        }

        public void Dispose()
        {
            map.Changed-=Invalidate;
            foreach(Surface surface in tiles.Values)DestroySurface(surface);
            Object.Destroy(ground);Object.Destroy(water);
            Object.Destroy(surfaceDetail);
        }
    }
}
