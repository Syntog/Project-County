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

        // PCW5 follows individual river bends. Cull runs of edges before
        // sampling the surface, including the full editable height range.
        sealed class SurveyPath
        {
            public const int Run=16;
            public readonly Bounds[] Runs;
            public readonly float[] Natural;

            public SurveyPath(IReadOnlyList<JurisdictionMap.Vertex> points)
            {
                Natural=new float[points.Count];
                Runs=new Bounds[(points.Count-2)/Run+1];
                for(int k=0;k<Runs.Length;k++)
                {
                    int start=k*Run,end=Math.Min(start+Run,points.Count-1);
                    var bounds=new Bounds(points[start].Point.RelativeTo(default),Vector3.zero);
                    for(int i=start+1;i<=end;i++)
                        bounds.Encapsulate(points[i].Point.RelativeTo(default,TerrainMap.MaxHeight));
                    // Include the half-metre lift and rounding after rebasing.
                    bounds.Expand(4);
                    Runs[k]=bounds;
                }
            }
        }

        public readonly struct Label
        {
            public readonly JurisdictionMap.Area Area;
            public readonly Rect Box;
            internal Label(JurisdictionMap.Area area,Rect box){Area=area;Box=box;}
        }

        internal static readonly Color StateColor=new Color32(163,226,255,255);
        internal static readonly Color StateShadow=new Color32(18,39,60,255);
        static readonly Color CountyColor=new(.99f,.80f,.48f);
        static readonly Color CityColor=new(.55f,.98f,.86f);
        static readonly Vector2[] LabelOffsets={
            new(0,-12),new(0,12),new(0,-34),new(0,34),new(-86,0),new(86,0),new(0,-57),new(0,57)
        };
        readonly Dictionary<int,List<Segment>> paths=new();
        readonly Dictionary<int,SurveyPath> survey=new();
        readonly Plane[] frustum=new Plane[6];
        readonly List<int> cityBorders=new(),countyBorders=new(),stateBorders=new();
        readonly List<(StateSurvey.State State,Rect Box)> stateLabels=new();
        readonly HashSet<int> pinned=new(),seen=new();
        readonly List<Label> labels=new();
        readonly List<JurisdictionMap.Area> labelOrder=new();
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
        public IReadOnlyList<(StateSurvey.State State,Rect Box)> StateLabels=>stateLabels;
        // Older maps have a single coupled county and city layer.
        public bool Visible {get;set;}=true;
        bool states=true,settlements=true;
        public bool StateLines {get=>map.World?.States!=null&&states;set=>states=value;}
        public bool SettlementLines {get=>map.World?.States==null?Visible:settlements;set=>settlements=value;}
        int Layers=>(Visible?1:0)|(SettlementLines?2:0)|(StateLines?4:0);
        int previousLayers;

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
            if(id!=selectedId)dirty=true;
            selectedId=id;
            pinned.Clear();
            var area=Selected;
            if(area!=null)foreach(int edge in area.Ring)pinned.Add(Math.Abs(edge)-1);
        }

        void Invalidate(TerrainMap.SampleArea _) => dirty=true;

        public bool IsLabel(Vector2 pointer)
        {
            if(StateLines)foreach(var label in stateLabels)if(label.Box.Contains(pointer))return true;
            foreach(var label in labels)
                if((label.Area.IsCity?SettlementLines:Visible)&&label.Box.Contains(pointer))return true;
            return false;
        }

        public void Prepare(Camera camera,MapPoint focus,MapPoint origin,float range,int width,int height)
        {
            if(catalog!=map.Jurisdictions)
            {
                catalog=map.Jurisdictions;
                Select(Selected?.Id);
                paths.Clear();survey.Clear();countyBorders.Clear();cityBorders.Clear();
                AddBorders(false,countyBorders);
                AddBorders(true,cityBorders);
                stateBorders.Clear();
                if(map.World?.States!=null)stateBorders.AddRange(map.World.States.BorderIds);
                labelOrder.Clear();
                labelOrder.AddRange(catalog.Areas);
                labelOrder.Sort((a,b)=>
                {
                    int priority=LabelOrder(a).CompareTo(LabelOrder(b));
                    return priority!=0?priority:string.CompareOrdinal(a.Id,b.Id);
                });
                dirty=true;
            }
            int layers=Layers;
            if(layers==0)return;
            if(!dirty&&layers==previousLayers&&width==previousWidth&&height==previousHeight&&range==previousRange&&
                camera.transform.position==previousPosition&&camera.transform.rotation==previousRotation&&
                previousOrigin.X==origin.X&&previousOrigin.Z==origin.Z)return;
            dirty=false;
            previousLayers=layers;
            previousWidth=width;previousHeight=height;previousRange=range;
            previousPosition=camera.transform.position;previousRotation=camera.transform.rotation;previousOrigin=origin;
            if(survey.Count>0)
            {
                // Match the five-pixel line margin used by AddProjected.
                var projection=camera.projectionMatrix;
                projection.m00*=width/(width+10f);
                projection.m11*=height/(height+10f);
                GeometryUtility.CalculateFrustumPlanes(projection*camera.worldToCameraMatrix,frustum);
            }
            float near=camera.nearClipPlane+.03f,far=camera.farClipPlane;
            if(Visible||StateLines)
                foreach(int index in Visible?countyBorders:stateBorders)ProjectBorder(index,paths[index]);
            if(SettlementLines&&Appearance(true,false,range,catalog.ZoomScale).Opacity>0)
                foreach(int index in cityBorders)ProjectBorder(index,paths[index]);
            else if(SettlementLines&&Selected is {IsCity:true})
                foreach(int index in pinned)ProjectBorder(index,paths[index]);

            void ProjectBorder(int index,List<Segment> output)
            {
                output.Clear();
                var points=catalog.BorderPoints(index);
                survey.TryGetValue(index,out var path);
                Vector3 world=default,screen=default;
                int last=-1;
                for(int i=1;i<points.Count;i++)
                {
                    if(path!=null&&(i-1)%SurveyPath.Run==0)
                    {
                        var bounds=path.Runs[(i-1)/SurveyPath.Run];
                        bounds.center-=origin.RelativeTo(default);
                        if(!GeometryUtility.TestPlanesAABB(frustum,bounds))
                        {
                            i+=SurveyPath.Run-1;
                            continue;
                        }
                    }
                    var a=points[i-1].Point;var b=points[i].Point;
                    double dx=b.X-a.X,dz=b.Z-a.Z;
                    double length=Math.Sqrt(dx*dx+dz*dz);
                    if(length<.01)continue;
                    var p=a;
                    if(path==null||last!=i-1)
                    {
                        world=p.RelativeTo(origin,Elevation(p,focus,range,path,i-1));
                        screen=camera.WorldToScreenPoint(world);
                    }
                    double distance=0;
                    while(distance<length)
                    {
                        double step=Math.Clamp(Math.Max(range*.019,Math.Max(Math.Abs(p.X-focus.X),Math.Abs(p.Z-focus.Z))*.024),12,19000);
                        distance=Math.Min(distance+step,length);
                        double t=distance/length;
                        p=distance==length?b:new MapPoint(a.X+dx*t,a.Z+dz*t);
                        var next=p.RelativeTo(origin,Elevation(p,focus,range,distance==length?path:null,i));
                        var nextScreen=camera.WorldToScreenPoint(next);
                        AddProjected(world,next,screen,nextScreen,output);
                        world=next;screen=nextScreen;
                    }
                    last=i;
                }
            }

            void AddProjected(Vector3 a,Vector3 b,Vector3 left,Vector3 right,List<Segment> output)
            {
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
                    if(paths.ContainsKey(id))continue;
                    paths[id]=new List<Segment>();
                    if(map.World?.Recipe.version>=5)survey[id]=new SurveyPath(catalog.BorderPoints(id));
                }
            }
        }

        float Elevation(MapPoint point,MapPoint focus,float range,SurveyPath path=null,int vertex=0)
        {
            // Only distant, immutable survey heights may be cached. Nearby
            // samples always reflect terrain edits and road grades.
            double separation=Math.Max(Math.Abs(point.X-focus.X),Math.Abs(point.Z-focus.Z));
            if(range<120000&&separation<120000)return Mathf.Max(map.Height(point),0)+.5f;
            if(path!=null&&path.Natural[vertex]>0)return path.Natural[vertex];
            float height=Mathf.Max(map.NaturalHeight(point.X,point.Z),0)+.5f;
            if(path!=null)path.Natural[vertex]=height;
            return height;
        }

        // Counties and their permanent seats get space first. Smaller surveyed
        // places are revealed as the player zooms in, before doing any projection.
        static int LabelOrder(JurisdictionMap.Area area)=>!area.IsCity?0:area.IsCountySeat?1:
            area.SettlementType switch {"Town"=>3,"Village"=>4,"Hamlet"=>5,_=>2};

        public void PlaceLabels(Camera camera,MapPoint focus,MapPoint origin,float range,float scale,
            Rect viewport,IReadOnlyList<Rect> reserved,Func<JurisdictionMap.Area,float> labelWidth,
            Func<StateSurvey.State,float> stateWidth)
        {
            labels.Clear();
            stateLabels.Clear();
            if(Layers==0||catalog==null)return;
            float distance=range/catalog.ZoomScale;
            if(distance<8000)return;
            if(StateLines&&distance>=85000)
            {
                foreach(var state in map.World.States.Areas)
                    if(Project(state.Label,out var anchor)&&Place(anchor,stateWidth(state),25,out var box))
                        stateLabels.Add((state,box));
            }
            if(!Visible&&!SettlementLines)return;
            // Give county names priority over seat names on dense surveys.
            // At nation scale their anchors may be only a few pixels apart.
            float span=float.PositiveInfinity;
            if(map.World?.Recipe.counties>16)
            {
                float miles=Mathf.Sqrt((float)map.World.States.LandSquareMiles/map.World.Recipe.counties);
                span=miles*1609.344f*viewport.height*camera.projectionMatrix.m11/(2*range);
            }
            foreach(var area in labelOrder)
            {
                bool city=area.IsCity;
                if(!(city?SettlementLines:Visible))continue;
                if(area.Id!=selectedId&&span<(city?165:110))continue;
                if(!city&&distance<(map.World?.Recipe.counties>16?22000:60000))continue;
                if(city&&!area.IsCountySeat&&!string.IsNullOrEmpty(area.CountyId))
                {
                    float limit=area.SettlementType switch {
                        "Hamlet"=>140000,"Village"=>260000,"Town"=>510000,_=>900000};
                    if(distance>limit)continue;
                }
                if(!Project(area.Label,out var anchor))continue;
                float width=Mathf.Clamp(labelWidth(area),city?49:68,210);
                float height=city?17:21;
                if(Place(anchor,width,height,out var box,span*.3f))labels.Add(new Label(area,box));
            }

            bool Place(Vector2 anchor,float width,float height,out Rect box,float maxShift=float.PositiveInfinity)
            {
                foreach(var offset in LabelOffsets)
                {
                    if(Mathf.Abs(offset.x)>maxShift||Mathf.Abs(offset.y)>maxShift)continue;
                    Vector2 at=anchor+offset;
                    box=new Rect(at.x-width*.5f,at.y-height*.5f,width,height);
                    if(box.xMin<viewport.xMin||box.xMax>viewport.xMax||
                        box.yMin<viewport.yMin||box.yMax>viewport.yMax)continue;
                    if(Available(box,reserved))return true;
                }
                box=default;
                return false;
            }

            bool Project(MapPoint point,out Vector2 location)
            {
                if(survey.Count>0&&!GeometryUtility.TestPlanesAABB(frustum,
                    new Bounds(point.RelativeTo(origin,TerrainMap.MaxHeight*.5f),new Vector3(4,TerrainMap.MaxHeight+4,4))))
                {location=default;return false;}
                Vector3 screen=camera.WorldToScreenPoint(point.RelativeTo(origin,Elevation(point,focus,range)));
                location=new Vector2(screen.x,previousHeight-screen.y)/scale;
                return screen.z>camera.nearClipPlane&&screen.z<camera.farClipPlane&&viewport.Contains(location);
            }
        }

        bool Available(Rect box,IReadOnlyList<Rect> reserved)
        {
            foreach(var rect in reserved)if(box.Overlaps(rect))return false;
            foreach(var label in stateLabels)if(box.Overlaps(label.Box))return false;
            foreach(var label in labels)if(box.Overlaps(label.Box))return false;
            return true;
        }

        public void Draw(int width,int height,float range,bool phaseView=false)
        {
            if(Layers==0||catalog==null||Event.current.type!=EventType.Repaint||!material.SetPass(0))return;
            GL.PushMatrix();
            GL.LoadPixelMatrix(0,width,height,0);
            GL.Begin(GL.QUADS);
            var countyStyle=Appearance(false,false,range,catalog.ZoomScale);
            if(map.IsProcedural)
            {
                // A full-world survey still needs visible lines behind its labels.
                float distance=Fade(75000,1600000,range);
                countyStyle=new LineStyle(Mathf.Lerp(2.2f,1.15f,distance),Mathf.Lerp(.85f,.74f,distance));
            }
            if(Visible)DrawGroup(countyBorders,countyStyle,phaseView?Color.gray:CountyColor);
            if(StateLines)
            {
                float widthPixels=Mathf.Lerp(3.6f,2.25f,Fade(75000,1050000,range));
                foreach(int id in stateBorders)
                    DrawBorder(paths[id],new LineStyle(widthPixels+2.5f,.92f),StateShadow);
                foreach(int id in stateBorders)
                    DrawBorder(paths[id],new LineStyle(widthPixels,1),StateColor);
            }
            if(SettlementLines)DrawGroup(cityBorders,Appearance(true,false,range,catalog.ZoomScale),phaseView?Color.white:CityColor);
            var selected=Selected;
            if(selected!=null&&(selected.IsCity?SettlementLines:Visible))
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
