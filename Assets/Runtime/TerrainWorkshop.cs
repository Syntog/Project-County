using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop : MonoBehaviour
    {
        const float MinDistance=28, EditDistance=10500;
        static readonly Color Ink=new Color32(25,26,30,255);
        static readonly Color Accent=new Color32(255,190,64,255);
        static readonly Color Warm=new Color32(255,208,130,255);
        static readonly Color Muted=new Color32(185,194,204,255);
        TerrainMap map;
        enum RoadMode {Straight,Curved,Parallel,Remove}
        public SimulationClock Clock {get;private set;}
        TerrainSession session;
        WaterWorld water;
        WaterView waterView;
        RoadView roadView;
        [SerializeField] GameObject towerPrefab;
        TownView townView;
        FarmView farmView;
        FarmSimulation.Farm hoveredFarm;
        WorkshopCapture capture;
        JurisdictionOverlay boundaries;
        readonly List<Rect> boundaryReservations=new(10);
        Vector2 areaScroll,townListScroll;
        enum CityTool { Directory, Place, Factory, Plaza, Rural, Grocery, OneWorldTradeCenter }
        RuralLayout ruralLayout=RuralLayout.Deep;
        RuralProperty hoveredRural;
        string ruralPreview;
        CityTool cityTool;
        bool PlacingCityItem=>cityTool!=CityTool.Directory;
        bool townPending,hoverOnMap;
        float nextIndustryPreview;
        readonly List<MapPoint> industryOutline=new();
        string industryError;
        int selectedTown;
        MapPoint hoveredPoint;
        RoadMode roadMode;
        RoadStructure roadStructure=RoadStructure.Auto;
        float bridgeRise=9,tunnelDepth=11;
        bool structureOverlay;
        RoadType roadType=RoadType.LocalStreet;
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
        Rect sessionButton,networkPanel,areaPanel;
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
        bool openWorkshop,framingRegion,showFertility;
        int resumeAfterSetup=-1;
        GeneratedWorld pendingWorld;
        GUIStyle panel,title,caption,body,action,activeAction,field;
        GUIStyle countyTag,cityTag,activeCountyTag,activeCityTag;
        Rect banner,toolbar,inspector,navigation,simulationControls;
        Rect overviewRect;
        Rect overlayControls;
        bool roadOverlay,farmOverlay;
        CityPhaseOverlay cityPhases;
        Material regionalOverlayMaterial;
        bool overviewRoadsDirty=true;
        readonly Plane[] overlayFrustum=new Plane[6];

        void Awake()
        {
            if(Application.isBatchMode&&Array.IndexOf(Environment.GetCommandLineArgs(),"-economySmoke")>=0)
            {
                try{StarterEconomyCheck.Verify();Application.Quit(0);}
                catch(Exception error){Debug.LogException(error);Application.Quit(1);}
                enabled=false;
                return;
            }
            int quality=Array.IndexOf(QualityNames,PlayerPrefs.GetString(QualityPreference,""));
            if(quality>=0&&Array.IndexOf(Environment.GetCommandLineArgs(),"-screen-quality")<0)
                QualitySettings.SetQualityLevel(quality,true);
            saves=new GameSaves(Application.persistentDataPath);
            debugHistory=new WorkshopDebugHistory();
            LoadHudArt();
            Application.targetFrameRate=60;
            titleArtwork=Resources.Load<Texture2D>("CedarCoastSkyline");
            brandLogo=Resources.Load<Texture2D>("ProjectCountyLogo");
            titleShade=new Texture2D(128,1,TextureFormat.RGBA32,false) {
                wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear
            };
            for(int x=0;x<128;x++)
                titleShade.SetPixel(x,0,new Color(.035f,.065f,.08f,.74f*Mathf.Pow(1-x/127f,2.2f)));
            titleShade.Apply(false,true);
            if(Application.isBatchMode&&Array.IndexOf(Environment.GetCommandLineArgs(),"-terrainBenchmark")>=0)
                StartCoroutine(RunTerrainBenchmark(Array.IndexOf(Environment.GetCommandLineArgs(),"-denseForest")>=0));
        }

        // Enter from Update, after the setup screen has released its IMGUI controls.
        void StartGeneratedWorld(GeneratedWorld world)=>pendingWorld=world;

        void EnterWorkshop()
        {
            map=new TerrainMap(manualRoadsOnly:true,world:pendingWorld);
            InstallPendingRoads();
            pendingWorld=null;
            map.WorldChanged+=RefreshRegion;
            WatchPlanning();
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
            map.Towns.Changed+=RefreshTownPopulation;
            map.Towns.MunicipalityChanged+=NotifyAnnexation;
            waterView=new WaterView(transform,water,map);
            capture=new WorkshopCapture();
            roadView=new RoadView(transform,map);
            townView=new TownView(transform,map,towerPrefab);
            farmView=new FarmView(transform,map);
            focus=TakePreviewStart();
            var viewer=new GameObject("Perspective survey camera",typeof(Camera));
            viewer.transform.SetParent(transform,false);
            cameraView=viewer.GetComponent<Camera>();
            cityPhases=viewer.AddComponent<CityPhaseOverlay>();
            viewer.tag="MainCamera";
            cameraView.fieldOfView=49;
            cameraView.clearFlags=CameraClearFlags.SolidColor;
            cameraView.backgroundColor=new Color(.53f,.68f,.72f);
            var scenery=new GameObject("Streamed terrain tiles");
            scenery.transform.SetParent(transform,false);
            tiles=new TerrainTiles(scenery.transform,map,water);
            cityPhases.Initialize(map,tiles.Ground);
            var indicator=new GameObject("Sculpting footprint",typeof(LineRenderer));
            indicator.layer=WorkshopCapture.OverlayLayer;
            indicator.transform.SetParent(transform,false);
            ring=indicator.GetComponent<LineRenderer>();
            ringMaterial=new Material(Resources.Load<Shader>("CountyGuide"));
            ring.sharedMaterial=ringMaterial;
            ring.loop=true;ring.positionCount=80;ring.enabled=false;
            CreateOverview();
            UpdateCamera();
        }

        void RefreshRegion()
        {
            CloseGovernment();
            government=null;
            ClearMeasurement();
            ClearFarmPin();
            boundaries.Select(null);
            inspectedState=null;
            if(map.World?.States!=null)boundaries.Visible=boundaries.StateLines=boundaries.SettlementLines=true;
            seatLabels.Clear();
            countySeats.Clear();
            directoryCatalog=null;
            seatDirectory=false;
            surveyOpen=false;
            showFertility=waterDepthOverlay=shorelineOverlay=streetPlanOverlay=false;
            tiles.Fertility=false;
            selectedBlockPoint=null;
            hudJurisdictions=null;
            previousFocus=new MapPoint(double.NaN,double.NaN);
            var start=TakePreviewStart();
            SetFocus(start.X,start.Z);
            range=5400;heading=-8;pitch=54;
            CreateOverview();
            overviewRoadsDirty=true;
        }

        void CreateOverview()
        {
            if(overview)Destroy(overview);
            int size=map.IsProcedural?512:160;
            overview=new Texture2D(size,size,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
            var pixels=new Color32[size*size];
            for(int z=0;z<size;z++)
            for(int x=0;x<size;x++)
            {
                float h;
                if(map.IsProcedural)
                {
                    int stride=WorldAtlas.Size/size;
                    int offset=(z*stride+stride/2)*WorldAtlas.Size+x*stride+stride/2;
                    var atlas=map.Atlas;
                    if(atlas.Shores!=null)
                    {
                        // Integrate the complete minimap footprint. A river can
                        // wind between all four central atlas samples.
                        int wet=0;
                        bool channel=false;
                        int first=z*stride*WorldAtlas.Size+x*stride;
                        for(int row=0;row<stride;row++)
                        for(int k=first+row*WorldAtlas.Size,end=k+stride;k<end;k++)
                        {
                            int fraction=atlas.Shores.Coverage(k);
                            wet+=fraction;
                            if(fraction>0&&atlas.Water[k]==3)channel=true;
                        }
                        float water=wet/(255f*stride*stride);
                        if(channel)water=Mathf.Min(1,water*3.5f);
                        Color land=Color.Lerp(new Color(.29f,.47f,.33f),new Color(.68f,.65f,.43f),
                            Mathf.Clamp01(atlas.MapTone(atlas.Surface[offset])/450));
                        pixels[z*size+x]=Color.Lerp(land,new Color(.12f,.31f,.37f),water);
                        continue;
                    }
                    h=atlas.Ground[offset];
                    if(atlas.Water[offset]!=0)h=-1;
                    else if(atlas.Water[offset+1]==3||atlas.Water[offset-1]==3||
                        atlas.Water[offset+WorldAtlas.Size]==3||atlas.Water[offset-WorldAtlas.Size]==3)h=-1;
                }
                else h=TerrainMap.BaseHeight(x*map.ExtentMetres/size,z*map.ExtentMetres/size);
                pixels[z*size+x]=h<=0?new Color(.12f,.31f,.37f):
                    Color.Lerp(new Color(.29f,.47f,.33f),new Color(.68f,.65f,.43f),Mathf.Clamp01(h/450));
            }
            overview.SetPixels32(pixels);
            overview.Apply();
        }

        static Color32 RoadColor(RoadType type)=>type switch
        {
            RoadType.Interstate or RoadType.DividedHighway or RoadType.RegionalHighway=>new(255,98,129,255),
            RoadType.PavedCounty=>new(255,232,146,255),
            RoadType.Arterial=>new(255,139,76,255),
            RoadType.Collector=>new(135,177,255,255),
            RoadType.RuralGravel or RoadType.NarrowLane=>new(221,176,144,255),
            _=>new(241,245,252,255)
        };

        const int RoadRasterSize=384;
        readonly Color32[] roadPixels=new Color32[RoadRasterSize*RoadRasterSize];
        bool newRoadPixels,overviewStructures;
        void InvalidateOverviewRoads()=>overviewRoadsDirty=true;
        void InvalidateOverviewRoad(RoadNetwork.Path path,bool added)
        {
            if(!added)overviewRoadsDirty=true;
            else if(!overviewRoadsDirty)
            {
                // A city can extend a street every few seconds. Add just that
                // segment instead of tracing the regional network each time.
                PaintOverviewRoad(path);
                newRoadPixels=true;
            }
        }

        void RefreshOverviewRoads()
        {
            if(overviewStructures!=structureOverlay)
            {
                overviewStructures=structureOverlay;
                overviewRoadsDirty=true;
            }
            if(!overviewRoadsDirty&&!newRoadPixels)return;
            if(!overviewRoads)overviewRoads=new Texture2D(RoadRasterSize,RoadRasterSize,TextureFormat.RGBA32,true){
                wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear};
            if(overviewRoadsDirty)
            {
                Array.Clear(roadPixels,0,roadPixels.Length);
                foreach(var path in map.Roads.Roads.Values)PaintOverviewRoad(path);
            }
            overviewRoads.SetPixels32(roadPixels);
            overviewRoads.Apply(true);
            overviewRoadsDirty=newRoadPixels=false;
        }

        void PaintOverviewRoad(RoadNetwork.Path path)
        {
            const int size=RoadRasterSize;
            bool crossing=overviewStructures&&path.Structured;
            var color=crossing?(Color32)(path.Road.structure==RoadStructure.Tunnel?BoreTint:DeckTint):RoadColor(path.Road.type);
            bool major=crossing||path.Road.type is RoadType.RegionalHighway or RoadType.DividedHighway or RoadType.Interstate or RoadType.PavedCounty;
            var last=Project(path.Stations[0].Point);
            Mark(last.x,last.y);
            int stride=path.Road.curved?Math.Max(1,(int)(path.Stations.Length*550/path.Length)):path.Stations.Length-1;
            for(int segment=Math.Min(stride,path.Stations.Length-1);;segment=Math.Min(segment+stride,path.Stations.Length-1))
            {
                Vector2Int next=Project(path.Stations[segment].Point);
                int steps=Math.Max(Math.Abs(next.x-last.x),Math.Abs(next.y-last.y));
                for(int i=1;i<=steps;i++)
                {
                    float t=i/(float)steps;
                    Mark(Mathf.RoundToInt(Mathf.Lerp(last.x,next.x,t)),Mathf.RoundToInt(Mathf.Lerp(last.y,next.y,t)));
                }
                last=next;
                if(segment==path.Stations.Length-1)break;
            }
            void Mark(int x,int z)
            {
                int i=z*size+x;
                roadPixels[i]=color;
                // Leave major routes about one screen pixel wide when collapsed.
                if(!major)return;
                if(x>0)roadPixels[i-1]=color;
                if(x<size-1)roadPixels[i+1]=color;
                if(z>0)roadPixels[i-size]=color;
                if(z<size-1)roadPixels[i+size]=color;
            }
            Vector2Int Project(MapPoint p)=>new(
                Mathf.Clamp((int)(p.X/map.ExtentMetres*size),0,size-1),
                Mathf.Clamp((int)(p.Z/map.ExtentMetres*size),0,size-1));
        }

        static readonly int WaterOverlayId=Shader.PropertyToID("_CountyWaterOverlay");
        void SetWaterOverlays(bool enabled=true)=>Shader.SetGlobalVector(WaterOverlayId,
            new Vector4(enabled&&waterDepthOverlay?1:0,enabled&&shorelineOverlay?1:0,0,0));

        void UpdateCamera()
        {
            origin=new MapPoint(Math.Round(focus.X/4096)*4096,Math.Round(focus.Z/4096)*4096);
            Quaternion rotation=Quaternion.Euler(pitch,heading,0);
            if(focus.X!=previousFocus.X||focus.Z!=previousFocus.Z)
            {
                previousFocus=focus;
                focusHeight=map.Height(focus);
            }
            if(framingRegion)range=RegionDistance(cameraView.fieldOfView,cameraView.aspect,focusHeight,map.ExtentMetres);
            Vector3 center=focus.RelativeTo(origin,focusHeight);
            Vector3 position=center-rotation*Vector3.forward*range;
            var under=new MapPoint(origin.X+position.x,origin.Z+position.z);
            float floor=map.Height(under)+9;
            if(position.y<floor)
            {
                position.y=floor;
                // When a steep ridge lifts the camera, keep the focus point in view.
                rotation=Quaternion.LookRotation(center-position,Vector3.up);
            }
            cameraView.transform.SetPositionAndRotation(position,rotation);
            cameraView.nearClipPlane=Mathf.Max(.25f,range*.00045f);
            cameraView.farClipPlane=MapFarClip(origin,position,rotation*Vector3.forward,map.ExtentMetres);
            cityPhases.Origin=origin;
            roadView.MoveOrigin(origin);
        }

        public static float RegionDistance(float fieldOfView,float aspect,float centerHeight,double extentMetres=TerrainMap.Extent)
        {
            float halfField=Mathf.Tan(fieldOfView*.5f*Mathf.Deg2Rad)*Mathf.Min(1,aspect);
            // Leave a margin around all four sides, including at the highest elevation.
            return (float)extentMetres*.5f/(halfField*.9f)+TerrainMap.MaxHeight-centerHeight;
        }

        public static float MapFarClip(MapPoint origin,Vector3 position,Vector3 forward,double extentMetres=TerrainMap.Extent)
        {
            // The far plane measures forward depth, so choose the map corner furthest along that axis.
            var farCorner=new MapPoint(forward.x>=0?extentMetres:0,forward.z>=0?extentMetres:0);
            float height=forward.y>=0?TerrainMap.MaxHeight:TerrainMap.MinHeight;
            return Mathf.Max(90000,Vector3.Dot(farCorner.RelativeTo(origin,height)-position,forward)+4000);
        }

        void Update()
        {
            if(WorldSetupOpen)
            {
                if(session!=null&&resumeAfterSetup<0)
                {
                    resumeAfterSetup=Clock.Speed;
                    session.SetSimulationSpeed(0);
                }
                UpdateRegionalPlan();
                return;
            }
            // Wait for IMGUI to release the menu before creating or replacing a world.
            if(pendingLoad!=null)
            {
                var entry=pendingLoad;
                pendingLoad=null;
                LoadGame(entry);
                return;
            }
            if(tiles==null)
            {
                if(pendingWorld==null&&!openWorkshop&&HandleSaveShortcuts())return;
                if(pendingWorld!=null||openWorkshop||Input.GetKeyDown(KeyCode.Return))EnterWorkshop();
                return;
            }
            if(resumeAfterSetup>=0)
            {
                session.SetSimulationSpeed(resumeAfterSetup);
                resumeAfterSetup=-1;
            }
            if(pendingWorld!=null)
            {
                var next=pendingWorld;
                pendingWorld=null;
                session.CloseStroke();
                map.ReplaceRemote(next.Counties,world:next);
                InstallPendingRoads();
                water.Replace(null);
                Clock.Reset();
                session.SetSimulationSpeed(1);
                CollapseTools();
                Notify(next.Recipe.TypeName+"  ·  "+next.Recipe.Code);
            }
            bool menuInput=!labOpen&&HandleSaveShortcuts();
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
            // Use spare frame time for larger maps; reduce the allowance promptly on a hitch.
            float frameTime=Time.unscaledDeltaTime;
            double target=map.Towns.Towns.Count>=8&&frameTime<=.018f?5:1.8;
            // At accelerated speeds a single expensive survey can fall behind
            // even in a small world. Use spare frame time only while work is pending.
            if(Clock.Speed>=5&&frameTime<.018f&&map.Towns.ReviewingGrowth)
                target=Math.Max(target,Math.Min(5,1.8+(.018f-frameTime)*500));
            map.Towns.FrameBudgetMilliseconds=Math.Min(target,map.Towns.FrameBudgetMilliseconds+.15);
            if(!menuSpeed.HasValue)
            {
                session.Pump();
                if(!labOpen&&planningMask!=0)UpdatePlanning();
            }
            long networkEnd=System.Diagnostics.Stopwatch.GetTimestamp();
            if(townPending&&!session.IsGuest)townPending=false;
            if(sculpting&&guestSculpting&&!session.Ready)FinishStroke();
            ValidateFarmPin();
            Layout();
            if(!debugOptions&&!menuInput)ReadInputs();
            UpdateCamera();
            UpdateUtilizationMeshes();
            roadView.UpdatePending(focus,range);
            RefreshOverviewRoads();
            UpdateCurrentAreas();
            if(labOpen)UpdateBlockLab();
            if(surveyOpen)UpdateLandSurvey();
            long terrainStart=System.Diagnostics.Stopwatch.GetTimestamp();
            SetWaterOverlays(!labOpen);
            tiles.Contours=!labOpen&&contours;
            tiles.Fertility=!labOpen&&SoilVisible;
            tiles.SurveyOverlay.Update(surveyOpen&&surveyTint,surveyUse,focus,range,surveyMode);
            tiles.Update(focus,origin,range,pitch,cameraView);
            long terrainEnd=System.Diagnostics.Stopwatch.GetTimestamp();
            water.Update(savePreparationSpeed.HasValue);
            UpdateSave();
            long waterEnd=System.Diagnostics.Stopwatch.GetTimestamp();
            waterView.Update(focus,origin,range);
            long waterMeshesEnd=System.Diagnostics.Stopwatch.GetTimestamp();
            var pointer=new Vector2(Input.mousePosition.x,Screen.height-Input.mousePosition.y)/uiScale;
            hoveredRural=!labOpen&&!Measuring&&hoverOnMap&&range<=2600&&!OnInterface(pointer)?map.Towns.RuralAt(hoveredPoint):null;
            townView.Update(origin,hoveredRural!=null?-hoveredRural.id:selectedTown,range,focus);
            long townsViewEnd=System.Diagnostics.Stopwatch.GetTimestamp();
            Vector3 mouse=Input.mousePosition;
            hoveredFarm=!labOpen&&!Measuring&&hoverOnMap&&!OnInterface(new Vector2(mouse.x,Screen.height-mouse.y)/uiScale)?
                map.Farms.At(hoveredPoint):null;
            farmView.Update(origin,focus,range,activeTab==4&&inspector.height>0?pinnedFarm??hoveredFarm:hoveredFarm,!labOpen&&farmOverlay);
            debugHistory.Record(started,networkEnd,terrainStart,terrainEnd,waterEnd,waterMeshesEnd,
                townsViewEnd,System.Diagnostics.Stopwatch.GetTimestamp(),water,
                session.LastCityGrowthMilliseconds,session.LastFarmGrowthMilliseconds);
            if(!menuInput)ReadCaptureHotkeys();
        }

        string CaptureTool()
        {
            if(labOpen)return "Debug / Block development lab";
            if(surveyOpen)return "Land survey";
            if(roadTool)return "Roads / "+roadMode;
            if(PlacingCityItem)return cityTool switch {
                CityTool.Rural=>"Rural homes",
                CityTool.OneWorldTradeCenter=>"Place One World Trade Center",
                CityTool.Factory=>"Place food processor",CityTool.Plaza=>"Place processing campus",CityTool.Grocery=>"Place grocery store",_=>"Place City"};
            if(waterTool)return "Water";
            if(activeTab==4)return "Farms";
            if(Measuring)return measureArea?"Measure area":"Measure distance";
            return editing?brushMode.ToString():"Explore";
        }

        void ReadInputs()
        {
            bool text=editingHeightText||uiTextFocused;
            if(Input.GetKeyDown(KeyCode.F8)&&(!text||labOpen))
            {
                if(labOpen)CloseBlockLab();else OpenBlockLab();
                return;
            }
            if(labOpen&&Input.GetKeyDown(KeyCode.Escape)){CloseBlockLab();return;}
            if(labOpen&&!text&&Input.GetKeyDown(KeyCode.Home))FocusLabBlock();
            if(!labOpen&&!text)
            {
                if(Input.GetKeyDown(KeyCode.Home)) FitWorld();
                if(Input.GetKeyDown(KeyCode.O))ToggleOverlays();
                if(roadTool&&roadMode!=RoadMode.Remove)
                {
                    int delta=(Input.GetKeyDown(KeyCode.PageUp)?1:0)-(Input.GetKeyDown(KeyCode.PageDown)?1:0);
                    if(delta!=0)AdjustElevation(delta*(Input.GetKey(KeyCode.LeftShift)?1:3));
                }
                if(Input.GetKeyDown(KeyCode.Space))TogglePause();
                if(Input.GetKeyDown(KeyCode.Escape))
                {
                    if(qualityMenu)qualityMenu=false;
                    else if(debugMenu)debugMenu=false;
                    else if(overlaysOpen&&overlayCategory>=0)overlayCategory=-1;
                    else if(overlaysOpen||menuOpen||multiplayerOpen||miniExpanded)CloseMenus();
                    else if(governmentOpen)CloseGovernment();
                    else if(ReviewingAnnexation||DrawingExpansion){EndAnnexationReview();return;}
                    else if(Measuring&&measureStart.HasValue)ClearMeasurement();
                    else if(activeTab==4&&pinnedFarm!=null)ClearFarmPin();
                    else if(roadTool&&(hasRoadStart||parallelRoad!=0||waitingForRoad))ResetRoadPlacement();
                    else CollapseTools();
                }
                bool ctrl=Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.RightControl);
                if(!ctrl&&map.IsProcedural&&Input.GetKeyDown(KeyCode.L))ToggleLandSurvey();
                if(!ctrl&&Input.GetKeyDown(KeyCode.G))ToggleGovernment();
                if(DrawingExpansion)
                {
                    if(Input.GetKeyDown(KeyCode.Backspace)||ctrl&&Input.GetKeyDown(KeyCode.Z))UndoExpansionPoint();
                }
                else
                {
                    if(ctrl&&Input.GetKeyDown(KeyCode.Z)){FinishStroke();History(false);}
                    if(ctrl&&Input.GetKeyDown(KeyCode.Y)){FinishStroke();History(true);}
                }
            }
            Vector2 pointer=new(Input.mousePosition.x,Screen.height-Input.mousePosition.y);
            pointer/=uiScale;
            bool onInterface=OnInterface(pointer);
            if(Input.GetMouseButtonDown(0)&&!onInterface&&(menuOpen||multiplayerOpen||miniExpanded))
            {
                CloseMenus();
                return;
            }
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
                    float limit=RegionDistance(cameraView.fieldOfView,cameraView.aspect,focusHeight,map.ExtentMetres);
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
            if(labOpen)return;
            if(DrawingExpansion)
            {
                ExpansionPointer(!onInterface&&!orbit&&!pan);
                return;
            }
            if(ReviewingAnnexation)
            {
                if(!onInterface&&!orbit&&!pan&&Input.GetMouseButtonDown(0))
                {
                    UpdateCurrentAreas();
                    if(hoverOnMap)ToggleAnnexParcel(hoveredPoint);
                }
                return;
            }
            if(surveyOpen)
            {
                if(!onInterface&&!orbit&&!pan&&Input.GetMouseButtonDown(0))
                {
                    UpdateCurrentAreas();
                    if(hoverOnMap)PinSurvey(hoveredPoint);
                }
                return;
            }
            if(Measuring)
            {
                bool available=!onInterface&&!orbit&&!pan;
                if(available)UpdateCurrentAreas();
                MeasurePointer(available&&hoverOnMap?hoveredPoint:null,
                    Input.GetMouseButtonDown(0),Input.GetMouseButton(0),Input.GetMouseButtonUp(0));
                return;
            }
            if(activeTab==4&&!onInterface&&!orbit&&!pan&&Input.GetMouseButtonDown(0))
            {
                UpdateCurrentAreas();
                PickFarm();
                return;
            }
            if(!onInterface&&!orbit&&!pan&&Input.GetMouseButtonDown(0)&&
                (governmentOpen||planningMask==0&&(collapsed||activeTab==0&&!editing)))
            {
                UpdateCurrentAreas();
                if(hoverOnMap&&InspectProperty(hoveredPoint))return;
            }
            if(planningMask!=0&&!onInterface&&!orbit&&!pan&&!editing&&!waterTool&&!roadTool&&!PlacingCityItem&&Input.GetMouseButtonDown(0))
            {
                selectedBlockPoint=PickGround(out var hit)&&BlockAt(hit)!=null?hit:null;
                if(selectedBlockPoint.HasValue)SelectArea(null);
            }
            if(!(editing||waterTool||roadTool||PlacingCityItem)||onInterface||orbit||pan||(session.IsGuest&&!session.Ready))
            {HideRoadPreview();return;}
            if(range>EditDistance)
            {
                HideRoadPreview();
                if(Input.GetMouseButtonDown(0)) Notify(roadTool?"Zoom closer to place roads.":
                    waterTool?"Zoom closer to pour water.":PlacingCityItem?"Zoom closer to build.":"Zoom closer to sculpt terrain.");
                return;
            }
            if(!PickGround(out MapPoint point)){HideRoadPreview();return;}
            if(PlacingCityItem)
            {
                if(cityTool==CityTool.Place)ReadTown(point);
                else ReadProperty(point,Input.GetMouseButtonDown(0));
                return;
            }
            if(roadTool){ReadRoad(point);return;}
            if(waterTool&&Clock.Speed==0)
            {
                FinishStroke();
                if(Input.GetMouseButtonDown(0))Notify("Resume the simulation to pour water.");
                return;
            }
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
            request.structure=roadStructure;
            request.lift=roadStructure==RoadStructure.Bridge?bridgeRise:roadStructure==RoadStructure.Tunnel?tunnelDepth:0;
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
            focus=new MapPoint(Math.Clamp(x,0,map.ExtentMetres),Math.Clamp(z,0,map.ExtentMetres));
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
                return hit.X>=0&&hit.Z>=0&&hit.X<=map.ExtentMetres&&hit.Z<=map.ExtentMetres;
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

        void ReadProperty(MapPoint point,bool clicked)
        {
            if(townPending)return;
            bool rural=cityTool==CityTool.Rural;
            var kind=cityTool switch {
                CityTool.OneWorldTradeCenter=>IndustryKind.OneWorldTradeCenter,
                CityTool.Grocery=>IndustryKind.Grocery,
                CityTool.Factory=>IndustryKind.Factory,
                _=>IndustryKind.Plaza
            };
            if(rural&&(session.IsGuest||session.GeneratingRoads))return;
            if(clicked)
            {
                // The host validates the exact click, independent of the throttled preview.
                if(rural)
                {
                    session.CloseStroke();
                    if(map.Towns.PlanRural(point,ruralLayout,session.WaterCover,out var property,out string error,true))
                        Notify(RuralSummary(property));
                    else Notify(error);
                }
                else townPending=session.PlaceIndustry(point,kind)&&session.IsGuest;
                nextIndustryPreview=0;
                return;
            }
            if(Time.unscaledTime>=nextIndustryPreview)
            {
                industryOutline.Clear();
                TownHome preview=default;
                ruralPreview=null;
                if(rural)
                {
                    if(map.Towns.PlanRural(point,ruralLayout,session.WaterCover,out var property,out industryError))
                    {
                        preview=property.homes[0];
                        ruralPreview=$"{property.Acres:N1} acres  ·  {property.homes.Length} "+
                            (property.homes.Length==1?"home":"homes")+"  ·  Click to place";
                    }
                }
                else if(!session.PreviewIndustry(point,kind,out preview,out industryError))preview=default;
                if(preview.parcel!=null)
                {
                    // Subdivide long edges to follow the terrain and retain curved frontage.
                    var points=preview.parcel.boundary[0].points;
                    for(int i=0,j=points.Length-1;i<points.Length;j=i++)
                    {
                        var a=points[j];var b=points[i];
                        double dx=b.x-a.x,dz=b.z-a.z;
                        int segments=Math.Max(1,(int)Math.Ceiling(Math.Sqrt(dx*dx+dz*dz)/6));
                        for(int s=0;s<segments;s++)
                            industryOutline.Add(new MapPoint(a.x+dx*s/segments,a.z+dz*s/segments));
                    }
                }
                nextIndustryPreview=Time.unscaledTime+(rural?.14f:.065f);
            }
            if(industryOutline.Count==0)
            {
                DrawFootprint(point,rural?8:kind==IndustryKind.Factory?15:kind==IndustryKind.OneWorldTradeCenter?42:30,new Color(1,.36f,.24f));
                return;
            }
            ring.enabled=true;
            ring.positionCount=industryOutline.Count;
            ring.startWidth=ring.endWidth=Mathf.Clamp(range*.002f,.5f,5);
            ring.startColor=ring.endColor=Mint;
            for(int i=0;i<industryOutline.Count;i++)
            {
                var p=industryOutline[i];
                ring.SetPosition(i,p.RelativeTo(origin,map.Height(p)+Mathf.Max(.65f,range*.00025f)));
            }
        }

        void TownPlacementStatus(string message,int id)
        {
            townPending=false;
            Notify(message);
            if(cityTool!=CityTool.Place||id==0||!map.Towns.Towns.TryGetValue(id,out var town))return;
            cityTool=CityTool.Directory;
            SelectTown(id);
            SetFocus(town.Center.X,town.Center.Z);
            range=Mathf.Min(range,260);
        }

        void ResetTownSelection()
        {
            EndAnnexationReview();
            // A guest can receive a complete snapshot within a single frame of a drag.
            if(guestSculpting)sculpting=false;
            selectedTown=0;
            townPending=false;
            nextIndustryPreview=0;
            RecountPopulation();
        }

        void DrawFootprint(MapPoint center)=>DrawFootprint(center,radius,picking?Paper:Accent);

        void DrawFootprint(MapPoint center,float radius,Color color)
        {
            ring.enabled=true;
            ring.positionCount=80;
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
            if(!surveyOpen&&!Measuring)CollapseTools();
            FrameRegion();
            Notify("Full region");
        }

        void FrameRegion()
        {
            focus=new MapPoint(map.ExtentMetres*.5,map.ExtentMetres*.5);
            framingRegion=true;heading=0;pitch=90;
        }

        void ReturnToCoast()
        {
            var start=map.StartingPoint;
            FinishStroke();ResetRoadPlacement();SetFocus(start.X,start.Z);range=5400;heading=-8;pitch=54;
            Notify(map.World?.Recipe.TypeName??"Cedar Coast");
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
            buttonTexture=Solid(Line);
            highlightTexture=Solid(Accent);
            panel=new GUIStyle(GUI.skin.box){normal={background=panelTexture}};
            title=Skin(24,Color.white,true);
            body=Skin(13,Paper);
            caption=Skin(12,Muted,true);
            action=new GUIStyle(GUI.skin.button){fontSize=13,fontStyle=FontStyle.Bold,
                normal={background=buttonTexture,textColor=Color.white},
                hover={background=highlightTexture,textColor=Ink},
                active={background=highlightTexture,textColor=Ink}};
            activeAction=new GUIStyle(action){normal={background=highlightTexture,textColor=Ink}};
            countyTag=AreaTag(14,FontStyle.Bold,Warm,action);
            cityTag=AreaTag(12,FontStyle.Normal,Paper,action);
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
            if(WorldSetupOpen)
            {
                uiScale=InterfaceScale();
                var before=GUI.matrix;
                GUI.matrix=Matrix4x4.Scale(new Vector3(uiScale,uiScale,1))*before;
                DrawWorldSetup();
                GUI.matrix=before;
                return;
            }
            if(saveMenu!=SaveMenu.Closed)
            {
                if(tiles==null)DrawTitleBackground();
                DrawSaveMenu();
                return;
            }
            if(tiles==null)
            {
                DrawTitleScreen();
                return;
            }
            Layout();
            DrawRegionalOverlays();
            if(!labOpen)
            {
                boundaries.Prepare(cameraView,focus,origin,range,Screen.width,Screen.height);
                boundaries.Draw(Screen.width,Screen.height,range,cityPhases.enabled);
            }
            Matrix4x4 previous=GUI.matrix;
            GUI.matrix=Matrix4x4.Scale(new Vector3(uiScale,uiScale,1))*previous;
            DrawHud();
            GUI.matrix=previous;
        }

        void DrawHud()
        {
            bool previousEnabled=GUI.enabled;
            if(debugOptions)GUI.enabled=false;
            if(labOpen)
            {
                DrawBlockLab();
                GUI.enabled=previousEnabled;
                if(debugOptions)DrawDebugOptions();
                return;
            }
            if(surveyOpen&&surveyPin.HasValue)DrawSurveyPin(surveyPin.Value);
            if(activeTab==4&&inspector.height>0&&pinnedFarm!=null&&(pinnedField!=null||range>=2500))
                DrawSurveyPin(pinnedField?.Center??pinnedFarm.Home);
            if(!DrawingExpansion)DrawBoundaryLabels();
            if(Measuring&&measureStart.HasValue)DrawMeasureReadout();
            if(ReviewingAnnexation)DrawAnnexNumbers();
            DrawDashboard();
            DrawTools();
            DrawNavigation();
            DrawSimulationSpeed();
            DrawUtilities();
            if(surveyOpen)DrawLandSurvey();
            else if(governmentOpen)DrawGovernment();
            else if(ShowBlockDetails)DrawBlockDetails();
            else DrawAreaPanel();
            DrawRoadMeasurements();
            DrawHudStatus();
            if(streetPlanOverlay)DrawStreetInspection();
            if(growthMask!=0)DrawGrowthInspection();
            editingHeightText = editing && brushMode==BrushMode.Flatten && GUI.GetNameOfFocusedControl()=="height";
            string focused=GUI.GetNameOfFocusedControl();
            uiTextFocused=multiplayerOpen&&(focused=="join-address"||focused=="session-port")||
                focused=="government-search"&&governmentOpen||
                focused=="county-search"&&seatDirectory&&inspector.height>0&&activeTab==3;
            GUI.enabled=previousEnabled;
            if(debugOptions)DrawDebugOptions();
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
            Ray ray=Measuring?MeasureRay(mouse):cameraView.ScreenPointToRay(mouse);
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

        static float MapSurface(TerrainMap map,MapPoint p)
        {
            float h=map.Height(p);
            if(map.IsProcedural&&map.WaterAt(p.X,p.Z,out float level)!=0)h=Math.Max(h,level);
            return Math.Max(WaterFlow.SeaLevel,h);
        }

        public static bool TryHoverPoint(TerrainMap map,MapPoint origin,Ray ray,float distance,out MapPoint hit)
        {
            hit=default;
            var start=ray.origin;
            var direction=ray.direction;
            double x=origin.X+start.x,z=origin.Z+start.z;
            double first=0,last=distance;
            if(!Clip(x,direction.x,0,map.ExtentMetres)||!Clip(z,direction.z,0,map.ExtentMetres)||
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

            MapPoint Point(double t)=>new(Math.Clamp(x+direction.x*t,0,map.ExtentMetres),
                Math.Clamp(z+direction.z*t,0,map.ExtentMetres));

            bool InSurface(double t)
            {
                var p=Point(t);
                return start.y+direction.y*t<=MapSurface(map,p)+.005;
            }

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

        void DrawTitleBackground()
        {
            var fullScreen=new Rect(0,0,Screen.width,Screen.height);
            GUI.DrawTexture(fullScreen,titleArtwork?titleArtwork:panelTexture,ScaleMode.ScaleAndCrop);
            GUI.DrawTexture(fullScreen,titleShade);
        }

        void DrawTitleScreen()
        {
            DrawTitleBackground();
            float width=Screen.width,height=Screen.height;
            float left=Mathf.Clamp(width*.067f,20,125);
            float scale=Mathf.Clamp(Mathf.Min(width/1250f,height/700f),.45f,1.6f);
            float top=Mathf.Max(12,height-173*scale);
            string label="PROJECT COUNTY";
            int previousSize=title.fontSize;
            title.fontSize=Mathf.RoundToInt(65*scale);
            float logoWidth=brandLogo?76*scale:0;
            if(brandLogo)GUI.DrawTexture(new Rect(left-4,top+7*scale,69*scale,69*scale),brandLogo,ScaleMode.ScaleToFit);
            GUI.Label(new Rect(left+logoWidth-4,top,width-left-logoWidth,87*scale),label,title);
            title.fontSize=previousSize;
            if(qualityMenu)
            {
                float button=750f/(QualityNames.Length+1);
                for(int i=0;i<QualityNames.Length;i++)
                    if(GUI.Button(new Rect(left+i*button*scale,top+91*scale,(button-5)*scale,43*scale),
                        QualityNames[i],i==QualitySettings.GetQualityLevel()?activeAction:action))
                    {
                        ChooseQuality(i);
                        qualityMenu=false;
                    }
                if(GUI.Button(new Rect(left+QualityNames.Length*button*scale,top+91*scale,(button-5)*scale,43*scale),
                    "Back",action))qualityMenu=false;
                return;
            }
            if(GUI.Button(new Rect(left,top+91*scale,180*scale,43*scale),"New world",activeAction))
                OpenWorldSetup();
            if(GUI.Button(new Rect(left+190*scale,top+91*scale,180*scale,43*scale),"Cedar Coast",action))
                openWorkshop=true;
            if(GUI.Button(new Rect(left+380*scale,top+91*scale,180*scale,43*scale),"Load game",action))
                OpenSaveMenu(SaveMenu.Load);
            if(GUI.Button(new Rect(left+570*scale,top+91*scale,180*scale,43*scale),
                "Graphics  ·  "+QualityNames[QualitySettings.GetQualityLevel()],action))qualityMenu=true;
        }

        void DrawBoundaryLabels()
        {
            boundaries.PlaceLabels(cameraView,focus,origin,range,uiScale,
                new Rect(0,0,Screen.width/uiScale,Screen.height/uiScale),boundaryReservations,
                AreaTagWidth,state=>TextWidth(state.Name,16,true)+24);
            foreach(var (state,box) in boundaries.StateLabels)
            {
                Fill(box,StateInk);
                if(!Measuring&&Hit(box,"Show state areas"))
                {
                    if(governmentOpen)BrowseGovernment(state,null,false,false);
                    else OpenStateOverview(state);
                }
                Fill(new Rect(box.x,box.yMax-2,box.width,2),StateLine);
                Text(box,state.Name,16,StateLine,TextAnchor.MiddleCenter,true);
            }
            foreach(var label in boundaries.Labels)
            {
                if(Measuring)GUI.Label(label.Box,AreaTagText(label.Area),AreaStyle(label.Area));
                else if(GUI.Button(label.Box,AreaTagText(label.Area),AreaStyle(label.Area)))
                {
                    if(governmentOpen)BrowseGovernment(null,label.Area,false,false);
                    else SelectArea(label.Area.Id);
                }
            }
        }

        float AreaTagWidth(JurisdictionMap.Area area)
        {
            measuredText.text=AreaTagText(area);
            return AreaStyle(area).CalcSize(measuredText).x;
        }

        GUIStyle AreaStyle(JurisdictionMap.Area area)
        {
            bool selected=boundaries.Selected==area;
            if(area.IsCity)return selected?activeCityTag:cityTag;
            return selected?activeCountyTag:countyTag;
        }

        void SelectArea(string id)
        {
            CloseGovernment();
            EndAnnexationReview();
            if(id!=null){selectedBlockPoint=null;surveyOpen=false;ClearFarmPin();}
            var town=map.Towns.InArea(id);
            if(town!=null)
            {
                SelectTown(town.Id);
                return;
            }
            FinishStroke();
            selectedTown=0;
            if(id!=null)
            {
                if(map.World?.States!=null&&map.Jurisdictions.Find(id)?.IsCity==true)boundaries.SettlementLines=true;
                else boundaries.Visible=true;
            }
            boundaries.Select(id);
            areaScroll=Vector2.zero;
        }

        void SelectTown(int id)
        {
            CloseGovernment();
            ClearFarmPin();
            EndAnnexationReview();
            areaScroll=Vector2.zero;
            FinishStroke();
            surveyOpen=false;
            if(map.Towns.Towns.TryGetValue(id,out var town))
            {
                if(map.World?.States!=null)boundaries.SettlementLines=true;
                else boundaries.Visible=true;
                boundaries.Select(town.Limits.Id);
            }
            else boundaries.Select(null);
            selectedTown=id;
        }

        bool DetailHeader(string kind,string name)
        {
            Frame(areaPanel);
            var r=areaPanel;
            Text(new Rect(r.x+12,r.y,r.width-45,30),kind,12,Accent,bold:true);
            Text(new Rect(r.x+12,r.y+28,r.width-24,27),name,19,Paper,bold:true);
            Fill(new Rect(r.x+1,r.y+59,r.width-2,1),Line);
            return IconButton(new Rect(r.xMax-31,r.y+2,28,28),"close","Close details");
        }

        void DrawAreaPanel()
        {
            if(!ReviewingAnnexation&&!DrawingExpansion&&boundaries.Selected is { } selection)
            {
                var link=new Rect(areaPanel.x,areaPanel.yMax+4,areaPanel.width,32);
                Frame(link);
                if(Segment(link,"Government & population",icon:"people",tip:"Explore jurisdictions and residents"))
                {OpenGovernment(area:selection);return;}
            }
            if(map.Towns.Towns.TryGetValue(selectedTown,out var town))
            {
                DrawTownPanel(town);
                return;
            }
            var area=boundaries.Selected;
            if(area==null)return;
            if(HasSeatDirectory)
            {
                if(!area.IsCity){DrawSurveyCounty(area);return;}
                if(!string.IsNullOrEmpty(area.CountyId)){DrawSurveySite(area);return;}
            }
            if(DetailHeader(area.IsCity?"CITY":"COUNTY",area.Name)){SelectArea(null);return;}
            if(!area.IsCity)CountyPopulation(area);
            float x=areaPanel.x+12,y=areaPanel.y,w=areaPanel.width-24;
            Text(new Rect(x,y+61,w,28),"Area",13,Paper);
            Text(new Rect(x,y+61,w,28),$"{area.SquareMiles:N1} sq mi",13,Muted,TextAnchor.MiddleRight);
            var related=map.Jurisdictions.RelatedAreas(area);
            Text(new Rect(x,y+89,w,23),area.IsCity?"COUNTIES":"CITIES",12,Accent,bold:true);
            if(related.Count==0)
            {
                Text(new Rect(x,y+114,w,26),area.IsCity?"Outside county areas":"Unincorporated land",13,Muted);
                return;
            }
            var list=new Rect(x,y+112,w,105);
            float contentW=w-(related.Count*26>list.height?17:0);
            int requested=DirectoryClick(new Rect(x,list.y,contentW,list.height),areaScroll.y,related.Count,26,"Open details");
            areaScroll=GUI.BeginScrollView(list,areaScroll,new Rect(0,0,contentW,related.Count*26));
            string next=null;
            for(int i=0;i<related.Count;i++)
            {
                var row=new Rect(0,i*26,contentW,26);
                if(i==requested)next=related[i].Id;
                Text(row,related[i].Name,13,Paper);
                Glyph(new Rect(contentW-18,row.y+6,14,14),"arrowDown",Muted);
            }
            GUI.EndScrollView();
            if(next!=null)SelectArea(next);
        }

        static readonly string[] HousingLabels={"Houses","Duplexes","Apartments","Towers"};
        readonly int[] displayedHousing=new int[4];
        void DrawTownPanel(TownSimulation.Town town)
        {
            if(DrawingExpansion){DrawExpansionPanel(town);return;}
            if(ReviewingAnnexation){DrawAnnexationReview(town);return;}
            string stage=town.Stage.ToUpperInvariant();
            var site=town.Limits;
            bool surveyed=HasSeatDirectory&&!string.IsNullOrEmpty(site.CountyId);
            string kind=town.Automatic?stage+"  ·  LOCAL DEMAND":stage;
            if(surveyed&&site.IsCountySeat)kind="COUNTY SEAT  ·  "+stage;
            if(DetailHeader(kind,town.Name)){SelectTown(0);return;}
            float x=areaPanel.x+12,y=areaPanel.y+61,w=areaPanel.width-24;
            if(surveyed)
            {
                SurveyFacts(site,x,y,w);
                y+=52;
            }
            if(Event.current.type==EventType.Repaint)
            {
                Array.Clear(displayedHousing,0,displayedHousing.Length);
                foreach(var home in town.Homes)displayedHousing[(int)home.type]++;
                displayedHousing[(int)HousingType.House]+=town.RuralHouseholds;
                for(int i=0;i<4;i++)
                {
                    var row=new Rect(x,y+21*i,w,21);
                    Text(row,HousingLabels[i],13,Paper);
                    Text(row,displayedHousing[i].ToString("N0"),13,Muted,TextAnchor.MiddleRight);
                }
            }
            string actionLabel=town.LastDecision.action??"Growing within city limits";
            string why=town.LastDecision.reason??"";
            if(!town.Automatic&&town.plans.Length>0)
            {
                int projects=0;
                foreach(var plan in town.plans)if(plan.leg==0)projects++;
                actionLabel+=projects==1?"  ·  1 street project":$"  ·  {projects} street projects";
            }
            if(town.EconomicGrowth)
            {
                int target=town.HouseholdTarget;
                actionLabel=$"Households  {town.HouseholdCount:N0}  ·  Target  {target:N0}";
                why=target==0?"Restore road access or add nearby jobs.":
                    town.HouseholdCount>=target?"Add nearby jobs to attract more homes.":
                    town.Stalled&&town.PlannedStreets.Count>0?"Check Overlays → Roads → City street plans.":
                    town.Stalled?"Check for dry land with access to jobs.":
                    Clock.Speed==0?"Resume to let more households move in.":"Nearby jobs are attracting households.";
            }
            Text(new Rect(x,y+87,w,20),actionLabel,13,Accent);
            var reason=new Rect(x,y+106,w,20);
            Text(reason,why,12,Muted);
            GUI.Label(reason,new GUIContent("",why),GUIStyle.none);
            DrawMunicipality(town,x,y+130,w);
        }

        void DrawMultiplayer()
        {
            if(!multiplayerOpen)return;
            Frame(networkPanel);
            float x=networkPanel.x+10,y=networkPanel.y+8;
            Text(new Rect(x,y,255,22),"MULTIPLAYER",13,Accent,bold:true);
            if(IconButton(new Rect(x+272,y-3,28,28),"close","Close multiplayer")){CloseMenus();return;}
            string networkState=session.IsHost?session.Status+" · "+session.Players+" player(s)":session.Status;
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
            Text(new Rect(x,y+110,296,21),networkState,13,Paper);
            Text(new Rect(x,y+131,296,18),networkNotice.Length>0?networkNotice:"Direct connection · trusted LAN or VPN",12,Muted);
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
            const float width=216,height=83;
            float x=cursor.x+18,y=cursor.y+18;
            if(x+width>Screen.width/uiScale-8)x=cursor.x-width-12;
            if(y+height>roadFormation.y-36)y=cursor.y-height-12;
            var box=new Rect(Mathf.Max(4,x),Mathf.Max(TopHeight+4,y),width,height);
            Frame(box);
            Text(new Rect(box.x+9,box.y+4,width-18,20),$"{path.Road.structure}   ·   {path.Length:N0} m",13,Accent,bold:true);
            Text(new Rect(box.x+9,box.y+24,width-18,19),$"Grade  {path.GradePercent:F1}%     Turn  {path.CurveAngle:F0}°",13,Paper);
            Text(new Rect(box.x+9,box.y+43,width-18,17),$"Recommended grade ≤ {path.Profile.RecommendedGrade:0}%",12,Muted);
            Text(new Rect(box.x+9,box.y+60,width-18,17),$"Recommended turn ≤ {path.Profile.RecommendedTurn:0}°",12,Muted);
        }

        void DrawRegionalOverlays()
        {
            if(Event.current.type!=EventType.Repaint||(!labOpen&&!roadOverlay&&!structureOverlay&&!streetPlanOverlay&&!farmOverlay&&planningMask==0&&growthMask==0&&!ReviewingAnnexation&&!DrawingExpansion&&!measureStart.HasValue))return;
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
            if(labOpen)
            {
                try{DrawPlanning();}
                finally{GL.PopMatrix();}
                return;
            }
            if(growthMask!=0)
            {
                GeometryUtility.CalculateFrustumPlanes(cameraView,overlayFrustum);
                DrawPlanning(growth:true);
            }
            if(planningMask!=0)DrawPlanning();
            if(roadOverlay||structureOverlay||streetPlanOverlay)
            {
                GeometryUtility.CalculateFrustumPlanes(cameraView,overlayFrustum);
                GL.Begin(GL.QUADS);
                if(streetPlanOverlay)PrepareStreetPlans();
                foreach(var road in map.Roads.Roads.Values)
                {
                    if(!streetPlanOverlay&&!roadOverlay&&!road.Structured)continue;
                    var area=road.Area;
                    double spacing=TerrainMap.Spacing;
                    var center=new MapPoint((area.MinX+area.MaxX)*spacing*.5,(area.MinZ+area.MaxZ)*spacing*.5);
                    const float minHeight=TerrainMap.MinHeight,maxHeight=TerrainMap.MaxHeight;
                    var bounds=new Bounds(center.RelativeTo(origin,(minHeight+maxHeight)*.5f),
                        new Vector3((float)((area.MaxX-area.MinX)*spacing),maxHeight-minHeight,
                            (float)((area.MaxZ-area.MinZ)*spacing)));
                    if(!GeometryUtility.TestPlanesAABB(overlayFrustum,bounds))continue;
                    bool highlighted=structureOverlay&&road.Structured;
                    Color color=highlighted?(road.Road.structure==RoadStructure.Tunnel?BoreTint:DeckTint):(Color)RoadColor(road.Road.type);
                    float halfWidth=highlighted?2:road.Road.type is RoadType.RegionalHighway or
                        RoadType.DividedHighway or RoadType.Interstate?1.6f:1;
                    var stations=road.Stations;
                    int step=range>=10000&&!road.Road.curved?stations.Length-1:
                        Math.Clamp((int)(range*.002f*stations.Length/road.Length),1,40);
                    if(road.Road.generated&&road.Road.cubic)step=Math.Min(step,Math.Max(1,(stations.Length-1)/10));
                    var previous=Project(stations[0].Point,stations[0].Height);
                    for(int i=Math.Min(step,stations.Length-1);;i=Math.Min(i+step,stations.Length-1))
                    {
                        var next=Project(stations[i].Point,stations[i].Height);
                        if(previous.z>cameraView.nearClipPlane&&next.z>cameraView.nearClipPlane&&
                            Mathf.Max(previous.x,next.x)>=-2&&Mathf.Min(previous.x,next.x)<=Screen.width+2&&
                            Mathf.Max(previous.y,next.y)>=-2&&Mathf.Min(previous.y,next.y)<=Screen.height+2)
                        {
                            if(streetPlanOverlay)
                            {
                                // Keep the road class and structure overlays visible inside the white casing.
                                bool classified=roadOverlay||highlighted;
                                if(road.Road.stagedArterial)
                                    Stroke(previous,next,ReservedStreet,Mathf.Max(6*uiScale,2*halfWidth+5*uiScale));
                                Stroke(previous,next,Color.white,classified?2*halfWidth+2*uiScale:2.5f*uiScale);
                                if(road.Road.stagedArterial)
                                    InspectStreet(previous,next,RoadType.Arterial,null,"Two lanes open. Land held for widening.",road.LandHalfWidth*2);
                                else InspectStreet(previous,next,road.Road.type);
                            }
                            if(roadOverlay||highlighted)Stroke(previous,next,color,2*halfWidth);
                        }
                        if(i==stations.Length-1)break;
                        previous=next;
                    }
                }
                if(streetPlanOverlay)DrawStreetPlans();
                GL.End();
            }
            if(farmOverlay&&range>=2500&&(pitch>=54||range>EditDistance))
            {
                GL.Begin(GL.TRIANGLES);
                GL.Color(new Color(.52f,1f,.79f,1f));
                foreach(var farm in map.Farms.Farms.Values)
                {
                    var at=Project(farm.Home,map.NaturalHeight(farm.Home.X,farm.Home.Z));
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
            if(ReviewingAnnexation||DrawingExpansion)DrawPlanning(annexation:true);
            if(measureStart.HasValue)DrawMeasurement();
            GL.PopMatrix();

            Vector3 Project(MapPoint point,float height)=>cameraView.WorldToScreenPoint(point.RelativeTo(origin,height));
            static void Vertex(Vector3 p)=>GL.Vertex3(p.x,p.y,0);
        }

        void DrawTownInspector(float x,float y,float w)
        {
            if(IconButton(new Rect(x+w-22,y-4,26,26),"close","Close directory")){CollapseTools();return;}
            if(HasSeatDirectory&&cityTool==CityTool.Directory)
            {
                if(DrawDirectoryTabs(x,y,w))return;
            }
            else Text(new Rect(x,y,w-26,21),"CITY DIRECTORY",13,Accent,bold:true);
            if(Event.current.type==EventType.Repaint)
            {
                var local=map.Towns.EconomyAt(hoverOnMap?hoveredPoint:focus);
                Text(new Rect(x,y+25,w-69,22),"Economic desirability",14,Paper);
                Text(new Rect(x+w-69,y+25,69,22),$"{local.Score} / 100",14,Mint,TextAnchor.MiddleRight,true);
                Fill(new Rect(x,y+51,w,5),Line);
                Fill(new Rect(x,y+51,w*local.Score/100f,5),Mint);
                Source(0,"Farms",local.Farms);
                Source(1,"Processors",local.Factories+local.Plazas);
                Source(2,"Groceries",local.Groceries);
                Text(new Rect(x,y+104,w,22),"Supported homes",13,Paper);
                string units=local.Households==1?"1 household":$"{local.Households:N0} households";
                Text(new Rect(x,y+104,w,22),units,13,Paper,TextAnchor.MiddleRight);
                var economicRow=new Rect(x,y+128,w,18);
                Text(economicRow,$"Jobs {local.Jobs:N0}  |  Sales ${local.MonthlySales:N0}/mo",12,Muted);
                GUI.Label(economicRow,new GUIContent("",$"Monthly wages: ${local.MonthlyPayroll:N0}\nFood purchased locally: {local.LocalGoods:N0} units\nFood imported: {local.ImportedGoods:N0} units\nFood exported: {local.ExportedGoods:N0} units"),GUIStyle.none);
                Fill(new Rect(x,y+148,w,1),Line);

                void Source(int index,string label,int value)
                {
                    float left=x+index*w/3;
                    if(index!=0)Fill(new Rect(left,y+65,1,32),Line);
                    Text(new Rect(left,y+60,w/3,24),value.ToString("N0"),15,Paper,TextAnchor.MiddleCenter,true);
                    Text(new Rect(left,y+82,w/3,20),label,13,Muted,TextAnchor.MiddleCenter);
                }
            }
            int count=map.Towns.Towns.Count;
            if(count==0)
            {
                Glyph(new Rect(x+w/2-15,y+158,30,30),"cities",Muted);
                Text(new Rect(x,y+197,w,24),HasSeatDirectory?"No developed settlements yet":"No settlements yet",15,Paper,TextAnchor.MiddleCenter,true);
                Text(new Rect(x,y+223,w,22),"Factories can start settlements",13,Muted,TextAnchor.MiddleCenter);
                if(TownGrowthRules.Current is { } rules)
                    Text(new Rect(x,y+245,w,22),$"at least {rules.tuning.version_one.economy.farm.reach_m} m from farmhouses.",13,Muted,TextAnchor.MiddleCenter);
                if(Clock.Speed==0)Text(new Rect(x,y+267,w,22),"Resume the simulation to start growth.",13,Warm,TextAnchor.MiddleCenter);
                return;
            }
            var list=new Rect(x,y+174,w,130);
            float listWidth=w-(count*28>list.height?17:0);
            Text(new Rect(x,y+150,listWidth,24),"Settlement",12,Muted);
            Text(new Rect(x,y+150,listWidth-78,24),"Stage",12,Muted,TextAnchor.MiddleRight);
            Text(new Rect(x,y+150,listWidth,24),"Residents",12,Muted,TextAnchor.MiddleRight);
            int requested=DirectoryClick(new Rect(x,list.y,listWidth,list.height),townListScroll.y,count,28,"View city and annexation details");
            townListScroll=GUI.BeginScrollView(list,townListScroll,new Rect(0,0,listWidth,count*28));
            TownSimulation.Town next=null;
            int i=0;
            foreach(var town in map.Towns.Towns.Values)
            {
                var r=new Rect(0,28*i++,listWidth,28);
                if(r.yMax<townListScroll.y||r.y>=townListScroll.y+list.height)continue;
                Fill(new Rect(0,r.y,listWidth,1),Line);
                if(i-1==requested)next=town;
                if(town.Proposal is {Length:>0}&&session.CanManageCity(town))
                    Text(new Rect(1,r.y,14,28),"!",16,town.Deferred?Muted:Accent,TextAnchor.MiddleCenter,true);
                else Glyph(new Rect(1,r.y+7,14,14),"pin",Accent);
                Text(new Rect(20,r.y,listWidth-170,28),town.Name,13,Paper);
                Text(new Rect(0,r.y,listWidth-78,28),town.Stage,13,Muted,TextAnchor.MiddleRight);
                Text(r,town.Residents.ToString("N0"),13,Paper,TextAnchor.MiddleRight);
            }
            GUI.EndScrollView();
            if(next==null)return;
            cityTool=CityTool.Directory;
            SelectTown(next.Id);
            SetFocus(next.Center.X,next.Center.Z);
            range=Mathf.Min(range,260);
        }

        void ShowWake()
        {
            FinishStroke();
            if(map.IsProcedural){Notify("The boat wake demo is available on Cedar Coast.");return;}
            double z=TerrainMap.Start.Z-300;
            var point=new MapPoint(TerrainMap.ShoreX(z)-690,z);
            SetFocus(point.X,point.Z);range=720;pitch=42;heading=0;
            waterView.StartVessel(point);
            Notify("Boat wake test · Cedar Coast");
        }

        void OnDestroy()
        {
            if(labOpen)CloseBlockLab();
            SetWaterOverlays(false);
            CancelBlockDisplay();
            ClearUtilizationMeshes();
            Destroy(utilizationMaterial);
            if(interfaceFont)Destroy(interfaceFont);
            DisposeWorldSetup();
            debugHistory?.Dispose();
            tiles?.Dispose();
            boundaries?.Dispose();
            if(map!=null)
            {
                map.Roads.Reset-=ResetRoadPlacement;
                map.Roads.Reset-=InvalidateOverviewRoads;
                map.Roads.Changed-=InvalidateOverviewRoad;
                map.Changed-=InvalidateAreaHover;
                map.WorldChanged-=RefreshRegion;
                map.Towns.Reset-=ResetTownSelection;
                map.Towns.Changed-=RefreshTownPopulation;
                map.Towns.MunicipalityChanged-=NotifyAnnexation;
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
