#if COUNTY_CAPTURE_SMOKE
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using Clipper2Lib;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class CaptureSmoke : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Load()=>new GameObject("Capture smoke").AddComponent<CaptureSmoke>();

        IEnumerator Start()
        {
            yield return null;
            var workshop=FindFirstObjectByType<TerrainWorkshop>();
            var args=Environment.GetCommandLineArgs();
            if(Array.IndexOf(args,"-terrainBenchmark")>=0)yield break;
            if(Array.IndexOf(args,"-cityGrowthSmoke")>=0)
            {
                try
                {
                    CityGrowthReplay.VerifyExtended(args);
                    Debug.Log("Extended city growth passed.");
                    Application.Quit(0);
                }
                catch(Exception error){Debug.LogException(error);Application.Quit(1);}
                yield break;
            }
            if(Array.IndexOf(args,"-housingScaleSmoke")>=0)
            {
                try
                {
                    HousingScaleSmoke();
                    Debug.Log("Housing scale smoke passed.");
                    Application.Quit(0);
                }
                catch(Exception error){Debug.LogException(error);Application.Quit(1);}
                yield break;
            }
            bool survey=Array.IndexOf(args,"-landSurveySmoke")>=0;
            bool settlements=Array.IndexOf(args,"-settlementSmoke")>=0;
            bool municipal=Array.IndexOf(args,"-municipalSmoke")>=0;
            bool entry=Array.IndexOf(args,"-roadEntrySmoke")>=0;
            bool switchback=Array.IndexOf(args,"-switchbackSmoke")>=0;
            bool mountain=entry||switchback||Array.IndexOf(args,"-mountainRoadSmoke")>=0;
            bool farmPace=Array.IndexOf(args,"-farmPaceSmoke")>=0;
            bool phaseSmoke=Array.IndexOf(args,"-cityPhaseSmoke")>=0;
            bool regional=phaseSmoke||farmPace||Array.IndexOf(args,"-agricultureSmoke")>=0||mountain||Array.IndexOf(args,"-regionalSmoke")>=0;
            bool ranches=Array.IndexOf(args,"-ranchSmoke")>=0;
            bool rural=Array.IndexOf(args,"-ruralSmoke")>=0;
            bool landmark=Array.IndexOf(args,"-landmarkSmoke")>=0;
            bool fringe=Array.IndexOf(args,"-fringeSmoke")>=0;
            bool measure=Array.IndexOf(args,"-measureSmoke")>=0;
            bool blocks=Array.IndexOf(args,"-blockSmoke")>=0;
            bool lab=Array.IndexOf(args,"-labSmoke")>=0;
            bool setup=Array.IndexOf(args,"-setupSmoke")>=0;
            bool dense=Array.IndexOf(args,"-denseSmoke")>=0;
            bool governmentSmoke=Array.IndexOf(args,"-governmentSmoke")>=0;
            bool seatSmoke=governmentSmoke||Array.IndexOf(args,"-seatSmoke")>=0;
            bool automatic=seatSmoke||Array.IndexOf(args,"-automaticSmoke")>=0;
            bool cityBoundary=Array.IndexOf(args,"-cityBoundarySmoke")>=0;
            bool boundary=cityBoundary||Array.IndexOf(args,"-boundarySmoke")>=0;
            bool riverFix=Array.IndexOf(args,"-riverFixSmoke")>=0;
            bool mountainRiver=Array.IndexOf(args,"-mountainRiverSmoke")>=0;
            bool valley=Array.IndexOf(args,"-valleySmoke")>=0;
            bool materials=Array.IndexOf(args,"-materialSmoke")>=0;
            bool shores=Array.IndexOf(args,"-shoreSmoke")>=0;
            bool forests=Array.IndexOf(args,"-forestSmoke")>=0||Array.IndexOf(args,"-forestLoadSmoke")>=0;
            bool detail=riverFix||mountainRiver||valley||materials||forests||shores||Array.IndexOf(args,"-detailSmoke")>=0;
            bool world=landmark||detail||automatic||boundary||dense||setup||lab||blocks||measure||fringe||rural||ranches||survey||settlements||municipal||regional||Array.IndexOf(args,"-worldSmoke")>=0;
            bool signal=Array.IndexOf(args,"-signalSmoke")>=0;
            if(world||signal||Array.IndexOf(args,"-coastlineSmoke")>=0)
            {
                Application.runInBackground=true;
                string suite=world?"World":signal?"Signal":"Coastline";
                string problem=null;
                void Log(string message,string trace,LogType kind)
                {
                    if(kind==LogType.Error||kind==LogType.Exception||kind==LogType.Assert)
                        problem??=message+"\n"+trace;
                }
                Application.logMessageReceived+=Log;
                float deadline=Time.realtimeSinceStartup+(farmPace?600:detail||regional||boundary||automatic?360:180);
                var run=world?WorldSmoke(workshop,survey,settlements,municipal,regional,mountain,switchback,entry,farmPace):HudSmoke(workshop,signal);
                while(problem==null)
                {
                    try
                    {
                        if(Time.realtimeSinceStartup>deadline)throw new TimeoutException(suite+" smoke timed out.");
                        if(!run.MoveNext())break;
                    }
                    catch(Exception error){problem=error.ToString();break;}
                    yield return run.Current;
                }
                (run as IDisposable)?.Dispose();
                Application.logMessageReceived-=Log;
                if(problem!=null)Debug.LogError(suite+" smoke failed: "+problem);
                else if(blocks)Debug.Log("Enclosed block smoke passed.");
                else if(lab)Debug.Log("Block development lab smoke passed.");
                else if(measure)Debug.Log("Map measurement smoke passed.");
                else if(fringe)Debug.Log("Town fringe smoke passed.");
                else if(landmark)Debug.Log("Landmark smoke passed. Verified the Cities button, road-facing parcel and tower in the player.");
                else if(rural)Debug.Log("Rural smoke passed. Six properties, seven dwellings and one public road.");
                else if(ranches)Debug.Log("Ranch smoke passed.");
                else if(survey&&SurveyReplay.Requested)Debug.Log("Land survey replay passed. Housing and commerce held across zoom levels.");
                else if(survey)Debug.Log("Land survey smoke passed. Verified world policy, Signal overlays, pinned site, six layers and tool exit.");
                else if(settlements)Debug.Log("System 02 smoke passed. Verified preview, opening camera, directory, seat and county links.");
                else if(municipal)Debug.Log("System 03 smoke passed. Verified automatic street, claim, restriction, survey, deferral, edited approval and release.");
                else if(entry)Debug.Log("Road entry smoke passed. Captured the city approaches and downhill side of a gravel climb.");
                else if(switchback)Debug.Log("Switchback smoke passed. Captured the mountain road and its overlay at multiple scales.");
                else if(farmPace)Debug.Log("Farm pace smoke passed.");
                else if(phaseSmoke)Debug.Log("City phase smoke passed.");
                else if(Array.IndexOf(args,"-agricultureSmoke")>=0)Debug.Log("System 05 smoke passed.");
                else if(regional)Debug.Log("System 04 smoke passed. Verified regional loading, cancellation, starting view, overlays and replacement.");
                else if(setup)Debug.Log("World setup smoke passed.");
                else if(governmentSmoke)Debug.Log("Government smoke passed. Verified local authority, county services, founding, directory links and search.");
                else if(seatSmoke)Debug.Log("County seat smoke passed. Verified surveyed sites, directory, founding and seat continuity.");
                else if(automatic)Debug.Log("Automatic survey smoke passed. Verified dry land, preview, county seats and founding.");
                else if(dense)Debug.Log("Dense survey smoke passed. Verified cancellation, 300 counties, seat selection and directory navigation.");
                else if(cityBoundary)Debug.Log("City boundary smoke passed. Captured all eight original settlement sites.");
                else if(boundary)Debug.Log("Boundary smoke passed. Captured six selected and neighboring county edges.");
                else if(riverFix)Debug.Log("World smoke passed. Replayed all five Coastal river reports with contours and regional roads.");
                else if(mountainRiver)Debug.Log("World smoke passed. Replayed the selected river reports with contours and regional roads.");
                else if(valley)Debug.Log("World smoke passed. Verified bank, river bed and water surface across zoom levels and return.");
                else if(forests)Debug.Log("World smoke passed. Forest camera route completed.");
                else if(shores)Debug.Log("World smoke passed. Shoreline camera route and water checks completed.");
                else if(materials)Debug.Log("World smoke passed. Verified ground and survey at both quality levels with trees hidden.");
                else if(detail)Debug.Log("World smoke passed. Verified terrain meshes, ground heights and site survey across zoom levels and return.");
                else if(world)Debug.Log("World smoke passed: title preview, overlays, regional streaming and world replacement.");
                Application.Quit(problem==null?0:1);
                yield break;
            }
            const BindingFlags privateInstance=BindingFlags.Instance|BindingFlags.NonPublic;
            var workshopType=typeof(TerrainWorkshop);
            workshopType.GetField("openWorkshop",privateInstance).SetValue(workshop,true);
            for(int i=0;i<28;i++)yield return null;
            var camera=Camera.main;
            var root=Path.Combine(Path.GetTempPath(),"CountyScreenshotSmoke-"+Guid.NewGuid().ToString("N"));
            var map=(TerrainMap)workshopType.GetField("map",privateInstance).GetValue(workshop);
            var session=(TerrainSession)workshopType.GetField("session",privateInstance).GetValue(workshop);
            if(Array.IndexOf(args,"-cityPaceSmoke")>=0)
            {
                Directory.CreateDirectory(root);
                yield return StressCityGrowth(workshop,map,session,root);
                yield break;
            }
            if(!map.ManualRoadsOnly||session.GeneratingRoads||map.Roads.Roads.Count!=0||session.StartGeneratedRoads())
            {Fail("A new workshop should open with manual roads only.");yield break;}
            // Exercise the regional generator separately from the manual workshop startup.
            map.ManualRoadsOnly=false;
            if(!session.StartGeneratedRoads()){Fail("Road generation fixture failed to start.");yield break;}
            session.SetSimulationSpeed(10);
            int generationFrames=0;
            float expires=Time.realtimeSinceStartup+28;
            while(session.GeneratingRoads&&Time.realtimeSinceStartup<expires)
            {
                double seconds=generationFrames*.017;
                workshopType.GetField("focus",privateInstance).SetValue(workshop,new MapPoint(
                    TerrainMap.Start.X+Math.Sin(seconds)*3500,TerrainMap.Start.Z+Math.Cos(seconds)*3500));
                generationFrames++;
                yield return null;
            }
            if(session.GeneratingRoads||!map.StarterRoadsInitialized||!AllCitiesConnected(map)||map.Farms.Farms.Count!=0)
            {Fail("Starter roads failed at 10Ã—: "+session.GeneratedRoadStatus);yield break;}
            session.SetAutomaticFarms(false);
            var city=map.Jurisdictions.Find("kingsford");
            var originalFocus=workshopType.GetField("focus",privateInstance).GetValue(workshop);
            var originalRange=workshopType.GetField("range",privateInstance).GetValue(workshop);
            var originalPitch=workshopType.GetField("pitch",privateInstance).GetValue(workshop);
            var phases=camera.GetComponent<CityPhaseOverlay>();
            if(city==null||!phases||phases.enabled){Fail("Missing municipal overlay or unexpected initial view.");yield break;}
            workshopType.GetField("focus",privateInstance).SetValue(workshop,city.Label);
            workshopType.GetField("range",privateInstance).SetValue(workshop,(float)(city.maxZ-city.minZ)*2);
            workshopType.GetField("pitch",privateInstance).SetValue(workshop,65f);
            phases.enabled=true;
            for(int i=0;i<12;i++)yield return null;
            bool valid=PhaseRenderMatches(camera,map,city);
            phases.enabled=false;
            workshopType.GetField("focus",privateInstance).SetValue(workshop,originalFocus);
            workshopType.GetField("range",privateInstance).SetValue(workshop,originalRange);
            workshopType.GetField("pitch",privateInstance).SetValue(workshop,originalPitch);
            if(!valid){Fail("City phase colors did not match municipal coordinates in the rendered player.");yield break;}
            Directory.CreateDirectory(root);
            string mapPath=Path.Combine(root,"generated-map.json");
            map.Save(mapPath);
            var restored=new TerrainMap();
            restored.Load(mapPath);
            if(restored.AutomaticFarmsEnabled||!restored.StarterRoadsInitialized||
                restored.Roads.Roads.Count!=map.Roads.Roads.Count||!AllCitiesConnected(restored))
            {Fail("Saving the generated map lost roads, city connections or the farm toggle.");yield break;}
            Debug.Log("Starter roads passed: all "+CountCities(map)+" cities in one junction grid, "+generationFrames+
                " interactive generation frames at 10Ã—, and saved roads and farm setting.");

            var mirror=new TerrainMap();
            using var guest=new TerrainSession(mirror);
            session.Host(0);
            guest.Join("127.0.0.1",session.Port);
            expires=Time.realtimeSinceStartup+12;
            while(!guest.Ready&&Time.realtimeSinceStartup<expires){guest.Pump();yield return null;}
            if(!guest.Ready||guest.AutomaticFarmsEnabled||!AllCitiesConnected(mirror))
            {Fail("A late multiplayer guest did not receive the network and farm toggle.");yield break;}
            const int manualRoadId=100000;
            var manualStart=new MapPoint(map.ExtentMetres*.8,map.ExtentMetres*.7);
            var manualEnd=new MapPoint(manualStart.X+110,manualStart.Z);
            var manual=new RoadRecord{id=manualRoadId,type=RoadType.LocalStreet,x0=manualStart.X,z0=manualStart.Z,
                x1=manualEnd.X,z1=manualEnd.Z,y0=map.GroundHeight(manualStart),y1=map.GroundHeight(manualEnd)};
            if(!map.Roads.Add(manual)||!session.StartGeneratedRoads(reset:true))
            {Fail("The generated road reset could not start.");yield break;}
            var existing=map.Roads.Roads[manualRoadId];
            int resetRevision=map.Roads.Revision;
            expires=Time.realtimeSinceStartup+28;
            while(session.GeneratingRoads&&Time.realtimeSinceStartup<expires)
            {
                guest.Pump();
                if(!map.Roads.Roads.TryGetValue(manualRoadId,out var current)||current!=existing)
                {Fail("The reset exposed a partially replaced network.");yield break;}
                yield return null;
            }
            if(session.GeneratingRoads||map.Roads.Revision==resetRevision||!map.Roads.Roads.ContainsKey(manualRoadId)||!AllCitiesConnected(map)||
                map.Farms.Farms.Count!=0)
            {Fail("Reset lost a manual road or a city connection: "+session.GeneratedRoadStatus);yield break;}
            int newest=0;
            foreach(int id in map.Roads.Roads.Keys)if(id>newest)newest=id;
            expires=Time.realtimeSinceStartup+12;
            while((guest.GeneratingRoads||!mirror.Roads.Roads.ContainsKey(newest))&&Time.realtimeSinceStartup<expires)
            {guest.Pump();yield return null;}
            if(guest.GeneratingRoads||!mirror.Roads.Roads.ContainsKey(newest)||!AllCitiesConnected(mirror))
            {Fail("The replacement road network did not reach the multiplayer guest.");yield break;}
            guest.Stop();
            session.Stop();
            Debug.Log("Road reset passed: old network stayed usable during planning and reset kept a manual road.");
            if(!VerifyRoadRendering())
            {Fail("A growing road network exceeded its regional or local rendering bounds.");yield break;}
            if(!VerifyOffRoadFarm())
            {Fail("An off-road farm did not join the grid with a driveway and gravel connector.");yield break;}
            Debug.Log("Remote farm passed: a dry inland site received its farmhouse and both gravel access legs.");
            if(!VerifyFarmPlacement())
            {Fail("Farm sites did not vary at multiple scales or reused occupied frontage.");yield break;}
            Debug.Log("Farm placement passed: regional clusters, small groups, isolated sites, rural road preference and separate access points.");
            if(!VerifyOppositeField())
            {Fail("A farm did not keep both sides of the road under the same ownership.");yield break;}
            Debug.Log("Cross-road farm passed: opposite field shares the existing farmhouse and leaves the road clear.");
            var remoteMap=PrepareRemoteFarmFixture(out var remoteHome);
            if(remoteMap==null||!remoteMap.Farms.QueueRemoteSurvey(remoteHome,_=>false))
            {Fail("The survey could not queue a farm beyond the old road distance limit.");yield break;}
            expires=Time.realtimeSinceStartup+8;
            while(!remoteMap.Farms.FinishRemoteSurvey(_=>false)&&Time.realtimeSinceStartup<expires)yield return null;
            double connectorLength=0;
            foreach(var path in remoteMap.Roads.Roads.Values)
                if(path.Road.farmConnector)connectorLength+=path.Length;
            if(remoteMap.Farms.Farms.Count!=1||connectorLength<30000)
            {Fail("The background survey did not connect the remote farm over 30 km from the network.");yield break;}
            remoteMap.Save(mapPath);
            restored.Load(mapPath);
            if(restored.Farms.Farms.Count!=1||restored.Roads.Roads.Count!=remoteMap.Roads.Roads.Count)
            {Fail("The long gravel connection did not survive a save and reload.");yield break;}
            Debug.Log("Long farm access passed: more than 30 km of gravel planned in the background and restored from a save.");
            map.Roads.Replace(null);
            session.SetSimulationSpeed(1);
            session.SetAutomaticFarms(true);
            workshopType.GetField("focus",privateInstance).SetValue(workshop,TerrainMap.Start);
            for(int i=0;i<28;i++)yield return null;
            var build=new CaptureBuild{id=new string('d',40),title="Screenshot test",releasedAt="2026-12-06T18:00:00Z"};
            var capture=new WorkshopCapture(build,root);
            workshopType.GetField("capture",privateInstance).SetValue(workshop,capture);
            string notice=null;
            bool headless=Application.isBatchMode;
            int mask=camera.cullingMask;
            yield return capture.TakeSplit(camera,null,text=>notice=text);
            if(notice==null||!notice.StartsWith("ScreenCap saved")){ Fail(notice);yield break; }
            var withAndWithout=Read(File.ReadAllBytes(Find("Project County ScreenCaps","*.png")));
            int width=Screen.width,height=Screen.height;
            // Compare a patch inside the scaled dashboard to the same patch in the clean pass.
            var banner=(Rect)workshopType.GetField("banner",privateInstance).GetValue(workshop);
            float uiScale=(float)workshopType.GetField("uiScale",privateInstance).GetValue(workshop);
            int dashboardPixels=0;
            for(int row=0;row<5;row++)
            for(int column=0;column<12;column++)
            {
                int x=(int)((banner.x+banner.width*(.05f+column*.02f))*uiScale);
                int y=height-1-(int)((banner.y+banner.height*(.3f+row*.1f))*uiScale);
                Color delta=withAndWithout.GetPixel(x,y)-withAndWithout.GetPixel(x+width,y);
                if(Mathf.Abs(delta.r)+Mathf.Abs(delta.g)+Mathf.Abs(delta.b)>.22f)dashboardPixels++;
            }
            Color sceneLeft=withAndWithout.GetPixel(width/2,height/2);
            Color sceneRight=withAndWithout.GetPixel(width+width/2,height/2);
            if(withAndWithout.width!=width*2||withAndWithout.height!=height||sceneRight.maxColorComponent<.14f||
                (!headless&&(dashboardPixels<20||sceneLeft.maxColorComponent<.14f||Mathf.Abs(sceneLeft.g-sceneRight.g)>.075f))||
                camera.cullingMask!=mask||camera.targetTexture!=null)
            { Fail("F10 rendered an unexpected HUD or scene. Dashboard samples: "+dashboardPixels+"/60, center: "+sceneLeft+" "+sceneRight);yield break; }
            Debug.LogWarning("Debug capture test warning at 127.0.0.2");
            workshopType.GetMethod("StartDebugCapture",privateInstance).Invoke(workshop,new object[]{"Water shoreline test",true});
            while(capture.Busy)yield return null;
            string zipPath=Find("Project County Debug Captures","*.zip");
            using var zip=ZipFile.OpenRead(zipPath);
            var debug=Read(ReadEntry("screenshot.png"));
            var diagnostic=Read(ReadEntry("diagnostic.png"));
            string json=Text("report.json");
            string logs=Text("player-log.txt");
            if(!json.Contains("\"schemaVersion\": 1")||!json.Contains("County/Land")||
                !Text("frames.csv").Contains("city_growth_ms,farm_growth_ms,town_view_ms")||
                !Text("block-planning.csv").Contains("geometryIssues,missingAccess")||
                !Text("city-roads.json").Contains("\"cities\"")||
                !Text("city-development.json").Contains("\"subdivisionStages\"")||
                !Text("frames.csv").Contains("water_mesh_update_ms")||!Text("map-save.json").Contains("\"samples\"")||
                !Text("note.txt").Contains("Water shoreline test")||!logs.Contains("Debug capture test warning")||
                logs.Contains("127.0.0.2"))
            { Fail("F9 report was missing diagnostics, privacy redaction or the requested map and note.");yield break; }
            int glyphs=0;
            for(int y=1;y<47;y++)
            for(int x=1;x<Math.Min(600,width);x++)
                if(debug.GetPixel(x,y).r>.5f)glyphs++;
            if(debug.width!=width||debug.height!=height+49||glyphs<150||
                (!headless&&debug.GetPixel(width/2,height/2+49).maxColorComponent<.14f)||
                diagnostic.width!=width||diagnostic.height!=height||diagnostic.GetPixel(width/2,height/2).maxColorComponent<.14f)
            { Fail("F9 was missing readable diagnostics. Footer ink: "+glyphs);yield break; }
            foreach(string tool in new[]{"Water","Roads / Straight"})
            {
                var image=WorkshopRenderDiagnostics.Render(camera,width,height,tool,
                    (TerrainTiles)workshopType.GetField("tiles",privateInstance).GetValue(workshop),
                    (WaterView)workshopType.GetField("waterView",privateInstance).GetValue(workshop),
                    (RoadView)workshopType.GetField("roadView",privateInstance).GetValue(workshop));
                if(!image||image.EncodeToPNG().Length==0||camera.cullingMask!=mask||camera.targetTexture!=null)
                { Fail("The diagnostic pass did not render or restore the view for "+tool);yield break; }
                Destroy(image);
            }
            Debug.Log("Capture smoke passed: F10 clean render and F9 ZIP, screenshot, diagnostics, redacted log, timing data, map, and note. "+root);
            if(!VerifyCityGrowthFrameBudget())
            {Fail("City growth did not finish in bounded frame slices or the six parcel textures changed after reload.");yield break;}
            yield return FarmGraphics(workshop,camera,root);

            string Find(string archive,string pattern)=>Directory.GetFiles(Path.Combine(root,archive),pattern,SearchOption.AllDirectories)[0];
            string Text(string file)=>System.Text.Encoding.UTF8.GetString(ReadEntry(file));
            byte[] ReadEntry(string file)
            {
                using var stream=zip.GetEntry(file).Open();
                using var output=new MemoryStream();
                stream.CopyTo(output);
                return output.ToArray();
            }
            Texture2D Read(byte[] bytes)
            {
                var image=new Texture2D(2,2);
                if(!image.LoadImage(bytes))throw new Exception("Invalid report PNG");
                return image;
            }
            void Fail(string message){Debug.LogError(message+" "+root);Application.Quit(1);}
        }

        static IEnumerable<(string name,MapPoint focus,float range)> FarmViews(RoadNetwork roads)
        {
            // Pick real districts by shape so the same camera check still
            // works when the route planner moves a particular farm road.
            var seen=new HashSet<RoadNetwork.Path>();
            var candidates=new List<(MapPoint center,float zoom,int forks,int turns,int lanes)>();
            foreach(var lane in roads.Roads.Values)
            {
                if(lane.Road.type!=RoadType.NarrowLane||!seen.Add(lane))continue;
                var district=new List<RoadNetwork.Path>{lane};
                var nodes=new HashSet<RoadNetwork.Junction>();
                int forks=0,turns=0,lanes=0;
                double x0=lane.Road.x0,x1=x0,z0=lane.Road.z0,z1=z0;
                for(int i=0;i<district.Count;i++)
                {
                    var road=district[i];
                    if(road.Road.type==RoadType.NarrowLane)lanes++;
                    if(road.Road.curved)turns+=2;
                    foreach(var s in road.Stations)
                    {
                        x0=Math.Min(x0,s.Point.X);x1=Math.Max(x1,s.Point.X);
                        z0=Math.Min(z0,s.Point.Z);z1=Math.Max(z1,s.Point.Z);
                    }
                    foreach(var j in road.Junctions)
                    {
                        if(!nodes.Add(j))continue;
                        int arms=0;
                        foreach(var arm in j.Arms)
                        {
                            if(arm.Road.Road.type is not (RoadType.RuralGravel or RoadType.NarrowLane))continue;
                            arms++;
                            if(seen.Add(arm.Road))district.Add(arm.Road);
                        }
                        if(arms>=3)forks++;
                        if(arms==2&&j.Arms.Length==2&&Vector2.Dot(j.Arms[0].Direction,j.Arms[1].Direction) is >-.97f and <-.2f)turns++;
                    }
                }
                double span=Math.Max((x1-x0)*Screen.height/Screen.width,z1-z0);
                if(span<330||span>2600)continue;
                candidates.Add((new MapPoint((x0+x1)*.5,(z0+z1)*.5),(float)(span*1.68),forks,turns,lanes));
            }
            foreach(bool fork in new[]{true,false})
            {
                int best=-1;
                float score=float.MinValue;
                for(int i=0;i<candidates.Count;i++)
                {
                    var c=candidates[i];
                    float value=(fork?c.forks:c.turns)*4+c.lanes-c.zoom/4500;
                    if(value>score){best=i;score=value;}
                }
                if(best<0)yield break;
                var chosen=candidates[best];
                candidates.RemoveAt(best);
                yield return (fork?"farm-fork":"farm-bend",chosen.center,chosen.zoom);
            }
        }

        // Compare the original two-arm corners and their rounded replacements
        // without depending on road IDs or the number of segments in a bend.
        static MapPoint MountainTurn(RoadNetwork roads,MapPoint focus,bool alpine=false)
        {
            double best=double.NegativeInfinity;
            var bend=focus;
            void Consider(MapPoint p,float height,float turn)
            {
                double x=p.X-focus.X,z=p.Z-focus.Z;
                double distance=Math.Sqrt(x*x+z*z);
                double score=alpine?turn+height*.018:turn-distance*.002;
                if(score<=best)return;
                best=score;
                bend=p;
            }
            foreach(var road in roads.Roads.Values)
            {
                if(!road.Road.generated||road.Structured||road.Road.type!=RoadType.RuralGravel)continue;
                foreach(var joint in road.Junctions)
                {
                    if(joint.Arms.Length!=2)continue;
                    var a=joint.Arms[0];var b=joint.Arms[1];
                    if(a.Road.Road.type!=RoadType.RuralGravel||b.Road.Road.type!=RoadType.RuralGravel)continue;
                    Consider(joint.Point,joint.Height,Vector2.Angle(-a.Direction,b.Direction));
                }
                if(!road.Road.curved)continue;
                foreach(var station in road.Stations)
                {
                    var a=road.At(Math.Max(0,station.Distance-80));
                    var b=road.At(Math.Min(road.Length,station.Distance+80));
                    var middle=road.At((a.Distance+b.Distance)*.5f);
                    Consider(middle.Point,middle.Height,Vector2.Angle(a.Direction,b.Direction));
                }
            }
            if(double.IsNegativeInfinity(best))throw new InvalidOperationException("No gravel bends found.");
            Debug.Log($"{(alpine?"Alpine":"Mountain")} turn at {bend.X:F1}, {bend.Z:F1}.");
            return bend;
        }

        // Look uphill at a shoulder with substantial fill. The reported camera
        // was over town, so select the mountain view from this same seed.
        static (RoadNetwork.Path road,RoadNetwork.Station at,float heading) GravelShoulder(TerrainMap map,bool curved)
        {
            float best=float.NegativeInfinity;
            RoadNetwork.Path road=null;
            RoadNetwork.Station chosen=default;
            int side=0;
            foreach(var path in map.Roads.Roads.Values)
            {
                if(!path.Road.generated||path.Structured||path.Road.type!=RoadType.RuralGravel||
                    path.Road.curved!=curved||path.GradePercent<5)continue;
                foreach(var station in path.Stations)
                {
                    float setback=curved?8:100;
                    if(station.Distance<setback||station.Distance>path.Length-setback)continue;
                    float fill=station.Height-map.GroundHeight(station.Point);
                    if(fill<=best)continue;
                    int downhill=map.GroundHeight(station.Offset(55))<map.GroundHeight(station.Offset(-55))?1:-1;
                    if(map.GroundHeight(station.Offset(55*downhill))>=station.Height)continue;
                    best=fill;
                    road=path;
                    side=downhill;
                    chosen=station;
                }
            }
            if(side==0)throw new InvalidOperationException("No sloping gravel shoulder found.");
            var p=chosen.Point;
            var d=chosen.Direction;
            Debug.Log($"Gravel shoulder at {p.X:F1}, {p.Z:F1}, curved {curved}, fill {best:F2} m, graded center clearance {chosen.Height-map.Height(p):F2} m.");
            return (road,chosen,Mathf.Atan2(side*d.y,-side*d.x)*Mathf.Rad2Deg);
        }

        static void CheckShoulders(RoadNetwork.Path road,RoadNetwork.Station at)
        {
            var item=GameObject.Find(road.Profile.Name+" segment "+road.Road.id);
            if(!item)throw new InvalidOperationException("Missing detailed gravel road.");
            var mesh=item.GetComponent<MeshFilter>().sharedMesh;
            var vertices=mesh.vertices;
            var indices=mesh.triangles;
            float w=road.Profile.HalfWidth,y=road.Profile.Elevation(at.Height,w);
            for(int side=-1;side<=1;side+=2)
            {
                var edge=at.Offset(w*side).RelativeTo(road.Road.Start,y);
                var toe=at.Offset((w+RoadView.BankRun)*side).RelativeTo(road.Road.Start,y-RoadView.BankDrop);
                bool connected=false;
                for(int i=0;i<indices.Length&&!connected;i+=3)
                {
                    bool top=false,bottom=false;
                    for(int k=0;k<3;k++)
                    {
                        var point=vertices[indices[i+k]];
                        top|=(point-edge).sqrMagnitude<.0001f;
                        bottom|=(point-toe).sqrMagnitude<.0001f;
                    }
                    connected=top&&bottom;
                }
                if(!connected)throw new InvalidOperationException($"Missing shoulder fill on gravel road {road.Road.id}.");
            }
        }

        static IEnumerator WorldSmoke(TerrainWorkshop workshop,bool survey,bool settlements,bool municipal,bool regional,bool mountain,bool switchback,bool entry,bool farmPace)
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var type=typeof(TerrainWorkshop);
            T Read<T>(string name)=>(T)type.GetField(name,flags).GetValue(workshop);
            void Write(string name,object value)=>type.GetField(name,flags).SetValue(workshop,value);
            object Call(string method,params object[] args)=>type.GetMethod(method,flags).Invoke(workshop,args);
            static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}

            var folder=Path.GetFullPath(Path.Combine(Application.dataPath,"..",".."));
            var target=RenderTexture.GetTemporary(Screen.width,Screen.height,24);
            var frame=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            void Shot(string name,bool terrainOnly=false,Vector2? hover=null)=>RenderShot(name,terrainOnly,hover);
            void RenderShot(string name,bool terrainOnly=false,Vector2? hover=null,Vector2? mapHover=null)
            {
                var previous=RenderTexture.active;
                try
                {
                    if(terrainOnly)
                    {
                        var camera=Read<Camera>("cameraView");
                        var old=camera.targetTexture;
                        camera.targetTexture=target;
                        try {camera.Render();}
                        finally {camera.targetTexture=old;}
                    }
                    else PaintHud(workshop,target,hover:hover,mapHover:mapHover);
                    RenderTexture.active=target;
                    frame.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
                    frame.Apply();
                    var path=Path.Combine(folder,"world-"+name+".png");
                    File.WriteAllBytes(path,frame.EncodeToPNG());
                    Debug.Log("World smoke captured "+path);
                    Check(frame.GetPixel(frame.width/2,frame.height/2).maxColorComponent>.05f,
                        "No rendered scene in "+name);
                }
                finally {RenderTexture.active=previous;}
            }
            bool Ready()
            {
                // A hidden player may skip the normal IMGUI Layout event.
                Call("UpdatePreview");
                Check(Read<string>("previewError")==null,"Preview generation failed.");
                return (bool)type.GetProperty("PreviewCurrent",flags).GetValue(workshop);
            }
            GeneratedWorld PreviewWorld()
            {
                var preview=Read<object>("preview");
                var world=(GeneratedWorld)preview.GetType().GetField("World").GetValue(preview);
                Check(world.Recipe.Code==Read<WorldRecipe>("draft").Code,"Preview is stale.");
                return world;
            }
            static void CheckAutomaticSurvey(GeneratedWorld world)
            {
                double land=world.States.LandSquareMiles;
                var (states,counties)=WorldRecipe.CountsForLand(land);
                Check(world.Recipe.AutomaticSurvey&&world.Recipe.states==states&&world.States.Areas.Count==states&&
                    world.Recipe.counties==counties,"Survey counts disagree with dry land coverage.");
                int assigned=0;
                foreach(var state in world.States.Areas)assigned+=state.CountyCount;
                Check(assigned==counties,"State totals disagree with the national county count.");
                Debug.Log($"{world.Recipe.Code} surveyed {land:N1} sq mi of land, {states} states, {counties} counties.");
            }
            GeneratedWorld Accept()
            {
                var world=PreviewWorld();
                Call("AcceptWorldPreview");
                return world;
            }
            bool Visible(int level)
            {
                var tiles=Read<TerrainTiles>("tiles");
                if(tiles==null||tiles.VisibleCount==0)return false;
                var audit=tiles.DiagnosticState(GeometryUtility.CalculateFrustumPlanes(Read<Camera>("cameraView")));
                return Array.Exists(audit.tiles,tile=>tile.level>=level&&!tile.pendingHeightRebuild);
            }
            // Wait for the player to publish the topology and populate the
            // visible groves before capturing terrain, even on a slow GPU.
            IEnumerator SettleTerrain()
            {
                var tiles=Read<TerrainTiles>("tiles");
                var camera=Read<Camera>("cameraView");
                for(int quiet=0;quiet<2;)
                {
                    yield return null;
                    if(tiles.LastMeshBuildCount!=0){quiet=0;continue;}
                    var audit=tiles.DiagnosticState(GeometryUtility.CalculateFrustumPlanes(camera));
                    if(audit.pendingTopologyMeshes==0&&audit.tiles.Length>0&&
                        !Array.Exists(audit.tiles,t=>t.pendingHeightRebuild||t.pendingTreeRebuild))quiet++;
                    else quiet=0;
                }
            }
            IEnumerator RiverReports(GeneratedWorld world,bool mountainRiver)
            {
                while(Read<object>("roadPlan")!=null)yield return null;
                Check(Read<string>("roadPlanError")==null,"Road generation failed for "+world.Recipe.Code);
                while(Read<TerrainMap>("map")?.World!=world)yield return null;
                var terrain=Read<TerrainMap>("map");
                Check(terrain.StarterRoadsInitialized&&terrain.Roads.Roads.Count>0,"Missing regional roads.");
                Read<TerrainSession>("session").SetSimulationSpeed(0);
                Write("contours",true);
                Call("SelectArea",(object)null);
                // The original 2560 x 1385 reports in capture order. Preserve
                // the focus and sightline while allowing the ground to change.
                var reports=world.Recipe.type=="AR"?new[]{
                    ("07-lake",222593.36272249743,547322.8628543699,23.184927f,62.819946f,5399.9966f,11),
                    ("08-outlet",225315.82570944354,540398.4239729727,23.184927f,62.819946f,1559.0729f,12)}
                :mountainRiver?new[]{
                    ("01-fork",427339.4054944217,431057.793006897,-28.295069f,21.645006f,948.54016f,12),
                    ("02-gorge",423864.6046631336,478774.79002285004,128.28996f,18f,4211.9985f,11),
                    ("03-slope",432393.24308137037,455248.29939460754,122.84493f,20.43001f,11379.15f,10),
                    ("04-divide",463316.9779139552,514863.84359931946,-134.22534f,82.93499f,175012.64f,5),
                    ("05-summits",457781.94382963516,401363.70572280884,-90.830414f,84.42f,175012.64f,5),
                    ("06-ridges",595184.2291880641,220439.48719215393,-90.830414f,84.42f,175012.64f,5)}
                :new[]{
                    ("01-curve",451566.3434326276,418606.3360700086,-167.55481f,22.455008f,450.13144f,10),
                    ("02-cliff",451145.3003368444,419255.3092629015,-105.51474f,20.430004f,273.85995f,10),
                    ("03-bank",450446.8303622372,418576.9085407555,-137.52481f,20.835005f,577.0916f,10),
                    ("04-stream",446536.19805250235,416604.4336306751,-130.42982f,18f,577.0916f,10),
                    ("05-crossing",413882.76697533124,393891.29436300695,-257.6446f,41.624973f,1559.0729f,10)};
                foreach(var (name,x,z,heading,pitch,range,minLevel) in reports)
                {
                    Call("SetFocus",x,z);
                    Write("heading",heading);Write("pitch",pitch);Write("range",range);
                    var settle=SettleTerrain();
                    while(settle.MoveNext())yield return settle.Current;
                    var point=new MapPoint(x,z);
                    Check(Visible(minLevel)&&Read<MapPoint>("focus").Equals(point)&&Read<float>("range")==range&&
                        Read<bool>("contours"),"River camera did not settle at "+name);
                    Debug.Log(FormattableString.Invariant(
                        $"River report {name} {world.Recipe.Code} X={x:F4} Z={z:F4} range={range} grade={terrain.Suitability.At(x,z).Grade:F3} height={terrain.Height(point):F3}"));
                    Shot((mountainRiver?"mountain-river-":"river-")+name,true);
                }
            }
            IEnumerator ForestLoading(GeneratedWorld world)
            {
                while(Read<object>("roadPlan")!=null)yield return null;
                Check(Read<string>("roadPlanError")==null,"Road generation failed.");
                while(Read<TerrainMap>("map")?.World!=world)yield return null;
                var session=Read<TerrainSession>("session");
                session.SetSimulationSpeed(0);
                Call("SelectArea",(object)null);
                Write("contours",true);
                var tiles=Read<TerrainTiles>("tiles");
                bool medium=Array.IndexOf(Environment.GetCommandLineArgs(),"-forestMedium")>=0;
                int quality=Array.IndexOf(QualitySettings.names,medium?"Medium":"Ultra");
                QualitySettings.SetQualityLevel(quality,true);
                QualitySettings.vSyncCount=1;
                Application.targetFrameRate=60;
                var first=new MapPoint(388427.9979522079,488562.91115760803);
                var second=new MapPoint(388374.529378742,488619.4199268818);
                void Aim(MapPoint p,float heading,float pitch,float distance)
                {
                    Call("SetFocus",p.X,p.Z);
                    Write("heading",heading);Write("pitch",pitch);Write("range",distance);
                }
                void First(float distance)=>Aim(first,1.2399918f,27.449995f,distance);
                void Second()=>Aim(second,24.174997f,32.579983f,707.82886f);
                int VisibleTrees()=>tiles.ForestCount+tiles.CanopyCount;

                // Count submitted crowns, excluding padding in the last batch.
                // Wait for a settled reference, then measure the last time the
                // filling view was below 90% of that reference.
                IEnumerator Measure(string name,Action move)
                {
                    move();
                    var counts=new List<(double time,int count)>();
                    var settle=SettleTerrain();
                    double start=Time.realtimeSinceStartupAsDouble;
                    while(settle.MoveNext())
                    {
                        yield return settle.Current;
                        counts.Add((Time.realtimeSinceStartupAsDouble-start,VisibleTrees()));
                    }
                    int full=VisibleTrees();
                    Check(full>500,"Missing forest in "+name);
                    int at=counts.FindLastIndex(x=>x.count<full*.90)+1;
                    int halfway=counts.FindLastIndex(x=>x.count<full*.50)+1;
                    var frames=new double[60];
                    double previous=Time.realtimeSinceStartupAsDouble;
                    for(int i=0;i<frames.Length;i++)
                    {
                        yield return null;
                        double now=Time.realtimeSinceStartupAsDouble;
                        frames[i]=(now-previous)*1000;
                        previous=now;
                    }
                    Array.Sort(frames);
                    Debug.Log(FormattableString.Invariant(
                        $"Forest loading {name} quality={quality} t50={counts[halfway].time:F3} t90={counts[at].time:F3} frames90={at+1} settled={counts[^1].time:F3} crowns={full} medianMs={frames[30]:F2} p95Ms={frames[56]:F2}"));
                    Shot("forest-load-"+name,true);
                }
                Debug.Log($"Forest route {world.Recipe.Code} {Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType}");
                First(12500);
                var prep=SettleTerrain();
                while(prep.MoveNext())yield return prep.Current;
                var zoom=Measure("zoom",()=>First(1163.4271f));
                while(zoom.MoveNext())yield return zoom.Current;
                var pan=Measure("pan",Second);
                while(pan.MoveNext())yield return pan.Current;

                // A parcel notification alone must never erase a visible patch.
                // Send it across several patch edges without changing the land.
                int initial=VisibleTrees(),low=initial,high=initial;
                var refresh=typeof(TerrainTiles).GetMethod("RefreshCityParcels",flags);
                for(int i=0;i<90;i++)
                {
                    if(i%15==0)
                    {
                        double x=second.X-300+120*(i/15),z=second.Z+160;
                        refresh.Invoke(tiles,new object[]{new FarmBounds(x-45,z-45,x+45,z+45)});
                    }
                    yield return null;
                    low=Math.Min(low,VisibleTrees());high=Math.Max(high,VisibleTrees());
                }
                Debug.Log($"Forest refresh initial={initial} low={low} high={high}");
                First(14500);
                for(int i=0;i<35;i++)yield return null;
                var back=Measure("return",Second);
                while(back.MoveNext())yield return back.Current;
                Check(initial==low&&initial==high,"Unchanged crowns flashed on parcel refresh.");
            }
            IEnumerator ForestSweep(GeneratedWorld world)
            {
                var terrain=Read<TerrainMap>("map");
                var session=Read<TerrainSession>("session");
                var tiles=Read<TerrainTiles>("tiles");
                session.SetSimulationSpeed(0);
                Write("contours",false);
                Call("SelectArea",(object)null);
                var args=Environment.GetCommandLineArgs();
                bool profile=Array.IndexOf(args,"-forestProfile")>=0;
                bool lighting=Array.IndexOf(args,"-forestLightProfile")>=0;
                bool medium=Array.IndexOf(args,"-forestMedium")>=0;
                QualitySettings.SetQualityLevel(Array.IndexOf(QualitySettings.names,medium?"Medium":"Ultra"),true);
                QualitySettings.vSyncCount=0;
                Application.targetFrameRate=-1;
                var site=TerrainBenchmark.Site(terrain);
                MapPoint At(double dx,double dz)=>new(site.X+dx,site.Z+dz);
                void Aim(MapPoint point,float range,float pitch,float heading)
                {
                    Call("SetFocus",point.X,point.Z);
                    Write("heading",heading);Write("pitch",pitch);Write("range",range);
                }
                IEnumerator View(string name,MapPoint point,float range,float pitch,float heading)
                {
                    Aim(point,range,pitch,heading);
                    var settle=SettleTerrain();
                    while(settle.MoveNext())yield return settle.Current;
                    if(name is "orchard" or "apple")
                    {
                        // Parcel textures have a separate frame budget. Make
                        // sure the visible row material has caught up too.
                        var scenery=workshop.transform.Find("Streamed terrain tiles");
                        var props=new MaterialPropertyBlock();
                        var p=point.RelativeTo(Read<MapPoint>("origin"));
                        bool ready=false;
                        for(int attempt=0;attempt<600&&!ready;attempt++)
                        {
                            foreach(Transform tile in scenery)
                            {
                                if(!tile.gameObject.activeInHierarchy)continue;
                                var land=tile.Find("Land").GetComponent<MeshRenderer>();
                                var bounds=land.bounds;
                                if(!bounds.Contains(new Vector3(p.x,bounds.center.y,p.z)))continue;
                                land.GetPropertyBlock(props);
                                if(props.GetTexture("_CountyFarmMask")){ready=true;break;}
                            }
                            if(!ready)yield return null;
                        }
                        Check(ready,"Orchard rows never reached the ground renderer.");
                    }
                    yield return null;
                    Check(terrain.World==world&&Read<MapPoint>("focus").Equals(point),"Forest camera drift.");
                    Debug.Log(FormattableString.Invariant(
                        $"Forest view {name} x={point.X:F2} z={point.Z:F2} range={range} trees={tiles.ForestCount} groups={tiles.ForestGroups} tris={tiles.ForestTriangles} draws={tiles.ForestDraws} shadows={tiles.ForestShadows}"));
                    Check(tiles.ForestTriangles<=(medium?820000:1750000),"Forest exceeded triangle budget.");
                    if(lighting)Debug.Log($"Forest shade {name} casters={tiles.ForestCasters} shadowTris={tiles.ForestShadowTriangles}");
                    Check(tiles.ForestShadowTriangles<=(medium?90000:210000),"Tree shadow budget exceeded.");
                    if(range>=390)Check(tiles.ForestCasters==0,"Distant trees still casting detailed shadows.");
                    if(name=="trail"&&SystemInfo.graphicsShaderLevel>=40&&SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.Shadowmap))
                        Check(tiles.ForestCasters>0,"No nearby shadow casters.");
                    if(name=="region")
                    {
                        Check(tiles.ForestCount==0&&tiles.ForestGroups==0,"Trees still drawn at regional height.");
                        if(Array.IndexOf(args,"-forestCensus")>=0)
                        {
                            // Independent, untimed count inside the camera footprint.
                            // This pass never submits the counted trees to the GPU.
                            var bounds=new Vector3[128];
                            for(int i=0;i<bounds.Length;i++)
                            {
                                string id=$"MC_{(char)('A'+i/32)}{i/4%8+1:D2}_{i%4+1:D2}_LOD0";
                                bounds[i]=Resources.Load<Mesh>("CountyForest/"+id).bounds.size;
                            }
                            const int n=ForestPatch.Size;
                            var cam=Read<Camera>("cameraView");
                            int cx=(int)(site.X/TerrainMap.Spacing)/n,cz=(int)(site.Z/TerrainMap.Spacing)/n;
                            int count=0,total=0;
                            for(int j=-73;j<73&&count<1000000;j++)
                            for(int i=-73;i<73&&count<1000000;i++)
                            {
                                var patch=new ForestPatch(terrain,(cx+i)*n,(cz+j)*n,bounds);
                                var corner=new MapPoint(patch.X*TerrainMap.Spacing,patch.Z*TerrainMap.Spacing)
                                    .RelativeTo(Read<MapPoint>("origin"));
                                foreach(var item in patch.Plants)
                                {
                                    if(item.Model>=64)continue;
                                    var pos=corner+item.Root;
                                    var uv=cam.WorldToViewportPoint(pos);
                                    if(uv.z>0&&uv.x>0&&uv.x<1&&uv.y>0&&uv.y<1)count++;
                                }
                                if(++total%120==0)yield return null;
                            }
                            Check(count>=1000000&&tiles.ForestTriangles==0,"Regional forest stress check failed.");
                            Debug.Log($"Forest census reached {count} tree positions across {total} patches with zero tree geometry.");
                        }
                    }
                    if(name=="grove")Check(tiles.ForestCount>8,"Empty grove.");
                    Color32[] still=null;
                    if(lighting&&name is "stands" or "grove" or "crown" or "trail" or "road")
                    {
                        // A fixed uncapped view isolates tree shading from terrain streaming.
                        for(int i=0;i<10;i++)yield return null;
                        if(name=="trail")
                        {
                            Shot("forest-still"+(medium?"-medium":"-ultra"),true);
                            still=frame.GetPixels32();
                        }
                        yield return null;
                        var times=new double[120];
                        double last=Time.realtimeSinceStartupAsDouble;
                        for(int i=0;i<times.Length;i++)
                        {
                            yield return null;
                            double now=Time.realtimeSinceStartupAsDouble;
                            times[i]=(now-last)*1000;last=now;
                        }
                        Array.Sort(times);
                        Debug.Log(FormattableString.Invariant($"Forest lighting {name} medianMs={times[60]:F2} p95Ms={times[113]:F2}"));
                    }
                    Shot("forest-"+name+(medium?"-medium":"-ultra"),true);
                    if(still!=null&&tiles.ForestCasters>0)
                    {
                        // Check rendered pixels too. Counts cannot detect a stripped
                        // depth pass, a frozen wind clock or a missing sampler.
                        var current=frame.GetPixels32();
                        var filter=Shader.GetGlobalVector("_ForestFilter");
                        Shader.SetGlobalVector("_ForestFilter",Vector4.zero);
                        try {Shot("forest-unshadowed"+(medium?"-medium":"-ultra"),true);}
                        finally {Shader.SetGlobalVector("_ForestFilter",filter);}
                        var lit=frame.GetPixels32();
                        int moving=0,shaded=0;
                        for(int i=0;i<current.Length;i++)
                        {
                            if(Math.Abs(current[i].g-still[i].g)>6)moving++;
                            if(lit[i].g-current[i].g>6)shaded++;
                        }
                        Debug.Log($"Forest lighting pixels moving={moving} shaded={shaded} total={current.Length}");
                        Check(moving>current.Length/1000&&shaded>current.Length/100,"Missing wind or shade in trail view.");
                    }
                }
                IEnumerable<IEnumerator> Views()
                {
                    yield return View("region",site,45000,90,0);
                    yield return View("ridges",site,5400,54,22);
                    yield return View("stands",site,1930,52,22);
                    yield return View("grove",site,515,43,22);
                    yield return View("crown",site,115,35,22);
                    yield return View("trail",site,48,27,22);
                }
                int VisibleTrees()=>tiles.ForestCount+tiles.CanopyCount;
                if(!profile)
                {
                    foreach(var view in Views())
                        while(view.MoveNext())yield return view.Current;
                    Aim(site,450,80,0);
                    var before=SettleTerrain();
                    while(before.MoveNext())yield return before.Current;
                }
                int uncut=VisibleTrees();
                bool road=session.BuildRoad(RoadRequest.Between(At(-244,0),At(244,0),null,type:RoadType.PavedCounty));
                Check(road,"Forest road failed.");
                // Construction permanently removes trees inside its footprint.
                // Detect even a single frame losing the surrounding cells.
                IEnumerator CheckClearing(string name,int initial)
                {
                    int low=initial;
                    double start=Time.realtimeSinceStartupAsDouble;
                    int frames=0;
                    var after=SettleTerrain();
                    while(after.MoveNext())
                    {
                        yield return after.Current;
                        frames++;
                        low=Math.Min(low,VisibleTrees());
                    }
                    if(lighting)Debug.Log($"Forest build timing {name} frames={frames} settledMs={(Time.realtimeSinceStartupAsDouble-start)*1000:F2}");
                    int cut=VisibleTrees();
                    Debug.Log($"Forest {name} initial={initial} low={low} final={cut}");
                    Check(cut>0&&cut<initial&&low==cut,"Forest cells flashed or "+name+" did not clear its footprint.");
                }
                if(!profile)
                {
                    var corridor=CheckClearing("road",uncut);
                    while(corridor.MoveNext())yield return corridor.Current;
                    int roadside=VisibleTrees();
                    bool built=false;
                    for(int dx=-144;dx<=144&&!built;dx+=48)
                        built=session.PlaceIndustry(At(dx,-30),IndustryKind.Factory);
                    Check(built,"No clear factory site beside the forest road.");
                    var factory=CheckClearing("building",roadside);
                    while(factory.MoveNext())yield return factory.Current;
                }
                var lot=At(-56,63);
                terrain.BeginStroke();
                terrain.Dab(lot,46,1,2,BrushMode.Flatten,terrain.Height(lot)-3);
                terrain.EndStroke();
                if(profile)
                {
                    Aim(site,45000,90,0);
                    var prime=SettleTerrain();
                    while(prime.MoveNext())yield return prime.Current;
                    var route=TerrainBenchmark.Route(tiles,site,Aim);
                    while(route.MoveNext())yield return route.Current;
                    yield break;
                }
                var clearing=View("clearing",lot,211,62,15);
                while(clearing.MoveNext())yield return clearing.Current;
                var street=View("road",site,74,23,90);
                while(street.MoveNext())yield return street.Current;
                var saved=terrain.CreateSave(null);
                session.LoadSave(TerrainMap.ParseSave(saved,terrain));
                session.SetSimulationSpeed(0);
                var restored=View("restored",lot,211,62,15);
                while(restored.MoveNext())yield return restored.Current;
                terrain.Farms.Receive(new FarmRecord{id=1,accessRoad=1,x=site.X+60,z=site.Z+35,
                    parcels=new[]{new FarmParcel{id=1,land=FarmLand.Orchard,
                        rings=FarmPlotGeometry.Rings(FarmPlotGeometry.Box(new FarmBounds(
                            site.X+6,site.Z+57,site.X+165,site.Z+197)))}}});
                var rows=View("orchard",At(85,122),188,51,22);
                while(rows.MoveNext())yield return rows.Current;
                var apple=View("apple",At(85,122),57,27,15);
                while(apple.MoveNext())yield return apple.Current;
            }
            IEnumerator ShoreSweep(GeneratedWorld world)
            {
                var terrain=Read<TerrainMap>("map");
                var session=Read<TerrainSession>("session");
                session.SetSimulationSpeed(0);
                Write("contours",false);
                Call("SelectArea",(object)null);
                int original=QualitySettings.GetQualityLevel();
                int high=Array.IndexOf(QualitySettings.names,"Ultra"),low=Array.IndexOf(QualitySettings.names,"Low");
                Check(high>=0&&low>=0,"Missing shore capture quality settings.");
                const int n=WorldAtlas.Size;
                double cell=world.CellSize;
                var atlas=world.Atlas;
                bool islands=world.Recipe.type=="AR",lakes=world.Recipe.type=="GL";
                int water=lakes?2:1;
                // Search at atlas scale first, then bracket the actual waterline
                // along a terrain tile boundary. Positive distances go inland.
                (MapPoint point,int inland) Bank(bool cliff)
                {
                    double best=double.NegativeInfinity;
                    (MapPoint point,int inland) result=default;
                    for(int j=40;j<n-40;j++)
                    for(int i=40;i<n-40;i++)
                    {
                        int k=j*n+i;
                        if(atlas.Water[k]!=water)continue;
                        int dir=atlas.Water[k+1]==0?1:atlas.Water[k-1]==0?-1:0;
                        if(dir==0||atlas.Water[k-dir]!=water||atlas.Water[k+2*dir]!=0)continue;
                        float rise=atlas.Ground[k+2*dir]-atlas.Surface[k];
                        double score;
                        if(islands)
                        {
                            int span=2;
                            while(span<14&&atlas.Water[k-span*dir]==water)span++;
                            if(span<3||span>=14||atlas.Water[k-span*dir]!=0)continue;
                            int mid=k-(span/2)*dir;
                            if(atlas.Water[mid-4*n]!=water||atlas.Water[mid+4*n]!=water)continue;
                            score=Math.Min(180,rise+atlas.Ground[k-(span+2)*dir])-12*Math.Abs(span-5);
                        }
                        else
                        {
                            // Prefer sheltered low banks for the bay, convex
                            // projections with a large inland rise for cliffs.
                            int arms=0;
                            for(int side=-12;side<=12;side+=3)
                            for(int depth=2;depth<=8;depth+=3)
                                if(atlas.Water[k+side*n+(cliff?dir:-dir)*depth]==water)arms++;
                            score=cliff?rise+arms*5:lakes?arms*3-Math.Abs(rise-20)*.1:-arms-Math.Abs(rise-7)*.2;
                        }
                        if(score+(cliff?240:25)<=best)continue;
                        double wet=(i+.5)*cell,dry=wet+dir*cell,z=(j+1)*cell;
                        if(world.Shores.MainBank(wet,z)<0||world.Shores.MainBank(dry,z)>=0)continue;
                        for(int step=0;step<16;step++)
                        {
                            double x=(wet+dry)*.5;
                            if(world.Shores.MainBank(x,z)<0)dry=x;
                            else wet=x;
                        }
                        if(world.Shores.MainBank(wet-48*dir,z)<.06f||world.Shores.MainBank(dry+48*dir,z)>-.06f||
                            terrain.WaterKind(wet-95*dir,z)!=water||terrain.WaterKind(dry+95*dir,z)!=0)continue;
                        var profile=world.Coasts.Sample(dry,z);
                        score+=cliff?240*profile.Rock:islands?25*profile.Rock:lakes?25*profile.Marsh:25*profile.Shelter;
                        if(score<=best)continue;
                        if(terrain.WaterKind(wet-48*dir,z)!=water||terrain.WaterKind(dry+48*dir,z)!=0||
                            terrain.GroundHeight(new MapPoint(dry+48*dir,z))<=WaterFlow.SeaLevel+.12f)continue;
                        if(!islands&&!lakes&&!cliff)
                        {
                            bool clear=true;
                            for(int a=85;a<=325;a+=40)
                            for(int b=-150;b<=150;b+=50)
                                if(terrain.WaterKind(dry+dir*a,z+b)!=0)clear=false;
                            if(!clear)continue;
                        }
                        best=score;
                        result=(new MapPoint(dry,z),dir);
                    }
                    Check(result.inland!=0,"Missing shoreline crossing.");
                    return result;
                }
                MapPoint Outlet()
                {
                    var valleys=world.Shores.Valleys;
                    int best=-1;
                    MapPoint result=default;
                    for(int i=0;i<valleys.Count;i++)
                    {
                        var r=valleys[i];
                        if(r.From<0||r.To<0||atlas.Water[r.From]!=2||atlas.Water[r.To]!=3)continue;
                        int x=r.From%n,z=r.From/n;
                        if(x<20||x>=n-20||z<20||z>=n-20)continue;
                        int count=0;
                        for(int a=-8;a<=8;a++)
                        for(int b=-8;b<=8;b++)
                            if(atlas.Water[r.From+a*n+b]==2)count++;
                        if(count<=best||terrain.WaterKind(r.A.X,r.A.Z)==0||terrain.WaterKind(r.B.X,r.B.Z)==0)continue;
                        var middle=new MapPoint((r.A.X+r.B.X)*.5,(r.A.Z+r.B.Z)*.5);
                        if(!session.WaterCover(middle))continue;
                        best=count;
                        result=middle;
                    }
                    Check(best>=0,"No wet lake-to-river outlet.");
                    return result;
                }
                var bank=Bank(false);
                MapPoint At(double inland,double along=0)=>new(bank.point.X+inland*bank.inland,bank.point.Z+along);
                void Transect(MapPoint crossing,int dir)
                {
                    foreach(int offset in new[]{-95,-48,48,95})
                    {
                        var p=new MapPoint(crossing.X+offset*dir,crossing.Z);
                        float level=terrain.WaterLevel(p.X,p.Z),height=terrain.GroundHeight(p);
                        bool wet=session.WaterCover(p);
                        Debug.Log(FormattableString.Invariant(
                            $"Shore probe {offset}m height={height:F3} level={level:F3} wet={wet}"));
                        Check(terrain.WaterKind(p.X,p.Z)==(offset<0?water:0)&&wet==(offset<0)&&
                            (wet?height<level:session.CanPlaceTownOn(p)),"Shore water or build check at "+offset+"m.");
                    }
                }
                IEnumerator View(string name,MapPoint p,float range,float pitch,float heading,int? inland=null)
                {
                    Call("SetFocus",p.X,p.Z);
                    Write("heading",heading);Write("pitch",pitch);Write("range",range);
                    float height=terrain.Height(p);
                    foreach(int setting in inland.HasValue?new[]{low,high}:new[]{high})
                    {
                        QualitySettings.SetQualityLevel(setting,true);
                        var settle=SettleTerrain();
                        while(settle.MoveNext())yield return settle.Current;
                        Check(terrain.Height(p)==height&&Read<MapPoint>("focus").Equals(p)&&Read<float>("range")==range,
                            "Shore camera or elevation changed at "+name);
                        var profile=world.Coasts.Sample(p.X,p.Z);
                        if(inland==0)Check(session.WaterCover(p),"Dry lake outlet at "+name);
                        else if(inland.HasValue)
                        {
                            Check(profile.Weight>0,"Missing shore survey at "+name);
                            Transect(p,inland.Value);
                        }
                        Debug.Log(FormattableString.Invariant(
                            $"Shore {world.Recipe.Code} {name} X={p.X:F3} Z={p.Z:F3} height={height:F3} pitch={pitch} heading={heading} range={range} quality={QualitySettings.names[setting]} rock={profile.Rock:F2} shelter={profile.Shelter:F2} marsh={profile.Marsh:F2} weight={profile.Weight:F2}"));
                        Shot("shore-"+name+(setting==high?"-ultra":"-low"),true);
                    }
                }
                IEnumerable<IEnumerator> Views()
                {
                    string site=islands?"channel":lakes?"lake":"bay";
                    float heading=bank.inland*62;
                    yield return View(site+"-overview",bank.point,21000,90,0);
                    yield return View(site+"-middle",bank.point,3400,58,heading);
                    yield return View(site+"-close",bank.point,240,37,heading,bank.inland);
                    yield return View(site+"-south",At(0,-28),160,34,heading);
                    yield return View(site+"-north",At(0,28),160,34,heading);
                    if(islands)yield break;
                    if(lakes)
                    {
                        var p=Outlet();
                        yield return View("outlet",p,2600,72,0);
                        yield return View("outlet-close",p,530,54,15,0);
                        yield break;
                    }
                    var headland=Bank(true);
                    yield return View("headland",headland.point,3400,55,headland.inland*68);
                    yield return View("headland-close",headland.point,310,39,headland.inland*68,headland.inland);

                    var pad=At(195);
                    float natural=terrain.GroundHeight(pad);
                    terrain.BeginStroke();
                    terrain.Dab(pad,180,1,4,BrushMode.Flatten,natural+1.5f);
                    terrain.EndStroke();
                    Check(session.BuildRoad(RoadRequest.Between(At(195,-118),At(195,118),null,type:RoadType.LocalStreet)),
                        "Waterfront street rejected.");
                    Check(session.PlaceIndustry(At(165),IndustryKind.Factory),"Waterfront factory rejected.");
                    var lot=terrain.Towns.Workplaces[0].site.Point;
                    int roads=terrain.Roads.Roads.Count;
                    float grade=terrain.GroundHeight(pad),floor=terrain.Height(lot);
                    Check(roads>0&&grade>natural+1&&!session.WaterCover(lot),"Waterfront grading failed.");
                    yield return View("waterfront",At(112),470,47,heading);
                    // Preserve the solver pages created by grading the lot.
                    var saved=terrain.CreateSave(Read<WaterWorld>("water").CaptureSave());
                    session.LoadSave(TerrainMap.ParseSave(saved,terrain));
                    session.SetSimulationSpeed(0);
                    Check(terrain.Roads.Roads.Count==roads&&terrain.Towns.Workplaces.Count==1,
                        $"Waterfront road count {roads} to {terrain.Roads.Roads.Count}, lots {terrain.Towns.Workplaces.Count}.");
                    var restored=terrain.Towns.Workplaces[0].site.Point;
                    Debug.Log($"Shore reload X {lot.X:R} to {restored.X:R}, Z {lot.Z:R} to {restored.Z:R}, "+
                        $"grade {grade:R} to {terrain.GroundHeight(pad):R}, floor {floor:R} to {terrain.Height(restored):R}, roads {roads}.");
                    Check(Math.Abs(restored.X-lot.X)<.001&&Math.Abs(restored.Z-lot.Z)<.001,"Waterfront factory moved.");
                    Check(Math.Abs(terrain.GroundHeight(pad)-grade)<.001&&Math.Abs(terrain.Height(restored)-floor)<.001,
                        "Waterfront grade changed on reload.");
                    Check(!session.WaterCover(restored),"Waterfront lot flooded on reload.");
                    Transect(bank.point,bank.inland);
                    yield return View("reloaded",At(112),470,47,heading);
                }
                foreach(var view in Views())
                    while(view.MoveNext())yield return view.Current;
                QualitySettings.SetQualityLevel(original,true);
            }
            IEnumerator MaterialSweep(GeneratedWorld world)
            {
                var session=Read<TerrainSession>("session");
                var terrain=Read<TerrainMap>("map");
                Read<TerrainTiles>("tiles").HideForest=true;
                session.SetSimulationSpeed(0);
                Write("contours",false);
                Call("SelectArea",(object)null);
                int quality=QualitySettings.GetQualityLevel();
                int high=Array.IndexOf(QualitySettings.names,"Ultra");
                int medium=Array.IndexOf(QualitySettings.names,"Medium");
                Check(medium>=0&&high>=0,"Missing graphics quality settings.");

                // Shoot the same physical site at both quality levels. Suppress
                // just the tree mesh, leaving stone and other ground details.
                IEnumerator View(string name,MapPoint p,float heading,float pitch,float range)
                {
                    Call("SetFocus",p.X,p.Z);
                    Write("heading",heading);Write("pitch",pitch);Write("range",range);
                    float elevation=terrain.Height(p),soil=terrain.Fertility(p);
                    var survey=terrain.Suitability.At(p.X,p.Z);
                    foreach(int setting in new[]{high,medium})
                    {
                        QualitySettings.SetQualityLevel(setting,true);
                        var settle=SettleTerrain();
                        while(settle.MoveNext())yield return settle.Current;
                        Check(Visible(11)&&Read<MapPoint>("focus").Equals(p)&&Read<float>("range")==range,
                            "Material camera did not settle at "+name);
                        Check(terrain.Height(p)==elevation&&terrain.Fertility(p)==soil&&
                            terrain.Suitability.At(p.X,p.Z).Equals(survey),"Graphics changed ground or survey at "+name);
                        var rendered=Read<TerrainTiles>("tiles");
                        Check(rendered.GroundTriangles<=(setting==high?95000:42000),"Ground detail exceeded its triangle limit.");
                        if(name is "patch" or "stone" or "sediment")
                            Check(rendered.GroundInstances>0,"No nearby ground objects at "+name);
                        Debug.Log(FormattableString.Invariant(
                            $"Material {name} {world.Recipe.Code} X={p.X:F3} Z={p.Z:F3} height={elevation:F3} grade={survey.Grade:F2} soil={soil:F2} quality={setting} instances={rendered.GroundInstances} triangles={rendered.GroundTriangles}"));
                        Shot("material-"+name+(setting==high?"-ultra":"-medium"),true);
                    }
                }

                IEnumerable<IEnumerator> Views()
                {
                    if(world.Recipe.type=="MT")
                    {
                        var face=new MapPoint(142437.81,229127.96);
                        Check(terrain.Suitability.At(face.X,face.Z).Grade>45,"Missing steep rock face.");
                        yield return View("cliff",face,-61,31,610);
                        yield return View("talus",new MapPoint(face.X+69,face.Z-15),-57,26,162);
                        yield return View("stone",new MapPoint(face.X+69,face.Z-15),-57,26,55);
                        yield break;
                    }
                    if(world.Recipe.type=="RV")
                    {
                        var bar=new MapPoint(446744.99,725292.24);
                        Check(terrain.WaterKind(bar.X,bar.Z)==0&&terrain.WaterKind(bar.X-20,bar.Z+28)==3,
                            "Missing inside bank or waterline.");
                        yield return View("terrace",bar,51,42,565);
                        yield return View("bar",bar,51,29,150);
                        yield return View("sediment",bar,51,29,44);
                        yield break;
                    }

                    var field=new MapPoint(1758.5*world.CellSize,1833.5*world.CellSize);
                    Check(terrain.Height(field)<terrain.Height(new MapPoint(field.X,field.Z+300))&&
                        terrain.Height(field)<terrain.Height(new MapPoint(field.X,field.Z-300)),"Missing swale.");
                    yield return View("swale",field,68,31,630);
                    yield return View("grass",field,68,31,145);
                    yield return View("patch",field,68,31,43);
                    // Pan through the boundary of two fully refined tiles.
                    var seam=new MapPoint(1759*world.CellSize,field.Z);
                    yield return View("seam-west",new MapPoint(seam.X-19,seam.Z),0,62,134);
                    yield return View("seam-east",new MapPoint(seam.X+19,seam.Z),0,62,134);

                    // Grade a building site in the first surveyed city, lay a
                    // paved street and let the normal founding rules place homes.
                    var site=terrain.Jurisdictions.Find("city-0").Label;
                    float natural=terrain.Height(site);
                    terrain.BeginStroke();
                    terrain.Dab(site,173,1,1.5f,BrushMode.Flatten,natural-2.6f);
                    terrain.EndStroke();
                    var street=RoadRequest.Between(new MapPoint(site.X-220,site.Z),
                        new MapPoint(site.X+220,site.Z),null,type:RoadType.LocalStreet);
                    Check(session.BuildRoad(street)&&session.PlaceTown(site),"Failed to build the graded lot.");
                    var home=terrain.Towns.Towns[1].Homes[0].Point;
                    var pad=new MapPoint(home.X,(home.Z+site.Z)*.5);
                    float lot=terrain.Height(home),cut=terrain.GroundHeight(site);
                    Check(cut<natural-2&&terrain.Roads.Roads.Count==1,"Missing graded street.");
                    float heading=home.Z>site.Z?35:215;
                    yield return View("verge",new MapPoint(site.X+147,site.Z),-61,25,63);
                    yield return View("lot",pad,heading,38,114);
                    var saved=terrain.CreateSave(null);
                    session.LoadSave(TerrainMap.ParseSave(saved,terrain));
                    session.SetSimulationSpeed(0);
                    Check(terrain.GroundHeight(site)==cut&&terrain.Height(home)==lot&&terrain.Roads.Roads.Count==1&&
                        terrain.Towns.Towns[1].Homes[0].Point.Equals(home),"Reload changed the graded lot.");
                    yield return View("reloaded",pad,heading,38,114);
                }
                try
                {
                    foreach(var view in Views())
                        while(view.MoveNext())yield return view.Current;
                }
                finally {Read<TerrainTiles>("tiles").HideForest=false;QualitySettings.SetQualityLevel(quality,true);}
            }
            IEnumerator DetailSweep(GeneratedWorld world,bool valley)
            {
                Read<TerrainSession>("session").SetSimulationSpeed(0);
                var terrain=Read<TerrainMap>("map");
                var tiles=Read<TerrainTiles>("tiles");
                var camera=Read<Camera>("cameraView");
                var scenery=workshop.transform.Find("Streamed terrain tiles");
                // Keep the same sightline in both versions. Quarter-cell
                // coordinates are vertices of every grid in this sweep.
                MapPoint At(double x,double z)=>new(x*world.CellSize,z*world.CellSize);
                var site=world.Recipe.type=="PL"?At(1758.5,1833.5):At(1390.5,734.5);
                MapPoint channel=default;
                float heading=45,level=0,bed=0;
                if(valley)
                {
                    (site,channel,heading)=world.Recipe.type switch
                    {
                        // Tributary mouth, mountain gorge and lake outflow.
                        "RV"=>(At(979.25,923),At(979.5,923),12f),
                        "MT"=>(At(1326.25,1190),At(1326.75,1190.25),337f),
                        "GL"=>(At(1771,279.25),At(1770.75,279.75),40f),
                        _=>throw new InvalidOperationException("No valley capture for this preset.")
                    };
                    bed=terrain.Height(channel);
                    Check(terrain.WaterAt(channel.X,channel.Z,out level)==3&&bed<level,"Expected a submerged river bed.");
                    Debug.Log(FormattableString.Invariant(
                        $"Valley probe X={channel.X:F6} Z={channel.Z:F6} bed={bed:F4} water={level:F4}"));
                }
                float height=terrain.Height(site);
                var surveyAtSite=terrain.Suitability.At(site.X,site.Z);
                Check(terrain.World==world&&terrain.WaterKind(site.X,site.Z)==0&&!surveyAtSite.Wet&&
                    terrain.Roads.Roads.Count==0,"Terrain comparison needs a dry, ungraded site.");
                string label=valley?"Valley":"Detail";
                Debug.Log(FormattableString.Invariant(
                    $"{label} sweep {world.Recipe.Code} X={site.X:F6} Z={site.Z:F6} heading={heading} height={height:F4} grade={surveyAtSite.Grade:F3}"));
                Write("heading",heading);
                Transform propertyTile=null;
                var views=valley?new[]{
                    ("basin",16800f,56f,8),("bend",6900f,40f,4),
                    ("reach",3900f,34f,2),("bank",1100f,26f,1),("shore",500f,22f,1),
                    ("away",16800f,56f,8),("return",500f,22f,1)
                }:new[]{
                    ("county",16500f,55f,8),("district",6600f,36f,4),
                    ("hillside",3200f,27f,2),("field",500f,21f,1),("property",110f,18f,1),
                    ("away",16500f,55f,8),("return",110f,18f,1)};
                foreach(var (name,range,pitch,step) in views)
                {
                    var point=name=="away"?new MapPoint(site.X-50000,site.Z-50000):site;
                    Call("SetFocus",point.X,point.Z);
                    Write("range",range);Write("pitch",pitch);
                    var settle=SettleTerrain();
                    while(settle.MoveNext())yield return settle.Current;
                    var audit=tiles.DiagnosticState(GeometryUtility.CalculateFrustumPlanes(camera));
                    Check(terrain.Height(site)==height&&terrain.Suitability.At(site.X,site.Z).Equals(surveyAtSite),
                        "Changing the camera changed the ground or site survey at "+name);
                    if(valley)
                        Check(terrain.WaterAt(channel.X,channel.Z,out var water)==3&&water==level&&terrain.Height(channel)==bed,
                            "Changing the camera moved the river at "+name);
                    if(name=="away")
                    {
                        Check(!propertyTile||!propertyTile.gameObject.activeInHierarchy,"Property tile stayed active after leaving.");
                        continue;
                    }
                    // Check vertices on the visible meshes independently of the map query.
                    void CheckMesh(MapPoint pointToTest,float elevation,string layer)
                    {
                        int sx=(int)(pointToTest.X/TerrainMap.Spacing),sz=(int)(pointToTest.Z/TerrainMap.Spacing);
                        var tile=Array.Find(audit.tiles,t=>sx>=t.sampleX&&sz>=t.sampleZ&&
                            sx<t.sampleX+TerrainMap.TileResolution*t.step&&sz<t.sampleZ+TerrainMap.TileResolution*t.step);
                        Check(tile.step==step,$"{name} {layer} expected step {step}, got {tile.step}.");
                        string key=$"Terrain {tile.level} / {tile.sampleX} / {tile.sampleZ}";
                        Transform active=null;
                        foreach(Transform node in scenery)
                            if(node.gameObject.activeInHierarchy&&node.name==key){active=node;break;}
                        Check(active,"Missing active "+key);
                        var mesh=active.Find(layer)?.GetComponent<MeshFilter>().sharedMesh;
                        Check(mesh,"Missing "+layer+" on "+key);
                        int index=(sz-tile.sampleZ)/step*(TerrainMap.TileResolution+1)+(sx-tile.sampleX)/step;
                        var vertex=active.TransformPoint(mesh.vertices[index]);
                        var expected=pointToTest.RelativeTo(Read<MapPoint>("origin"),elevation);
                        Check((vertex-expected).sqrMagnitude<.0001f,$"{name} {layer} rendered {vertex}, expected {expected}.");
                        if(pointToTest.X!=site.X||pointToTest.Z!=site.Z)return;
                        if(name is "property" or "shore")propertyTile=active;
                        Debug.Log($"{label} {name} range={range} pitch={pitch} level={tile.level} step={step} meshHeight={vertex.y:F4}");
                    }
                    CheckMesh(site,height,"Land");
                    if(valley)
                    {
                        CheckMesh(channel,bed,"Land");
                        CheckMesh(channel,level,"Water");
                    }
                    Shot((valley?"valley-":"detail-")+name,true);
                }
            }
            try
            {
                Check(workshop&&Read<TerrainMap>("map")==null,"Expected title screen.");
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-labSmoke")>=0)
                {
                    var run=LabSmoke(workshop,target,Shot);
                    while(run.MoveNext())yield return run.Current;
                    yield break;
                }
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-blockSmoke")>=0)
                {
                    var run=BlockSmoke(workshop,Shot);
                    while(run.MoveNext())yield return run.Current;
                    yield break;
                }
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-measureSmoke")>=0)
                {
                    var run=MeasureSmoke(workshop,target,Shot);
                    while(run.MoveNext())yield return run.Current;
                    yield break;
                }
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-fringeSmoke")>=0)
                {
                    var run=FringeSmoke(workshop,Shot);
                    while(run.MoveNext())yield return run.Current;
                    yield break;
                }
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-landmarkSmoke")>=0)
                {
                    Write("openWorkshop",true);
                    while(Read<TerrainMap>("map")==null)yield return null;
                    var terrain=Read<TerrainMap>("map");
                    var session=Read<TerrainSession>("session");
                    session.SetSimulationSpeed(0);
                    session.SetAutomaticFarms(false);
                    terrain.Towns.RuralEnabled=false;
                    double mid=TerrainMap.Extent*.5;
                    MapPoint At(double x,double z)=>new(TerrainMap.ShoreX(mid)+21500+x,mid+8000+z);
                    terrain.BeginStroke();terrain.Dab(At(0,0),700,1,7,BrushMode.Flatten,100);terrain.EndStroke();
                    Check(session.BuildRoad(RoadRequest.Between(At(-550,0),At(550,0),null,type:RoadType.LocalStreet)),
                        "Landmark street failed.");
                    void Look(MapPoint p,float distance,float tilt,float yaw)
                    {
                        Call("SetFocus",p.X,p.Z);
                        Write("range",distance);Write("pitch",tilt);Write("heading",yaw);
                    }
                    Look(At(0,42),260,63,0);
                    for(int i=0;i<65;i++)yield return null;
                    void Press(Vector2 p)
                    {
                        Check((bool)Call("OnFixedInterface",p),"Unprotected landmark control.");
                        PaintHud(workshop,target,p*Read<float>("uiScale"));
                        Call("Layout");
                    }
                    Call("Layout");
                    var toolbar=Read<Rect>("toolbar");
                    Press(new Vector2(toolbar.x+TerrainWorkshop.TabWidth*3.5f,toolbar.center.y));
                    var strip=Read<Rect>("contextRow");
                    Press(new Vector2(strip.xMax-84,strip.center.y));
                    Check(Read<object>("cityTool").ToString()=="OneWorldTradeCenter","Landmark button failed.");
                    Write("noticeUntil",0f);
                    Call("ReadProperty",At(0,40),false);
                    Check(Read<LineRenderer>("ring").enabled&&Read<string>("industryError")==null&&
                        terrain.Towns.Workplaces.Count==0,"Landmark preview failed.");
                    Shot("landmark-button");
                    Call("ReadProperty",At(0,40),true);
                    Check(terrain.Towns.Workplaces.Count==1&&terrain.Towns.Workplaces[0].kind==IndustryKind.OneWorldTradeCenter,
                        "Button placed the wrong model.");
                    Press(new Vector2(strip.x+55,strip.center.y));
                    var towerSite=terrain.Towns.Workplaces[0].site;
                    Look(new MapPoint(towerSite.x+257.5,towerSite.z+446),1380,29,30);
                    for(int i=0;i<100;i++)yield return null;
                    var tower=GameObject.Find("One World Trade Center(Clone)");
                    Check(tower&&tower.activeInHierarchy&&Mathf.Abs(tower.GetComponent<MeshRenderer>().bounds.size.y-546.2f)<.02f&&
                        Vector3.Dot(tower.transform.forward,Vector3.back)>.99f,"Incorrect landmark scale or orientation.");
                    int indices=0;
                    foreach(var part in tower.GetComponentsInChildren<MeshFilter>())indices+=(int)part.sharedMesh.GetIndexCount(0);
                    Check(indices==1998*3,"Landmark tower and plaza must remain under 2,000 triangles.");
                    Shot("landmark-skyline",true);
                    Look(towerSite.Point,185,24,18);
                    for(int i=0;i<50;i++)yield return null;
                    Shot("landmark-plaza",true);
                    yield break;
                }
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-ruralSmoke")>=0)
                {
                    var run=RuralSmoke(workshop,target,Shot);
                    while(run.MoveNext())yield return run.Current;
                    yield break;
                }
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-ranchSmoke")>=0)
                {
                    Write("openWorkshop",true);
                    while(Read<TerrainMap>("map")==null)yield return null;
                    var ranchMap=Read<TerrainMap>("map");
                    var session=Read<TerrainSession>("session");
                    session.SetSimulationSpeed(0);
                    session.SetAutomaticFarms(false);
                    var ranchCity=ranchMap.Jurisdictions.Find("kingsford");
                    var ranchSite=new MapPoint(ranchCity.Label.X+1500,ranchCity.Label.Z);
                    ranchMap.BeginStroke();ranchMap.Dab(ranchSite,950,1,1.5f,BrushMode.Flatten,160);ranchMap.EndStroke();
                    Check(session.BuildRoad(RoadRequest.Between(new MapPoint(ranchSite.X,ranchSite.Z-720),
                        new MapPoint(ranchSite.X,ranchSite.Z+720),null,type:RoadType.LocalStreet)),"Ranch street failed.");
                    Check(session.PlaceTown(ranchSite),"Could not found the ranch neighborhood.");
                    var neighborhood=ranchMap.Towns.Towns[1];
                    for(int tick=1;tick<=24;tick++)
                        ranchMap.Towns.Advance(session.Clock.Seconds+tick*5.1,_=>false);
                    var homes=neighborhood.Homes;
                    int count=0,chosen=-1;
                    var designs=new HashSet<int>();
                    for(int i=0;i<homes.Count;i++)
                    {
                        var parcel=homes[i].parcel;
                        if(parcel.ranchId==0)continue;
                        count++;
                        designs.Add(parcel.ranchId);
                        var spec=RanchCatalog.Get(parcel.ranchId);
                        HousingCheck.VerifyReservation(homes[i]);
                        if(chosen<0||spec.DriveWidth>RanchCatalog.Get(homes[chosen].parcel.ranchId).DriveWidth)chosen=i;
                    }
                    Check(count>0&&designs.Count>1,"Expected multiple ranches on a suburban street.");
                    var hero=homes[chosen];
                    var ranch=RanchCatalog.Get(hero.parcel.ranchId);
                    Write("selectedTown",0);
                    Call("SetFocus",hero.x,hero.z);
                    Write("range",43f);Write("pitch",24f);Write("heading",hero.heading+195f);
                    for(int i=0;i<120;i++)yield return null;
                    var instances=workshop.GetComponentsInChildren<LODGroup>();
                    Check(instances.Length==count,$"Expected {count} ranches but found {instances.Length}.");
                    foreach(var instance in instances)
                    {
                        Check(instance.lodCount==3&&instance.transform.lossyScale==Vector3.one,
                            "Ranch lost its detail levels or changed scale.");
                        foreach(var lod in instance.GetLODs())
                            foreach(var mat in lod.renderers[0].sharedMaterials)
                                Check(mat&&mat.shader.isSupported&&mat.mainTexture,"Missing ranch material.");
                    }
                    Shot("ranch-street",true);
                    Write("range",260f);Write("pitch",55f);Write("heading",15f);
                    for(int i=0;i<70;i++)yield return null;
                    Shot("ranch-town",true);
                    Write("range",600f);
                    for(int i=0;i<55;i++)yield return null;
                    Shot("ranch-city",true);
                    var decision=new TownGrowthDecision{townId=neighborhood.Id,action="Added density",
                        homeIndex=chosen,review=neighborhood.LastDecision.review+1};
                    ranchMap.Towns.ReceiveGrowth(decision,new TownHome{type=HousingType.Duplex},false);
                    for(int i=0;i<15;i++)yield return null;
                    Check(neighborhood.Homes[chosen].parcel.ranchId==0&&workshop.GetComponentsInChildren<LODGroup>().Length==count-1,
                        "A density upgrade left a duplicate house.");
                    Debug.Log($"Ranch street tested {count} full-size homes and {designs.Count} designs, including {ranch.Name}.");

                    // Replace the random selection with a deterministic survey
                    // so even rare designs are drawn using the real TownView.
                    var street=HousingCheck.Street(ranchMap.Roads.Roads[1]);
                    ranchMap.Towns.Receive(street);
                    Write("range",44f);Write("pitch",28f);
                    foreach(var sample in street.homes)
                    {
                        string name=RanchCatalog.Get(sample.parcel.ranchId).Name;
                        if(name is not ("C01" or "R05" or "T04" or "M01"))continue;
                        Call("SetFocus",sample.x,sample.z);
                        Write("heading",sample.heading+193f);
                        for(int i=0;i<60;i++)yield return null;
                        Shot("ranch-"+name,true);
                    }
                    var visible=new HashSet<Mesh>();
                    foreach(var group in workshop.GetComponentsInChildren<LODGroup>())
                    {
                        Check(group.lodCount==3&&group.transform.lossyScale==Vector3.one,"Unexpected housing instance.");
                        Check(visible.Add(group.GetLODs()[0].renderers[0].GetComponent<MeshFilter>().sharedMesh),
                            "A duplicate detached home remained after replacing the street.");
                    }
                    for(int id=1;id<=RanchCatalog.Count;id++)
                    {
                        var expected=HousingCheck.Prefab(id).GetComponent<LODGroup>().GetLODs()[0];
                        Check(visible.Remove(expected.renderers[0].GetComponent<MeshFilter>().sharedMesh),
                            "No unique instance of "+RanchCatalog.Get(id).Name);
                    }
                    Check(visible.Count==0,"A replaced house remained active.");
                    Debug.Log($"Verified all {street.homes.Length} designs on their example lots.");
                    yield break;
                }
                if(survey&&SurveyReplay.Requested)
                {
                    var replay=SurveyReplay.Run(workshop,name=>Shot("land-replay-"+name));
                    while(replay.MoveNext())yield return replay.Current;
                    yield break;
                }
                Call("OpenWorldSetup");
                bool cityBoundary=Array.IndexOf(Environment.GetCommandLineArgs(),"-cityBoundarySmoke")>=0;
                if(cityBoundary||Array.IndexOf(Environment.GetCommandLineArgs(),"-boundarySmoke")>=0)
                {
                    // Replay the original reports at 2560 x 1385. Use -boundaryCode
                    // to compare the same cameras with a previous version.
                    var args=Environment.GetCommandLineArgs();
                    int option=Array.IndexOf(args,"-boundaryCode");
                    string code=option>=0&&option+1<args.Length?args[option+1]:
                        cityBoundary?"PCW13-MT-522876-50-50-50-50-R":"PCW10-CO-731946-50-50-50-50-300-04-R";
                    Check(WorldRecipe.TryParse(code,out var recipe),"Invalid boundary survey code.");
                    Write("draft",recipe);
                    Call("RequestPreview",true);
                    while(!Ready())yield return null;
                    var world=Accept();
                    while(Read<object>("roadPlan")!=null)yield return null;
                    Check(Read<string>("roadPlanError")==null,"Road generation failed for "+code);
                    while(Read<TerrainMap>("map")?.World!=world)yield return null;
                    Read<TerrainSession>("session").SetSimulationSpeed(0);
                    Check(!Read<TerrainSession>("session").AutomaticFarmsEnabled,"New world started with automatic farms on.");
                    var lines=Read<JurisdictionOverlay>("boundaries");
                    Check(lines.Visible&&lines.StateLines&&lines.SettlementLines,"Expected all three boundary layers.");
                    var stream=Read<TerrainTiles>("tiles");
                    int shot=0;
                    if(cityBoundary)
                    {
                        Write("contours",true);
                        Call("SelectArea",(object)null);
                        Check((int)Call("ActiveLayerCount")==4,"Expected contour lines and the three boundary layers.");
                    }
                    // The camera target need not lie inside the city. Identify
                    // each original site by its surveyed center on the atlas.
                    (string county,int u,int v,double x,double z,float range,float pitch,float heading)[] views=cityBoundary?new[]{
                        ((string)null,748,847,294007.82082596375,333169.85096532106,2562.58f,68.49001f,-140.16496f),
                        (null,591,905,232510.4852778013,355707.2893436551,1998.8124f,58.365017f,-41.329914f),
                        (null,433,869,170350.82197728707,341258.6971424222,3285.3591f,58.365017f,-41.329914f),
                        (null,347,897,136663.49995890213,352663.9005070329,2562.58f,58.365017f,-41.329914f),
                        (null,414,1189,162936.51063118828,467397.619426772,948.54016f,74.02502f,2.2301111f),
                        (null,383,1226,150535.45026989235,481736.8773537129,1559.0731f,74.02502f,2.2301111f),
                        (null,333,1281,131133.79693164257,503445.908975848,2562.5789f,77.80496f,-21.199902f),
                        (null,1744,1332,685659.8146385136,523661.7423431957,1998.8114f,56.609978f,-110.13494f)
                    }:new[]{
                        ("Sebastian",0,0,550659.74227,127324.45977,5399.9976f,83.970016f,-91.16004f),
                        ("Sebastian",0,0,516268.52662,170103.49346,3285.3584f,83.970016f,-91.16004f),
                        ("Sebastian",0,0,524750.29150,194365.54900,6923.0742f,83.970016f,-91.16004f),
                        ("Sarasota",0,0,544366.18959,236676.36941,11379.1494f,89.10002f,61.95997f),
                        ("Clare",0,0,549045.65499,335080.65090,8875.7363f,52.245014f,254.35001f),
                        ("Pickett",0,0,594091.04375,490500.59469,18703.4004f,73.17003f,282.73022f)};
                    foreach(var view in views)
                    {
                        string name=view.county+" County";
                        if(cityBoundary)
                        {
                            var center=new MapPoint((view.u+.5)*world.CellSize,(view.v+.5)*world.CellSize);
                            var original=world.Counties.CityAt(center);
                            var terrain=Read<TerrainMap>("map");
                            Check(original!=null&&original.Label.Equals(center)&&terrain.Jurisdictions.CityAt(center)==original&&
                                terrain.Towns.InArea(original.Id)==null&&lines.Selected==null,
                                "Missing original city limit at camera "+(shot+1));
                            name=original.Name;
                            Debug.Log($"City boundary {shot+1} in {code} is {name} ({original.Id}).");
                        }
                        else
                        {
                            foreach(var area in world.Counties.Areas)
                                if(!area.IsCity&&area.Name==name){Call("SelectArea",area.Id);break;}
                            Check(lines.Selected?.Name==name,"Missing selected county: "+name);
                        }
                        Call("SetFocus",view.x,view.z);
                        Write("heading",view.heading);
                        Write("pitch",view.pitch);
                        Write("range",view.range);
                        int quiet=0;
                        for(int i=0;i<360&&quiet<5;i++)
                        {
                            yield return null;
                            quiet=stream.LastMeshBuildCount==0?quiet+1:0;
                        }
                        Check(Visible(9)&&Read<float>("range")==view.range,"Camera did not settle in "+name);
                        Shot((cityBoundary?$"city-boundary-pcw{recipe.version}-":"boundary-")+(++shot));
                    }
                    yield break;
                }
                bool governmentSmoke=Array.IndexOf(Environment.GetCommandLineArgs(),"-governmentSmoke")>=0;
                bool seatSmoke=governmentSmoke||Array.IndexOf(Environment.GetCommandLineArgs(),"-seatSmoke")>=0;
                if(seatSmoke||Array.IndexOf(Environment.GetCommandLineArgs(),"-automaticSmoke")>=0)
                {
                    bool roads=governmentSmoke?Array.IndexOf(Environment.GetCommandLineArgs(),"-manual")<0:
                        Array.IndexOf(Environment.GetCommandLineArgs(),"-withRoads")>=0;
                    // Retain the Phase 4 replay alongside the new terrain-following city limits.
                    string code=(seatSmoke?"PCW13-RV-004812-84-36-67-50":"PCW11-CO-731946-50-50-50-50")+(roads?"-R":"");
                    string suffix=roads?"regional":"manual";
                    Write("seedEntry",code);
                    Call("LoadSeedEntry");
                    while(!Ready())yield return null;
                    var nation=PreviewWorld();
                    Check(nation.Recipe.Code==code,"The original code did not reach the preview.");
                    CheckAutomaticSurvey(nation);
                    Shot((governmentSmoke?"gov-overview-":seatSmoke?"seat-overview-":"automatic-overview-")+suffix);
                    var district=nation.Counties.Find("county-0");
                    JurisdictionMap.Area neighbor=null;
                    if(seatSmoke)
                    {
                        // Potsdam has a narrow tributary that previously slipped
                        // between two height probes and split the survey outline.
                        foreach(var candidate in nation.Counties.Areas)
                        {
                            if(!candidate.IsCountySeat||candidate.Name!="Potsdam")continue;
                            var county=nation.Counties.Find(candidate.CountyId);
                            foreach(var related in nation.Counties.RelatedAreas(county))
                            {
                                if(related.IsCountySeat||related.CountyId!=county.Id)continue;
                                district=county;
                                neighbor=related;
                                break;
                            }
                        }
                        Check(neighbor!=null,"Missing a riverside seat with a neighboring settlement.");
                    }
                    var seat=nation.Counties.SeatOf(district);
                    Call("FilterPreview",district.Id);
                    float scale=Read<float>("uiScale"),w=Screen.width/scale,h=Screen.height/scale;
                    Rect chart=TerrainWorkshop.PreviewChart(w,h);
                    PaintHud(workshop,target,new Vector2((chart.xMax+w)*.5f,529+(h-750)*.75f)*scale);
                    Check(seat!=null&&Read<JurisdictionMap.Area>("previewStart")==seat,"Could not choose the surveyed seat.");
                    Check(Accept()==nation,"Creation replaced the selected survey.");
                    while(Read<object>("roadPlan")!=null)yield return null;
                    Check(Read<string>("roadPlanError")==null,"Regional generation failed for "+code);
                    while(Read<TerrainMap>("map")==null)yield return null;
                    var built=Read<TerrainMap>("map");
                    var live=Read<TerrainSession>("session");
                    live.SetSimulationSpeed(0);
                    Check(built.World==nation&&built.StarterRoadsInitialized==roads&&(built.Roads.Roads.Count>0)==roads&&
                        Read<MapPoint>("focus").Equals(seat.Label),"World settings or starting point changed during creation.");
                    int seats=0;
                    foreach(var seatArea in built.Jurisdictions.Areas)
                    {
                        if(!seatArea.IsCountySeat)continue;
                        seats++;
                        Check(built.Jurisdictions.CountyAt(seatArea.Label)?.Id==seatArea.CountyId&&
                            nation.States.StateAt(seatArea.Label)==nation.States.StateFor(seatArea),"Wrong seat owner for "+seatArea.Name);
                    }
                    Check(seats==nation.Recipe.counties,"The playable map lost county seats.");
                    if(governmentSmoke)
                    {
                        Check(!live.AutomaticFarmsEnabled,"Automatic farms started enabled.");
                        while(!Visible(TerrainMap.Depth-2))yield return null;
                        Call("InspectGovernment",seat.Label);
                        for(int i=0;i<24;i++)yield return null;
                        var seatAddress=Read<GovernmentSurvey.Address>("surveyAddress");
                        Check(seatAddress.City?.Id==seat.Id&&seatAddress.Town==null&&seatAddress.Authority==district.Name&&
                            seatAddress.Provider==district.Name,"A surveyed seat already governs its properties.");
                        Shot("gov-surveyed-"+suffix);
                    }
                    else if(seatSmoke)
                    {
                        Check(!live.AutomaticFarmsEnabled&&built.Towns.InArea(seat.Id)==null,
                            "Surveying a county started farms or developed the seat.");
                        while(!Visible(TerrainMap.Depth-2))yield return null;
                        Call("ChooseTab",3);
                        PaintHud(workshop,target);
                        void PickSeatRow(float x,float y)=>PaintHud(workshop,target,
                            (Read<Rect>("inspector").position+new Vector2(x,y))*Read<float>("uiScale"));
                        PickSeatRow(194,21);
                        yield return null;
                        Check(Read<bool>("seatDirectory")&&Read<IList>("countySeats").Count==seats,
                            "A seat is missing from the directory.");
                        Call("FilterCountySeats",district.Name);
                        Shot("seat-directory-"+suffix);
                        PickSeatRow(204,111);
                        Call("CollapseTools");
                        Check(Read<JurisdictionOverlay>("boundaries").Selected?.Id==seat.Id&&Read<int>("selectedTown")==0,
                            "A surveyed county seat must open as an undeveloped site.");
                        for(int i=0;i<60;i++)yield return null;
                        Shot("seat-surveyed-"+suffix);
                        Call("ToggleLandSurvey");
                        Call("PinSurvey",seat.Label);
                        Call("UpdateLandSurvey");
                        Check(Read<string>("surveyPlace")=="Surveyed site","Empty site marked as developed.");
                        Call("ToggleLandSurvey");
                    }
                    Check(live.PlaceTown(seat.Label),"Could not found "+seat.Name);
                    var town=built.Towns.InArea(seat.Id);
                    Check(town!=null&&town.Residents>0&&town.ResidentsByCounty.TryGetValue(district.Id,out int residents)&&
                        town.Residents==residents,"The new town's residents belong to the wrong county.");
                    if(governmentSmoke)
                    {
                        var run=GovernmentSmoke(workshop,target,Shot,built,seat,district,roads,suffix);
                        while(run.MoveNext())yield return run.Current;
                        yield break;
                    }
                    if(seatSmoke)
                    {
                        Call("VisitSettlement",seat);
                        Check(Read<int>("selectedTown")==town.Id&&town.Limits.IsCountySeat&&
                            built.Jurisdictions.SeatOf(district)?.Id==seat.Id,"Founding changed the county seat.");
                        for(int i=0;i<30;i++)yield return null;
                        Shot("seat-founded-"+suffix);
                        Call("SetFocus",town.Center.X,town.Center.Z);
                        Write("range",330f);
                        Write("pitch",46f);
                        for(int i=0;i<90;i++)yield return null;
                        Shot("seat-homes-"+suffix);
                        Call("SelectArea",district.Id);
                        Call("SetFocus",district.Label.X,district.Label.Z);
                        Write("range",1.35f*(float)Math.Max(district.maxX-district.minX,district.maxZ-district.minZ));
                        Write("pitch",83f);
                        for(int i=0;i<56;i++)yield return null;
                        Shot("seat-county-"+suffix);
                        Call("VisitSettlement",neighbor);
                        Check(Read<JurisdictionOverlay>("boundaries").Selected?.Id==neighbor.Id&&
                            built.Towns.InArea(neighbor.Id)==null&&Read<int>("selectedTown")==0,
                            "Founding the seat changed the neighboring site.");
                        for(int i=0;i<70;i++)yield return null;
                        Shot("seat-neighbor-"+suffix);
                        Call("ToggleLandSurvey");
                        Call("PinSurvey",seat.Label);
                        Call("UpdateLandSurvey");
                        Check(Read<string>("surveyPlace")=="Within city limits","Town missing from land survey.");
                        bool openLand=false;
                        for(int offset=1;offset<=12;offset++)
                        {
                            var point=new MapPoint(seat.Label.X+offset*500,seat.Label.Z);
                            if(!district.Contains(point)||built.WaterKind(point.X,point.Z)!=0||
                                built.Jurisdictions.CityAt(point)!=null)continue;
                            Call("SetFocus",point.X,point.Z);
                            Call("PinSurvey",point);
                            Call("UpdateLandSurvey");
                            openLand=Read<string>("surveyPlace")=="Unincorporated";
                            break;
                        }
                        Check(openLand,"Dry land beyond city limits should be unincorporated.");
                        for(int i=0;i<60;i++)yield return null;
                        Shot("seat-rural-"+suffix);
                        yield break;
                    }
                    while(!Visible(TerrainMap.Depth-2))yield return null;
                    Shot("automatic-seat-"+suffix);
                    Call("FitWorld");
                    for(int i=0;i<36;i++)yield return null;
                    Shot("automatic-nation-"+suffix);
                    yield break;
                }
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-denseSmoke")>=0)
                {
                    Write("seedEntry","PCW10-PL-360183-50-50-50-50-299-04");
                    Call("LoadSeedEntry");
                    Call("UpdatePreview");
                    var obsolete=Read<System.Threading.Tasks.Task>("previewTask");
                    var token=Read<System.Threading.CancellationTokenSource>("previewCancel").Token;
                    while(!obsolete.IsCompleted&&obsolete.Status!=System.Threading.Tasks.TaskStatus.Running)yield return null;
                    Check(!obsolete.IsCompleted,"Expected the 299-county worker to be running.");
                    Write("seedEntry","PCW10-PL-360183-50-50-50-50-300-04");
                    Call("LoadSeedEntry");
                    Check(token.IsCancellationRequested,"Loading a new code left the previous survey running.");
                    while(!Ready())yield return null;
                    var nation=PreviewWorld();
                    Check(obsolete.IsCompleted&&nation.Recipe.counties==300&&!nation.Recipe.regionalRoads,"Stale survey shown.");
                    string size=Screen.width+"x"+Screen.height;
                    Shot("dense-"+size);
                    float factor=Read<float>("uiScale"),width=Screen.width/factor,height=Screen.height/factor;
                    var surface=TerrainWorkshop.PreviewChart(width,height);
                    void ClickDense(Vector2 p)=>PaintHud(workshop,target,p*Read<float>("uiScale"));
                    var districts=nation.Counties;
                    JurisdictionMap.Area chosenSeat=null;
                    foreach(int number in new[]{255,256})
                    {
                        var district=districts.Find("county-"+number);
                        chosenSeat=districts.SeatOf(district);
                        Check(chosenSeat!=null&&districts.CountyAt(chosenSeat.Label)==district,"County seat ownership changed.");
                        Call("FilterPreview",district.Id);
                        ClickDense(new Vector2((surface.xMax+width)*.5f,529+(height-750)*.75f));
                        Check(Read<JurisdictionMap.Area>("previewStart")==chosenSeat&&Read<float>("previewZoom")==16,
                            "County finder did not select "+district.Name);
                        var offset=new Vector2((float)(chosenSeat.Label.X/nation.ExtentMetres),(float)(chosenSeat.Label.Z/nation.ExtentMetres))
                            -Read<Vector2>("previewCenter");
                        var pin=surface.center+new Vector2(offset.x,-offset.y)*(surface.width*16);
                        Write("previewStart",null);
                        ClickDense(pin);
                        Check(Read<JurisdictionMap.Area>("previewStart")==chosenSeat,"Wrong marker selected for "+district.Name);
                        while(!(bool)type.GetProperty("HasRegion",flags).GetValue(workshop))
                        {
                            Call("UpdateRegion");
                            Check(!Read<bool>("regionFailed"),"High-resolution county preview failed.");
                            yield return null;
                        }
                        Shot("dense-seat-"+number+"-"+size,hover:pin*factor);
                        Debug.Log($"Preview {district.Id} {district.Name} / {chosenSeat.Name}");
                    }
                    Check(Accept()==nation,"Creation replaced the selected survey.");
                    while(!Visible(TerrainMap.Depth-2))yield return null;
                    Check(Read<MapPoint>("focus").Equals(chosenSeat.Label),"Opening camera missed the chosen seat.");
                    var bar=Read<Rect>("toolbar");
                    ClickDense(new Vector2(bar.x+TerrainWorkshop.TabWidth*3.5f,bar.center.y));
                    yield return null;
                    ClickDense(Read<Rect>("inspector").position+new Vector2(194,21));
                    yield return null;
                    Check(Read<bool>("seatDirectory")&&Read<IList>("countySeats").Count==300,"Incomplete county directory.");
                    Shot("dense-directory-"+size);
                    foreach(int number in new[]{255,256})
                    {
                        var district=districts.Find("county-"+number);
                        var targetSeat=districts.SeatOf(district);
                        Call("FilterCountySeats",district.Name);
                        ClickDense(Read<Rect>("inspector").position+new Vector2(204,111));
                        yield return null;
                        Check(Read<JurisdictionOverlay>("boundaries").Selected?.Id==targetSeat.Id&&
                            Read<MapPoint>("focus").Equals(targetSeat.Label),"Directory opened the wrong seat for "+district.Name);
                        Call("SelectArea",(object)null);
                        yield return null;
                    }
                    Call("CollapseTools");
                    Call("FitWorld");
                    for(int i=0;i<10;i++)yield return null;
                    Shot("dense-nation-"+size);
                    yield break;
                }
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-setupSmoke")>=0)
                {
                    int initialSeed=Read<WorldRecipe>("draft").seed;
                    Call("DisposeWorldSetup");
                    Call("OpenWorldSetup");
                    var original=Read<WorldRecipe>("draft");
                    Check(original.seed!=initialSeed&&original.seed>=0&&original.seed<=999999,
                        "Opening New world repeated the starting seed.");
                    Debug.Log($"Fresh opening seeds {initialSeed:D6}, {original.seed:D6}");
                    while(!Ready())yield return null;
                    Check(original.version==WorldRecipe.CurrentVersion&&original.ExtentMiles==500&&original.regionalRoads,
                        "Unexpected new world defaults.");
                    var opening=PreviewWorld();
                    CheckAutomaticSurvey(opening);
                    string suffix=Screen.width+"x"+Screen.height;
                    Shot("setup-"+suffix);
                    float scale=Read<float>("uiScale"),w=Screen.width/scale,h=Screen.height/scale;
                    Rect chart=TerrainWorkshop.PreviewChart(w,h);
                    Check(chart.width==chart.height&&chart.x>=310&&w-chart.xMax>=269&&chart.y>=0,
                        "World setup inspectors or preview cropped.");
                    float right=(chart.xMax+w)*.5f;
                    float summary=Mathf.Min(340,w-chart.xMax-(w-chart.xMax<281?30:40));
                    float controls=Mathf.Min(398,chart.x-(chart.x<323?30:40));
                    void Click(float x,float y)=>PaintHud(workshop,target,new Vector2(x,y)*scale);
                    float layer=281+(h-750)*.5f+13.5f;
                    void Toggle(int i)=>Click(right,layer+i*27);
                    Check(Read<bool>("showStates"),"New maps must show states.");
                    Toggle(1);
                    Check(!Read<bool>("showStates")&&Read<bool>("showCities")&&Read<bool>("showBorders"),
                        "State lines changed the other layers.");
                    Toggle(1);Toggle(2);Toggle(3);
                    Check(Read<bool>("showStates")&&!Read<bool>("showBorders")&&!Read<bool>("showCities"),
                        "Could not isolate the state survey.");
                    Shot("states-"+suffix,hover:chart.center*scale);
                    Toggle(2);Toggle(3);Toggle(0);
                    Check(Read<bool>("showSoil")&&Read<bool>("showStates"),"Fertility control missed.");
                    Shot("soil-"+suffix);
                    Toggle(0);
                    Click(right+summary*.5f-28,445+(h-750)*.75f+12);
                    Check(Read<object>("reference")!=null,"Comparison control missed.");
                    Write("seedEntry","PCW6-PL-123456-50-50-50-50-08-R");
                    Call("LoadSeedEntry");
                    while(!Ready())yield return null;
                    Check(Read<WorldRecipe>("draft").ExtentMiles==1000,"Legacy code lost its scale.");
                    Shot("compare-"+suffix);
                    Click(right-65,445+(h-750)*.75f+46);
                    Check(Ready()&&Read<WorldRecipe>("draft").Code==original.Code,"Restore lost the original map.");
                    Click(right+65,445+(h-750)*.75f+46);
                    Check(Read<object>("reference")==null,"Unpin failed.");
                    // Former count controls must be inert, including on legacy surveys.
                    void CheckReadOnly(GeneratedWorld expected)
                    {
                        float row=536+(h-750)*.8f;
                        Click(chart.x*.5f-76,row);
                        Click(chart.x*.5f+controls*.5f-11,row);
                        Check(Ready()&&PreviewWorld()==expected,"Clicking the survey note changed the world.");
                    }
                    CheckReadOnly(opening);
                    Click(right,h-40);
                    Check(Read<float>("previewZoom")==8,"Locate start control missed.");
                    Click(right+summary*.5f-46,h-147);
                    Check(Read<float>("previewZoom")==1,"Fit map control missed.");
                    const string legacy="PCW10-CO-731946-50-50-50-50-300-04-R";
                    Write("seedEntry",legacy);
                    Call("LoadSeedEntry");
                    while(!Ready())yield return null;
                    var prior=PreviewWorld();
                    Check(prior.Recipe.Code==legacy&&prior.Recipe.counties==300,"A PCW10 code lost its original survey.");
                    CheckReadOnly(prior);
                    Shot("legacy-survey-"+suffix);
                    Click(chart.x*.5f+controls*.5f-46,49);
                    Check(Read<WorldRecipe>("draft").Code==$"PCW{WorldRecipe.CurrentVersion}-CO-731946-50-50-50-50-R",
                        "Upgrading changed terrain settings or retained manual counts.");
                    while(!Ready())yield return null;
                    var upgraded=PreviewWorld();
                    CheckAutomaticSurvey(upgraded);
                    Check(prior.Recipe.Code==legacy&&prior.Recipe.counties==300&&
                        upgraded.Recipe.ExtentMetres==prior.Recipe.ExtentMetres&&upgraded.Atlas!=prior.Atlas,
                        "The terrain upgrade altered the old map, reused its atlas or changed the 500-mile extent.");
                    Shot("automatic-survey-"+suffix);
                    // Pin the upgraded survey, change only the forest slider
                    // and restore the original map through the actual controls.
                    float gap=(h-750)/5,mid=chart.x*.5f,left=mid-controls*.5f;
                    Click(right+summary*.5f-28,445+(h-750)*.75f+12);
                    Check(Read<object>("reference")!=null,"Could not pin the PCW20 preview.");
                    Click(mid+controls*.25f,188+gap*2);
                    Check(Read<bool>("advancedTerrain"),"Advanced terrain tab missed.");
                    void SelectSetting(int index)
                    {
                        Click(mid,221.5f+gap*2+25*index);
                        Check(Read<int>("advancedIndex")==index,"Could not select terrain setting "+index);
                    }
                    for(int i=0;i<7;i++)SelectSetting(i);
                    SelectSetting(4);
                    Click(left+72+(controls-116)*.83f,429+gap*3);
                    var adjusted=Read<WorldRecipe>("draft");
                    var forestOnly=upgraded.Recipe.Copy();
                    forestOnly.forest=adjusted.forest;
                    Check(adjusted.forest>50&&adjusted.Code==forestOnly.Code&&!Ready(),
                        "Forest slider did not isolate its setting or kept stale terrain.");
                    while(!Ready())yield return null;
                    var wooded=PreviewWorld();
                    Check(wooded!=upgraded&&wooded.Recipe.Code==forestOnly.Code,"Forest preview was not regenerated.");
                    Toggle(1);Toggle(2);Toggle(3);
                    Shot("advanced-forest-"+suffix);
                    Click(left+controls-25,402+gap*3);
                    Check(Ready()&&PreviewWorld()==upgraded,"Reset did not restore the pinned world.");
                    Click(right+65,445+(h-750)*.75f+46);
                    Check(Read<object>("reference")==null,"Could not unpin the forest comparison.");

                    const string tuned="PCW20-AR-440809-56-48-50-52-A065062047071083065080-U-R";
                    Write("seedEntry",tuned);
                    Click(left+controls-45,122+gap);
                    Check(Read<WorldRecipe>("draft").Code==tuned,"Long terrain code did not apply.");
                    while(!Ready())yield return null;
                    CheckAutomaticSurvey(PreviewWorld());
                    SelectSetting(6);
                    Shot("advanced-code-"+suffix);
                    // Intercept the button's output without touching the desktop clipboard.
                    string copied=null;
                    workshop.CaptureWorldCode=value=>copied=value;
                    try {Click(left+controls-45,122+gap);}
                    finally {workshop.CaptureWorldCode=null;}
                    Check(copied==tuned&&WorldRecipe.TryParse(copied,out var replay)&&replay.Code==PreviewWorld().Recipe.Code,
                        "Copy code lost the tuned terrain or road and farmland options.");
                    Click(mid-controls*.25f,188+gap*2);
                    Click(left+controls-25,345+gap*3);
                    Check(!Read<bool>("advancedTerrain")&&Read<WorldRecipe>("draft").Code=="PCW20-AR-440809-50-50-50-50-U-R",
                        "Reset all changed the preset or left advanced controls active.");
                    Debug.Log("Advanced terrain controls passed. Pinned forest comparison, reset, apply, copy and preset defaults.");
                    Click(chart.x*.5f-controls*.5f+44,h-40);
                    Check(Read<object>("draft")==null,"Cancel failed.");
                    yield break;
                }
                if(regional)
                {
                    // Keep the road fixtures deterministic even though the editor opens on a fresh seed.
                    Write("seedEntry","360183");
                    Call("LoadSeedEntry");
                    Check(Read<WorldRecipe>("draft").regionalRoads,"Regional roads should be enabled for new worlds.");
                    bool phaseSmoke=Array.IndexOf(Environment.GetCommandLineArgs(),"-cityPhaseSmoke")>=0;
                    if(mountain||farmPace||phaseSmoke)
                    {
                        string code=farmPace||phaseSmoke?"PCW6-CO-695549-50-50-50-50-08-R":entry?"PCW6-MT-994664-50-50-100-50-08-R":
                            switchback?"PCW6-MT-180129-50-50-100-50-08-R":"PCW6-MT-255011-50-50-73-50-08-R";
                        Check(WorldRecipe.TryParse(code,out var recipe),"Invalid smoke test world code.");
                        Write("draft",recipe);
                        Call("RequestPreview",true);
                    }
                    string prefix=farmPace?"farm-pace-":entry?"entry-":switchback?"switchback-":mountain?"mountain-":"regional-";
                    while(!Ready())yield return null;
                    Shot(prefix+"setup");
                    var requested=Accept();
                    Check(Read<object>("roadPlan")!=null,"Create skipped regional generation.");
                    Call("CancelRegionalPlan");
                    Check(Read<TerrainMap>("map")==null&&Ready(),"Cancellation lost the preview or committed an unfinished map.");

                    var seatStart=requested.Counties.Find("city-0");
                    Write("previewStart",seatStart);
                    float began=Time.realtimeSinceStartup,report=began+5;
                    Accept();
                    Shot(prefix+"loading");
                    bool captured=false;
                    while(Read<object>("roadPlan") is { } task)
                    {
                        if(!captured||Time.realtimeSinceStartup>=report)
                        {
                            var taskType=task.GetType();
                            var fraction=(float)taskType.GetField("Progress").GetValue(task);
                            if(Time.realtimeSinceStartup>=report)
                            {
                                Debug.Log($"Regional roads {Time.realtimeSinceStartup-began:F1}s, {fraction:P0}  "+taskType.GetField("Status").GetValue(task));
                                report=Time.realtimeSinceStartup+5;
                            }
                            if(!captured&&fraction>.2f){Shot(prefix+"progress");captured=true;}
                        }
                        yield return null;
                    }
                    Check(Read<string>("roadPlanError")==null,"Regional generation failed.");
                    yield return null;
                    var built=Read<TerrainMap>("map");
                    Check(built?.World==requested&&built.StarterRoadsInitialized&&built.Roads.Roads.Count>0,
                        "The workshop opened without the generated network.");
                    Check(Read<MapPoint>("focus").Equals(seatStart.Label),"The preview camera selection was lost.");
                    Read<TerrainSession>("session").SetSimulationSpeed(0);
                    RoadNetwork.Path crossing=null;
                    var kinds=new HashSet<RoadType>();
                    int bridges=0;
                    foreach(var path in built.Roads.Roads.Values)
                    {
                        kinds.Add(path.Road.type);
                        if(path.Road.structure!=RoadStructure.Bridge)continue;
                        if(crossing==null||path.Length<crossing.Length)crossing=path;
                        bridges++;
                    }
                    Debug.Log($"Regional roads ready in {Time.realtimeSinceStartup-began:F1}s. {built.Roads.Roads.Count} segments, {bridges} bridges, {kinds.Count} road types.");
                    Check(!kinds.Contains(RoadType.Interstate)&&kinds.Contains(RoadType.LocalStreet)&&kinds.Count>=4,
                        "Incorrect mix of starting roads.");
                    if(phaseSmoke)
                    {
                        var view=Read<Camera>("cameraView");
                        var layer=Read<CityPhaseOverlay>("cityPhases");
                        var district=seatStart;
                        foreach(var area in built.Jurisdictions.Areas)
                            if(area.IsCity&&area.SquareMiles>district.SquareMiles)district=area;
                        Call("ClearOverlays");
                        Call("SetFocus",district.Label.X,district.Label.Z);
                        Write("overlaysOpen",true);Write("overlayCategory",3);
                        Call("ToggleLayer",3);
                        float span=(float)Math.Max(district.maxX-district.minX,district.maxZ-district.minZ);
                        foreach(bool close in new[]{false,true})
                        {
                            Write("pitch",close?62f:90f);
                            Write("heading",close?32f:0f);
                            Write("range",span*(close?1.52f:2.3f));
                            for(int i=0;i<100;i++)yield return null;
                            Write("hoveredPoint",district.Label);Write("hoverOnMap",true);
                            Shot(close?"phases-near":"phases-wide");
                            Check(PhaseRenderMatches(view,built,district),"Phase tint did not match the planner in "+district.Name);
                        }
                        Call("ToggleLandSurvey");
                        Check(!layer.enabled&&Read<bool>("surveyTint"),"Phase and survey tints overlapped.");
                        Call("ToggleLayer",3);
                        Check(layer.enabled&&!Read<bool>("surveyTint"),"City phase did not take over the tint.");
                        Call("ClearOverlays");
                        Check(!layer.enabled,"Clear overlays left city phases active.");
                        yield break;
                    }
                    if(farmPace||Array.IndexOf(Environment.GetCommandLineArgs(),"-agricultureSmoke")>=0)
                    {
                        Call("VisitFarm",true);
                        var remote=Read<FarmSimulation.Farm>("pinnedFarm");
                        Check(remote!=null&&built.Roads.Roads[remote.AccessRoad].Road.farmConnector&&
                            built.Farms.AccessFor(remote).Complete,"Remote farm did not have a connected gravel lane.");
                        if(farmPace)
                        {
                            var live=Read<TerrainSession>("session");
                            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-denseFarms")>=0)
                                built.Farms.SeedRegional(System.Threading.CancellationToken.None,null,2100);
                            live.SetAutomaticFarms(true);
                            live.SetSimulationSpeed(3);
                            Write("pitch",43.155f);Write("heading",94.545f);
                            var pace=MeasureFarmPace(workshop,built,live);
                            try {while(pace.MoveNext())yield return pace.Current;}
                            finally {(pace as IDisposable)?.Dispose();}
                            Shot("farm-pace");
                            var shared=SharedFarmLane(built);
                            Call("ClearOverlays");
                            Call("ToggleLayer",1);Call("ToggleLayer",2);
                            Call("PinFarm",shared.farm,null);
                            Call("SetFocus",shared.point.X,shared.point.Z);
                            Write("pitch",90f);Write("heading",0f);Write("range",shared.range);
                            for(int i=0;i<90;i++)yield return null;
                            Check(Read<bool>("roadOverlay")&&Read<bool>("farmOverlay"),"Missing farm or road layer.");
                            Shot("farm-shared");
                            yield break;
                        }
                        for(int i=0;i<95;i++)yield return null;
                        Shot("farms-remote");
                        Call("SetFocus",remote.Home.X,remote.Home.Z);
                        Write("range",132f);Write("pitch",32f);Write("heading",remote.Heading+155);
                        for(int i=0;i<90;i++)yield return null;
                        Shot("farms-yard",true);
                        var lane=built.Roads.Roads[remote.AccessRoad];
                        while(built.Roads.Roads.TryGetValue(lane.Road.startRoadId,out var parent)&&parent.Road.farmConnector)
                            lane=parent;
                        var point=lane.Road.Start;
                        Call("SetFocus",point.X,point.Z);
                        Write("range",760f);Write("pitch",72f);Write("heading",0f);
                        for(int i=0;i<70;i++)yield return null;
                        Shot("farms-junction",true);
                        foreach(var farm in built.Farms.Farms.Values)
                        {
                            if(farm.OrchardCount==0||farm.PastureCount==0||farm.WheatCount==0||farm.HoldingAcres>460)continue;
                            Call("PinFarm",farm,farm.Fields[0]);
                            Call("FocusFarm",farm);
                            for(int i=0;i<150;i++)yield return null;
                            Shot("farms-fields");
                            Call("ToggleLayer",2);
                            for(int i=0;i<12;i++)yield return null;
                            Shot("farms-parcels");
                            break;
                        }
                        Debug.Log($"Agriculture passed with {built.Farms.Farms.Count} farms. Visited remote farm {remote.Id}.");
                        yield break;
                    }
                    if(entry)
                    {
                        Call("ClearOverlays");
                        Call("SetFocus",282512.4606108563,824706.7960831109);
                        Write("pitch",90f);Write("heading",10.55983f);Write("range",430.64267f);
                        for(int i=0;i<115;i++)yield return null;
                        Shot(prefix+"grid-surface");
                        Call("ToggleLayer",1);
                        Check(Read<bool>("roadOverlay"),"Expected the road layer.");
                        for(int i=0;i<30;i++)yield return null;
                        Shot(prefix+"grid-overlay");
                        Write("range",730f);
                        for(int i=0;i<35;i++)yield return null;
                        Shot(prefix+"approaches",true);
                        Call("ToggleLayer",1);
                        Check(!Read<bool>("roadOverlay"),"Expected the road surface alone.");
                        foreach(bool curved in new[]{false,true})
                        {
                            var (road,at,heading)=GravelShoulder(built,curved);
                            Call("SetFocus",at.Point.X,at.Point.Z);
                            Write("pitch",18f);Write("heading",heading);
                            foreach(var (label,zoom) in new[]{("distance",310f),("side",46f)})
                            {
                                Write("range",zoom);
                                for(int i=0;i<100;i++)yield return null;
                                CheckShoulders(road,at);
                                Shot(prefix+(curved?"bend-":"gravel-")+label,true);
                            }
                        }
                        // On this hairpin the outside edge of the shoulder
                        // sits over the steep cut for the next arm.
                        Call("SetFocus",757157.9,1182340.0);
                        Write("range",82f);Write("heading",88f);Write("pitch",21f);
                        for(int i=0;i<120;i++)yield return null;
                        Shot(prefix+"hairpin",true);
                        yield break;
                    }
                    if(switchback)
                    {
                        var capture=new MapPoint(1364639.52849745,939061.6425853372);
                        var turn=MountainTurn(built.Roads,capture);
                        Call("ClearOverlays");
                        Call("SetFocus",capture.X,capture.Z);
                        Write("pitch",58.634987f);Write("heading",-219.52954f);Write("range",1216.0767f);
                        for(int i=0;i<115;i++)yield return null;
                        Shot(prefix+"capture");
                        Call("ToggleLayer",1);
                        Check(Read<bool>("roadOverlay"),"Expected the road layer.");
                        Write("pitch",85f);Write("heading",0f);
                        Call("SetFocus",turn.X,turn.Z);
                        foreach(var (label,zoom) in new[]{("climb",25000f),("slope",4200f),("approach",930f),("overlay",250f)})
                        {
                            Write("range",zoom);
                            for(int i=0;i<85;i++)yield return null;
                            Shot(prefix+label);
                        }
                        Call("ToggleLayer",1);
                        Check(!Read<bool>("roadOverlay"),"Expected the road surface alone.");
                        for(int i=0;i<30;i++)yield return null;
                        Shot(prefix+"surface");
                        // Keep the pre-fix 134.6 degree apex in view even if
                        // another turn becomes the tightest on the new route.
                        Call("SetFocus",1364173.4,943769.5);
                        Write("range",560f);
                        for(int i=0;i<85;i++)yield return null;
                        Shot(prefix+"original-turn");
                        var alpine=MountainTurn(built.Roads,capture,true);
                        Call("SetFocus",alpine.X,alpine.Z);
                        Call("ToggleLayer",1);
                        Write("range",48000f);
                        for(int i=0;i<100;i++)yield return null;
                        Shot(prefix+"ridge");
                        Write("range",2700f);
                        for(int i=0;i<85;i++)yield return null;
                        Shot(prefix+"ridge-approach");
                        Call("ToggleLayer",1);
                        Write("range",305f);
                        for(int i=0;i<90;i++)yield return null;
                        Shot(prefix+"ridge-surface");
                        yield break;
                    }
                    Write("pitch",79f);Write("heading",0f);Write("range",1650f);
                    for(int i=0;i<90;i++)yield return null;
                    Shot(prefix+"town");
                    Call("ToggleOverlays");
                    Write("overlayCategory",0);
                    Call("Layout");
                    void RoadOption(int index)
                    {
                        var panel=Read<Rect>("overlayPanel");
                        PaintHud(workshop,target,new Vector2(panel.center.x,panel.y+48+30*index)*Read<float>("uiScale"));
                        Call("Layout");
                    }
                    RoadOption(0);RoadOption(1);
                    Check(Read<bool>("roadOverlay")&&Read<bool>("structureOverlay"),"The road overlays failed to open.");
                    Write("range",6200f);
                    for(int i=0;i<40;i++)yield return null;
                    Shot(prefix+"streets");
                    Call("FitWorld");
                    if(mountain)
                    {
                        Call("ClearOverlays");
                        Call("ToggleLayer",1);
                        if(Read<bool>("overlaysOpen"))Call("ToggleOverlays");
                    }
                    for(int i=0;i<90;i++)yield return null;
                    Shot(prefix+"network");
                    if(mountain)
                    {
                        // Match the three marked corridors and hide unrelated
                        // counties while tracing the complete region above.
                        Call("ToggleLayer",0);
                        var centers=new Dictionary<string,MapPoint>();
                        foreach(var area in requested.Counties.Areas)
                            if(area.IsCity)centers[area.Name]=area.Label;
                        foreach(var (capture,fromName,toName) in new[]{
                            ("coldfield","Coldfield","Dalehurst"),
                            ("fields","Larkton","Pineton"),
                            ("hazelford","Hazelford","Pineford")})
                        {
                            Check(centers.ContainsKey(fromName)&&centers.ContainsKey(toName),"Missing mountain corridor "+capture);
                            var left=centers[fromName];var right=centers[toName];
                            Call("SetFocus",(left.X+right.X)*.5,(left.Z+right.Z)*.5);
                            double span=Math.Max(Math.Abs(right.X-left.X)*Screen.height/Screen.width,Math.Abs(right.Z-left.Z));
                            Write("range",(float)(span*1.56));
                            for(int i=0;i<60;i++)yield return null;
                            Shot(prefix+capture);
                        }
                        Call("ToggleLayer",0);
                        foreach(var view in FarmViews(built.Roads))
                        {
                            Call("SetFocus",view.focus.X,view.focus.Z);
                            Write("range",view.range);
                            for(int i=0;i<90;i++)yield return null;
                            Shot(prefix+view.name);
                        }
                        Write("structureOverlay",true);
                    }
                    if(crossing!=null)
                    {
                        var at=crossing.At(crossing.Length*.5f).Point;
                        Call("SetFocus",at.X,at.Z);
                        Write("framingRegion",false);Write("pitch",62f);
                        Write("range",Mathf.Clamp(crossing.Length*1.55f,400,8300));
                        for(int i=0;i<105;i++)yield return null;
                        Shot(prefix+"bridge");
                    }
                    Call("OpenWorldSetup");
                    var manual=requested.Recipe.Copy();
                    manual.regionalRoads=false;
                    Write("draft",manual);
                    Call("RequestPreview",true);
                    while(!Ready())yield return null;
                    var blank=Accept();
                    while(built.World!=blank)yield return null;
                    Check(!built.StarterRoadsInitialized&&built.Roads.Roads.Count==0,
                        "The previous world's roads leaked into the manual map.");
                    yield break;
                }
                // The settlement directory and growth fixtures use the old eight-county survey.
                // Keep fixed camera locations on the landscape used to choose them.
                var smokeArgs=Environment.GetCommandLineArgs();
                int codeIndex=Array.IndexOf(smokeArgs,"-worldCode");
                bool riverFixSmoke=Array.IndexOf(smokeArgs,"-riverFixSmoke")>=0;
                bool mountainRiverSmoke=Array.IndexOf(smokeArgs,"-mountainRiverSmoke")>=0;
                bool riverReports=riverFixSmoke||mountainRiverSmoke;
                bool forestLoad=Array.IndexOf(smokeArgs,"-forestLoadSmoke")>=0;
                if(forestLoad)Check(codeIndex>=0&&codeIndex+1<smokeArgs.Length&&
                    smokeArgs[codeIndex+1]=="PCW18-MT-886430-50-50-50-50-R","Use the regional Mountains forest loading fixture.");
                var captureRecipe=new WorldRecipe{version=settlements||municipal?10:13};
                bool barneveld=municipal&&Array.IndexOf(smokeArgs,"-barneveldPlan")>=0;
                bool riverbank=municipal&&Array.IndexOf(smokeArgs,"-franklinvilleBank")>=0;
                if(riverbank)Check(WorldRecipe.TryParse("PCW20-CO-186952-50-50-50-50-R",out captureRecipe),
                    "The Franklinville capture seed could not be reconstructed.");
                if(barneveld)Check(WorldRecipe.TryParse("PCW20-CO-758392-50-50-50-50-R",out captureRecipe),
                    "The Barneveld capture seed could not be reconstructed.");
                if(riverFixSmoke)
                    Check(codeIndex>=0&&codeIndex+1<smokeArgs.Length&&smokeArgs[codeIndex+1] is
                        "PCW16-CO-147850-50-50-50-50-R" or "PCW17-CO-147850-50-50-50-50-R",
                        "Use -riverFixSmoke -worldCode PCW17-CO-147850-50-50-50-50-R or the matching PCW16 code.");
                if(mountainRiverSmoke)
                    Check(codeIndex>=0&&codeIndex+1<smokeArgs.Length&&smokeArgs[codeIndex+1] is
                        "PCW17-MT-608831-50-50-50-50-R" or "PCW18-MT-608831-50-50-50-50-R" or
                        "PCW17-AR-440809-50-50-50-50-R" or "PCW18-AR-440809-50-50-50-50-R",
                        "Use -mountainRiverSmoke -worldCode PCW18-MT-608831-50-50-50-50-R, PCW18-AR-440809-50-50-50-50-R or the matching PCW17 code.");
                if(codeIndex>=0)
                {
                    Check(codeIndex+1<smokeArgs.Length&&WorldRecipe.TryParse(smokeArgs[codeIndex+1],out captureRecipe)&&
                        captureRecipe.AutomaticSurvey&&captureRecipe.regionalRoads==(riverReports||forestLoad),
                        "Use -worldSmoke -worldCode with a PCW11 or later code without regional roads.");
                    folder=Path.Combine(folder,captureRecipe.Code);
                    Directory.CreateDirectory(folder);
                }
                double forestStart=Time.realtimeSinceStartupAsDouble;
                Write("draft",captureRecipe);
                Call("RequestPreview",true);
                if(forestLoad)
                {
                    while(!Ready())yield return null;
                    var sweep=ForestLoading(Accept());
                    while(sweep.MoveNext())yield return sweep.Current;
                    yield break;
                }
                if(riverReports)
                {
                    while(!Ready())yield return null;
                    var reports=RiverReports(Accept(),mountainRiverSmoke);
                    while(reports.MoveNext())yield return reports.Current;
                    yield break;
                }
                if(Array.IndexOf(smokeArgs,"-forestSmoke")>=0)
                {
                    while(!Ready())yield return null;
                    var accepted=Accept();
                    yield return null;
                    Debug.Log($"Forest generation {accepted.Recipe.Code} elapsed={Time.realtimeSinceStartupAsDouble-forestStart:F2}s");
                    var sweep=ForestSweep(accepted);
                    while(sweep.MoveNext())yield return sweep.Current;
                    yield break;
                }
                if(Array.IndexOf(smokeArgs,"-shoreSmoke")>=0)
                {
                    Check(codeIndex>=0&&captureRecipe.version==19&&captureRecipe.type is "AR" or "CO" or "GL",
                        "Use -shoreSmoke -worldCode with a PCW19 Archipelago, Coastal or Great Lakes code.");
                    while(!Ready())yield return null;
                    var accepted=Accept();
                    yield return null;
                    var sweep=ShoreSweep(accepted);
                    while(sweep.MoveNext())yield return sweep.Current;
                    yield break;
                }
                if(Array.IndexOf(smokeArgs,"-materialSmoke")>=0)
                {
                    Check(codeIndex>=0&&captureRecipe.Code is "PCW18-PL-360183-50-50-50-50" or
                        "PCW18-MT-360183-50-50-50-50" or "PCW18-RV-004812-84-36-67-50",
                        "Use -materialSmoke -worldCode with the stock PCW18 Plains, Mountains or River Valley material site.");
                    while(!Ready())yield return null;
                    var accepted=Accept();
                    yield return null;
                    var sweep=MaterialSweep(accepted);
                    while(sweep.MoveNext())yield return sweep.Current;
                    yield break;
                }
                bool valleySmoke=Array.IndexOf(smokeArgs,"-valleySmoke")>=0;
                if(valleySmoke||Array.IndexOf(smokeArgs,"-detailSmoke")>=0)
                {
                    if(valleySmoke)
                        Check(codeIndex>=0&&captureRecipe.version is 15 or 16&&captureRecipe.Code.Substring(6) is
                            "RV-004812-84-36-67-50" or "MT-360183-50-50-50-50" or "GL-742196-80-100-50-50",
                            "Use -valleySmoke -worldCode PCW16-RV-004812-84-36-67-50, PCW16-MT-360183-50-50-50-50 or PCW16-GL-742196-80-100-50-50, or the matching PCW15 code.");
                    else Check(codeIndex>=0&&captureRecipe.version>=14&&captureRecipe.type is "PL" or "MT"&&
                        captureRecipe.seed==360183&&captureRecipe.hills==50&&captureRecipe.lakes==50&&captureRecipe.rivers==50,
                        "Use -detailSmoke -worldCode PCW15-PL-360183-50-50-50-50, or the matching MT or PCW14 code.");
                    while(!Ready())yield return null;
                    CheckAutomaticSurvey(PreviewWorld());
                    var accepted=Accept();
                    yield return null;
                    var sweep=DetailSweep(accepted,valleySmoke);
                    while(sweep.MoveNext())yield return sweep.Current;
                    yield break;
                }
                if(barneveld||riverbank)
                {
                    while(!Ready())yield return null;
                    var world=Accept();
                    yield return null;
                    while(Read<object>("roadPlan")!=null)yield return null;
                    Check(Read<string>("roadPlanError")==null,"Regional roads failed for the visual replay.");
                    while(Read<TerrainMap>("map")?.World!=world)yield return null;
                    var terrain=Read<TerrainMap>("map");
                    var live=Read<TerrainSession>("session");
                    live.SetSimulationSpeed(0);
                    if(riverbank)
                    {
                        Call("SelectArea",(object)null);
                        Write("range",895.55f);Write("pitch",78.35f);Write("heading",-7.92f);
                        Call("SetFocus",358950.09,441425.43);
                        for(int j=0;j<80;j++)yield return null;
                        RenderShot("franklinville-ground",mapHover:new Vector2(-1,-1));
                        foreach(int _ in terrain.Towns.GrowOnFranklinvilleBank(live))yield return null;
                        for(int j=0;j<60;j++)yield return null;
                        RenderShot("franklinville-bank",mapHover:new Vector2(-1,-1));
                        Call("ToggleOverlays");
                        ClickOverlay(workshop,target,7,4);
                        RenderShot("franklinville-pressure",mapHover:new Vector2(-1,-1));
                        ClickOverlay(workshop,target,7,2);
                        RenderShot("franklinville-lots",mapHover:new Vector2(-1,-1));
                        yield break;
                    }
                    terrain.Towns.ReplayHistoricDemand=true;
                    var center=new MapPoint(408819,407640.2);
                    foreach(var area in world.Counties.Areas)
                        if(area.IsCity&&area.Name=="Barneveld"&&area.Contains(center)){center=area.Label;break;}
                    Check(live.PlaceTown(center)||live.PlaceTown(new MapPoint(408802.144,407575.955)),
                        "No available property on Barneveld's approach.");
                    var town=terrain.Towns.Towns[1];
                    Check(town.Name=="Barneveld","The visual reference used the wrong city.");
                    Call("SelectArea",(object)null);
                    Write("range",830f);Write("pitch",83f);Write("heading",0f);
                    Call("SetFocus",town.Center.X,town.Center.Z);
                    for(int i=0;i<75;i++)yield return null;
                    double clock=workshop.Clock.Seconds;
                    double interval=TownGrowthRules.Current.tuning.version_one.growth_interval_seconds;
                    for(int i=1;i<=300;i++)
                    {
                        clock+=interval;
                        terrain.Towns.Advance(clock,live.WaterCover);
                        terrain.Towns.AdvanceRural(clock,live.WaterCover,true);
                        if(i%5==0)yield return null;
                        if(i!=50&&i!=100&&i!=200&&i!=300)continue;
                        float size=420+i*3.5f;
                        Write("range",size);
                        for(int j=0;j<45;j++)yield return null;
                        RenderShot("barneveld-"+i,mapHover:new Vector2(-1,-1));
                        Call("ToggleOverlays");
                        ClickOverlay(workshop,target,7,2);
                        RenderShot("barneveld-projects-"+i,mapHover:new Vector2(-1,-1));
                        if(i==100)
                        {
                            bool inspected=false;
                            var camera=Read<Camera>("cameraView");
                            var origin=Read<MapPoint>("origin");
                            foreach(var s in town.Development.subdivisions)
                            {
                                if(!s.Built||inspected)continue;
                                foreach(var lot in s.lots)
                                {
                                    var p=lot.site.Point;
                                    var pixel=camera.WorldToScreenPoint(p.RelativeTo(origin,terrain.GroundHeight(p)));
                                    if(pixel.z<0||pixel.x<100||pixel.x>Screen.width*.47f||pixel.y<200||pixel.y>Screen.height-160)continue;
                                    Write("hoveredPoint",p);Write("hoverOnMap",true);
                                    RenderShot("barneveld-title",mapHover:new Vector2(pixel.x,Screen.height-pixel.y));
                                    Write("hoverOnMap",false);
                                    inspected=true;break;
                                }
                            }
                            Check(inspected,"No visible surveyed lot for the property inspection.");
                        }
                        if(i==100||i==300)
                        {
                            ClickOverlay(workshop,target,7,1);
                            ClickOverlay(workshop,target,7,4);
                            RenderShot("barneveld-pressure-lots-"+i,mapHover:new Vector2(-1,-1));
                            ClickOverlay(workshop,target,7,1);
                            ClickOverlay(workshop,target,7,2);
                            RenderShot("barneveld-pressure-"+i,mapHover:new Vector2(-1,-1));
                            ClickOverlay(workshop,target,7,4);
                            ClickOverlay(workshop,target,7,2);
                        }
                        ClickOverlay(workshop,target,7,2);
                        ClickOverlay(workshop,target,7,0);
                        RenderShot("barneveld-arterials-"+i,mapHover:new Vector2(-1,-1));
                        ClickOverlay(workshop,target,7,0);
                        Call("ToggleOverlays");
                        Debug.Log($"Barneveld view at {i}, {town.Homes.Count} buildings and {town.Roads.Count} roads.");
                    }
                    Debug.Log("Barneveld visual replay passed.");
                    yield break;
                }
                if(municipal)
                {
                    while(!Ready())yield return null;
                    var world=Accept();
                    yield return null;
                    while(!Visible(TerrainMap.Depth-2))yield return null;
                    var terrain=Read<TerrainMap>("map");
                    var liveSession=Read<TerrainSession>("session");
                    liveSession.SetSimulationSpeed(0);
                    terrain.Towns.ReplayHistoricDemand=true;
                    Call("ChooseTab",3);
                    PaintHud(workshop,target);
                    void Click(Vector2 point)
                    {
                        Check((bool)Call("OnFixedInterface",point),"Municipal click was outside its panel.");
                        PaintHud(workshop,target,point*Read<float>("uiScale"));
                        Call("Layout");
                    }
                    void Bottom(float left,float bottom)
                    {
                        var box=Read<Rect>("areaPanel");
                        Check(box.yMax<Read<Rect>("contextRow").y,"Municipal panel covered the toolbar.");
                        Click(new Vector2(box.x+left,box.yMax-bottom));
                    }
                    var tools=Read<Rect>("contextRow");
                    Click(new Vector2(tools.x+185,tools.center.y));
                    var center=world.Counties.Find("city-0").Label;
                    Check(terrain.Roads.Roads.Count==0&&liveSession.PlaceTown(center)&&terrain.Roads.Roads.Count>0,
                        "Place city did not start its own street.");
                    var town=terrain.Towns.Towns[1];
                    Check(Read<int>("selectedTown")==town.Id,"The founded city was not selected.");
                    for(int i=0;i<60;i++)yield return null;
                    Shot("municipal-city");
                    Bottom(135,23);
                    Check(town.Claimed,"The Claim city button did not take control.");
                    int starter=town.Roads[0];
                    bool newLot=false;
                    for(int tick=1;tick<=65;tick++)
                    {
                        terrain.Towns.Advance(workshop.Clock.Seconds+tick*5.1,liveSession.WaterCover);
                        if(town.Roads.Count>1&&town.Homes[town.Homes.Count-1].parcel.roadId!=starter)newLot=true;
                    }
                    Check(newLot&&town.Claimed&&town.Homes.Count>3,
                        $"Claimed city had {town.Roads.Count} streets, {town.Homes.Count} homes and no home on a new street.");
                    bool staged=false;
                    foreach(int id in town.Roads)
                    {
                        var path=terrain.Roads.Roads[id];
                        if(path.Road.stagedArterial&&path.Profile.LanesPerSide==1&&
                            path.LandHalfWidth==RoadProfile.ArterialSetback&&path.LandHalfWidth>path.Profile.HalfWidth)staged=true;
                    }
                    Check(staged,$"The small city failed to protect the full width of its two-lane arterial. "+
                        $"{town.Development.approaches.Length} options, {town.Development.arterialDecision}, "+
                        $"{town.Roads.Count} roads, {town.Development.opened} subdivisions.");
                    Check(town.Proposal==null,"Riverton requested expansion while its center was far from the boundary.");
                    // Frame the full development, accounting for the left inspector.
                    double west=center.X,east=center.X,south=center.Z,north=center.Z;
                    foreach(var home in town.Homes)
                    {
                        west=Math.Min(west,home.x);east=Math.Max(east,home.x);
                        south=Math.Min(south,home.z);north=Math.Max(north,home.z);
                    }
                    Debug.Log($"Claimed {town.Name} grew to {town.Roads.Count} streets and {town.Homes.Count} homes after 65 turns, including a new street lot. Home centers span {east-west:N0} by {north-south:N0} m.");
                    float distance=(float)Math.Max((east-west+50)*1.07,(north-south+55)*1.62);
                    Write("range",distance);
                    Write("pitch",70f);Write("heading",0f);
                    Call("SetFocus",(east+west)*.5-distance*.14,(north+south)*.5);
                    for(int i=0;i<100;i++)yield return null;
                    Shot("municipal-growth");
                    var debugFiles=(Dictionary<string,byte[]>)Call("CollectDebugReport",Screen.width,Screen.height,
                        "Explore","","",false,Array.Empty<string>());
                    string streets=System.Text.Encoding.UTF8.GetString(debugFiles["city-roads.json"]);
                    string development=System.Text.Encoding.UTF8.GetString(debugFiles["city-development.json"]);
                    string cityReport=System.Text.Encoding.UTF8.GetString(debugFiles["report.json"]);
                    string blocks=System.Text.Encoding.UTF8.GetString(debugFiles["block-planning.csv"]);
                    Check(!debugFiles.ContainsKey("map-save.json")&&streets.Contains("\"lastStreetSurvey\"")&&
                        development.Contains("\"queue\"")&&development.Contains("\"peakPlanningStepMs\"")&&
                        development.Contains("\"rejectedRoutes\"")&&development.Contains("\"districts\"")&&
                        development.Contains("\"forecastHouseholds\"")&&development.Contains("\"corridors\"")&&
                        development.Contains("\"futureArterialWidthMetres\"")&&town.Development.districts.Count>0&&
                        streets.Contains("\"schemaVersion\": 2")&&streets.Contains("\"lastStreetAttempt\"")&&
                        streets.Contains("\"lastFailedPlacement\"")&&streets.Contains("\"lotReserveTarget\"")&&
                        streets.Contains("\"verifiedSpareLots\"")&&streets.Contains("\"streetDecision\"")&&
                        cityReport.Contains("\"lotRejections\"")&&cityReport.Contains("\"failedPlacements\"")&&
                        streets.Contains("\"stagedArterial\": true")&&cityReport.Contains("\"recentReviews\"")&&
                        cityReport.Contains("\"review\": 65")&&blocks.Contains("boundaryRoadIds"),
                        "The no-map F9 report lost city road diagnostics.");
                    Debug.Log("F9 city diagnostics passed without a map or street overlays.");
                    // Open the real overlay row and fit both the developed area and the next streets.
                    var planFocus=Read<MapPoint>("focus");
                    var planRange=Read<float>("range");
                    int planLayers=(int)Call("ActiveLayerCount");
                    Check(!Read<bool>("streetPlanOverlay")&&!Read<bool>("overlaysOpen"),
                        "The municipal fixture already has a street plan overlay open.");
                    Call("ToggleOverlays");
                    ClickOverlay(workshop,target,0,2);
                    Check(Read<bool>("streetPlanOverlay")&&(int)Call("ActiveLayerCount")==planLayers+1,
                        "The city street plan layer failed to turn on.");
                    foreach(var planned in town.PlannedStreets)
                    {
                        west=Math.Min(west,Math.Min(planned.Start.X,planned.End.X));
                        east=Math.Max(east,Math.Max(planned.Start.X,planned.End.X));
                        south=Math.Min(south,Math.Min(planned.Start.Z,planned.End.Z));
                        north=Math.Max(north,Math.Max(planned.Start.Z,planned.End.Z));
                    }
                    float streetRange=(float)Math.Max((east-west+70)*1.35,(north-south+70)*1.87);
                    Write("range",streetRange);
                    Call("SetFocus",(east+west)*.5-streetRange*.035,(north+south)*.5);
                    for(int i=0;i<45;i++)yield return null;
                    RenderShot("municipal-street-plans",mapHover:new Vector2(-1,-1));
                    // Use the displayed stroke, so the hover test also covers curved streets and terrain relief.
                    var planStrokes=Read<List<(Vector3 a,Vector3 b,Color color,bool next)>>("streetStrokes");
                    float bestDistance=float.PositiveInfinity;
                    Vector2? planPointer=null;
                    foreach(var segment in planStrokes)
                    {
                        var mid=(segment.a+segment.b)*.5f;
                        var point=new Vector2(mid.x,Screen.height-mid.y);
                        if(point.x<0||point.y<0||point.x>=Screen.width||point.y>=Screen.height||
                            (bool)Call("OnInterface",point/Read<float>("uiScale")))continue;
                        float score=Vector2.Distance(point,new Vector2(Screen.width*.5f,Screen.height*.5f));
                        if(segment.next)score-=Screen.width+Screen.height;
                        if(score>=bestDistance)continue;
                        bestDistance=score;
                        planPointer=point;
                    }
                    Check(planPointer.HasValue,$"No visible planned street among {town.PlannedStreets.Count} plans.");
                    RenderShot("municipal-street-inspection",mapHover:planPointer);
                    var streetPick=Read<(RoadType type,string town,string reason,float width,bool next)?>("streetPick");
                    Check(streetPick.HasValue&&streetPick.Value.town==town.Name&&!string.IsNullOrEmpty(streetPick.Value.reason),
                        "The street overlay did not identify a planned route and its reason.");
                    Debug.Log($"City street plans passed. {town.PlannedStreets.Count} planned segments. Hovered {streetPick.Value.type} for {town.Name}.");
                    ClickOverlay(workshop,target,0,2);
                    var layers=new[]{"arterial","neighborhoods","subdivisions","streets","demand","widening"};
                    for(int i=0;i<layers.Length;i++)
                    {
                        ClickOverlay(workshop,target,7,i);
                        Check(Read<int>("growthMask")==1<<i&&(int)Call("ActiveLayerCount")==planLayers+1,
                            "City growth layer did not register "+layers[i]);
                        RenderShot("municipal-"+layers[i],mapHover:new Vector2(-1,-1));
                        ClickOverlay(workshop,target,7,i);
                    }
                    for(int i=0;i<layers.Length;i++)ClickOverlay(workshop,target,7,i);
                    Check(Read<int>("growthMask")==63&&(int)Call("ActiveLayerCount")==planLayers+6,
                        "City growth layers cannot be stacked.");
                    var legendPanel=Read<Rect>("overlayPanel");
                    PaintHud(workshop,target,new Vector2(legendPanel.xMax-40,legendPanel.y+33+6*30+14)*Read<float>("uiScale"));
                    Check(Read<int>("growthLegend")==0&&Read<int>("growthMask")==63,
                        "Cycling the city legend changed the active overlays.");
                    RenderShot("municipal-combined",mapHover:new Vector2(-1,-1));
                    var activeFiles=(Dictionary<string,byte[]>)Call("CollectDebugReport",Screen.width,Screen.height,
                        "Explore","","",false,Array.Empty<string>());
                    activeFiles["screenshot.png"]=frame.EncodeToPNG();
                    var archive=BuildCaptureArchive.SaveDebug(Read<WorkshopCapture>("capture").Build,activeFiles,folder);
                    using(var saved=ZipFile.OpenRead(archive))
                    using(var reader=new StreamReader(saved.GetEntry("city-development.json").Open()))
                    {
                        string snapshot=reader.ReadToEnd();
                        Check(saved.GetEntry("map-save.json")==null&&snapshot.Contains(town.Name)&&
                            snapshot.Contains("Neighborhood street plans")&&snapshot.Contains("Future widening")&&
                            snapshot.Contains("\"committedLots\"")&&snapshot.Contains("\"recentReviews\"")&&
                            snapshot.Contains("\"changes\"")&&snapshot.Contains("\"longVacantProjects\"")&&
                            snapshot.Contains("\"neighborhoodAreas\"")&&snapshot.Contains("\"lotAcres\"")&&
                            snapshot.Contains("\"lots\"")&&snapshot.Contains("\"lotId\"")&&
                            snapshot.Contains("\"riverBankClearanceMetres\"")&&snapshot.Contains("\"riverConflictsThisSession\"")&&
                            snapshot.Contains("\"independentRoadIds\""),"The active city plan was missing in the F9 archive.");
                    }
                    Debug.Log("Populated city capture passed. "+archive);
                    for(int i=0;i<layers.Length;i++)ClickOverlay(workshop,target,7,i);
                    Debug.Log("All six city growth overlays passed individually and combined.");
                    Call("ToggleOverlays");
                    Check(!Read<bool>("streetPlanOverlay")&&(int)Call("ActiveLayerCount")==planLayers,
                        "The street plan toggle left other map layers changed.");
                    Write("range",planRange);
                    Call("SetFocus",planFocus.X,planFocus.Z);
                    for(int i=0;i<24;i++)yield return null;
                    Bottom(210,59);
                    Check(town.Restricted,"Block requests failed.");
                    Bottom(210,59);
                    Check(!town.Restricted,"Allow requests failed.");
                    Bottom(144,23);
                    Check(town.Proposal is {Length:>1}&&Read<int>("annexTown")==town.Id,"The land survey did not open.");
                    double originalArea=town.Limits.SquareMiles;
                    for(int i=0;i<24;i++)yield return null;
                    Shot("municipal-review");
                    Bottom(145,62);
                    Check(town.Deferred&&town.Limits.SquareMiles==originalArea,"Defer changed the boundary.");
                    Shot("municipal-deferred");
                    Bottom(148,23);
                    var review=Read<Rect>("areaPanel");
                    Click(review.position+new Vector2(263,203)); // None
                    Check(Read<int>("annexMask")==0,"Clear selection failed.");
                    Click(review.position+new Vector2(116,237));
                    Check(Read<int>("annexMask")==1,"Selecting just the first parcel failed.");
                    var firstLabel=Read<MapPoint[]>("annexLabels")[0];
                    Call("ToggleAnnexParcel",firstLabel);
                    Check(Read<int>("annexMask")==0,"Map selection did not remove the first parcel.");
                    Call("ToggleAnnexParcel",firstLabel);
                    Check(Read<int>("annexMask")==1,"Map selection did not restore the edited boundary.");
                    double addition=town.Proposal[0].Acres;
                    Shot("municipal-edited");
                    Bottom(144,25);
                    Check(town.Proposal==null&&Math.Abs((town.Limits.SquareMiles-originalArea)*640-addition)<.01,
                        "The approved boundary did not match the selected land.");
                    yield return null;
                    Shot("municipal-approved");
                    Bottom(74,59);
                    Check(!town.Claimed,"Release city did not return control.");
                    Click(new Vector2(tools.x+66,tools.center.y));
                    yield return null;
                    Shot("municipal-directory");
                    Click(Read<Rect>("inspector").position+new Vector2(74,187));
                    Check(Read<int>("selectedTown")==town.Id,"City directory did not reopen municipal details.");
                    var startArea=town.Limits.SquareMiles;
                    Bottom(226,23);
                    Check(Read<TownSimulation.Town>("expansionCity")==town,"Expand city did not open the manual editor.");
                    double edge=town.Limits.maxX;
                    var corners=new[]{new MapPoint((center.X+edge)*.5,center.Z-220),new MapPoint(edge+330,center.Z-270),
                        new MapPoint(edge+250,center.Z+320),new MapPoint((center.X+edge)*.5,center.Z+170)};
                    foreach(var p in corners)Call("AddExpansionPoint",p);
                    Bottom(210,70);
                    Check(Read<List<FarmVertex>>("expansionPoints").Count==3,"Undo did not remove one corner.");
                    Bottom(70,70);
                    Check(Read<TownSimulation.Town>("expansionCity")==null&&town.Limits.SquareMiles==startArea,
                        "Cancel committed a manual expansion.");
                    Bottom(226,23);
                    foreach(var p in corners)Call("AddExpansionPoint",p);
                    double gained=Read<double>("expansionAcres");
                    Check(gained>0&&town.Limits.SquareMiles==startArea,
                        "Expected a pending expansion. "+Read<string>("expansionError"));
                    for(int i=0;i<40;i++)yield return null;
                    Shot("municipal-expand-preview");
                    Bottom(144,30);
                    Check(!town.Claimed&&town.Limits.Contains(new MapPoint(edge+100,center.Z))&&
                        Math.Abs((town.Limits.SquareMiles-startArea)*640-gained)<.02,
                        "The applied expansion did not match the preview or changed city control.");
                    yield return null;
                    Shot("municipal-expanded");
                    Debug.Log($"Manual expansion UI passed. Undo, cancel, preview and {gained:F2} new acres in {town.Name}.");
                    yield break;
                }
                if(survey)
                {
                    const string code="PCW5-RV-004812-84-36-67-50-11-U";
                    Write("seedEntry",code);
                    Call("LoadSeedEntry");
                    Check(Read<WorldRecipe>("draft").Code==code,"Unrestricted valley code was not accepted.");
                    while(!Ready())yield return null;
                    Shot("land-setup");
                    var surveyWorld=Accept();
                    yield return null;
                    while(!Visible(TerrainMap.Depth-2))yield return null;
                    var live=Read<TerrainMap>("map");
                    Check(live.World==surveyWorld&&live.ConversionPolicy==LandConversion.Unrestricted,
                        "The preview policy changed when entering the world.");
                    int edits=live.EditCount;
                    Call("ChooseBrush",BrushMode.Raise);
                    if(!Read<bool>("overlaysOpen"))Call("ToggleOverlays");
                    PaintHud(workshop,target);
                    ClickOverlay(workshop,target,4,2);
                    Check(Read<bool>("surveyOpen")&&!Read<bool>("editing")&&Read<bool>("surveyTint")&&
                        Read<LandUse>("surveyUse")==LandUse.Agriculture,"Land survey failed to replace the terrain tool.");
                    Call("PinSurvey",surveyWorld.Start);
                    var heatmap=Read<TerrainTiles>("tiles").SurveyOverlay;
                    yield return null;
                    while(!heatmap.Ready)yield return null;
                    for(int i=0;i<24;i++)yield return null;
                    var actual=Read<SiteSurvey>("surveyReading");
                    var expected=live.Suitability.At(surveyWorld.Start.X,surveyWorld.Start.Z);
                    Check(Read<bool>("hasSurvey")&&Read<MapPoint?>("surveyPin").HasValue&&actual.Equals(expected)&&!actual.Wet,
                        "The pinned site does not match its terrain survey.");
                    Shot("land-survey");
                    // Probe dry land just outside the pin. Compare the same
                    // pixel with and without the overlay on a stationary camera.
                    Color Probe()=>frame.GetPixel(frame.width/2+15,frame.height/2-5);
                    var tinted=Probe();
                    var panel=Read<Rect>("surveyPanel");
                    var hint=Read<Rect>("surveyHint");
                    Check(hint.x==panel.x&&hint.width==panel.width&&hint.y>panel.yMax&&
                        hint.yMax*Read<float>("uiScale")<=Screen.height&&!(bool)Call("OnFixedInterface",hint.center),
                        "The survey hint overlaps the menu, leaves the viewport or blocks map input.");
                    Shot("land-hint",hover:(panel.position+new Vector2(132,361))*Read<float>("uiScale"));
                    void ClickSurvey(float top,float left=132)
                    {
                        var point=Read<Rect>("surveyPanel").position+new Vector2(left,top);
                        Check((bool)Call("OnFixedInterface",point),"Survey control passes clicks to the map.");
                        PaintHud(workshop,target,point*Read<float>("uiScale"));
                    }
                    Check(Read<SurveyMode>("surveyMode")==SurveyMode.Combined,"Survey must default to Combined.");
                    int areaScore=heatmap.AreaScore(surveyWorld.Start);
                    Check(areaScore>=0&&areaScore<=100,"Missing area survey.");
                    ClickSurvey(438,57);
                    Check(Read<SurveyMode>("surveyMode")==SurveyMode.Area,"Cannot isolate the area.");
                    ClickSurvey(438,149);
                    Check(Read<SurveyMode>("surveyMode")==SurveyMode.Property,"Cannot isolate the property.");
                    ClickSurvey(438,241);
                    Check(Read<SurveyMode>("surveyMode")==SurveyMode.Combined,"Cannot restore the combined map.");
                    ClickSurvey(186);
                    for(int i=0;i<8;i++)yield return null;
                    Check(!Read<bool>("surveyTint")&&Read<bool>("surveyOpen"),"Heatmap toggle closed the survey.");
                    Shot("land-off");
                    var plain=Probe();
                    var tint=SuitabilityOverlay.ColorFor(SuitabilityOverlay.CombinedScore(areaScore,expected.Agriculture));
                    var half=Color.Lerp(plain,tint,.5f);
                    Check(Mathf.Abs(plain.g-tinted.g)>.08f&&Mathf.Abs(half.g-tinted.g)<.055f,
                        "The tint did not blend halfway with the terrain.");
                    Debug.Log($"Land survey blend verified. Green channel before {plain.g:F3}, tinted {tinted.g:F3}, expected {half.g:F3}.");
                    ClickOverlay(workshop,target,4,1);
                    Check((bool)type.GetProperty("SoilVisible",flags).GetValue(workshop),
                        "The fertility layer is unavailable while the heatmap is off.");
                    foreach(var use in new[]{LandUse.Agriculture,LandUse.Housing,LandUse.Commerce,
                        LandUse.Industry,LandUse.Transportation,LandUse.Settlement})
                    {
                        ClickSurvey(216+29*(int)use);
                        Check(Read<bool>("surveyTint")&&Read<LandUse>("surveyUse")==use,"Cannot inspect "+use);
                        yield return null;
                        while(!heatmap.Ready)yield return null;
                    }
                    Check(!(bool)type.GetProperty("SoilVisible",flags).GetValue(workshop),
                        "Fertility and the heatmap are both active.");
                    Call("FitWorld");
                    yield return null;
                    Check(Read<bool>("surveyOpen"),"Fitting the world closed the active survey.");
                    while(!heatmap.Ready)yield return null;
                    for(int i=0;i<48;i++)yield return null;
                    Check(Visible(0)&&Read<bool>("framingRegion")&&Read<SiteSurvey>("surveyReading").Equals(expected),
                        "Regional zoom lost the pinned site.");
                    Shot("land-overview");
                    Check(live.EditCount==edits,"Surveying changed the terrain.");
                    // A regional commerce map must react even when a new
                    // street is much narrower than a single displayed pixel.
                    ClickSurvey(216+29*(int)LandUse.Commerce);
                    yield return null;
                    while(!heatmap.Ready)yield return null;
                    Check(heatmap.ActiveCells==0,"A new map already has commerce.");
                    var startPoint=surveyWorld.Start;
                    var liveSession=Read<TerrainSession>("session");
                    // Keep this street vacant so new farms and homes cannot
                    // claim its frontage while we exercise the camera.
                    liveSession.SetSimulationSpeed(0);
                    int id=0;
                    Check(liveSession.BuildRoad(RoadRequest.Between(
                        new MapPoint(startPoint.X-100,startPoint.Z),new MapPoint(startPoint.X+100,startPoint.Z),
                        null,type:RoadType.LocalStreet),path=>id=path.Road.id),"Survey test street failed.");
                    for(int i=0;i<16;i++)yield return null;
                    Check(heatmap.ActiveCells>0,"New frontage did not reach the regional overlay.");
                    int center=heatmap.AreaScore(startPoint);
                    Check(center>0&&center<live.Suitability.At(startPoint.X,startPoint.Z).Commerce&&
                        heatmap.AreaScore(new MapPoint(startPoint.X,startPoint.Z+400))==0,
                        "One street inflated the entire neighborhood or supplied no access.");
                    // Force the same rapid zoom that used to erase all local
                    // cells. The shader must retain the old world bounds until
                    // it can transition to another *complete* window.
                    Call("SetFocus",startPoint.X,startPoint.Z);
                    Write("range",880f);
                    Write("pitch",90f);
                    Write("heading",0f);
                    ClickSurvey(216+29*(int)LandUse.Settlement);
                    yield return null;
                    while(!heatmap.Ready||!heatmap.LocalReady||heatmap.DetailBlend<1)yield return null;
                    var beforeZoom=heatmap.DisplayedWindow;
                    Shot("land-before-zoom");
                    foreach(float zoom in new[]{650f,470f,315f,225f})
                    {
                        Write("range",zoom);
                        yield return null;
                        Check(heatmap.DisplayedWindow==beforeZoom||heatmap.PreviousWindow==beforeZoom,
                            "Zoom dropped the previous layer while recomputing.");
                    }
                    Shot("land-during-zoom");
                    while(!heatmap.LocalReady)
                    {
                        Check(heatmap.DisplayedWindow==beforeZoom,"An incomplete window was published.");
                        yield return null;
                    }
                    Check(heatmap.PreviousWindow==beforeZoom&&heatmap.DisplayedWindow.z>beforeZoom.z&&
                        heatmap.DetailBlend<1&&heatmap.ReusedSites>0,"Missing zoom transition or cache reuse.");
                    Check(heatmap.MatchesLiveSurvey(),"Cached zoom detail disagrees with the live site survey.");
                    Debug.Log($"Survey zoom retained the old layer, reused {heatmap.ReusedSites} sites and matched 81 live survey readings.");
                    while(heatmap.DetailBlend<1)yield return null;
                    Shot("land-after-zoom");
                    Write("range",880f);
                    yield return null;
                    while(!heatmap.LocalReady||heatmap.DetailBlend<1)yield return null;
                    Check(heatmap.DisplayedWindow==beforeZoom&&heatmap.ReusedSites>0,
                        $"Returning to the previous zoom failed to reuse the same terrain samples. Expected {beforeZoom}, got {heatmap.DisplayedWindow}, reused {heatmap.ReusedSites}.");
                    Check(heatmap.MatchesLiveSurvey(),"Restored zoom detail disagrees with the live site survey.");
                    Debug.Log($"Survey zoom return reused {heatmap.ReusedSites} sites and matched 81 live survey readings.");
                    ClickSurvey(216+29*(int)LandUse.Commerce);
                    yield return null;
                    while(!heatmap.Ready||heatmap.ActiveCells==0)yield return null;
                    liveSession.RemoveRoad(id);
                    Check(!live.Roads.Roads.ContainsKey(id),"The survey test road could not be removed.");
                    for(int i=0;i<16;i++)yield return null;
                    Check(heatmap.ActiveCells==0,"Removed road left residual regional activity.");
                    Check(heatmap.AreaScore(startPoint)==0,"Removed street left a commerce hotspot.");
                    Call("ChooseBrush",BrushMode.Lower);
                    Check(!Read<bool>("surveyOpen")&&Read<bool>("editing"),"Switching tools did not close the survey.");
                    Check((bool)type.GetProperty("SoilVisible",flags).GetValue(workshop),
                        "Exiting survey mode did not restore the prior fertility overlay.");
                    yield break;
                }
                while(!Ready())yield return null;
                if(codeIndex>=0)
                {
                    CheckAutomaticSurvey(PreviewWorld());
                    Write("showStates",false);Write("showBorders",false);Write("showCities",false);
                    Shot("terrain");
                    Write("showStates",true);Write("showBorders",true);Write("showCities",true);
                }
                Shot("preview");
                Write("showSoil",true);
                Shot("soil");
                Write("showSoil",false);
                Call("ZoomPreview",16f,new Vector2(.5f,.5f));
                while(!(bool)type.GetProperty("HasRegion",flags).GetValue(workshop))
                {
                    Call("UpdateRegion");
                    yield return null;
                }
                Shot("detail");
                var preview=Read<object>("preview");
                var displayed=(GeneratedWorld)preview.GetType().GetField("World").GetValue(preview);
                var city=displayed.Counties.Find("city-0");
                Check(city!=null&&city.IsCity&&Read<bool>("showCities"),"Missing initial city.");
                Write("previewCenter",new Vector2((float)(city.Label.X/displayed.ExtentMetres),(float)(city.Label.Z/displayed.ExtentMetres)));
                Call("ClampPreview");
                while(!(bool)type.GetProperty("HasRegion",flags).GetValue(workshop))
                {
                    Call("UpdateRegion");
                    yield return null;
                }
                Shot("city");
                if(settlements)
                {
                    float scale=Read<float>("uiScale");
                    var center=TerrainWorkshop.PreviewChart(Screen.width/scale,Screen.height/scale).center*scale;
                    PaintHud(workshop,target,center);
                    Check(city.IsCountySeat&&Read<JurisdictionMap.Area>("previewStart")==city,
                        "The preview marker did not choose the county seat.");
                    Shot("seat-start",hover:center);
                }
                Write("showCities",false);
                Check(Read<bool>("showBorders"),"City overlay hid counties.");
                Shot("city-off");
                var first=Accept();
                yield return null;
                while(!Visible(TerrainMap.Depth-2))yield return null;
                var map=Read<TerrainMap>("map");
                Check(map.World==first&&map.IsProcedural&&map.Fertility(first.Start)>=0&&
                    map.Jurisdictions.CountyAt(first.Start)!=null,"The accepted world or its start is invalid.");
                for(int i=0;i<16;i++)yield return null;
                Shot("local");
                if(codeIndex>=0)yield break;
                if(settlements)
                {
                    Check(Read<MapPoint>("focus").Equals(city.Label),"The chosen seat was not the opening view.");
                    void Click(Vector2 point)=>PaintHud(workshop,target,point*Read<float>("uiScale"));
                    var toolbar=Read<Rect>("toolbar");
                    Click(new Vector2(toolbar.x+TerrainWorkshop.TabWidth*3.5f,toolbar.center.y));
                    yield return null;
                    Click(Read<Rect>("inspector").position+new Vector2(194,21));
                    yield return null;
                    Check(Read<bool>("seatDirectory"),"The county list did not open.");
                    Shot("county-directory");
                    Click(Read<Rect>("inspector").position+new Vector2(204,77));
                    for(int i=0;i<20;i++)yield return null;
                    var selection=Read<JurisdictionOverlay>("boundaries");
                    var seat=selection.Selected;
                    Shot("county-seat");
                    Check(seat?.IsCountySeat==true,"The county directory did not select the first seat.");
                    Check(Read<MapPoint>("focus").Equals(seat.Label),"The camera did not reach "+seat.Name);
                    Click(Read<Rect>("areaPanel").position+new Vector2(150,173));
                    yield return null;
                    Check(selection.Selected?.Id==seat.CountyId,"Seat did not link to its county.");
                    Shot("county-settlements");
                    Click(Read<Rect>("areaPanel").position+new Vector2(150,167));
                    for(int i=0;i<26;i++)yield return null;
                    Check(selection.Selected is {IsCity:true,IsCountySeat:false} other&&other.CountyId==seat.CountyId,
                        "The county list did not visit a second settlement.");
                    Shot("other-settlement");
                    yield break;
                }

                if(!Read<bool>("overlaysOpen"))Call("ToggleOverlays");
                PaintHud(workshop,target);
                if((bool)Call("LayerOn",0))ClickOverlay(workshop,target,2,0);
                ClickOverlay(workshop,target,4,1);
                Check(Read<bool>("showFertility")&&!(bool)Call("LayerOn",0),"Fertility was not independent.");
                ClickOverlay(workshop,target,2,0);
                Check(Read<bool>("showFertility")&&(bool)Call("LayerOn",0),"County lines were not enabled.");
                yield return null;
                Shot("overlays");
                ClickOverlay(workshop,target,4,1);
                Check(!Read<bool>("showFertility")&&(bool)Call("LayerOn",0),"County lines changed with fertility.");
                Call("CloseMenus");
                Call("FitWorld");
                for(int i=0;i<36;i++)yield return null;
                Check(Read<bool>("framingRegion")&&Visible(0),"Full map did not render.");
                Shot("full");
                var overlay=Read<JurisdictionOverlay>("boundaries");
                Check(map.World.States==displayed.States&&overlay.StateLines&&overlay.SettlementLines&&
                    overlay.StateLabels.Count>0,"The state survey or layer did not reach the playable map.");
                if(!Read<bool>("overlaysOpen"))Call("ToggleOverlays");
                PaintHud(workshop,target);
                ClickOverlay(workshop,target,2,1);
                Check(!overlay.StateLines&&overlay.Visible&&overlay.SettlementLines,"State toggle affected another boundary layer.");
                ClickOverlay(workshop,target,2,1);
                ClickOverlay(workshop,target,2,0);
                ClickOverlay(workshop,target,2,2);
                Check(overlay.StateLines&&!overlay.Visible&&!overlay.SettlementLines,"Could not isolate playable states.");
                Shot("states-play");
                ClickOverlay(workshop,target,2,0);
                ClickOverlay(workshop,target,2,2);
                Call("CloseMenus");
                Shot("states-restored");
                var stateLabel=overlay.StateLabels[0];
                PaintHud(workshop,target,stateLabel.Box.center*Read<float>("uiScale"));
                Check(Read<StateSurvey.State>("inspectedState")==stateLabel.State,"State name did not open its area table.");
                Shot("state-directory");
                Call("CloseMenus");
                Check(map.Jurisdictions.CityAt(city.Label)==city,"The preview and game use different city limits.");
                Call("SetFocus",city.Label.X,city.Label.Z);
                Write("range",19800f);
                Write("pitch",90f);
                Write("heading",180f);
                for(int i=0;i<50;i++)yield return null;
                Shot("limits");

                // Jump to a distant bank and force high-resolution tiles into view.
                const int n=WorldAtlas.Size;
                int site=-1;
                for(int i=n*n/4;i<n*n/3;i++)
                    if(first.Atlas.Water[i]==0&&first.Atlas.Water[i+1]==3&&i%n>n/2&&i%n<n-2){site=i;break;}
                Check(site>=0,"No river bank in reference seed.");
                Call("SetFocus",(site%n+.5)*first.CellSize,(site/n+.5)*first.CellSize);
                Write("range",1260f);
                Write("pitch",48f);
                yield return null;
                while(!Visible(TerrainMap.Depth-1))yield return null;
                for(int i=0;i<16;i++)yield return null;
                Shot("remote");
                if((bool)Call("LayerOn",0))Call("ToggleLayer",0);
                Write("range",650f);
                Write("pitch",18f);
                Write("heading",-75f);
                for(int i=0;i<45;i++)yield return null;
                Shot("horizon");

                // Pick a lowland catchment with visible tributaries. Show the
                // source at regional and local scale, with the same north-up view.
                var network=first.Shores.Streams;
                int root=-1,most=0;
                foreach(int i in network.Sources)
                {
                    int x=i%n,z=i/n;
                    if(x<100||x>n-100||z<100||z>n-100||first.Atlas.Surface[i]>300)continue;
                    int amount=0;
                    for(int row=-12;row<=12;row++)
                        amount+=network.Offsets[i+row*n+13]-network.Offsets[i+row*n-12];
                    if(amount>most){root=i;most=amount;}
                }
                Check(root>=0,"Missing headwater catchment.");
                Debug.Log($"Headwater view at {root%n}, {root/n} with {network.Indices.Length} stream references.");
                // Fixed atlas cells on Coastal 360183. Shoot the same switchbacks at
                // two scales, then a pocket bay and a double river mouth, north up.
                foreach(var view in new[]{
                    (name:"headwaters",x:root%n,z:root/n,range:24000f),
                    (name:"tributaries",x:root%n,z:root/n,range:11000f),
                    (name:"fork",x:root%n,z:root/n,range:4200f),
                    (name:"bends",x:1812,z:886,range:21000f),
                    (name:"banks",x:1812,z:886,range:6000f),
                    (name:"coast",x:1329,z:1158,range:24000f),
                    (name:"mouth",x:1255,z:1538,range:21000f),
                    (name:"headwaters-old",x:root%n,z:root/n,range:24000f),
                    (name:"tributaries-old",x:root%n,z:root/n,range:11000f),
                    (name:"bends-old",x:1812,z:886,range:21000f),
                    (name:"coast-old",x:1329,z:1158,range:24000f)})
                {
                    if(view.name=="headwaters-old"||view.name=="bends-old")
                    {
                        // Compare the very same locations, first without the
                        // stream textures, then without the PCW3 shore field.
                        Call("OpenWorldSetup");
                        var old=first.Recipe.Copy();
                        old.version=view.name=="headwaters-old"?3:2;
                        old.counties=8;
                        Write("draft",old);
                        Call("RequestPreview",true);
                        while(!Ready())yield return null;
                        if(old.version==3)Shot("upgrade");
                        var legacy=Accept();
                        Check(legacy.Shores?.Streams==null,"Legacy world still has headwaters.");
                        if(old.version==2)Check(legacy.Shores==null,"PCW2 still has PCW3 shorelines.");
                        while(map.World!=legacy)yield return null;
                        if((bool)Call("LayerOn",0))Call("ToggleLayer",0);
                    }
                    Write("heading",0f);
                    Write("pitch",90f);
                    var stream=Read<TerrainTiles>("tiles");
                    Call("SetFocus",(view.x+.5)*map.World.CellSize,(view.z+.5)*map.World.CellSize);
                    Write("range",view.range);
                    // Do not photograph a parent mesh while its children are streaming.
                    int quiet=0;
                    for(int frameIndex=0;frameIndex<360&&quiet<4;frameIndex++)
                    {
                        yield return null;
                        quiet=stream.LastMeshBuildCount==0?quiet+1:0;
                    }
                    Check(Read<float>("range")==view.range&&Read<float>("pitch")==90f,
                        "View changed while loading "+view.name);
                    Check(Visible(view.range<10000?10:9),"Expected local terrain in "+view.name);
                    Shot(view.name,true);
                }
                Call("OpenWorldSetup");
                Write("draft",new WorldRecipe{version=13,type="MT",seed=360183,hills=100});
                Call("RequestPreview",true);
                while(!Ready())yield return null;
                Shot("mountains");
                var next=Accept();
                yield return null;
                while(map.World!=next||!Visible(TerrainMap.Depth-2))yield return null;
                Check(map.World!=first&&map.Jurisdictions.Areas.Count>22&&map.Jurisdictions.Find("city-10")?.IsCountySeat==true&&map.Fertility(next.Start)>=0&&
                    !Read<bool>("showFertility"),"World replacement did not reset the map.");
                Shot("switched");

                int peak=0;
                for(int i=1;i<next.Atlas.Ground.Length;i++)
                    if(next.Atlas.Ground[i]>next.Atlas.Ground[peak])peak=i;
                double summitX=(peak%n+.5)*next.CellSize,summitZ=(peak/n+.5)*next.CellSize;
                if((bool)Call("LayerOn",0))Call("ToggleLayer",0);
                foreach(var view in new[]{
                    (name:"peaks",x:1164,z:790,range:74000f,pitch:21f),
                    (name:"foothills",x:1154,z:812,range:37000f,pitch:26f),
                    (name:"cliffs",x:1160,z:762,range:19000f,pitch:32f)})
                {
                    Call("SetFocus",(view.x+.5)*map.World.CellSize,(view.z+.5)*map.World.CellSize);
                    Write("heading",180f);
                    Write("range",view.range);
                    Write("pitch",view.pitch);
                    for(int i=0;i<95;i++)yield return null;
                    Shot(view.name,true);
                }
                Check(map.Height(new MapPoint(summitX,summitZ))>19000,"Summit missing from streamed terrain.");
                Call("OpenWorldSetup");
                var previousMountain=next.Recipe.Copy();
                previousMountain.version=3;
                previousMountain.counties=11;
                Write("draft",previousMountain);
                Call("RequestPreview",true);
                while(!Ready())yield return null;
                var oldRange=Accept();
                while(map.World!=oldRange)yield return null;
                if((bool)Call("LayerOn",0))Call("ToggleLayer",0);
                Call("SetFocus",1164.5*oldRange.CellSize,790.5*oldRange.CellSize);
                Write("heading",180f);
                Write("range",74000f);
                Write("pitch",21f);
                for(int i=0;i<95;i++)yield return null;
                Shot("peaks-old",true);

                Call("OpenWorldSetup");
                Write("draft",new WorldRecipe{type="RV",seed=4812,rivers=84,lakes=36,hills=67});
                Call("RequestPreview",true);
                while(!Ready())yield return null;
                Shot("valley");
                var valley=Read<object>("preview");
                var valleyWorld=(GeneratedWorld)valley.GetType().GetField("World").GetValue(valley);
                int onRiver=0;
                for(int i=0;i<n*n;i++)
                    if(valleyWorld.Atlas.Water[i]==3&&valleyWorld.Atlas.ValleyTrunk[i]&&
                        (i%n==n/2||i/n==n/2)){onRiver=i;break;}
                Check(onRiver>0,"Missing river valley trunk.");
                Call("ZoomPreview",16f,new Vector2(.5f,.5f));
                Write("previewCenter",new Vector2((onRiver%n+.5f)/n,(onRiver/n+.5f)/n));
                Call("ClampPreview");
                while(!(bool)type.GetProperty("HasRegion",flags).GetValue(workshop))
                {
                    Call("UpdateRegion");
                    yield return null;
                }
                Shot("river-border");
                Write("showBorders",false);
                Check(Read<bool>("showCities"),"County overlay hid cities.");
                Shot("river-border-off");
            }
            finally
            {
                RenderTexture.ReleaseTemporary(target);
                Destroy(frame);
            }
        }

        // -governmentSmoke follows a pin through founding, then navigates
        // the live directory. With -manual use open land instead of a farm.
        static IEnumerator GovernmentSmoke(TerrainWorkshop workshop,RenderTexture target,Action<string,bool,Vector2?> shot,
            TerrainMap map,JurisdictionMap.Area seat,JurisdictionMap.Area county,bool roads,string suffix)
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var type=typeof(TerrainWorkshop);
            T Read<T>(string name)=>(T)type.GetField(name,flags).GetValue(workshop);
            void Write(string name,object value)=>type.GetField(name,flags).SetValue(workshop,value);
            object Call(string method,params object[] args)=>type.GetMethod(method,flags).Invoke(workshop,args);
            static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
            void Capture(string name)=>shot("gov-"+name+"-"+suffix,false,null);
            void Click(string panel,float x,float y)
            {
                var p=Read<Rect>(panel).position+new Vector2(x,y);
                Check((bool)Call("OnFixedInterface",p),panel+" did not reserve its click.");
                PaintHud(workshop,target,p*Read<float>("uiScale"));
            }
            bool Page(string id)=>Read<bool>("governmentOpen")&&!Read<bool>("surveyOpen")&&Read<string>("governmentId")==id;
            bool Pinned(MapPoint p)=>Read<bool>("surveyOpen")&&Read<bool>("surveyGovernment")&&!Read<bool>("surveyTint")&&
                !Read<bool>("governmentOpen")&&Read<MapPoint?>("surveyPin")?.Equals(p)==true;

            // The pin must update without asking the player to select the seat again.
            Write("nextSurvey",0f);
            Write("range",530f);
            Write("pitch",60f);
            for(int i=0;i<45;i++)yield return null;
            var city=Read<GovernmentSurvey.Address>("surveyAddress");
            Check(Pinned(seat.Label)&&city.Town?.Limits.Id==seat.Id&&city.Authority==seat.Name&&
                city.Provider==county.Name&&city.State==map.World.States.StateFor(county),"Pin missed the change of government.");
            Capture("city-pin");
            Click("surveyPanel",45,16);
            Check(!Read<bool>("surveyGovernment"),"Cannot switch back to the land survey.");
            yield return null;
            Capture("land");
            Click("surveyPanel",140,87);
            Check(Pinned(seat.Label),"Authority link lost the pin or left the heatmap on.");
            Click("surveyPanel",140,232);
            Check(Page(county.Id),"Property survey linked to the wrong county.");
            yield return null;
            Capture("county");
            Click("governmentPanel",85,313);
            Check(Page(seat.Id),"First county row did not open its permanent seat.");
            for(int i=0;i<45;i++)yield return null;
            Capture("city");
            Click("governmentPanel",248,17);
            Check(Pinned(seat.Label)&&Read<float>("range")==530f,"Back to pin lost the property or zoom level.");
            Call("ToggleLandSurvey");
            Call("FitWorld");
            for(int i=0;i<32;i++)yield return null;
            Click("banner",35,20);
            Check(Page(null)&&Read<StateSurvey.State>("governmentState")==null,"Crest did not open the nation.");
            yield return null;
            Capture("nation");
            Check(Read<IList>("governmentRows").Count==map.World.States.Areas.Count,"Nation lost a state.");
            Click("governmentPanel",85,313);
            var state=Read<StateSurvey.State>("governmentState");
            Check(Page(null)&&state!=null,"State row did not open a state.");
            for(int i=0;i<32;i++)yield return null;
            Capture("state");
            Check(Read<IList>("governmentRows").Count==state.CountyCount,"Wrong number of counties in state.");
            Click("governmentPanel",85,313);
            var first=map.Jurisdictions.Find(Read<string>("governmentId"));
            Check(first is {IsCity:false}&&map.World.States.StateFor(first)==state,"State linked to the wrong county.");
            Call("FilterGovernment",seat.Name);
            for(int i=0;i<25;i++)yield return null;
            Capture("search");
            Click("governmentPanel",85,131);
            Check(Page(seat.Id)&&Read<string>("governmentQuery")=="","Search missed the seat or retained its query.");
            yield return null;
            Click("governmentPanel",85,313);
            Check(Page(county.Id),"City did not link back to the founding county.");
            yield return null;
            Click("governmentPanel",85,352);
            Check(Page(county.Id)&&Read<bool>("governmentRural"),"County is missing its unincorporated land.");

            Call("CloseGovernment");
            MapPoint? rural=null;
            if(roads)
            {
                foreach(var farm in map.Farms.Farms.Values)
                {
                    if(map.Jurisdictions.CityAt(farm.Home)!=null||map.Jurisdictions.CountyAt(farm.Home)==null)continue;
                    rural=farm.Home;
                    if(county.Contains(farm.Home))break;
                }
            }
            else for(int i=1;i<=12;i++)
            {
                var p=new MapPoint(seat.Label.X+500*i,seat.Label.Z);
                if(county.Contains(p)&&map.Jurisdictions.CityAt(p)==null&&!map.Suitability.At(p.X,p.Z).Wet)
                {rural=p;break;}
            }
            Check(rural.HasValue,"Missing an unincorporated property.");
            var point=rural.Value;
            var owner=map.Jurisdictions.CountyAt(point);
            Call("SetFocus",point.X,point.Z);
            Write("range",430f);
            Write("pitch",57f);
            if(roads)Check((bool)Call("InspectProperty",point),"Farmhouse click was ignored.");
            else Call("InspectGovernment",point);
            for(int i=0;i<60;i++)yield return null;
            var address=Read<GovernmentSurvey.Address>("surveyAddress");
            Check(Pinned(point)&&address.Town==null&&address.Authority==owner.Name&&address.Provider==owner.Name&&
                address.County==owner&&address.State==map.World.States.StateFor(owner),"Rural property has the wrong local government.");
            Capture(roads?"farm":"open-land");
            Click("surveyPanel",140,296);
            Check(Page(owner.Id)&&Read<bool>("governmentRural"),"Property did not link to rural addresses.");
            yield return null;
            Capture("rural");
            if(roads)
            {
                Click("governmentPanel",85,313);
                yield return null;
                Check(Read<MapPoint?>("surveyPin") is MapPoint home&&Pinned(home)&&map.Farms.At(home)!=null&&
                    Read<GovernmentSurvey.Address>("surveyAddress").County==owner,"Could not return to a county farmhouse.");
            }
        }

        // Compare paired renders so the expected 50% tint includes the actual
        // ground texture and lighting. Water and buildings can obscure a sample.
        static bool PhaseRenderMatches(Camera camera,TerrainMap map,JurisdictionMap.Area city)
        {
            var phases=camera.GetComponent<CityPhaseOverlay>();
            if(!phases.enabled)return false;
            var target=RenderTexture.GetTemporary(832,468,24);
            var previousTarget=camera.targetTexture;
            var previousActive=RenderTexture.active;
            var pixels=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            try
            {
                camera.targetTexture=target;
                Color32[] Read(bool show)
                {
                    phases.enabled=show;
                    camera.Render();
                    RenderTexture.active=target;
                    pixels.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
                    return pixels.GetPixels32();
                }
                var plain=Read(false);
                var tinted=Read(true);
                int inner=0,outer=0,visible=0,inside=0,exterior=0,misses=0;
                double span=Math.Max(city.maxX-city.minX,city.maxZ-city.minZ);
                for(int z=0;z<=26;z++)
                for(int x=0;x<=26;x++)
                {
                    var p=new MapPoint(city.minX+(city.maxX-city.minX)*(x-3)/20,
                        city.minZ+(city.maxZ-city.minZ)*(z-3)/20);
                    if(city.NearEdge(p,(float)(span*.025))||map.WaterKind(p.X,p.Z)!=0)continue;
                    // A subpixel road can cover part of the sample. Its own
                    // material is deliberately excluded from the heatmap.
                    if(map.Roads.Pick(p,6+(float)span*.006f,out _)!=null)continue;
                    var screen=camera.WorldToViewportPoint(p.RelativeTo(phases.Origin,map.Height(p)));
                    if(screen.z<=0||screen.x<=.02f||screen.x>=.98f||screen.y<=.02f||screen.y>=.98f)continue;
                    int i=(int)(screen.y*target.height)*target.width+(int)(screen.x*target.width);
                    Color before=plain[i],after=tinted[i];
                    if(!city.Contains(p))
                    {
                        if(map.Jurisdictions.CityAt(p)!=null)continue;
                        ++exterior;
                        if(Error(before,after)>.03f)misses++;
                        continue;
                    }
                    ++inside;
                    if(Error(before,after)<.015f)continue;
                    ++visible;
                    float t=city.SettlementPhase(p);
                    var tint=SuitabilityOverlay.ColorFor(Mathf.RoundToInt(t*100));
                    if(Error(Color.Lerp(before,tint,.5f),after)>.085f)
                    {
                        if(misses<3)Debug.Log($"Phase sample {p.X:F0}, {p.Z:F0} phase {t:F2}, before {before}, tinted {after}, target {Color.Lerp(before,tint,.5f)}");
                        misses++;
                    }
                    if(t<.3f)inner++;
                    if(t>.72f)outer++;
                }
                Debug.Log($"Phase render samples: {inner} inner, {outer} fringe, {visible}/{inside} exposed ground, {exterior} exterior, {misses} mismatches.");
                return inner>0&&outer>0&&exterior>0&&visible>inside*.55f&&misses<=2;
            }
            finally
            {
                phases.enabled=true;
                camera.targetTexture=previousTarget;RenderTexture.active=previousActive;
                RenderTexture.ReleaseTemporary(target);Destroy(pixels);
            }
            static float Error(Color a,Color b)=>Mathf.Max(Mathf.Abs(a.r-b.r),Mathf.Max(Mathf.Abs(a.g-b.g),Mathf.Abs(a.b-b.b)));
        }

        static IEnumerator MeasureFarmPace(TerrainWorkshop workshop,TerrainMap map,TerrainSession session)
        {
            const int warmup=200,count=2048;
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var type=typeof(TerrainWorkshop);
            var focus=type.GetField("focus",flags);
            var range=type.GetField("range",flags);
            var frames=new double[count];
            var farms=new double[count];
            var cities=new double[count];
            var known=new HashSet<int>(map.Farms.Farms.Keys);
            int expansions=0,foundings=0;
            map.Farms.Changed+=CountChange;
            try
            {
                for(int i=-warmup;i<0;i++){Pan(i+1);yield return null;}
                expansions=foundings=0;
                double start=session.Clock.Seconds;
                for(int i=0;i<count;i++)
                {
                    Pan(i+1);
                    yield return null;
                    // unscaledDeltaTime measures the preceding rendered frame.
                    if(i!=0)frames[i-1]=Time.unscaledDeltaTime*1000d;
                    farms[i]=session.LastFarmGrowthMilliseconds;
                    cities[i]=session.LastCityGrowthMilliseconds;
                }
                if(!session.AutomaticFarmsEnabled||session.SimulationSpeed!=3||session.Clock.Seconds<=start)
                    throw new InvalidOperationException("Automatic farm growth did not run at 3x.");
                double elapsed=session.Clock.Seconds-start;
                int expanded=expansions,created=foundings;
                yield return null;
                frames[^1]=Time.unscaledDeltaTime*1000d;
                if(expanded==0||created==0)throw new InvalidOperationException("The farm survey did not produce both growth and new holdings.");
                Debug.Log($"Farm pace {map.World.Recipe.Code}, {map.Farms.Farms.Count} farms, {Screen.width}x{Screen.height}, 3x, {warmup} warmup, "+
                    $"{count} frames, {elapsed:F2} simulated seconds, {expanded} farm expansions, {created} new farms.");
                Report("frame_interval_ms",frames);
                Report("farm_growth_ms",farms);
                Report("city_growth_ms",cities);
            }
            finally {map.Farms.Changed-=CountChange;}

            void Pan(int step)
            {
                double phase=step*2*Math.PI/count;
                focus.SetValue(workshop,new MapPoint(1036285.16676803+5200*Math.Sin(phase),
                    1000584.4473909+3300*Math.Sin(phase*2)));
                range.SetValue(workshop,37541.82f+(float)(8300*Math.Sin(phase*3)));
            }
            void CountChange(FarmSimulation.Farm farm,FarmParcel[] added)
            {
                if(added==null||added.Length==0)return;
                if(known.Add(farm.Id))foundings++;
                else expansions++;
            }
            static void Report(string label,double[] samples)
            {
                Array.Sort(samples);
                double sum=0;
                int over16=0,over33=0;
                foreach(double ms in samples)
                {
                    sum+=ms;
                    if(ms>16.67)over16++;
                    if(ms>33.3)over33++;
                }
                int n=samples.Length;
                Debug.Log($"Farm pace {label} mean {sum/n:F3}, p95 {samples[(int)Math.Ceiling(n*.95)-1]:F3}, "+
                    $"p99 {samples[(int)Math.Ceiling(n*.99)-1]:F3}, max {samples[^1]:F3}, "+
                    $"over 16.67 ms {over16}/{n}, over 33.3 ms {over33}/{n}");
            }
        }

        static (FarmSimulation.Farm farm,MapPoint point,float range) SharedFarmLane(TerrainMap map)
        {
            // Identify a real shared trunk by walking the two or more routes
            // from independent farmyards. Prefer a fork with several yards in view.
            var served=new Dictionary<RoadNetwork.Path,List<FarmSimulation.Farm>>();
            foreach(var farm in map.Farms.Farms.Values)
            {
                int id=farm.AccessRoad;
                while(map.Roads.Roads.TryGetValue(id,out var path)&&path.Road.farmConnector)
                {
                    if(!served.TryGetValue(path,out var list))served.Add(path,list=new());
                    if(list.Count>0&&list[^1]==farm)throw new InvalidOperationException("Cyclic farm lane.");
                    list.Add(farm);
                    id=path.Road.startRoadId;
                }
            }
            int best=-1;
            var choice=(farm:(FarmSimulation.Farm)null,point:default(MapPoint),range:0f);
            foreach(var (path,users) in served)
            {
                if(users.Count<2)continue;
                foreach(var node in path.Junctions)
                {
                    int arms=0;
                    foreach(var arm in node.Arms)if(arm.Road.Road.farmConnector)arms++;
                    if(arms<3)continue;
                    int visible=0;
                    float farthest=0;
                    foreach(var user in users)
                    {
                        float distance=user.Home.RelativeTo(node.Point,0).magnitude;
                        if(distance<=12000)visible++;
                        farthest=Math.Max(farthest,distance);
                    }
                    int score=100*visible+users.Count;
                    if(score<=best)continue;
                    best=score;
                    choice=(users[0],node.Point,Mathf.Clamp(3*farthest,15000,36000));
                }
            }
            if(best<0)throw new InvalidOperationException("No junction serves multiple farmyards.");
            Debug.Log($"Farm pace shared lane at {choice.point.X:F1}, {choice.point.Z:F1}, range {choice.range:F0} m.");
            return choice;
        }

        // Hidden Windows players can skip back-buffer and IMGUI repaints.
        // Give the real workshop GUI its own offscreen paint event in this test player.
        static void PaintHud(TerrainWorkshop workshop,RenderTexture target,Vector2? click=null,Vector2? hover=null,
            Vector2? mapHover=null)
        {
            const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
            var utility=typeof(GUIUtility);
            var state=Activator.CreateInstance(utility.Assembly.GetType("UnityEngine.ObjectGUIState"),true);
            var previous=RenderTexture.active;
            GL.PushMatrix();
            try
            {
                if(!click.HasValue&&Camera.main)
                {
                    var camera=Camera.main;
                    var old=camera.targetTexture;
                    camera.targetTexture=target;
                    try { camera.Render(); }
                    finally { camera.targetTexture=old; }
                }
                RenderTexture.active=target;
                if(!Camera.main)GL.Clear(true,true,Color.black);
                GL.LoadPixelMatrix(0,target.width,target.height,0);
                if(click.HasValue)
                {
                    Send(EventType.MouseDown);
                    Send(EventType.MouseUp);
                }
                else Send(EventType.Repaint);
                void Send(EventType kind)
                {
                    utility.GetMethod("BeginContainer",flags).Invoke(null,new[]{state});
                    try
                    {
                        Event.current=new Event{type=kind,button=0,mousePosition=click??new Vector2(-1,-1)};
                        utility.GetMethod("BeginGUI",flags).Invoke(null,new object[]{0,workshop.GetInstanceID(),0});
                        const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
                        bool inspectMap=mapHover.HasValue&&mapHover.Value.x>=0;
                        if(click.HasValue||hover.HasValue||inspectMap)
                        {
                            // Applying GUI.matrix restores the native pointer. Inject at the
                            // same logical coordinates used by the already scaled HUD.
                            bool setup=(bool)typeof(TerrainWorkshop).GetProperty("WorldSetupOpen",instance).GetValue(workshop);
                            if(!setup)typeof(TerrainWorkshop).GetMethod("Layout",instance).Invoke(workshop,null);
                            if(inspectMap)
                            {
                                // Draw the map at screen coordinates, then restore
                                // the same pointer for the scaled inspection card.
                                Event.current.mousePosition=mapHover.Value;
                                typeof(TerrainWorkshop).GetMethod("DrawRegionalOverlays",instance).Invoke(workshop,null);
                            }
                            float scale=(float)typeof(TerrainWorkshop).GetField("uiScale",instance).GetValue(workshop);
                            var previousMatrix=GUI.matrix;
                            GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
                            Event.current.mousePosition=(click??hover??mapHover.Value)/scale;
                            try { typeof(TerrainWorkshop).GetMethod(setup?"DrawWorldSetup":"DrawHud",instance).Invoke(workshop,null); }
                            finally { GUI.matrix=previousMatrix; }
                        }
                        else
                        {
                            // World overlays read screen pixels before the HUD scales its controls.
                            if(mapHover.HasValue)Event.current.mousePosition=mapHover.Value;
                            typeof(TerrainWorkshop).GetMethod("OnGUI",instance).Invoke(workshop,null);
                        }
                    }
                    finally { utility.GetMethod("EndContainer",flags).Invoke(null,null); }
                }
            }
            finally
            {
                GL.PopMatrix();
                RenderTexture.active=previous;
                (state as IDisposable)?.Dispose();
            }
        }

        // Exercise both levels with real pointer events. A negative row clicks the clear-all footer.
        static void ClickOverlay(TerrainWorkshop workshop,RenderTexture target,int category,int row)
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var type=typeof(TerrainWorkshop);
            T Read<T>(string name)=>(T)type.GetField(name,flags).GetValue(workshop);
            object Call(string method,params object[] args)=>type.GetMethod(method,flags).Invoke(workshop,args);
            void Click(Vector2 point)
            {
                if(!(bool)Call("OnFixedInterface",point))throw new InvalidOperationException("Overlay passes clicks to the map: "+point);
                PaintHud(workshop,target,point*Read<float>("uiScale"));
                Call("Layout");
            }
            Call("Layout");
            if(Read<int>("overlayCategory")!=category)Click(((Rect)Call("OverlayTabRect",category)).center);
            if(Read<int>("overlayCategory")!=category)throw new InvalidOperationException("Cannot open overlay category "+category);
            var panel=Read<Rect>("overlayPanel");
            Click(new Vector2(panel.center.x,row<0?panel.yMax-16:panel.y+48+row*30));
        }

        static IEnumerator HudSmoke(TerrainWorkshop workshop,bool signal)
        {
            typeof(TerrainWorkshop).GetField("openWorkshop",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(workshop,true);
            // Allow terrain streaming to settle before the first offscreen render.
            for(int i=0;i<120;i++)yield return null;
            var target=RenderTexture.GetTemporary(Screen.width,Screen.height,24);
            try
            {
                var steps=ExerciseHud(workshop,target,signal);
                while(steps.MoveNext())yield return steps.Current;
            }
            finally {RenderTexture.ReleaseTemporary(target);}
        }

        static IEnumerator ExerciseHud(TerrainWorkshop workshop,RenderTexture hudTarget,bool signal)
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var type=typeof(TerrainWorkshop);
            T Read<T>(string field)=>(T)type.GetField(field,flags).GetValue(workshop);
            object Call(string method,params object[] args)=>type.GetMethod(method,flags).Invoke(workshop,args);
            var folder=Path.GetFullPath(Path.Combine(Application.dataPath,"..",signal?"SignalShots":"CoastlineShots"));
            Directory.CreateDirectory(folder);
            var session=Read<TerrainSession>("session");
            // Warm up the styles before sending pointer events in an invisible player.
            PaintHud(workshop,hudTarget);
            Check(Read<bool>("collapsed")&&!Read<bool>("overlaysOpen"),"HUD did not start compact.");
            if(signal)Shot("00-workshop");
            Tab(0);
            Click(Read<Rect>("overlayButton").center);
            bool original=Read<bool>("contours");
            Layer(4,0);
            Check(Read<bool>("contours")!=original,"Contour switch did not change the map.");
            Layer(4,0);
            yield return null;
            Check(Read<bool>("overlaysOpen")&&Read<bool>("contours")==original,"Overlay menu failed to open or restore the layer.");
            Shot("01-terrain","overlayControls","overlayPanel","contextRow");

            Click(Read<Rect>("overlayButton").center);
            ClickRow(378); // Flatten
            Slot("simulationControls",2,5);
            Slot("simulationControls",0,5);
            double paused=workshop.Clock.Seconds;
            yield return null;
            Check(!Read<bool>("overlaysOpen")&&Read<bool>("editing")&&Read<BrushMode>("brushMode")==BrushMode.Flatten,
                $"Flatten did not activate. overlays: {Read<bool>("overlaysOpen")}, editing: {Read<bool>("editing")}, brush: {Read<BrushMode>("brushMode")}, rate: {session.SimulationSpeed}.");
            Check(session.SimulationSpeed==0&&workshop.Clock.Seconds==paused,"Pause did not freeze the shared clock.");
            Shot("02-flatten","contextRow","contextSettings");

            Slot("simulationControls",0,5);
            Tab(1);
            yield return null;
            Check(session.SimulationSpeed==3,"Resume did not restore the previous rate.");
            Check(!Read<bool>("editing")&&Read<bool>("roadTool"),"Roads did not replace the terrain brush.");
            var roads=new[]{RoadType.LocalStreet,RoadType.Arterial,RoadType.Collector,RoadType.NarrowLane,
                RoadType.RuralGravel,RoadType.RegionalHighway,RoadType.Interstate};
            var palette=Read<Rect>("roadPalette");
            var formation=Read<Rect>("roadFormation");
            Check(formation.yMax<=palette.y&&palette.yMax<=Read<Rect>("toolbar").y&&
                !palette.Overlaps(Read<Rect>("navigation"))&&!palette.Overlaps(Read<Rect>("zoomBar")),
                "Road palette overlaps tabs, formation controls, or minimap.");
            var artwork=Read<Dictionary<string,Texture2D>>("hudArt");
            for(int i=roads.Length-1;i>=0;i--)
            {
                Check(artwork.TryGetValue("surface"+i,out var texture)&&texture,"Missing road preview for "+roads[i]);
                Slot("roadPalette",i,roads.Length);
                Check(Read<RoadType>("roadType")==roads[i],"Wrong road selected at slot "+i);
            }
            Click(Read<Rect>("roadRemove").center);
            Check(Read<object>("roadMode").ToString()=="Remove","Removal not selectable.");
            foreach(int i in new[]{0,2,1})
            {
                Slot("roadFormation",i,3);
                Check(Convert.ToInt32(Read<object>("roadMode"))==i&&Read<RoadType>("roadType")==RoadType.LocalStreet,
                    "Road formation changed the selection or did not activate.");
            }
            Shot("03-roads","roadPalette","roadFormation","roadStructures","roadRemove");
            Tab(1);
            Check(Read<bool>("collapsed")&&!Read<bool>("roadTool")&&!(bool)Call("OnFixedInterface",palette.center),
                "Collapsing Roads retained an active tool or hidden hit area.");
            Tab(1);

            float compact=Read<Rect>("navigation").width;
            var mini=Read<Rect>("overviewRect");
            Click(new Vector2(mini.xMax-15,mini.y+15));
            yield return null;
            Check(Read<Rect>("navigation").width>compact,"Minimap did not expand.");
            Shot("04-minimap");
            Call("CloseMenus");
            for(int tab=2;tab<=4;tab++)
            {
                Tab(tab);
                yield return null;
                Check(Read<int>("activeTab")==tab,"Category click failed.");
                Shot(new[]{"05-water","06-cities","07-farms"}[tab-2],"contextRow");
                if(tab==3&&signal)
                {
                    session.SetSimulationSpeed(0);
                    var region=Read<TerrainMap>("map");
                    double middle=TerrainMap.Extent*.5;
                    var hub=new MapPoint(TerrainMap.ShoreX(middle)+21500,middle+8000);
                    MapPoint Near(float x,float z)=>new(hub.X+x,hub.Z+z);
                    region.BeginStroke();region.Dab(hub,950,1,7,BrushMode.Flatten,100);region.EndStroke();
                    Check(session.BuildRoad(RoadRequest.Between(Near(-530,0),Near(530,0),null,type:RoadType.LocalStreet)),
                        "Factory street was rejected.");
                    View(hub,41,0,320);
                    ClickRow(310);
                    Check(Read<object>("cityTool").ToString()=="Factory"&&session.PlaceIndustry(Near(-78,30),IndustryKind.Factory),
                        "Factory button or placement failed.");
                    ClickRow(430);
                    Check(Read<object>("cityTool").ToString()=="Plaza"&&session.PlaceIndustry(Near(75,32),IndustryKind.Plaza),
                        "Factory plaza button or placement failed.");
                    for(int i=0;i<80;i++)yield return null;
                    Check(region.Towns.Workplaces.Count==2&&region.Towns.EconomyAt(hub).Households==153,
                        "Missing employers or household demand.");
                    Shot("06-factories","contextRow","inspector");
                    ClickRow(180);
                    Check(Read<object>("cityTool").ToString()=="Place","Place city no longer selectable.");
                    ClickRow(55);
                    Check(Read<object>("cityTool").ToString()=="Directory","City directory no longer selectable.");
                }
            }
            bool farms=session.AutomaticFarmsEnabled;
            ClickRow(308); // Automatic farms
            Check(session.AutomaticFarmsEnabled!=farms,"Farm growth toggle was ignored.");
            ClickRow(308);
            Tab(5);
            Check((string)Call("CaptureTool")=="Measure distance","Distance control failed to open.");
            ClickRow(150);
            Check((string)Call("CaptureTool")=="Measure area","Area control failed to open.");
            if(signal)Shot("07-measure","contextRow");
            Click(Read<Rect>("overlayButton").center);
            Layer(0,0);
            Layer(0,1);
            Check(Read<bool>("structureOverlay")&&Read<bool>("roadOverlay"),"Road overlay controls are not independent.");
            Layer(6,0);
            Layer(6,1);
            Check(Read<bool>("waterDepthOverlay")&&Read<bool>("shorelineOverlay")&&Read<bool>("roadOverlay"),
                "Switching overlay categories lost an enabled layer.");
            yield return null;
            var waterLayers=Shader.GetGlobalVector("_CountyWaterOverlay");
            Check(waterLayers.x==1&&waterLayers.y==1,"Water overlays did not reach the renderer.");
            if(signal)Shot("07-water-overlays","overlayPanel");
            Layer(6,-1);
            yield return null;
            Check(Shader.GetGlobalVector("_CountyWaterOverlay")==Vector4.zero,"Water tint persisted after Clear all.");
            Check((int)Call("ActiveLayerCount")==0,"Clear all left an overlay visible.");
            Check(session.AutomaticFarmsEnabled==farms,"Clearing overlays changed farm growth.");
            if(signal)
            {
                Tab(1);
                Layer(0,1);
                Slot("roadStructures",2,4);
                Check(Read<RoadStructure>("roadStructure")==RoadStructure.Bridge,"Bridge tool missing.");
                Slot("roadFormation",2,3);
                Check(!Read<Rect>("roadSpacingBox").Overlaps(Read<Rect>("roadOffset")),
                    "Parallel spacing overlaps bridge elevation.");
                Shot("08-road-overlays","overlayControls","overlayPanel","roadStructures","roadOffset","roadSpacingBox");
                Slot("roadStructures",3,4);
                Check(Read<RoadStructure>("roadStructure")==RoadStructure.Tunnel,"Tunnel tool missing.");
                Slot("roadFormation",0,3);
                Click(Read<Rect>("menuButton").center);
                Check(Read<bool>("menuOpen")&&!Read<bool>("overlaysOpen"),"Workshop menu did not replace overlays.");
                Shot("09-menu","optionsPanel");
                Click(Read<Rect>("sessionButton").center);
                Check(Read<bool>("multiplayerOpen")&&!Read<bool>("menuOpen"),"Multiplayer menu did not replace workshop menu.");
                Shot("10-multiplayer","networkPanel");
                Debug.Log("Signal smoke passed: compact HUD, all six tabs, seven road types, formation and structure tools, overlays, pause, minimap and menus. "+folder);
                yield break;
            }
            Call("ChooseTab",0);
            session.SetSimulationSpeed(0);
            var map=Read<TerrainMap>("map");
            var center=map.Jurisdictions.Find("kingsford").Label;
            MapPoint At(float x,float z)=>new(center.X+x,center.Z+z);
            map.BeginStroke();map.Dab(center,600,1,1.5f,BrushMode.Flatten,160);map.EndStroke();
            // Independent topology fixture bypasses the road tool's auto-snap.
            var test=new TerrainMap(manualRoadsOnly:true);
            var planner=test.Towns;
            int segment=0;
            void Link(int x,int z,int endX,int endZ)
            {
                Check(test.Roads.Add(new RoadRecord{id=++segment,x0=center.X+x,z0=center.Z+z,
                    x1=center.X+endX,z1=center.Z+endZ,y0=160,y1=160,type=RoadType.LocalStreet}),"Invalid test road");
            }
            Link(-400,-400,400,-400);Link(-400,400,400,400);
            Link(-400,-400,-400,400);Link(400,-400,400,385);
            while(!planner.StepNetwork())yield return null;
            Check(planner.Blocks.Count==0&&planner.Network.Gaps.Count>0,"Near miss closed an open loop.");
            test.Roads.Remove(4);Link(400,-400,400,400);
            while(!planner.StepNetwork())yield return null;
            Check(planner.Blocks.Count==1&&planner.Blocks[0].Face.Area>100,"Expected a large enclosure.");
            while(!planner.StepPlan(planner.Blocks[0],null))yield return null;
            Check(planner.Blocks[0].Lots.Count>0,"Large enclosure was skipped.");
            Link(0,-400,0,400);
            while(!planner.StepNetwork())yield return null;
            Check(planner.Blocks.Count==2&&planner.Blocks.TrueForAll(b=>b.Face.Area<100),"Large block did not split.");
            test.Roads.Remove(6);
            while(!planner.StepNetwork())yield return null;
            Check(planner.Blocks.Count==1&&planner.Blocks[0].Face.Area>100,"Removing a street did not merge blocks.");
            void Street(MapPoint a,MapPoint b,MapPoint? curve=null)=>
                Check(session.BuildRoad(RoadRequest.Between(a,b,curve,type:RoadType.LocalStreet)),"Block fixture road failed.");
            Street(At(-225,-82),At(225,-82));Street(At(-225,82),At(225,82));
            Street(At(-200,-82),At(-200,82),At(-229,0));Street(At(200,-82),At(200,82));
            var sim=map.Towns;
            while(!sim.StepNetwork())yield return null;
            Check(sim.Blocks.Count==1,"Curved enclosure was missed.");
            while(!sim.StepPlan(sim.Blocks[0],session.WaterCover))yield return null;
            Street(At(0,-82),At(0,82));
            while(!sim.StepNetwork())yield return null;
            Check(sim.Blocks.Count==2&&sim.Blocks[0].Face.Tint!=sim.Blocks[1].Face.Tint,"Split faces were not distinct.");
            Check(session.PlaceTown(At(75,-82)),"Could not start the block test town.");
            Call("SetFocus",center.X,center.Z);
            type.GetField("pitch",flags).SetValue(workshop,90f);
            type.GetField("range",flags).SetValue(workshop,555f);
            type.GetField("heading",flags).SetValue(workshop,0f);
            if(!Read<bool>("overlaysOpen"))Call("ToggleOverlays");
            void Toggle(int index)=>Layer(5,index);
            Toggle(0);
            for(int i=0;i<150;i++)yield return null;
            Check(sim.Blocks.TrueForAll(b=>b.Ready&&b.Lots.Count>0&&b.History.Count>=2),"Missing proposals or split history.");
            Shot("08-blocks","overlayControls");
            int count=0;
            foreach(var block in sim.Blocks)count+=block.Lots.Count;
            sim.Advance(session.Clock.Seconds+10,session.WaterCover);
            int left=0;
            foreach(var block in sim.Blocks)left+=block.Lots.Count;
            Check(left<count,"Household growth did not consume a planned property.");
            for(int i=1;i<7;i++)
            {
                Toggle(i);Check((bool)Call("LayerOn",5+i),"Planning switch failed "+i);
            }
            for(int i=0;i<10;i++)yield return null;
            type.GetField("selectedBlockPoint",flags).SetValue(workshop,At(50,30));
            Shot("09-combined","overlayControls");
            Check(((string)Call("BlockReport")).Contains("Road split or merge"),"Replanning history missing from diagnostics.");
            Layer(5,-1);
            for(int i=0;i<12;i++)Check(!(bool)Call("LayerOn",i),"Clear all missed a planning layer.");
            Toggle(1);Toggle(2);Toggle(3);
            for(int i=0;i<12;i++)yield return null;
            Shot("10-plans","overlayControls");
            Check(Read<System.Collections.Generic.Dictionary<TownSimulation.Claim,BlockDisplay.Lot>>("roadside").Count>0,"Missing roadside household diagnostics.");
            Debug.Log($"Block survey passed: {count} proposals, {left} after growth, seven planning switches.");
            Layer(5,-1);
            Layer(0,1);
            Check(Read<bool>("structureOverlay"),"Structure map toggle failed.");
            Layer(0,-1);
            Check(!Read<bool>("structureOverlay"),"Clear all retained structure map.");
            Call("CloseMenus");
            Call("ChooseTab",1);
            Call("Layout");
            Slot("roadStructures",2,4);
            Check(Read<RoadStructure>("roadStructure")==RoadStructure.Bridge,"Bridge tool missing.");
            var site=At(0,1900);
            map.BeginStroke();map.Dab(site,990,1,1.5f,BrushMode.Flatten,100);map.EndStroke();
            MapPoint Here(float x,float z)=>new(site.X+x,site.Z+z);
            var cross=RoadRequest.Between(Here(0,-210),Here(0,225),null,type:RoadType.LocalStreet);
            Check(session.BuildRoad(cross),"Surface fixture failed.");
            var span=RoadRequest.Between(Here(-225,0),Here(225,0),Here(0,54),type:RoadType.Collector);
            span.structure=Read<RoadStructure>("roadStructure");
            Check(session.BuildRoad(span),"Bridge fixture failed.");
            Check(map.Roads.Roads[map.Roads.Roads.Count].Junctions.Count==0,"Bridge made a phantom junction.");
            void View(MapPoint target,float pitch,float heading,float range)
            {
                Call("SetFocus",target.X,target.Z);
                type.GetField("pitch",flags).SetValue(workshop,pitch);
                type.GetField("heading",flags).SetValue(workshop,heading);
                type.GetField("range",flags).SetValue(workshop,range);
            }
            View(Here(0,26),22,25,155);
            for(int i=0;i<85;i++)yield return null;
            Shot("11-bridge","roadStructures");
            Slot("roadStructures",3,4);
            Check(Read<RoadStructure>("roadStructure")==RoadStructure.Tunnel,"Tunnel tool missing.");
            var bore=RoadRequest.Between(Here(-225,148),Here(225,148),null,type:RoadType.LocalStreet);
            bore.structure=Read<RoadStructure>("roadStructure");
            RoadNetwork.Path tunnel=null;
            Check(session.BuildRoad(bore,path=>tunnel=path)&&tunnel.Junctions.Count==0,"Tunnel connected to the road above.");
            View(tunnel.At(tunnel.SpanStart-25).Point,17,74,76);
            for(int i=0;i<90;i++)yield return null;
            Shot("12-tunnel","roadStructures");
            var approach=tunnel.At(tunnel.SpanStart-24);
            Check(map.Height(approach.Point)<approach.Height,"Terrain covered the tunnel entrance.");
            View(tunnel.At(tunnel.SpanStart-20).Point,50,40,130);
            for(int i=0;i<20;i++)yield return null;
            Shot("13-cut","roadStructures");
            Debug.Log("Structures smoke passed: HUD, isolated deck and bore, overlay and rendered approaches.");

            Debug.Log("Coastline smoke passed: overlays, flatten, pause/resume, roads, minimap and pointer hit targets. "+folder);

            void Click(Vector2 point)
            {
                Check((bool)Call("OnFixedInterface",point),"Unprotected control at "+point);
                PaintHud(workshop,hudTarget,point*Read<float>("uiScale"));
                Call("Layout");
            }
            void Layer(int category,int row)=>ClickOverlay(workshop,hudTarget,category,row);
            void Tab(int index)
            {
                var box=Read<Rect>("toolbar");
                Click(new Vector2(box.x+TerrainWorkshop.TabWidth*(index+.5f),box.center.y));
            }
            void Slot(string field,int index,int total)
            {
                var box=Read<Rect>(field);
                Click(new Vector2(box.x+box.width*(index+.5f)/total,box.center.y));
            }
            void ClickRow(float offset)
            {
                var box=Read<Rect>("contextRow");
                Click(new Vector2(box.x+offset,box.center.y));
            }
            void Shot(string name,params string[] extras)
            {
                float scale=Read<float>("uiScale");
                var fields=new List<string>{"banner","toolbar","navigation","simulationControls","zoomBar"};
                fields.AddRange(extras);
                foreach(string field in fields)
                {
                    Rect box=Read<Rect>(field);
                    Check(box.width>0&&box.height>0&&box.xMin>=0&&box.yMin>=0&&
                        box.xMax*scale<=Screen.width+1&&box.yMax*scale<=Screen.height+1&&
                        (bool)Call("OnFixedInterface",box.center),name+" invalid or unprotected "+field+" "+box);
                }
                var previous=RenderTexture.active;
                var frame=new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
                try
                {
                    PaintHud(workshop,hudTarget);
                    RenderTexture.active=hudTarget;
                    frame.ReadPixels(new Rect(0,0,frame.width,frame.height),0,0);
                    frame.Apply();
                    File.WriteAllBytes(Path.Combine(folder,name+".png"),frame.EncodeToPNG());

                    Check(frame.GetPixel(frame.width/2,frame.height/2).maxColorComponent>.08f,name+" scene unavailable.");
                    Check(Read<GUIStyle>("hudText")!=null,"No HUD repaint.");
                    // Sample across each strip so lettering and the bright active tab cannot mask a missing panel.
                    foreach(string part in new[]{"banner","toolbar","simulationControls"})
                    {
                        var panel=Read<Rect>(part);
                        int graphite=0,amber=0;
                        for(int i=0;i<64;i++)
                        for(int j=0;j<8;j++)
                        {
                            int x=(int)((panel.x+(i+.5f)*panel.width/64)*scale);
                            int y=Screen.height-1-(int)((panel.y+(j+.5f)*panel.height/8)*scale);
                            var pixel=frame.GetPixel(x,y);
                            if(pixel.maxColorComponent<.4f&&pixel.b>=pixel.r)graphite++;
                            if(pixel.r>.72f&&pixel.g>.36f&&pixel.g<pixel.r&&pixel.b<.48f)amber++;
                        }
                        Check(graphite>100,name+" missing graphite panel "+part);
                        if(part=="simulationControls")Check(amber>8,name+" missing selected speed.");
                    }
                }
                finally{RenderTexture.active=previous;Destroy(frame);}
            }
            static void Check(bool valid,string message)
            {
                if(!valid)throw new InvalidOperationException(message);
            }
        }

        static int CountCities(TerrainMap map)
        {
            int count=0;
            foreach(var area in map.Jurisdictions.Areas)if(area.IsCity)count++;
            return count;
        }

        static bool AllCitiesConnected(TerrainMap map)
        {
            var pending=new Queue<RoadNetwork.Path>();
            var reached=new HashSet<RoadNetwork.Path>();
            foreach(var path in map.Roads.Roads.Values)
            {
                if(!path.Road.generated)continue;
                pending.Enqueue(path);reached.Add(path);
                break;
            }
            if(pending.Count==0)return false;
            while(pending.TryDequeue(out var path))
                foreach(var junction in path.Junctions)
                    foreach(var neighbor in junction.Roads.Keys)
                        if(reached.Add(neighbor))pending.Enqueue(neighbor);
            foreach(var city in map.Jurisdictions.Areas)
            {
                if(!city.IsCity)continue;
                bool linked=false;
                var area=city.SampleBounds;
                foreach(var path in reached)
                {
                    var box=path.Area;
                    if(box.MinX>area.MaxX||box.MaxX<area.MinX||box.MinZ>area.MaxZ||box.MaxZ<area.MinZ)continue;
                    foreach(var at in path.Stations)
                        if(city.Contains(at.Point)){linked=true;break;}
                    if(linked)break;
                }
                if(!linked)return false;
            }
            return true;
        }

        static bool VerifyOffRoadFarm()
        {
            var map=new TerrainMap();
            double middle=TerrainMap.Extent*.5;
            MapPoint center=new(TerrainMap.ShoreX(middle)+21500,middle+8000);
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            map.BeginStroke();
            map.Dab(center,1900,1,7,BrushMode.Flatten,100);
            map.EndStroke();
            bool Wet(MapPoint p)=>false;
            if(!map.Roads.Build(map,RoadRequest.Between(At(-350,0),At(350,0),null,type:RoadType.RuralGravel),
                Wet,out _,out int main)||
                !map.Roads.Build(map,RoadRequest.Between(At(350,0),At(350,-265),null,type:RoadType.RuralGravel),
                Wet,out _,out _))return false;
            if(!map.Farms.TryFoundOffRoad(At(0,500),Wet)||map.Farms.Farms.Count!=1||map.Roads.Roads.Count!=4)return false;
            var farm=map.Farms.Farms[1];
            if(farm.Fields.Count<2||!map.Roads.Roads.TryGetValue(farm.AccessRoad,out var drive)||
                drive.Road.type!=RoadType.RuralGravel)return false;
            foreach(var junction in drive.Junctions)
            foreach(var connector in junction.Roads.Keys)
            {
                if(connector==drive||connector.Road.type!=RoadType.RuralGravel)continue;
                foreach(var other in connector.Junctions)
                    if(other.Roads.ContainsKey(map.Roads.Roads[main]))return true;
            }
            return false;
        }


        static bool VerifyFarmPlacement()
        {
            const double cell=6400;
            var clustered=new Dictionary<(int x,int z),int>();
            var sparse=new Dictionary<(int x,int z),int>();
            int groups=0,isolated=0,dense=0,closeClusterPairs=0,closeSparsePairs=0;
            for(uint i=1;i<=24000;i++)
            {
                var site=FarmSimulation.SampleFarmSite(unchecked(i*2654435761u),out double spacing,out int limit);
                if(site.X<0||site.Z<0||site.X>TerrainMap.Extent||site.Z>TerrainMap.Extent)continue;
                var key=((int)(site.X/cell),(int)(site.Z/cell));
                if(limit>1){groups++;continue;}
                bool pocket=spacing<2000;
                var bins=pocket?clustered:sparse;
                int existing=bins.TryGetValue(key,out int value)?value:0;
                bins[key]=existing+1;
                if(pocket){dense++;closeClusterPairs+=existing;}
                else {isolated++;closeSparsePairs+=existing;}
            }
            double clusteredRate=closeClusterPairs/(double)dense/dense;
            double sparseRate=closeSparsePairs/(double)isolated/isolated;
            if(groups<3900||isolated<6000||dense<10000||clusteredRate<2*sparseRate||
                closeSparsePairs==0||sparse.Count<5000)return false;

            var map=new TerrainMap();
            double middle=TerrainMap.Extent*.5;
            MapPoint center=new(TerrainMap.ShoreX(middle)+21500,middle+8000);
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            map.BeginStroke();
            map.Dab(center,1900,1,7,BrushMode.Flatten,100);
            map.EndStroke();
            bool Wet(MapPoint _) => false;
            bool Add(MapPoint a,MapPoint b,RoadType type,out int id)=>
                map.Roads.Build(map,RoadRequest.Between(a,b,null,type:type),Wet,out _,out id);

            if(!Add(At(-700,0),At(750,0),RoadType.RuralGravel,out int gravel)||
                !Add(At(-700,850),At(750,850),RoadType.Arterial,out int arterial)||
                !Add(At(-700,0),At(-700,850),RoadType.RuralGravel,out int cross))return false;
            if(!map.Farms.TryFoundOffRoad(At(0,505),Wet)||!map.Farms.Farms.TryGetValue(1,out var first))return false;
            if(!GetEntry(first,out var firstEntry,out int firstRoad)||firstRoad!=gravel||firstRoad==arterial)return false;
            if(!map.Farms.TryFoundOffRoad(At(0,-650),Wet)||!map.Farms.Farms.TryGetValue(2,out var second))return false;
            return GetEntry(second,out var secondEntry,out int secondRoad)&&secondRoad==gravel&&
                Math.Abs(firstEntry.X-secondEntry.X)>180;

            bool GetEntry(FarmSimulation.Farm farm,out MapPoint entry,out int road)
            {
                var path=map.Roads.Roads[farm.AccessRoad];
                while(path.Road.startRoadId>cross&&map.Roads.Roads.TryGetValue(path.Road.startRoadId,out var before)&&
                    before.Road.id<path.Road.id)path=before;
                entry=path.Road.Start;
                road=path.Road.startRoadId;
                return road>0;
            }
        }

        static bool VerifyOppositeField()
        {
            var map=new TerrainMap();
            double middle=TerrainMap.Extent*.5;
            MapPoint center=new(TerrainMap.ShoreX(middle)+21500,middle+8000);
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            map.BeginStroke();
            map.Dab(center,850,1,7,BrushMode.Flatten,100);
            map.EndStroke();
            bool Wet(MapPoint p)=>false;
            if(!map.Roads.Build(map,RoadRequest.Between(At(-350,0),At(350,0),null,type:RoadType.RuralGravel),
                Wet,out string firstError,out int main))
            { Debug.LogError("Cross-road fixture main road: "+firstError);return false; }
            if(
                !map.Roads.Build(map,RoadRequest.Between(At(350,0),At(350,-175),null,type:RoadType.RuralGravel),
                Wet,out string secondError,out _))
            { Debug.LogError("Cross-road fixture connecting road: "+secondError);return false; }
            var path=FarmPlotGeometry.Box(new FarmBounds(center.X-112,center.Z-220,center.X+112,center.Z-9));
            MapPoint home=At(-165,-85);
            map.Farms.Receive(new FarmRecord{id=1,accessRoad=main,x=home.X,z=home.Z,parcels=new[]{
                new FarmParcel{id=1,land=FarmLand.Wheat,rings=FarmPlotGeometry.Rings(path)}}});
            var farm=map.Farms.Farms[1];
            double before=farm.Acres;
            if(!map.Farms.TryGrowAcrossRoad(farm,new FarmPlotGeometry.WorkableGround(_=>true),Wet))
            { Debug.LogError("Cross-road fixture did not find a field across the road.");return false; }
            var opposite=farm.Fields[^1];
            bool clear=!FarmPlotGeometry.Overlaps(opposite.Paths,FarmPlotGeometry.Road(map.Roads.Roads[main]));
            bool passed=map.Farms.PlotAt(opposite.Center)?.Owner==farm&&opposite.Center.Z>center.Z+10&&
                map.Farms.Farms.Count==1&&farm.Fields.Count==2&&farm.Acres>before&&clear;
            if(!passed)Debug.LogError($"Cross-road fixture result: {farm.Fields.Count} fields, clear={clear}, center offset={opposite.Center.Z-center.Z:F1}.");
            return passed;
        }


        bool VerifyRoadRendering()
        {
            const int sites=2220;
            var map=new TerrainMap();
            var focus=new MapPoint(965000,1037000);
            using var view=new RoadView(transform,map);
            for(int i=0;i<sites;i++)
            {
                int group=i%24,local=i/24,id=200000+i*3;
                double x=focus.X+group%6*32768+local%10*115;
                double z=focus.Z+group/6*32768+local/10*115;
                if(!AddRoad(id,x,z,x+45,z)||!AddRoad(id+1,x,z,x,z+45)||!AddRoad(id+2,x,z,x-45,z))return false;
            }
            view.MoveOrigin(focus);
            var cameraFocus=focus;
            for(int frame=0;frame<72;frame++)
            {
                cameraFocus=new MapPoint(focus.X+frame*300,focus.Z+frame*500);
                view.UpdatePending(cameraFocus,47300);
            }
            var broad=view.DiagnosticState(null);
            if(broad.roadMeshes!=0||broad.junctionMeshes!=0||
                broad.regionalRoadMeshes<24||broad.regionalRoadMeshes>48)return false;
            view.MoveOrigin(cameraFocus);
            view.UpdatePending(focus,950);
            var localView=view.DiagnosticState(null);
            if(localView.roadMeshes==0||localView.roadMeshes>2||localView.regionalRoadMeshes!=0)return false;
            for(int i=0;i<160;i++)view.UpdatePending(focus,950);
            localView=view.DiagnosticState(null);
            if(localView.roadMeshes<250||localView.roadMeshes>300||localView.junctionMeshes<90||localView.junctionMeshes>93)
                return false;
            double farX=focus.X-23100,farZ=focus.Z;
            if(!AddRoad(999999,farX,farZ,farX+70,farZ))return false;
            view.UpdatePending(new MapPoint(farX,farZ),47300);
            var afterGrowth=view.DiagnosticState(null);
            if(afterGrowth.roadMeshes!=0||afterGrowth.junctionMeshes!=0||
                afterGrowth.regionalRoadMeshes!=broad.regionalRoadMeshes+1||!map.Roads.Remove(999999))return false;
            view.UpdatePending(new MapPoint(farX,farZ),47300);
            if(view.DiagnosticState(null).regionalRoadMeshes!=broad.regionalRoadMeshes)return false;
            Debug.Log($"Road streaming passed: {map.Roads.Roads.Count} roads drawn in {broad.regionalRoadMeshes} regional meshes; local detail restored and live growth/removal reflected.");
            return true;

            bool AddRoad(int id,double x0,double z0,double x1,double z1)=>map.Roads.Add(new RoadRecord{
                id=id,type=RoadType.Collector,generated=true,x0=x0,z0=z0,x1=x1,z1=z1,y0=100,y1=100
            });
        }

        static TerrainMap PrepareRemoteFarmFixture(out MapPoint home)
        {
            var map=new TerrainMap();
            double step=TerrainMap.Spacing;
            const int startX=92300,centerZ=65000,delta=2650;
            home=new MapPoint((startX+delta)*step,centerZ*step);
            var edits=new List<TerrainMap.SavedSample>();
            for(int x=startX-27;x<=startX+delta+45;x++)
            for(int z=centerZ-24;z<=centerZ+24;z++)
            {
                if(x>startX+25&&x<startX+delta-35&&Math.Abs(z-centerZ)>3)continue;
                edits.Add(new TerrainMap.SavedSample{x=x,z=z,height=100});
            }
            map.ApplyRemote(edits.ToArray());
            MapPoint At(int x,int z)=>new(x*step,z*step);
            var road=RoadRequest.Between(At(startX,centerZ-16),At(startX,centerZ+16),null,type:RoadType.RuralGravel);
            var second=RoadRequest.Between(At(startX,centerZ-16),At(startX-18,centerZ-16),null,type:RoadType.RuralGravel);
            return map.Roads.Build(map,road,_=>false,out _,out _)&&
                map.Roads.Build(map,second,_=>false,out _,out _)?map:null;
        }

        static bool VerifyCityGrowthFrameBudget()
        {
            var map=new TerrainMap();
            var center=map.Jurisdictions.Find("rosewood").Label;
            map.BeginStroke();map.Dab(center,1050,1,1.5f,BrushMode.Flatten,120);map.EndStroke();
            bool Dry(MapPoint _)=>false;
            if(!map.Roads.Build(map,RoadRequest.Between(new MapPoint(center.X-655,center.Z),
                new MapPoint(center.X+655,center.Z),null,type:RoadType.LocalStreet),Dry,out _,out _)||
                !map.Towns.TryPlace(center,0,Dry,out var town,out _))return false;
            const int reviews=72;
            double interval=TownGrowthRules.Current.tuning.version_one.growth_interval_seconds;
            int multiFrame=0,totalSlices=0;
            double longest=0;
            for(int i=1;i<=reviews;i++)
            {
                double due=i*interval+.01;
                int slices=0;
                int previous=town.LastDecision.review;
                do
                {
                    long started=System.Diagnostics.Stopwatch.GetTimestamp();
                    map.Towns.AdvanceFrame(due,Dry,true);
                    longest=Math.Max(longest,(System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000d/
                        System.Diagnostics.Stopwatch.Frequency);
                    if(map.Towns.LastFrameEvaluationCount>TownSimulation.FrameSteps||++slices>5000)return false;
                    // This synchronous fixture drives frame slices without a player loop.
                    if(town.Review?.Waiting is {IsCompleted:false})System.Threading.Thread.Sleep(1);
                }while(town.LastDecision.review==previous);
                if(slices>1)multiFrame++;
                totalSlices+=slices;
            }
            Debug.Log($"City frame fixture: {town.Homes.Count} households, {multiFrame} staged, {totalSlices} slices, {longest:F2} ms peak.");
            if(town.Homes.Count<60||multiFrame<6)return false;

            var area=new FarmBounds(center.X-650,center.Z-650,center.X+650,center.Z+650);
            var variants=new HashSet<byte>();
            foreach(var claim in map.Towns.ClaimsIn(area))
                if(claim.Boundary is {Length:>0})variants.Add(claim.SurfaceVariant);
            if(variants.Count!=6){Debug.Log("City lots carry "+variants.Count+" textures.");return false;}
            Color32[] pixels=FarmFieldMask.BakeCity(map.Towns,area.Left,area.Bottom,1300,256);
            if(pixels==null)return false;
            var visible=new HashSet<byte>();
            foreach(var pixel in pixels)if(pixel.r>140)visible.Add(pixel.g);
            if(visible.Count!=6){Debug.Log("City mask contains "+visible.Count+" textures.");return false;}

            string path=Path.Combine(Path.GetTempPath(),"County-city-surfaces-"+Guid.NewGuid().ToString("N")+".json");
            try
            {
                map.Save(path);
                var restored=new TerrainMap();
                restored.Load(path);
                var again=FarmFieldMask.BakeCity(restored.Towns,area.Left,area.Bottom,1300,256);
                if(again==null||again.Length!=pixels.Length)return false;
                for(int i=0;i<pixels.Length;i++)if(!pixels[i].Equals(again[i]))
                {Debug.Log($"City mask differed after reload at {i}: {pixels[i]} vs {again[i]}.");return false;}
            }
            finally {if(File.Exists(path))File.Delete(path);}
            Debug.Log($"City frame budget passed: {town.Homes.Count} households, {multiFrame} staged reviews, {totalSlices} frame slices, slowest {longest:F2} ms. Six stable lawn textures survived save and reload.");
            return true;
        }

        static IEnumerator FarmGraphics(TerrainWorkshop workshop,Camera camera,string root)
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var type=typeof(TerrainWorkshop);
            var map=(TerrainMap)type.GetField("map",flags).GetValue(workshop);
            var session=(TerrainSession)type.GetField("session",flags).GetValue(workshop);
            var tiles=(TerrainTiles)type.GetField("tiles",flags).GetValue(workshop);
            double middle=TerrainMap.Extent*.5;
            MapPoint center=new(TerrainMap.ShoreX(middle)+21500,middle+8000);
            map.BeginStroke();
            map.Dab(center,1900,1,7,BrushMode.Flatten,100);
            map.EndStroke();
            session.BuildRoad(RoadRequest.Between(new MapPoint(center.X-800,center.Z),new MapPoint(center.X+800,center.Z+290),
                new MapPoint(center.X-70,center.Z-510),type:RoadType.RuralGravel));
            for(int i=0;i<16;i++)map.Farms.Advance(i*2,_=>false);
            if(!map.Farms.Farms.TryGetValue(1,out var farm)){Fail("The graphics fixture did not found a farm.");yield break;}
            string townResult="";
            void RecordTownResult(string message,int id){townResult+=message+" | ";}
            session.TownStatus+=RecordTownResult;
            for(int row=0;row<3&&map.Towns.Towns.Count<3;row++)
            for(int i=-1;i<=1&&map.Towns.Towns.Count<3;i++)
                session.PlaceTown(new MapPoint(center.X+i*610,center.Z-1000-row*260));
            session.TownStatus-=RecordTownResult;
            if(map.Towns.Towns.Count!=3)
            {Fail("The streaming fixture did not establish three growing towns. "+townResult);yield break;}
            var town=map.Towns.Towns[1];
            type.GetField("focus",flags).SetValue(workshop,town.Center);
            type.GetField("range",flags).SetValue(workshop,155f);
            float previousPitch=(float)type.GetField("pitch",flags).GetValue(workshop);
            type.GetField("pitch",flags).SetValue(workshop,86f);
            type.GetMethod("SelectTown",flags).Invoke(workshop,new object[]{town.Id});
            for(int frame=0;frame<12;frame++)yield return null;
            var townOverlay=GameObject.Find("City parcel boundaries");
            if(!townOverlay||townOverlay.GetComponent<MeshFilter>().sharedMesh.vertexCount<12)
            {Fail("Selecting a city did not show its property outlines.");yield break;}
            type.GetMethod("SelectTown",flags).Invoke(workshop,new object[]{0});
            yield return null;
            if(townOverlay.activeSelf){Fail("The city property overlay did not follow selection.");yield break;}
            bool citySurface=false;
            var properties=new MaterialPropertyBlock();
            for(int frame=0;frame<240&&!citySurface;frame++)
            {
                yield return null;
                foreach(var renderer in workshop.GetComponentsInChildren<MeshRenderer>())
                {
                    if(renderer.name!="Land")continue;
                    renderer.GetPropertyBlock(properties);
                    if(!properties.GetTexture("_CountyCityMask"))continue;
                    citySurface=true;break;
                }
            }
            if(!citySurface){Fail("The city property texture was not bound to a visible terrain tile.");yield break;}
            yield return new WaitForEndOfFrame();
            var cityTarget=RenderTexture.GetTemporary(1024,768,24);
            camera.targetTexture=cityTarget;
            camera.aspect=1024f/768;
            camera.Render();
            RenderTexture savedTarget=RenderTexture.active;
            RenderTexture.active=cityTarget;
            var cityImage=new Texture2D(1024,768);
            cityImage.ReadPixels(new Rect(0,0,1024,768),0,0);
            RenderTexture.active=savedTarget;
            camera.targetTexture=null;
            camera.ResetAspect();
            RenderTexture.ReleaseTemporary(cityTarget);
            File.WriteAllBytes(Path.Combine(root,"city-parcel-preview.png"),cityImage.EncodeToPNG());
            Destroy(cityImage);
            type.GetField("pitch",flags).SetValue(workshop,previousPitch);
            Debug.Log("City graphics passed: parcel textures on terrain and property lines at local zoom.");
            session.SetSimulationSpeed(10);
            int actualMeshes=0;
            for(int i=0;i<145;i++)
            {
                double phase=i*.048;
                type.GetField("focus",flags).SetValue(workshop,
                    new MapPoint(center.X+Math.Sin(phase)*1450,center.Z+Math.Cos(phase)*1200));
                type.GetField("range",flags).SetValue(workshop,1750f+Mathf.Sin(i*.028f)*900f);
                yield return null;
                if(tiles.LastMeshBuildCount>1||tiles.VisibleCount==0)
                {Fail("Streaming exceeded the mesh budget or lost displayed terrain.");yield break;}
                actualMeshes+=tiles.LastMeshBuildCount;
            }
            if(actualMeshes==0){Fail("The motion test did not exercise terrain streaming.");yield break;}
            Debug.Log("Motion streaming passed: three towns, farms and 10x simulation, retained terrain and at most one terrain mesh per frame.");
            // The first two parcels can both be pasture. Inspect a real
            // wheat field instead of assuming the parcel order implies land use.
            FarmSimulation.Plot crop=null;
            foreach(var plot in farm.Fields)
                if(plot.Record.land==FarmLand.Wheat&&(crop==null||plot.Acres>crop.Acres))crop=plot;
            if(crop==null){Fail("No wheat field in the farm graphics fixture.");yield break;}
            MapPoint field=crop.Center;
            var focus=new MapPoint((farm.Home.X+field.X)*.5,(farm.Home.Z+field.Z)*.5);
            type.GetField("focus",flags).SetValue(workshop,focus);
            type.GetField("range",flags).SetValue(workshop,950f);
            type.GetField("pitch",flags).SetValue(workshop,90f);
            for(int i=0;i<230;i++)yield return null;
            yield return new WaitForEndOfFrame();
            var origin=(MapPoint)type.GetField("origin",flags).GetValue(workshop);
            var view=(FarmView)type.GetField("farmView",flags).GetValue(workshop);
            view.Update(origin,focus,950,farm);
            var property=GameObject.Find("Hovered farm boundary");
            if(!GameObject.Find("Farmhouse 1")||!property||property.GetComponent<MeshFilter>().sharedMesh.vertexCount<40)
            {Fail("The farmhouse or hover perimeter did not render.");yield break;}
            var target=RenderTexture.GetTemporary(900,700,24);
            camera.targetTexture=target;
            camera.aspect=900f/700;
            Vector3 projected=camera.WorldToViewportPoint(field.RelativeTo(origin,map.Height(field)));
            camera.Render();
            RenderTexture previous=RenderTexture.active;
            RenderTexture.active=target;
            var image=new Texture2D(900,700);
            image.ReadPixels(new Rect(0,0,900,700),0,0);
            RenderTexture.active=previous;
            camera.targetTexture=null;
            camera.ResetAspect();
            RenderTexture.ReleaseTemporary(target);
            Color wheat=image.GetPixel(Mathf.Clamp((int)(projected.x*900),1,898),Mathf.Clamp((int)(projected.y*700),1,698));
            File.WriteAllBytes(Path.Combine(root,"farm-preview.png"),image.EncodeToPNG());
            Destroy(image);
            view.Update(origin,focus,950,null);
            if(wheat.r<wheat.g*1.05f||wheat.b>wheat.r*.8f||property.activeSelf)
            {Fail("The wheat texture or hover state did not match the farm property. Wheat pixel: "+wheat);yield break;}
            if(!VerifyMask())
            {Fail("The close-up crop mask did not preserve the parcel edge at sub-pixel offsets.");yield break;}
            var outline=crop.Outline;
            double longest=0;
            MapPoint closeEdge=field;
            for(int i=0,j=outline.Count-1;i<outline.Count;j=i++)
            {
                var a=outline[j];var b=outline[i];
                double dx=b.x-a.x,dz=b.z-a.z,length=dx*dx+dz*dz;
                if(length<=longest)continue;
                longest=length;
                closeEdge=new MapPoint((a.x+b.x)*.5,(a.z+b.z)*.5);
            }
            if(!VerifySharedBoundary())
            {Fail("The shared field edge disappeared or shifted across mask resolutions.");yield break;}
            if(!VerifyParcelOutlines())
            {Fail("The farmland outline checks did not distinguish clean parcels from irregular ones.");yield break;}
            if(!VerifyRectangularGrowth())
            {Fail("Rectangular field proposals drifted or the land clip lost a usable irregular field.");yield break;}
            if(!VerifyFarmInfill())
            {Fail("Farm infill skipped a near gap, crossed a barrier, or lost the woodland cover tag.");yield break;}
            if(!VerifyFarmTerrainAndHomestead())
            {Fail("A farm field left a tongue on the bank or did not wrap cleanly behind its farmhouse.");yield break;}
            type.GetField("focus",flags).SetValue(workshop,closeEdge);
            type.GetField("range",flags).SetValue(workshop,62f);
            type.GetField("pitch",flags).SetValue(workshop,70f);
            for(int i=0;i<95;i++)yield return null;
            yield return new WaitForEndOfFrame();
            var closeTarget=RenderTexture.GetTemporary(1100,720,24);
            camera.targetTexture=closeTarget;
            camera.aspect=1100f/720;
            camera.Render();
            previous=RenderTexture.active;
            RenderTexture.active=closeTarget;
            var closeImage=new Texture2D(1100,720);
            closeImage.ReadPixels(new Rect(0,0,1100,720),0,0);
            RenderTexture.active=previous;
            camera.targetTexture=null;
            camera.ResetAspect();
            RenderTexture.ReleaseTemporary(closeTarget);
            File.WriteAllBytes(Path.Combine(root,"farm-edge-preview.png"),closeImage.EncodeToPNG());
            Destroy(closeImage);
            Debug.Log("Farm edge passed: angled exterior and continuous shared boundaries at multiple resolutions.");
            Debug.Log("Farm layout passed: steady local alignment, rectangular land and an irregular field shaped by two land constraints.");
            Debug.Log("Farm infill passed: near gaps first, neighboring ownership, barriers, enclosed pockets, and wooded ground coverage.");
            Debug.Log("Farm terrain passed: steep bank setback, narrow tongues, small grade patches, water protection, and farmhouse cutout.");
            Debug.Log("Farm graphics passed: golden field material, visible farmhouse, hover perimeter and dismissal. "+root);
            yield return StressCityGrowth(workshop,map,session,root);


            void Fail(string error){Debug.LogError(error+" "+root);Application.Quit(1);}

        }

        static IEnumerator StressCityGrowth(TerrainWorkshop workshop,TerrainMap live,TerrainSession session,string root)
        {
            live.ManualRoadsOnly=true;
            var fixture=new TerrainMap(manualRoadsOnly:true);
            var core=fixture.Jurisdictions.Find("kingsford").Label;
            fixture.BeginStroke();fixture.Dab(core,1100,1,1.5f,BrushMode.Flatten,120);fixture.EndStroke();
            bool Dry(MapPoint p)=>false;
            var streets=new List<int>();
            var homes=new List<TownHome>();
            // A reproducible 200-parcel neighborhood with open ends on all five streets.
            for(int row=0;row<5;row++)
            {
                double z=core.Z+(row-2)*100;
                if(!fixture.Roads.Build(fixture,RoadRequest.Between(new MapPoint(core.X-365,z),new MapPoint(core.X+365,z),
                    null,type:RoadType.LocalStreet),Dry,out _,out int id))throw new Exception("Stress street failed.");
                streets.Add(id);
                for(int column=0;column<20;column++)
                foreach(int side in new[]{-1,1})
                {
                    double x=core.X+(column-9.5)*19,front=z+side*6,back=front+side*30;
                    var bounds=new FarmBounds(x-9,Math.Min(front,back),x+9,Math.Max(front,back));
                    homes.Add(new TownHome{x=x,z=front+side*8,heading=side>0?180:0,
                        parcel=new TownParcel{template="standard_detached",roadId=id,accessX=x,accessZ=z,frontage=18,
                        stories=1,buildingWidth=9,buildingDepth=8,boundary=FarmPlotGeometry.Rings(FarmPlotGeometry.Box(bounds))}});
                }
            }
            fixture.Towns.Receive(new TownRecord{id=1,x=core.X,z=core.Z,roads=streets.ToArray(),homes=homes.ToArray(),
                wait=-1000,decision=new TownGrowthDecision{townId=1,review=175,action="Built home",homeIndex=199,roadId=streets[4]}});
            for(int i=0;fixture.Towns.Towns.Count<100&&i<180;i++)
            {
                var p=new MapPoint(core.X+14000+(i%15)*2400,core.Z+14000+(i/15)*2400);
                if(fixture.Jurisdictions.CityAt(p)!=null)continue;
                fixture.BeginStroke();fixture.Dab(p,410,1,1.5f,BrushMode.Flatten,120);fixture.EndStroke();
                if(!fixture.Roads.Build(fixture,RoadRequest.Between(new MapPoint(p.X-175,p.Z),new MapPoint(p.X+175,p.Z),
                    null,type:RoadType.LocalStreet),Dry,out _,out _)||!fixture.Towns.TryPlace(p,0,Dry,out _,out _))continue;
            }
            if(fixture.Towns.Towns.Count!=100){Debug.LogError("Could not seed 100 cities.");Application.Quit(1);yield break;}
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var focus=typeof(TerrainWorkshop).GetField("focus",flags);
            session.SetAutomaticFarms(false);
            string file=Path.Combine(root,"100-city-fixture.json");
            fixture.Save(file);
            live.Load(file);
            session.SetAutomaticFarms(false);
            session.SetSimulationSpeed(10);
            typeof(TerrainWorkshop).GetMethod("SelectTown",flags).Invoke(workshop,new object[]{1});
            typeof(TerrainWorkshop).GetField("range",flags).SetValue(workshop,700f);
            focus.SetValue(workshop,core);
            var view=(TownView)typeof(TerrainWorkshop).GetField("townView",flags).GetValue(workshop);
            var times=new List<float>();
            var served=new HashSet<int>();
            // The setup above synchronously builds, serializes, and loads the test map.
            // Its frame interval does not measure gameplay. Let the player present it first.
            yield return null;
            double setupFrame=Time.unscaledDeltaTime*1000;
            double started=Time.realtimeSinceStartupAsDouble,simStart=workshop.Clock.Seconds;
            long initial=live.Towns.CompletedReviews;
            double fourth=-1,lastCity=-1,matureHome=-1;
            int maxOutlineChanges=0;
            while(Time.realtimeSinceStartupAsDouble-started<20)
            {
                double elapsed=Time.realtimeSinceStartupAsDouble-started;
                focus.SetValue(workshop,new MapPoint(core.X+Math.Sin(elapsed)*180,core.Z+Math.Cos(elapsed)*90));
                yield return null;
                times.Add(Time.unscaledDeltaTime*1000);
                maxOutlineChanges=Math.Max(maxOutlineChanges,view.LastOutlineParcelsBuilt);
                if(matureHome<0&&live.Towns.Towns[1].Homes.Count>200)matureHome=elapsed;
                foreach(var town in live.Towns.Towns.Values)
                    if(town.Id!=1&&town.Homes.Count>=4&&served.Add(town.Id))
                    {
                        lastCity=Time.realtimeSinceStartupAsDouble-started;
                        if(town.Id==2)fourth=lastCity;
                    }
            }
            times.Sort();
            double wall=Time.realtimeSinceStartupAsDouble-started;
            Debug.Log($"100-city stress: {served.Count}/99 new cities placed a fourth home; city 2 {fourth:F2}s, last {lastCity:F2}s; "+
                $"{live.Towns.CompletedReviews-initial} reviews in {wall:F2}s; sim clock {(workshop.Clock.Seconds-simStart)/wall:F2}x; "+
                $"p99 frame {times[(int)(times.Count*.99)]:F2}ms, maximum {times[^1]:F2}ms; selected outlines {view.OutlineParcelCount}, "+
                $"max outlines resampled per frame {maxOutlineChanges}; mature city {live.Towns.Towns[1].Homes.Count} homes, review {live.Towns.Towns[1].LastDecision.review}, first new home {matureHome:F2}s; setup frame {setupFrame:F0}ms.");
            if(served.Count!=99||fourth<0||maxOutlineChanges!=1||view.OutlineParcelCount<200||live.Towns.Towns[1].Homes.Count<=200)
            {Debug.LogError("Concurrent growth fairness or incremental outline regression.");Application.Quit(1);yield break;}
            Application.Quit(0);
        }

        static bool VerifyMask()
        {
            var map=new TerrainMap();
            var start=new MapPoint(1100,1050);
            var tangent=new Vector2(.8f,.6f);
            var inward=new Vector2(-tangent.y,tangent.x);
            var end=FarmPlotGeometry.Move(start,tangent,150);
            var path=FarmPlotGeometry.Path(new[]{new FarmVertex(start),new FarmVertex(end),
                new FarmVertex(FarmPlotGeometry.Move(end,inward,90)),new FarmVertex(FarmPlotGeometry.Move(start,inward,90))});
            map.Farms.Receive(new FarmRecord{id=1,accessRoad=1,x=1500,z=1500,
                parcels=new[]{new FarmParcel{id=1,land=FarmLand.Wheat,rings=FarmPlotGeometry.Rings(new Paths64{path})}}});
            const int size=128,side=size+2;
            const double span=392.9296875,spacing=span/size;
            var edge=FarmPlotGeometry.Move(start,tangent,75);
            double left=edge.X-span*.5,bottom=edge.Z-span*.5;
            Color32[] pixels=FarmFieldMask.Bake(map.Farms,left,bottom,span,size,out _);
            if(pixels==null)return false;
            for(int k=-7;k<=7;k++)
            {
                var along=FarmPlotGeometry.Move(edge,tangent,k*1.5);
                if(Sample(FarmPlotGeometry.Move(along,inward,.85))<=.5f||
                    Sample(FarmPlotGeometry.Move(along,inward,-.85))>=.5f)return false;
            }
            return true;

            float Sample(MapPoint point)
            {
                double u=(point.X-left)/spacing+.5,v=(point.Z-bottom)/spacing+.5;
                int x=(int)u,z=(int)v,at=z*side+x;
                float horiz=(float)(u-x),vert=(float)(v-z);
                return Mathf.Lerp(Mathf.Lerp(pixels[at].r,pixels[at+1].r,horiz),
                    Mathf.Lerp(pixels[at+side].r,pixels[at+side+1].r,horiz),vert)/255;
            }
        }

        static bool VerifySharedBoundary()
        {
            var map=new TerrainMap();
            var start=new MapPoint(1000,1000);
            var tangent=new Vector2(.8f,.6f);
            var across=new Vector2(-tangent.y,tangent.x);
            MapPoint end=FarmPlotGeometry.Move(start,tangent,220);
            FarmParcel Parcel(int id,int side,MapPoint first,MapPoint last)
            {
                var path=FarmPlotGeometry.Path(new[]{new FarmVertex(first),new FarmVertex(last),
                    new FarmVertex(FarmPlotGeometry.Move(last,across,85*side)),
                    new FarmVertex(FarmPlotGeometry.Move(first,across,85*side))});
                return new FarmParcel{id=id,land=FarmLand.Wheat,rings=FarmPlotGeometry.Rings(new Paths64{path})};
            }
            var junction=FarmPlotGeometry.Move(start,tangent,110);
            map.Farms.Receive(new FarmRecord{id=1,accessRoad=1,x=1600,z=1600,
                parcels=new[]{Parcel(1,1,start,end),Parcel(2,-1,start,junction),Parcel(3,-1,junction,end)}});
            const int resolution=128,width=resolution+2;
            const double left=950,bottom=950;
            foreach(double span in new[]{392.9296875,785.859375,1571.71875})
            {
                double spacing=span/resolution,range=FarmFieldMask.SegmentRange(span,resolution);
                var mask=FarmFieldMask.Bake(map.Farms,left,bottom,span,resolution,out var edges);
                if(mask==null)return false;
                for(int i=20;i<=200;i+=2)
                {
                    if(Math.Abs(i-110)<spacing)continue;
                    MapPoint point=FarmPlotGeometry.Move(start,tangent,i);
                    if(BorderDistance(point)>.42)return false;
                }
                if(BorderDistance(FarmPlotGeometry.Move(junction,across,-spacing*2))>.42||
                    BorderDistance(FarmPlotGeometry.Move(junction,across,spacing*2))<spacing*1.5)return false;

                double BorderDistance(MapPoint point)
                {
                    double u=(point.X-left)/spacing+1,v=(point.Z-bottom)/spacing+1;
                    int px=(int)u,pz=(int)v;
                    Color32 edge=edges[pz*width+px];
                    double ax=(edge.r/127.5-1)*range,az=(edge.g/127.5-1)*range;
                    double dx=(edge.b/127.5-1)*range-ax,dz=(edge.a/127.5-1)*range-az;
                    double length=dx*dx+dz*dz;
                    if(length==0)return double.PositiveInfinity;
                    double x=(u-px-.5)*spacing-ax,z=(v-pz-.5)*spacing-az;
                    double t=Math.Clamp((x*dx+z*dz)/length,0,1);
                    return Math.Sqrt((x-dx*t)*(x-dx*t)+(z-dz*t)*(z-dz*t));
                }
            }
            return true;
        }

        static bool VerifyParcelOutlines()
        {
            var field=FarmPlotGeometry.Box(new FarmBounds(0,0,190,180));
            var neighbour=FarmPlotGeometry.Box(new FarmBounds(145,0,220,65));
            var wraparound=Clipper.Difference(field,neighbour,FillRule.NonZero);
            var shortened=FarmPlotGeometry.Box(new FarmBounds(0,0,145,180));
            var strip=FarmPlotGeometry.Box(new FarmBounds(145,88,220,100));
            var withTongue=Clipper.Union(shortened,strip,FillRule.NonZero);
            return !FarmPlotGeometry.Overlaps(wraparound,neighbour)&&!FarmPlotGeometry.HasCleanOutline(wraparound)&&
                !FarmPlotGeometry.HasCleanOutline(withTongue)&&FarmPlotGeometry.HasCleanOutline(shortened);
        }

        static bool VerifyRectangularGrowth()
        {
            var axis=new Vector2(.8f,.6f);
            var outward=new Vector2(axis.y,-axis.x);
            var start=new MapPoint(1000,1000);
            MapPoint end=FarmPlotGeometry.Move(FarmPlotGeometry.Move(start,axis,195),outward,31);
            for(int i=0;i<7;i++)
            {
                var field=FarmPlotGeometry.RectangleBeyond(start,end,axis,145);
                if(field[0].Count!=4||!FarmPlotGeometry.MostlyRectangular(field,axis))return false;
                Point64 a=field[0][0],b=field[0][1];
                double furthest=double.NegativeInfinity;
                var origin=start;
                for(int j=0;j<4;j++)
                {
                    var next=field[0][(j+1)%4];
                    var current=field[0][j];
                    var along=new Vector2(next.X-current.X,next.Y-current.Y).normalized;
                    if(Mathf.Abs(Vector2.Dot(along,axis))>.99999f)
                    {
                        var at=new MapPoint(current.X/FarmPlotGeometry.Units,current.Y/FarmPlotGeometry.Units);
                        double distance=FarmPlotGeometry.Project(origin,at,outward);
                        if(distance>furthest){a=current;b=next;furthest=distance;}
                    }
                    else if(Mathf.Abs(Vector2.Dot(along,outward))<.99999f)return false;
                }
                start=new MapPoint(a.X/FarmPlotGeometry.Units,a.Y/FarmPlotGeometry.Units);
                end=new MapPoint(b.X/FarmPlotGeometry.Units,b.Y/FarmPlotGeometry.Units);
                if(FarmPlotGeometry.Project(start,end,axis)<0)(start,end)=(end,start);
            }

            var proposal=FarmPlotGeometry.Box(new FarmBounds(1000,1000,1220,1260));
            var land=new FarmPlotGeometry.WorkableGround(point=>
                point.X<1185+24*Math.Cos((point.Z-1000)*.025)&&
                (point.X-1070)*(point.X-1070)+(point.Z-1235)*(point.Z-1235)>46*46);
            var clipped=new System.Collections.Generic.List<Paths64>(land.Clip(proposal));
            return clipped.Count==1&&FarmPlotGeometry.Acres(clipped[0])>=6&&
                FarmPlotGeometry.HasWorkingWidth(clipped[0],16)&&!FarmPlotGeometry.MostlyRectangular(clipped[0],Vector2.right)&&
                FarmPlotGeometry.Contains(clipped[0],new MapPoint(1115,1085))&&
                !FarmPlotGeometry.Contains(clipped[0],new MapPoint(1198,1120))&&
                !FarmPlotGeometry.Contains(clipped[0],new MapPoint(1070,1220))&&
                FarmPlotGeometry.Contains(clipped[0],new MapPoint(1135,1220));
        }

        static bool VerifyFarmInfill()
        {
            var map=new TerrainMap();
            map.Farms.Receive(new FarmRecord{id=1,accessRoad=1,x=965,z=1100,parcels=new[]{
                Field(1,1000,1000,1120,1200),Field(2,1000,1460,1120,1660)}});
            map.Farms.Receive(new FarmRecord{id=2,accessRoad=2,x=1280,z=1100,parcels=new[]{
                Field(1,1156,1000,1250,1200,FarmLand.Woodland),Field(2,1173,1460,1300,1660)}});
            var farm=map.Farms.Farms[1];
            var nearest=map.Farms.FindInfill(farm,new FarmPlotGeometry.WorkableGround(_=>true));
            var withBarrier=map.Farms.FindInfill(farm,new FarmPlotGeometry.WorkableGround(p=>p.Z>1210||Math.Abs(p.X-1137)>10));
            if(nearest==null||withBarrier==null||!FarmPlotGeometry.Contains(nearest,new MapPoint(1139,1100))||
                !FarmPlotGeometry.Contains(withBarrier,new MapPoint(1150,1560))||
                FarmPlotGeometry.Overlaps(nearest,map.Farms.Farms[2].Fields[0].Paths))return false;

            var enclosed=new TerrainMap();
            enclosed.Farms.Receive(new FarmRecord{id=1,accessRoad=1,x=2035,z=2090,parcels=new[]{
                Field(1,2000,2000,2080,2260),Field(2,2080,2000,2280,2070),
                Field(3,2080,2190,2280,2260),Field(4,2160,2070,2280,2190)}});
            var pocket=enclosed.Farms.FindInfill(enclosed.Farms.Farms[1],new FarmPlotGeometry.WorkableGround(_=>true));
            if(pocket==null||!FarmPlotGeometry.Contains(pocket,new MapPoint(2120,2130)))return false;

            const int resolution=128,width=130;
            const double left=975,bottom=975,span=320;
            var pixels=FarmFieldMask.Bake(map.Farms,left,bottom,span,resolution,out _);
            return CoverAt(1060,1090)==128&&CoverAt(1200,1090)==255&&CoverAt(1139,1100)==0;

            byte CoverAt(double x,double z)
            {
                int ix=(int)((x-left)*resolution/span+1),iz=(int)((z-bottom)*resolution/span+1);
                return pixels[iz*width+ix].a;
            }

            static FarmParcel Field(int id,double left,double bottom,double right,double top,FarmLand cover=FarmLand.Wheat)=>
                new(){id=id,land=cover,rings=FarmPlotGeometry.Rings(FarmPlotGeometry.Box(new FarmBounds(left,bottom,right,top)))};
        }

        static bool VerifyFarmTerrainAndHomestead()
        {
            var smallRise=new MapPoint(170*TerrainMap.Spacing,170*TerrainMap.Spacing);
            var pool=new MapPoint(2070,2170);
            var land=new FarmPlotGeometry.WorkableGround(
                p=>SquaredDistance(p,pool)>18*18,
                p=>SquaredDistance(p,smallRise)>3*3&&(p.X<2170||p.Z>2082&&p.Z<2100&&p.X<2240));
            var footprint=FarmPlotGeometry.Box(new FarmBounds(2020,2000,2250,2210));
            var usable=new System.Collections.Generic.List<Paths64>(land.Clip(footprint));
            if(usable.Count!=1||!FarmPlotGeometry.Contains(usable[0],smallRise)||
                !FarmPlotGeometry.Contains(usable[0],new MapPoint(2145,2090))||
                FarmPlotGeometry.Contains(usable[0],new MapPoint(2210,2090))||
                FarmPlotGeometry.Contains(usable[0],new MapPoint(2180,2040))||FarmPlotGeometry.Contains(usable[0],pool))
                return false;

            return VerifyHomestead(false)&&VerifyHomestead(true);

            static bool VerifyHomestead(bool curved)
            {
                var map=new TerrainMap();
                double middle=TerrainMap.Extent*.5;
                MapPoint center=new(TerrainMap.ShoreX(middle)+21500,middle+8000);
                map.BeginStroke();
                map.Dab(center,1900,1,7,BrushMode.Flatten,100);
                map.EndStroke();
                var road=RoadRequest.Between(new MapPoint(center.X-800,center.Z),
                    new MapPoint(center.X+800,center.Z+(curved?290:0)),
                    curved?new MapPoint(center.X-70,center.Z-510):null,type:RoadType.RuralGravel);
                if(!map.Roads.Build(map,road,_=>false,out _,out _))return false;
                for(int i=0;i<8;i++)map.Farms.Advance(i*2,_=>false);
                if(!map.Farms.Farms.TryGetValue(1,out var farm)||farm.Fields.Count!=2)return false;
                Vector2 away=new(farm.FieldAxis.y,-farm.FieldAxis.x);
                var behind=map.Farms.PlotAt(FarmPlotGeometry.Move(farm.Home,away,48));
                if(behind?.Owner!=farm||map.Farms.PlotAt(farm.Home)!=null||
                    map.Farms.PlotAt(FarmPlotGeometry.Move(farm.Home,away,-28))!=null)
                {
                    Debug.LogWarning("Farmhouse cutout had no clear approach or connected field behind it (curved road: "+curved+").");
                    return false;
                }
                MapPoint left=FarmPlotGeometry.Move(farm.Home,farm.FieldAxis,-50);
                MapPoint right=FarmPlotGeometry.Move(farm.Home,farm.FieldAxis,50);
                return map.Farms.PlotAt(left)==behind||map.Farms.PlotAt(right)==behind;
            }

            static double SquaredDistance(MapPoint a,MapPoint b)
            {
                double x=a.X-b.X,z=a.Z-b.Z;
                return x*x+z*z;
            }
        }
    }
}
#endif
