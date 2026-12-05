using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    public sealed class RoadView : IDisposable
    {
        static readonly Color Asphalt=new(.205f,.216f,.222f);
        static readonly Color Shoulder=new(.267f,.277f,.279f);
        static readonly Color Grass=new(.33f,.42f,.24f);
        static readonly Color White=new(.91f,.95f,.92f);
        static readonly Color Yellow=new(.96f,.76f,.24f);
        static readonly Color Invalid=new(1,.37f,.24f);
        static readonly Color Caution=new(1,.80f,.36f);
        readonly TerrainMap map;
        readonly Transform root;
        readonly Material pavement,guide;
        readonly MeshFilter ghost;
        readonly Mesh blueprint;
        readonly Dictionary<int,(MapPoint anchoring,MeshFilter filter)> meshes=new();
        readonly List<Vector3> vertices=new();
        readonly List<Color> colors=new();
        readonly List<int> triangles=new();
        MapPoint origin;

        public RoadView(Transform parent,TerrainMap map)
        {
            this.map=map;
            root=new GameObject("Interstate network").transform;
            root.SetParent(parent,false);
            pavement=new Material(Resources.Load<Shader>("CountyRoad"));
            guide=new Material(Resources.Load<Shader>("CountyGuide"));
            ghost=Create("Interstate blueprint",guide);
            blueprint=new Mesh{name="Road placement preview"};
            blueprint.MarkDynamic();
            ghost.sharedMesh=blueprint;
            ghost.gameObject.SetActive(false);
            map.Roads.Changed+=OnChanged;
            map.Roads.Reset+=Reload;
            Reload();
        }

        MeshFilter Create(string label,Material material)
        {
            var item=new GameObject(label,typeof(MeshFilter),typeof(MeshRenderer));
            item.transform.SetParent(root,false);
            item.GetComponent<MeshRenderer>().sharedMaterial=material;
            return item.GetComponent<MeshFilter>();
        }

        public void MoveOrigin(MapPoint next)
        {
            if(origin.X==next.X&&origin.Z==next.Z)return;
            ghost.transform.localPosition+=origin.RelativeTo(next);
            origin=next;
            foreach(var (anchoring,filter) in meshes.Values)filter.transform.localPosition=anchoring.RelativeTo(origin);
        }

        void OnChanged(RoadNetwork.Path path,bool added)
        {
            int id=path.Road.id;
            if(!added)
            {
                if(meshes.Remove(id,out var view))DestroyView(view.filter);
                return;
            }
            var filter=Create("Interstate segment "+id,pavement);
            MapPoint at=path.Road.Start;
            filter.transform.localPosition=at.RelativeTo(origin);
            var mesh=new Mesh{name="Divided Interstate"};
            Build(path,at,mesh,false,Color.white,1);
            filter.sharedMesh=mesh;
            meshes.Add(id,(at,filter));
        }

        void Reload()
        {
            foreach(var (_,filter) in meshes.Values)DestroyView(filter);
            meshes.Clear();
            foreach(var path in map.Roads.Roads.Values)OnChanged(path,true);
        }

        public void Hide()=>ghost.gameObject.SetActive(false);

        public void Anchor(MapPoint point,bool snapped,float scale)
        {
            Clear();
            ghost.transform.localPosition=Vector3.zero;
            float radius=Mathf.Clamp(scale*.003f,4,17);
            var at=point.RelativeTo(origin,map.Height(point)+.8f);
            float innerRadius=radius*(snapped?.54f:.72f);
            for(int i=0;i<24;i++)
            {
                float a=i*Mathf.PI/12,b=(i+1)*Mathf.PI/12;
                Vector3 first=new(Mathf.Cos(a),0,Mathf.Sin(a)),last=new(Mathf.Cos(b),0,Mathf.Sin(b));
                Quad(at+first*radius,at+first*innerRadius,at+last*radius,at+last*innerRadius,Color.white);
            }
            Upload(blueprint);
            ghost.gameObject.SetActive(true);
        }

        public void Preview(RoadNetwork.Path path,bool valid,bool warning,float scale)
        {
            if(path==null){Hide();return;}
            ghost.transform.localPosition=Vector3.zero;
            Build(path,origin,blueprint,true,valid?(warning?Caution:Color.white):Invalid,scale);
            ghost.gameObject.SetActive(true);
        }

        void Build(RoadNetwork.Path path,MapPoint at,Mesh target,bool preview,Color tint,float scale)
        {
            Clear();
            float median=RoadNetwork.MedianHalf,edge=RoadNetwork.PavementHalf;
            float lanes=median+RoadNetwork.InsideShoulder+2*RoadNetwork.LaneWidth;
            float inner=median+RoadNetwork.InsideShoulder;
            float split=inner+RoadNetwork.LaneWidth;
            float lineWidth=preview?Mathf.Clamp(scale*.0006f,.27f,1.6f):.14f;
            Color main=preview?new Color(tint.r,tint.g,tint.b,.28f):Asphalt;
            Color shoulder=preview?new Color(tint.r,tint.g,tint.b,.47f):Shoulder;
            Color medianColor=preview?new Color(tint.r,tint.g,tint.b,.14f):Grass;
            Color line=preview?new Color(tint.r,tint.g,tint.b,.98f):White;
            Color medianLine=preview?line:Yellow;
            Strip(-median,0,medianColor);
            Strip(0,median,medianColor);
            for(int side=-1;side<=1;side+=2)
            {
                Strip(side*median,side*inner,shoulder);
                Strip(side*inner,side*lanes,main);
                Strip(side*lanes,side*edge,shoulder);
                Strip(side*inner-lineWidth/2,side*inner+lineWidth/2,medianLine,.035f);
                Strip(side*lanes-lineWidth/2,side*lanes+lineWidth/2,line,.035f);
                if(preview)Strip(side*edge-lineWidth,side*edge+lineWidth,line,.05f);
                float spacing=preview?Mathf.Max(14,scale*.009f):12;
                for(float meters=2;meters<path.Length;meters+=spacing)
                {
                    var a=path.At(meters);
                    var b=path.At(Math.Min(meters+spacing*.30f,path.Length));
                    float lateral=side*split;
                    Quad(Point(a,lateral-lineWidth*.5f,.045f),Point(a,lateral+lineWidth*.5f,.045f),
                        Point(b,lateral-lineWidth*.5f,.045f),Point(b,lateral+lineWidth*.5f,.045f),line);
                }
            }
            if(preview)
            {
                float previous=RoadNetwork.Footprint(map,path.Stations[0]);
                for(int i=1;i<path.Stations.Length;i++)
                {
                    var a=path.Stations[i-1];
                    var b=path.Stations[i];
                    float width=RoadNetwork.Footprint(map,b);
                    float center=map.GroundHeight(b.Point);
                    Color work=b.Height<center-.8f?Caution:line;
                    work.a=.68f;
                    for(int side=-1;side<=1;side+=2)
                    {
                        Quad(Ground(a,side*previous-lineWidth),Ground(a,side*previous+lineWidth),
                            Ground(b,side*width-lineWidth),Ground(b,side*width+lineWidth),work);
                    }
                    previous=width;
                }
                EndCap(path.Stations[0]);EndCap(path.Stations[^1]);
            }
            Upload(target);

            void Strip(float left,float right,Color color,float lift=0)
            {
                for(int i=1;i<path.Stations.Length;i++)
                {
                    var a=path.Stations[i-1];
                    var b=path.Stations[i];
                    Quad(Point(a,left,lift),Point(a,right,lift),Point(b,left,lift),Point(b,right,lift),color);
                }
            }
            Vector3 Point(RoadNetwork.Station station,float lateral,float lift)
            {
                MapPoint point=station.Offset(lateral);
                float height=RoadNetwork.Profile(station.Height,lateral)+lift;
                if(preview)height=Mathf.Max(height+.45f,map.Height(point)+.65f+lift);
                return point.RelativeTo(at,height);
            }
            Vector3 Ground(RoadNetwork.Station station,float lateral)
            {
                MapPoint p=station.Offset(lateral);
                return p.RelativeTo(at,map.Height(p)+.65f);
            }
            void EndCap(RoadNetwork.Station end)
            {
                var a=Point(end,-edge,.07f);
                var b=Point(end,edge,.07f);
                var direction=new Vector3(end.Direction.x,0,end.Direction.y)*lineWidth;
                Quad(a-direction,b-direction,a+direction,b+direction,line);
            }
        }

        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color color)
        {
            int i=vertices.Count;
            vertices.Add(a);vertices.Add(b);vertices.Add(c);vertices.Add(d);
            colors.Add(color);colors.Add(color);colors.Add(color);colors.Add(color);
            triangles.Add(i);triangles.Add(i+2);triangles.Add(i+1);
            triangles.Add(i+1);triangles.Add(i+2);triangles.Add(i+3);
        }

        void Clear(){vertices.Clear();colors.Clear();triangles.Clear();}

        void Upload(Mesh mesh)
        {
            mesh.Clear();
            mesh.indexFormat=vertices.Count>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles,0);
        }

        static void DestroyView(MeshFilter item)
        {
            item.gameObject.SetActive(false);
            Object.Destroy(item.sharedMesh);
            Object.Destroy(item.gameObject);
        }

        public void Dispose()
        {
            map.Roads.Changed-=OnChanged;
            map.Roads.Reset-=Reload;
            foreach(var (_,filter) in meshes.Values)DestroyView(filter);
            meshes.Clear();
            root.gameObject.SetActive(false);
            Object.Destroy(blueprint);Object.Destroy(root.gameObject);
            Object.Destroy(pavement);Object.Destroy(guide);
        }
    }
}
