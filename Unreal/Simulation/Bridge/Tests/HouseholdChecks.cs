#if COUNTY_BRIDGE_TESTS
using System.Text.Json;
using ProjectCounty.Foundation;
using Town=ProjectCounty.Foundation.TownSimulation.Town;
using Tract=ProjectCounty.Foundation.TownSimulation.Tract;

internal static class HouseholdChecks
{
    const string Recipe="PCW21-PL-360183-50-50-50-50";
    const double Review=.4;

    static void Check(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException("Households | "+message);
    }

    static IEnumerable<Shape> InlandSeats(Snapshot atlas)=>atlas.shapes.Where(s=>s.color==2&&
        s.x>4000&&s.y>4000&&s.x<atlas.extent-4000&&s.y<atlas.extent-4000);

    static bool Building(Tract q)=>q.Hold==null&&!q.Ready&&q.Opened>0&&q.RoadsLeft>0;

    static void CheckReleases(TerrainMap map)
    {
        foreach(var town in map.Towns.Towns.Values)
        {
            var plans=map.Towns.PlannedTracts(town).ToDictionary(q=>q.Id);
            foreach(var q in plans.Values)
            {
                Check(!q.Ready||q.RoadsLeft==0,$"{town.Name} N{q.Id} released with streets outstanding.");
                Check(q.Ready||q.District.homes==0,$"{town.Name} N{q.Id} reports homes before release.");
            }
            foreach(var home in town.Homes)
            {
                var lot=home.parcel;
                Check(map.Roads.Roads.ContainsKey(lot.roadId),$"{town.Name} house lost its access road.");
                if(lot.LabTract<=0)continue; // Rural frontage has its own access rules.
                Check(plans.TryGetValue(lot.LabTract,out var q)&&q.Ready&&q.Released<lot.LabBuilt,
                    $"{town.Name} house built in unfinished N{lot.LabTract} at review {lot.LabBuilt}.");
                Check(town.Limits.Contains(home.Point),$"{town.Name} limits excluded an occupied urban lot.");
            }
        }
    }

    // Include actual road IDs and opening dates so a re-survey with the same
    // number of streets cannot accidentally pass the round trip.
    static string[] Progress(TerrainMap map)=>map.Towns.Towns.Values.OrderBy(t=>t.Id)
        .SelectMany(t=>map.Towns.PlannedTracts(t).OrderBy(q=>q.Id).Select(q=>
            $"{t.Id}/{q.Id}/{q.Opened}/{q.Released}/{q.Hold}/{string.Join(',',q.Lines.Select(l=>l.builtId))}")).ToArray();

    static void LayerUpdates(TerrainMap map,Func<Order,Snapshot> send)
    {
        var center=map.Towns.Towns.Values.SelectMany(t=>t.Homes).OrderByDescending(h=>h.parcel.LabTract>0).First().Point;
        Snapshot View(int token,string layers="",double dx=0,bool optIn=true)=>
            send(new(){action="view",layerUpdates=optIn,layerBase=token,layers=layers,cx=center.X+dx,cy=center.Z,span=1400});
        static void Full(Snapshot frame,int previous,string reason)
        {
            Check(!frame.layerOnly&&frame.layerBase>0&&frame.layerBase!=previous&&frame.layerStart>0&&
                frame.layerStart<=frame.shapes.Count&&frame.shapes.Take(frame.layerStart).Any(s=>s.type=="road"),
                reason+" did not publish a fresh scene and base token.");
        }
        var scene=View(0);
        Full(scene,0,"Initial view");
        Check(scene.layerStart==scene.shapes.Count,"Overlay-free base has an unexpected suffix.");
        var progress=Progress(map);
        Snapshot Patch(string layers)
        {
            var result=View(scene.layerBase,layers);
            Check(result.layerOnly&&result.layerBase==scene.layerBase&&result.layerStart==scene.layerStart&&
                result.shapes.All(s=>s.type is "tint" or "stroke"),"Patch resent scene geometry for "+layers);
            Check(result.seconds==scene.seconds&&result.population==scene.population&&result.roads==scene.roads,
                "Overlay requests changed the simulation.");
            return result;
        }
        var roads=Patch("roadnet,ownership");
        Check(roads.shapes.Any(s=>s.type=="stroke")&&roads.analysis.Any(c=>c!=0),"Missing road strokes or title colors.");
        var lots=Patch("properties");
        int passes=1;
        while(lots.moreLayers&&passes<250){lots=Patch("properties");passes++;}
        Check(!lots.moreLayers&&lots.shapes.Any(s=>s.type=="tint")&&lots.analysis.Length==0,
            "Property preview failed to complete or retained title colors.");
        var clear=Patch("");
        Check(clear.shapes.Count==0&&clear.analysis.Length==0&&!clear.moreLayers&&Progress(map).SequenceEqual(progress),
            "Clearing layers left a stale overlay or changed construction.");

        var invalid=View(-1);
        Full(invalid,scene.layerBase,"Invalid token");
        var stale=View(scene.layerBase);
        Full(stale,invalid.layerBase,"Superseded token");
        var tick=send(new(){action="tick",layerUpdates=true,layerBase=stale.layerBase,dt=.1,value=1});
        Full(tick,stale.layerBase,"Simulation tick");
        var moved=View(tick.layerBase,dx:250);
        Full(moved,tick.layerBase,"Camera move");
        Check(moved.cx!=tick.cx,"Camera did not leave the original window.");
        var legacy=View(moved.layerBase,dx:250,optIn:false);
        Check(!legacy.layerOnly&&legacy.layerBase==0&&legacy.shapes.Any(s=>s.type=="road"),
            "A client without layer updates must always receive the full scene.");
        Console.WriteLine($"Overlay patches, property preview ({passes} passes) and full-scene fallbacks passed.");
    }

