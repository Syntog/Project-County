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
        static readonly Color CutRock=new(.76f,.65f,.54f);
        static readonly Color EarthFill=new(.50f,.77f,.60f);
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
            guide.SetInt("_DepthTest",(int)UnityEngine.Rendering.CompareFunction.Always);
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
                foreach(var connected in map.Roads.Roads.Values)
                {
                    if(connected.Road.startRoadId!=id&&connected.Road.endRoadId!=id)continue;
                    if(meshes.TryGetValue(connected.Road.id,out var remaining))
                        Build(connected,remaining.anchoring,remaining.filter.sharedMesh,false,Color.white,1);
                }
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
            if(preview)Earthwork();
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
                EndCap(path.Stations[0]);EndCap(path.Stations[^1]);
            }
            Junction(path.Road.startRoadId,path.Stations[0]);
            Junction(path.Road.endRoadId,path.Stations[^1]);
            Upload(target);

            void Junction(int otherId,RoadNetwork.Station branch)
            {
                if(otherId==0||!map.Roads.Roads.TryGetValue(otherId,out var other))return;
                var join=other.Nearest(branch.Point);
                bool interior=join.Distance>1&&other.Length-join.Distance>1;
                if(!interior&&Mathf.Abs(Vector2.Dot(join.Direction,branch.Direction))>.985f)return;
                float cross=Mathf.Abs(join.Direction.x*branch.Direction.y-join.Direction.y*branch.Direction.x);
                float halfLength=edge/Mathf.Max(.4f,cross);
                float begin=Mathf.Max(0,join.Distance-halfLength),end=Mathf.Min(other.Length,join.Distance+halfLength);
                int steps=Mathf.CeilToInt((end-begin)/6);
                var a=other.At(begin);
                Color surface=preview?new Color(tint.r,tint.g,tint.b,.38f):Asphalt;
                for(int i=1;i<=steps;i++)
                {
                    var b=other.At(Mathf.Lerp(begin,end,i/(float)steps));
                    Quad(Deck(a,-edge),Deck(a,0),Deck(b,-edge),Deck(b,0),surface);
                    Quad(Deck(a,0),Deck(a,edge),Deck(b,0),Deck(b,edge),surface);
                    if(preview)
                    {
                        Quad(Deck(a,-edge),Deck(a,-edge+lineWidth),Deck(b,-edge),Deck(b,-edge+lineWidth),line);
                        Quad(Deck(a,edge-lineWidth),Deck(a,edge),Deck(b,edge-lineWidth),Deck(b,edge),line);
                    }
                    a=b;
                }

                Vector3 Deck(RoadNetwork.Station station,float lateral)
                {
                    float height=RoadNetwork.Profile(station.Height,Mathf.Max(median,Mathf.Abs(lateral)))+.10f;
                    return station.Offset(lateral).RelativeTo(at,height);
                }
            }

            void Earthwork()
            {
                const int bands=6;
                for(int side=-1;side<=1;side+=2)
                {
                    var previousEdge=path.Stations[0];
                    float previousWidth=RoadNetwork.Footprint(map,previousEdge,side);
                    var lastRow=new Vector3[bands+1];
                    var nextRow=new Vector3[bands+1];
                    FillRow(lastRow,previousEdge,previousWidth,side);
                    for(int i=1;i<path.Stations.Length;i++)
                    {
                        var station=path.Stations[i];
                        float width=RoadNetwork.Footprint(map,station,side);
                        FillRow(nextRow,station,width,side);
                        float change=map.GroundHeight(station.Offset(side*RoadNetwork.DitchOffset))-station.Height+.85f;
                        Color grading=change>1?CutRock:change<-1?EarthFill:line;
                        for(int band=0;band<bands;band++)
                        {
                            grading.a=Mathf.Abs(change)>1?(band%2==0?.52f:.36f):.16f;
                            Quad(lastRow[band],lastRow[band+1],nextRow[band],nextRow[band+1],grading);
                        }
                        grading.a=.85f;
                        Quad(Ground(previousEdge,side*previousWidth-lineWidth),Ground(previousEdge,side*previousWidth+lineWidth),
                            Ground(station,side*width-lineWidth),Ground(station,side*width+lineWidth),grading);
                        previousEdge=station;
                        previousWidth=width;
                        (lastRow,nextRow)=(nextRow,lastRow);
                    }
                }
            }

            void FillRow(Vector3[] row,RoadNetwork.Station station,float width,int side)
            {
                for(int i=0;i<row.Length;i++)
                {
                    float lateral=Mathf.Lerp(edge,width,i/(float)(row.Length-1));
                    MapPoint p=station.Offset(side*lateral);
                    float height=RoadNetwork.GradedHeight(station.Height,lateral,map.GroundHeight(p));
                    row[i]=p.RelativeTo(at,height+.1f);
                }
            }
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
                if(preview)height+=.18f;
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
