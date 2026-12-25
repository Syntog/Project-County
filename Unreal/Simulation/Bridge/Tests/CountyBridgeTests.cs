#if COUNTY_BRIDGE_TESTS
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ProjectCounty.Foundation;

// From Simulation/Bridge run dotnet run -c Release --project Tests/CountyBridgeTests.csproj
// -- --landscapes includes all generation presets. --loopback explicitly exercises LAN play.
var root=Directory.CreateTempSubdirectory("CountyBridge-");
try
{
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

    var starter=Send(new(){action="new",kind="starter",span=1800,yaw=-115,pitch=52});
    Require(starter.network==""&&starter.population>0&&starter.jobs>0&&starter.towns>0,"Missing starter economy");
    foreach(var kind in new[]{"factory","grocery","house","road"})
        Require(starter.shapes.Any(s=>s.type==kind),kind+" absent");
    double x=starter.cx,y=starter.cy;
    var detail=Send(new(){action="inspect",x=x+100,y=y+30}).detail;
    Require(detail.Contains("Payroll")&&detail.Contains("goods"),"Inspect a working processor");
    foreach(string mode in new[]{"elevation","slope","forest","fertility","water","county"})
        Require(!Send(new(){action="view",overlay=mode}).colors.SequenceEqual(starter.colors),"Overlay "+mode);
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
    Require(City("Request").detail.Contains("Pending"),"Annexation proposal");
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
    Send(new(){action="road",kind="5",x=x-390,y=y+220,x2=x+450,y2=y+220});
    Send(new(){action="plaza",x=x-150,y=y+255});
    Send(new(){action="grocery",x=x-50,y=y+255});
    var expanded=Send(new(){action="factory",x=x+50,y=y+255});
    Require(expanded.jobs>starter.jobs,"New processing jobs");
    Send(new(){action="save",name="Expanded"});
    var reopened=Send(new(){action="load",name="Expanded"});
    Require(reopened.farms==field.farms&&reopened.jobs==expanded.jobs,"Expanded economy persisted");
    Console.WriteLine("Gameplay, camera, terrain, economy, placements and save checks passed.");

    var presets=args.Contains("--landscapes")?new[]{"PL","RH","RV","GL","MT","AR","MX","CO"}:new[]{"CO"};
    foreach(var kind in presets)
    {
        var created=Send(new(){action="new",kind=kind,seed="360183",span=5600});
        Require(created.seed.StartsWith("PCW20-"+kind+"-360183")&&created.extent==804672,"Generated "+kind);
        Console.WriteLine($"{kind}: {created.seed}, elevations {created.heights.Min():N1} to {created.heights.Max():N1} m");
    }

    var migration=Send(new(){action="save",name="Migration"});
    var unity=UnityFixture(root,"Migration","Seeded");
    var bytes=File.ReadAllBytes(unity);
    UnityFixture(root,"Original","Classic");
    UnityFixture(root,"Migration","Unknown",build:"different release");
    UnityFixture(root,"Migration","Damaged",damaged:true);
    var catalog=Send(new(){action="refresh"});
    Require(catalog.saves.Contains("Unity: Seeded.county"),"Discover Unity fixture");
    Send(new(){action="load",name="Original"});
    foreach(string rejected in new[]{"Classic","Unknown","Damaged","../Seeded"})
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
    if(args.Contains("--landscapes"))
    {
        var regional=Send(new(){action="regionalroads"});
        Require(regional.roads>0&&regional.farms>0&&regional.seed.EndsWith("-R"),"Starter network");
        var overview=Send(new(){action="view",span=regional.extent,overlay="county"});
        Require(overview.shapes.Count>0&&overview.span==regional.extent,"Regional view");
        Send(new(){action="save",name="Region"});
        var restoredRegion=Send(new(){action="load",name="Region"});
        Require(regional.roads==restoredRegion.roads&&regional.farms==restoredRegion.farms,"Regional save round trip");
        Console.WriteLine($"Regional game restored {regional.roads} roads, {regional.farms} farms and {regional.population} residents.");
    }

    if(args.Contains("--loopback"))
    {
        // Disposable identity. The test never writes the player's preferences.
        UnityEngine.PlayerPrefs.SetString("MilCaminos.MunicipalPlayer",Guid.NewGuid().ToString("N"));
        using var guest=new CountyController();
        Snapshot Guest(Order order,bool accepted=true)=>Send(order,accepted,guest);
        var local=Guest(new(){action="new",kind="classic"});
        int port=Random.Shared.Next(48000,60000);
        var host=Send(new(){action="load",name="Original"});
        Send(new(){action="host",value=port});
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
        Guest(new(){action="save"},false);
        Guest(new(){action="road",kind="5",x=x-300,y=y+160,x2=x+300,y2=y+160});
        WaitUntil((h,g)=>h.roads==host.roads+1&&g.roads==h.roads);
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

// Build disposable archive fixtures from this test's own saves. The release GUID is
// the only schema difference between these generated PCW games and the Unity build.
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
