using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using Clipper2Lib;
using ProjectCounty.Foundation;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

public static class FoundationBuild
{
    const string Scene = "Assets/Scenes/CedarCoast.unity";

    [MenuItem("Project County/Verify Save Games")]
    public static void VerifySaveGames()
    {
        GameSaveCheck.Verify();
        GameProgressCheck.Verify();
        GameWaterCheck.Verify();
        Debug.Log("Save games passed: archive, resume timing, world state and multiplayer.");
    }

    [MenuItem("Project County/Verify Rural Properties")]
    public static void VerifyRuralProperties()
    {
        RuralPropertyCheck.Verify();
        FringeGrowthCheck.Verify();
    }

    [MenuItem("Project County/Build Windows Player")]
    public static void BuildWindows()
    {
        Verify();
        WorldGenerationCheck.Verify();
        LandSuitabilityCheck.Verify();
        VerifySaveGames();
        VerifyMultiplayer();
        VerifyWater();
        VerifyRoads();
        VerifyRoadTypes();
        VerifyRoadJunctions();
        VerifyStructures();
        RegionalRoadCheck.Verify();
        RegionalRoadCheck.VerifyMountainCapture();
        RegionalRoadCheck.VerifySwitchbacks();
        RegionalRoadCheck.VerifyEntrances();
        VerifyCityGrowth();
        VerifyFarms();
        VerifyFarmRoadCuts();
        AgricultureCheck.Verify();
        FarmRoadCheck.Verify();
        FarmSessionCheck.Verify();
        VerifyJurisdictions();
        VerifyMapCamera();
        MeasurementCheck.Verify();
        BlockPlanningCheck.Verify();
        BlockLabCheck.Verify();
        VerifyCaptureArchives();
        DebugReportArchiveCheck.Verify();
        PackageWindows();
    }

    [MenuItem("Project County/Verify City Growth")]
    public static void VerifyCityGrowth()
    {
        VerifyTownGrowth();
        RoadNetwork.VerifyTurnarounds();
        TownSimulation.VerifyEconomicPhases();
        TownSimulation.VerifyStreetReservations();
        TownSimulation.VerifyRegionalLinks();
        TownSimulation.VerifyStreetAcquisition();
        TownSimulation.VerifyStreetConnections();
        TownSimulation.VerifyStreetSupply();
        CityRoadCheck.Verify();
        TownSimulation.VerifyNeighborhoodGrowth();
        TownSimulation.VerifyFranklinville();
        VerifyManualRoadGrowth();
        EconomyCheck.Verify();
        StarterEconomyCheck.Verify();
        VerifyThroughRoadGrowth();
        VerifyTownLimitsAndDensity();
        MunicipalCheck.Verify();
        GovernmentSurveyCheck.Verify();
        VerifyTownLayouts();
        VerifyHousing();
        VerifyCityParcels();
        VerifyRuralProperties();
        VerifyPhaseLotSizes();
        VerifyDynamicBoundaries();
        Debug.Log("City growth checks passed.");
    }

    // A focused Windows build for municipal updates that leave the world
    // generator, resources and terrain systems unchanged.
    public static void BuildCityUpdate()
    {
        VerifyCityGrowth();
        VerifyJurisdictions();
        VerifySaveGames();
        VerifyMultiplayer();
        PackageWindows();
    }

    public static void BuildEconomyPhase1()
    {
        StarterEconomyCheck.Verify();
        PackageWindows();
    }

