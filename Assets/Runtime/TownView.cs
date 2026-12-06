using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    public sealed class TownView : IDisposable
    {
        static readonly Color[] Walls={new(.74f,.67f,.51f),new(.68f,.74f,.73f),new(.70f,.52f,.41f)};
        static readonly Color[] Roofs={new(.40f,.23f,.17f),new(.22f,.30f,.33f),new(.38f,.39f,.32f)};
        static readonly Color Glass=new(.18f,.26f,.33f);
        readonly TerrainMap map;
        readonly Transform root;
        readonly Material material;
        readonly Dictionary<int,MeshFilter> meshes=new();
        readonly HashSet<int> dirty=new();
        readonly List<Vector3> vertices=new();
        readonly List<Color> colors=new();
        readonly List<int> triangles=new();
        MapPoint origin;

        public TownView(Transform parent,TerrainMap map)
        {
            this.map=map;
            root=new GameObject("Town buildings").transform;
            root.SetParent(parent,false);
            material=new Material(Resources.Load<Shader>("CountyRoad"));
            map.Towns.Changed+=Mark;
            map.Towns.Reset+=Reload;
            map.Changed+=TerrainChanged;
            Reload();
        }

        public void Update(MapPoint next)
        {
            bool moved=origin.X!=next.X||origin.Z!=next.Z;
            origin=next;
            if(moved)
                foreach(var (id,view) in meshes)
                    view.transform.localPosition=map.Towns.Towns[id].Center.RelativeTo(origin);
            foreach(int id in dirty)
                if(map.Towns.Towns.TryGetValue(id,out var town))Build(town);
            dirty.Clear();
        }

        void Mark(TownSimulation.Town town)=>dirty.Add(town.Id);

        void TerrainChanged(TerrainMap.SampleArea area)
        {
            foreach(var town in map.Towns.Towns.Values)
            {
                if(dirty.Contains(town.Id))continue;
                foreach(var home in town.Homes)
                {
                    int x=(int)(home.x/TerrainMap.Spacing),z=(int)(home.z/TerrainMap.Spacing);
                    if(!area.Overlaps(x-1,z-1,2))continue;
                    dirty.Add(town.Id);
                    break;
                }
            }
        }

        void Build(TownSimulation.Town town)
        {
            if(!meshes.TryGetValue(town.Id,out var view))
            {
                var item=new GameObject(town.Name,typeof(MeshFilter),typeof(MeshRenderer));
                item.transform.SetParent(root,false);
                item.GetComponent<MeshRenderer>().sharedMaterial=material;
                view=item.GetComponent<MeshFilter>();
                view.sharedMesh=new Mesh{name=town.Name+" homes"};
                meshes.Add(town.Id,view);
            }
            view.transform.localPosition=town.Center.RelativeTo(origin);
            vertices.Clear();colors.Clear();triangles.Clear();
            for(int i=0;i<town.Homes.Count;i++)House(town.Homes[i],town.Center,i+town.Id);
            var mesh=view.sharedMesh;
            mesh.Clear();
            mesh.indexFormat=vertices.Count>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles,0);
        }

        void House(TownHome home,MapPoint origin,int variant)
        {
            Color wall=Walls[variant%Walls.Length],roof=Roofs[variant%Roofs.Length];
            bool duplex=home.type==HousingType.Duplex;
            float width=duplex?4.3f:3.2f+variant%3*.36f,depth=3.6f+variant%2*.52f;
            float top=(duplex?4.4f:3.6f)+variant%3*.35f,peak=top+1.6f;
            Vector3 location=home.Point.RelativeTo(origin,map.Height(home.Point)+.16f);
            Quaternion turn=Quaternion.Euler(0,home.heading,0);
            Vector3 At(float x,float y,float z)=>location+turn*new Vector3(x,y,z);
            if(home.type is HousingType.Apartment or HousingType.Skyscraper)
            {
                Building();
                return;
            }
            Quad(At(-width,-.8f,depth),At(width,-.8f,depth),At(width,top,depth),At(-width,top,depth),wall);
            Quad(At(-width,-.8f,-depth),At(width,-.8f,-depth),At(width,top,-depth),At(-width,top,-depth),wall*.86f);
            Quad(At(width,-.8f,-depth),At(width,-.8f,depth),At(width,top,depth),At(width,top,-depth),wall*.73f);
            Quad(At(-width,-.8f,-depth),At(-width,-.8f,depth),At(-width,top,depth),At(-width,top,-depth),wall*.90f);
            Triangle(At(-width,top,depth),At(width,top,depth),At(0,peak,depth),wall);
            Triangle(At(-width,top,-depth),At(width,top,-depth),At(0,peak,-depth),wall*.86f);
            Quad(At(-width-.25f,top,depth+.24f),At(0,peak,depth+.24f),At(0,peak,-depth-.24f),At(-width-.25f,top,-depth-.24f),roof);
            Quad(At(width+.25f,top,depth+.24f),At(0,peak,depth+.24f),At(0,peak,-depth-.24f),At(width+.25f,top,-depth-.24f),roof*.80f);
            if(duplex){Door(-1.1f);Door(1.1f);}
            else Door(0);
            for(int side=-1;side<=1;side+=2)
            {
                float x=side*(duplex?2.8f:1.88f);
                Quad(At(x-.52f,1.32f,depth+.026f),At(x+.52f,1.32f,depth+.026f),
                    At(x+.52f,2.36f,depth+.026f),At(x-.52f,2.36f,depth+.026f),Glass);
            }

            void Door(float x)=>Quad(At(x-.46f,.06f,depth+.025f),At(x+.46f,.06f,depth+.025f),
                At(x+.46f,2.12f,depth+.025f),At(x-.46f,2.12f,depth+.025f),roof);

            void Building()
            {
                bool tower=home.type==HousingType.Skyscraper;
                int floors=tower?10+variant%4:3+variant%2;
                width=depth=4.2f;
                top=floors*3f;
                Color exterior=tower?new Color(.55f,.65f,.68f):wall;
                Quad(At(-width,-.8f,depth),At(width,-.8f,depth),At(width,top,depth),At(-width,top,depth),exterior);
                Quad(At(-width,-.8f,-depth),At(width,-.8f,-depth),At(width,top,-depth),At(-width,top,-depth),exterior*.85f);
                Quad(At(width,-.8f,-depth),At(width,-.8f,depth),At(width,top,depth),At(width,top,-depth),exterior*.72f);
                Quad(At(-width,-.8f,-depth),At(-width,-.8f,depth),At(-width,top,depth),At(-width,top,-depth),exterior*.90f);
                Quad(At(-width,top,depth),At(width,top,depth),At(width,top,-depth),At(-width,top,-depth),roof);
                Door(0);
                for(int floor=0;floor<floors;floor++)
                {
                    float y=floor*3+1.12f;
                    for(int side=-1;side<=1;side+=2)
                    {
                        float x=side*2.35f,front=side*(depth+.025f),wallX=side*(width+.025f);
                        Color glazing=tower?new Color(.22f,.34f,.41f):Glass;
                        Quad(At(x-.78f,y,front),At(x+.78f,y,front),At(x+.78f,y+1.37f,front),At(x-.78f,y+1.37f,front),glazing);
                        Quad(At(-wallX,y,x-.78f),At(-wallX,y,x+.78f),
                            At(-wallX,y+1.37f,x+.78f),At(-wallX,y+1.37f,x-.78f),glazing*.80f);
                    }
                }
            }
        }

        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color color)
        {
            Triangle(a,b,c,color);Triangle(a,c,d,color);
        }

        void Triangle(Vector3 a,Vector3 b,Vector3 c,Color color)
        {
            int i=vertices.Count;
            vertices.Add(a);vertices.Add(b);vertices.Add(c);
            color.a=1;
            colors.Add(color);colors.Add(color);colors.Add(color);
            triangles.Add(i);triangles.Add(i+1);triangles.Add(i+2);
        }

        void Reload()
        {
            Clear();
            foreach(var town in map.Towns.Towns.Values)Mark(town);
        }

        void Clear()
        {
            foreach(var filter in meshes.Values)
            {
                filter.gameObject.SetActive(false);
                Object.Destroy(filter.sharedMesh);
                Object.Destroy(filter.gameObject);
            }
            meshes.Clear();dirty.Clear();
        }

        public void Dispose()
        {
            map.Towns.Changed-=Mark;
            map.Towns.Reset-=Reload;
            map.Changed-=TerrainChanged;
            Clear();
            Object.Destroy(root.gameObject);
            Object.Destroy(material);
        }
    }
}
