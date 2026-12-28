#if COUNTY_BRIDGE_TESTS
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ProjectCounty.Foundation;

// From Simulation/Bridge run dotnet run -c Release --project Tests/CountyBridgeTests.csproj
// -- --landscapes includes all generation presets. --loopback explicitly exercises LAN play.
// -- --tl8 runs only the PCW21 field, preview and play checks across all eight regions.
// -- --households checks empty placement, independent growth, road release and persistence.
// -- --cityscale follows parallel road construction under a 5,000-household target.
var root=Directory.CreateTempSubdirectory("CountyBridge-");
UnityEngine.Application.UseLoopbackProfile(Path.Combine(root.FullName,"TestProfile"));
try
{
    CheckRecipeVersions();
    using var player=new CountyController();
    Snapshot Send(Order order,bool accepted=true,CountyController client=null)
    {
        order.saveRoot=root.FullName;
        if(order.grid==0)order.grid=65;
        var r=(client??player).Handle(order);
        Require(r.ok==accepted,$"{order.action} {order.kind} | {r.status}");
        Require(r.heights.Length==r.grid*r.grid&&r.colors.Length==r.heights.Length&&
                r.water.Length==r.heights.Length&&r.heights.All(float.IsFinite)&&r.water.All(float.IsFinite),
            "Missing or invalid terrain samples");
        return r;
    }

    if(args.Contains("--ownership"))
    {
        OwnershipChecks.Run(root,order=>Send(order));
        return;
    }
    if(args.Contains("--tl8"))
    {
        TerrainLabChecks.Run(order=>Send(order));
        return;
    }
    if(args.Contains("--cityscale"))
    {
        HouseholdChecks.Scale(root,player,order=>Send(order));
        return;
    }
    if(args.Contains("--households"))
    {
        HouseholdChecks.Run(player,(order,accepted)=>Send(order,accepted));
        return;
    }

    var starter=Send(new(){action="new",kind="starter",span=1800,yaw=-115,pitch=52});
    Require(starter.network==""&&starter.population>0&&starter.jobs>0&&starter.towns>0,"Missing starter economy");
    foreach(var kind in new[]{"factory","grocery","house","road"})
        Require(starter.shapes.Any(s=>s.type==kind),kind+" absent");
    double x=starter.cx,y=starter.cy;
    MarketChecks.Validate(player,starter);
    CivicChecks.Run(root);
    var detail=Send(new(){action="inspect",x=x+100,y=y+30}).detail;
    Require(detail.Contains("Payroll")&&detail.Contains("goods"),"Inspect a working processor");
    var mini=Send(new(){action="overview",span=98765,cx=55000,cy=55000,yaw=20,pitch=60});
    var resumed=Send(new(){action="view"});
    // Several starter street classes may share the same pixel at continental scale.
    int streetPixel=(mini.grid-1-(int)(y/mini.extent*mini.grid))*mini.grid+(int)(x/mini.extent*mini.grid);
    Require(mini.span==starter.extent&&mini.seed==starter.seed&&mini.roads==starter.roads&&
        mini.shapes.Count==0&&mini.colors.Contains(0x205572),"Cedar Coast minimap");
    Require(mini.colors[streetPixel] is 0xff8b73 or 0xffe292 or 0xffb268 or 0xa1c7ff or 0xddb090 or 0xf1f5fc,
        $"Expected a road at the starter center, received {mini.colors[streetPixel]:x6}");
    Require(resumed.cx==x&&resumed.cy==y&&resumed.span==starter.span&&resumed.pitch==starter.pitch&&
        resumed.yaw==starter.yaw&&resumed.seconds==starter.seconds&&resumed.detail==detail,"Minimap moved the camera or reset inspection");
    foreach(string mode in new[]{"elevation","slope","forest","water","county"})
        Require(!Send(new(){action="view",overlay=mode}).colors.SequenceEqual(starter.colors),"Overlay "+mode);
    var soil=Send(new(){action="view",overlay="fertility"});
    Require(soil.naturalView&&soil.analysis.Any(c=>c!=0)&&soil.colors.SequenceEqual(starter.colors),"Fertility overlay");
    GradingChecks.Run(root.FullName);
    StreamingChecks.Pan(root.FullName);
    CrossingChecks.Run(root.FullName,args.Contains("--loopback"));
    SurveyChecks.Run(player, root.FullName, starter);
    WorkshopChecks.Run(player,root.FullName,starter);
    HorizonChecks.Run(player,starter);
    LandscapeChecks.Run(player,root.FullName,starter);
    var raised=Send(new(){action="raise",x=x,y=y-220,radius=80});
    Require(!raised.heights.SequenceEqual(starter.heights),"Sculpt height");
    Require(Send(new(){action="undo"}).heights.SequenceEqual(starter.heights),"Undo terrain stroke");
    Require(Send(new(){action="redo"}).heights.SequenceEqual(raised.heights),"Redo terrain stroke");
    Send(new(){action="undo"});
    Send(new(){action="new",kind="PL",seed="bad-code"},false);
    var original=Send(new(){action="save",name="Original"});
    var street=Send(new(){action="road",kind="5",x=x-330,y=y-310,x2=x+300,y2=y-310});
    Require(street.roads==original.roads+1,"New local road");
    var tower=Send(new(){action="tower",x=x,y=y-265});
    Require(tower.shapes.Any(s=>s.type=="tower")&&tower.jobs==street.jobs,"Landmark placement");
    Send(new(){action="tower",x=x,y=y-265},false);
    var tick=Send(new(){action="tick",dt=10,value=3});
    Require(Math.Abs(tick.seconds-tower.seconds-10)<1e-6,"Simulation clock");
    var saved=Send(new(){action="save"});
    var loaded=Send(new(){action="load"});
    Require(loaded.shapes.Any(s=>s.type=="tower")&&loaded.seconds==saved.seconds&&loaded.roads==saved.roads&&
        loaded.heights.SequenceEqual(saved.heights)&&loaded.yaw==-115&&loaded.pitch==52,"Quick save round trip");
    var restored=Send(new(){action="load",name="Original"});
    Require(restored.roads==original.roads&&!restored.shapes.Any(s=>s.type=="tower"),"Named save round trip");
    Snapshot City(string decision,string vertices="",int mask=0,bool accepted=true)=>
        Send(new(){action="municipal",kind=decision,x=x,y=y,name=vertices,value=mask},accepted);
    City("Claim");
    Require(City("Request").detail.Contains("Automatic expansion | Optional survey"),"Annexation proposal");
    Require(Send(new(){action="view",overlay="county"}).shapes.Any(s=>s.type=="field"&&s.color==0x66bfd0),
        "Highlight pending annexation in the county overlay");
    Require(!Send(new(){action="view"}).shapes.Any(s=>s.type=="field"),"Hide proposal outside county mode");
    City("Approve",mask:128,accepted:false);
    City("Approve",mask:1);
    Require(!Send(new(){action="view",overlay="county"}).shapes.Any(s=>s.type=="field"),"Clear approved proposal");
    City("ManualExpansion","1,2;3,4",accepted:false);
    City("ManualExpansion","1,2;3,4;5,6",accepted:false);
    string polygon=FormattableString.Invariant($"{x-850},{y-900};{x+850},{y-900};{x+850},{y+900};{x-850},{y+900}");
    City("ManualExpansion",polygon);
    Send(new(){action="save",name="Annexed"});
    Send(new(){action="load",name="Annexed"});
    City("ManualExpansion",polygon,accepted:false);
    Send(new(){action="load",name="Original"});
    Send(new(){action="road",kind="5",x=x-250,y=y-490,x2=x+250,y2=y-490});
    Send(new(){action="road",kind="5",x=x+250,y=y-490,x2=x+250,y2=y-300});
    Send(new(){action="road",kind="5",x=x+250,y=y-300,x2=x-250,y2=y-300});
    var rectangle=Send(new(){action="road",kind="5",x=x-250,y=y-300,x2=x-250,y2=y-490});
    foreach(string key in new[]{"blocks","properties","compliance","history"})
    {
        var drawing=Send(new(){action="view",layers=key});
        var fills=drawing.shapes.Where(s=>s.type=="tint").ToArray();
        Require(fills.Length>0&&fills.All(s=>s.z>0&&s.z<1),key+" translucent fills missing");
        if(key=="properties")Require(fills.All(s=>s.color is 0xd0d0d0 or 0x949494),"Property fill must be grey");
        Require(key=="blocks"?drawing.shapes.Any(s=>s.type=="stroke"&&s.x==s.x2&&s.y==s.y2):
            drawing.shapes.All(s=>s.type!="stroke"),key+" junctions or outlines");
    }
    BlockLabTests.Check(player,rectangle,x,y);
    Send(new(){action="block",x=x,y=y-340,kind="custom",name="1,12,200,0,0,0,0"},false);
    foreach(var layout in new[]{"auto","compact","suburban","estate","custom"})
    {
        var plan=Send(new(){action="block",x=x,y=y-340,kind=layout,name="1,1.5,22,1.9,35,30,15"});
        Require(plan.detail.Contains("lots")&&plan.shapes.Any(s=>s.type=="field")&&plan.roads==rectangle.roads
            &&plan.farms==0&&plan.population==rectangle.population,"Detached parcel plan "+layout);
    }
    Require(!Send(new(){action="clearblock"}).shapes.Any(s=>s.type=="field"),"Hide preview");
    Send(new(){action="road",kind="5-parallel",x=x-200,y=y-490,x2=x-200,y2=y-575});
    var bend=Send(new(){action="road",kind="5-bend",x=x-300,y=y+280,x2=x+300,y2=y+280,value=x,radius=y+335});
    Require(bend.roads==rectangle.roads+2,"Parallel and curved roads");
    Send(new(){action="load",name="Original"});
    Send(new(){action="road",kind="4",x=x-120,y=y-500,x2=x+500,y2=y-500});
    var field=Send(new(){action="farm",x=x+200,y=y-405});
    Require(field.farms>0&&field.shapes.Any(s=>s.type=="field")&&field.shapes.Any(s=>s.type=="farm"),"Farm creation");
    AgricultureChecks.Validate(player,field);
    Send(new(){action="road",kind="5",x=x-390,y=y+220,x2=x+450,y2=y+220});
    Send(new(){action="plaza",x=x-150,y=y+255});
    Send(new(){action="grocery",x=x-50,y=y+255});
    var expanded=Send(new(){action="factory",x=x+50,y=y+255});
    Require(expanded.jobs>starter.jobs,"New processing jobs");
    string Accounts()=>Send(new(){action="market",cx=x,cy=y}).detail;
    string beforeSave=Accounts();
    using(var summary=JsonDocument.Parse(beforeSave))
    {
        var data=summary.RootElement;
        Console.WriteLine($"Trading areas {data.GetProperty("markets")}, employers {data.GetProperty("rows").GetArrayLength()}, destinations {data.GetProperty("places").GetArrayLength()}");
    }
    Send(new(){action="save",name="Expanded"});
    var reopened=Send(new(){action="load",name="Expanded"});
    Require(reopened.farms==field.farms&&reopened.jobs==expanded.jobs,"Expanded economy persisted");
    Require(beforeSave==Accounts(),"Connected trade area or employer balances changed after reload");
    Console.WriteLine("Gameplay, camera, terrain, economy, placements and save checks passed.");

    new SidebarChecks((order,accepted)=>Send(order,accepted)).Verify(reopened);
    var signal=new SignalChecks((order,accepted)=>Send(order,accepted));
    signal.DirectoryAndLayers(reopened);
    var presets=args.Contains("--landscapes")?new[]{"PL","RH","RV","GL","MT","AR","MX","CO"}:new[]{"CO"};
    foreach(var kind in presets)
    {
        // Reuse the existing coastal generation for the preview-to-play test.
        var created=kind=="CO"?signal.LaunchPreview():Send(new(){action="new",kind=kind,seed="360183",span=5600});
        Require(created.seed=="PCW21-"+kind+"-360183-50-50-50-50"&&created.extent==402336,"Generated "+kind);
        Console.WriteLine($"{kind}: {created.seed}, elevations {created.heights.Min():N1} to {created.heights.Max():N1} m");
        if(!args.Contains("--landscapes"))continue;
        // Visit the opposite quadrant. Send already checks every height and water sample for finiteness.
        double east=created.extent*(created.cx<created.extent*.5?0.75:0.25);
        double north=created.extent*(created.cy<created.extent*.5?0.75:0.25);
        var distant=Send(new(){action="view",partition=true,cx=east,cy=north,span=24000});
        Require(distant.naturalView&&distant.seed==created.seed&&distant.grid==169&&distant.heights.Length>0&&
            Math.Max(Math.Abs(distant.cx-east),Math.Abs(distant.cy-north))+12000<=distant.span*.5,
            $"Missing distant native terrain for {kind}");
        var panned=Send(new(){action="view",partition=true,cx=east+2,cy=north+2,span=24000});
        Require(panned.cx==distant.cx&&panned.cy==distant.cy&&panned.span==distant.span&&
            ReferenceEquals(panned.heights,distant.heights),$"Unstable native terrain window for {kind}");
        Send(new(){action="view",cx=created.cx,cy=created.cy,span=created.span});
    }

    var physical=Send(new(){action="save",name="Physical"});
    // The Unity migration fixture and legacy river strips require the original 500-mile generator.
    const string oldCode="PCW20-CO-360183-50-50-50-50";
    var legacy=Send(new(){action="new",kind="CO",seed=oldCode,span=5600});
    Require(legacy.seed==oldCode&&legacy.extent==804672,"Explicit PCW20 code was upgraded");
    StreamingChecks.Rivers(player,legacy);
    var migration=Send(new(){action="save",name="Migration"});
    var unity=UnityFixture(root,"Migration","Seeded");
    var bytes=File.ReadAllBytes(unity);
    // Classic discovery is opt-in, local to this controller, and limited to the
    // Unity save directory inside the disposable test profile.
    string originals=Path.Combine(root.FullName,"TestProfile","AppData","LocalLow","Project County",
        "Project County Terrain Workshop","SaveGames");
    Send(new(){action="unitysaves"});
    Require(!Directory.Exists(originals),"The Unity scan created an original save folder.");
    Send(new(){action="unitysaves"});
    string originalPath=Path.Combine(originals,"Seeded.county");
    Directory.CreateDirectory(Path.Combine(originals,"Other"));
    File.Copy(unity,originalPath);
    File.Copy(unity,originalPath+".bak");
    File.Copy(unity,Path.Combine(originals,"Other","Nested.county"));
    const string classicLabel="Classic: Seeded.county";
    Require(!Send(new(){action="refresh"}).saves.Contains(classicLabel),"Unity originals visible before opt-in.");
    Send(new(){action="load",name=classicLabel},false);
    var shown=Send(new(){action="unitysaves"});
    Require(shown.saves[0]==classicLabel&&shown.saves.Count(v=>v.StartsWith("Classic: "))==1&&
        shown.saves.Contains("Unity: Seeded.county"),"Unity originals and imported copies must be distinct.");
    Send(new(){action="load",name="Classic: Other/Nested.county"},false);
    Send(new(){action="load",name="Classic: ../Seeded.county"},false);
    var direct=Send(new(){action="load",name=classicLabel});
    Require(direct.seed==migration.seed&&direct.heights.SequenceEqual(migration.heights),"Open original read-only.");
    Require(direct.span==migration.span&&direct.yaw==migration.yaw&&direct.pitch==migration.pitch,
        "Unity distance and north-relative heading should restore the same sampled view.");
    Send(new(){action="save",name=classicLabel},false);
    Require(!Send(new(){action="unitysaves"}).saves.Contains(classicLabel),"Hide originals on opt-out.");
    Send(new(){action="load",name=classicLabel},false);
    Require(File.ReadAllBytes(originalPath).SequenceEqual(bytes),"Original Unity save changed.");
    UnityFixture(root,"Original","Classic");
    UnityFixture(root,"Physical","UnsupportedGeneration");
    UnityFixture(root,"Migration","Unknown",build:"different release");
    UnityFixture(root,"Migration","Damaged",damaged:true);
    var catalog=Send(new(){action="refresh"});
    Require(catalog.saves.Contains("Unity: Seeded.county"),"Discover Unity fixture");
    Send(new(){action="load",name="Original"});
    foreach(string rejected in new[]{"Classic","UnsupportedGeneration","Unknown","Damaged","../Seeded"})
    {
        var previous=Send(new(){action="load",name="Unity: "+rejected+".county"},false);
        Require(previous.seed==original.seed&&previous.roads==original.roads,"Failed import kept prior game");
    }
    var imported=Send(new(){action="load",name="Unity: Seeded.county"});
    Require(imported.seed==migration.seed&&imported.heights.SequenceEqual(migration.heights),"Import PCW game");
    Send(new(){action="save",name="Unity: Seeded.county"},false);
    Send(new(){action="save",name="Migrated"});
    Require(File.ReadAllBytes(unity).SequenceEqual(bytes),"Import source changed");
    Require(Send(new(){action="load",name="Migrated"}).seed==migration.seed,"Migrated save round trip");
    Console.WriteLine("Read-only Unity compatibility fixture and rejection paths passed.");
    var restoredPhysical=Send(new(){action="load",name="Physical"});
    Require(restoredPhysical.seed==physical.seed&&restoredPhysical.extent==402336&&
        restoredPhysical.heights.SequenceEqual(physical.heights)&&restoredPhysical.water.SequenceEqual(physical.water),
        "PCW21 reload from a legacy map changed the survey");
    if(args.Contains("--landscapes"))
    {
        var beforePlan=Send(new(){action="view"});
        string planned=beforePlan.seed+"-R";
        var point=Send(new(){action="worldpreview",kind="CO",seed=planned,value=1});
        var seat=point.shapes.First(f=>f.color==2);
        var hover=Send(new(){action="worldpreview",kind="inspect",seed=planned,x=seat.x,y=seat.y});
        Require(hover.region==seat.type.Split('\t')[0]&&hover.cameraX==seat.x&&hover.cameraY==seat.y,
            "Hover must find the surveyed county seat");
        var task=new Order{action="worldpreview",kind="regional",seed=planned};
        Send(task);
        Send(new(){action="worldpreview",kind="cancel"});
        var afterPlan=Send(new(){action="view"});
        Require(beforePlan.seed==afterPlan.seed&&beforePlan.roads==afterPlan.roads&&beforePlan.farms==afterPlan.farms&&
            beforePlan.seconds==afterPlan.seconds&&beforePlan.heights.SequenceEqual(afterPlan.heights),"Cancelled survey changed the active game");
        long deadline=Environment.TickCount64+180000;
        while(true)
        {
            var status=Send(task);
            Require(status.seconds is >=0 and <=1&&status.status.Length>0,"Invalid regional survey status");
            if(status.jobs==1)break;
            if(Environment.TickCount64>=deadline)throw new TimeoutException("Regional survey");
            Thread.Sleep(40);
        }
        Console.WriteLine("Cancelled regional generation preserved the current game. Restart reached completion.");
        var regional=Send(new(){action="regionalroads"});
        Require(regional.roads>0&&regional.farms>0&&regional.seed.EndsWith("-R"),"Starter network");
        var atlasView=Send(new(){action="overview"});
        Require(atlasView.seed==regional.seed&&atlasView.roads==regional.roads&&atlasView.extent==regional.extent&&
            !atlasView.colors.SequenceEqual(mini.colors),"Regional minimap did not replace the previous world");
        var overview=Send(new(){action="view",span=regional.extent,overlay="county"});
        Require(overview.shapes.Count>0&&overview.span==regional.extent,"Regional view");
        Send(new(){action="save",name="Region"});
        var restoredRegion=Send(new(){action="load",name="Region"});
        Require(regional.roads==restoredRegion.roads&&regional.farms==restoredRegion.farms,"Regional save round trip");
        var started=System.Diagnostics.Stopwatch.StartNew();
        var markets=Send(new(){action="market",cx=restoredRegion.cx,cy=restoredRegion.cy});
        using(var ledger=JsonDocument.Parse(markets.detail))
        {
            var yard=ledger.RootElement.GetProperty("places").EnumerateArray().Single(r=>r.GetProperty("name").GetString()=="Farmstead");
            var parcel=Send(new(){action="view",cx=yard.GetProperty("x").GetDouble(),cy=yard.GetProperty("y").GetDouble(),span=300});
            Require(parcel.shapes.Any(s=>s.type=="farm")&&parcel.farms==regional.farms&&parcel.seconds==restoredRegion.seconds,
                "Regional farm lookup must preserve the clock and holding count");
            Console.WriteLine($"Regional market and farm visit in {started.ElapsedMilliseconds} ms, {parcel.shapes.Count} shapes");
        }
        Console.WriteLine($"Regional game restored {regional.roads} roads, {regional.farms} farms and {regional.population} residents.");
    }

    if(args.Contains("--loopback"))
    {
        // Disposable identity. The test never writes the player's preferences.
        UnityEngine.PlayerPrefs.SetString("MilCaminos.MunicipalPlayer",Guid.NewGuid().ToString("N"));
        using var guest=new CountyController();
        Snapshot Guest(Order order,bool accepted=true)=>Send(order,accepted,guest);
        var local=Guest(new(){action="new",kind="classic"});
        var host=Send(new(){action="load",name="Original"});
        int port=int.Parse(Send(new(){action="host"}).network.Split('|')[1]);
        Guest(new(){action="join",name="127.0.0.1",value=port});
        void WaitUntil(Func<Snapshot,Snapshot,bool> condition)
        {
            long end=Environment.TickCount64+12000;
            while(Environment.TickCount64<end)
            {
                var h=Send(new(){action="sync"});
                var g=Guest(new(){action="sync"});
                if(condition(h,g))return;
                Thread.Sleep(20);
            }
            throw new TimeoutException("Guest did not synchronize");
        }
        WaitUntil((h,g)=>g.network.Contains("Connected to host")&&g.roads==host.roads&&g.jobs==host.jobs);
        var sharedCity=new Order{action="directory",kind="town",x=x,y=y};
        string CityStat(Snapshot frame,string property)
        {
            using var result=JsonDocument.Parse(frame.detail);
            return result.RootElement.GetProperty("stats").GetProperty(property).GetString();
        }
        var editGoal=new Order{action="households",kind=CityStat(Send(sharedCity),"cityId"),value=143};
        Require(CityStat(Guest(sharedCity),"canSetTarget")=="0","Guest target controls must be read-only.");
        Guest(editGoal,false);
        Guest(new(){action="town",x=x,y=y,startingHouseholds=25},false);
        Send(editGoal);
        WaitUntil((h,g)=>CityStat(Guest(sharedCity),"householdTarget")=="143");
        Guest(new(){action="save"},false);
        Send(new(){action="heightmap"},false);
        Guest(new(){action="heightmap"},false);
        Require(Directory.GetDirectories(Path.Combine(root.FullName,"Landscapes")).Length==3,
            "Online session created a landscape export");
        Guest(new(){action="road",kind="5",x=x-300,y=y+160,x2=x+300,y2=y+160});
        WaitUntil((h,g)=>h.roads==host.roads+1&&g.roads==h.roads);
        Guest(new(){action="load",name="Original"},false);
        var live=Send(new(){action="save",name="SharedNow",speed=5,resumeSpeed=5});
        Send(new(){action="save",name="SharedPaused",speed=0,resumeSpeed=3});
        Send(new(){action="load",name="Missing"},false);
        var earlier=Send(new(){action="load",name="Original"});
        Require(earlier.network.StartsWith("Host")&&earlier.roads==host.roads&&earlier.speed==0,"Shared reload");
        WaitUntil((h,g)=>h.roads==host.roads&&g.roads==h.roads);
        var again=Send(new(){action="load",name="SharedNow"});
        Require(again.speed==5&&again.resumeSpeed==5&&again.roads==live.roads,"Speed restoration");
        WaitUntil((h,g)=>h.roads==host.roads+1&&g.roads==h.roads);
        var paused=Send(new(){action="load",name="SharedPaused"});
        Require(paused.speed==0&&paused.resumeSpeed==3,"Resume speed restoration");
        Console.WriteLine("Confirmed safe multiplayer host reload and simulation speed restoration.");
        var left=Guest(new(){action="disconnect"});
        Require(left.name==local.name&&left.roads==local.roads&&left.network=="","Guest recovery");
        Send(new(){action="disconnect"});
        Console.WriteLine("Host, join, remote construction, guest restrictions and offline restoration passed.");
    }
}
finally {root.Delete(true);}