    public static void Scale(DirectoryInfo root,CountyController player,Func<Order,Snapshot> send)
    {
        const int target=5000;
        var seat=InlandSeats(send(new(){action="worldpreview",kind="PL",seed=Recipe,value=1})).ElementAt(1);
        send(new(){action="new",kind="PL",seed=Recipe,x=seat.x,y=seat.y,value=1,span=2600});
        var placed=send(new(){action="town",x=seat.x,y=seat.y,startingHouseholds=target});
        var map=player.Map;
        Town City()=>map.Towns.Towns.Values.Single();
        Check(placed.population==0&&placed.seconds==0&&City().HouseholdTarget==target&&City().Roads.Count==1,
            "A large target should start with access only.");
        var archive=new GameSaves(root.FullName);
        var timer=System.Diagnostics.Stopwatch.StartNew();
        double time=0;
        void RoundTrip(string stage)
        {
            var before=Progress(map);
            int occupants=City().HouseholdCount,roads=map.Roads.Roads.Count;
            var traffic=map.Towns.TrafficFor(City()).Where(r=>map.Roads.Roads.ContainsKey(r.Road)).ToArray();
            var state=new GameState{seconds=time,focusX=seat.x,focusZ=seat.y,range=2600,pitch=65,speed=0,resumeSpeed=10};
            archive.Write(map,null,state,stage);
            var stored=archive.Read(archive.List().Single(e=>e.Name==stage&&!e.Backup),map);
            player.Session.LoadSave(stored);
            Check(player.Session.Clock.Seconds==time&&City().HouseholdTarget==target&&City().HouseholdCount==occupants&&
                roads==map.Roads.Roads.Count&&Progress(map).SequenceEqual(before),stage+" changed construction on reload.");
            Check(map.Towns.TrafficFor(City()).SequenceEqual(traffic),stage+" lost traffic state.");
            CheckReleases(map);
            Console.WriteLine($"{stage} at {time:F1}s, {occupants} households, {roads} roads, {before.Length} neighborhoods.");
        }

        // Advance the unbudgeted scheduler one review at a time. Capturing the
        // entire terrain for every simulation tick would dominate this test.
        bool savedRoads=false,savedSales=false,parallel=false;
        for(int review=1;review<=600;review++)
        {
            var town=City();
            var opened=map.Towns.PlannedTracts(town).ToDictionary(q=>q.Id,q=>q.Opened);
            time=review*Review;
            map.Towns.Advance(time,player.Session.WaterCover);
            CheckReleases(map);
            var plans=map.Towns.PlannedTracts(town).ToArray();
            parallel|=plans.Count(q=>q.Opened>opened.GetValueOrDefault(q.Id))>=2;
            if(!plans.Any(Building))continue;
            if(!savedRoads)
            {
                RoundTrip("Roads under construction");
                savedRoads=true;
            }
            else if(!savedSales&&town.Homes.Any(h=>h.parcel.LabTract>0))
            {
                RoundTrip("Occupied and building");
                savedSales=true;
            }
            else if(savedSales&&parallel&&town.HouseholdCount>=300)
            {
                RoundTrip("Parallel neighborhoods");
                Console.WriteLine($"Parallel growth verified toward {target} households in {timer.Elapsed.TotalSeconds:F1}s.");
                return;
            }
        }
        throw new InvalidOperationException($"Scale reached {City().HouseholdCount} households. "+
            $"Roads saved {savedRoads}, occupied and constructing {savedSales}, parallel crews {parallel}. {City().LastDecision.reason}");
    }

