#if UNITY_EDITOR
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public static class GameSaveCheck
    {
        public static void Verify()
        {
            string root=Path.Combine(Path.GetTempPath(),"ProjectCountySaves-"+Guid.NewGuid().ToString("N"));
            var saves=new GameSaves(root);
            Require(saves.List().Count==0,"The empty save list failed.");
            try
            {
                var map=new TerrainMap(manualRoadsOnly:true);
                var state=new GameState{seconds=45.5,speed=3,focusX=1234.5,focusZ=5678,heading=-25,range=351,
                    pitch=62,roadOverlay=true,contours=true,cityPhases=true,boundaries=true};
                saves.Write(map,null,state,"Kingsford / West");
                var first=saves.List().Single();
                Require(first.CanOverwrite&&Path.GetDirectoryName(first.Path)==saves.Folder,
                    "A slot name changed the save path.");
                map.BeginStroke();map.Dab(TerrainMap.Start,80,1,.5f,BrushMode.Raise,0);map.EndStroke();
                saves.Write(map,null,state,"County Two");
                saves.Write(map,null,state,null,quick:true);
                var fresh=new GameSaves(root);
                var second=fresh.List().Single(e=>e.Name=="County Two");
                var loaded=fresh.Read(second);
                Require(JsonUtility.ToJson(loaded.game)==JsonUtility.ToJson(state)&&
                    loaded.samples.Length>0&&fresh.Read(first).samples.Length==0&&fresh.List().Single(e=>e.Quick)!=null,
                    "Saving to different slots lost their camera or map state.");
                saves.Write(map,null,state,null,first);
                state.seconds=71;
                saves.Write(map,null,state,null,first);
                saves.Write(map,null,state,null,quick:true);
                var copies=fresh.List();
                Require(copies.Count==5&&copies.Count(e=>e.Backup)==2&&fresh.Read(first).game.seconds==71&&
                    fresh.Read(copies.Single(e=>e.Backup&&e.Name==first.Name)).game.seconds==45.5,
                    "Overwriting a named save or quicksave did not retain the previous revision.");

#if UNITY_EDITOR_WIN
                using(var locked=File.Open(first.Path,FileMode.Open,FileAccess.Read,FileShare.None))
                {
                    Require(fresh.List().Any(e=>e.Unreadable),"A locked file interrupted save browsing.");
                    bool failed=false;
                    try {saves.Write(map,null,state,null,first);}
                    catch(IOException){failed=true;}
                    Require(failed,"Replacing a locked save should fail on Windows.");
                }
                Require(fresh.Read(first).game.seconds==71&&!Directory.EnumerateFiles(saves.Folder,"*.tmp").Any(),
                    "An interrupted overwrite damaged the original or left a temporary file.");
#endif

                string legacy=Path.Combine(root,"FoundationMap.json");
                File.WriteAllText(legacy,"{\"version\":1,\"generator\":1,\"samples\":[{\"x\":2,\"z\":5,\"height\":35}]}");
                map.Save(Path.Combine(root,"BoundaryDemo.json"));
                Require(fresh.List().Count==copies.Count,"A legacy map was offered for play.");
                string retired=Path.Combine(saves.Folder,"Quicksave.county");
                File.Copy(first.Path,retired);
                using(var zip=ZipFile.Open(retired,ZipArchiveMode.Update))
                {
                    var info=zip.GetEntry("info.json");
                    string header;
                    using(var reader=new StreamReader(info.Open()))header=reader.ReadToEnd();
                    info.Delete();
                    using var writer=new StreamWriter(zip.CreateEntry("info.json").Open());
                    writer.Write(header.Replace(GameSaves.Build,"different-release"));
                }
                var stale=fresh.List().Single(e=>e.Path==retired);
                Require(stale.Unreadable&&!stale.CanOverwrite&&!stale.Quick&&stale.Details==GameSaves.Incompatible,
                    "A different build shared a playable or writable save slot.");
                bool incompatible=false;
                try {fresh.Read(stale);}
                catch(InvalidDataException e){incompatible=e.Message==GameSaves.Incompatible;}
                Require(incompatible,"Directly opening an earlier build succeeded.");
                saves.Write(map,null,state,null,quick:true);
                Require(fresh.List().Single(e=>e.Path==retired).Unreadable,"A new quicksave replaced an old build.");
                VerifyEconomy(root);
                VerifyLandmark(root);
                VerifyGeneratedWorld(root,first);
                VerifyWaterArchive(root,map,state);

                // Corrupt the payload while keeping the archive itself readable and internally consistent.
                using(var zip=ZipFile.Open(second.Path,ZipArchiveMode.Update))
                {
                    zip.GetEntry("map.json").Delete();
                    using var writer=new StreamWriter(zip.CreateEntry("map.json").Open());
                    writer.Write(map.CreateSave(null,state));
                }
                bool rejected=false;
                try {fresh.Read(second);}
                catch(InvalidDataException){rejected=true;}
                Require(rejected,"A changed save passed its checksum.");
                File.WriteAllText(second.Path,"truncated");
                Require(fresh.List().Any(e=>e.Unreadable)&&fresh.Read(first).game.seconds==71,
                    "A broken file prevented loading another save.");
                Debug.Log("Save archives passed: named slots, quicksave, backups, failures, legacy maps and tampering.");
            }
            finally {if(Directory.Exists(root))Directory.Delete(root,true);}
        }

        // Reopen a real archive without a current map. The recipe must rebuild
        // the survey before resolving the saved camera and city references.
        public static TerrainMap RestoreSurvey(TerrainMap source,JurisdictionMap.Area seat)
        {
            string root=Path.Combine(Path.GetTempPath(),"ProjectCountySurvey-"+Guid.NewGuid().ToString("N"));
            try
            {
                var saves=new GameSaves(root);
                var game=new GameState{focusX=seat.Label.X,focusZ=seat.Label.Z,range=1600,pitch=65,
                    boundaries=true,stateLines=true,settlementLines=true};
                saves.Write(source,null,game,"Large county survey");
                var file=saves.Read(saves.List().Single());
                var restored=new TerrainMap();
                restored.LoadSave(file);
                var center=new MapPoint(file.game.focusX,file.game.focusZ);
                Require(file.game.boundaries&&file.game.stateLines&&file.game.settlementLines&&
                    restored.Jurisdictions.CityAt(center)?.Id==seat.Id&&
                    restored.Jurisdictions.CountyAt(center)?.Id==seat.CountyId,
                    "Large survey lost its focused seat, county or boundary layers.");
                return restored;
            }
            finally {if(Directory.Exists(root))Directory.Delete(root,true);}
        }

        // Share the generated fixtures with WorldGenerationCheck. Loading
        // alternates sizes in one live session, like switching named saves.
        public static void VerifyScale(GeneratedWorld legacy,GeneratedWorld compact)
        {
            string root=Path.Combine(Path.GetTempPath(),"ProjectCountyScale-"+Guid.NewGuid().ToString("N"));
            var saves=new GameSaves(root);
            try
            {
                var large=new TerrainMap(manualRoadsOnly:true,world:legacy);
                var map=new TerrainMap(manualRoadsOnly:true,world:compact);
                var oldGame=SaveCorner(large,1609344,131072);
                var newGame=SaveCorner(map,804672,65536);
                using var water=new WaterWorld(map);
                using var session=new TerrainSession(map,water);
                Restore(oldGame,1609344,4095);
                Restore(newGame,804672,2047);

                // The incoming recipe must set the limits even when a larger
                // map is open. Exercise both old JSON and binary water storage.
                newGame.game.focusZ++;
                Reject(()=>TerrainMap.ParseSave(JsonUtility.ToJson(newGame),large),"camera");
                newGame.game.focusZ--;
                int x=newGame.samples[0].x;
                newGame.samples[0].x=65537;
                Reject(()=>TerrainMap.ParseSave(JsonUtility.ToJson(newGame),large),"elevation");
                newGame.samples[0].x=x;
                newGame.water[0].z=2048;
                Reject(()=>TerrainMap.ParseSave(JsonUtility.ToJson(newGame),large),"JSON water");
                const string name="Outside 500 miles";
                saves.PrepareWrite(map,newGame.game,name,null,false).Write(writer=>{
                    writer.Write(1);writer.Write(2048);writer.Write(0);writer.Write(new byte[GameSaves.WaterBytes]);
                });
                Reject(()=>saves.Read(saves.List().Single(e=>e.Name==name),map),"binary water");
                Debug.Log("PCW6 and PCW7 saves passed: corner edits, camera, water limits and world switching.");

                void Restore(TerrainMap.SaveFile file,double extent,int lastTile)
                {
                    session.LoadSave(file);
                    var edge=new MapPoint(extent,extent);
                    Require(map.World.Recipe.Code==file.worldCode&&map.ExtentMetres==extent&&map.Roads.ExtentMetres==extent&&
                        map.Height(edge)==file.samples.Single(s=>s.x==map.SampleCount&&s.z==map.SampleCount).height&&
                        water.Surfaces.Count==1&&water.Surfaces.ContainsKey(new WaterFlow.TileKey(lastTile,lastTile)),
                        "Switching map sizes lost the last terrain sample or water tile.");
                    bool Hover(float dx)=>TerrainWorkshop.TryHoverPoint(map,edge,
                        new Ray(new Vector3(dx,40000,0),Vector3.down),41000,out _);
                    Require(Hover(0)&&!Hover(1),"Camera picking crossed the loaded map edge.");
                }
            }
            finally {if(Directory.Exists(root))Directory.Delete(root,true);}

            TerrainMap.SaveFile SaveCorner(TerrainMap terrain,double extent,int n)
            {
                var corner=new MapPoint(extent,extent);
                float original=terrain.Height(corner);
                terrain.BeginStroke();
                terrain.Dab(corner,50,1,7,BrushMode.Flatten,original>100?40:180);
                terrain.EndStroke();
                Require(terrain.SampleCount==n&&terrain.Height(corner)!=original&&
                    terrain.Export().All(p=>p.x<=n&&p.z<=n),"A brush crossed the map edge.");
                var key=WaterWorld.TileAt(extent,extent,n/WaterFlow.Side);
                var frame=WaterFrame.Pack(key,new float[WaterFlow.Count],new float[WaterFlow.Count]);
                var game=new GameState{focusX=extent,focusZ=extent,range=960,pitch=55};
                string name="Edge "+terrain.World.Recipe.ExtentMiles;
                saves.Write(terrain,new[]{frame},game,name);
                var file=saves.Read(saves.List().Single(e=>e.Name==name),terrain);
                Require(file.game.focusX==extent&&file.game.focusZ==extent&&file.worldCode==terrain.World.Recipe.Code,
                    "A saved camera or map code changed at the world edge.");
                return file;
            }

            static void Reject(Action read,string field)
            {
                try {read();}
                catch(InvalidDataException){return;}
                throw new InvalidOperationException("PCW7 accepted out-of-bounds "+field+".");
            }
        }

        static void VerifyWaterArchive(string root,TerrainMap map,GameState state)
        {
            var saves=new GameSaves(root);
            var bed=new float[WaterFlow.Count];
            var depth=new float[WaterFlow.Count];
            bed[11]=-2.375f;depth[11]=4.125f;
            var frame=WaterFrame.Pack(new WaterFlow.TileKey(3,5),bed,depth);
            saves.Write(map,new[]{frame},state,"Binary water snapshot");
            var entry=saves.List().Single(e=>e.Name=="Binary water snapshot");
            Require(saves.Read(entry).water.Single().samples==frame.samples,"The binary water round trip changed the saved samples.");
            using(var zip=ZipFile.Open(entry.Path,ZipArchiveMode.Update))
            {
                var water=zip.GetEntry("water.bin");
                using var stream=water.Open();
                stream.Position=12;
                stream.WriteByte(1);
            }
            try
            {
                saves.Read(entry);
                throw new InvalidOperationException("A changed binary water tile passed its checksum.");
            }
            catch(InvalidDataException){}

            // At this size the previous base64 representation alone exceeded 512 MiB.
            const int tiles=50000;
            Require((long)tiles*frame.samples.Length>512L*1024*1024,"The large water fixture is too small.");
            saves.PrepareWrite(map,state,"Large water snapshot",null,false).Write(writer=>{
                var bytes=Convert.FromBase64String(frame.samples);
                writer.Write(tiles);
                for(int i=0;i<tiles;i++)
                {
                    writer.Write(i%WaterFlow.TileCount);writer.Write(i/WaterFlow.TileCount);writer.Write(bytes);
                }
            });
            var large=saves.List().Single(e=>e.Name=="Large water snapshot");
            using var archive=ZipFile.OpenRead(large.Path);
            Require(archive.GetEntry("water.bin").Length==4L+tiles*(8L+GameSaves.WaterBytes)&&
                archive.GetEntry("map.json").Length<frame.samples.Length*10L,
                "The large snapshot was truncated or copied into map JSON.");
            Debug.Log("Water archive passed: exact sample round trip, checksum rejection, and 50,000 streamed tiles.");
        }

        static void VerifyLandmark(string root)
        {
            const IndustryKind tower=IndustryKind.OneWorldTradeCenter;
            var prefab=UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Landmarks/One World Trade Center/One World Trade Center.prefab");
            Require(prefab&&prefab.GetComponent<MeshRenderer>().sharedMaterial.shader.name=="County/CurtainWall",
                "One World Trade Center or its material is missing.");
            var mesh=prefab.GetComponent<MeshFilter>().sharedMesh;
            Require(mesh.GetIndexCount(0)==1964*3&&Mathf.Abs(mesh.bounds.size.y-546.2f)<.01f&&
                prefab.transform.localScale==Vector3.one,"Landmark scale or triangle count changed.");

            var map=new TerrainMap(manualRoadsOnly:true);
            using var host=new TerrainSession(map);
            double mid=TerrainMap.Extent*.5;
            var center=new MapPoint(TerrainMap.ShoreX(mid)+21500,mid+8000);
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            map.BeginStroke();map.Dab(center,850,1,7,BrushMode.Flatten,100);map.EndStroke();
            Require(!host.PreviewIndustry(center,tower,out _,out _),"A tower had no access road.");
            Require(host.BuildRoad(RoadRequest.Between(At(-490,-70),At(490,70),null,type:RoadType.LocalStreet)),
                "Landmark street was rejected.");
            var click=At(0,37);
            Require(host.PreviewIndustry(click,tower,out var preview,out string reason),reason);
            Require(map.Towns.Workplaces.Count==0&&preview.parcel.stories==94&&
                preview.parcel.buildingWidth==74&&preview.parcel.buildingDepth==74,"Incorrect landmark preview.");
            Require(host.PlaceIndustry(click,tower)&&!host.PlaceIndustry(click,tower)&&
                !host.PlaceIndustry(click,IndustryKind.Factory),"The landmark parcel did not reserve its site.");
            var local=map.Towns.EconomyAt(preview.Point);
            Require(map.Towns.WorkplaceEconomy(map.Towns.Workplaces.Single()).Jobs==0&&local.Jobs==0&&
                local.Score==0&&local.Households==0&&local.Factories==0&&local.Farms==0,"Landmark created demand.");
            map.Towns.Advance(500,_=>false);
            Require(map.Towns.Towns.Count==0&&map.Towns.Workplaces.Count==1,"Landmark triggered automatic development.");

            var saves=new GameSaves(root);
            var game=new GameState{seconds=500,speed=0,focusX=center.X,focusZ=center.Z,range=900,pitch=60};
            saves.Write(map,null,game,"Tower");
            host.LoadSave(saves.Read(saves.List().Single(e=>e.Name=="Tower")));
            var saved=map.Towns.Workplaces.Single();
            Require(saved.kind==tower&&saved.site.x==preview.x&&saved.site.z==preview.z&&
                Mathf.Abs(saved.site.heading-preview.heading)<.001f&&!host.PlaceIndustry(click,tower),
                "Saved landmark lost its position, heading or parcel.");

            var remote=new TerrainMap(manualRoadsOnly:true);
            using var guest=new TerrainSession(remote);
            host.Host(0);guest.Join("127.0.0.1",host.Port);
            Wait(()=>guest.Ready&&remote.Towns.Workplaces.Count==1);
            Require(remote.Towns.Workplaces[0].kind==tower&&guest.PlaceIndustry(At(0,-37),tower),
                "A guest could not see or request the landmark.");
            Wait(()=>map.Towns.Workplaces.Count==2&&remote.Towns.Workplaces.Count==2);
            Require(remote.Towns.Workplaces[1].kind==tower&&map.Towns.Workplaces[1].kind==tower,
                "Guest and host disagree about the new landmark.");
            Debug.Log("Landmark passed: scale, placement, land claims, economy, named save and multiplayer.");

            void Wait(Func<bool> done)
            {
                var time=System.Diagnostics.Stopwatch.StartNew();
                while(!done()&&time.ElapsedMilliseconds<6000)
                {host.Pump();guest.Pump();System.Threading.Thread.Sleep(10);}
                Require(done(),"Landmark sync failed. "+host.Status+" / "+guest.Status);
            }
        }

        static void VerifyEconomy(string root)
        {
            var map=new TerrainMap(manualRoadsOnly:true);
            using var session=new TerrainSession(map);
            double mid=TerrainMap.Extent*.5;
            var center=new MapPoint(TerrainMap.ShoreX(mid)+21500,mid+8000);
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            map.BeginStroke();map.Dab(center,1250,1,7,BrushMode.Flatten,100);map.EndStroke();
            Require(session.BuildRoad(RoadRequest.Between(At(-800,0),At(800,0),null,type:RoadType.LocalStreet))&&
                session.PlaceIndustry(At(0,30),IndustryKind.Factory),"The saved factory fixture could not be placed.");
            map.Towns.Advance(500,_=>true);
            var state=new GameState{seconds=500,speed=0,focusX=center.X,focusZ=center.Z,range=900,pitch=60};
            var saves=new GameSaves(root);
            saves.Write(map,null,state,"Foundry");
            var restored=saves.Read(saves.List().Single(e=>e.Name=="Foundry"));
            Require(restored.foundingWait>0&&restored.foundingCursor==1,"The blocked workplace did not retain its turn.");
            session.LoadSave(restored);
            Require(map.Towns.Workplaces.Count==1&&map.Towns.Workplaces[0].kind==IndustryKind.Factory&&
                map.Towns.FoundingWait==restored.foundingWait&&map.Towns.FoundingCursor==restored.foundingCursor,
                "Reloading a named save lost the workplace or its next founding review.");
            map.Towns.Advance(state.seconds+restored.foundingWait-.1,_=>false);
            Require(map.Towns.Towns.Count==0,"The workplace was reviewed too soon after loading.");
            map.Towns.Advance(state.seconds+restored.foundingWait+.1,_=>false);
            Require(map.Towns.Towns.Count==1&&map.Towns.Towns[1].Automatic,"The workplace did not resume founding.");
            state.seconds+=restored.foundingWait+.1;
            saves.Write(map,null,state,null,quick:true);
            session.LoadSave(saves.Read(saves.List().Single(e=>e.Quick)));
            Require(map.Towns.Towns[1].Automatic&&map.Towns.Towns[1].HouseholdTarget>0,
                "Quicksave lost the automatic settlement or its local demand.");

            restored.workplaces[0].site.parcel.roadId=int.MaxValue;
            try {TerrainMap.ParseSave(JsonUtility.ToJson(restored));}
            catch(InvalidDataException){return;}
            throw new InvalidOperationException("A saved workplace with no access road was accepted.");
        }

        static void VerifyGeneratedWorld(string root,GameSaves.Entry classicEntry)
        {
            const string code="PCW5-RV-004812-84-36-67-50-11-U";
            Require(WorldRecipe.TryParse(code,out var recipe),"Could not parse the test world's recipe.");
            var map=new TerrainMap(manualRoadsOnly:true,world:GeneratedWorld.Generate(recipe));
            var start=map.StartingPoint;
            var pristine=map.Suitability.At(start.X,start.Z);
            var untouched=new MapPoint(start.X+700,start.Z+500);
            float original=map.Height(start),natural=map.Height(untouched),soil=map.Fertility(start);
            string boundaries=map.Jurisdictions.ToJson();
            map.BeginStroke();map.Dab(start,150,.75f,.14f,BrushMode.Raise,0);map.EndStroke();
            float edited=map.Height(start);
            Require(edited>original,"The generated map edit failed.");
            AddCrossing(1,RoadStructure.Bridge,start.Z+250,9);
            AddCrossing(2,RoadStructure.Tunnel,start.Z-250,11);
            var state=new GameState{seconds=123.5,speed=0,resumeSpeed=3,focusX=start.X,focusZ=start.Z,
                pitch=52,range=960,showFertility=true,structureOverlay=true,planningMask=5,legendIndex=2,
                growthMask=55,growthLegend=5,waterDepthOverlay=true,shorelineOverlay=true};

            // Give the route survey a live destination. Empty maps could pass a
            // round-trip check with an incorrectly disconnected street network.
            var town=map.World.Counties.Find("city-0").Label;
            map.BeginStroke();map.Dab(town,750,1,12,BrushMode.Flatten,100);map.EndStroke();
            using var water=new WaterWorld(map);
            using var session=new TerrainSession(map,water);
            session.SetSimulationSpeed(0);
            session.Clock.Restore(state.seconds);
            Require(session.BuildRoad(RoadRequest.Between(new MapPoint(town.X-250,town.Z),
                new MapPoint(town.X+250,town.Z),null,type:RoadType.LocalStreet))&&session.PlaceTown(town),
                "Could not establish the save test town.");
            var street=map.Suitability.At(town.X,town.Z);
            var dry=map.Suitability.At(start.X,start.Z);
            Require(street.Access.Jobs>0&&street.Access.Road>0&&!dry.Wet,"Invalid pre-save land survey.");
            var saves=new GameSaves(root);
            saves.Write(map,water.CaptureSave(),state,"River Valley");
            string legacy=Path.Combine(root,"FoundationMap.json");
            map.Save(legacy);

            // The quicksave records a later paused tick and a flooded site.
            // Materialize the same surface the player sees after a pending pour.
            session.Clock.Restore(state.seconds+15);
            water.Pour(start.X,start.Z,2800);
            var frames=water.CaptureSave();
            water.Replace(frames);
            var flooded=map.Suitability.At(start.X,start.Z);
            Require(flooded.Wet&&!flooded.Buildable,"The poured water did not reach the survey.");
            var quickState=JsonUtility.FromJson<GameState>(JsonUtility.ToJson(state));
            quickState.seconds=session.Clock.Seconds;
            saves.Write(map,frames,quickState,null,quick:true);

            var reopened=new GameSaves(root);
            var classic=reopened.Read(classicEntry);
            Require(classic.version==10&&classic.generator==1&&string.IsNullOrEmpty(classic.worldCode),
                "The classic game used the wrong save version or generator.");
            var early=reopened.Read(classicEntry);
            early.build=null;
            RequireRejected();
            early.build=GameSaves.Build;
            early.version=9;
            RequireRejected();
            void RequireRejected()
            {
                try {TerrainMap.ParseSave(JsonUtility.ToJson(early));}
                catch(InvalidDataException e) when(e.Message==GameSaves.Incompatible){return;}
                throw new InvalidOperationException("An incompatible full game was accepted.");
            }
            session.LoadSave(classic);
            float coastHeight=map.Height(untouched);
            Require(!map.IsProcedural&&map.Roads.Roads.Count==0&&map.EditCount==classic.samples.Length&&
                map.ConversionPolicy==LandConversion.Organic&&water.Surfaces.Count==0&&
                map.Suitability.At(town.X,town.Z).Access.Jobs==0,
                "A classic save retained the previous generated map.");
            var restored=reopened.Read(reopened.List().Single(e=>e.Name=="River Valley"));
            Require(restored.version==10&&restored.generator==2&&restored.worldCode==code&&
                JsonUtility.ToJson(restored.game)==JsonUtility.ToJson(state),
                "A generated game lost its recipe, overlays or camera.");
            session.LoadSave(restored);
            CheckWorld();
            Require(session.SimulationSpeed==0&&session.Clock.Seconds==state.seconds&&
                map.Suitability.At(start.X,start.Z).Equals(dry),"The named save lost its paused tick or dry site.");
            var quick=reopened.Read(reopened.List().Single(e=>e.Quick),map);
            Require(quick.version==10&&quick.worldCode==code,"The generated quicksave lost its recipe.");
            session.LoadSave(quick);
            CheckWorld();
            Require(session.SimulationSpeed==0&&session.Clock.Seconds==quickState.seconds&&
                map.Suitability.At(start.X,start.Z).Equals(flooded),"The quicksave lost its paused tick or flooded site.");
            Require(!reopened.List().Any(e=>e.Path==legacy),"Map-only exports must stay out of the game resume menu.");
            var old=TerrainMap.ParseSave(File.ReadAllText(legacy),map);
            Require(old.version==7&&old.generator==2&&old.worldCode==code&&old.game==null,
                "The legacy seeded map was mistaken for a full game.");
            session.LoadSave(classic);
            Require(!map.IsProcedural&&map.Height(untouched)==coastHeight&&map.Roads.Roads.Count==0,
                "Returning to Cedar Coast retained generated heights or structures.");
            session.LoadSave(old);
            CheckWorld();
            Require(map.Suitability.At(start.X,start.Z).Equals(dry),"The map-only load retained a previous flood.");
            var fresh=new TerrainMap(manualRoadsOnly:true,world:map.World);
            var empty=fresh.Suitability.At(town.X,town.Z);
            Require(empty.Access.Road==0&&empty.Access.Jobs==0&&empty.Commerce==0&&
                fresh.Suitability.At(start.X,start.Z).Equals(pristine),
                "A new session inherited a previous map's routes or flooding.");
            Debug.Log("System 01 saves passed: v10 named and quick saves, unrestricted policy, water, clock and live road access.");
            Debug.Log("Generated saves passed: world switching, terrain edits, bridge and tunnel spans, overlays and v7 maps.");

            void AddCrossing(int id,RoadStructure kind,double z,float lift)
            {
                Require(map.Roads.Add(new RoadRecord{id=id,type=RoadType.LocalStreet,structure=kind,
                    x0=start.X-180,x1=start.X+180,z0=z,z1=z,y0=100,y1=100,lift=lift,spanStart=.25f,spanEnd=.75f}),
                    "Could not create the "+kind+" fixture.");
            }

            void CheckWorld()
            {
                Require(map.World?.Recipe.Code==code&&map.Height(start)==edited&&map.Height(untouched)==natural&&
                    map.Fertility(start)==soil&&map.Jurisdictions.ToJson()==boundaries,
                    "The world, terrain edits, soil or county survey changed on reload.");
                Require(map.Roads.Roads.Count==3&&map.ConversionPolicy==LandConversion.Unrestricted&&
                    map.Suitability.At(town.X,town.Z).Equals(street),"The street, route survey or policy changed on reload.");
                for(int id=1;id<=2;id++)
                {
                    var path=map.Roads.Roads[id];
                    bool bridge=id==1;
                    Require(path.Road.structure==(bridge?RoadStructure.Bridge:RoadStructure.Tunnel)&&
                        path.Road.lift==(bridge?9:11)&&path.Road.spanStart==.25f&&path.Road.spanEnd==.75f&&
                        path.OnSpan(path.Length*.5f),"A structure or its span changed on reload.");
                }
            }
        }

        static void Require(bool pass,string message)
        {
            if(!pass)throw new InvalidOperationException(message);
        }
    }
}
#endif
