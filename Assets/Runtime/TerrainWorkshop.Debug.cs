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
            public int townId,homes,preparedSites;
            public double overdueSimulationSeconds;
            public bool planning,waitingOnWorker;
        }

        CityQueue[] CityQueues()
        {
            var queues=new List<CityQueue>();
            foreach(var town in map.Towns.Towns.Values)
                queues.Add(new CityQueue{townId=town.Id,homes=town.Homes.Count,preparedSites=town.Frontage.Ready.Count,
                    overdueSimulationSeconds=Math.Max(0,Clock.Seconds-town.Due),planning=town.Review!=null,
                    waitingOnWorker=town.Review?.Waiting is {IsCompleted:false}});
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
                {
                    FinishStroke();
                    debugOptions=focusDebugNote=true;
                    debugNote="";
                    debugIncludeMap=false;
                }
                else StartDebugCapture("",false);
            }
            else if(Input.GetKeyDown(KeyCode.F10))
                StartCoroutine(capture.TakeSplit(cameraView,clean=>{tiles.Contours=!clean&&contours;SetWaterOverlays(!clean);},Notify));
        }

        void DrawDebugOptions()
        {
            float width=Mathf.Min(410,Screen.width/uiScale-32),height=259;
            var box=new Rect((Screen.width/uiScale-width)*.5f,(Screen.height/uiScale-height)*.5f,width,height);
            GUI.Box(box,GUIContent.none,panel);
            GUI.Label(new Rect(box.x+14,box.y+8,width-28,43),"Debug report",title);
            GUI.Label(new Rect(box.x+14,box.y+54,width-28,22),"What happened? (optional)",body);
            GUI.SetNextControlName("debug-note");
            debugNote=GUI.TextArea(new Rect(box.x+14,box.y+79,width-28,75),debugNote,600,field);
            if(focusDebugNote)
            {
                GUI.FocusControl("debug-note");
                focusDebugNote=false;
            }
            debugIncludeMap=GUI.Toggle(new Rect(box.x+14,box.y+165,width-28,23),debugIncludeMap,"Include current map snapshot");
            GUI.Label(new Rect(box.x+14,box.y+192,width-28,18),"The report stays on this computer.",caption);
            if(GUI.Button(new Rect(box.x+14,box.y+222,106,26),"Cancel",action))CloseDebugOptions();
            if(GUI.Button(new Rect(box.xMax-144,box.y+222,130,26),"Save report",activeAction))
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
            var text=new StringBuilder("block,acres,survey,planned,built,geometryIssues,missingAccess,phaseExceptions,simulationSeconds,reason,invalidShapes,roadOverlaps,propertyOverlaps\n");
            if(!map.Towns.CurrentBlocks)return text.AppendLine(",,pending").ToString();
            foreach(var b in map.Towns.Blocks)
            {
                displays.TryGetValue(b,out var d);
                if(d!=null&&d.Revision!=b.Revision)d=null;
                string row=FormattableString.Invariant($"{b.Face.Key:X8},{b.Face.Area:F3},{(b.Ready?"ready":"pending")},{b.Lots.Count},{d?.Built},{d?.Issues},{d?.Missing},{d?.OutsideTarget}");
                string details=FormattableString.Invariant($",{d?.InvalidShapes},{d?.RoadOverlaps},{d?.PropertyOverlaps}");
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
                ["block-planning.csv"]=Bytes(BlockReport())
            };
            if(!string.IsNullOrWhiteSpace(noteText))
                entries["note.txt"]=Bytes(DebugReportPrivacy.Redact(noteText.Trim(),privateValues));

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
