using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        WorkshopDebugHistory debugHistory;
        bool debugOptions,debugRequested,debugIncludeMap,focusDebugNote;
        GUIStyle debugText;
        string debugNote="";

        [Serializable]
        sealed class DebugReport
        {
            public int schemaVersion=BuildCaptureArchive.DebugSchemaVersion;
            public CaptureBuild build;
            public string capturedAt,mapId,tool,unityVersion;
            public double focusX,focusZ,cameraX,cameraZ,simulatedSeconds;
            public int frame,simulationSpeed,width,height;
            public float cameraY,heading,pitch,range,verticalFov,nearClip,farClip,brushRadius,brushStrength;
            public bool contours,includeMap;
            public string diagnosticError,mapSaveError;
            public GraphicsInfo graphics;
            public TerrainSession.DebugSnapshot session;
            public WorkshopRenderDiagnostics.State render;
            public TownGrowthDecision[] cityGrowth;
            public double cityReviewSpeed;
            public CityQueue[] cityQueues;
        }

        [Serializable]
        sealed class CityQueue
        {
            public int townId,homes,preparedSites,rejectedSites,approvedLots,pressure,municipalRevision;
            public bool awaitingDevelopment,blocksCurrent;
            public PlannedStreet[] streetPlan;
            public TownSimulation.StreetReview[] recentReviews;
            public double overdueSimulationSeconds;
            public bool planning,waitingOnWorker;
        }

        CityQueue[] CityQueues()
        {
            var queues=new List<CityQueue>();
            foreach(var town in map.Towns.Towns.Values)
            {
                int ready=0,approved=0;
                foreach(var fit in town.Frontage.Ready.Values)if(fit.Home.parcel!=null)ready++;
                if(map.Towns.CurrentBlocks)
                    foreach(var block in map.Towns.Blocks)
                        if(block.Ready)foreach(var lot in block.Lots)
                            if(town.Limits.Contains(lot.home.Point))approved++;
                queues.Add(new CityQueue{townId=town.Id,homes=town.Homes.Count,preparedSites=ready,
                    rejectedSites=town.Frontage.Ready.Count-ready,approvedLots=approved,blocksCurrent=map.Towns.CurrentBlocks,
                    streetPlan=town.plans,recentReviews=town.Recent.ToArray(),pressure=town.policy.pressure,
                    municipalRevision=town.MunicipalRevision,awaitingDevelopment=town.policy.awaitingDevelopment,
                    overdueSimulationSeconds=Math.Max(0,Clock.Seconds-town.Due),planning=town.Review!=null,
                    waitingOnWorker=town.Review?.Waiting is {IsCompleted:false}});
            }
            return queues.ToArray();
        }

        [Serializable]
        sealed class GraphicsInfo
        {
            public string os=SystemInfo.operatingSystem;
            public string cpu=SystemInfo.processorType;
            public string gpu=SystemInfo.graphicsDeviceName;
            public string graphicsApi=SystemInfo.graphicsDeviceVersion;
            public int logicalCores=SystemInfo.processorCount;
            public int ramMb=SystemInfo.systemMemorySize;
            public int graphicsMemoryMb=SystemInfo.graphicsMemorySize;
            public int qualityLevel=QualitySettings.GetQualityLevel();
            public int antiAliasing=QualitySettings.antiAliasing;
            public int vsync=QualitySettings.vSyncCount;
            public float resolutionScaleX=ScalableBufferManager.widthScaleFactor;
            public float resolutionScaleY=ScalableBufferManager.heightScaleFactor;
            public bool frameTimingAvailable=FrameTimingManager.IsFeatureEnabled();
        }

        void ReadCaptureHotkeys()
        {
            if(debugOptions)
            {
                if(Input.GetKeyDown(KeyCode.Escape))
                {
                    debugOptions=false;
                    focusDebugNote=false;
                }
                return;
            }
            if(capture.Busy)return;
            if(debugRequested)
            {
                debugRequested=false;
                StartDebugCapture(debugNote,debugIncludeMap);
                return;
            }
            if(Input.GetKeyDown(KeyCode.F9))
            {
                if(Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift))
                    OpenDebugOptions();
                else StartDebugCapture("",false);
            }
            else if(Input.GetKeyDown(KeyCode.F10))TakeSplitCapture();
        }

        void RequestReport()
        {
            debugNote="";debugIncludeMap=false;debugRequested=true;
        }

        void OpenDebugOptions()
        {
            FinishStroke();
            debugOptions=focusDebugNote=true;
            debugNote="";
            debugIncludeMap=false;
        }

        void TakeSplitCapture()=>StartCoroutine(capture.TakeSplit(cameraView,
            clean=>{tiles.Contours=!labOpen&&!clean&&contours;SetWaterOverlays(!labOpen&&!clean);},Notify));

        void DrawDebugOptions()
        {
            float w=Screen.width/uiScale,h=Screen.height/uiScale;
            Fill(new Rect(0,0,w,h),new Color(0,0,0,.43f));
            var box=new Rect((w-456)*.5f,(h-310)*.5f,456,310);
            Frame(box);
            float x=box.x+18,y=box.y;
            Text(new Rect(x,y,315,44),"DEBUG REPORT",15,Accent,bold:true);
            if(IconButton(new Rect(x+392,y+7,30,30),"close","Close report")){CloseDebugOptions();return;}
            Fill(new Rect(x,y+44,420,1),Line);
            Text(new Rect(x,y+52,420,26),"What happened?   (optional)",14,Paper);
            var input=new Rect(x,y+84,420,95);
            Fill(input,Well);Outline(input,Border);
            debugText??=new GUIStyle(GUIStyle.none){font=interfaceFont,fontSize=14,alignment=TextAnchor.UpperLeft,
                padding=new RectOffset(9,9,8,8),wordWrap=true,clipping=TextClipping.Clip,normal={textColor=Paper},focused={textColor=Paper}};
            GUI.SetNextControlName("debug-note");
            debugNote=GUI.TextArea(input,debugNote,600,debugText);
            if(focusDebugNote)
            {
                GUI.FocusControl("debug-note");
                focusDebugNote=false;
            }
            if(Hit(new Rect(x,y+187,420,30)))debugIncludeMap=!debugIncludeMap;
            Switch(new Rect(x,y+194,16,16),debugIncludeMap);
            Text(new Rect(x+25,y+187,390,30),"Include current map snapshot",14,Paper);
            Text(new Rect(x,y+221,420,22),labOpen?"The local ZIP includes the Block Lab JSON and screenshot.":
                "The report stays on this computer.",13,Muted);
            if(LabButton(new Rect(x+174,y+259,101,33),"Cancel"))CloseDebugOptions();
            if(LabButton(new Rect(x+284,y+259,136,33),"Save report",true))
            {
                debugRequested=true;
                CloseDebugOptions();
            }
        }

        void CloseDebugOptions()
        {
            debugOptions=false;
            GUI.FocusControl(null);
        }

        void StartDebugCapture(string noteText,bool includeMap)
        {
            string tool=CaptureTool();
            string warning=roadTool&&roadPreviewVisible?roadPreview.Error??roadPreview.Warning:null;
            string[] privateValues={address,Application.persistentDataPath,Application.dataPath,
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)};
            var connection=multiplayerOpen?Pixels(networkPanel):default;
            // Repaint may resize the notice after this capture starts.
            var notification=Time.unscaledTime<noticeUntil&&DebugReportPrivacy.Redact(notice,privateValues)!=notice?
                Pixels(new Rect((banner.width-MaxStatusWidth)*.5f,statusRect.y,MaxStatusWidth,statusRect.height)):default;
            StartCoroutine(capture.TakeDebug(tool,focus,range,Clock.Speed,connection,notification,
                (width,height)=>CollectDebugReport(width,height,tool,warning,noteText,includeMap,privateValues),Notify));

            Rect Pixels(Rect box)=>new(box.x*uiScale,box.y*uiScale,box.width*uiScale,box.height*uiScale);
        }

        string BlockReport()
        {
            const string header="block,acres,survey,planned,built,geometryIssues,missingAccess,phaseExceptions,simulationSeconds,reason,invalidShapes,roadOverlaps,propertyOverlaps"+
                ",minX,minZ,maxX,maxZ,boundaryRoadIds,grossAcres,netAcres,usedAcres,reservedAcres,accessibleAcres,isolatedAcres,isolatedParts,checkedLots,coverage";
            var text=new StringBuilder(header).AppendLine();
            if(!map.Towns.CurrentBlocks)
                return text.Append(",,pending").Append(',',header.Split(',').Length-3).AppendLine("pending-network").ToString();

            // A capture can inspect completed surveys even with all overlays
            // off. Never advance the planner or publish partial display data.
            // Favor the camera's neighborhood if the detail budget runs out.
            var blocks=new List<TownSimulation.Block>(map.Towns.Blocks);
            blocks.Sort((a,b)=>BlockDistance(a).CompareTo(BlockDistance(b)));
            static bool TooLarge(TownSimulation.Block block)
            {
                var f=block.Face;
                if(f.Box.Width>1800||f.Box.Height>1800||f.Edges.Count>96||block.Lots.Count>256)return true;
                int vertices=0;
                foreach(var ring in f.Land)if((vertices+=ring.Count)>2500)return true;
                return false;
            }
            var cities=new List<FarmBounds>();
            foreach(var town in map.Towns.Towns.Values)
            {
                var city=town.Limits;
                cities.Add(new FarmBounds(city.minX,city.minZ,city.maxX,city.maxZ));
            }
            var timer=System.Diagnostics.Stopwatch.StartNew();
            int remaining=64,steps=2048;
            foreach(var b in blocks)
            {
                var face=b.Face;
                var box=face.Box;
                displays.TryGetValue(b,out var d);
                if(!b.Ready||d==null||d.Revision!=b.Revision||d.Free==null)d=null;
                string coverage="overlay";
                if(!b.Ready)coverage="pending-survey";
                else if(d==null)
                {
                    if(TooLarge(b))coverage="unchecked-size";
                    else if(!cities.Exists(city=>city.Overlaps(box)))coverage="unchecked-outside-city";
                    else if(remaining<=0||steps<=0||timer.ElapsedMilliseconds>=100)coverage="unchecked-budget";
                    else
                    {
                        remaining--;
                        var survey=new BlockDisplay(b);
                        try
                        {
                            using var scan=survey.Build(map,b).GetEnumerator();
                            coverage="unchecked-budget";
                            while(steps>0&&timer.ElapsedMilliseconds<100)
                            {
                                steps--;
                                if(scan.MoveNext())continue;
                                d=survey;
                                coverage="capture";
                                break;
                            }
                        }
                        catch(Exception error){d=null;coverage="unchecked-"+error.GetType().Name;}
                    }
                }
                var ids=new SortedSet<int>();
                foreach(var edge in face.Edges)ids.Add(edge.Street.Road.id);
                string roads=string.Join("|",ids);
                string row=FormattableString.Invariant($"{face.Key:X8},{face.Area:F3},{(b.Ready?"ready":"pending")},{b.Lots.Count},{d?.Built},{d?.Issues},{d?.Missing},{d?.OutsideTarget}");
                string details=FormattableString.Invariant($",{d?.InvalidShapes},{d?.RoadOverlaps},{d?.PropertyOverlaps},{box.Left:F2},{box.Bottom:F2},{box.Right:F2},{box.Top:F2},{roads}")+
                    FormattableString.Invariant($",{FarmPlotGeometry.Acres(face.Outline):F5},{face.Area:F5},{d?.Used:F5},{d?.Reserved:F5},{d?.Available:F5},{d?.Blocked:F5},{d?.Isolated.Count},{d?.Lots.Count},{coverage}");
                if(b.History.Count==0)text.AppendLine(row+",,"+details);
                foreach(var item in b.History)
                    text.AppendLine(row+FormattableString.Invariant($",{item.time:F2},{item.reason}")+details);
            }
            return text.ToString();
        }

        Dictionary<string,byte[]> CollectDebugReport(int width,int height,string tool,string roadWarning,
            string noteText,bool includeMap,string[] privateValues)
        {
            Vector3 cameraPosition=cameraView.transform.position;
            var visibleGrowthLayers=new List<string>();
            for(int i=0;i<GrowthLayers.Length;i++)if(GrowthOn(i))visibleGrowthLayers.Add(GrowthLayers[i]);
            var report=new DebugReport{build=capture.Build,capturedAt=DateTime.UtcNow.ToString("o"),
                mapId=map.Jurisdictions.MapId,tool=tool,frame=Time.frameCount,simulatedSeconds=Clock.Seconds,
                simulationSpeed=Clock.Speed,width=width,height=height,focusX=focus.X,focusZ=focus.Z,
                cameraX=origin.X+cameraPosition.x,cameraY=cameraPosition.y,cameraZ=origin.Z+cameraPosition.z,
                heading=heading,pitch=pitch,range=range,verticalFov=cameraView.fieldOfView,nearClip=cameraView.nearClipPlane,
                farClip=cameraView.farClipPlane,brushRadius=radius,brushStrength=strength,contours=contours,
                unityVersion=Application.unityVersion,graphics=new GraphicsInfo(),session=session.GetDebugSnapshot(),cityGrowth=map.Towns.GrowthDecisions(),cityReviewSpeed=map.Towns.ReviewSpeed,cityQueues=CityQueues()};
            var entries=new Dictionary<string,byte[]>{
                ["player-log.txt"]=Bytes(debugHistory.RecentLogs(privateValues)),
                ["frames.csv"]=Bytes(debugHistory.RecentFrames()),
                ["city-roads.json"]=Bytes(map.Towns.RoadReportJson()),
                ["city-development.json"]=Bytes(map.Towns.DevelopmentReportJson(visibleGrowthLayers.ToArray())),
                ["block-planning.csv"]=Bytes(BlockReport())
            };
            if(!string.IsNullOrWhiteSpace(noteText))
                entries["note.txt"]=Bytes(DebugReportPrivacy.Redact(noteText.Trim(),privateValues));
            if(labOpen)
            {
                var shown=LabVisible;
                entries["block-lab.json"]=Bytes(shown==null?BlockLabFiles.PresetJson(labSettings,LabKey):
                    BlockLabFiles.ReportJson(shown.Settings,shown.Diagnostics,shown.Display,shown.Block,LabWorld));
            }

            Texture2D diagnostic=null;
            try
            {
                report.render=WorkshopRenderDiagnostics.Snapshot(tiles,waterView,roadView,cameraView,roadWarning);
                diagnostic=WorkshopRenderDiagnostics.Render(cameraView,width,height,tool,tiles,waterView,roadView);
                if(diagnostic)
                {
                    byte[] image=diagnostic.EncodeToPNG();
                    if(image is {Length:>0})entries["diagnostic.png"]=image;
                    else report.diagnosticError="The diagnostic image could not be encoded.";
                }
                else report.diagnosticError="The diagnostic view was unavailable.";
            }
            catch(Exception error)
            {
                report.diagnosticError=DebugReportPrivacy.Redact(error.Message,privateValues);
            }
            finally { if(diagnostic)Destroy(diagnostic); }

            if(includeMap)
            {
                try
                {
                    entries["map-save.json"]=Bytes(map.CreateSave(water.Export()));
                    report.includeMap=true;
                }
                catch(Exception error) {report.mapSaveError=DebugReportPrivacy.Redact(error.Message,privateValues);}
            }
            entries["report.json"]=Bytes(JsonUtility.ToJson(report,true));
            return entries;
        }

        static byte[] Bytes(string text)=>Encoding.UTF8.GetBytes(text);
    }
}