static void Require(bool condition,string message)
{
    if(!condition)throw new InvalidOperationException(message);
}

static void CheckRecipeVersions()
{
    foreach(string kind in new[]{"CO","PL","MT","RH","GL","RV","AR","MX"})
    {
        var fresh=new WorldRecipe{type=kind};
        Require(fresh.Code==$"PCW21-{kind}-360183-50-50-50-50"&&fresh.ExtentMiles==250&&
            fresh.ExtentMetres==402336&&fresh.Valid,"Wrong Unreal default for "+kind);
    }
    for(int version=1;version<=21;version++)
    {
        var recipe=new WorldRecipe{version=version};
        int miles=version<7?1000:version<21?500:250;
        Require(WorldRecipe.TryParse(recipe.Code,out var saved)&&saved.Code==recipe.Code&&
            saved.version==version&&saved.ExtentMiles==miles&&saved.ExtentMetres==miles*1609.344,
            $"PCW{version} recipe scale or code changed");
    }
    foreach(int version in new[]{20,21})
    {
        string code=$"PCW{version}-CO-004812-84-36-67-02-A085067000100025079033-U-R";
        Require(WorldRecipe.TryParse(code,out var tuned)&&tuned.Code==code&&tuned.HasAdvanced&&
            tuned.relief==85&&tuned.erosion==0&&tuned.moisture==100&&tuned.coast==33&&tuned.regionalRoads&&
            tuned.conversion==LandConversion.Unrestricted,"Tuned world code lost settings");
    }
    Require(!WorldRecipe.TryParse("PCW22-CO-360183-50-50-50-50",out _)&&
        !WorldRecipe.TryParse("PCW21-MT-360183-50-50-50-50-A101050050050050050050",out _),
        "Invalid generation or tuner accepted");
}