    public static void Run(CountyController player,Func<Order,bool,Snapshot> send)
    {
        JsonElement Page(string route,double x=0,double y=0)
        {
            using var data=JsonDocument.Parse(send(new(){action="directory",kind=route,x=x,y=y},true).detail);
            return data.RootElement.Clone();
        }
        string Stat(string route,string key)=>Page(route).GetProperty("stats").GetProperty(key).GetString();
        Snapshot Set(string route,double count,bool ok=true)=>
            send(new(){action="households",kind=Stat(route,"cityId"),value=count},ok);
        Snapshot Tick(double seconds,int speed=10)
        {
            var result=send(new(){action="tick",dt=seconds,value=speed,grid=17},true);
            CheckReleases(player.Map);
            return result;
        }

        var seat=InlandSeats(send(new(){action="worldpreview",kind="PL",seed=Recipe,value=1},true)).First();
        var world=send(new(){action="new",kind="PL",seed=Recipe,x=seat.x,y=seat.y,value=1,span=1700},true);
        Check(world.towns==0,"Creating a landscape should not found a city.");
        send(new(){action="autofarms",value=0},true);
        send(new(){action="town",x=seat.x,y=seat.y,startingHouseholds=-1},false);
        send(new(){action="town",x=seat.x,y=seat.y,startingHouseholds=100000},false);
        var running=Tick(.2,3);
        var started=send(new(){action="town",x=seat.x,y=seat.y,startingHouseholds=31,speed=3},true);
        Check(started.towns==1&&started.roads>0&&started.population==0&&started.seconds==running.seconds&&
            player.Session.SimulationSpeed==3,"Founding a city should preserve speed and time and start empty.");
        var first="area/"+Page("town",seat.x,seat.y).GetProperty("stats").GetProperty("cityId").GetString();
        Check(Stat(first,"canSetTarget")=="1"&&Stat(first,"householdTarget")=="31","Invalid initial target.");
        var second=Page("seats").GetProperty("rows").EnumerateArray().Select(r=>r.GetProperty("other").GetString()).First(key=>key!=first);
        var surveyed=Page(second);
        Check(!surveyed.GetProperty("developed").GetBoolean()&&!surveyed.GetProperty("stats").TryGetProperty("canSetTarget",out _),
            "A surveyed site must not offer growth controls.");
        send(new(){action="households",kind=second[5..],value=23},false);
        Set(first,-1,false);
        Set(first,100000,false);
        Set(first,2.5,false);
        send(new(){action="households",kind="missing",value=100},false);
        Set(first,59);
        var site=send(new(){action="directory",kind=second},true);
        var next=send(new(){action="town",x=site.cx,y=site.cy},true);
        Check(next.towns==2&&next.population==0&&next.seconds==started.seconds&&Stat(second,"householdTarget")=="0",
            "A zero-target city should start with access only, without advancing the first city.");
        Set(second,23);
        Check(Stat(first,"householdTarget")=="59"&&Stat(second,"householdTarget")=="23",
            "Targets must be independent for each placed city.");

        bool HasConstruction()=>player.Map.Towns.Towns.Values.Any(t=>player.Map.Towns.PlannedTracts(t).Any(Building));
        for(int i=0;i<80&&!HasConstruction();i++)Tick(Review);
        Check(HasConstruction(),"No active street construction observed.");
        var plans=Progress(player.Map);
        var saved=send(new(){action="save",name="Two targets",speed=10,resumeSpeed=10},true);
        Set(first,63);
        var restored=send(new(){action="load",name="Two targets"},true);
        Check(restored.population==saved.population&&restored.roads==saved.roads&&restored.speed==10&&
            restored.seconds==saved.seconds&&HasConstruction()&&Progress(player.Map).SequenceEqual(plans)&&
            Stat(first,"householdTarget")=="59"&&Stat(second,"householdTarget")=="23","Mid-construction reload changed the cities.");
        CheckReleases(player.Map);
        bool Settled()=>Stat(first,"residents")=="177"&&Stat(second,"residents")=="69";
        void Verify(string stage)
        {
            Check(Settled()&&Stat(first,"householdTarget")=="59"&&Stat(second,"householdTarget")=="23",
                $"{stage} expected 59 and 23 households, saw {Stat(first,"residents")} and {Stat(second,"residents")} residents.");
        }
        for(int i=0;i<60&&!Settled();i++)Tick(30);
        Verify("After growth");
        Tick(120);
        Verify("After 120 more seconds");
        int TrafficBands()=>send(new(){action="view",layers="widening",cx=seat.x,cy=seat.y,span=1700},true)
            .shapes.Count(s=>s.color is 0x336e93 or 0xffc34b);
        int bands=TrafficBands();
        Check(bands>0,"No traffic readings for developed roads.");
        var complete=send(new(){action="save",name="Two completed cities"},true);
        var held=Set(first,0);
        Check(held.population==complete.population&&held.roads==complete.roads&&Stat(first,"householdTarget")=="0",
            "Lowering the target removed homes or roads.");
        Set(second,91);
        var reloaded=send(new(){action="load",name="Two completed cities"},true);
        Check(reloaded.seconds==complete.seconds&&reloaded.population==complete.population&&reloaded.roads==complete.roads,
            "Completed cities changed during save and reload.");
        Verify("After second reload");
        Check(TrafficBands()==bands,"A paused reload lost traffic readings.");
        LayerUpdates(player.Map,order=>send(order,true));
        Tick(60);
        Verify("After another minute");
        Console.WriteLine("Empty placement, retained speed, road release, 59 / 23 households and both reloads passed.");
    }
}
#endif
