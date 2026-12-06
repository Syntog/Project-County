using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    public sealed class JurisdictionOverlay : IDisposable
    {
        public readonly struct LineStyle
        {
            public readonly float Pixels,Opacity;
            public LineStyle(float pixels,float opacity){Pixels=pixels;Opacity=opacity;}
        }

        readonly struct Segment
        {
            public readonly Vector2 A,B;
            public Segment(Vector2 a,Vector2 b){A=a;B=b;}
        }

        public readonly struct Label
        {
            public readonly JurisdictionMap.Area Area;
            public readonly Rect Box;
            internal Label(JurisdictionMap.Area area,Rect box){Area=area;Box=box;}
        }

        static readonly Color CountyColor=new(.99f,.80f,.48f);
        static readonly Color CityColor=new(.55f,.98f,.86f);
        static readonly Vector2[] LabelOffsets={
            new(0,-12),new(0,12),new(0,-34),new(0,34),new(-86,0),new(86,0),new(0,-57),new(0,57)
        };
        readonly Dictionary<int,List<Segment>> paths=new();
        readonly List<int> cityBorders=new(),countyBorders=new();
        readonly HashSet<int> pinned=new(),seen=new();
        readonly List<Label> labels=new();
        readonly TerrainMap map;
        readonly Material material;
        JurisdictionMap catalog;
        string selectedId;
        bool dirty=true;
        int previousWidth,previousHeight;
        float previousRange;
        Vector3 previousPosition;
        Quaternion previousRotation;
        MapPoint previousOrigin;
        public IReadOnlyList<Label> Labels=>labels;
        public JurisdictionMap.Area Selected=>map.Jurisdictions.Find(selectedId);
        public bool Visible {get;set;}=true;

        public JurisdictionOverlay(TerrainMap map)
        {
            this.map=map;
            material=new Material(Resources.Load<Shader>("CountyBoundaryOverlay"));
            map.Changed+=Invalidate;
        }

        public static LineStyle Appearance(bool city,bool selected,float range,float zoomScale)
        {
            if(selected)return new LineStyle(3.2f,1);
            range/=zoomScale;
            if(city)
                return new LineStyle(Mathf.Lerp(2.15f,.75f,Fade(14000,230000,range)),
                    .91f*(1-Fade(52000,230000,range)));
            float distant=Fade(150000,1740000,range);
            return new LineStyle(Mathf.Lerp(3.35f,.9f,distant),
                .88f*Fade(14000,43000,range)*(1-distant));
        }

        static float Fade(float from,float to,float range)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(from,to,range));

        public void Select(string id)
        {
            selectedId=id;
            pinned.Clear();
            var area=Selected;
            if(area!=null)foreach(int edge in area.Ring)pinned.Add(Math.Abs(edge)-1);
        }

        void Invalidate(TerrainMap.SampleArea _) => dirty=true;

        public bool IsLabel(Vector2 pointer)
        {
            if(!Visible)return false;
            foreach(var label in labels)if(label.Box.Contains(pointer))return true;
            return false;
        }

        public void Prepare(Camera camera,MapPoint focus,MapPoint origin,float range,int width,int height)
        {
            if(catalog!=map.Jurisdictions)
            {
                catalog=map.Jurisdictions;
                Select(Selected?.Id);
                paths.Clear();countyBorders.Clear();cityBorders.Clear();
                AddBorders(false,countyBorders);
                AddBorders(true,cityBorders);
                dirty=true;
            }
            if(!Visible)return;
            if(!dirty&&width==previousWidth&&height==previousHeight&&range==previousRange&&
                camera.transform.position==previousPosition&&camera.transform.rotation==previousRotation&&
                previousOrigin.X==origin.X&&previousOrigin.Z==origin.Z)return;
            dirty=false;
            previousWidth=width;previousHeight=height;previousRange=range;
            previousPosition=camera.transform.position;previousRotation=camera.transform.rotation;previousOrigin=origin;
            foreach(var pair in paths)ProjectBorder(pair.Key,pair.Value);

            void ProjectBorder(int index,List<Segment> output)
            {
                output.Clear();
                var points=catalog.BorderPoints(index);
                for(int i=1;i<points.Count;i++)
                {
                    var a=points[i-1].Point;var b=points[i].Point;
                    double dx=b.X-a.X,dz=b.Z-a.Z;
                    double length=Math.Sqrt(dx*dx+dz*dz);
                    if(length<.01)continue;
                    var world=WorldAt(0,out var p);
                    double distance=0;
                    while(distance<length)
                    {
                        double step=Math.Clamp(Math.Max(range*.019,Math.Max(Math.Abs(p.X-focus.X),Math.Abs(p.Z-focus.Z))*.024),12,19000);
                        distance=Math.Min(distance+step,length);
                        var next=WorldAt(distance/length,out p);
                        AddProjected(world,next,output);
                        world=next;
                    }

                    Vector3 WorldAt(double t,out MapPoint location)
                    {
                        location=new MapPoint(a.X+dx*t,a.Z+dz*t);
                        return location.RelativeTo(origin,Elevation(location,focus,range));
                    }
                }
            }

            void AddProjected(Vector3 a,Vector3 b,List<Segment> output)
            {
                Vector3 left=camera.WorldToScreenPoint(a),right=camera.WorldToScreenPoint(b);
                float near=camera.nearClipPlane+.03f,far=camera.farClipPlane;
                if(left.z<near&&right.z<near||left.z>far&&right.z>far)return;
                float leftClip=Mathf.Clamp(left.z,near,far),rightClip=Mathf.Clamp(right.z,near,far);
                if(leftClip!=left.z)left=camera.WorldToScreenPoint(Vector3.LerpUnclamped(a,b,(leftClip-left.z)/(right.z-left.z)));
                if(rightClip!=right.z)
                {
                    float originalDepth=Vector3.Dot(a-camera.transform.position,camera.transform.forward);
                    right=camera.WorldToScreenPoint(Vector3.LerpUnclamped(a,b,(rightClip-originalDepth)/(right.z-originalDepth)));
                }
                var p=new Vector2(left.x,height-left.y);
                var v=new Vector2(right.x-left.x,left.y-right.y);
                if(!float.IsFinite(p.x)||!float.IsFinite(p.y)||!float.IsFinite(v.x)||!float.IsFinite(v.y)||v.sqrMagnitude<.0025f||
                    !Clip(p.x,p.y,v.x,v.y,-5,-5,width+5,height+5,out double from,out double to))return;
                output.Add(new Segment(p+v*(float)from,p+v*(float)to));
            }
        }

        void AddBorders(bool city,List<int> output)
        {
            seen.Clear();
            foreach(var area in catalog.Areas)
            {
                if(area.IsCity!=city)continue;
                foreach(int edge in area.Ring)
                {
                    int id=Math.Abs(edge)-1;
                    if(seen.Add(id))output.Add(id);
                    if(!paths.ContainsKey(id))paths[id]=new List<Segment>();
                }
            }
        }

        float Elevation(MapPoint point,MapPoint focus,float range)
        {
            // Draw inland lines on the terrain and marine portions on the sea surface.
            double separation=Math.Max(Math.Abs(point.X-focus.X),Math.Abs(point.Z-focus.Z));
            float height=range<120000&&separation<120000?map.Height(point):TerrainMap.BaseHeight(point.X,point.Z);
            return Mathf.Max(height,0)+.5f;
        }

        public void PlaceLabels(Camera camera,MapPoint focus,MapPoint origin,float range,float scale,
            Rect viewport,IReadOnlyList<Rect> reserved,Func<JurisdictionMap.Area,float> labelWidth)
        {
            labels.Clear();
            if(!Visible||catalog==null)return;
            PlaceGroup(false);
            PlaceGroup(true);

            void PlaceGroup(bool city)
            {
                foreach(var area in catalog.Areas)
                {
                    if(area.IsCity!=city)continue;
                    Vector2 anchor;
                    if(!Project(area.Label,out anchor)&&!(area.Contains(focus)&&Project(focus,out anchor)))
                    {
                        float longest=0;
                        foreach(int edge in area.Ring)
                        foreach(var segment in paths[Math.Abs(edge)-1])
                        {
                            float length=(segment.A-segment.B).sqrMagnitude;
                            if(length<=longest)continue;
                            longest=length;
                            anchor=(segment.A+segment.B)*(.5f/scale);
                        }
                        if(longest==0)continue;
                    }
                    float width=Mathf.Clamp(labelWidth(area),city?49:68,210);
                    float height=city?17:21;
                    foreach(var offset in LabelOffsets)
                    {
                        Vector2 at=anchor+offset;
                        var box=new Rect(Mathf.Clamp(at.x-width*.5f,viewport.x+5,viewport.xMax-width-5),
                            Mathf.Clamp(at.y-height*.5f,viewport.y+5,viewport.yMax-height-5),width,height);
                        if(Available(box,reserved))
                        {
                            labels.Add(new Label(area,box));
                            break;
                        }
                    }
                }
            }

            bool Project(MapPoint point,out Vector2 location)
            {
                Vector3 screen=camera.WorldToScreenPoint(point.RelativeTo(origin,Elevation(point,focus,range)));
                location=new Vector2(screen.x,previousHeight-screen.y)/scale;
                return screen.z>camera.nearClipPlane&&screen.z<camera.farClipPlane&&viewport.Contains(location);
            }
        }

        bool Available(Rect box,IReadOnlyList<Rect> reserved)
        {
            foreach(var rect in reserved)if(box.Overlaps(rect))return false;
            foreach(var label in labels)if(box.Overlaps(label.Box))return false;
            return true;
        }

        public void Draw(int width,int height,float range)
        {
            if(!Visible||catalog==null||Event.current.type!=EventType.Repaint||!material.SetPass(0))return;
            GL.PushMatrix();
            GL.LoadPixelMatrix(0,width,height,0);
            GL.Begin(GL.QUADS);
            DrawGroup(countyBorders,Appearance(false,false,range,catalog.ZoomScale),CountyColor);
            DrawGroup(cityBorders,Appearance(true,false,range,catalog.ZoomScale),CityColor);
            var selected=Selected;
            if(selected!=null)
            {
                seen.Clear();
                var style=Appearance(selected.IsCity,true,range,catalog.ZoomScale);
                foreach(int edge in selected.Ring)
                {
                    int id=Math.Abs(edge)-1;
                    if(seen.Add(id))DrawBorder(paths[id],style,Color.white);
                }
            }
            GL.End();
            GL.PopMatrix();

            void DrawGroup(List<int> group,LineStyle style,Color color)
            {
                if(style.Opacity<=0)return;
                foreach(int id in group)if(!pinned.Contains(id))DrawBorder(paths[id],style,color);
            }

            void DrawBorder(List<Segment> path,LineStyle style,Color color)
            {
                float radius=style.Pixels*.5f;
                foreach(var segment in path)
                {
                    Vector2 axis=(segment.B-segment.A).normalized;
                    Vector2 normal=new(-axis.y,axis.x);
                    Vector2 a=segment.A-axis*.25f,b=segment.B+axis*.25f;
                    color.a=style.Opacity;
                    Strip(a,b,normal,-radius,radius,color,color);
                    Color transparent=new(color.r,color.g,color.b,0);
                    Strip(a,b,normal,-radius-.85f,-radius,transparent,color);
                    Strip(a,b,normal,radius,radius+.85f,color,transparent);
                }
            }

            static void Strip(Vector2 a,Vector2 b,Vector2 normal,float lower,float upper,Color bottom,Color top)
            {
                GL.Color(bottom);GL.Vertex(a+normal*lower);GL.Vertex(b+normal*lower);
                GL.Color(top);GL.Vertex(b+normal*upper);GL.Vertex(a+normal*upper);
            }
        }

        static bool Clip(double x,double y,double dx,double dy,double minX,double minY,double maxX,double maxY,out double from,out double to)
        {
            from=0;to=1;
            return Axis(x,dx,minX,maxX,ref from,ref to)&&Axis(y,dy,minY,maxY,ref from,ref to);

            static bool Axis(double start,double delta,double low,double high,ref double from,ref double to)
            {
                if(Math.Abs(delta)<1e-12)return start>=low&&start<=high;
                double enter=(low-start)/delta,leave=(high-start)/delta;
                if(enter>leave)(enter,leave)=(leave,enter);
                from=Math.Max(from,enter);to=Math.Min(to,leave);
                return from<=to;
            }
        }

        public void Dispose()
        {
            map.Changed-=Invalidate;
            Object.Destroy(material);
        }
    }
}