    static void PackageWindows()
    {
        var scene=EditorSceneManager.OpenScene(Scene);
        Require(scene.rootCount==1 && scene.GetRootGameObjects()[0].GetComponent<TerrainWorkshop>(),
            "The runtime terrain workshop is missing from Cedar Coast.");
        var workshop=new SerializedObject(scene.GetRootGameObjects()[0].GetComponent<TerrainWorkshop>());
        Require(workshop.FindProperty("towerPrefab").objectReferenceValue,"The landmark prefab is missing from Cedar Coast.");
        foreach(string shader in new[]{"CountyLand","CountyWater","CountyGuide","CountyWaterMarker","CountySeaSpray","CountyRoad","CountyBoundaryOverlay"})
            Require(Resources.Load<Shader>(shader),"Missing runtime shader: "+shader);
        Require(Resources.Load<Texture2D>("CedarCoastSkyline"),"Missing title-screen skyline art.");
        Require(Resources.Load<Texture2D>("ProjectCountyLogo"),"Missing Project County logo.");
        string output=Path.GetFullPath("Build/Windows/ProjectCounty.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        var report=BuildPipeline.BuildPlayer(new[]{Scene},output,BuildTarget.StandaloneWindows64,BuildOptions.None);
        Require(report.summary.result==BuildResult.Succeeded,"Unity Windows build failed: "+report.summary.result);
        var build=new CaptureBuild{id=report.summary.guid.ToString(),
            title=Environment.GetEnvironmentVariable("PROJECT_COUNTY_BUILD_TITLE")??"Windows build",
            releasedAt=DateTime.UtcNow.ToString("o")};
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(output),CaptureBuild.PackageFile),JsonUtility.ToJson(build,true));
        File.Copy("Assets/Plugins/Clipper2/License.txt",Path.Combine(Path.GetDirectoryName(output),"Clipper2-License.txt"),true);
        Debug.Log("Project County built at "+output);
    }

    [MenuItem("Project County/Verify Farm Growth")]
    public static void VerifyFarms()
    {
        var map=new TerrainMap();
        var guestMap=new TerrainMap();
        using var host=new TerrainSession(map);
        using var guest=new TerrainSession(guestMap);
        double middle=TerrainMap.Extent*.5;
        MapPoint center=new(TerrainMap.ShoreX(middle)+21500,middle+8000);
        Require(map.Jurisdictions.CityAt(center)==null,"The farm test road must start outside a city.");
        map.BeginStroke();map.Dab(center,1900,1,7,BrushMode.Flatten,100);map.EndStroke();
        Require(host.BuildRoad(RoadRequest.Between(new MapPoint(center.X-800,center.Z),
            new MapPoint(center.X+800,center.Z+290),new MapPoint(center.X-70,center.Z-510),
            type:RoadType.RuralGravel))&&map.Roads.Roads.Count==1,
            "The farm test road could not be placed.");
        for(int i=0;i<18;i++)map.Farms.Advance(i*2,_=>false);
        Require(map.Farms.Farms.Count is >=2 and <=5,"Farm founding did not gradually populate the eligible road.");
        var farm=map.Farms.Farms[1];
        Require(farm.Fields.Count>=2&&farm.Acres>=25&&farm.Acres<100&&
            map.Farms.At(farm.Home)==farm&&map.Farms.At(farm.Fields[0].Center)==farm&&
            map.Farms.At(new MapPoint(farm.Home.X+18,farm.Home.Z))!=farm,
            "Farmhouse, starting acreage and property lookup disagree.");
        Require(map.Roads.Roads.TryGetValue(farm.AccessRoad,out var spur)&&spur.Road.type==RoadType.RuralGravel&&
            spur.Road.startRoadId>0,"The automatically placed farm access road is disconnected.");
        var roadside=map.Roads.Roads[1];
        bool curvedField=false;
        foreach(var holding in map.Farms.Farms.Values)
        foreach(var plot in holding.Fields)
        {
            int frontage=0;
            foreach(var vertex in plot.Outline)
            {
                var roadPoint=roadside.Nearest(vertex.Point);
                double dx=vertex.x-roadPoint.Point.X,dz=vertex.z-roadPoint.Point.Z;
                double setback=roadside.Profile.Ditches?2.5:1;
                if(Math.Abs(Math.Sqrt(dx*dx+dz*dz)-roadside.Profile.HalfWidth-setback)<.9)frontage++;
            }
            curvedField|=frontage>=3&&plot.Outline.Count>4;
        }
        Require(curvedField,"No field boundary followed the curve of the test road.");
        Require(FarmSimulation.ExpansionChance(50)>FarmSimulation.ExpansionChance(466)&&
            FarmSimulation.ExpansionChance(466)>FarmSimulation.ExpansionChance(1000)&&FarmSimulation.ExpansionChance(2000)>0,
            "Large farms did not retain a smaller positive chance of expansion.");
        host.Host(0);guest.Join("127.0.0.1",host.Port);
        Wait(()=>guest.Ready,"Late join did not finish.");
        Require(guestMap.Farms.Farms.Count==map.Farms.Farms.Count&&guestMap.Farms.Farms[1].Fields.Count==farm.Fields.Count&&
            guestMap.Roads.Roads.ContainsKey(farm.AccessRoad),"Late join lost a farm or access road.");
        int original=farm.Fields.Count;
        double now=35;
        for(int i=0;i<220&&farm.Fields.Count==original;i++,now+=FarmSimulation.GrowthInterval)
            map.Farms.Advance(now,_=>false);
        Require(farm.Fields.Count>original,"A farm with available land never added a field.");
        Wait(()=>guestMap.Farms.Farms[1].Fields.Count==farm.Fields.Count,"A guest did not receive a new farm field.");
        var added=farm.Fields[^1];
        Require(guestMap.Farms.At(added.Center)?.Id==farm.Id,"The new property edge did not reach the guest.");
        string file=Path.Combine(Path.GetTempPath(),"County-farm-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            map.Save(file);
            var reloaded=new TerrainMap();
            reloaded.Load(file);
            Require(reloaded.Farms.At(added.Center)?.Id==farm.Id&&reloaded.Roads.Roads.ContainsKey(farm.AccessRoad),
                "Saving and reopening lost a farm field or its road.");
            Require(reloaded.Farms.At(added.Center).Fields[^1].Outline.Count==added.Outline.Count,
                "Reloading lost the field boundary vertices.");
            string oldVersion=Path.Combine(Path.GetTempPath(),"County-prefarm-"+Guid.NewGuid().ToString("N")+".json");
            try
            {
                new TerrainMap().Save(oldVersion);
                double legacyWidth=TerrainMap.Spacing*24;
                int oldX=(int)(center.X/legacyWidth),oldZ=(int)(center.Z/legacyWidth);
                var historic=new FarmRecord{id=farm.Id,accessRoad=farm.AccessRoad,x=farm.Home.X,z=farm.Home.Z,
                    fields=new[]{new FarmCell{x=oldX,z=oldZ},new FarmCell{x=oldX+1,z=oldZ}}};
                string legacy=File.ReadAllText(oldVersion).Replace("\"version\":5","\"version\":4")
                    .Replace("\"farms\":[]","\"farms\":["+JsonUtility.ToJson(historic)+"]");
                File.WriteAllText(oldVersion,legacy);
                var migrated=new TerrainMap();
                migrated.Load(oldVersion);
                Require(migrated.Farms.Farms.TryGetValue(1,out var converted)&&converted.Fields.Count>=1&&
                    converted.Fields[0].Outline.Count>=3&&Math.Abs(converted.Acres-2*legacyWidth*legacyWidth/4046.8564224)<.02,
                    "A grid-based farm did not migrate into a polygon.");
                new TerrainMap().Save(oldVersion);
                File.WriteAllText(oldVersion,File.ReadAllText(oldVersion).Replace("\"version\":5","\"version\":2"));
                reloaded.Load(oldVersion);
                Require(reloaded.Farms.Farms.Count==0,"An older terrain save did not load cleanly.");
            }
            finally { if(File.Exists(oldVersion))File.Delete(oldVersion); }
        }
        finally { if(File.Exists(file))File.Delete(file); }
        double before=0;
        foreach(var holding in map.Farms.Farms.Values)before+=holding.Acres;
        for(int i=0;i<360;i++)map.Farms.Advance(now+i*5,_=>false);
        double after=0;
        var existing=new System.Collections.Generic.List<(Paths64 region,Rect64 bounds)>();
        foreach(var holding in map.Farms.Farms.Values)
        {
            after+=holding.Acres;
            foreach(var plot in holding.Fields)
            {
                var region=new Paths64();
                foreach(var ring in plot.Rings)
                {
                    var path=new Path64();
                    foreach(var point in ring.points)path.Add(new Point64(Math.Round(point.x*100),Math.Round(point.z*100)));
                    region.Add(path);
                }
                var bounds=Clipper.GetBounds(region);
                foreach(var other in existing)
                    if(bounds.Intersects(other.bounds))
                        Require(Math.Abs(Clipper.Area(Clipper.Intersect(region,other.region,FillRule.NonZero)))<=25,
                            "Two farms claimed the same land during sustained growth.");
                existing.Add((region,bounds));
            }
        }
        Require(after>=before+35,"Farm growth stalled despite the open land around the test road.");
        Debug.Log("Farm growth passed: sustained non-overlapping expansion, curved frontage, gravel access, ownership, migration, saves and multiplayer.");

        void Wait(Func<bool> ready,string error)
        {
            var deadline=Stopwatch.StartNew();
            while(!ready()&&deadline.ElapsedMilliseconds<8000){host.Pump();guest.Pump();Thread.Sleep(8);}
            Require(ready(),error+" "+host.Status+" / "+guest.Status);
        }
    }

    [MenuItem("Project County/Verify Roads Through Farms")]
    public static void VerifyFarmRoadCuts()
    {
        var map=new TerrainMap();
        var peerMap=new TerrainMap();
        string save=Path.Combine(Path.GetTempPath(),"County-field-cuts-"+Guid.NewGuid().ToString("N")+".json");
        double middle=TerrainMap.Extent*.5;
        MapPoint center=new(TerrainMap.ShoreX(middle)+21500,middle+8000);
        MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
        try
        {
            map.BeginStroke();map.Dab(center,1150,1,7,BrushMode.Flatten,110);map.EndStroke();
            map.Save(save);
            var home=At(500,520);
            var example=new FarmRecord{id=1,accessRoad=1,x=home.X,z=home.Z,wait=FarmSimulation.GrowthInterval,
                parcels=new[]{Parcel(1,0,FarmLand.Wheat),Parcel(2,350,FarmLand.Woodland)}};
            string saveData=File.ReadAllText(save).Replace("\"farms\":[]","\"farms\":["+JsonUtility.ToJson(example)+"]");
            File.WriteAllText(save,saveData);
            map.Load(save);
            using var host=new TerrainSession(map);
            using var guest=new TerrainSession(peerMap);
            host.Host(0);guest.Join("127.0.0.1",host.Port);
            Sync(()=>guest.Ready);
            var farm=map.Farms.Farms[1];
            double initial=farm.Acres;
            Require(host.BuildRoad(RoadRequest.Between(At(-230,0),At(0,0),null,type:RoadType.RuralGravel))&&
                map.Roads.Roads.Count==1&&farm.WheatCount==1&&farm.Acres<initial&&map.Farms.At(At(-60,0))==null,
                "A dead-end road did not notch the field while keeping it connected.");
            Sync(()=>peerMap.Roads.Roads.Count==1&&peerMap.Farms.At(At(-60,0))==null);
            Require(peerMap.Farms.Farms[1].WheatCount==1,"A guest split a field at a partial cut.");
            Require(host.BuildRoad(RoadRequest.Between(At(0,0),At(230,0),null,type:RoadType.RuralGravel))&&
                map.Roads.Roads.Count==2&&farm.WheatCount==2&&map.Farms.At(At(0,95))==farm&&map.Farms.At(At(0,-95))==farm,
                "A complete road cut did not produce two fields under the original farm.");
            Sync(()=>peerMap.Roads.Roads.Count==2&&peerMap.Farms.Farms[1].WheatCount==2);
            Require(host.BuildRoad(RoadRequest.Between(At(-230,350),At(230,350),null,type:RoadType.RuralGravel))&&
                map.Roads.Roads.Count==3&&farm.WoodlandCount==2,"A split woodland parcel lost its land cover.");
            Sync(()=>peerMap.Roads.Roads.Count==3&&peerMap.Farms.Farms[1].WoodlandCount==2);
            int wooded=0;
            for(int i=1;i<=10000;i++)if(FarmSimulation.NewFieldIsWoodland(i,1))wooded++;
            Require(wooded is >=820 and <=980,"The woodland creation rate did not approximate 9%.");
            map.Save(save);
            var reopened=new TerrainMap();
            reopened.Load(save);
            Require(reopened.Farms.Farms[1].WheatCount==2&&reopened.Farms.Farms[1].WoodlandCount==2&&
                Math.Abs(reopened.Farms.Farms[1].Acres-farm.Acres)<.01,"A save lost the split boundaries or cover.");
            Debug.Log("Farm road cuts passed: connected notch, complete split, woodland inheritance, ownership, saves and guest replication.");

            FarmParcel Parcel(int id,double z,FarmLand land)=>new(){id=id,land=land,rings=new[]{new FarmRing{points=new[]{
                new FarmVertex(At(-150,z-115)),new FarmVertex(At(150,z-115)),new FarmVertex(At(150,z+115)),
                new FarmVertex(At(-150,z+115))}}}};

            void Sync(Func<bool> complete)
            {
                var timer=Stopwatch.StartNew();
                while(!complete()&&timer.ElapsedMilliseconds<8000){host.Pump();guest.Pump();Thread.Sleep(8);}
                Require(complete(),"A guest did not receive the road and parcel change together.");
            }
        }
        finally {if(File.Exists(save))File.Delete(save);}
    }

    [MenuItem("Project County/Verify Capture Archive")]
    public static void VerifyCaptureArchives()
    {
        string root=Path.Combine(Path.GetTempPath(),"County-capture-check-"+Guid.NewGuid().ToString("N"));
        try
        {
            var first=new CaptureBuild{id=new string('a',40),title="Improved road system\nRelease notes",releasedAt="2026-12-06T16:45:00Z"};
            var second=new CaptureBuild{id=new string('b',40),title="Improved road system",releasedAt=first.releasedAt};
            byte[] fixture={1,2,3};
            string split=BuildCaptureArchive.Save(first,false,fixture,root);
            string later=BuildCaptureArchive.Save(second,false,fixture,root);
            string debug=BuildCaptureArchive.Save(first,true,fixture,root);
            Require(Path.GetFileName(Path.GetDirectoryName(split))=="aaaaaaa - Improved road system"&&
                Path.GetFileName(Path.GetDirectoryName(later))=="bbbbbbb - Improved road system",
                "Two releases on the same date did not get distinct named screenshot folders.");
            Require(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(debug)))=="Project County Debug Captures"&&
                Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(split)))=="Project County ScreenCaps",
                "Debug and split screenshots did not get separate archives.");
            first.title="A later title for the same build";
            var repeated=BuildCaptureArchive.Save(first,false,fixture,root);
            Require(repeated!=split&&Path.GetDirectoryName(repeated)==Path.GetDirectoryName(split),
                "Successive captures overwrote a file or split one build's archive.");
            var renamed=new CaptureBuild{id=new string('c',40),title="../Invalid: road <> name? *",releasedAt=first.releasedAt};
            string safe=BuildCaptureArchive.Save(renamed,true,fixture,root);
            var dir=Path.GetDirectoryName(safe);
            Require(Path.GetFileName(dir)=="ccccccc - Invalid road name"&&
                JsonUtility.FromJson<CaptureBuild>(File.ReadAllText(Path.Combine(dir,"build-info.json"))).releasedAt==first.releasedAt,
                "Capture metadata or folder naming was not preserved.");
        }
        finally {if(Directory.Exists(root))Directory.Delete(root,true);}
        Debug.Log("Capture archive passed: build identity, same-date releases, renamed builds, separate roots, safe titles and release metadata.");
    }

    [MenuItem("Project County/Verify City Limits and Density")]
    public static void VerifyTownLimitsAndDensity()
    {
        var namedMap=new TerrainMap();
        var rosewood=namedMap.Jurisdictions.Find("rosewood");
        namedMap.BeginStroke();namedMap.Dab(rosewood.Label,250,1,1.5f,BrushMode.Flatten,125);namedMap.EndStroke();
        using(var named=new TerrainSession(namedMap))
        {
            Require(named.PlaceTown(rosewood.Label)&&namedMap.Towns.Towns[1].Limits==rosewood,
                "A town founded in Rosewood did not inherit the existing city limits.");
            Require(namedMap.Towns.At(new MapPoint(719650,804090))?.Id==1&&
                namedMap.Towns.At(new MapPoint(719650,803440))?.Id==1,
                "A cross-county city lost its shared growth boundary.");
        }
        var map=new TerrainMap();
        var origin=new MapPoint(TerrainMap.ShoreX(TerrainMap.Extent*.5)+17000,TerrainMap.Extent*.5+9500);
        MapPoint At(float x,float z)=>new(origin.X+x,origin.Z+z);
        map.BeginStroke();map.Dab(origin,850,1,1.5f,BrushMode.Flatten,100);map.EndStroke();
        using var session=new TerrainSession(map);
        Require(session.PlaceTown(origin),"The limits fixture could not found a town.");
        var town=map.Towns.Towns[1];
        string cityId=town.Limits.Id;
        Require(map.Jurisdictions.CityAt(origin)?.Id==cityId&&map.Jurisdictions.CityAt(At(201,0))?.Id!=cityId,
            "A new town does not have fixed, visible city limits.");
        double clock=session.Clock.Seconds;
        for(int i=0;i<3;i++)Next();
        Require(town.Homes.Count>=6&&town.Roads.Count==1,"The starter street did not fill first.");
        RoadNetwork.Path playerRoad=null;
        Require(session.BuildRoad(RoadRequest.Between(At(-145,112),At(145,112),null,type:RoadType.LocalStreet),
            path=>playerRoad=path),"The player-built road did not place.");
        for(int i=0;i<61;i++)Next();
        bool usedPlayerRoad=false;
        foreach(var home in town.Homes)if(home.parcel?.roadId==playerRoad.Road.id)usedPlayerRoad=true;
        Require(usedPlayerRoad,"Growth ignored a newly placed road.");
        foreach(var home in town.Homes)
        {
            var city=map.Jurisdictions.CityAt(home.Point);
            Require(city?.Id==cityId&&city.Contains(new MapPoint(home.x+5,home.z+5))&&
                city.Contains(new MapPoint(home.x-5,home.z-5)),"A home was built across the city limits.");
            foreach(var ring in home.parcel.boundary)
                foreach(var p in ring.points)Require(city.Contains(p.Point),"A parcel crossed the municipal limit.");
        }
        foreach(int id in town.Roads)
        {
            var path=map.Roads.Roads[id];
            foreach(var station in path.Stations)
                Require(town.Limits.Contains(station.Offset(path.Profile.HalfWidth))&&
                    town.Limits.Contains(station.Offset(-path.Profile.HalfWidth)),
                    "An automatic street extended past the city limits.");
        }
        int buildings=town.Homes.Count;
        int previousTier=0;
        int successful=0;
        for(int i=0;i<buildings*3;i++)
        {
            var previous=new HousingType[buildings];
            for(int h=0;h<buildings;h++)previous[h]=town.Homes[h].type;
            Next(point=>{
                foreach(var home in town.Homes)
                    if(Math.Abs(point.X-home.x)<.01&&Math.Abs(point.Z-home.z)<.01)return false;
                return true;
            });
            for(int h=0;h<buildings;h++)
            {
                var current=town.Homes[h].type;
                if(current==previous[h])continue;
                Require((int)current==(int)previous[h]+1&&(int)current>=previousTier,"Density jumped a tier or upgraded out of order.");
                previousTier=(int)current;
                successful++;
            }
        }
        Require(successful>0&&previousTier==(int)HousingType.Skyscraper&&town.Homes.Count==buildings,
            "A constrained city did not progress through the density tiers.");

        string save=Path.Combine(Path.GetTempPath(),"County-density-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            map.Save(save);
            var restored=new TerrainMap();
            restored.Load(save);
            Require(restored.Jurisdictions.CityAt(origin)?.Id==cityId&&
                HasTower(restored.Towns.Towns[1]),
                "City limits or upgraded buildings did not survive a save and load.");
        }
        finally {if(File.Exists(save))File.Delete(save);}
        Debug.Log("City limits passed: player roads, fixed limits, bounded street growth, all density tiers and save restoration.");

        void Next(Func<MapPoint,bool> wet=null)
        {
            clock+=5.1;
            map.Towns.Advance(clock,wet??(_=>false));
        }

        static bool HasTower(TownSimulation.Town item)
        {
            foreach(var home in item.Homes)if(home.type==HousingType.Skyscraper)return true;
            return false;
        }
    }

    [MenuItem("Project County/Verify Through Road Growth")]
    public static void VerifyThroughRoadGrowth()
    {
        var map=new TerrainMap();
        double middle=TerrainMap.Extent*.5;
        var center=new MapPoint(TerrainMap.ShoreX(middle)+17000,middle+9500);
        var west=new MapPoint(center.X-620,center.Z);
        var east=new MapPoint(center.X+620,center.Z);
        map.BeginStroke();map.Dab(center,850,1,1.5f,BrushMode.Flatten,100);map.EndStroke();
        using var session=new TerrainSession(map);
        Require(session.BuildRoad(RoadRequest.Between(west,east,null,type:RoadType.Collector))&&
            session.PlaceTown(center),"Could not found a town on the through road.");
        var town=map.Towns.Towns[1];
        Require(town.Roads.Count==1&&!town.Limits.Contains(west)&&!town.Limits.Contains(east),
            "Expected a single starting road with both endpoints outside town.");
        int trunk=town.Roads[0],branch=0;
        double clock=session.Clock.Seconds;
        for(int tick=1;tick<=70;tick++)
        {
            map.Towns.Advance(clock+tick*5.1,_=>false);
            if(branch==0&&town.Roads.Count>1)
            {
                branch=town.Roads[1];
                var street=map.Roads.Roads[branch].Road;
                Require(street.startRoadId==trunk&&town.Limits.Contains(street.End)&&Math.Abs(street.End.Z-center.Z)>25,
                    "The first branch did not connect into the town interior.");
                Require(town.Homes.Count<=25&&town.Limits.Contains(new MapPoint(center.X+135,center.Z))&&
                    !System.Linq.Enumerable.Any(town.Homes,h=>Math.Abs(h.x-center.X)>120),
                    "The city waited for distant through-road frontage to fill.");
                Debug.Log($"Through-road branch opened with {town.Homes.Count} homes on review {tick}.");
            }
            if(branch>0&&System.Linq.Enumerable.Any(town.Homes,h=>h.parcel?.roadId==branch))return;
        }
        throw new Exception("Through-road growth failed to open and populate a side street. "+town.LastDecision.reason);
    }

    static void VerifyManualRoadGrowth()
    {
        var map=new TerrainMap(manualRoadsOnly:true);
        double z=TerrainMap.Extent*.5;
        var center=new MapPoint(TerrainMap.ShoreX(z)+17000,z+9500);
        map.BeginStroke();map.Dab(center,850,1,1.5f,BrushMode.Flatten,100);map.EndStroke();
        using var session=new TerrainSession(map);
        Require(!session.StartGeneratedRoads()&&!session.StartGeneratedRoads(reset:true)&&
            map.Roads.Roads.Count==0,"The city tool enabled automatic regional roads.");
        Require(session.BuildRoad(RoadRequest.Between(new MapPoint(center.X-605,center.Z),
            new MapPoint(center.X+605,center.Z),null,type:RoadType.LocalStreet))&&session.PlaceTown(center),
            "Manual mode could not found a city on player frontage.");
        Require(map.Roads.Roads.Count==1&&map.Towns.Towns[1].Roads[0]==1,"The city ignored usable player frontage.");
        double clock=session.Clock.Seconds;
        for(int i=1;i<=65;i++)
        {
            map.Towns.Advance(clock+i*5.1,_=>false);
            map.Farms.Advance(clock+i*5.1,_=>false);
        }
        Require(map.Towns.Towns[1].Homes.Count>3&&map.Roads.Roads.Count>1&&
            map.Roads.Roads.Count==map.Towns.Towns[1].Roads.Count,
            "The placed town failed to extend the existing street network or an unrelated road was built.");
        var rural=new TerrainMap(manualRoadsOnly:true);
        using var farmSession=new TerrainSession(rural);
        var ruralCenter=new MapPoint(TerrainMap.ShoreX(z)+21500,z+8000);
        rural.BeginStroke();rural.Dab(ruralCenter,1900,1,7,BrushMode.Flatten,100);rural.EndStroke();
        Require(farmSession.BuildRoad(RoadRequest.Between(new MapPoint(ruralCenter.X-800,ruralCenter.Z),
            new MapPoint(ruralCenter.X+800,ruralCenter.Z+290),new MapPoint(ruralCenter.X-70,ruralCenter.Z-510),
            type:RoadType.RuralGravel)),"Could not place the manual farm road.");
        for(int tick=0;tick<90;tick++)
        {
            rural.Farms.Advance(tick*5.1,_=>false);
            rural.Towns.Advance(tick*5.1,_=>false);
        }
        Require(rural.Towns.Towns.Count==0,"Farm growth on a rural road started an automatic city.");
        Require(rural.Roads.Roads.Count==1&&rural.Farms.Farms.TryGetValue(1,out var farm)&&
            farm.AccessRoad==1&&farm.Fields.Count>2,"Manual farm frontage failed to support founding and expansion.");
        Debug.Log("Placed cities extended player streets. Automatic regional roads and farm spurs stayed off.");
    }

    [MenuItem("Project County/Verify Basic Town Growth")]
    public static void VerifyTownGrowth()
    {
        var map=new TerrainMap();
        var origin=new MapPoint(TerrainMap.ShoreX(TerrainMap.Extent*.5)+17000,TerrainMap.Extent*.5+9500);
        map.BeginStroke();map.Dab(origin,850,1,1.5f,BrushMode.Flatten,100);map.EndStroke();
        using var host=new TerrainSession(map);
        Require(!host.PlaceTown(new MapPoint(0,origin.Z)),"A city was placed offshore.");
        Require(host.PlaceTown(origin),"Could not found a town on dry, flat ground.");
        var town=map.Towns.Towns[1];
        Require(town.Homes.Count==3&&town.Roads.Count==1&&map.Roads.Roads[town.Roads[0]].Road.type==RoadType.LocalStreet,
            "The starter town did not get three houses and one local street.");
        Require(!host.PlaceTown(origin),"The town could be placed twice at the same location.");
        Require(!host.PreviewRoad(RoadRequest.Between(new MapPoint(town.Homes[0].x,town.Homes[0].z-40),
            new MapPoint(town.Homes[0].x,town.Homes[0].z+40),null,type:RoadType.Arterial)).CanBuild,
            "The road tool could place pavement through a house.");
        Func<MapPoint,bool> dry=_=>false;
        double time=host.Clock.Seconds;
        map.Towns.Advance(time+3,dry);
        Require(town.Homes.Count==3,"A town grew before the first simulation interval.");
        int tick=0;
        while(town.Roads.Count==1&&tick<16)map.Towns.Advance(time+(++tick)*5.1,dry);
        Require(town.Homes.Count>=6&&town.Roads.Count==2,"The town did not fill its starter frontage before extending. "+
            town.Homes.Count+" homes, "+town.LastDecision.reason);
        var extension=map.Roads.Roads[town.Roads[1]].Road;
        Require(extension.startRoadId==town.Roads[0],"The new street was detached.");
        int homes=town.Homes.Count;
        map.Towns.Advance(time+(++tick)*5.1,_=>true);
        Require(town.Stalled&&town.Homes.Count==homes,"Growth did not pause when nearby land became unusable.");
        map.Towns.Advance(time+(++tick)*5.1,dry);
        Require(!town.Stalled&&town.Homes.Count==homes+1,"A new house did not appear beside the extension.");
        int grown=town.Homes.Count;

        string save=Path.Combine(Path.GetTempPath(),"County-town-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            map.Save(save);
            var guestMap=new TerrainMap();
            guestMap.Load(save);
            Require(guestMap.Towns.Towns[1].Homes.Count==grown&&guestMap.Towns.Towns[1].Roads[1]==extension.id,
                "Town growth and street ownership did not persist.");
            using var synchronizedHost=new TerrainSession(guestMap);
            synchronizedHost.Host(0);
            var joined=new TerrainMap();
            using var guest=new TerrainSession(joined);
            guest.Join("127.0.0.1",synchronizedHost.Port);
            Wait(()=>guest.Ready,"Guest did not join the town fixture.");
            Require(joined.Towns.Towns[1].Homes.Count==grown,"A late join did not receive the grown town.");
            Require(guest.PlaceTown(new MapPoint(origin.X,origin.Z+290)),"Guest could not request town placement.");
            Wait(()=>joined.Towns.Towns.Count==2&&guestMap.Towns.Towns.Count==2,"Guest town was not replicated.");
            Require(joined.Towns.Towns[2].Homes.Count==3&&joined.Roads.Roads.ContainsKey(joined.Towns.Towns[2].Roads[0]),
                "Guest did not receive the town and its starter street.");
            synchronizedHost.SetSimulationSpeed(10);
            Wait(()=>joined.Towns.Towns[2].Homes.Count>=4,"The guest did not receive the next property update.");
            Require(JsonUtility.ToJson(joined.Towns.Towns[2].Homes[3].parcel)==
                JsonUtility.ToJson(guestMap.Towns.Towns[2].Homes[3].parcel),"The guest parcel differed from the host parcel.");

            void Wait(Func<bool> done,string error)
            {
                var watch=Stopwatch.StartNew();
                while(!done()&&watch.ElapsedMilliseconds<6000)
                {synchronizedHost.Pump();guest.Pump();Thread.Sleep(8);}
                Require(done(),error);
            }
        }
        finally {if(File.Exists(save))File.Delete(save);}
        Debug.Log("Town growth passed: placement, timed houses, automatic street extension, blocked growth, recovery, saves and multiplayer.");
    }

    [MenuItem("Project County/Verify Town Layout Variety")]
    public static void VerifyTownLayouts()
    {
        var headings=new System.Collections.Generic.HashSet<int>();
        var lengths=new System.Collections.Generic.HashSet<int>();
        double middle=TerrainMap.Extent*.5;
        for(int i=0;i<6;i++)
        {
            var map=new TerrainMap();
            var site=new MapPoint(TerrainMap.ShoreX(middle)+18000+i*723,middle+16400+i*911);
            map.BeginStroke();map.Dab(site,700,1,1.5f,BrushMode.Flatten,100);map.EndStroke();
            using var session=new TerrainSession(map);
            Require(session.PlaceTown(site),"The layout fixture could not found town "+i+".");
            var town=map.Towns.Towns[1];
            double now=session.Clock.Seconds;
            for(int tick=1;tick<=10;tick++)map.Towns.Advance(now+tick*5.1,_=>false);
            Require(town.Roads.Count>=2,"The layout fixture did not grow a connected street.");
            var spine=map.Roads.Roads[town.Roads[0]];
            var extension=map.Roads.Roads[town.Roads[1]];
            Require(extension.Road.startRoadId==spine.Road.id&&town.Limits.Contains(extension.Road.End),
                "A varied street either lost its junction or extended outside the city.");
            Vector2 heading=spine.Stations[0].Direction;
            headings.Add(Mathf.RoundToInt(Mathf.Atan2(heading.y,heading.x)*Mathf.Rad2Deg));
            lengths.Add(Mathf.RoundToInt(extension.Length));
        }
        Require(headings.Count>=2&&lengths.Count>=2,"Towns repeated the same starting alignment and extension length.");
        Debug.Log("Town layouts passed: location-seeded alignments, varying block lengths, connected streets, and city limits.");
    }

    public static void VerifyCityParcels()
    {
        var map=new TerrainMap();
        double middle=TerrainMap.Extent*.5;
        var origin=new MapPoint(TerrainMap.ShoreX(middle)+17500,middle+9800);
        MapPoint At(double x,double z)=>new(origin.X+x,origin.Z+z);
        map.BeginStroke();map.Dab(origin,850,1,1.5f,BrushMode.Flatten,100);map.EndStroke();
        using var session=new TerrainSession(map);
        Require(session.BuildRoad(RoadRequest.Between(At(-155,0),At(155,0),At(12,-43),type:RoadType.LocalStreet)),
            "The curved frontage fixture could not place a street.");
        string file=Path.Combine(Path.GetTempPath(),"County-city-parcels-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            var field=new FarmParcel{id=1,land=FarmLand.Wheat,rings=new[]{new FarmRing{points=new[]{
                new FarmVertex(At(-139,45)),new FarmVertex(At(132,45)),
                new FarmVertex(At(132,140)),new FarmVertex(At(-139,140))
            }}}};
            var farm=new FarmRecord{id=1,accessRoad=1,x=origin.X-155,z=origin.Z+145,parcels=new[]{field}};
            map.Save(file);
            string before=File.ReadAllText(file).Replace("\"farms\":[]","\"farms\":["+JsonUtility.ToJson(farm)+"]");
            File.WriteAllText(file,before);
            map.Load(file);
            var checkBoundary=typeof(TownSimulation).GetMethod("ParcelBoundaryClear",
                System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
            bool Clear(Paths64 shape)=>(bool)checkBoundary.Invoke(map.Towns,new object[]{shape,null});
            Paths64 Square(MapPoint center)=>new(){Polygon(new[]{
                new FarmVertex(new MapPoint(center.X-5,center.Z-5)),new FarmVertex(new MapPoint(center.X+5,center.Z-5)),
                new FarmVertex(new MapPoint(center.X+5,center.Z+5)),new FarmVertex(new MapPoint(center.X-5,center.Z+5))})};
            var street=map.Roads.Roads[1];
            Require(Clear(Square(At(190,200)))&&!Clear(Square(At(0,75)))&&
                !Clear(Square(street.At(street.Length*.5f).Point)),
                "Final parcel validation accepted a farm or road overlap, or rejected clear land.");
            double acreage=map.Farms.Farms[1].Acres;
            Require(session.PlaceTown(origin),"Manual founding could not use a curved street.");
            var town=map.Towns.Towns[1];
            Require(map.Roads.Roads.Count==1&&town.Homes.Count==3,"Founding did not reuse the existing street.");
            double clock=session.Clock.Seconds;
            for(int i=1;i<=12;i++)map.Towns.Advance(clock+i*5.05,_=>false);
            double savedAt=clock+12*5.05;
            map.Save(file);
            var restored=new TerrainMap();
            restored.Load(file);
            var replay=restored.Towns.Towns[1];
            for(int i=1;i<=12;i++)
            {
                double time=i*5.05;
                for(int step=2;step>=0;step--)map.Towns.Advance(savedAt+time-step*1.3,_=>false);
                restored.Towns.Advance(time,_=>false);
                Require(town.Homes.Count==replay.Homes.Count&&town.Roads.Count==replay.Roads.Count&&
                    town.LastDecision.action==replay.LastDecision.action&&town.LastDecision.reason==replay.LastDecision.reason,
                    "Different tick spacing or save restoration changed the city decisions.");
            }
            var existing=new Paths64{Polygon(field.rings[0].points)};
            var types=new System.Collections.Generic.HashSet<string>();
            int followingCurve=0;
            for(int i=0;i<town.Homes.Count;i++)
            {
                var home=town.Homes[i];
                var parcel=home.parcel;
                Require(parcel?.boundary is {Length:>0}&&map.Roads.Roads.ContainsKey(parcel.roadId)&&
                    JsonUtility.ToJson(parcel)==JsonUtility.ToJson(replay.Homes[i].parcel),
                    "A property lost its frontage, geometry or determinism after a reload.");
                var interior=new Paths64();
                foreach(var ring in parcel.boundary)interior.Add(Polygon(ring.points));
                Require(Math.Abs(Clipper.Area(interior))>10000&&
                    Math.Abs(Clipper.Area(Clipper.Intersect(interior,existing,FillRule.NonZero)))<=.5,
                    $"Parcel {i+1} ({parcel.template}, road {parcel.roadId}) has area {Clipper.Area(interior)} and overlap {Clipper.Area(Clipper.Intersect(interior,existing,FillRule.NonZero))} in squared centimeters.");
                existing.AddRange(interior);
                if(parcel.roadId==1&&parcel.boundary[0].points.Length>4)followingCurve++;
                types.Add(parcel.template);
            }
            Require(types.Count>=2&&followingCurve>0&&map.Farms.Farms[1].Acres==acreage,
                "City lot sizes or curved frontage did not vary, or automatic growth cut a farm.");
            int access=town.Homes[0].parcel.roadId;
            session.RemoveRoad(access);
            Require(map.Roads.Roads.ContainsKey(access),"The road tool removed a street used by existing parcels.");
        }
        finally {if(File.Exists(file))File.Delete(file);}
        Debug.Log("City parcels passed: manual founding, curved frontage, farm and city ownership, persisted access, and deterministic reviews after reload.");

        static Path64 Polygon(FarmVertex[] ring)
        {
            var path=new Path64();
            foreach(var vertex in ring)path.Add(new Point64(Math.Round(vertex.x*100),Math.Round(vertex.z*100)));
            return path;
        }
    }

    public static void VerifyDynamicBoundaries()
    {
        CheckStreet("straight");
        CheckStreet("curve");
        CheckStreet("block");
        CheckStreet("angled corner");
        CheckStreet("shoreline");

        static void CheckStreet(string layout)
        {
            var map=new TerrainMap(manualRoadsOnly:true);
            using var session=new TerrainSession(map);
            var origin=map.Jurisdictions.Find("kingsford").Label;
            MapPoint At(double x,double z)=>new(origin.X+x,origin.Z+z);
            map.BeginStroke();map.Dab(origin,600,1,1.5f,BrushMode.Flatten,160);map.EndStroke();
            void Street(MapPoint a,MapPoint b,MapPoint? bend=null)=>
                Require(session.BuildRoad(RoadRequest.Between(a,b,bend,type:RoadType.LocalStreet)),
                    $"Could not place the {layout} fixture.");
            Street(At(-155,0),At(155,0),layout=="curve"?At(0,-54):null);
            if(layout=="block")
            {
                Street(At(-155,74),At(155,74));
                Street(At(-115,0),At(-115,74));
                Street(At(115,0),At(115,74));
            }
            if(layout=="angled corner")Street(At(0,0),At(54,155));
            Require(session.PlaceTown(origin),$"Could not found the {layout} fixture.");
            var town=map.Towns.Towns[1];
            double clock=session.Clock.Seconds;
            bool Wet(MapPoint point)=>layout=="shoreline"&&point.Z>origin.Z+33.8;
            for(int i=1;i<=54;i++)map.Towns.Advance(clock+i*5.1,Wet);

            var roads=new Paths64();
            foreach(var street in map.Roads.Roads.Values)
            {
                var line=new Path64();
                foreach(var station in street.Stations)line.Add(Point(station.Point));
                roads.AddRange(Clipper.InflatePaths(new Paths64{line},street.Profile.HalfWidth*100,JoinType.Round,EndType.Butt));
            }
            var plots=new Paths64();
            int joined=0,curved=0,corners=0,backyards=0,trimmed=0;
            var lowerRow=new Paths64();
            var upperRow=new Paths64();
            foreach(var home in town.Homes)
            {
                var parcel=home.parcel;
                var shape=new Paths64();
                foreach(var ring in parcel.boundary)
                {
                    var polygon=new Path64();
                    foreach(var vertex in ring.points)polygon.Add(Point(vertex.Point));
                    shape.Add(polygon);
                }
                Require(Clipper.PointInPolygon(Point(home.Point),shape[0])==PointInPolygonResult.IsInside&&
                    Math.Abs(Clipper.Area(Clipper.Intersect(shape,plots,FillRule.NonZero)))<=.5&&
                    Math.Abs(Clipper.Area(Clipper.Intersect(shape,roads,FillRule.NonZero)))<=.5,
                    $"A {layout} lot crossed a road, a neighbor, or its house.");
                // A 5 cm buffer over 4 m of common fence covers 0.2 square meters.
                var edge=Clipper.InflatePaths(shape,5,JoinType.Miter,EndType.Polygon);
                if(Math.Abs(Clipper.Area(Clipper.Intersect(edge,plots,FillRule.NonZero)))>2000)joined++;
                if(layout=="curve")
                {
                    var path=map.Roads.Roads[parcel.roadId];
                    int nearStreet=0;
                    foreach(var vertex in parcel.boundary[0].points)
                        if(Math.Abs(path.SideAt(vertex.Point))<path.Profile.HalfWidth+1.3)nearStreet++;
                    if(nearStreet>=3)curved++;
                }
                if(layout=="block"&&home.z>origin.Z&&home.z<origin.Z+74&&parcel.roadId<=2)
                {
                    var opposite=parcel.roadId==1?upperRow:lowerRow;
                    if(Math.Abs(Clipper.Area(Clipper.Intersect(edge,opposite,FillRule.NonZero)))>2000)backyards++;
                    (parcel.roadId==1?lowerRow:upperRow).AddRange(shape);
                }
                if(layout=="shoreline"&&plots.Count>=3&&home.z>origin.Z)
                {
                    double furthest=0;
                    foreach(var point in parcel.boundary[0].points)
                    {
                        Require(!Wet(point.Point),"A new property extends into the wet area.");
                        furthest=Math.Max(furthest,point.z-origin.Z);
                    }
                    if(furthest>32.5)trimmed++;
                }
                foreach(var point in parcel.boundary[0].points)
                {
                    if(layout=="angled corner"&&parcel.roadId==1&&point.z>origin.Z+10&&
                        Math.Abs(map.Roads.Roads[2].SideAt(point.Point))<map.Roads.Roads[2].Profile.HalfWidth+1.1)
                    {corners++;break;}
                }
                plots.AddRange(shape);
            }
            Debug.Log($"Dynamic {layout}: {town.Homes.Count} homes, {joined} touched earlier lots, {curved} curved fronts, {corners} corners, {backyards} shared rear lines, {trimmed} shoreline lots.");
            Require(town.Homes.Count>=20&&joined>=town.Homes.Count*.75,$"Too many detached property lines on {layout}.");
            if(layout=="curve")Require(curved>5,"The parcels lost the bend in the street.");
            if(layout=="block")Require(backyards>4,"Opposing lots failed to share a back line.");
            if(layout=="shoreline")Require(trimmed>4,"New lots failed to follow the shoreline.");
            if(layout=="angled corner")Require(corners>0,"No parcel followed the intersecting road.");
        }

        static Point64 Point(MapPoint p)=>new(Math.Round(p.X*100),Math.Round(p.Z*100));
    }

    [MenuItem("Project County/Verify Detached Homes")]
    public static void VerifyHousing()=>HousingCheck.Verify();

    static void VerifyPhaseLotSizes()
    {
        var core=Sample(0);var middle=Sample(1500);var fringe=Sample(2830);
        Require(core.area>=200&&core.area<=800&&middle.area>core.area*1.4&&fringe.area>middle.area*2&&
            middle.width>core.width&&fringe.width>middle.width,
            $"Unexpected built area/frontage: core {core}, middle {middle}, fringe {fringe}.");
        Debug.Log($"Phase frontage passed: median built area / frontage in meters, core {core}, middle {middle}, fringe {fringe}.");

        static (double area,double width) Sample(double east)
        {
            var map=new TerrainMap(manualRoadsOnly:true);
            var city=map.Jurisdictions.Find("kingsford");
            var site=new MapPoint(city.Label.X+east,city.Label.Z);
            MapPoint At(double x,double z)=>new(site.X+x,site.Z+z);
            map.BeginStroke();map.Dab(site,950,1,1.5f,BrushMode.Flatten,160);map.EndStroke();
            using var session=new TerrainSession(map);
            Require(session.BuildRoad(RoadRequest.Between(At(0,-720),At(0,720),null,type:RoadType.LocalStreet)),
                "Could not build the manual phase test road.");
            if(east==2830)
                for(int z=-180;z<=180;z+=36)
                    Require(session.BuildRoad(RoadRequest.Between(At(0,z),At(38,z),null,type:RoadType.LocalStreet)),
                        "Could not place a junction to constrain the fringe frontage.");
            Require(session.PlaceTown(site),"Could not find three phase-appropriate properties on the test road.");
            var town=map.Towns.Towns[1];
            var first=town.Homes[0].parcel;
            if(east==2830)Require(first.roadId==1&&Math.Abs(first.accessZ-site.Z)>180&&Math.Abs(first.accessZ-site.Z)<=609.6,
                "The fringe search squeezed into a short gap or went beyond its maximum.");
            if(east==0)Require(Math.Abs(first.accessZ-site.Z)<7.62,"The minimum search distance excluded an ideal nearby driveway.");
            double clock=session.Clock.Seconds;
            for(int i=1;i<=12;i++)map.Towns.Advance(clock+i*5.1,_=>false);
            Require(town.Homes.Count>=10,"The median test needs ongoing household placements.");
            int detached=0;
            foreach(var home in town.Homes)
                if(home.parcel.ranchId!=0)
                {
                    detached++;
                    HousingCheck.VerifyReservation(home);
                }
            if(east==1500)Require(detached>0,"No catalogue house was selected on the suburban test street.");
            Debug.Log($"Phase {east} placed {detached} catalogue models among {town.Homes.Count} homes.");
            var areas=new System.Collections.Generic.List<double>();
            var widths=new System.Collections.Generic.List<double>();
            foreach(var home in town.Homes)
            {
                double area=0;
                foreach(var ring in home.parcel.boundary)
                    for(int i=0,j=ring.points.Length-1;i<ring.points.Length;j=i++)
                    {
                        var a=ring.points[j];var b=ring.points[i];
                        area+=(a.x-site.X)*(b.z-site.Z)-(a.z-site.Z)*(b.x-site.X);
                    }
                areas.Add(Math.Abs(area)*.5);widths.Add(home.parcel.frontage);
            }
            areas.Sort();widths.Sort();
            return (Math.Round(areas[areas.Count/2]),Math.Round(widths[widths.Count/2],1));
        }
    }

    [MenuItem("Project County/Verify Road Types")]
    public static void VerifyRoadTypes()
    {
        var map=new TerrainMap();
        using var host=new TerrainSession(map);
        var site=new MapPoint(TerrainMap.ShoreX(TerrainMap.Extent*.5)+17000,TerrainMap.Extent*.5+9500);
        MapPoint At(float x,float z)=>new(site.X+x,site.Z+z);
        map.BeginStroke();
        map.Dab(site,1500,1,1.5f,BrushMode.Flatten,80);
        map.EndStroke();
        float[] widths={115.37f,32,66,30,24,28,12,26,68};
        Require(RoadProfile.Count==widths.Length,"A road width is missing from the profile checks.");
        for(int i=0;i<RoadProfile.Count;i++)
        {
            var type=(RoadType)i;
            var profile=RoadProfile.For(type);
            Require(Math.Abs(profile.HalfWidth*2/.3048f-widths[i])<.02f,"Incorrect width for "+profile.Name);
            var request=RoadRequest.Between(At(-230,(i-3)*140),At(150,(i-3)*140),null,type:type);
            Require(host.BuildRoad(request),"Could not place "+profile.Name);
        }
        var highway=map.Roads.Roads[2];
        var branch=RoadRequest.Between(At(-35,-280),At(-35,-350),null,type:RoadType.Collector);
        Require(host.PreviewRoad(branch).CanBuild,"A collector could not join a regional highway.");
        branch=RoadRequest.Between(At(-35,-420),At(-35,-360),null,type:RoadType.Collector);
        Require(host.PreviewRoad(branch).CanBuild,"A collector could not make an at-grade junction with an Interstate.");
        var parallel=new RoadRequest{parallelTo=2,type=RoadType.LocalStreet};
        parallel.offset=RoadNetwork.ParallelMinimum(highway.Profile,RoadProfile.For(parallel.type));
        Require(host.PreviewRoad(parallel).CanBuild,"Mixed-width parallel clearance was rejected.");
        var shortLane=RoadRequest.Between(At(200,420),At(216,420),null,type:RoadType.NarrowLane);
        Require(host.PreviewRoad(shortLane).CanBuild,"A short narrow lane was rejected.");
        var curve=RoadRequest.Between(At(260,-70),At(385,-20),At(315,-70),type:RoadType.RuralGravel);
        Require(host.PreviewRoad(curve).CanBuild&&host.BuildRoad(curve),"A curved gravel road did not build.");

        string save=Path.Combine(Path.GetTempPath(),"County-road-types-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            map.Save(save);
            var copy=new TerrainMap();
            copy.Load(save);
            using var guest=new TerrainSession(copy);
            Require(copy.Roads.Roads[RoadProfile.Count+1].Road.type==RoadType.RuralGravel&&
                copy.Roads.Roads[8].Road.type==RoadType.PavedCounty&&
                copy.Roads.Roads[9].Road.type==RoadType.DividedHighway,"Road type was lost from the save.");
            host.Host(0);guest.Join("127.0.0.1",host.Port);
            var clock=Stopwatch.StartNew();
            while(!guest.Ready&&clock.ElapsedMilliseconds<6000){host.Pump();guest.Pump();Thread.Sleep(8);}
            Require(guest.Ready&&copy.Roads.Roads[3].Road.type==RoadType.Arterial&&
                copy.Roads.Roads[8].Road.type==RoadType.PavedCounty&&
                copy.Roads.Roads[9].Road.type==RoadType.DividedHighway,"Road type was lost from the host snapshot.");
            RoadNetwork.Path confirmed=null;
            Require(guest.BuildRoad(parallel,path=>confirmed=path),"Guest parallel placement was not sent.");
            clock.Restart();
            while(confirmed==null&&clock.ElapsedMilliseconds<6000){host.Pump();guest.Pump();Thread.Sleep(8);}
            Require(confirmed?.Road.type==RoadType.LocalStreet&&map.Roads.Roads[RoadProfile.Count+2].Road.type==RoadType.LocalStreet,
                "Road type was lost on guest placement.");
        }
        finally {if(File.Exists(save))File.Delete(save);}
        Debug.Log($"Road types passed: widths, all {RoadProfile.Count} profiles, mixed junctions, short lanes, curves, parallel placement, saves and multiplayer.");
    }

    public static void VerifyStructures()
    {
        var map=new TerrainMap(manualRoadsOnly:true);
        using var session=new TerrainSession(map);
        var center=map.Jurisdictions.Find("kingsford").Label;
        MapPoint At(float x,float z)=>new(center.X+x,center.Z+z);
        map.BeginStroke();map.Dab(center,1100,1,1.5f,BrushMode.Flatten,150);map.EndStroke();
        RoadRequest Segment(MapPoint a,MapPoint b,RoadStructure mode,MapPoint? bend=null)
        {
            var r=RoadRequest.Between(a,b,bend,type:RoadType.LocalStreet);
            r.structure=mode;
            return r;
        }
        RoadNetwork.Path Place(RoadRequest r)
        {
            var plan=session.PreviewRoad(r);
            Require(plan.CanBuild,"Structure preview failed: "+plan.Error);
            RoadNetwork.Path path=null;
            Require(session.BuildRoad(r,p=>path=p)&&path!=null,"Approved structure did not build.");
            return path;
        }
        var low=Place(Segment(At(0,-340),At(0,340),RoadStructure.Surface));
        var crossing=Segment(At(-230,-94),At(230,-94),RoadStructure.Bridge);
        crossing.lift=5;
        Require(!session.PreviewRoad(crossing).CanBuild,"Undersized clearance allowed.");
        crossing.lift=10;
        var bridge=Place(crossing);
        var tunnel=Place(Segment(At(-230,150),At(230,150),RoadStructure.Tunnel,At(0,90)));
        Require(bridge.GradePercent>5&&bridge.At(230).Height-low.At(246).Height>9,"Bridge height or grade missing.");
        Require(map.Height(At(80,124))-tunnel.Nearest(At(80,124)).Height>8,"Tunnel excavated the hill.");
        Require(Math.Abs(map.Height(At(76,-94))-150)<1,"Deck filled the ground below.");
        map.Roads.Snap(At(80,-94),out bool joined);
        Require(!joined,"Snapped to midspan.");
        var approach=Place(Segment(At(-350,-94),At(-230,-94),RoadStructure.Surface));
        Require(approach.Road.endRoadId==bridge.Road.id,"Bridge end did not join a surface road.");
        var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".json");
        try
        {
            map.Save(file);
            var copy=new TerrainMap(manualRoadsOnly:true);copy.Load(file);
            var restored=copy.Roads.Roads[tunnel.Road.id];
            Require(restored.Road.structure==RoadStructure.Tunnel&&Math.Abs(restored.At(220).Height-tunnel.At(220).Height)<.01f&&
                copy.Roads.Roads[bridge.Road.id].Road.structure==RoadStructure.Bridge,"Structures changed on reload.");
        }
        finally{if(File.Exists(file))File.Delete(file);}
        session.RemoveRoad(tunnel.Road.id);
        Require(!map.Roads.Roads.ContainsKey(tunnel.Road.id)&&Math.Abs(map.Height(At(0,120))-150)<1,"Removal damaged the lower road.");

        var lake=TerrainMap.LakeCenter;
        var bankA=new MapPoint(lake.X,lake.Z-1700);
        var bankB=new MapPoint(lake.X,lake.Z+1700);
        foreach(var end in new[]{bankA,bankB})
        {
            map.BeginStroke();map.Dab(end,350,1,1.5f,BrushMode.Flatten,90);map.EndStroke();
        }
        var wet=Segment(bankA,bankB,RoadStructure.Surface);
        Require(!session.PreviewRoad(wet).CanBuild,"Surface road crossed open water.");
        float before=map.Height(lake);
        wet.structure=RoadStructure.Auto;
        var over=Place(wet);
        Require(over.Road.structure==RoadStructure.Bridge&&Math.Abs(map.Height(lake)-before)<.01f,"Automatic crossing altered the lake bed.");
        Debug.Log("Road structures passed: real lake, dry approaches, clearance, curved tunnel, ground preservation, save and removal.");
    }

    [MenuItem("Project County/Verify Road Junctions")]
    public static void VerifyRoadJunctions()
    {
        var map=new TerrainMap();
        using var session=new TerrainSession(map);
        var start=new MapPoint(TerrainMap.ShoreX(TerrainMap.Extent*.5)+17000,TerrainMap.Extent*.5+9500);
        MapPoint At(float x,float z)=>new(start.X+x,start.Z+z);
        map.BeginStroke();map.Dab(start,1500,1,1.5f,BrushMode.Flatten,90);map.EndStroke();
        Build(At(0,-270),At(0,270));
        Build(At(0,0),At(200,0));
        Build(At(-180,0),At(1,1));
        Build(At(-140,145),At(0,145),RoadType.Collector);
        Build(At(150,-130),At(-150,-130),RoadType.LocalStreet);
        Build(At(310,-100),At(310,140));
        var continuation=Build(At(310,140),At(368,255));
        Require(continuation.Road.cubic&&Vector2.Dot(map.Roads.Roads[6].Stations[^1].Direction,
            continuation.Stations[0].Direction)>.9999f,"A same-road bend did not match its incoming tangent.");
        Build(At(500,-230),At(780,-230),RoadType.LocalStreet);
        var loop=Build(At(780,-230),At(500,-230),RoadType.LocalStreet);
        Require(loop.Road.loop&&loop.Length>400&&
            Vector2.Dot(loop.Stations[0].Direction,map.Roads.Roads[8].Stations[^1].Direction)>.9999f,
            "A same-road loop did not close smoothly.");
        session.RemoveRoad(3);
        Build(At(-180,0),At(0,0));
        Build(At(155,100),At(0,0),RoadType.Collector);
        Debug.Log("Road junctions passed: fourth and fifth arms, later branches, automatic crossings, tangent continuation, loop closure and removal.");

        RoadNetwork.Path Build(MapPoint a,MapPoint b,RoadType type=RoadType.Arterial)
        {
            var request=RoadRequest.Between(a,b,null,type:type);
            var preview=session.PreviewRoad(request);
            Require(preview.CanBuild,"A junction fixture was blocked: "+preview.Error+" "+(a.X-start.X)+","+ (a.Z-start.Z));
            RoadNetwork.Path built=null;
            Require(session.BuildRoad(request,path=>built=path),"Approved junction failed to place.");
            return built;
        }
    }

    [MenuItem("Project County/Verify Whole Map Camera")]
    public static void VerifyMapCamera()
    {
        float extent=(float)TerrainMap.Extent;
        var pivot=new GameObject("Map framing test",typeof(Camera));
        try
        {
            var camera=pivot.GetComponent<Camera>();
            camera.fieldOfView=49;
            camera.nearClipPlane=.25f;
            foreach(float size in new[]{extent,(float)new WorldRecipe().ExtentMetres})
            foreach(float aspect in new[]{.56f,1,1.78f,2.4f})
            {
                var origin=new MapPoint(size*.5,size*.5);
                camera.aspect=aspect;
                float range=TerrainWorkshop.RegionDistance(camera.fieldOfView,aspect,0,size);
                camera.transform.SetPositionAndRotation(new Vector3(0,range,0),Quaternion.Euler(90,0,0));
                camera.farClipPlane=TerrainWorkshop.MapFarClip(origin,camera.transform.position,camera.transform.forward,size);
                foreach(float x in new[]{0f,size})
                foreach(float z in new[]{0f,size})
                foreach(float y in new[]{TerrainMap.MinHeight,TerrainMap.MaxHeight})
                {
                    var visible=camera.WorldToViewportPoint(new MapPoint(x,z).RelativeTo(origin,y));
                    Require(visible.x>=.045f&&visible.x<=.955f&&visible.y>=.045f&&visible.y<=.955f&&
                        visible.z>camera.nearClipPlane&&visible.z<camera.farClipPlane,
                        "The fully zoomed-out view cuts off a map corner.");
                }
            }
            var shore=TerrainMap.Start;
            camera.aspect=1.78f;
            camera.transform.SetPositionAndRotation(new Vector3(-1200,510,0),Quaternion.Euler(18,90,0));
            camera.farClipPlane=TerrainWorkshop.MapFarClip(shore,camera.transform.position,camera.transform.forward);
            Vector3 farLand=new MapPoint(extent-120,shore.Z).RelativeTo(shore,180);
            var distant=camera.WorldToViewportPoint(farLand);
            Require(distant.x>0&&distant.x<1&&distant.y>0&&distant.y<1&&
                distant.z>90000&&distant.z<camera.farClipPlane,
                "A close, shallow camera still cuts off visible distant terrain.");
        }
        finally {UnityEngine.Object.DestroyImmediate(pivot);}
        Debug.Log("Map camera passed: both sizes, all four corners at four aspect ratios, plus distant terrain from a local shallow angle.");
    }

    [MenuItem("Project County/Verify County and City Boundaries")]
    public static void VerifyJurisdictions()
    {
        var demo=JurisdictionMap.CedarCoast();
        var north=new MapPoint(719650,804090);
        var south=new MapPoint(719650,803440);
        var city=demo.CityAt(north);
        Require(new TerrainMap().Jurisdictions==demo,"The workshop did not load the expanded boundaries.");
        int countyCount=0,cityCount=0;
        double landArea=0,smallest=double.MaxValue,largest=0;
        foreach(var area in demo.Areas)
        {
            var related=demo.RelatedAreas(area);
            if(area.IsCity)
            {
                cityCount++;
                var county=demo.CountyAt(area.Label);
                Require(county!=null&&demo.CityAt(area.Label)==area&&TerrainMap.BaseHeight(area.Label.X,area.Label.Z)>0,
                    "A demo city is offshore, overlaps another city, or lies outside its county.");
                Require(related.Count==(area.Id=="rosewood"?2:1),"Unexpected demo city jurisdiction for "+area.Name);
                continue;
            }
            countyCount++;
            landArea+=area.SquareMiles;
            smallest=Math.Min(smallest,area.SquareMiles);
            largest=Math.Max(largest,area.SquareMiles);
            Require(related.Count is 3 or 4,"Expected three or four cities in "+area.Name);
        }
        Require(countyCount==10&&cityCount==35&&Math.Abs(landArea-1000000)<.01&&largest>smallest*2,
            "The boundary demo needs ten counties covering the map, 35 cities, and a mix of county sizes.");
        Require(city!=null&&city==demo.CityAt(south)&&demo.RelatedAreas(city).Count==2,
            "The two counties do not share one city record.");
        Require(demo.CountyAt(north).Id=="cedar"&&demo.CountyAt(south).Id=="mill",
            "The city footprint overrides a county membership lookup.");
        bool shared=false;
        foreach(int cedarBorder in demo.Find("cedar").Ring)
        foreach(int millBorder in demo.Find("mill").Ring)
            shared|=cedarBorder==-millBorder;
        Require(shared,
            "Two counties do not use opposing sides of a shared boundary.");
        Require(demo.CountyAt(new MapPoint(719575,803802)).Id=="cedar",
            "County membership on the common line is unstable.");
        var closest=JurisdictionOverlay.Appearance(true,false,5000,1);
        var regional=JurisdictionOverlay.Appearance(true,false,94000,1);
        var regionalCounty=JurisdictionOverlay.Appearance(false,false,94000,1);
        var distantCounty=JurisdictionOverlay.Appearance(false,false,750000,1);
        var pinnedClose=JurisdictionOverlay.Appearance(false,true,5000,1);
        var pinnedFar=JurisdictionOverlay.Appearance(false,true,1850000,1);
        Require(closest.Opacity>regional.Opacity&&regional.Opacity>0&&regional.Pixels<closest.Pixels&&
            regionalCounty.Pixels>regional.Pixels&&JurisdictionOverlay.Appearance(false,false,5000,1).Opacity==0&&
            JurisdictionOverlay.Appearance(true,false,750000,1).Opacity==0&&
            distantCounty.Opacity>0&&distantCounty.Opacity<regionalCounty.Opacity&&distantCounty.Pixels<regionalCounty.Pixels&&
            JurisdictionOverlay.Appearance(false,false,1850000,1).Opacity==0&&
            pinnedFar.Pixels==pinnedClose.Pixels&&pinnedFar.Opacity==pinnedClose.Opacity,
            "Boundary scale or the pinned style changed incorrectly.");

        var hostMap=new TerrainMap(demo);
        VerifyAreaHover(hostMap,north,south);
        using var host=new TerrainSession(hostMap);
        string file=Path.Combine(Path.GetTempPath(),"County-jurisdictions-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            hostMap.Save(file);
            var guestMap=new TerrainMap();
            guestMap.Load(file);
            Require(guestMap.Jurisdictions.ToJson()==demo.ToJson(),"Jurisdiction geometry changed after saving.");
            File.WriteAllText(file,"{\"version\":1,\"generator\":1,\"samples\":[]}");
            guestMap.Load(file);
            Require(guestMap.Jurisdictions.ToJson()==demo.ToJson(),"Legacy saves did not load the expanded boundaries.");
            var previous=Resources.Load<TextAsset>("CedarCoastBoundaries").text;
            File.WriteAllText(file,"{\"version\":2,\"generator\":1,\"samples\":[],\"jurisdictions\":"+previous+"}");
            guestMap.Load(file);
            Require(guestMap.Jurisdictions==demo,"An existing two-county save was not upgraded.");
            using var guest=new TerrainSession(guestMap);
            host.Host(0);guest.Join("127.0.0.1",host.Port);
            var watch=Stopwatch.StartNew();
            while(!guest.Ready&&watch.ElapsedMilliseconds<6000)
            {host.Pump();guest.Pump();Thread.Sleep(8);}
            Require(guest.Ready&&guestMap.Jurisdictions.ToJson()==demo.ToJson(),
                "A joining client did not get the host's map boundaries.");
            hostMap.BeginStroke();
            hostMap.Dab(north,100,1,.1f,BrushMode.Raise,0);
            hostMap.EndStroke();
            Require(hostMap.Jurisdictions.CityAt(north)==city&&hostMap.Jurisdictions.CountyAt(north).Id=="cedar",
                "A terrain edit moved a jurisdiction line.");
        }
        finally {if(File.Exists(file))File.Delete(file);}
        Debug.Log("Jurisdictions passed: 10 counties, 35 cities, shared Rosewood, zoom fades, pinned selection, terrain stability, saves, and host snapshots.");
    }

    static void VerifyAreaHover(TerrainMap map,MapPoint north,MapPoint south)
    {
        var root=new GameObject("Area hover test",typeof(Camera));
        try
        {
            var camera=root.GetComponent<Camera>();
            var origin=TerrainMap.Start;
            camera.transform.SetPositionAndRotation(new Vector3(0,3800,0),Quaternion.Euler(90,0,0));
            camera.aspect=1.78f;
            camera.fieldOfView=49;
            Check(north,"cedar","rosewood");
            Check(south,"mill","rosewood");
            Check(new MapPoint(721400,803400),"mill",null);
            Require(!TerrainWorkshop.TryHoverPoint(map,origin,new Ray(new Vector3(0,5000,0),Vector3.up),100000,out _),
                "Pointing at the sky selected an area.");
            Require(!TerrainWorkshop.TryHoverPoint(map,origin,
                new Ray(new MapPoint(-500,0).RelativeTo(origin,5000),Vector3.down),100000,out _),
                "Pointing beyond the map selected the nearest county.");
            var ocean=new MapPoint(600000,804000);
            var oceanRay=new Ray(ocean.RelativeTo(origin,2500)-new Vector3(3000,0,0),new Vector3(3000,-2500,0));
            Require(TerrainWorkshop.TryHoverPoint(map,origin,oceanRay,100000,out var surface)&&Math.Abs(surface.X-ocean.X)<2,
                "Hover over the ocean picked below the sea surface.");

            void Check(MapPoint point,string county,string city)
            {
                Vector3 view=camera.WorldToViewportPoint(point.RelativeTo(origin,map.Height(point)));
                Require(view.x>=0&&view.x<=1&&view.y>=0&&view.y<=1&&
                    TerrainWorkshop.TryHoverPoint(map,origin,camera.ViewportPointToRay(view),100000,out var hit)&&
                    map.Jurisdictions.CountyAt(hit)?.Id==county&&map.Jurisdictions.CityAt(hit)?.Id==city,
                    "The hover HUD could not locate the point under the mouse ray.");
            }
        }
        finally {UnityEngine.Object.DestroyImmediate(root);}
        Debug.Log("Hover HUD passed: fixed camera and changing mouse rays, shared city, unincorporated land, ocean, sky and map edge.");
    }

    [MenuItem("Project County/Verify Terrain Data")]
    public static void Verify()
    {
        Require(TerrainMap.Extent==1000*1609.344,"Incorrect region extent.");
        for(int row=0;row<=256;row++)
        for(int column=0;column<=256;column++)
            Require(float.IsFinite(TerrainMap.BaseHeight(column*TerrainMap.Extent/256,row*TerrainMap.Extent/256)),
                "A region-scale terrain sample had an invalid elevation.");
        var terrain=new TerrainMap();
        int x=(int)(TerrainMap.Start.X/TerrainMap.Spacing/TerrainMap.TileResolution)*TerrainMap.TileResolution;
        int z=(int)(TerrainMap.Start.Z/TerrainMap.Spacing);
        var seam=new MapPoint(x*TerrainMap.Spacing,z*TerrainMap.Spacing);
        float left=terrain.Sample(x-1,z), border=terrain.Sample(x,z), right=terrain.Sample(x+1,z);
        int events=0;
        terrain.Changed+=area=>{
            Require(area.Overlaps(x-32,z-1,32)&&area.Overlaps(x,z-1,32),"Edit did not invalidate both neighbors.");
            events++;
        };
        terrain.BeginStroke();
        terrain.Dab(seam,180,.85f,.55f,BrushMode.Raise,0);
        terrain.Dab(seam,180,.85f,.20f,BrushMode.Raise,0);
        terrain.EndStroke();
        float raised=terrain.Sample(x,z);
        Require(terrain.Sample(x-1,z)>left&&raised>border&&terrain.Sample(x+1,z)>right,
            "The brush failed to raise all sides of a tile boundary.");
        Require(terrain.Undo()&&terrain.Sample(x-1,z)==left&&terrain.Sample(x,z)==border&&terrain.Sample(x+1,z)==right,
            "Undo did not restore the original ground.");
        Require(terrain.Redo()&&terrain.Sample(x,z)==raised,"Redo did not restore a cross-tile stroke.");
        terrain.BeginStroke();terrain.Dab(seam,180,1,.4f,BrushMode.Lower,0);terrain.EndStroke();
        Require(terrain.Sample(x,z)<raised,"Lower brush failed.");
        terrain.BeginStroke();terrain.Dab(seam,180,1,1,BrushMode.Flatten,150);terrain.EndStroke();
        Require(Mathf.Abs(terrain.Sample(x,z)-150)<1,"Flatten brush failed to approach its target height.");
        terrain.BeginStroke();terrain.Dab(seam,180,1,.8f,BrushMode.Smooth,0);terrain.EndStroke();
        Require(events>=7,"Terrain changes were not published.");
        string save=Path.Combine(Path.GetTempPath(),"County-terrain-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            terrain.Save(save);
            terrain.Save(save);
            var reopened=new TerrainMap();
            reopened.Load(save);
            Require(reopened.EditCount==terrain.EditCount&&
                Mathf.Abs(reopened.Sample(x-1,z)-terrain.Sample(x-1,z))<.001f&&
                Mathf.Abs(reopened.Sample(x,z)-terrain.Sample(x,z))<.001f&&
                Mathf.Abs(reopened.Sample(x+1,z)-terrain.Sample(x+1,z))<.001f,
                "Save/load did not preserve elevations across the tile boundary.");
            var shift=new MapPoint(seam.X-7,seam.Z+10);
            Require(seam.RelativeTo(shift)==new Vector3(7,0,-10),"Rebasing changed world coordinates.");
        }
        finally { if(File.Exists(save))File.Delete(save); }
        Debug.Log("Terrain foundation passed: extent, finite elevations, seam edits, brush modes, undo/redo, save/load, and coordinate rebasing.");
    }

    static void Require(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException(message);
    }

    [MenuItem("Project County/Verify Interstate Roads")]
    public static void VerifyRoads()
    {
        var map=new TerrainMap();
        var first=new MapPoint(TerrainMap.ShoreX(TerrainMap.Extent*.5)+17000,TerrainMap.Extent*.5+9500);
        MapPoint At(double x,double z)=>new(first.X+x,first.Z+z);
        map.BeginStroke();
        map.Dab(At(335,0),890,1,1.5f,BrushMode.Flatten,80);
        map.EndStroke();
        using var host=new TerrainSession(map);
        var straight=RoadRequest.Between(At(0,0),At(260,0),null);
        Require(host.BuildRoad(straight),"A valid straight segment did not build.");
        var curve=RoadRequest.Between(At(266,6),At(650,125),At(459,0));
        var curvePreview=host.PreviewRoad(curve);
        Require(curvePreview.CanBuild,"The gentle extension was rejected: "+curvePreview.Error);
        Require(host.BuildRoad(curve),"A valid curved segment did not build.");
        var a=map.Roads.Roads[1];
        var b=map.Roads.Roads[2];
        Require(a.Road.End.X==b.Road.Start.X&&a.Road.End.Z==b.Road.Start.Z&&a.Road.y1==b.Road.y0,
            "A connected curve did not share the endpoint and elevation.");
        Require(Vector2.Dot(a.Stations[^1].Direction,b.Stations[0].Direction)>.999f,
            "A connected curve changed direction at the seam.");
        var parallel=new RoadRequest{parallelTo=2,offset=68};
        var parallelPreview=host.PreviewRoad(parallel);
        Require(parallelPreview.CanBuild,"The curved offset was rejected: "+parallelPreview.Error);
        Require(host.BuildRoad(parallel),"A curved parallel segment did not build.");
        var offsetPath=map.Roads.Roads[3];
        var mid=offsetPath.At(offsetPath.Length*.5f).Point;
        double nearest=double.MaxValue;
        foreach(var station in b.Stations)
        {
            double dx=station.Point.X-mid.X,dz=station.Point.Z-mid.Z;
            nearest=Math.Min(nearest,Math.Sqrt(dx*dx+dz*dz));
        }
        Require(Math.Abs(nearest-68)<.2,"Parallel spacing changed through the curve.");
        var sourceStation=b.Stations[b.Stations.Length/2];
        var overOtherRoad=sourceStation.Offset(70);
        Require(Mathf.Abs(b.SideAt(overOtherRoad)-70)<.5f,"Parallel side selection followed a different nearby road.");
        var crossing=host.PreviewRoad(RoadRequest.Between(At(130,-155),At(130,140),null));
        Require(crossing.CanBuild,"An at-grade Interstate crossing was blocked: "+crossing.Error);
        Require(!map.Roads.Plan(map,RoadRequest.Between(At(-200,-145),At(200,-145),null),_=>true).CanBuild,
            "The first road tool accepted an unsupported water crossing.");

        var branch=RoadRequest.Between(At(130,8),At(130,-190),null);
        Require(host.BuildRoad(branch),"A branch to the interior of the main road did not build.");
        RoadRecord junction=map.Roads.Roads[4].Road;
        Require(junction.startRoadId==1&&Math.Abs(junction.Start.Z-first.Z)<.01&&
            Math.Abs(junction.y0-a.Road.y0)<.01,"The branch did not share the through road's centerline elevation.");

        int sampleX=(int)Math.Round(At(61,0).X/TerrainMap.Spacing);
        int sampleZ=(int)Math.Round(first.Z/TerrainMap.Spacing);
        float graded=map.Sample(sampleX,sampleZ);
        string save=Path.Combine(Path.GetTempPath(),"County-roads-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            map.Save(save);
            var reopened=new TerrainMap();
            reopened.Load(save);
            Require(reopened.Roads.Roads.Count==4&&reopened.Roads.Roads[3].Road.lateralOffset==68&&
                reopened.Roads.Roads[4].Road.startRoadId==1,
                "The road layout or parallel spacing did not survive save and load.");
            Require(Mathf.Abs(reopened.Sample(sampleX,sampleZ)-graded)<.001f,"Road grading changed after loading.");
            using var reopenedSession=new TerrainSession(reopened);
            reopenedSession.RemoveRoad(1);
            Require(Mathf.Abs(reopened.Sample(sampleX,sampleZ)-graded)>.12f,
                "Removing pavement did not release its underlying grading.");
            reopenedSession.RemoveRoad(2);
            Require(reopened.Roads.Roads.ContainsKey(3),"Removing the source road also removed its parallel road.");
        }
        finally {if(File.Exists(save))File.Delete(save);}

        var guestMap=new TerrainMap();
        using var guest=new TerrainSession(guestMap);
        host.Host(0);guest.Join("127.0.0.1",host.Port);
        Wait(()=>guest.Ready&&guestMap.Roads.Roads.Count==4,"Joining did not receive the existing road network.");
        RoadNetwork.Path confirmed=null;
        Require(guest.BuildRoad(new RoadRequest{parallelTo=2,offset=-68},path=>confirmed=path),
            "The guest did not send a road request.");
        Wait(()=>confirmed!=null,"The guest did not receive the authoritative road endpoint.");
        Require(confirmed.Road.id==5&&Math.Abs(confirmed.Road.lateralOffset+68)<.01f,"Parallel placement on the other side was incorrect.");
        bool failedConfirmed=false;
        Require(guest.BuildRoad(branch,path=>failedConfirmed=path==null),"The rejected road request was not sent.");
        Wait(()=>failedConfirmed,"A rejected placement did not complete the guest's request.");
        Require(guest.BuildRoad(RoadRequest.Between(junction.End,At(260,-190),null,junction.id)),
            "The guest did not request a continuation.");
        Wait(()=>guestMap.Roads.Roads.ContainsKey(6),"The chained branch did not replicate.");
        Require(guestMap.Roads.Roads[6].Road.startRoadId==junction.id,"Chaining lost the confirmed endpoint.");
        guest.RemoveRoad(5);
        Wait(()=>!map.Roads.Roads.ContainsKey(5)&&!guestMap.Roads.Roads.ContainsKey(5),"The guest's road removal did not replicate.");

        var steepMap=new TerrainMap();
        steepMap.BeginStroke();
        steepMap.Dab(At(-250,0),1000,1,1.5f,BrushMode.Flatten,80);
        steepMap.Dab(At(-350,0),105,1,1.5f,BrushMode.Flatten,235);
        steepMap.Dab(At(-65,0),100,1,1.5f,BrushMode.Flatten,175);
        steepMap.EndStroke();
        using var steepSession=new TerrainSession(steepMap);
        var cut=steepSession.PreviewRoad(RoadRequest.Between(At(-600,0),At(-65,0),null));
        Require(cut.CanBuild&&cut.Path.GradePercent>8&&cut.Warning!=null,"A steep road or deep cut was blocked.");
        var hill=steepSession.PreviewRoad(RoadRequest.Between(At(-520,-150),At(-50,-150),At(-620,-12)));
        Require(hill.CanBuild&&hill.Path.CurveAngle>90&&hill.Warning!=null,"A sharp but drawable turn was blocked.");
        int cutX=(int)Math.Round(At(-350,0).X/TerrainMap.Spacing);
        float uncut=steepMap.Sample(cutX,sampleZ);
        Require(steepSession.BuildRoad(RoadRequest.Between(At(-600,0),At(-65,0),null)),"The deep cut did not build.");
        Require(uncut-steepMap.Sample(cutX,sampleZ)>45,"The grade did not cut into the hill.");
        Debug.Log("Interstate roads passed: junctions, chained placement, steep grades, rock cuts, sharp turns, parallel spacing and side selection, saves and multiplayer.");

        void Wait(Func<bool> condition,string error)
        {
            var clock=Stopwatch.StartNew();
            while(!condition()&&clock.ElapsedMilliseconds<6000)
            {host.Pump();guest.Pump();Thread.Sleep(8);}
            Require(condition(),error);
        }
    }

    [MenuItem("Project County/Verify Multiplayer")]
    public static void VerifyMultiplayer()
    {
        var authoritative=new TerrainMap();
        var first=new TerrainMap();
        var second=new TerrainMap();
        using var server=new TerrainSession(authoritative);
        using var a=new TerrainSession(first);
        using var b=new TerrainSession(second);
        MapPoint point=TerrainMap.Start;
        float original=authoritative.Height(point);
        server.Host(0);
        Require(server.Port>0,"Could not start a local multiplayer listener.");
        authoritative.BeginStroke();
        authoritative.Dab(point,100,.7f,.12f,BrushMode.Raise,0);
        authoritative.EndStroke();
        float raised=authoritative.Height(point);
        a.Join("127.0.0.1",server.Port);
        Wait(()=>a.Ready&&Matches(first,raised),"First client did not receive existing terrain.");
        b.Join("127.0.0.1",server.Port);
        Wait(()=>b.Ready&&Matches(second,raised)&&server.Players==3,"Second client did not receive existing terrain.");
        foreach(int speed in new[]{3,5,10,1})
        {
            server.SetSimulationSpeed(speed);
            Wait(()=>a.SimulationSpeed==speed&&b.SimulationSpeed==speed,"Host simulation speed did not reach both guests.");
        }
        a.SetSimulationSpeed(10);
        Require(a.SimulationSpeed==1&&server.SimulationSpeed==1,"A guest changed the host's simulation speed.");
        server.SetSimulationSpeed(0);
        double pausedAt=server.Clock.Seconds;
        Wait(()=>a.SimulationSpeed==0&&b.SimulationSpeed==0,"Pause did not reach both guests.");
        b.Stop();
        Require(b.SimulationSpeed==1,"Disconnect kept the host's pause instead of restoring local speed.");
        Wait(()=>server.Players==2,"Host did not remove the disconnected player.");
        b.Join("127.0.0.1",server.Port);
        Wait(()=>b.Ready&&b.SimulationSpeed==0,"A rejoining guest did not receive the host's pause.");
        a.SetSimulationSpeed(3);
        Require(a.SimulationSpeed==0&&server.Clock.Seconds==pausedAt,"The host's pause did not hold.");
        server.SetSimulationSpeed(1);
        Wait(()=>a.SimulationSpeed==1&&b.SimulationSpeed==1&&server.Clock.Seconds>pausedAt,"Resume did not reach both guests.");
        var dab=new TerrainSession.Dab{x=point.X,z=point.Z,radius=280,strength=.75f,seconds=.12f,mode=BrushMode.Lower};
        a.Sculpt(dab);
        Wait(()=>authoritative.Height(point)<raised&&Matches(first,authoritative.Height(point))&&Matches(second,authoritative.Height(point)),
            "Client edit did not replicate before the stroke ended.");
        float beforeSecondDab=authoritative.Height(point);
        a.Sculpt(dab);
        Wait(()=>authoritative.Height(point)<beforeSecondDab&&Matches(first,authoritative.Height(point))&&Matches(second,authoritative.Height(point)),
            "Continuing the brush stroke did not replicate.");
        var sourceDebug=a.GetDebugSnapshot();
        var hostDebug=server.GetDebugSnapshot();
        var observerDebug=b.GetDebugSnapshot();
        long sharedEdit=sourceDebug.lastSentTerrainEditId;
        Require(sharedEdit>0&&sourceDebug.lastAppliedTerrainEditId==sharedEdit&&hostDebug.lastAppliedTerrainEditId==sharedEdit&&
            hostDebug.lastSentTerrainEditId==sharedEdit&&observerDebug.lastAppliedTerrainEditId==sharedEdit,
            "The guest, host and observer did not agree on the terrain edit ID.");
        Require(Array.Exists(hostDebug.actions,row=>row.terrainEditId==sharedEdit&&row.stage=="host-applied"&&row.hasPosition),
            "The report lost the host terrain application event.");
        Wait(()=>Array.Exists(a.GetDebugSnapshot().connections,row=>row.roundTripMilliseconds>=0),"Debug round trip was not measured.");
        a.FinishSculpt();
        server.CloseStroke();
        Require(authoritative.Undo(),"Host undo failed.");
        Wait(()=>Matches(first,raised)&&Matches(second,raised),"Host undo did not replicate.");
        Require(authoritative.Undo(),"Host could not undo its own terrain edit.");
        Wait(()=>Matches(first,original)&&Matches(second,original),"Host terrain edit undo did not replicate.");
        b.Stop();
        Wait(()=>server.Players==2,"Host did not remove the disconnected player.");
        Debug.Log("Multiplayer passed: host and two clients, initial state, guest edits, shared diagnostic IDs, round-trip timing, host undo, and disconnect.");

        bool Matches(TerrainMap terrain,float height)=>Mathf.Abs(terrain.Height(point)-height)<.001f;
        void Wait(Func<bool> condition,string error)
        {
            var time=Stopwatch.StartNew();
            while(!condition()&&time.ElapsedMilliseconds<6000)
            {server.Pump();a.Pump();b.Pump();Thread.Sleep(10);}
            Require(condition(),error+" "+server.Status+" / "+a.Status+" / "+b.Status);
        }
    }

    [MenuItem("Project County/Verify Water")]
    public static void VerifyWater()
    {
        const int row=15;
        var solver=new WaterFlow();
        var ocean=new WaterFlow.TileKey(10,10);
        var basin=new WaterFlow.TileKey(11,10);
        var oceanBed=new float[WaterFlow.Count];
        var oceanSource=new byte[WaterFlow.Count];
        var bed=new float[WaterFlow.Count];
        var source=new byte[WaterFlow.Count];
        Array.Fill(oceanBed,-4);Array.Fill(oceanSource,(byte)2);Array.Fill(bed,8);
        for(int z=12;z<19;z++)for(int x=1;x<9;x++)bed[z*WaterFlow.Side+x]=-2;
        solver.SetTerrain(ocean,oceanBed,oceanSource);
        solver.SetTerrain(basin,(float[])bed.Clone(),source);
        solver.Tick();
        Require(solver.DepthAt(basin,4,row)==0,"A sealed crater filled without a connection.");
        long idle=solver.Steps;
        solver.Tick();
        Require(solver.Steps==idle,"Stable water kept ticking.");
        bed[row*WaterFlow.Side]=-2;
        var clock=Stopwatch.StartNew();
        solver.SetTerrain(basin,bed,source);
        solver.Tick();
        Require(solver.DepthAt(basin,0,row)>solver.DepthAt(basin,4,row)&&solver.DepthAt(basin,8,row)<.30f,
            "The breached basin did not fill progressively from its entrance.");
        for(int i=0;i<4000&&solver.ActiveCount>0;i++)solver.Tick();
        Require(solver.DepthAt(basin,4,row)>1.8f&&solver.ActiveCount==0,"The connected basin did not fill and settle.");
        Debug.Log("Water flow passed: sealed basin, ocean breach, cross-tile flow, idle sleep. Solver work for the entire fixture: "+clock.ElapsedMilliseconds+" ms.");

        solver.Clear();
        var end=new WaterFlow.TileKey(12,10);
        var channel=new float[WaterFlow.Count];
        var rim=new float[WaterFlow.Count];
        Array.Fill(channel,8);
        Array.Fill(rim,float.NegativeInfinity);
        for(int x=0;x<WaterFlow.Side;x++)channel[row*WaterFlow.Side+x]=-2;
        rim[row*WaterFlow.Side+6]=2;
        solver.SetTerrain(ocean,oceanBed,oceanSource);
        solver.SetTerrain(basin,channel,source,null,(float[])rim.Clone());
        solver.SetTerrain(end,(float[])channel.Clone(),source);
        for(int i=0;i<90;i++)solver.Tick();
        Require(solver.DepthAt(basin,4,row)>1.8f&&solver.DepthAt(end,14,row)==0,
            "Below-sea cells flooded through an above-sea ridge.");
        rim[row*WaterFlow.Side+6]=-2;
        solver.SetTerrain(basin,channel,source,null,rim);
        int crossTile=0;
        while(solver.DepthAt(end,14,row)<.12f&&crossTile<250){solver.Tick();crossTile++;}
        Require(solver.DepthAt(end,14,row)>=.12f,"The coastal front did not reach the far side of the cross-tile channel.");
        Debug.Log($"Coastal speed passed: front crossed two tiles in {crossTile*WaterFlow.TickSeconds:F2} simulated s, after remaining dry behind the closed ridge.");
        VerifyOceanSurge();
        VerifyWideSurge();
        VerifyDeepCoast();

        solver.Clear();
        Array.Fill(bed,8);
        for(int z=11;z<21;z++)for(int x=11;x<21;x++)bed[z*WaterFlow.Side+x]=-1;
        solver.SetTerrain(basin,bed,source);
        solver.Pour(basin,15,15,10);
        for(int i=0;i<4000&&solver.ActiveCount>0;i++)solver.Tick();
        float retained=0;
        for(int z=0;z<WaterFlow.Side;z++)for(int x=0;x<WaterFlow.Side;x++)retained+=solver.DepthAt(basin,x,z);
        Require(Mathf.Abs(retained-10)<.001f&&solver.DepthAt(basin,16,15)>0&&solver.ActiveCount==0,
            "A finite inland pour did not conserve volume and settle.");

        solver.Clear();
        var lakeBed=new float[WaterFlow.Count];
        var lakeDepth=new float[WaterFlow.Count];
        Array.Fill(lakeBed,140);
        int center=row*WaterFlow.Side+15;
        lakeBed[center]=lakeBed[center+1]=110;
        lakeDepth[center]=lakeDepth[center+1]=12;
        solver.SetTerrain(basin,lakeBed,source,lakeDepth);
        var partial=(float[])lakeBed.Clone();
        partial[center]=117;
        solver.SetTerrain(basin,partial,source);
        Require(solver.DepthAt(basin,15,row)==5&&solver.DepthAt(basin,16,row)==12,
            "Raising a high-altitude lake bed changed the local waterline or removed neighboring water.");
        var filled=(float[])partial.Clone();
        filled[center]=123;
        solver.SetTerrain(basin,filled,source);
        solver.Tick();
        Require(solver.DepthAt(basin,15,row)==0&&solver.DepthAt(basin,16,row)==12,
            "Land above the previous waterline held water or displaced it into a neighboring cell.");
        var raisedOcean=(float[])oceanBed.Clone();
        raisedOcean[center]=2;
        solver.SetTerrain(ocean,oceanBed,oceanSource);
        solver.SetTerrain(ocean,raisedOcean,oceanSource);
        solver.Tick();
        Require(solver.DepthAt(ocean,15,row)==0&&Mathf.Abs(solver.DepthAt(ocean,16,row)-4.22f)<.001f,
            "An ocean cell followed raised land or changed the sea level beside it.");
        Debug.Log("Raised terrain water passed: the coastal and elevated lake waterlines stayed fixed, and covered cells dried.");

        var hostMap=new TerrainMap();
        var guestMap=new TerrainMap();
        using var hostWater=new WaterWorld(hostMap);
        using var guestWater=new WaterWorld(guestMap);
        using var host=new TerrainSession(hostMap,hostWater);
        using var guest=new TerrainSession(guestMap,guestWater);
        MapPoint fill=TerrainMap.Start;
        var key=WaterWorld.TileAt(fill.X,fill.Z);
        host.Host(0);
        guest.Join("127.0.0.1",host.Port);
        Wait(()=>guest.Ready,"Water client did not connect.");
        guest.Pour(fill,2800);
        Wait(()=>hostWater.Surfaces.TryGetValue(key,out var live)&&Array.Exists(live.Depth,d=>d>.03f)&&
            guestWater.Surfaces.TryGetValue(key,out var copy)&&Array.Exists(copy.Depth,d=>d>.03f),
            "Guest pour did not appear on the host and client.");
        string save=Path.Combine(Path.GetTempPath(),"County-water-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            WaterFrame[] frames=hostWater.Export();
            hostMap.Save(save,frames);
            WaterFrame[] reopened=new TerrainMap().Load(save);
            Require(reopened.Length==frames.Length&&reopened[0].samples==frames[0].samples,
                "The save did not preserve water levels.");
        }
        finally {if(File.Exists(save))File.Delete(save);}
        Debug.Log("Water multiplayer and save passed: guest pour, host snapshots, and persisted water levels.");

        Require(ReferenceEquals(host.Clock,hostWater.Clock),"The water solver did not use the session's game clock.");
        long normalSteps=MeasureWaterSteps(1);
        host.SetSimulationSpeed(0);
        Wait(()=>guest.SimulationSpeed==0,"The water client did not pause.");
        Require(MeasureWaterSteps(0)==0,"The solver continued stepping while paused.");
        long fastSteps=MeasureWaterSteps(10);
        Require(normalSteps is >=3 and <=7&&fastSteps is >=38 and <=62,
            $"The simulation clock produced {normalSteps} steps at 1× and {fastSteps} at 10× in 400 ms.");
        Debug.Log($"Water simulation speed passed: {normalSteps} steps at 1× and {fastSteps} steps at 10× in equal real time.");

        // Flatten a natural lake before the solver has loaded its terrain.
        host.SetSimulationSpeed(1);
        MapPoint lake=TerrainMap.LakeCenter;
        var lakeKey=WaterWorld.TileAt(lake.X,lake.Z);
        int lakeX=(int)(lake.X/TerrainMap.Spacing)%WaterFlow.Side;
        int lakeZ=(int)(lake.Z/TerrainMap.Spacing)%WaterFlow.Side;
        int lakeIndex=lakeZ*WaterFlow.Side+lakeX;
        Require(!hostWater.Surfaces.ContainsKey(lakeKey)&&hostMap.Height(lake)<TerrainMap.LakeHeight,
            "The first-edit lake fixture was already loaded or dry.");
        hostMap.BeginStroke();
        hostMap.Dab(lake,96,1,1,BrushMode.Flatten,80);
        hostMap.EndStroke();
        Wait(()=>CoveredLakeCell(hostWater)&&CoveredLakeCell(guestWater),
            "Flattening a previously unloaded natural lake did not dry the cell on the host and guest.");
        Debug.Log("Water flattening passed: a previously unloaded lake dried on the host and guest.");

        bool CoveredLakeCell(WaterWorld water)=>water.Surfaces.TryGetValue(lakeKey,out var cell)&&
            cell.Bed[lakeIndex]>TerrainMap.LakeHeight&&cell.Depth[lakeIndex]==0;

        long MeasureWaterSteps(int speed)
        {
            double beforeChange=host.Clock.Seconds;
            host.SetSimulationSpeed(speed);
            double afterChange=host.Clock.Seconds;
            Require(afterChange>=beforeChange&&afterChange-beforeChange<.20,"A speed change jumped the game clock.");
            host.Pour(fill,15000);
            long start=hostWater.Steps;
            var duration=Stopwatch.StartNew();
            double gameStart=host.Clock.Seconds;
            while(duration.ElapsedMilliseconds<400)
            {
                host.Pump();guest.Pump();hostWater.Update();guestWater.Update();
                Thread.Sleep(8);
            }
            double elapsedGame=host.Clock.Seconds-gameStart;
            Require(Math.Abs(elapsedGame-duration.Elapsed.TotalSeconds*speed)<.14,
                $"The shared game clock did not advance at {speed}×.");
            return hostWater.Steps-start;
        }

        void Wait(Func<bool> condition,string message)
        {
            clock.Restart();
            while(!condition()&&clock.ElapsedMilliseconds<7000)
            {host.Pump();guest.Pump();hostWater.Update();guestWater.Update();Thread.Sleep(8);}
            Require(condition(),message);
        }
    }

    static void VerifyOceanSurge()
    {
        const int row=15;
        var ocean=new WaterFlow.TileKey(10,10);
        var basins=new WaterFlow.TileKey(11,10);
        var oceanBed=new float[WaterFlow.Count];
        var oceanSource=new byte[WaterFlow.Count];
        var localSource=new byte[WaterFlow.Count];
        Array.Fill(oceanBed,-4);Array.Fill(oceanSource,(byte)2);

        var narrow=MakeCoast(1,out var narrowBed,out var narrowSill);
        var wide=MakeCoast(3,out _,out _);
        narrow.Tick();wide.Tick();
        Require(narrow.DepthAt(basins,0,row)>narrow.DepthAt(basins,3,row)&&narrow.DepthAt(basins,11,row)==0,
            "Smooth ocean fill skipped cells instead of entering from the mouth.");
        for(int i=0;i<4;i++){narrow.Tick();wide.Tick();}
        float narrowVolume=FirstBasinDepth(narrow),wideVolume=FirstBasinDepth(wide);
        Require(wideVolume>narrowVolume&&narrow.DepthAt(basins,11,row)==0,
            "The opening width did not affect inflow, or a closed sill leaked.");
        int elapsed=5;
        while(narrow.DepthAt(basins,5,row)<1&&elapsed<50){narrow.Tick();elapsed++;}
        Require(narrow.DepthAt(basins,5,row)>=1,"The first basin failed to fill rapidly through the narrow cut.");
        Require(narrow.DepthAt(basins,11,row)==0,"A high sill let standing ocean water enter the second basin.");
        for(int i=0;i<2000&&narrow.DepthAt(basins,6,row)<1.32f;i++)narrow.Tick();
        Require(narrow.DepthAt(basins,6,row)>=1.32f,"Water did not reach the spill channel in the first basin.");
        var openSill=(float[])narrowSill.Clone();
        openSill[row*WaterFlow.Side+6]=-.85f;
        narrow.SetTerrain(basins,narrowBed,localSource,null,openSill);
        narrow.Tick();
        Require(narrow.DepthAt(basins,7,row)>narrow.DepthAt(basins,11,row)&&narrow.DepthAt(basins,11,row)<.15f,
            "The breach did not create a local advancing front toward the second basin.");
        int spill=1;
        while(narrow.DepthAt(basins,11,row)<.5f&&spill<100){narrow.Tick();spill++;}
        Require(narrow.DepthAt(basins,11,row)>=.5f,"The second basin failed to fill rapidly through the open channel.");
        Debug.Log($"Ocean surge passed: first basin reached 1 m in {elapsed*WaterFlow.TickSeconds:F2} simulated s, " +
            $"second reached 0.5 m in {spill*WaterFlow.TickSeconds:F2} s after the breach. " +
            $"Early inflow wide/narrow ratio {wideVolume/narrowVolume:F2}.");

        WaterFlow MakeCoast(int width,out float[] bed,out float[] sill)
        {
            var solver=new WaterFlow();
            bed=new float[WaterFlow.Count];
            sill=new float[WaterFlow.Count];
            Array.Fill(bed,8);
            Array.Fill(sill,float.NegativeInfinity);
            for(int z=row-2;z<=row+2;z++)
            {
                for(int x=2;x<=6;x++)bed[z*WaterFlow.Side+x]=-2;
                for(int x=10;x<=14;x++)bed[z*WaterFlow.Side+x]=-2;
            }
            for(int z=row-width/2;z<=row+width/2;z++)
                bed[z*WaterFlow.Side]=bed[z*WaterFlow.Side+1]=-2;
            for(int x=7;x<10;x++)bed[row*WaterFlow.Side+x]=-.85f;
            sill[row*WaterFlow.Side+6]=.60f;
            solver.SetTerrain(ocean,oceanBed,oceanSource);
            solver.SetTerrain(basins,bed,localSource,null,sill);
            return solver;
        }

        float FirstBasinDepth(WaterFlow solver)
        {
            float depth=0;
            for(int z=row-2;z<=row+2;z++)
            for(int x=2;x<=6;x++)depth+=solver.DepthAt(basins,x,z);
            return depth;
        }
    }

    static void VerifyWideSurge()
    {
        const int rows=4,columns=4,ticks=120;
        var solver=new WaterFlow();
        var oceanBed=new float[WaterFlow.Count];
        var oceanSource=new byte[WaterFlow.Count];
        var source=new byte[WaterFlow.Count];
        Array.Fill(oceanBed,-5);Array.Fill(oceanSource,(byte)2);
        for(int z=0;z<rows;z++)
        {
            solver.SetTerrain(new WaterFlow.TileKey(10,10+z),oceanBed,oceanSource);
            for(int x=0;x<columns;x++)
            {
                var bed=new float[WaterFlow.Count];
                for(int j=0;j<WaterFlow.Side;j++)
                for(int i=0;i<WaterFlow.Side;i++)
                    bed[j*WaterFlow.Side+i]=-2-(x*WaterFlow.Side+i)*.035f;
                solver.SetTerrain(new WaterFlow.TileKey(11+x,10+z),bed,source);
            }
        }
        var delivered=new System.Collections.Generic.HashSet<WaterFlow.TileKey>();
        int totalFrames=0,peakFrames=0;
        solver.SurfaceChanged+=(key,_,_)=>{
            Require(delivered.Add(key),"The solver published an intermediate swell for the same tile twice in one tick.");
            totalFrames++;
        };
        var timer=Stopwatch.StartNew();
        for(int i=0;i<ticks;i++)
        {
            delivered.Clear();
            solver.Tick(24);
            peakFrames=Math.Max(peakFrames,delivered.Count);
        }
        timer.Stop();
        Require(MinimumDepth(12,8)>.025f,"The visible wide surge front stalled before it crossed into the next column of tiles.");
        Require(MinimumDepth(11,8)>.20f,"The water behind the wide surge did not deepen.");
        Require(totalFrames>ticks&&peakFrames>=8,"The wide surge fixture did not exercise simultaneous moving tiles.");
        Debug.Log($"Water wide surge passed: {rows*columns} coastal tiles, {peakFrames} updating in one tick, " +
            $"front reached the far samples within {ticks*WaterFlow.TickSeconds:F2} simulated s, " +
            $"{timer.Elapsed.TotalMilliseconds/ticks:F2} ms average solver time per tick.");

        float MinimumDepth(int tileX,int cellX)
        {
            float depth=float.MaxValue;
            for(int z=0;z<rows;z++)
                depth=Math.Min(depth,solver.DepthAt(new WaterFlow.TileKey(tileX,10+z),cellX,16));
            return depth;
        }
    }

    static void VerifyDeepCoast()
    {
        const int row=16;
        var ocean=new WaterFlow.TileKey(10,10);
        var basin=new WaterFlow.TileKey(11,10);
        var oceanBed=new float[WaterFlow.Count];
        var oceanSource=new byte[WaterFlow.Count];
        var source=new byte[WaterFlow.Count];
        var bed=new float[WaterFlow.Count];
        Array.Fill(oceanBed,-12);Array.Fill(oceanSource,(byte)2);Array.Fill(bed,8);
        for(int z=row-6;z<=row+6;z++)
        for(int x=4;x<=23;x++)bed[z*WaterFlow.Side+x]=-35;
        for(int x=0;x<4;x++)bed[row*WaterFlow.Side+x]=-1.2f;
        var solver=new WaterFlow();
        solver.SetTerrain(ocean,oceanBed,oceanSource);
        solver.SetTerrain(basin,bed,source);
        int elapsed=0,arrival=0;
        while(elapsed<2200&&solver.DepthAt(basin,14,row)<34+WaterFlow.SeaLevel)
        {
            solver.Tick(24,Stopwatch.GetTimestamp()+Stopwatch.Frequency/250);
            elapsed++;
            if(arrival==0&&solver.DepthAt(basin,14,row)>.05f)arrival=elapsed;
        }
        Debug.Log($"Deep coast measurement: throat arrival {arrival*WaterFlow.TickSeconds:F2} s, refill {elapsed*WaterFlow.TickSeconds:F2} s, " +
            $"far depth {solver.DepthAt(basin,14,row):F2} m.");
        Require(solver.DepthAt(basin,14,row)>=34+WaterFlow.SeaLevel,
            "A deep basin took too long to refill through a shallow throat.");
        Require(arrival>0&&arrival<25,"The leading front did not reach the deep basin promptly.");

        var shelf=new float[WaterFlow.Count];
        var shelfSource=new byte[WaterFlow.Count];
        var initial=new float[WaterFlow.Count];
        var sill=new float[WaterFlow.Count];
        Array.Fill(shelf,8);Array.Fill(sill,float.NegativeInfinity);
        for(int x=0;x<=2;x++)
        {
            int cell=row*WaterFlow.Side+x;
            shelf[cell]=-2;
            initial[cell]=WaterFlow.SeaLevel+2;
            shelfSource[cell]=3;
        }
        var lowered=(float[])shelf.Clone();
        lowered[row*WaterFlow.Side+2]=-30;
        solver.Clear();
        solver.SetTerrain(ocean,oceanBed,oceanSource);
        solver.SetTerrain(basin,shelf,shelfSource,initial,sill);
        solver.SetTerrain(basin,lowered,shelfSource,null,sill);
        Require(Mathf.Abs(solver.DepthAt(basin,2,row)-30-WaterFlow.SeaLevel)<.001f,
            "An open submerged shelf was pulled down by excavating underneath it.");

        solver.Clear();
        solver.SetTerrain(ocean,oceanBed,oceanSource);
        solver.SetTerrain(basin,lowered,shelfSource,initial,sill,originalWater:true);
        Require(Mathf.Abs(solver.DepthAt(basin,2,row)-30-WaterFlow.SeaLevel)<.001f,
            "A shelf being sampled for the first time lost its original sea surface.");

        solver.Clear();
        sill[row*WaterFlow.Side+1]=1;
        solver.SetTerrain(ocean,oceanBed,oceanSource);
        solver.SetTerrain(basin,shelf,shelfSource,initial,sill);
        solver.SetTerrain(basin,lowered,shelfSource,null,sill);
        Require(Mathf.Abs(solver.DepthAt(basin,2,row)-initial[row*WaterFlow.Side+2])<.001f,
            "An isolated shelf gained new seawater across a high barrier.");
        Debug.Log("Deep coast passed: faster refill, fixed open shelf surface, and finite water behind a high sill.");
    }
}