// Convert the release identifier and camera conventions of disposable test saves.
static string UnityFixture(DirectoryInfo root,string source,string target,string build="e3e535d7f92642aa9b5f9e59d8e58f32",bool damaged=false)
{
    string path=Path.Combine(root.FullName,"Import",target+".county");
    using var input=ZipFile.OpenRead(Directory.GetFiles(Path.Combine(root.FullName,"SaveGames"),source+" - *.county").Single());
    using var output=ZipFile.Open(path,ZipArchiveMode.Create);
    JsonNode Read(string entry)
    {
        using var stream=input.GetEntry(entry).Open();
        return JsonNode.Parse(stream);
    }
    void Write(string entry,byte[] data)
    {
        using var stream=output.CreateEntry(entry).Open();
        stream.Write(data);
    }
    var header=Read("info.json");
    var game=Read("map.json");
    header["build"]=build;
    game["build"]=build;
    var camera=game["game"];
    camera["range"]=camera["range"].GetValue<float>()*.31f;
    camera["heading"]=camera["heading"].GetValue<float>()+90f;
    var map=JsonSerializer.SerializeToUtf8Bytes(game);
    header["sha256"]=Convert.ToBase64String(SHA256.HashData(map));
    if(damaged)map[0]=0;
    Write("map.json",map);
    Write("info.json",JsonSerializer.SerializeToUtf8Bytes(header));
    using var sourceWater=input.GetEntry("water.bin").Open();
    using var targetWater=output.CreateEntry("water.bin").Open();
    sourceWater.CopyTo(targetWater);
    return path;
}
#endif
