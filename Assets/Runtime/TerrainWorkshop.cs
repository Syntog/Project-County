using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop : MonoBehaviour
    {
        const float MinDistance=28, EditDistance=10500;
        static readonly Color Ink=new(.06f,.13f,.15f);
        static readonly Color Accent=new(.51f,.86f,.75f);
        static readonly Color Warm=new(.98f,.78f,.44f);
        static readonly Color Muted=new(.66f,.75f,.74f);
        static readonly int[] SimulationSpeeds={1,3,5,10};
        static readonly GUIContent[] SimulationLabels={new("1×"),new("3×"),new("5×"),new("10×")};
        TerrainMap map;
        enum RoadMode {Straight,Curved,Parallel,Remove}
        public SimulationClock Clock {get;private set;}
        TerrainSession session;
        WaterWorld water;
        WaterView waterView;
        RoadView roadView;
        TownView townView;
        FarmView farmView;
        FarmSimulation.Farm hoveredFarm;
        WorkshopCapture capture;
        JurisdictionOverlay boundaries;
        readonly List<Rect> boundaryReservations=new(10);
        Vector2 areaScroll,townListScroll;
        bool cityTool,townPending,hoverOnMap;
        int selectedTown;
        MapPoint hoveredPoint;
        RoadMode roadMode;
        RoadType roadType;
        bool roadTool,hasRoadStart,hasRoadBend,roadPreviewVisible,waitingForRoad,cancelingRoad;
        int parallelRoad,parallelSide=1,roadPlacementVersion,continuationRoad;
        float roadSpacing=68,nextRoadPreview;
        MapPoint roadStart,roadBend,lastRoadCursor;
        RoadNetwork.Blueprint roadPreview;
        bool waterTool;
        float waterRate=4500;
        bool multiplayerOpen,uiTextFocused;
        bool guestSculpting;
        string address="127.0.0.1",portText="7777",networkNotice="";
        float uiScale=1;
        Rect sessionButton,networkPanel,boundaryButton,areaPanel;
        TerrainTiles tiles;
        Camera cameraView;
        MapPoint focus,origin;
        MapPoint previousFocus=new(double.NaN,double.NaN);
        MapPoint hoverOrigin;
        Ray hoverRay;
        bool hoverDirty=true;
        JurisdictionMap hudJurisdictions;
        JurisdictionMap.Area currentCounty,currentCity;
        float focusHeight;
        float range=5400,heading=-8,pitch=54,radius=280,strength=.70f,targetHeight=80;
        float heldSeconds,noticeUntil;
        bool contours,editing,picking,sculpting,editingHeightText;
        string notice="",targetText="80";
        BrushMode brushMode;
        LineRenderer ring;
        Material ringMaterial;
        Texture2D overview,overviewRoads,panelTexture,buttonTexture,highlightTexture;
        Texture2D titleArtwork,titleShade,brandLogo;
        bool openWorkshop,framingRegion,hasLegacyDemoSave;
        GUIStyle panel,title,caption,body,action,activeAction,field;
        GUIStyle countyTag,cityTag,activeCountyTag,activeCityTag;
        Rect banner,toolbar,inspector,navigation,simulationControls;
        Rect overviewRect;
        Rect automaticFarmsButton,generatedRoadsButton;
        Rect overlayControls;
        bool roadOverlay,farmOverlay;
        Material regionalOverlayMaterial;
        bool overviewRoadsDirty=true;
        readonly Plane[] overlayFrustum=new Plane[6];
        string SavePath => Path.Combine(Application.persistentDataPath,"FoundationMap.json");
        string LegacyDemoPath => Path.Combine(Application.persistentDataPath,"BoundaryDemo.json");

        void Awake()
        {
            debugHistory=new WorkshopDebugHistory();
            Application.targetFrameRate=60;
            titleArtwork=Resources.Load<Texture2D>("CedarCoastSkyline");
            brandLogo=Resources.Load<Texture2D>("ProjectCountyLogo");
            titleShade=new Texture2D(128,1,TextureFormat.RGBA32,false) {
                wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear
            };
            for(int x=0;x<128;x++)
                titleShade.SetPixel(x,0,new Color(.035f,.065f,.08f,.74f*Mathf.Pow(1-x/127f,2.2f)));
            titleShade.Apply(false,true);
        }

        void EnterWorkshop()
        {
            map=new TerrainMap();
            hasLegacyDemoSave=File.Exists(LegacyDemoPath);
            map.Changed+=InvalidateAreaHover;
            if(titleArtwork)Resources.UnloadAsset(titleArtwork);
            titleArtwork=null;
            Destroy(titleShade);
            titleShade=null;
            boundaries=new JurisdictionOverlay(map);
            Clock=new SimulationClock();
            water=new WaterWorld(map,Clock);
            session=new TerrainSession(map,water);
            session.RoadStatus+=Notify;
            session.TownStatus+=TownPlacementStatus;
            map.Roads.Reset+=ResetRoadPlacement;
            map.Roads.Reset+=InvalidateOverviewRoads;
            map.Roads.Changed+=InvalidateOverviewRoad;
            map.Towns.Reset+=ResetTownSelection;
            waterView=new WaterView(transform,water,map);
            capture=new WorkshopCapture();
            roadView=new RoadView(transform,map);
            townView=new TownView(transform,map);
            farmView=new FarmView(transform,map);
            focus=TerrainMap.Start;
            var viewer=new GameObject("Perspective survey camera",typeof(Camera));
            viewer.transform.SetParent(transform,false);
            cameraView=viewer.GetComponent<Camera>();
            viewer.tag="MainCamera";
            cameraView.fieldOfView=49;
            cameraView.clearFlags=CameraClearFlags.SolidColor;
            cameraView.backgroundColor=new Color(.53f,.68f,.72f);
            var scenery=new GameObject("Streamed terrain tiles");
            scenery.transform.SetParent(transform,false);
            tiles=new TerrainTiles(scenery.transform,map);
            var indicator=new GameObject("Sculpting footprint",typeof(LineRenderer));
            indicator.layer=WorkshopCapture.OverlayLayer;
            indicator.transform.SetParent(transform,false);
            ring=indicator.GetComponent<LineRenderer>();
            ringMaterial=new Material(Resources.Load<Shader>("CountyGuide"));
            ring.sharedMaterial=ringMaterial;
            ring.loop=true;ring.positionCount=80;ring.enabled=false;
            CreateOverview();
            UpdateCamera();
            session.StartGeneratedRoads();
        }

        void CreateOverview()
        {
            const int size=160;
            overview=new Texture2D(size,size,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
            var pixels=new Color32[size*size];
            for(int z=0;z<size;z++)
            for(int x=0;x<size;x++)
            {
                float h=TerrainMap.BaseHeight(x*TerrainMap.Extent/size,z*TerrainMap.Extent/size);
                pixels[z*size+x]=h<=0?new Color(.12f,.31f,.37f):
                    Color.Lerp(new Color(.29f,.47f,.33f),new Color(.68f,.65f,.43f),Mathf.Clamp01(h/450));
            }
            overview.SetPixels32(pixels);
            overview.Apply();
        }

        void InvalidateOverviewRoads()=>overviewRoadsDirty=true;
        void InvalidateOverviewRoad(RoadNetwork.Path path,bool added)
        {
            if(path.Road.generated)overviewRoadsDirty=true;
        }

        void RefreshOverviewRoads()
        {
            if(!overviewRoadsDirty)return;
            overviewRoadsDirty=false;
            const int size=256;
            if(!overviewRoads)overviewRoads=new Texture2D(size,size,TextureFormat.RGBA32,false){
                wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            var pixels=new Color32[size*size];
            var color=new Color32(224,195,139,220);
            foreach(var path in map.Roads.Roads.Values)
            {
                if(!path.Road.generated)continue;
                var last=Project(path.Stations[0].Point);
                int stride=Math.Max(1,(int)(path.Stations.Length*550/path.Length));
                for(int segment=Math.Min(stride,path.Stations.Length-1);;segment=Math.Min(segment+stride,path.Stations.Length-1))
                {
                    Vector2Int next=Project(path.Stations[segment].Point);
                    int steps=Mathf.Max(Mathf.Abs(next.x-last.x),Mathf.Abs(next.y-last.y));
                    for(int i=0;i<=steps&&steps>0;i++)
                    {
                        float t=i/(float)steps;
                        int x=Mathf.RoundToInt(Mathf.Lerp(last.x,next.x,t)),z=Mathf.RoundToInt(Mathf.Lerp(last.y,next.y,t));
                        pixels[z*size+x]=color;
                    }
                    last=next;
                    if(segment==path.Stations.Length-1)break;
                }
            }
            overviewRoads.SetPixels32(pixels);
            overviewRoads.Apply(false);
            static Vector2Int Project(MapPoint p)=>new(
                Mathf.Clamp((int)(p.X/TerrainMap.Extent*size),0,size-1),
                Mathf.Clamp((int)(p.Z/TerrainMap.Extent*size),0,size-1));
        }

        void UpdateCamera()
        {
            origin=new MapPoint(Math.Round(focus.X/4096)*4096,Math.Round(focus.Z/4096)*4096);
            Quaternion rotation=Quaternion.Euler(pitch,heading,0);
            if(focus.X!=previousFocus.X||focus.Z!=previousFocus.Z)
            {
                previousFocus=focus;
                focusHeight=map.Height(focus);
            }
            if(framingRegion)range=RegionDistance(cameraView.fieldOfView,cameraView.aspect,focusHeight);
            Vector3 center=focus.RelativeTo(origin,focusHeight);
            Vector3 position=center-rotation*Vector3.forward*range;
            var under=new MapPoint(origin.X+position.x,origin.Z+position.z);
            position.y=Mathf.Max(position.y,map.Height(under)+9);
            cameraView.transform.SetPositionAndRotation(position,rotation);
            cameraView.nearClipPlane=Mathf.Max(.25f,range*.00045f);
            cameraView.farClipPlane=MapFarClip(origin,position,rotation*Vector3.forward);
            roadView.MoveOrigin(origin);
        }

        public static float RegionDistance(float fieldOfView,float aspect,float centerHeight)
        {
            float halfField=Mathf.Tan(fieldOfView*.5f*Mathf.Deg2Rad)*Mathf.Min(1,aspect);
            // Leave a margin around all four sides, including at the highest elevation.
            return (float)TerrainMap.Extent*.5f/(halfField*.9f)+TerrainMap.MaxHeight-centerHeight;
        }

        public static float MapFarClip(MapPoint origin,Vector3 position,Vector3 forward)
        {
            // The far plane measures forward depth, so choose the map corner furthest along that axis.
            var farCorner=new MapPoint(forward.x>=0?TerrainMap.Extent:0,forward.z>=0?TerrainMap.Extent:0);
            float height=forward.y>=0?TerrainMap.MaxHeight:TerrainMap.MinHeight;
            return Mathf.Max(90000,Vector3.Dot(farCorner.RelativeTo(origin,height)-position,forward)+4000);
        }

        void Update()
        {
            if(tiles==null)
            {
                if(openWorkshop||Input.GetKeyDown(KeyCode.Return))EnterWorkshop();
                return;
            }
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
            session.Pump();
            long networkEnd=System.Diagnostics.Stopwatch.GetTimestamp();
            if(townPending&&!session.IsGuest)townPending=false;
            if(sculpting&&guestSculpting&&!session.Ready)FinishStroke();
            Layout();
            if(!debugOptions)ReadInputs();
            UpdateCamera();
            roadView.UpdatePending(focus,range);
            RefreshOverviewRoads();
            UpdateCurrentAreas();
            long terrainStart=System.Diagnostics.Stopwatch.GetTimestamp();
            tiles.Contours=contours;
            tiles.Update(focus,origin,range);
            long terrainEnd=System.Diagnostics.Stopwatch.GetTimestamp();
            water.Update();
            long waterEnd=System.Diagnostics.Stopwatch.GetTimestamp();
            waterView.Update(focus,origin,range);
            long waterMeshesEnd=System.Diagnostics.Stopwatch.GetTimestamp();
            townView.Update(origin,selectedTown,range);
            long townsViewEnd=System.Diagnostics.Stopwatch.GetTimestamp();
            Vector3 mouse=Input.mousePosition;
            hoveredFarm=hoverOnMap&&!OnInterface(new Vector2(mouse.x,Screen.height-mouse.y)/uiScale)?
                map.Farms.At(hoveredPoint):null;
            farmView.Update(origin,focus,range,hoveredFarm);
            debugHistory.Record(started,networkEnd,terrainStart,terrainEnd,waterEnd,waterMeshesEnd,
                townsViewEnd,System.Diagnostics.Stopwatch.GetTimestamp(),water,
                session.LastCityGrowthMilliseconds,session.LastFarmGrowthMilliseconds);
            ReadCaptureHotkeys();
        }

        string CaptureTool()
        {
            if(roadTool)return "Roads / "+roadMode;
            if(cityTool)return "Place City";
            if(waterTool)return "Water";
            return editing?brushMode.ToString():"Explore";
        }

        void Layout()
        {
            uiScale=Mathf.Min(1,Screen.width/960f,Screen.height/570f);
            float w=Screen.width/uiScale,h=Screen.height/uiScale;
            banner=new Rect(17,16,Mathf.Min(440,w*.55f),115);
            toolbar=new Rect(17,h-85,Mathf.Min(w-34,685),68);
            inspector=new Rect(w-300,16,283,roadTool?348:cityTool?237:waterTool?218:editing?258:hasLegacyDemoSave?133:101);
            navigation=new Rect(w-235,h-240,218,223);
            overviewRect=new Rect(navigation.x+13,navigation.y+28,192,144);
            simulationControls=new Rect(navigation.x,navigation.y-55,navigation.width,50);
            sessionButton=new Rect(banner.x,banner.yMax+8,149,28);
            overlayControls=new Rect(banner.x,sessionButton.yMax+4,440,27);
            networkPanel=new Rect(banner.x,overlayControls.yMax+4,315,158);
            boundaryButton=new Rect(sessionButton.xMax+7,sessionButton.y,126,28);
            automaticFarmsButton=new Rect(boundaryButton.xMax+7,sessionButton.y,147,28);
            generatedRoadsButton=new Rect(automaticFarmsButton.xMax+7,sessionButton.y,159,28);
            float areaTop=multiplayerOpen?networkPanel.yMax+8:overlayControls.yMax+8;
            areaPanel=new Rect(banner.x,areaTop,300,Mathf.Min(230,toolbar.y-areaTop-8));
        }

        bool OnInterface(Vector2 pointer)=>OnFixedInterface(pointer)||boundaries.IsLabel(pointer);

        bool OnFixedInterface(Vector2 pointer) =>
            banner.Contains(pointer)||toolbar.Contains(pointer)||inspector.Contains(pointer)||navigation.Contains(pointer)||
            simulationControls.Contains(pointer)||
            sessionButton.Contains(pointer)||boundaryButton.Contains(pointer)||
            automaticFarmsButton.Contains(pointer)||generatedRoadsButton.Contains(pointer)||
            overlayControls.Contains(pointer)||
            (multiplayerOpen&&networkPanel.Contains(pointer))||
            ((boundaries.Selected!=null||selectedTown!=0)&&areaPanel.Contains(pointer));

        void ReadInputs()
        {
            bool text=editingHeightText||uiTextFocused;
            if(!text)
            {
                if(Input.GetKeyDown(KeyCode.Home)) FitWorld();
                if(Input.GetKeyDown(KeyCode.Escape)&&!roadTool)
                {
                    FinishStroke();
                    editing=false;waterTool=false;cityTool=false;picking=false;ResetRoadPlacement();
                }
                bool ctrl=Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.RightControl);
                if(ctrl&&Input.GetKeyDown(KeyCode.Z)){FinishStroke();History(false);}
                if(ctrl&&Input.GetKeyDown(KeyCode.Y)){FinishStroke();History(true);}
            }
            Vector2 pointer=new(Input.mousePosition.x,Screen.height-Input.mousePosition.y);
            pointer/=uiScale;
            bool onInterface=OnInterface(pointer);
            float dt=Time.unscaledDeltaTime;
            bool orbit=Input.GetMouseButton(1), pan=Input.GetMouseButton(2);
            if(!orbit)cancelingRoad=false;
            if(roadTool&&Input.GetMouseButtonDown(1)&&(hasRoadStart||parallelRoad!=0||waitingForRoad))
            {
                ResetRoadPlacement();
                cancelingRoad=true;
            }
            if(!sculpting && !onInterface && !cancelingRoad)
            {
                float mouseX=Input.GetAxisRaw("Mouse X"),mouseY=Input.GetAxisRaw("Mouse Y");
                if(orbit&&(mouseX!=0||mouseY!=0))
                {
                    framingRegion=false;
                    heading+=mouseX*3.3f;
                    pitch=Mathf.Clamp(pitch-mouseY*2.7f,18,90);
                }
                if(pan&&(mouseX!=0||mouseY!=0))Move(-mouseX*range*.021f,-mouseY*range*.021f);
                float wheel=Input.mouseScrollDelta.y;
                if(wheel!=0)
                {
                    float zoom=range*Mathf.Pow(.78f,wheel);
                    float limit=RegionDistance(cameraView.fieldOfView,cameraView.aspect,focusHeight);
                    if(wheel<0&&zoom>=limit)FrameRegion();
                    else
                    {
                        bool anchored=PickGround(out MapPoint before);
                        framingRegion=false;
                        range=Mathf.Clamp(zoom,MinDistance,limit);
                        UpdateCamera();
                        if(anchored&&PickGround(out MapPoint after))
                            SetFocus(focus.X+before.X-after.X,focus.Z+before.Z-after.Z);
                    }
                }
            }
            if(!sculpting && !text)
            {
                float multiplier=(Input.GetKey(KeyCode.LeftShift)?2.2f:1);
                float pace=range*dt*.88f*multiplier;
                float east=(Input.GetKey(KeyCode.D)||Input.GetKey(KeyCode.RightArrow)?1:0)-
                    (Input.GetKey(KeyCode.A)||Input.GetKey(KeyCode.LeftArrow)?1:0);
                float north=(Input.GetKey(KeyCode.W)||Input.GetKey(KeyCode.UpArrow)?1:0)-
                    (Input.GetKey(KeyCode.S)||Input.GetKey(KeyCode.DownArrow)?1:0);
                if(east!=0||north!=0)Move(east*pace,north*pace);
            }
            UpdateCamera();
            if(sculpting&&!Input.GetMouseButton(0)) FinishStroke();
            ring.enabled=false;
            waterView.Marker(default,origin,0,0,false);
            if(!(editing||waterTool||roadTool||cityTool)||onInterface||orbit||pan||(session.IsGuest&&!session.Ready))
            {HideRoadPreview();return;}
            if(range>EditDistance)
            {
                HideRoadPreview();
                if(Input.GetMouseButtonDown(0)) Notify(roadTool?"Zoom closer to place roads.":
                    waterTool?"Zoom closer to pour water.":cityTool?"Zoom closer to place a city.":"Zoom closer to sculpt terrain.");
                return;
            }
            if(!PickGround(out MapPoint point)){HideRoadPreview();return;}
            if(cityTool)
            {
                ReadTown(point);
                return;
            }
            if(roadTool){ReadRoad(point);return;}
            if(waterTool)waterView.Marker(point,origin,map.Height(point),Mathf.Clamp(range*.009f,8,46),true);
            else DrawFootprint(point);
            if(Input.GetMouseButtonDown(0))
            {
                if(picking)
                {
                    targetHeight=Mathf.Round(map.Height(point)*10)/10;
                    targetText=targetHeight.ToString("0.0");
                    picking=false;
                    Notify("Elevation sampled");
                    return;
                }
                guestSculpting=session.IsGuest;
                sculpting=true;heldSeconds=.045f;
            }
            if(!sculpting)return;
            heldSeconds=Mathf.Min(.16f,heldSeconds+dt);
            if(heldSeconds<.048f)return;
            if(waterTool)
            {
                float volume=waterRate*heldSeconds*Clock.Speed;
                while(volume>WaterWorld.MaxPourVolume)
                {
                    session.Pour(point,WaterWorld.MaxPourVolume);
                    volume-=WaterWorld.MaxPourVolume;
                }
                session.Pour(point,volume);
                heldSeconds=0;
                return;
            }
            BrushMode mode=brushMode;
            if(Input.GetKey(KeyCode.LeftShift)&&mode==BrushMode.Raise) mode=BrushMode.Lower;
            if(Input.GetKey(KeyCode.LeftShift)&&mode==BrushMode.Lower&&brushMode==BrushMode.Lower) mode=BrushMode.Raise;
            session.Sculpt(new TerrainSession.Dab{x=point.X,z=point.Z,radius=radius,strength=strength,
                seconds=heldSeconds,mode=mode,target=targetHeight});
            heldSeconds=0;
        }

        void ReadRoad(MapPoint point)
        {
            if(waitingForRoad)return;
            bool place=Input.GetMouseButtonDown(0);
            float hitRadius=Mathf.Clamp(range*.009f,24,62);
            if(roadMode==RoadMode.Remove||(roadMode==RoadMode.Parallel&&parallelRoad==0))
            {
                var road=map.Roads.Pick(point,hitRadius,out _);
                if(road==null){HideRoadPreview();return;}
                if(place)
                {
                    if(roadMode==RoadMode.Remove)session.RemoveRoad(road.Road.id);
                    else
                    {
                        parallelRoad=road.Road.id;
                        parallelSide=1;
                    }
                    HideRoadPreview();
                    return;
                }
                PreviewRoad(road,point,true,roadMode==RoadMode.Remove);
                return;
            }
            if(roadMode!=RoadMode.Parallel&&!hasRoadStart)
            {
                var snap=map.Roads.Snap(point,out bool attached);
                roadPreview=default;
                roadView.Anchor(snap,attached,range);
                roadPreviewVisible=true;
                if(place){roadStart=point;hasRoadStart=true;HideRoadPreview();}
                return;
            }
            bool choosingBend=roadMode==RoadMode.Curved&&!hasRoadBend;
            RoadRequest request;
            if(roadMode==RoadMode.Parallel)
            {
                if(!map.Roads.Roads.TryGetValue(parallelRoad,out var baseRoad)){ResetRoadPlacement();return;}
                float side=baseRoad.SideAt(point);
                if(Mathf.Abs(side)>2)parallelSide=side<0?-1:1;
                float minimum=RoadNetwork.ParallelMinimum(baseRoad.Profile,RoadProfile.For(roadType));
                request=new RoadRequest{type=roadType,parallelTo=parallelRoad,offset=parallelSide*Mathf.Max(minimum,roadSpacing)};
            }
            else request=RoadRequest.Between(roadStart,point,hasRoadBend?roadBend:null,continuationRoad,roadType);
            if(place&&choosingBend)
            {
                double dx=point.X-roadStart.X,dz=point.Z-roadStart.Z;
                if(dx*dx+dz*dz<64){Notify("Choose a bend farther from the start.");return;}
                roadBend=point;hasRoadBend=true;HideRoadPreview();return;
            }
            if(place||NeedsRoadPreview(point))
            {
                roadPreview=session.PreviewRoad(request);
                if(roadPreview.Path!=null)
                    roadView.Preview(roadPreview.Path,choosingBend||roadPreview.CanBuild,roadPreview.Warning!=null,range);
                else roadView.Anchor(point,false,range);
                farmView.PreviewRoad(!choosingBend&&roadPreview.CanBuild?roadPreview.Path:null);
                RememberRoadPreview(point);
            }
            if(!place)return;
            if(!roadPreview.CanBuild){Notify(roadPreview.Error);return;}
            int placementVersion=roadPlacementVersion;
            waitingForRoad=true;
            if(!session.BuildRoad(request,CompleteRoad))waitingForRoad=false;

            void CompleteRoad(RoadNetwork.Path built)
            {
                if(placementVersion!=roadPlacementVersion)return;
                waitingForRoad=false;
                if(built==null)return;
                if(roadMode==RoadMode.Parallel)
                {
                    ResetRoadPlacement();
                    return;
                }
                roadStart=built.Road.End;
                continuationRoad=built.Road.id;
                hasRoadStart=true;
                hasRoadBend=false;
                roadPreview=default;
                HideRoadPreview();
            }
        }

        void PreviewRoad(RoadNetwork.Path path,MapPoint point,bool valid,bool warning)
        {
            if(!NeedsRoadPreview(point))return;
            roadPreview=default;
            roadView.Preview(path,valid,warning,range);
            RememberRoadPreview(point);
        }

        bool NeedsRoadPreview(MapPoint point)
        {
            double dx=point.X-lastRoadCursor.X,dz=point.Z-lastRoadCursor.Z;
            return !roadPreviewVisible||(Time.unscaledTime>=nextRoadPreview&&dx*dx+dz*dz>=2.25);
        }

        void RememberRoadPreview(MapPoint point)
        {
            roadPreviewVisible=true;
            lastRoadCursor=point;
            nextRoadPreview=Time.unscaledTime+.065f;
        }

        void HideRoadPreview()
        {
            roadView?.Hide();
            farmView?.PreviewRoad(null);
            roadPreviewVisible=false;
        }

        void ResetRoadPlacement()
        {
            roadPlacementVersion++;
            waitingForRoad=false;
            hasRoadStart=hasRoadBend=false;
            parallelRoad=0;
            continuationRoad=0;
            roadPreview=default;
            HideRoadPreview();
        }

        void SetFocus(double x,double z)
        {
            framingRegion=false;
            focus=new MapPoint(Math.Max(0,Math.Min(TerrainMap.Extent,x)),Math.Max(0,Math.Min(TerrainMap.Extent,z)));
        }
        void Move(float east,float north)
        {
            Vector3 delta=Quaternion.Euler(0,heading,0)*new Vector3(east,0,north);
            SetFocus(focus.X+delta.x,focus.Z+delta.z);
        }

        bool PickGround(out MapPoint hit)
        {
            hit=default;
            Ray ray=cameraView.ScreenPointToRay(Input.mousePosition);
            if(ray.direction.y>-.008f)return false;
            float limit=Mathf.Min(cameraView.farClipPlane,(TerrainMap.MinHeight-ray.origin.y)/ray.direction.y+2);
            float last=0;
            for(float t=0;t<limit;t+=Mathf.Clamp(t*.065f,4,Mathf.Max(35,range*.018f)))
            {
                Vector3 p=ray.GetPoint(t);
                var point=new MapPoint(origin.X+p.x,origin.Z+p.z);
                if(p.y>map.Height(point)){last=t;continue;}
                float a=last,b=t;
                for(int i=0;i<13;i++)
                {
                    float mid=(a+b)*.5f;
                    p=ray.GetPoint(mid);
                    if(p.y>map.Height(new MapPoint(origin.X+p.x,origin.Z+p.z)))a=mid;
                    else b=mid;
                }
                p=ray.GetPoint(b);
                hit=new MapPoint(origin.X+p.x,origin.Z+p.z);
                return hit.X>=0&&hit.Z>=0&&hit.X<=TerrainMap.Extent&&hit.Z<=TerrainMap.Extent;
            }
            return false;
        }

        void ReadTown(MapPoint point)
        {
            bool valid=session.CanPlaceTownOn(point)&&map.Towns.At(point)==null;
            DrawFootprint(point,38,valid?Accent:new Color(1,.36f,.24f));
            if(!Input.GetMouseButtonDown(0)||townPending)return;
            if(!valid){Notify("Choose dry ground outside an existing town.");return;}
            bool sent=session.PlaceTown(point);
            townPending=sent&&session.IsGuest;
        }

        void TownPlacementStatus(string message,int id)
        {
            townPending=false;
            Notify(message);
            if(!cityTool||id==0||!map.Towns.Towns.TryGetValue(id,out var town))return;
            cityTool=false;
            SelectTown(id);
            SetFocus(town.Center.X,town.Center.Z);
            range=Mathf.Min(range,260);
        }

        void ResetTownSelection()
        {
            selectedTown=0;
            townPending=false;
        }

        void DrawFootprint(MapPoint center)=>DrawFootprint(center,radius,picking?Warm:Accent);

        void DrawFootprint(MapPoint center,float radius,Color color)
        {
            ring.enabled=true;
            ring.startWidth=ring.endWidth=Mathf.Clamp(range*.003f,.8f,23);
            ring.startColor=ring.endColor=color;
            for(int i=0;i<ring.positionCount;i++)
            {
                double angle=i*Math.PI*2/ring.positionCount;
                var edge=new MapPoint(center.X+radius*Math.Cos(angle),center.Z+radius*Math.Sin(angle));
                ring.SetPosition(i,edge.RelativeTo(origin,map.Height(edge)+Mathf.Max(1.1f,range*.00025f)));
            }
        }

        void FinishStroke()
        {
            if(!sculpting)return;
            if(!waterTool)session.FinishSculpt();
            sculpting=false;
        }
        void History(bool forward)
        {
            if(session.IsGuest){Notify("The host controls undo and redo");return;}
            session.CloseStroke();
            if(forward?map.Redo():map.Undo())
            {
                session.RecordDebugAction(forward?"Redo terrain stroke":"Undo terrain stroke");
                Notify(forward?"Stroke restored":"Stroke undone");
            }
        }
        void Notify(string value){notice=value;noticeUntil=Time.unscaledTime+4;}
        void FitWorld()
        {
            FinishStroke();editing=false;waterTool=false;roadTool=false;cityTool=false;ResetRoadPlacement();
            FrameRegion();
            Notify("Full region");
        }

        void FrameRegion()
        {
            focus=new MapPoint(TerrainMap.Extent*.5,TerrainMap.Extent*.5);
            framingRegion=true;heading=0;pitch=90;
        }

        void ReturnToCoast()
        {
            FinishStroke();ResetRoadPlacement();SetFocus(TerrainMap.Start.X,TerrainMap.Start.Z);range=5400;heading=-8;pitch=54;
            Notify("Cedar Coast");
        }

        void Save()
        {
            if(session.IsGuest){Notify("The host saves the shared map");return;}
            FinishStroke();
            session.CloseStroke();
            try { map.Save(SavePath,water.Export());session.RecordDebugAction("Map saved");Notify("Map saved"); }
            catch(IOException error) { Notify("Save failed · "+error.Message); }
            catch(UnauthorizedAccessException error) { Notify("Save failed · "+error.Message); }
        }
        void Load(bool legacy=false)
        {
            if(session.IsGuest){Notify("The host loads the shared map");return;}
            FinishStroke();
            session.CloseStroke();
            try
            {
                string path=!legacy&&File.Exists(SavePath)?SavePath:LegacyDemoPath;
                if(!File.Exists(path)){Notify("Create a terrain save first");return;}
                water.Replace(map.Load(path));
                session.SyncWater();
                session.StartGeneratedRoads();
                session.RecordDebugAction("Map loaded");
                Notify("Map loaded");
            }
            catch(Exception error) { Notify("Load failed · "+error.Message); }
        }

        GUIStyle Skin(int size,Color color,bool bold=false)
        {
            return new GUIStyle(GUI.skin.label){fontSize=size,fontStyle=bold?FontStyle.Bold:FontStyle.Normal,
                normal={textColor=color},wordWrap=false};
        }
        static Texture2D Solid(Color color)
        {
            var tex=new Texture2D(1,1);
            tex.SetPixel(0,0,color);tex.Apply();
            return tex;
        }
        void Styles()
        {
            if(panel!=null)return;
            panelTexture=Solid(new Color(Ink.r,Ink.g,Ink.b,.96f));
            buttonTexture=Solid(new Color(.14f,.24f,.25f));
            highlightTexture=Solid(Accent);
            panel=new GUIStyle(GUI.skin.box){normal={background=panelTexture}};
            title=Skin(29,Color.white,true);
            body=Skin(14,new Color(.92f,.96f,.93f));
            caption=Skin(12,Muted,true);
            action=new GUIStyle(GUI.skin.button){fontSize=13,fontStyle=FontStyle.Bold,
                normal={background=buttonTexture,textColor=Color.white},
                hover={background=highlightTexture,textColor=Ink},
                active={background=highlightTexture,textColor=Ink}};
            activeAction=new GUIStyle(action){normal={background=highlightTexture,textColor=Ink}};
            countyTag=AreaTag(14,FontStyle.Bold,Warm,action);
            cityTag=AreaTag(11,FontStyle.Normal,Accent,action);
            activeCountyTag=AreaTag(14,FontStyle.Bold,Ink,activeAction);
            activeCityTag=AreaTag(11,FontStyle.Normal,Ink,activeAction);
            field=new GUIStyle(GUI.skin.textField){fontSize=14,padding=new RectOffset(6,5,3,3)};
        }

        static GUIStyle AreaTag(int size,FontStyle weight,Color text,GUIStyle button)=>
            new GUIStyle(button){fontSize=size,fontStyle=weight,padding=new RectOffset(6,6,0,0),
                alignment=TextAnchor.MiddleCenter,clipping=TextClipping.Clip,normal={textColor=text}};

        void OnGUI()
        {
            Styles();
            if(tiles==null)
            {
                DrawTitleScreen();
                return;
            }
            Layout();
            DrawRegionalOverlays();
            boundaries.Prepare(cameraView,focus,origin,range,Screen.width,Screen.height);
            boundaries.Draw(Screen.width,Screen.height,range);
            Matrix4x4 previous=GUI.matrix;
            GUI.matrix=Matrix4x4.Scale(new Vector3(uiScale,uiScale,1))*previous;
            bool previousEnabled=GUI.enabled;
            if(debugOptions)GUI.enabled=false;
            DrawBoundaryLabels();
            GUI.Box(banner,GUIContent.none,panel);
            if(brandLogo)GUI.DrawTexture(new Rect(banner.x+12,banner.y+16,48,48),brandLogo,ScaleMode.ScaleToFit);
            GUI.Label(new Rect(banner.x+67,banner.y+8,banner.width-81,20),"PROJECT COUNTY  /  TERRAIN WORKSHOP",caption);
            GUI.Label(new Rect(banner.x+65,banner.y+24,banner.width-79,43),"Cedar Coast",title);
            GUI.Label(new Rect(banner.x+68,banner.y+61,banner.width-82,16),"1,000 × 1,000 MILE REGION",caption);
            DrawCurrentAreas();
            DrawToolbar();
            DrawInspector();
            DrawNavigation();
            DrawSimulationSpeed();
            DrawMultiplayer();
            DrawAutomationControls();
            DrawOverlayControls();
            DrawAreaPanel();
            DrawRoadMeasurements();
            editingHeightText = editing && brushMode==BrushMode.Flatten && GUI.GetNameOfFocusedControl()=="height";
            string focused=GUI.GetNameOfFocusedControl();
            uiTextFocused=multiplayerOpen&&(focused=="join-address"||focused=="session-port");
            GUI.enabled=previousEnabled;
            if(debugOptions)DrawDebugOptions();
            GUI.matrix=previous;
        }

        void UpdateCurrentAreas()
        {
            var catalog=map.Jurisdictions;
            if(hudJurisdictions!=catalog)
            {
                hudJurisdictions=catalog;
                currentCounty=currentCity=null;
                hoverOnMap=false;
                hoverDirty=true;
            }
            Vector3 mouse=Input.mousePosition;
            if(mouse.x<0||mouse.y<0||mouse.x>=Screen.width||mouse.y>=Screen.height)
            {
                currentCounty=currentCity=null;
                hoverOnMap=false;
                hoverDirty=true;
                return;
            }
            // Keep the last map location available while the pointer moves onto its HUD buttons.
            if(OnFixedInterface(new Vector2(mouse.x,Screen.height-mouse.y)/uiScale))return;
            Ray ray=cameraView.ScreenPointToRay(mouse);
            if(!hoverDirty&&hoverOrigin.X==origin.X&&hoverOrigin.Z==origin.Z&&
                hoverRay.origin.Equals(ray.origin)&&hoverRay.direction.Equals(ray.direction))return;
            hoverDirty=false;
            hoverOrigin=origin;
            hoverRay=ray;
            float distance=cameraView.farClipPlane/Vector3.Dot(ray.direction,cameraView.transform.forward);
            bool hit=TryHoverPoint(map,origin,ray,distance,out var point);
            hoverOnMap=hit;
            hoveredPoint=point;
            currentCounty=hit?catalog.CountyAt(point):null;
            currentCity=hit?catalog.CityAt(point):null;
        }

        void InvalidateAreaHover(TerrainMap.SampleArea _) => hoverDirty=true;

        public static bool TryHoverPoint(TerrainMap map,MapPoint origin,Ray ray,float distance,out MapPoint hit)
        {
            hit=default;
            var start=ray.origin;
            var direction=ray.direction;
            double x=origin.X+start.x,z=origin.Z+start.z;
            double first=0,last=distance;
            if(!Clip(x,direction.x,0,TerrainMap.Extent)||!Clip(z,direction.z,0,TerrainMap.Extent)||
                !Clip(start.y,direction.y,WaterFlow.SeaLevel,TerrainMap.MaxHeight+1))return false;

            double clear=first,t=first;
            while(true)
            {
                if(InSurface(t))
                {
                    for(int i=0;i<13;i++)
                    {
                        double middle=(clear+t)*.5;
                        if(InSurface(middle))t=middle;
                        else clear=middle;
                    }
                    hit=Point(t);
                    return true;
                }
                if(t>=last)return false;
                clear=t;
                t=Math.Min(last,t+Math.Clamp(t*.035,4,3200));
            }

            MapPoint Point(double t)=>new(Math.Clamp(x+direction.x*t,0,TerrainMap.Extent),
                Math.Clamp(z+direction.z*t,0,TerrainMap.Extent));

            bool InSurface(double t)=>start.y+direction.y*t<=Math.Max(WaterFlow.SeaLevel,map.Height(Point(t)))+.005;

            bool Clip(double start,double delta,double min,double max)
            {
                if(Math.Abs(delta)<1e-7)return start>=min&&start<=max;
                double near=(min-start)/delta,far=(max-start)/delta;
                if(near>far)(near,far)=(far,near);
                first=Math.Max(first,near);
                last=Math.Min(last,far);
                return first<=last;
            }
        }

        void DrawCurrentAreas()
        {
            float width=(banner.width-35)*.5f,y=banner.y+83;
            DrawArea(new Rect(banner.x+14,y,width,23),currentCounty,false,"Outside county limits");
            var cityBox=new Rect(banner.x+21+width,y,width,23);
            var town=hoverOnMap?map.Towns.At(hoveredPoint):null;
            if(town==null)DrawArea(cityBox,currentCity,true,currentCounty==null?"—":"Unincorporated");
            else if(GUI.Button(cityBox,"City · "+town.Name,selectedTown==town.Id?activeCityTag:cityTag))SelectTown(town.Id);

            void DrawArea(Rect rect,JurisdictionMap.Area area,bool city,string empty)
            {
                string kind=city?"City":"County";
                if(area==null)
                {
                    GUI.Label(rect,kind+" · "+empty,caption);
                    return;
                }
                if(GUI.Button(rect,kind+" · "+area.Name,AreaStyle(area)))
                    SelectArea(area.Id);
            }
        }

        void DrawTitleScreen()
        {
            float width=Screen.width,height=Screen.height;
            var fullScreen=new Rect(0,0,width,height);
            GUI.DrawTexture(fullScreen,titleArtwork?titleArtwork:panelTexture,ScaleMode.ScaleAndCrop);
            GUI.DrawTexture(fullScreen,titleShade);
            float left=Mathf.Clamp(width*.067f,20,125);
            float scale=Mathf.Clamp(Mathf.Min(width/1250f,height/700f),.45f,1.6f);
            float top=Mathf.Max(12,height-173*scale);
            string label="Project County";
            int previousSize=title.fontSize;
            title.fontSize=Mathf.RoundToInt(65*scale);
            float logoWidth=brandLogo?76*scale:0;
            if(brandLogo)GUI.DrawTexture(new Rect(left-4,top+7*scale,69*scale,69*scale),brandLogo,ScaleMode.ScaleToFit);
            GUI.Label(new Rect(left+logoWidth-4,top,width-left-logoWidth,87*scale),label,title);
            title.fontSize=previousSize;
            if(GUI.Button(new Rect(left,top+91*scale,180*scale,43*scale),"Enter workshop",activeAction))
                openWorkshop=true;
        }

        void DrawBoundaryLabels()
        {
            boundaryReservations.Clear();
            boundaryReservations.Add(banner);
            boundaryReservations.Add(toolbar);
            boundaryReservations.Add(inspector);
            boundaryReservations.Add(navigation);
            boundaryReservations.Add(simulationControls);
            boundaryReservations.Add(sessionButton);
            boundaryReservations.Add(boundaryButton);
            boundaryReservations.Add(automaticFarmsButton);
            boundaryReservations.Add(generatedRoadsButton);
            boundaryReservations.Add(overlayControls);
            if(multiplayerOpen)boundaryReservations.Add(networkPanel);
            if(boundaries.Selected!=null||selectedTown!=0)boundaryReservations.Add(areaPanel);
            boundaries.PlaceLabels(cameraView,focus,origin,range,uiScale,
                new Rect(0,0,Screen.width/uiScale,Screen.height/uiScale),boundaryReservations,
                area=>AreaStyle(area).CalcSize(new GUIContent(AreaTagText(area))).x);
            foreach(var label in boundaries.Labels)
            {
                if(GUI.Button(label.Box,AreaTagText(label.Area),AreaStyle(label.Area)))
                    SelectArea(label.Area.Id);
            }
        }

        static string AreaTagText(JurisdictionMap.Area area)=>area.Name+" ⓘ";

        GUIStyle AreaStyle(JurisdictionMap.Area area)
        {
            bool selected=boundaries.Selected==area;
            if(area.IsCity)return selected?activeCityTag:cityTag;
            return selected?activeCountyTag:countyTag;
        }

        void SelectArea(string id)
        {
            var town=map.Towns.InArea(id);
            if(town!=null)
            {
                SelectTown(town.Id);
                return;
            }
            FinishStroke();
            selectedTown=0;
            if(id!=null)boundaries.Visible=true;
            boundaries.Select(id);
            areaScroll=Vector2.zero;
        }

        void SelectTown(int id)
        {
            FinishStroke();
            if(map.Towns.Towns.TryGetValue(id,out var town))
            {
                boundaries.Visible=true;
                boundaries.Select(town.Limits.Id);
            }
            else boundaries.Select(null);
            selectedTown=id;
        }

        void DrawAreaPanel()
        {
            if(GUI.Button(boundaryButton,"Boundaries",boundaries.Visible?activeAction:action))
            {
                boundaries.Visible=!boundaries.Visible;
                if(!boundaries.Visible)SelectArea(null);
            }
            if(map.Towns.Towns.TryGetValue(selectedTown,out var town))
            {
                DrawTownPanel(town);
                return;
            }
            var area=boundaries.Selected;
            if(area==null)return;
            GUI.Box(areaPanel,GUIContent.none,panel);
            float x=areaPanel.x+13,y=areaPanel.y+9,w=areaPanel.width-26;
            GUI.Label(new Rect(x,y,w-56,17),area.IsCity?"CITY":"COUNTY",caption);
            if(GUI.Button(new Rect(x+w-55,y,55,24),"Close",action))SelectArea(null);
            GUI.Label(new Rect(x,y+19,w,37),area.Name,title);
            GUI.Label(new Rect(x,y+59,w,18),$"{area.SquareMiles:N1} square miles",body);
            var related=map.Jurisdictions.RelatedAreas(area);
            GUI.Label(new Rect(x,y+86,w,18),area.IsCity?"COUNTIES":"CITIES",caption);
            if(related.Count==0)
            {
                GUI.Label(new Rect(x,y+110,w,22),area.IsCity?"Outside county areas":"Unincorporated land",body);
                return;
            }
            float listHeight=areaPanel.yMax-y-117;
            if(listHeight<24)return;
            var list=new Rect(x,y+111,w,listHeight);
            float contentW=w-(related.Count*29>listHeight?17:0);
            areaScroll=GUI.BeginScrollView(list,areaScroll,new Rect(0,0,contentW,related.Count*29));
            string next=null;
            for(int i=0;i<related.Count;i++)
                if(GUI.Button(new Rect(0,i*29,contentW,25),related[i].Name,action))next=related[i].Id;
            GUI.EndScrollView();
            if(next!=null)SelectArea(next);
        }

        void DrawTownPanel(TownSimulation.Town town)
        {
            GUI.Box(areaPanel,GUIContent.none,panel);
            float x=areaPanel.x+13,y=areaPanel.y+9,w=areaPanel.width-26;
            GUI.Label(new Rect(x,y,w-56,17),"CITY",caption);
            if(GUI.Button(new Rect(x+w-55,y,55,24),"Close",action))SelectTown(0);
            GUI.Label(new Rect(x,y+19,w,37),town.Name,title);
            var counts=new int[4];
            foreach(var home in town.Homes)counts[(int)home.type]++;
            GUI.Label(new Rect(x,y+60,w,20),$"{counts[0]} houses  ·  {counts[1]} duplexes",body);
            GUI.Label(new Rect(x,y+83,w,20),$"{counts[2]} apartments  ·  {counts[3]} skyscrapers",body);
            GUI.Label(new Rect(x,y+108,w,20),town.LastDecision.action??"Growing within city limits",caption);
            GUI.Label(new Rect(x,y+129,w,20),town.LastDecision.reason??"",body);
            var county=map.Jurisdictions.CountyAt(town.Center);
            if(county!=null&&GUI.Button(new Rect(x,y+161,w,25),county.Name,countyTag))SelectArea(county.Id);
        }

        void DrawMultiplayer()
        {
            string captionText=session.IsHost?"Multiplayer · "+session.Players:session.IsGuest?"Multiplayer · Joined":"Multiplayer";
            if(GUI.Button(sessionButton,captionText,multiplayerOpen?activeAction:action))
            { FinishStroke();multiplayerOpen=!multiplayerOpen;GUI.FocusControl(null); }
            if(!multiplayerOpen)return;
            GUI.Box(networkPanel,GUIContent.none,panel);
            float x=networkPanel.x+10,y=networkPanel.y+8;
            GUI.Label(new Rect(x,y,295,20),session.IsHost?session.Status+" · "+session.Players+" player(s)":session.Status,body);
            GUI.Label(new Rect(x,y+24,210,18),"Host address",caption);
            GUI.Label(new Rect(x+221,y+24,70,18),"Port",caption);
            GUI.SetNextControlName("join-address");
            address=GUI.TextField(new Rect(x,y+44,212,24),address,255,field);
            GUI.SetNextControlName("session-port");
            portText=GUI.TextField(new Rect(x+221,y+44,72,24),portText,5,field);
            bool running=session.IsGuest||session.IsHost;
            if(running)
            {
                if(GUI.Button(new Rect(x,y+79,293,28),session.IsHost?"Stop hosting":"Disconnect",action))
                { FinishStroke();session.Stop();networkNotice=""; }
            }
            else
            {
                bool hostClick=GUI.Button(new Rect(x,y+79,141,28),"Host map",action);
                bool joinClick=GUI.Button(new Rect(x+151,y+79,142,28),"Join map",action);
                if(hostClick||joinClick)
                {
                    FinishStroke();
                    GUI.FocusControl(null);
                    if(!int.TryParse(portText,out int port)||port<1||port>65535)networkNotice="Enter a port between 1 and 65535.";
                    else if(joinClick&&string.IsNullOrWhiteSpace(address))networkNotice="Enter the host’s address.";
                    else
                    {
                        networkNotice="";
                        if(hostClick)session.Host(port);
                        else session.Join(address.Trim(),port);
                    }
                }
            }
            GUI.Label(new Rect(x,y+119,295,18),networkNotice.Length>0?networkNotice:"Direct connection · trusted LAN or VPN",caption);
        }

        void DrawToolbar()
        {
            GUI.Box(toolbar,GUIContent.none,panel);
            string help=cityTool?"Click dry ground to place a town • Esc cancels":
                roadTool?RoadHelp():waterTool?"Hold left mouse to pour water • Release to stop adding it":
                editing?(range>EditDistance?"Zoom in to sculpt terrain":picking?"Click the ground to sample its elevation":
                "Drag to sculpt  •  Shift reverses raise/lower  •  Ctrl+Z undo  •  Ctrl+Y redo"):
                "Right drag to orbit  •  Middle drag or WASD to pan  •  Scroll to zoom";
            GUI.Label(new Rect(toolbar.x+11,toolbar.y+4,toolbar.width-19,22),
                Time.unscaledTime<noticeUntil?notice:hoveredFarm!=null?
                $"Farm {hoveredFarm.Id} · {hoveredFarm.Acres:N0} acres · {hoveredFarm.WheatCount:N0} wheat · {hoveredFarm.WoodlandCount:N0} wooded":help,body);
            string[] names={"Explore","Raise","Lower","Smooth","Flatten","Water","Roads","Place City"};
            float width=(toolbar.width-26)/names.Length;
            for(int i=0;i<names.Length;i++)
            {
                bool selected=i==0?!editing&&!waterTool&&!roadTool&&!cityTool:
                    i==5?waterTool:i==6?roadTool:i==7?cityTool:editing&&(int)brushMode==i-1;
                if(!GUI.Button(new Rect(toolbar.x+10+i*width,toolbar.y+31,width-5,26),names[i],selected?activeAction:action))continue;
                FinishStroke();ResetRoadPlacement();picking=false;waterTool=i==5;roadTool=i==6;cityTool=i==7;editing=i>0&&i<5;
                if(editing)brushMode=(BrushMode)(i-1);
                session.RecordDebugAction("Tool selected: "+CaptureTool());
            }
        }

        string RoadHelp()
        {
            if(range>EditDistance)return "Zoom in to place roads";
            if(roadMode==RoadMode.Remove)return "Click a road segment to remove it";
            if(roadMode==RoadMode.Parallel)return parallelRoad==0?"Click a road to use as a guide":
                "Move to either side • Click to build • Right-click cancels";
            if(!hasRoadStart)return "Click the starting point • Snap anywhere along another road";
            if(roadMode==RoadMode.Curved&&!hasRoadBend)return "Click a curve control point • Right-click cancels";
            return "Click to build and continue • Right-click cancels";
        }

        void DrawRoadMeasurements()
        {
            if(!roadTool||!roadPreviewVisible||roadPreview.Path==null)return;
            var path=roadPreview.Path;
            Vector2 cursor=new Vector2(Input.mousePosition.x,Screen.height-Input.mousePosition.y)/uiScale;
            const float width=196,height=71;
            float x=cursor.x+18,y=cursor.y+18;
            if(x+width>Screen.width/uiScale-8)x=cursor.x-width-12;
            if(y+height>Screen.height/uiScale-8)y=cursor.y-height-12;
            var box=new Rect(Mathf.Max(4,x),Mathf.Max(4,y),width,height);
            Color previous=GUI.color;
            GUI.color=new Color(Ink.r,Ink.g,Ink.b,.76f);
            GUI.DrawTexture(box,Texture2D.whiteTexture);
            GUI.color=previous;
            GUI.Label(new Rect(box.x+9,box.y+6,width-18,18),$"Grade  {path.GradePercent:F1}%     Turn  {path.CurveAngle:F0}°",body);
            GUI.Label(new Rect(box.x+9,box.y+30,width-18,16),
                $"Recommended grade ≤ {path.Profile.RecommendedGrade:0}%",caption);
            GUI.Label(new Rect(box.x+9,box.y+48,width-18,16),
                $"Recommended turn ≤ {path.Profile.RecommendedTurn:0}°",caption);
        }

        void DrawSimulationSpeed()
        {
            GUI.Box(simulationControls,GUIContent.none,panel);
            float x=simulationControls.x+9,y=simulationControls.y;
            GUI.Label(new Rect(x,y+3,199,14),session.IsGuest?"SIMULATION SPEED · HOST":"SIMULATION SPEED",caption);
            bool enabled=GUI.enabled;
            GUI.enabled=enabled&&!session.IsGuest;
            for(int i=0;i<SimulationSpeeds.Length;i++)
            {
                int speed=SimulationSpeeds[i];
                if(GUI.Button(new Rect(x+i*51,y+20,47,24),SimulationLabels[i],
                    session.SimulationSpeed==speed?activeAction:action))
                    session.SetSimulationSpeed(speed);
            }
            GUI.enabled=enabled;
        }

        void DrawOverlayControls()
        {
            float x=overlayControls.x,y=overlayControls.y;
            if(GUI.Button(new Rect(x,y,112,27),"Road overlay",roadOverlay?activeAction:action))roadOverlay=!roadOverlay;
            if(GUI.Button(new Rect(x+118,y,112,27),"Farm overlay",farmOverlay?activeAction:action))farmOverlay=!farmOverlay;
            if(!farmOverlay)return;
            double acres=0;
            foreach(var farm in map.Farms.Farms.Values)acres+=farm.Acres;
            var summary=new Rect(x+236,y,204,27);
            GUI.Box(summary,GUIContent.none,panel);
            GUI.Label(new Rect(summary.x+8,y+4,190,20),$"{map.Farms.Farms.Count:N0} farms  ·  {acres:N0} acres",body);
        }

        void DrawRegionalOverlays()
        {
            if(Event.current.type!=EventType.Repaint||(!roadOverlay&&!farmOverlay))return;
            if(!regionalOverlayMaterial)
            {
                Shader shader=Shader.Find("Hidden/Internal-Colored");
                if(!shader)return;
                regionalOverlayMaterial=new Material(shader);
                regionalOverlayMaterial.SetInt("_ZTest",(int)UnityEngine.Rendering.CompareFunction.Always);
                regionalOverlayMaterial.SetInt("_ZWrite",0);
                regionalOverlayMaterial.SetInt("_Cull",0);
            }
            if(!regionalOverlayMaterial.SetPass(0))return;
            GL.PushMatrix();
            GL.LoadPixelMatrix(0,Screen.width,0,Screen.height);
            if(roadOverlay)
            {
                GeometryUtility.CalculateFrustumPlanes(cameraView,overlayFrustum);
                GL.Begin(GL.QUADS);
                GL.Color(new Color(1f,.80f,.43f,1f));
                foreach(var road in map.Roads.Roads.Values)
                {
                    var area=road.Area;
                    double spacing=TerrainMap.Spacing;
                    var center=new MapPoint((area.MinX+area.MaxX)*spacing*.5,(area.MinZ+area.MaxZ)*spacing*.5);
                    const float minHeight=TerrainMap.MinHeight,maxHeight=TerrainMap.MaxHeight;
                    var bounds=new Bounds(center.RelativeTo(origin,(minHeight+maxHeight)*.5f),
                        new Vector3((float)((area.MaxX-area.MinX)*spacing),maxHeight-minHeight,
                            (float)((area.MaxZ-area.MinZ)*spacing)));
                    if(!GeometryUtility.TestPlanesAABB(overlayFrustum,bounds))continue;
                    var stations=road.Stations;
                    int step=range>=10000&&!road.Road.curved?stations.Length-1:
                        Math.Clamp((int)(range*.002f*stations.Length/road.Length),1,40);
                    var previous=Project(stations[0].Point,stations[0].Height);
                    for(int i=Math.Min(step,stations.Length-1);;i=Math.Min(i+step,stations.Length-1))
                    {
                        var next=Project(stations[i].Point,stations[i].Height);
                        if(previous.z>cameraView.nearClipPlane&&next.z>cameraView.nearClipPlane&&
                            Mathf.Max(previous.x,next.x)>=-2&&Mathf.Min(previous.x,next.x)<=Screen.width+2&&
                            Mathf.Max(previous.y,next.y)>=-2&&Mathf.Min(previous.y,next.y)<=Screen.height+2)
                        {
                            Vector2 direction=((Vector2)next-(Vector2)previous).normalized;
                            Vector3 side=new(-direction.y,direction.x,0);
                            Vertex(previous-side);Vertex(previous+side);Vertex(next+side);Vertex(next-side);
                        }
                        if(i==stations.Length-1)break;
                        previous=next;
                    }
                }
                GL.End();
            }
            if(farmOverlay&&range>=2500&&pitch>=54)
            {
                GL.Begin(GL.TRIANGLES);
                GL.Color(new Color(.52f,1f,.79f,1f));
                foreach(var farm in map.Farms.Farms.Values)
                {
                    var at=Project(farm.Home,TerrainMap.BaseHeight(farm.Home.X,farm.Home.Z));
                    if(at.z<=cameraView.nearClipPlane||at.x<-6||at.y<-6||at.x>Screen.width+6||at.y>Screen.height+6)continue;
                    for(int i=0;i<10;i++)
                    {
                        float a=i*Mathf.PI*.2f,b=(i+1)*Mathf.PI*.2f;
                        Vertex(at);
                        Vertex(new Vector3(at.x+4*Mathf.Cos(a),at.y+4*Mathf.Sin(a)));
                        Vertex(new Vector3(at.x+4*Mathf.Cos(b),at.y+4*Mathf.Sin(b)));
                    }
                }
                GL.End();
            }
            GL.PopMatrix();

            Vector3 Project(MapPoint point,float height)=>cameraView.WorldToScreenPoint(point.RelativeTo(origin,height));
            static void Vertex(Vector3 p)=>GL.Vertex3(p.x,p.y,0);
        }

        void DrawAutomationControls()
        {
            bool enabled=GUI.enabled;
            GUI.enabled=enabled&&!session.IsGuest;
            if(GUI.Button(automaticFarmsButton,session.AutomaticFarmsEnabled?"Automatic farms · On":"Automatic farms · Off",
                session.AutomaticFarmsEnabled?activeAction:action))
                session.SetAutomaticFarms(!session.AutomaticFarmsEnabled);
            GUI.enabled=GUI.enabled&&!session.GeneratingRoads;
            string label=session.GeneratingRoads?"Generating roads…":"Reset generated roads";
            if(GUI.Button(generatedRoadsButton,new GUIContent(label,session.GeneratedRoadStatus),action))
            {
                FinishStroke();
                if(!session.StartGeneratedRoads(reset:true))Notify(session.GeneratedRoadStatus);
            }
            GUI.enabled=enabled;
        }

        void DrawInspector()
        {
            GUI.Box(inspector,GUIContent.none,panel);
            float x=inspector.x+13,y=inspector.y+9,w=inspector.width-26;
            if(roadTool){DrawRoadInspector(x,y,w);return;}
            if(cityTool){DrawTownInspector(x,y,w);return;}
            if(waterTool)
            {
                GUI.Label(new Rect(x,y,w,20),"WATER SOURCE",caption);
                GUI.Label(new Rect(x,y+28,w,20),"Flow rate   "+waterRate.ToString("N0")+" m³/s",body);
                waterRate=GUI.HorizontalSlider(new Rect(x,y+54,w,16),waterRate,300,15000);
                if(GUI.Button(new Rect(x,y+84,w,27),"Test boat wake",action))ShowWake();
                if(GUI.Button(new Rect(x,y+117,w,27),"Contour lines",contours?activeAction:action))contours=!contours;
                string flow=session.IsGuest?"Water simulated by host":water.ActiveCount==0?"Flow solver idle":
                    water.ActiveCount+" active water tiles";
                GUI.Label(new Rect(x,y+152,w,20),flow,caption);
                GUI.Label(new Rect(x,y+173,w,20),"Surface updates   "+waterView.UploadMilliseconds.ToString("0.00")+" ms",caption);
                return;
            }
            GUI.Label(new Rect(x,y,w,20),editing?"TERRAIN BRUSH":"MAP OPTIONS",caption);
            if(editing)
            {
                GUI.Label(new Rect(x,y+27,w,18),"Radius   "+radius.ToString("0")+" m",body);
                radius=GUI.HorizontalSlider(new Rect(x,y+49,w,15),radius,24,1600);
                GUI.Label(new Rect(x,y+67,w,18),"Strength   "+Mathf.RoundToInt(strength*100)+"%",body);
                strength=GUI.HorizontalSlider(new Rect(x,y+89,w,15),strength,.05f,1f);
                if(brushMode==BrushMode.Flatten)
                {
                    GUI.Label(new Rect(x,y+108,110,22),"Target (meters)",body);
                    GUI.SetNextControlName("height");
                    string value=GUI.TextField(new Rect(x+111,y+108,62,22),targetText,10,field);
                    if(value!=targetText)
                    {
                        targetText=value;
                        if(float.TryParse(value,out float entered)&&float.IsFinite(entered))
                            targetHeight=Mathf.Clamp(entered,TerrainMap.MinHeight,TerrainMap.MaxHeight);
                    }
                    if(GUI.Button(new Rect(x+179,y+108,w-179,22),"Sample",picking?activeAction:action))
                        picking=!picking;
                }
                y+=136;
            }
            if(GUI.Button(new Rect(x,y+17,w,27),"Contour lines",contours?activeAction:action))contours=!contours;
            GUI.enabled=map.CanUndo;
            if(GUI.Button(new Rect(x,y+53,w*.5f-3,27),"Undo",action))History(false);
            GUI.enabled=map.CanRedo;
            if(GUI.Button(new Rect(x+w*.5f+3,y+53,w*.5f-3,27),"Redo",action))History(true);
            GUI.enabled=true;
            if(!editing&&hasLegacyDemoSave&&GUI.Button(new Rect(x,y+85,w,25),"Load old Boundary demo save",action))
                Load(true);
            if(editing)GUI.Label(new Rect(x,y+86,w,20),map.EditCount.ToString("N0")+" edited elevation samples",caption);
        }

        void DrawTownInspector(float x,float y,float w)
        {
            GUI.Label(new Rect(x,y,w,20),"PLACE CITY",caption);
            GUI.Label(new Rect(x,y+25,w,20),townPending?"Waiting for host…":"Click dry, mostly flat ground",body);
            GUI.Label(new Rect(x,y+55,w,19),"SETTLEMENTS",caption);
            int count=map.Towns.Towns.Count;
            const float listHeight=139;
            float listWidth=w-(count*27>listHeight?17:0);
            townListScroll=GUI.BeginScrollView(new Rect(x,y+80,w,listHeight),townListScroll,new Rect(0,0,listWidth,count*27));
            TownSimulation.Town next=null;
            int row=0;
            foreach(var town in map.Towns.Towns.Values)
                if(GUI.Button(new Rect(0,row++*27,listWidth,23),$"{town.Name} · {town.Homes.Count} buildings",cityTag))next=town;
            GUI.EndScrollView();
            if(next==null)return;
            cityTool=false;
            SelectTown(next.Id);
            SetFocus(next.Center.X,next.Center.Z);
            range=Mathf.Min(range,260);
        }

        void DrawRoadInspector(float x,float y,float w)
        {
            GUI.Label(new Rect(x,y,w,20),"ROAD TYPE",caption);
            string[] modes={"Straight","Curved","Parallel","Remove"};
            float half=w*.5f-3;
            for(int i=0;i<RoadProfile.Count;i++)
            {
                var type=(RoadType)i;
                var profile=RoadProfile.For(type);
                float bx=x+(i%2)*(half+6),by=y+23+(i/2)*27;
                if(!GUI.Button(new Rect(bx,by,half,23),profile.Name,roadType==type?activeAction:action)||roadType==type)continue;
                roadType=type;
                if(roadMode==RoadMode.Parallel)HideRoadPreview();
                else ResetRoadPlacement();
            }
            y+=105;
            for(int i=0;i<modes.Length;i++)
            {
                float bx=x+(i%2)*(half+6),by=y+26+(i/2)*32;
                if(GUI.Button(new Rect(bx,by,half,26),modes[i],(int)roadMode==i?activeAction:action))
                {
                    roadMode=(RoadMode)i;
                    ResetRoadPlacement();
                }
            }
            var selected=RoadProfile.For(roadType);
            GUI.Label(new Rect(x,y+91,w,18),$"{selected.HalfWidth*2:F1} m wide  ·  {selected.HalfWidth*2/.3048f:F0} ft",body);
            if(roadMode==RoadMode.Parallel)
            {
                var guide=map.Roads.Roads.TryGetValue(parallelRoad,out var source)?source.Profile:selected;
                float minimum=RoadNetwork.ParallelMinimum(guide,selected);
                float current=Mathf.Max(minimum,roadSpacing);
                GUI.Label(new Rect(x,y+111,w,19),$"Centerline spacing  {current:0} m",body);
                float spacing=Mathf.Round(GUI.HorizontalSlider(new Rect(x,y+130,w,16),current,
                    minimum,RoadNetwork.MaximumSpacing));
                if(spacing!=current){roadSpacing=spacing;HideRoadPreview();}
            }
            else GUI.Label(new Rect(x,y+120,w,18),"Rock cuts in tan · Embankments in green",caption);
            if(roadPreviewVisible&&roadPreview.Path!=null)
            {
                var path=roadPreview.Path;
                GUI.Label(new Rect(x,y+153,w,20),$"{path.Length:N0} m  ·  {path.GradePercent:F1}% grade",body);
            }
            string status=roadPreviewVisible?roadPreview.Error??roadPreview.Warning:null;
            if(!string.IsNullOrEmpty(status))
            {
                var wrap=new GUIStyle(body){wordWrap=true,normal={textColor=Warm}};
                GUI.Label(new Rect(x,y+175,w,48),status,wrap);
            }
        }

        void ShowWake()
        {
            FinishStroke();
            double z=TerrainMap.Start.Z-300;
            var point=new MapPoint(TerrainMap.ShoreX(z)-690,z);
            SetFocus(point.X,point.Z);range=720;pitch=42;heading=0;
            waterView.StartVessel(point);
            Notify("Boat wake test · Cedar Coast");
        }

        void DrawNavigation()
        {
            GUI.Box(navigation,GUIContent.none,panel);
            GUI.Label(new Rect(navigation.x+13,navigation.y+6,192,20),"REGIONAL OVERVIEW",caption);
            GUI.DrawTexture(overviewRect,overview,ScaleMode.StretchToFill);
            if(overviewRoads)GUI.DrawTexture(overviewRect,overviewRoads,ScaleMode.StretchToFill);
            float nx=(float)(focus.X/TerrainMap.Extent),nz=(float)(focus.Z/TerrainMap.Extent);
            float ox=overviewRect.x+nx*overviewRect.width,oy=overviewRect.yMax-nz*overviewRect.height;
            Color color=GUI.color;GUI.color=Warm;
            GUI.DrawTexture(new Rect(ox-4,oy-1,8,2),Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(ox-1,oy-4,2,8),Texture2D.whiteTexture);
            GUI.color=color;
            Event input=Event.current;
            if(input.type==EventType.MouseDown&&input.button==0&&overviewRect.Contains(input.mousePosition))
            {
                float px=(input.mousePosition.x-overviewRect.x)/overviewRect.width;
                float pz=(overviewRect.yMax-input.mousePosition.y)/overviewRect.height;
                SetFocus(px*TerrainMap.Extent,pz*TerrainMap.Extent);
                range=Mathf.Min(range,25000);pitch=57;
                input.Use();
            }
            float x=navigation.x+13,y=navigation.y+178;
            if(GUI.Button(new Rect(x,y,46,24),"Coast",action))ReturnToCoast();
            if(GUI.Button(new Rect(x+49,y,50,24),"Region",action))FitWorld();
            if(GUI.Button(new Rect(x+102,y,44,24),"Save",action))Save();
            if(GUI.Button(new Rect(x+149,y,44,24),"Load",action))Load();
            GUI.Label(new Rect(x,y+25,196,18),range>=1000?(range/1000).ToString("0.0")+" km camera range":range.ToString("0")+" m camera range",caption);
        }

        void OnDestroy()
        {
            debugHistory?.Dispose();
            tiles?.Dispose();
            boundaries?.Dispose();
            if(map!=null)
            {
                map.Roads.Reset-=ResetRoadPlacement;
                map.Roads.Reset-=InvalidateOverviewRoads;
                map.Roads.Changed-=InvalidateOverviewRoad;
                map.Changed-=InvalidateAreaHover;
                map.Towns.Reset-=ResetTownSelection;
            }
            roadView?.Dispose();
            townView?.Dispose();
            farmView?.Dispose();
            session?.Dispose();
            waterView?.Dispose();
            water?.Dispose();
            Destroy(titleShade);
            Destroy(ringMaterial);Destroy(regionalOverlayMaterial);Destroy(overview);Destroy(overviewRoads);Destroy(panelTexture);Destroy(buttonTexture);Destroy(highlightTexture);
        }
    }
}
