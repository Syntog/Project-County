#if COUNTY_BRIDGE_TESTS
using System.Text.Json;
using ProjectCounty.Foundation;

internal static class HouseholdChecks
{
    // Exercise a large preset through the same placement and save commands
    // the Windows player sends. Check the occupied lots against the reloaded map.
    public static void Scale(DirectoryInfo root,Func<Order,Snapshot> send)
    {
        const string recipe="PCW21-PL-360183-50-50-50-50";
        const int count=5000;
        var atlas=send(new(){action="worldpreview",kind="PL",seed=recipe,value=1});
        var sites=atlas.shapes.Where(s=>s.color==2&&s.x>4000&&s.y>4000&&s.x<atlas.extent-4000&&s.y<atlas.extent-4000).Take(2).ToArray();
        // Blue Lake can exhaust its permitted roads. The placement must
        // disclose a shortfall and keep the original target across reload.
        var constrained=sites[0];
        send(new(){action="new",kind="PL",seed=recipe,x=constrained.x,y=constrained.y,value=1,span=2600});
        var attempt=send(new(){action="town",x=constrained.x,y=constrained.y,startingHouseholds=count});
        if(attempt.population!=3*count&&!attempt.status.Contains(" of "))
            throw new InvalidOperationException("Missing placement shortfall.");
        var archive=new GameSaves(root.FullName);
        const string partial="Road Lab constrained";
        send(new(){action="save",name=partial});
        var saved=archive.Read(archive.List().Single(e=>e.Name==partial&&!e.Backup)).towns.Single();
        if(saved.municipality.targetHouseholds!=count||saved.homes.Length*3!=attempt.population)
            throw new InvalidOperationException("Starting target lost or existing homes changed.");
        Console.WriteLine($"{attempt.status} Saved target {saved.municipality.targetHouseholds}.");
        var seat=sites[1];
        send(new(){action="new",kind="PL",seed=recipe,x=seat.x,y=seat.y,value=1,span=2600});
        var timer=System.Diagnostics.Stopwatch.StartNew();
        var placed=send(new(){action="town",x=seat.x,y=seat.y,startingHouseholds=count});
        Console.WriteLine($"{placed.status} after {timer.Elapsed.TotalSeconds:F1}s with {placed.roads} roads");
        if(placed.population!=3*count||placed.seconds!=0)throw new InvalidOperationException(placed.status);
        const string name="Road Lab scale";
        send(new(){action="save",name=name});
        var file=archive.Read(archive.List().Single(e=>e.Name==name&&!e.Backup));
        var map=new TerrainMap();
        map.LoadSave(file);
        var town=map.Towns.Towns.Values.Single();
        var plans=map.Towns.PlannedTracts(town).ToDictionary(q=>q.Id);
        var urban=town.Homes.Where(h=>h.parcel.LabTract>0).ToArray();
        if(town.HouseholdCount!=count||town.HouseholdTarget!=count||plans.Count==0||urban.Length==0||
            urban.Any(h=>!town.Limits.Contains(h.Point)||!plans[h.parcel.LabTract].Ready||
                plans[h.parcel.LabTract].Released>=h.parcel.LabBuilt)||
            town.Homes.Any(h=>!map.Roads.Roads.ContainsKey(h.parcel.roadId)))
            throw new InvalidOperationException("Invalid street, release, city limit or household count.");
        Console.WriteLine($"Verified {plans.Count} plans, {urban.Length} suburban and {town.Homes.Count-urban.Length} rural houses after reload.");
    }

