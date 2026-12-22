using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    public sealed partial class RoadView : IDisposable
    {
        const float OverviewStart=12000,DetailStart=11000;
        const int OverviewChunkSize=16384;
        const float DetailBuffer=640;

        sealed class OverviewChunk
        {
            public readonly MapPoint Anchor;
            public readonly HashSet<RoadNetwork.Path> Roads=new();
            public MeshFilter Filter;
            public OverviewChunk(Vector2Int key)=>Anchor=new MapPoint(key.x*(double)OverviewChunkSize,key.y*(double)OverviewChunkSize);
        }

        static readonly Color Asphalt=new(.205f,.216f,.222f);
        static readonly Color Shoulder=new(.267f,.277f,.279f);
        static readonly Color Grass=new(.33f,.42f,.24f);
        static readonly Color Concrete=new(.66f,.65f,.60f);
        static readonly Color Gravel=new(.53f,.43f,.29f,.4f);
        static readonly Color White=new(.91f,.95f,.92f);
        static readonly Color Yellow=new(.96f,.76f,.24f);
        static readonly Color Invalid=new(1,.37f,.24f);
        static readonly Color Caution=new(1,.80f,.36f);
        static readonly Color CutRock=new(.76f,.65f,.54f);
        static readonly Color EarthFill=new(.50f,.77f,.60f);
        static readonly Color Subgrade=new(.37f,.31f,.23f,.35f);
        // Continue the shoulder into the graded terrain. Even the finest
        // terrain cells are wider than a gravel road. Use the same stations
        // as the surface so long climbs have no daylight under either edge.
        // Keep the toe close to the shoulder on the downhill side of tight
        // switchbacks, where the lower arm can already be cutting into rock.
        internal const float BankRun=4, BankDrop=8;
        readonly TerrainMap map;
        readonly Transform root,detailRoot,overviewRoot;
        readonly Dictionary<Vector2Int,OverviewChunk> overviewChunks=new();
        readonly HashSet<OverviewChunk> dirtyOverview=new();
        readonly Queue<MeshFilter> retiredDetail=new();
        readonly List<int> outsideRoads=new();
        readonly List<RoadNetwork.Junction> outsideJunctions=new();
        readonly Material pavement,guide;
        readonly MeshFilter ghost;
        readonly Mesh blueprint;
        readonly Dictionary<int,(MapPoint anchoring,MeshFilter filter)> meshes=new();
        readonly Dictionary<RoadNetwork.Junction,MeshFilter> junctionMeshes=new();
        readonly HashSet<int> pendingRoads=new();
        readonly HashSet<RoadNetwork.Path> bridges=new();
        readonly HashSet<RoadNetwork.Junction> pendingJunctions=new();
        readonly List<Vector3> vertices=new();
        readonly List<Color> colors=new();
        readonly List<int> triangles=new();
        MapPoint origin,detailFocus;
        double detailRadius;
        bool showDetail,detailAreaReady;
        int overviewMeshCount;
        RoadNetwork.Path diagnosticPath;
        MapPoint diagnosticAnchor;
        bool diagnosticAttached,diagnosticValid,diagnosticWarning;

        public RoadView(Transform parent,TerrainMap map)
        {
            this.map=map;
            root=new GameObject("Road network").transform;
            root.SetParent(parent,false);
            detailRoot=new GameObject("Detailed roads").transform;
            detailRoot.SetParent(root,false);
            detailRoot.gameObject.SetActive(false);
            overviewRoot=new GameObject("Regional roads").transform;
            overviewRoot.SetParent(root,false);
            overviewRoot.gameObject.SetActive(false);
            pavement=new Material(Resources.Load<Shader>("CountyRoad"));
            guide=new Material(Resources.Load<Shader>("CountyGuide"));
            guide.SetInt("_DepthTest",(int)UnityEngine.Rendering.CompareFunction.Always);
            ghost=Create("Road blueprint",guide,root);
            ghost.gameObject.layer=WorkshopCapture.OverlayLayer;
            blueprint=new Mesh{name="Road placement preview"};
            blueprint.MarkDynamic();
            ghost.sharedMesh=blueprint;
            ghost.gameObject.SetActive(false);
            map.Roads.Changed+=OnChanged;
            map.Roads.JunctionsChanged+=RefreshJunctions;
            map.Roads.Reset+=Reload;
            Reload();
        }

        MeshFilter Create(string label,Material material,Transform parent)
        {
            var item=new GameObject(label,typeof(MeshFilter),typeof(MeshRenderer));
            item.transform.SetParent(parent,false);
            item.GetComponent<MeshRenderer>().sharedMaterial=material;
            return item.GetComponent<MeshFilter>();
        }

        public void MoveOrigin(MapPoint next)
        {
            if(origin.X==next.X&&origin.Z==next.Z)return;
            ghost.transform.localPosition+=origin.RelativeTo(next);
            origin=next;
            foreach(var (anchoring,filter) in meshes.Values)filter.transform.localPosition=anchoring.RelativeTo(origin);
            foreach(var (node,filter) in junctionMeshes)filter.transform.localPosition=node.Point.RelativeTo(origin);
            foreach(var chunk in overviewChunks.Values)
                if(chunk.Filter)chunk.Filter.transform.localPosition=chunk.Anchor.RelativeTo(origin);
        }

        void OnChanged(RoadNetwork.Path path,bool added)
        {
            IndexOverview(path,added);
            // Reposition supports when a lower road is added or removed.
            if(showDetail)
                foreach(var deck in bridges)
                    if(deck!=path&&InDetailArea(deck)&&
                        deck.Area.MinX<=path.Area.MaxX&&deck.Area.MaxX>=path.Area.MinX&&
                        deck.Area.MinZ<=path.Area.MaxZ&&deck.Area.MaxZ>=path.Area.MinZ)pendingRoads.Add(deck.Road.id);
            int id=path.Road.id;
            if(!added)
            {
                pendingRoads.Remove(id);
                if(meshes.Remove(id,out var view))DestroyView(view.filter);
                return;
            }
            if(!showDetail||!InDetailArea(path))return;
            if(!path.Road.generated&&!path.Road.farmConnector)
            {
                pendingRoads.Remove(id);
                Show(path);
            }
            else pendingRoads.Add(id);
        }

        void Show(RoadNetwork.Path path)
        {
            int id=path.Road.id;
            if(meshes.TryGetValue(id,out var existing))
            {
                Build(path,existing.anchoring,existing.filter.sharedMesh,false,Color.white,1);
                return;
            }
            var filter=Create(path.Profile.Name+" segment "+id,pavement,detailRoot);
            MapPoint at=path.Road.Start;
            filter.transform.localPosition=at.RelativeTo(origin);
            var mesh=new Mesh{name=path.Profile.Name};
            Build(path,at,mesh,false,Color.white,1);
            filter.sharedMesh=mesh;
            meshes.Add(id,(at,filter));
        }

        void RefreshJunctions(HashSet<RoadNetwork.Path> paths,HashSet<RoadNetwork.Junction> nodes)
        {
            foreach(var path in paths)
            {
                if(overviewChunks.TryGetValue(OverviewKey(path),out var chunk))dirtyOverview.Add(chunk);
                if(showDetail&&map.Roads.Roads.ContainsKey(path.Road.id)&&InDetailArea(path))
                    pendingRoads.Add(path.Road.id);
            }
            foreach(var node in nodes)
            {
                if(!node.Paved)
                {
                    pendingJunctions.Remove(node);
                    if(junctionMeshes.Remove(node,out var old))DestroyView(old);
                }
                else if(showDetail&&InDetailArea(node.Point))pendingJunctions.Add(node);
            }
        }

        void RefreshJunction(RoadNetwork.Junction node)
        {
            if(!junctionMeshes.TryGetValue(node,out var filter))
            {
                filter=Create("Road junction",pavement,detailRoot);
                filter.sharedMesh=new Mesh{name="Junction pavement and corners"};
                junctionMeshes.Add(node,filter);
            }
            filter.transform.localPosition=node.Point.RelativeTo(origin);
            Clear();
            Junction(node,node.Point,false,Color.white);
            Upload(filter.sharedMesh);
        }

        void Reload()
        {
            ClearDetail();
            foreach(var chunk in overviewChunks.Values)
                if(chunk.Filter)DestroyView(chunk.Filter);
            bridges.Clear();
            overviewChunks.Clear();
            dirtyOverview.Clear();
            overviewMeshCount=0;
            foreach(var path in map.Roads.Roads.Values)IndexOverview(path,true);
        }

        void ClearDetail()
        {
            foreach(var (_,filter) in meshes.Values)RetireDetail(filter);
            foreach(var filter in junctionMeshes.Values)RetireDetail(filter);
            meshes.Clear();
            junctionMeshes.Clear();
            pendingRoads.Clear();
            pendingJunctions.Clear();
            detailAreaReady=false;
        }

        void RetireDetail(MeshFilter filter)
        {
            filter.gameObject.SetActive(false);
            retiredDetail.Enqueue(filter);
        }

        bool InDetailArea(MapPoint point)=>Math.Abs(point.X-detailFocus.X)<=detailRadius&&
            Math.Abs(point.Z-detailFocus.Z)<=detailRadius;

        bool InDetailArea(RoadNetwork.Path path)
        {
            var area=path.Area;
            return area.MinX*TerrainMap.Spacing<=detailFocus.X+detailRadius&&
                area.MaxX*TerrainMap.Spacing>=detailFocus.X-detailRadius&&
                area.MinZ*TerrainMap.Spacing<=detailFocus.Z+detailRadius&&
                area.MaxZ*TerrainMap.Spacing>=detailFocus.Z-detailRadius;
        }

        void RefreshDetailArea(MapPoint focus,double radius)
        {
            detailFocus=focus;
            detailRadius=radius;
            pendingRoads.RemoveWhere(id=>!InDetailArea(map.Roads.Roads[id]));
            pendingJunctions.RemoveWhere(node=>!InDetailArea(node.Point));
            outsideRoads.Clear();
            outsideJunctions.Clear();
            foreach(var (id,view) in meshes)
            {
                if(InDetailArea(map.Roads.Roads[id]))continue;
                RetireDetail(view.filter);
                outsideRoads.Add(id);
            }
            foreach(int id in outsideRoads)meshes.Remove(id);
            foreach(var (node,view) in junctionMeshes)
            {
                if(InDetailArea(node.Point))continue;
                RetireDetail(view);
                outsideJunctions.Add(node);
            }
            foreach(var node in outsideJunctions)junctionMeshes.Remove(node);
            foreach(var path in map.Roads.Roads.Values)
            {
                if(!InDetailArea(path))continue;
                if(!meshes.ContainsKey(path.Road.id))pendingRoads.Add(path.Road.id);
                foreach(var node in path.Junctions)
                    if(node.Paved&&InDetailArea(node.Point)&&!junctionMeshes.ContainsKey(node))pendingJunctions.Add(node);
            }
            detailAreaReady=true;
        }

        static Vector2Int OverviewKey(RoadNetwork.Path path)=>new(
            (int)(path.Road.x0/OverviewChunkSize),(int)(path.Road.z0/OverviewChunkSize));

        void IndexOverview(RoadNetwork.Path path,bool added)
        {
            if(path.Road.structure==RoadStructure.Bridge)
            {
                if(added)bridges.Add(path);
                else bridges.Remove(path);
            }
            var key=OverviewKey(path);
            if(added)
            {
                if(!overviewChunks.TryGetValue(key,out var newChunk))
                    overviewChunks.Add(key,newChunk=new OverviewChunk(key));
                newChunk.Roads.Add(path);
                dirtyOverview.Add(newChunk);
                return;
            }
            if(!overviewChunks.TryGetValue(key,out var chunk))return;
            chunk.Roads.Remove(path);
            if(chunk.Roads.Count>0){dirtyOverview.Add(chunk);return;}
            dirtyOverview.Remove(chunk);
            overviewChunks.Remove(key);
            if(chunk.Filter){DestroyView(chunk.Filter);overviewMeshCount--;}
        }

        void UpdateOverview(MapPoint focus)
        {
            if(dirtyOverview.Count==0)return;
            OverviewChunk nearest=null;
            double best=double.PositiveInfinity;
            foreach(var chunk in dirtyOverview)
            {
                double dx=chunk.Anchor.X+OverviewChunkSize*.5-focus.X;
                double dz=chunk.Anchor.Z+OverviewChunkSize*.5-focus.Z;
                double distance=dx*dx+dz*dz;
                if(distance>=best)continue;
                nearest=chunk;best=distance;
            }
            dirtyOverview.Remove(nearest);
            if(!nearest.Filter)
            {
                nearest.Filter=Create("Regional road mesh",pavement,overviewRoot);
                nearest.Filter.transform.localPosition=nearest.Anchor.RelativeTo(origin);
                nearest.Filter.sharedMesh=new Mesh{name="Regional road surfaces"};
                overviewMeshCount++;
            }
            Clear();
            foreach(var path in nearest.Roads)
            {
                var stations=path.Stations;
                int step=Math.Max(1,Math.Min((stations.Length-1)/4,(int)(128*(stations.Length-1)/path.Length)));
                if(path.Road.generated&&path.Road.cubic)step=Math.Min(step,Math.Max(1,(stations.Length-1)/10));
                float width=path.Profile.HalfWidth;
                Color color=path.Profile.Gravel?Gravel:Asphalt;
                var first=stations[0];
                for(int i=0;i<stations.Length-1;)
                {
                    i=Math.Min(i+step,stations.Length-1);
                    var last=stations[i];
                    Quad(first.Offset(-width).RelativeTo(nearest.Anchor,first.Height+.35f),
                        first.Offset(width).RelativeTo(nearest.Anchor,first.Height+.35f),
                        last.Offset(-width).RelativeTo(nearest.Anchor,last.Height+.35f),
                        last.Offset(width).RelativeTo(nearest.Anchor,last.Height+.35f),color);
                    first=last;
                }
            }
            Upload(nearest.Filter.sharedMesh);
        }

        internal void UpdatePending(MapPoint focus,float range)
        {
            for(int i=0;i<32&&retiredDetail.TryDequeue(out var retired);i++)DestroyView(retired);
            bool detail=range<(showDetail?OverviewStart:DetailStart);
            if(detail!=showDetail)
            {
                showDetail=detail;
                if(!detail)
                {
                    detailRoot.gameObject.SetActive(false);
                    ClearDetail();
                }
            }
            if(!showDetail)
            {
                overviewRoot.gameObject.SetActive(true);
                UpdateOverview(focus);
                return;
            }
            double radius=Math.Clamp(range*1.45,700,14500)+DetailBuffer;
            if(!detailAreaReady||Math.Abs(radius-detailRadius)>DetailBuffer*.5||
                Math.Abs(focus.X-detailFocus.X)>DetailBuffer*.5||Math.Abs(focus.Z-detailFocus.Z)>DetailBuffer*.5)
                RefreshDetailArea(focus,radius);
            if(pendingRoads.Count==0&&pendingJunctions.Count==0)
            {
                overviewRoot.gameObject.SetActive(false);
                detailRoot.gameObject.SetActive(true);
                return;
            }
            long deadline=Stopwatch.GetTimestamp()+Stopwatch.Frequency/450;
            for(int count=0;count<2&&pendingRoads.Count!=0&&(count==0||Stopwatch.GetTimestamp()<deadline);count++)
            {
                RoadNetwork.Path nearest=null;
                double best=double.PositiveInfinity;
                foreach(int id in pendingRoads)
                {
                    var path=map.Roads.Roads[id];
                    var box=path.Area;
                    double dx=focus.X-Math.Clamp(focus.X,box.MinX*TerrainMap.Spacing,box.MaxX*TerrainMap.Spacing);
                    double dz=focus.Z-Math.Clamp(focus.Z,box.MinZ*TerrainMap.Spacing,box.MaxZ*TerrainMap.Spacing);
                    double distance=dx*dx+dz*dz;
                    if(distance>=best)continue;
                    nearest=path;best=distance;
                }
                pendingRoads.Remove(nearest.Road.id);
                Show(nearest);
            }
            for(int count=0;count<4&&pendingJunctions.Count!=0&&
                (count==0&&pendingRoads.Count==0||Stopwatch.GetTimestamp()<deadline);count++)
            {
                RoadNetwork.Junction nearest=null;
                double best=double.PositiveInfinity;
                foreach(var node in pendingJunctions)
                {
                    double dx=focus.X-node.Point.X,dz=focus.Z-node.Point.Z;
                    double distance=dx*dx+dz*dz;
                    if(distance>=best)continue;
                    nearest=node;best=distance;
                }
                pendingJunctions.Remove(nearest);
                RefreshJunction(nearest);
            }
            if(meshes.Count>0)
            {
                overviewRoot.gameObject.SetActive(false);
                detailRoot.gameObject.SetActive(true);
            }
        }

        public void Hide()=>ghost.gameObject.SetActive(false);

        public void Anchor(MapPoint point,bool snapped,float scale)
        {
            diagnosticPath=null;
            diagnosticAnchor=point;
            diagnosticAttached=snapped;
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
            diagnosticPath=path;
            diagnosticValid=valid;
            diagnosticWarning=warning;
            ghost.transform.localPosition=Vector3.zero;
            Color guideColor=path.Road.structure switch
            {
                RoadStructure.Bridge=>new Color(.18f,.85f,1),
                RoadStructure.Tunnel=>new Color(.76f,.49f,1),
                _=>warning?Caution:Color.white
            };
            Build(path,origin,blueprint,true,valid?guideColor:Invalid,scale);
            ghost.gameObject.SetActive(true);
        }

        internal WorkshopRenderDiagnostics.RoadState DiagnosticState(string rejection)
        {
            bool active=ghost.gameObject.activeInHierarchy;
            var path=active?diagnosticPath:null;
            var state=new WorkshopRenderDiagnostics.RoadState {
                roadShader=pavement.shader.name,guideShader=guide.shader.name,
                previewVisible=active,roadMeshes=meshes.Count,junctionMeshes=junctionMeshes.Count,
                regionalRoadMeshes=overviewRoot.gameObject.activeSelf?overviewMeshCount:0,
                placementMessage=active?rejection:null
            };
            if(!active)return state;
            if(path==null)
            {
                state.previewKind="anchor";
                state.anchorX=diagnosticAnchor.X;
                state.anchorZ=diagnosticAnchor.Z;
                state.anchorSnapped=diagnosticAttached;
                return state;
            }
            state.previewKind="segment";
            state.previewRoadType=path.Profile.Name;
            state.previewAccepted=diagnosticValid;
            state.previewWarning=diagnosticWarning;
            state.previewLengthMeters=path.Length;
            state.previewGradePercent=path.GradePercent;
            state.previewTurnDegrees=path.CurveAngle;
            state.startX=path.Road.Start.X;state.startZ=path.Road.Start.Z;
            state.endX=path.Road.End.X;state.endZ=path.Road.End.Z;
            state.junctions=new WorkshopRenderDiagnostics.RoadJunction[Math.Min(path.Junctions.Count,96)];
            for(int i=0;i<state.junctions.Length;i++)
            {
                var node=path.Junctions[i];
                state.junctions[i]=new WorkshopRenderDiagnostics.RoadJunction {
                    x=node.Point.X,z=node.Point.Z,elevation=node.Height,
                    arms=node.Arms.Length,paved=node.Paved,gradingRadiusMeters=node.FlattenRadius
                };
            }
            return state;
        }

        internal void DrawDiagnosticMarkers(Camera camera,int width,int height)
        {
            if(!ghost.gameObject.activeInHierarchy||!guide.SetPass(0))return;
            GL.Begin(GL.LINES);
            try
            {
                if(diagnosticPath==null)
                {
                    Identify(diagnosticAnchor,map.Height(diagnosticAnchor),diagnosticAttached?Color.cyan:Color.white,8);
                    return;
                }
                var path=diagnosticPath;
                Identify(path.Stations[0].Point,path.Stations[0].Height,Color.white,9);
                Identify(path.Stations[^1].Point,path.Stations[^1].Height,
                    diagnosticValid?(diagnosticWarning?Caution:Color.cyan):Invalid,10);
                foreach(var node in path.Junctions)
                    Identify(node.Point,node.Height,node.Paved?Color.magenta:Color.yellow,7);
            }
            finally {GL.End();}

            void Identify(MapPoint point,float heightMeters,Color color,float radius)
            {
                Vector3 p=camera.WorldToViewportPoint(point.RelativeTo(origin,heightMeters+.5f));
                if(p.z<=0||p.x<0||p.x>1||p.y<0||p.y>1)return;
                float x=p.x*width,y=p.y*height;
                GL.Color(color);
                GL.Vertex3(x-radius,y,0);GL.Vertex3(x+radius,y,0);
                GL.Vertex3(x,y-radius,0);GL.Vertex3(x,y+radius,0);
            }
        }

        void Build(RoadNetwork.Path path,MapPoint at,Mesh target,bool preview,Color tint,float scale)
        {
            Clear();
            RoadProfile profile=path.Profile;
            float median=profile.MedianHalf,edge=profile.HalfWidth;
            float lanes=profile.TravelEdge;
            float inner=median+profile.TurnHalf+profile.InsideShoulder;
            float lineWidth=preview?Mathf.Clamp(scale*.0006f,.22f,Mathf.Min(1.6f,profile.Lane*.27f)):.20f;
            Color main=preview?new Color(tint.r,tint.g,tint.b,.28f):profile.Gravel?Gravel:Asphalt;
            Color shoulder=preview?new Color(tint.r,tint.g,tint.b,.47f):profile.Gravel?Gravel*.89f:Shoulder;
            Color medianColor=preview?new Color(tint.r,tint.g,tint.b,.14f):Grass;
            Color line=preview?new Color(tint.r,tint.g,tint.b,.98f):White;
            Color medianLine=preview?line:Yellow;
            var openings=new List<(float from,float to)>();
            foreach(var junction in path.Junctions)if(junction.Paved)openings.Add(junction.Cut(path));
            if(path.Road.turnaround)openings.Add((path.Length-RoadNetwork.TurnaroundRadius,path.Length));
            openings.Sort((a,b)=>a.from.CompareTo(b.from));
            var sections=new List<(float from,float to)>();
            float cursor=0;
            foreach(var (from,to) in openings)
            {
                if(from>cursor)sections.Add((cursor,from));
                cursor=Mathf.Max(to,cursor);
            }
            if(cursor<path.Length)sections.Add((cursor,path.Length));
            if(preview&&!path.Structured)Earthwork();
            if(median>0)
            {
                Strip(-median,0,medianColor);
                Strip(0,median,medianColor);
            }
            if(profile.TurnHalf>0)Strip(-profile.TurnHalf,profile.TurnHalf,main);
            if(path.Road.type is RoadType.RegionalHighway or RoadType.PavedCounty or RoadType.Collector or RoadType.LocalStreet)
            {
                float offset=path.Road.type==RoadType.RegionalHighway?lineWidth*.8f:0;
                Mark(-offset,medianLine);
                if(offset>0)Mark(offset,medianLine);
            }
            for(int side=-1;side<=1;side+=2)
            {
                if(profile.InsideShoulder>0)Strip(side*median,side*inner,shoulder);
                Strip(side*inner,side*lanes,main);
                if(profile.Shoulder>0)Strip(side*lanes,side*edge,shoulder);
                if(profile.Sidewalk>0)
                {
                    Color walk=preview?shoulder:Concrete;
                    Strip(side*lanes,side*edge,walk,.13f);
                    Strip(side*lanes,side*(lanes+.12f),walk*.78f,.065f);
                    if(preview)Mark(side*lanes,line);
                }
                if(median>0)Mark(side*inner,medianLine);
                if(profile.TurnHalf>0)
                {
                    float turnLineWidth=preview?lineWidth:Mathf.Max(lineWidth,.32f);
                    Strip(side*inner-turnLineWidth*.5f,side*inner+turnLineWidth*.5f,medianLine,.05f);
                    if(!preview)TurnArrows(side);
                }
                if(path.Road.type is RoadType.Interstate or RoadType.RegionalHighway or RoadType.DividedHighway)Mark(side*lanes,line);
                if(preview)Strip(side*edge-lineWidth,side*edge+lineWidth,line,.05f);
                else
                {
                    foreach(var (from,to) in sections)
                    {
                        if(!path.Structured)Bank(from,to,side);
                        else
                        {
                            Bank(from,Mathf.Min(to,path.SpanStart),side);
                            Bank(Mathf.Max(from,path.SpanEnd),to,side);
                        }
                    }
                }
                for(int lane=1;lane<profile.LanesPerSide;lane++)Dash(side*(inner+lane*profile.Lane),line);
            }
            if(path.Road.turnaround)Turnaround();
            if(preview)
            {
                if(sections.Count>0&&sections[0].from==0)EndCap(path.Stations[0]);
                if(sections.Count>0&&sections[^1].to==path.Length)EndCap(path.Stations[^1]);
                foreach(var junction in path.Junctions)if(junction.Paved)Junction(junction,at,true,tint);
            }
            else
            {
                if(sections.Count>0&&sections[0].from==0)CloseBed(path.Stations[0]);
                if(sections.Count>0&&sections[^1].to==path.Length)CloseBed(path.Stations[^1]);
                if(path.Structured)BuildStructure(path,at);
            }
            Upload(target);

            void Mark(float lateral,Color color)=>Strip(lateral-lineWidth*.5f,lateral+lineWidth*.5f,color,.035f);

            // Join the asphalt, curb, sidewalk and subgrade to the last full
            // cross-section. Trimming the straight strips keeps paint and
            // sidewalks out of the turning area with no overlapping pavement.
            void Turnaround()
            {
                const float radius=RoadNetwork.TurnaroundRadius;
                const int segments=48;
                var mouth=path.At(path.Length-radius);
                var mid=Point(mouth,0,0);
                var center=Point(path.Stations[^1],0,0);
                var forward=new Vector3(center.x-mid.x,0,center.z-mid.z).normalized;
                var left=new Vector3(-forward.z,0,forward.x);
                float asphaltRadius=radius-profile.Sidewalk;
                float innerAngle=Mathf.PI-Mathf.Asin(lanes/asphaltRadius);
                float outerAngle=Mathf.PI-Mathf.Asin(edge/radius);
                float curbY=profile.Elevation(center.y,lanes);
                float walkY=profile.Elevation(center.y,edge)+.13f;
                var rise=Vector3.up*.13f;
                var drop=Vector3.down*BankDrop;
                var previous=Point(mouth,lanes,0);
                var lastTop=Point(mouth,edge,.13f);
                var walk=preview?shoulder:Concrete;
                Triangle(center,mid,previous,main);
                for(int i=0;i<=segments;i++)
                {
                    float t=1-2*i/(float)segments;
                    Segment(Arc(innerAngle*t,asphaltRadius,curbY),Arc(outerAngle*t,radius,walkY));
                }
                Segment(Point(mouth,-lanes,0),Point(mouth,-edge,.13f));
                Triangle(center,previous,mid,main);

                Vector3 Arc(float angle,float r,float y)=>new Vector3(center.x,y,center.z)+
                    (forward*Mathf.Cos(angle)+left*Mathf.Sin(angle))*r;

                void Segment(Vector3 curb,Vector3 top)
                {
                    Triangle(center,previous,curb,main);
                    Quad(previous,previous+rise,curb,curb+rise,walk*.8f);
                    Quad(previous+rise,lastTop,curb+rise,top,walk);
                    if(preview)
                    {
                        var up=Vector3.up*.05f;
                        float portion=Mathf.Clamp01(lineWidth/profile.Sidewalk);
                        Quad(lastTop+up,Vector3.Lerp(lastTop,previous+rise,portion)+up,
                            top+up,Vector3.Lerp(top,curb+rise,portion)+up,line);
                    }
                    else Quad(lastTop,lastTop+drop,top,top+drop,Subgrade);
                    previous=curb;lastTop=top;
                }
            }

            void Dash(float lateral,Color color)
            {
                float spacing=preview?Mathf.Max(14,scale*.009f):12;
                for(float meters=2;meters<path.Length;meters+=spacing)
                {
                    foreach(var (from,to) in sections)
                    {
                        float start=Mathf.Max(meters,from),end=Mathf.Min(meters+spacing*.30f,to);
                        if(end>start)StripRange(lateral-lineWidth*.5f,lateral+lineWidth*.5f,color,.045f,start,end);
                    }
                }
            }

            void TurnArrows(int side)
            {
                for(float distance=24+(side>0?16:0);distance<path.Length-5;distance+=42)
                {
                    if(!sections.Exists(section=>distance-2>=section.from&&distance+2<=section.to))continue;
                    var tail=path.At(distance-side*1.65f);
                    var neck=path.At(distance);
                    float offset=-side*.45f;
                    Quad(Point(tail,offset-.13f,.045f),Point(tail,offset+.13f,.045f),
                        Point(neck,offset-.13f,.045f),Point(neck,offset+.13f,.045f),line);
                    var left=Point(path.At(distance-.34f),side*.28f,.045f);
                    var right=Point(path.At(distance+.34f),side*.28f,.045f);
                    var tip=Point(neck,side*.96f,.045f);
                    Quad(Point(path.At(distance-.13f),offset,.045f),Point(path.At(distance+.13f),offset,.045f),
                        Point(path.At(distance-.13f),side*.36f,.045f),Point(path.At(distance+.13f),side*.36f,.045f),line);
                    Quad(left,right,tip,tip,line);
                }
            }

            void Earthwork()
            {
                const int bands=6;
                for(int side=-1;side<=1;side+=2)
                {
                    var previousEdge=path.Stations[0];
                    float previousWidth=RoadNetwork.Footprint(map,previousEdge,side,profile);
                    var lastRow=new Vector3[bands+1];
                    var nextRow=new Vector3[bands+1];
                    FillRow(lastRow,previousEdge,previousWidth,side);
                    for(int i=1;i<path.Stations.Length;i++)
                    {
                        var station=path.Stations[i];
                        float width=RoadNetwork.Footprint(map,station,side,profile);
                        FillRow(nextRow,station,width,side);
                        float change=map.GroundHeight(station.Offset(side*profile.GradingEdge))-station.Height+profile.GradeDepth;
                        Color grading=change>1?CutRock:change<-1?EarthFill:line;
                        if(profile.Ditches)
                        {
                            float ditch=profile.GradingEdge;
                            grading.a=.48f;
                            Quad(Earth(previousEdge,side*(ditch-lineWidth)),Earth(previousEdge,side*(ditch+lineWidth)),
                                Earth(station,side*(ditch-lineWidth)),Earth(station,side*(ditch+lineWidth)),grading);
                        }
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

            Vector3 Earth(RoadNetwork.Station station,float lateral)
            {
                MapPoint point=station.Offset(lateral);
                float height=RoadNetwork.GradedHeight(station.Height,Mathf.Abs(lateral),map.GroundHeight(point),profile);
                return point.RelativeTo(at,height+.13f);
            }

            void FillRow(Vector3[] row,RoadNetwork.Station station,float width,int side)
            {
                for(int i=0;i<row.Length;i++)
                {
                    float lateral=Mathf.Lerp(edge,width,i/(float)(row.Length-1));
                    MapPoint p=station.Offset(side*lateral);
                    float height=RoadNetwork.GradedHeight(station.Height,lateral,map.GroundHeight(p),profile);
                    row[i]=p.RelativeTo(at,height+.1f);
                }
            }
            void Strip(float left,float right,Color color,float lift=0)
            {
                foreach(var (from,to) in sections)StripRange(left,right,color,lift,from,to);
            }

            void Bank(float from,float to,int side)
            {
                if(to<=from)return;
                float run=profile.Sidewalk>0?0:BankRun;
                StripRange(side*edge,side*(edge+run),Subgrade,profile.Sidewalk>0?.13f:0,from,to,true);
            }

            void CloseBed(RoadNetwork.Station end)
            {
                // The bank meets a matching section at tangent joins. Cap
                // only open ends so there are no internal faces along a curve.
                if(path.Junctions.Exists(j=>Mathf.Abs(j.Roads[path]-end.Distance)<1))return;
                float run=profile.Sidewalk>0?0:BankRun;
                var center=Point(end,0,0);
                for(int side=-1;side<=1;side+=2)
                {
                    var top=Point(end,side*edge,profile.Sidewalk>0?.13f:0);
                    var toe=end.Offset(side*(edge+run)).RelativeTo(at,top.y-BankDrop);
                    Quad(center,center-Vector3.up*BankDrop,top,toe,Subgrade);
                }
            }

            void StripRange(float left,float right,Color color,float lift,float from,float to,bool bank=false)
            {
                var a=path.At(from);
                int i=Array.BinarySearch(path.Stations,a,StationDistanceComparer.Instance);
                i=i<0?~i:i+1;
                for(;i<path.Stations.Length&&path.Stations[i].Distance<to;i++)
                {
                    var b=path.Stations[i];
                    Quad(Point(a,left,lift),Outside(a),Point(b,left,lift),Outside(b),color);
                    a=b;
                }
                var end=path.At(to);
                Quad(Point(a,left,lift),Outside(a),Point(end,left,lift),Outside(end),color);

                Vector3 Outside(RoadNetwork.Station s)=>bank?
                    s.Offset(right).RelativeTo(at,profile.Elevation(s.Height,left)+lift-BankDrop):Point(s,right,lift);
            }
            Vector3 Point(RoadNetwork.Station station,float lateral,float lift)
            {
                MapPoint point=station.Offset(lateral);
                float height=profile.Elevation(station.Height,lateral)+lift;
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

        sealed class StationDistanceComparer : IComparer<RoadNetwork.Station>
        {
            public static readonly StationDistanceComparer Instance=new();
            public int Compare(RoadNetwork.Station a,RoadNetwork.Station b)=>a.Distance.CompareTo(b.Distance);
        }

        void Junction(RoadNetwork.Junction node,MapPoint at,bool preview,Color tint)
        {
            float lift=preview?.18f:0;
            var center=node.Point.RelativeTo(at,node.Height+lift);
            Color fill=preview?new Color(tint.r,tint.g,tint.b,.54f):Asphalt;
            Color curb=preview?new Color(tint.r,tint.g,tint.b,.77f):Concrete;
            if(!preview)
            {
                bool gravel=true;
                foreach(var road in node.Roads.Keys)gravel&=road.Profile.Gravel;
                if(gravel)fill=Gravel;
            }
            for(int i=0;i<node.Arms.Length;i++)
            {
                var a=node.Arms[i];
                var b=node.Arms[(i+1)%node.Arms.Length];
                var ap=a.Portal;var bp=b.Portal;
                Vector3 left=Edge(a,ap,1,0),right=Edge(a,ap,-1,0);
                Vector3 mid=ap.Point.RelativeTo(at,ap.Height+lift);
                Triangle(center,right,mid,fill);
                Triangle(center,mid,left,fill);
                Vector3 next=Edge(b,bp,-1,0);
                Vector3 outerLeft=Edge(a,ap,1,a.Road.Profile.Sidewalk);
                Vector3 outerNext=Edge(b,bp,-1,b.Road.Profile.Sidewalk);
                Vector3 control=Corner(left,next,a,b),outerControl=Corner(outerLeft,outerNext,a,b);
                bool hasWalk=a.Road.Profile.Sidewalk>0||b.Road.Profile.Sidewalk>0;
                Vector3 riseA=Lip(a),riseB=Lip(b),slopeA=Slope(a,1),slopeB=Slope(b,-1);
                Vector3 previous=left,lastRise=riseA;
                Vector3 lastTop=outerLeft+riseA,lastToe=lastTop+slopeA;
                for(int k=1;k<=10;k++)
                {
                    float t=k/10f;
                    Vector3 p=Vector3.Lerp(Vector3.Lerp(left,control,t),Vector3.Lerp(control,next,t),t);
                    Triangle(center,previous,p,fill);
                    // Taper a sidewalk down to the road and share its outside
                    // edge with the bank all the way through a change of type.
                    Vector3 rise=Vector3.Lerp(riseA,riseB,t);
                    Vector3 top=p;
                    if(hasWalk)
                    {
                        top=Vector3.Lerp(Vector3.Lerp(outerLeft,outerControl,t),Vector3.Lerp(outerControl,outerNext,t),t)+rise;
                        Quad(previous+lastRise,lastTop,p+rise,top,curb);
                        Quad(previous,previous+lastRise,p,p+rise,curb*.80f);
                    }
                    if(!preview)
                    {
                        var toe=top+Vector3.Lerp(slopeA,slopeB,t);
                        Quad(lastTop,lastToe,top,toe,Subgrade);
                        lastToe=toe;
                    }
                    previous=p;lastTop=top;lastRise=rise;
                }
            }

            static Vector3 Lip(RoadNetwork.Arm arm)=>arm.Road.Profile.Sidewalk>0?Vector3.up*.13f:Vector3.zero;
            static Vector3 Slope(RoadNetwork.Arm arm,int side)
            {
                var d=arm.Portal.Direction;
                float width=arm.Road.Profile.Sidewalk>0?0:BankRun*side*arm.Sign;
                return new Vector3(-d.y*width,-BankDrop,d.x*width);
            }

            Vector3 Edge(RoadNetwork.Arm arm,RoadNetwork.Station station,int side,float extra)
            {
                var profile=arm.Road.Profile;
                float offset=side*arm.Sign*(profile.TravelEdge+profile.Shoulder+extra);
                return station.Offset(offset).RelativeTo(at,profile.Elevation(station.Height,offset)+lift);
            }

            static Vector3 Corner(Vector3 a,Vector3 b,RoadNetwork.Arm first,RoadNetwork.Arm second)
            {
                var u=first.Portal.Direction*first.Sign;
                var v=second.Portal.Direction*second.Sign;
                float cross=u.x*v.y-u.y*v.x;
                if(cross<=.05f)return (a+b)*.5f;
                Vector3 delta=a-b;
                float t=(delta.x*v.y-delta.z*v.x)/cross,s=(delta.x*u.y-delta.z*u.x)/cross;
                if(t<0||s<0||t>first.Trim+3||s>second.Trim+3)return (a+b)*.5f;
                return new Vector3(a.x-t*u.x,(a.y+b.y)*.5f,a.z-t*u.y);
            }
        }

        void Triangle(Vector3 a,Vector3 b,Vector3 c,Color color)
        {
            int i=vertices.Count;
            vertices.Add(a);vertices.Add(b);vertices.Add(c);
            colors.Add(color);colors.Add(color);colors.Add(color);
            triangles.Add(i);triangles.Add(i+1);triangles.Add(i+2);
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
            map.Roads.JunctionsChanged-=RefreshJunctions;
            map.Roads.Reset-=Reload;
            ClearDetail();
            while(retiredDetail.TryDequeue(out var retired))DestroyView(retired);
            foreach(var chunk in overviewChunks.Values)
                if(chunk.Filter)DestroyView(chunk.Filter);
            root.gameObject.SetActive(false);
            Object.Destroy(blueprint);Object.Destroy(root.gameObject);
            Object.Destroy(pavement);Object.Destroy(guide);
        }
    }
}