    public static void Run(Func<Order,bool,Snapshot> send)
    {
        static void Check(bool condition,string message)
        {
            if(!condition)throw new InvalidOperationException("Households | "+message);
        }
        JsonElement Page(string route,double x=0,double y=0)
        {
            using var data=JsonDocument.Parse(send(new(){action="directory",kind=route,x=x,y=y},true).detail);
            return data.RootElement.Clone();
        }
        string Stat(string route,string key)=>Page(route).GetProperty("stats").GetProperty(key).GetString();
        Snapshot Set(string route,double count,bool ok=true)=>
            send(new(){action="households",kind=Stat(route,"cityId"),value=count},ok);
        const string recipe="PCW21-PL-360183-50-50-50-50";
        var atlas=send(new(){action="worldpreview",kind="PL",seed=recipe,value=1},true);
        var seat=atlas.shapes.First(s=>s.color==2&&s.x>4000&&s.y>4000&&s.x<atlas.extent-4000&&s.y<atlas.extent-4000);
        var world=send(new(){action="new",kind="PL",seed=recipe,x=seat.x,y=seat.y,value=1,span=5000},true);
        Check(world.towns==0,"Creating a landscape should not found a city.");
        send(new(){action="town",x=seat.x,y=seat.y,startingHouseholds=10001},false);
        var started=send(new(){action="town",x=seat.x,y=seat.y,startingHouseholds=31},true);
        Check(started.towns==1&&started.roads>0&&started.population==31*3&&started.seconds==0,
            $"Unexpected starting count. {started.status} ({started.towns} towns, {started.roads} roads, {started.population} residents)");
        var first="area/"+Page("town",seat.x,seat.y).GetProperty("stats").GetProperty("cityId").GetString();
        Check(Stat(first,"canSetTarget")=="1","Offline player cannot change demand.");
        var second=Page("seats").GetProperty("rows").EnumerateArray().Select(r=>r.GetProperty("other").GetString()).First(key=>key!=first);
        var surveyed=Page(second);
        Check(!surveyed.GetProperty("developed").GetBoolean()&&!surveyed.GetProperty("stats").TryGetProperty("canSetTarget",out _),
            "A surveyed site must not offer growth controls.");
        send(new(){action="households",kind=second[5..],value=23},false);
        Set(first,-1,false);
        Set(first,100000,false);
        Set(first,2.5,false);
        send(new(){action="households",kind="missing",value=100},false);
        var held=Set(first,0);
        Check(held.population==started.population&&held.roads==started.roads&&Stat(first,"householdTarget")=="0",
            "Lowering the target removed homes or roads.");
        Set(first,59);
        var site=send(new(){action="directory",kind=second},true);
        var next=send(new(){action="town",x=site.cx,y=site.cy},true);
        Check(next.towns==2&&next.population==started.population&&next.seconds==started.seconds&&Stat(second,"householdTarget")=="0",
            "A zero-household city should start with access only, without advancing the first city.");
        Set(second,23);
        Check(Stat(first,"householdTarget")=="59"&&Stat(second,"householdTarget")=="23",
            "Targets must be independent for each placed city.");
        // Each household has three residents. Exclude unrelated farm families
        // from the city census so we can check both settlements independently.
        send(new(){action="autofarms",value=0},true);
        var saved=send(new(){action="save",name="Two targets"},true);
        Set(first,63);
        var restored=send(new(){action="load",name="Two targets"},true);
        Check(restored.population==saved.population&&restored.roads==saved.roads&&
            Stat(first,"householdTarget")=="59"&&Stat(second,"householdTarget")=="23","Targets did not survive reload.");
        bool Settled()=>Stat(first,"residents")=="177"&&Stat(second,"residents")=="69";
        void Verify(string stage)
        {
            Check(Settled()&&Stat(first,"householdTarget")=="59"&&Stat(second,"householdTarget")=="23",
                $"{stage} expected 59 and 23 households, saw {Stat(first,"residents")} and {Stat(second,"residents")} residents.");
        }
        for(int i=0;i<60&&!Settled();i++)
            send(new(){action="tick",dt=30,value=10},true);
        Verify("After growth");
        send(new(){action="tick",dt=120,value=10},true);
        Verify("After 120 more seconds");
        int TrafficBands()=>send(new(){action="view",layers="widening",cx=seat.x,cy=seat.y,span=1700},true)
            .shapes.Count(s=>s.color is 0x336e93 or 0xffc34b);
        int bands=TrafficBands();
        Check(bands>0,"No traffic readings for developed roads.");
        var complete=send(new(){action="save",name="Two completed cities"},true);
        Set(second,91);
        var reloaded=send(new(){action="load",name="Two completed cities"},true);
        Check(reloaded.seconds==complete.seconds&&reloaded.population==complete.population&&reloaded.roads==complete.roads,
            "Completed cities changed during save and reload.");
        Verify("After second reload");
        Check(TrafficBands()==bands,"A paused reload lost traffic readings.");
        send(new(){action="tick",dt=60,value=10},true);
        Verify("After another minute");
        Console.WriteLine($"Starting households, host controls, growth to 59 / 23 and both reloads passed. {started.status}");
    }
}
#endif
