using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using ProjectCounty.Foundation;
using UnityEditor;
using Debug=UnityEngine.Debug;

public static class WorldGenerationCheck
{
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("World generation: "+message);
    }

    // Changing this fixture changes the meaning of a shared seed. Add a new
    // version and keep the old generator for existing saves instead.
    internal static uint Fingerprint(WorldAtlas atlas)
    {
        uint h=2166136261u;
        unchecked
        {
            for(int i=0;i<atlas.Water.Length;i++)
            {
                h=(h^(uint)BitConverter.SingleToInt32Bits(atlas.Ground[i]))*16777619u;
                h=(h^(uint)BitConverter.SingleToInt32Bits(atlas.Surface[i]))*16777619u;
                h=(h^(uint)(atlas.Water[i]|atlas.Fertility[i]<<8|atlas.Forest[i]<<16))*16777619u;
            }
        }
        return h;
    }

    static uint ShoreHash(GeneratedWorld world)
    {
        uint h=2166136261u;
        foreach(byte value in world.Shores.Distance)h=unchecked((h^value)*16777619u);
        return h;
    }

    static void VerifyBends(GeneratedWorld world)
    {
        // Same reach as the overhead captures. Follow a 28 km run through
        // two switchbacks. A diagonal cell pinch or dry gap fails this check.
        double spacing=world.CellSize;
        int previousFirst=-1,previousLast=-1;
        for(int a=-18*16;a<=18*16;a++)
        {
            double x=(1812.5+a/16.0)*spacing;
            int first=-1,last=-1;
            for(int b=0;b<=16*32;b++)
            {
                double z=(878.5+b/32.0)*spacing;
                if(world.Shores.Signed(x,z)<0)continue;
                if(first<0)first=b;
                else Require(b==last+1,"gap inside the channel");
                last=b;
                Require(world.Fertility(x,z)<0,"soil in a curved channel");
            }
            Require(first>=0&&last-first>=14,"dry or pinched bend at cross-section "+a);
            Require(previousLast<0||previousLast>=first&&previousFirst<=last,"disconnected bend at cross-section "+a);
            previousFirst=first;
            previousLast=last;
        }
        uint signature=ShoreHash(world);
        Require(signature==0x2354dcc0u,"PCW3 shoreline fingerprint changed to "+signature.ToString("X8"));
        Debug.Log("Verified switchbacks and shoreline fingerprint "+signature.ToString("X8"));
    }

    [MenuItem("Project County/Verify Generated Worlds")]
    public static void Verify()
    {
        RegionalLandformCheck.Verify();
        ProgressiveTileCheck.Verify();
        ValleyCheck.Verify();
        RiverProfileCheck.Verify();
        MountainRiverCheck.Verify();
        GroundCoverCheck.Verify();
        ForestEditCheck.Verify();
        ForestCheck.Verify();
        ShoreCheck.Verify();
        TerrainControlsCheck.Verify();
        TerrainStreamCheck.Verify();
        TerrainReplayCheck.Verify();
        Require(TerrainTiles.MapViewBlend(6000,90)==0&&TerrainTiles.MapViewBlend(185000,18)==0&&
            TerrainTiles.MapViewBlend(200000,90)==1,"atlas tint visible in a local or shallow view");
        Require(!WorldRecipe.TryParse("PCW8-PL-000000-50-50-50-50-08",out _)&&
            !WorldRecipe.TryParse("PCW1-MT-000000-50-50-50-20-08",out _)&&
            !WorldRecipe.TryParse("PCW1-CO-000000-50-50-50-50-17",out _),"invalid code accepted");
        VerifyStates();
        VerifyLargeSurvey();
        AutomaticSurveyCheck.Verify();
        SettlementSurveyCheck.Verify();
        CityBoundaryCheck.Verify();
        BoundaryGeometryCheck.Verify();
        string code="PCW6-RV-004812-84-36-67-50-11";
        Require(WorldRecipe.TryParse(code,out var recipe)&&recipe.Code==code&&recipe.version==6,
            "lost the PCW6 settlement survey or leading zeros");
        var world=GeneratedWorld.Generate(recipe);
        VerifyPreviousSurvey(world);
        VerifyNewScale(world);
        var standard=GeneratedWorld.Generate(new WorldRecipe{version=6,type="RV",seed=4812,counties=11});
        Check(world);
        int same=0,total=0;
        for(int z=0;z<WorldAtlas.Size;z+=19)
        for(int x=0;x<WorldAtlas.Size;x+=21)
        {
            if(standard.CountyAt(x,z)==world.CountyAt(x,z))same++;
            total++;
        }
        Require(same>total*.985,"terrain sliders rearranged counties");
        var dry=new TerrainMap(world:world,manualRoadsOnly:true);
        var path=Path.Combine(Path.GetTempPath(),"County-world-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            var start=world.Start;
            float initial=dry.Height(start);
            dry.BeginStroke();
            dry.Dab(start,150,.75f,.14f,BrushMode.Raise,0);
            dry.EndStroke();
            Require(dry.Height(start)>initial,"local sculpt failed");
            dry.Save(path);
            var restored=new TerrainMap();
            float classic=restored.Height(start);
            restored.Load(path);
            Compare(dry,restored);
            var legacy=new TerrainMap();
            legacy.Save(path);
            restored.Load(path);
            Require(!restored.IsProcedural&&restored.Height(start)==classic,"legacy load retained generated tiles");

            VerifyNetwork(dry,restored);
            Debug.Log("Seeded save, legacy load and network terrain replication passed.");
        }
        finally {if(File.Exists(path))File.Delete(path);}

        foreach(int version in new[]{6,7})
        foreach(string type in new[]{"CO","PL","MT","RH","GL","AR","MX"})
        {
            var r=new WorldRecipe{version=version,type=type,counties=type=="AR"?16:type=="PL"?4:8,hills=type=="MT"?100:50};
            var sample=GeneratedWorld.Generate(r);
            Check(sample);
            if(type=="PL")SurveyCheck.GrowNeighbors(sample);
            if(type=="CO")
            {
                SurveyCheck.FoundCity(sample);
                if(version==6)VerifyCoast(sample);
                HeadwaterCheck.Verify(sample);
            }
            if(type=="MT")
            {
                if(version==6)VerifySlopes(sample);
                HeadwaterCheck.VerifyDenseMountains(version);
            }
        }
        Debug.Log("Procedural worlds verified for all eight landscapes, shorelines, spawn, soil and county coverage.");
    }

    [MenuItem("Project County/Verify 500-mile World")]
    public static void VerifyScale()
    {
        Require(WorldRecipe.TryParse("PCW6-RV-004812-84-36-67-50-11",out var recipe),"lost PCW6 code");
        VerifyNewScale(GeneratedWorld.Generate(recipe));
    }

    static void VerifyNewScale(GeneratedWorld legacy)
    {
        const string code="PCW7-RV-004812-84-36-67-50-11";
        Require(WorldRecipe.TryParse(code,out var recipe)&&recipe.Code==code&&recipe.version==7,
            "lost the PCW7 survey or leading zeros");
        var preview=GeneratedWorld.Generate(recipe);
        Require(legacy.ExtentMetres==1609344&&legacy.Recipe.ExtentMiles==1000&&
            preview.ExtentMetres==804672&&recipe.ExtentMiles==500&&preview.CellSize*WorldAtlas.Size==804672,
            "incorrect physical scale");
        Require(Fingerprint(preview.Atlas)==Fingerprint(legacy.Atlas)&&ShoreHash(preview)==ShoreHash(legacy),
            "changing scale moved a watershed or changed the soil");
        HeadwaterCheck.CompareScale(legacy.Shores.Streams,preview.Shores.Streams);
        Check(preview);
        var map=new TerrainMap(world:preview,manualRoadsOnly:true);
        var replay=new TerrainMap(world:GeneratedWorld.Generate(recipe),manualRoadsOnly:true);
        Require(map.ExtentMetres==804672&&map.StartingPoint.Equals(replay.StartingPoint),
            "inconsistent starting point or map extent");
        Compare(map,replay);
        LandSuitabilityCheck.VerifyScale(legacy,map);
        GameSaveCheck.VerifyScale(legacy,preview);
        Debug.Log("Verified PCW7 replay, 250,000 square miles, watershed, settlements and survey.");
    }

    [MenuItem("Project County/Verify State Survey")]
    public static void VerifyStates()
    {
        const string code="PCW8-RV-004812-84-36-67-50-11-03";
        Require(WorldRecipe.TryParse(code,out var recipe)&&recipe.Code==code&&recipe.states==3&&recipe.counties==11,
            "state and county counts must round trip in new world codes");
        Require(WorldRecipe.TryParse(code+"-U-R",out var full)&&full.Code==code+"-U-R"&&
            !WorldRecipe.TryParse("PCW7-RV-004812-84-36-67-50-11-03",out _)&&
            !WorldRecipe.TryParse("PCW8-RV-004812-84-36-67-50-11-01",out _)&&
            !WorldRecipe.TryParse("PCW8-RV-004812-84-36-67-50-11-05",out _),"invalid state count or code suffix");

        var original=GeneratedWorld.Generate(recipe);
        Check(original);
        Require(original.States.Areas[0].Name=="Marquette"&&original.Counties.Find("county-0").Name=="Mason County"&&
            original.Counties.Find("city-0").Name=="Ridgemont","a PCW8 state, county or seat was renamed");
        var map=new TerrainMap(world:original,manualRoadsOnly:true);
        var path=Path.Combine(Path.GetTempPath(),"County-states-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            map.Save(path);
            var restored=new TerrainMap();
            restored.Load(path);
            Compare(map,restored);
            CompareStates(original,restored.World);
            VerifyPartition(restored.World);
        }
        finally {if(File.Exists(path))File.Delete(path);}

        var sparse=recipe.Copy();
        sparse.counties=4;
        var fewer=GeneratedWorld.Generate(sparse);
        Check(fewer);
        CompareStates(original,fewer);
        var pair=recipe.Copy();
        pair.states=2;
        var alternate=GeneratedWorld.Generate(pair);
        Check(alternate);
        CompareTerrain(map,new TerrainMap(world:alternate,manualRoadsOnly:true));
        Check(GeneratedWorld.Generate(new WorldRecipe{version=10,type="MT",hills=100,counties=4}));
        Check(GeneratedWorld.Generate(new WorldRecipe{version=10,type="AR",counties=16}));
        Debug.Log("State surveys passed for river valleys, mountains and islands, including county changes and save replay.");
    }

    [MenuItem("Project County/Verify 300 Counties")]
    public static void VerifyLargeSurvey()
    {
        Require(new WorldRecipe{version=10}.Code=="PCW10-CO-360183-50-50-50-50-08-04","PCW10 default changed");
        for(int v=1;v<=8;v++)
        {
            string prefix=$"PCW{v}-PL-360183-50-50-50-50-",suffix=v==8?"-04":"";
            string old=prefix+"16"+suffix;
            Require(WorldRecipe.TryParse(old,out var prior)&&prior.Code==old&&prior.counties==16&&
                !WorldRecipe.TryParse(prefix+"17"+suffix,out _),"legacy county range changed in "+old);
        }
        VerifyDenseCode(9);
        VerifyDenseCode(10);
    }

    static void VerifyDenseCode(int version)
    {
        string prefix=$"PCW{version}-PL-360183-50-50-50-50-";
        string code=prefix+"300-04";
        foreach(int n in new[]{4,8,16,17,99,100,254,255,256,299,300})
        {
            string full=prefix+$"{n:D2}-04-U-R";
            Require(WorldRecipe.TryParse(full,out var parsed)&&parsed.counties==n&&parsed.Code==full,
                "incorrect county count or options in "+full);
        }
        Require(WorldRecipe.TryParse(code,out var recipe)&&recipe.Code==code&&recipe.counties==300&&
            !WorldRecipe.TryParse(prefix+"03-02",out _)&&!WorldRecipe.TryParse(prefix+"301-04",out _)&&
            !WorldRecipe.TryParse(prefix+"300",out _),"invalid county limits or state field in "+code);
        var states=Names(PlaceNames.States,200);
        var counties=Names(PlaceNames.Counties,1000," County");
        var cities=Names(PlaceNames.Cities,2500);
        static HashSet<string> Names(IReadOnlyList<string> names,int expected,string suffix="")
        {
            Require(names.Count==expected,"unexpected number of place names, expected "+expected);
            var unique=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string name in names)
                Require(!string.IsNullOrWhiteSpace(name)&&name.Trim()==name&&name.EndsWith(suffix,StringComparison.Ordinal)&&
                    name.Length<=80&&unique.Add(name),"invalid or duplicate place name: "+name);
            return unique;
        }

        try
        {
            GeneratedWorld.Generate(recipe,new CancellationToken(true));
            throw new InvalidOperationException("A cancelled county preview finished generation.");
        }
        catch(OperationCanceledException){}
        long before=GC.GetTotalMemory(true);
        var timer=Stopwatch.StartNew();
        var preview=GeneratedWorld.Generate(recipe);
        timer.Stop();
        long retained=GC.GetTotalMemory(true)-before;
        Debug.Log($"PCW{version} 300 counties generated in {timer.Elapsed.TotalSeconds:F2}s, managed heap delta {retained/1048576.0:F1} MiB.");
        Check(preview);
        Require(preview.Counties.Find("county-255").Name=="Rockbridge County"&&
            preview.Counties.Find("city-255").Name=="Freedom"&&
            preview.Counties.Find("county-256").Name=="Hocking County"&&
            preview.Counties.Find("city-256").Name=="Sunset"&&
            preview.States.StateFor(preview.Counties.Find("county-256")).Name=="Superior",
            $"PCW{version} names changed across the 255/256 boundary");
        foreach(var state in preview.States.Areas)
            Require(states.Remove(state.Name),"unknown or reused state name: "+state.Name);
        foreach(var area in preview.Counties.Areas)
            Require((area.IsCity?cities:counties).Remove(area.Name),"unknown or reused place name: "+area.Name);
        var sparse=recipe.Copy();
        sparse.counties=8;
        CompareStates(preview,GeneratedWorld.Generate(sparse));
        var map=new TerrainMap(world:preview,manualRoadsOnly:true);
        VerifyCountyPicks(map);
        // One claimed seat and one free seat on opposite sides of the old
        // byte limit. Both must retain their own residents after restoration.
        using(var session=new TerrainSession(map))
        {
            foreach(int index in new[]{255,256})
            {
                var seat=map.Jurisdictions.Find("city-"+index);
                Require(SurveyCheck.Street(session,seat.Label,225,out var road)&&session.BuildRoad(road)&&
                    session.PlaceTown(seat.Label),"could not found "+seat.Id);
            }
            var town=map.Towns.InArea("city-255");
            Require(town!=null&&session.ManageCity(town.Id,MunicipalAction.Claim,town.MunicipalRevision),
                "could not claim the first seat");
        }

        var restored=GameSaveCheck.RestoreSurvey(map,preview.Counties.Find("city-256"));
        VerifyReplay(restored);
        var remote=new TerrainMap();
        using var host=new TerrainSession(restored);
        using var guest=new TerrainSession(remote);
        host.SetSimulationSpeed(0);
        host.Host(0);
        guest.Join("127.0.0.1",host.Port);
        timer.Restart();
        while(!guest.Ready&&timer.ElapsedMilliseconds<60000)
        {host.Pump();guest.Pump();Thread.Sleep(10);}
        Require(guest.Ready,"300 county join failed: "+guest.Status);
        VerifyReplay(remote);
        Require(!guest.CanManageCity(remote.Towns.InArea("city-255"))&&guest.CanManageCity(remote.Towns.InArea("city-256")),
            "joining a large survey mixed up authority for the neighboring IDs");
        Debug.Log($"PCW{version} 300 counties passed preview, founding, seat claims, save/load and multiplayer.");

        void VerifyReplay(TerrainMap copy)
        {
            VerifySurveyReplay(map,copy);
            for(int i=255;i<=256;i++)
            {
                var town=copy.Towns.InArea("city-"+i);
                Require(town!=null&&town.Claimed==(i==255)&&town.Residents>0&&
                    town.ResidentsByCounty.TryGetValue("county-"+i,out int residents)&&residents==town.Residents,
                    "wrong claim or resident ownership for city-"+i);
            }
        }
    }

    internal static void VerifySurveyReplay(TerrainMap map,TerrainMap copy)
    {
        Compare(map,copy);
        CompareStates(map.World,copy.World);
        VerifyCountyPicks(copy);
    }

    static void VerifyCountyPicks(TerrainMap map)
    {
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<map.World.Recipe.counties;i++)
        {
            var county=map.Jurisdictions.Find("county-"+i);
            var seat=map.Jurisdictions.SeatOf(county);
            Require(county!=null&&names.Add(county.Name)&&seat!=null&&seat.Id=="city-"+i&&
                seat.IsCountySeat&&seat.CountyId==county.Id,"wrong name or seat for county-"+i);
            var p=seat.Label;
            int x=(int)(p.X/map.World.CellSize),z=(int)(p.Z/map.World.CellSize);
            Require(map.World.CountyAt(x,z)==i&&map.Jurisdictions.CountyAt(p)==county&&
                map.Jurisdictions.CountyAt(county.Label)==county&&map.Jurisdictions.CityAt(p)==seat&&
                map.World.States.StateAt(p)==map.World.States.StateFor(county),
                "county ownership or selection mismatch for "+county.Id);
        }
    }

    static void CompareStates(GeneratedWorld a,GeneratedWorld b)
    {
        Require(a.States.Areas.Count==b.States.Areas.Count,"state count changed");
        foreach(var state in a.States.Areas)
        {
            var copy=b.States.Areas[state.Index];
            Require(copy.Id==state.Id&&copy.Name==state.Name&&copy.Label.Equals(state.Label)&&
                copy.LandSquareMiles==state.LandSquareMiles&&copy.WaterSquareMiles==state.WaterSquareMiles&&
                copy.Perimeter.Count==state.Perimeter.Count,"state identity, area or border changed: "+state.Name);
            for(int i=0;i<state.Perimeter.Count;i++)
                Require(copy.Perimeter[i].Equals(state.Perimeter[i]),"state line moved during county subdivision or replay");
        }
    }

    static void VerifyPartition(GeneratedWorld world)
    {
        var survey=world.States;
        int count=world.Recipe.states;
        Require(survey!=null&&survey.Areas.Count==count,"wrong number of states");
        Require(Math.Abs(survey.LandSquareMiles+survey.WaterSquareMiles-250000)<.000001,
            "state surveys do not cover the nation");
        var ids=new HashSet<string>();
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var counties=new int[count];
        var area=new double[count];
        var owner=new int[world.Recipe.counties];
        for(int i=0;i<owner.Length;i++)
        {
            var county=world.Counties.Find("county-"+i);
            var state=survey.StateFor(county);
            Require(state!=null&&survey.StateAt(county.Label)==state&&
                survey.StateFor(world.Counties.SeatOf(county))==state,"missing state or seat for "+county.Name);
            // Check both endpoints and the middle of every signed border.
            // A county can share a state line but it cannot cross one.
            foreach(int edge in county.Ring)
            {
                var border=world.Counties.BorderPoints(Math.Abs(edge)-1);
                Require(state.Contains(border[0].Point)&&state.Contains(border[^1].Point)&&
                    state.Contains(border[border.Count/2].Point),"county crosses a state border: "+county.Name);
            }
            owner[i]=state.Index;
            counties[state.Index]++;
            area[state.Index]+=county.SquareMiles;
        }
        foreach(var city in world.Counties.Areas)
        {
            if(!city.IsCity)continue;
            var state=survey.StateFor(world.Counties.Find(city.CountyId));
            Require(state!=null&&survey.StateFor(city)==state&&survey.StateAt(city.Label)==state,
                "settlement and county disagree on state: "+city.Name);
        }

        // Match every atlas cell, including islands and open water, against
        // its county's parent. Recount fractional water coverage independently.
        const int n=WorldAtlas.Size;
        var land=new long[count];
        var water=new long[count];
        var countyLand=new long[owner.Length];
        for(int z=0;z<n;z++)
        for(int x=0;x<n;x++)
        {
            int id=world.StateAt(x,z);
            int county=world.CountyAt(x,z);
            if(id<0||id>=count||id!=owner[county])
                throw new InvalidOperationException($"State and county diverge at {x}, {z} in {world.Recipe.Code}.");
            int wet=world.Shores.Coverage(z*n+x);
            water[id]+=wet;
            land[id]+=255-wet;
            countyLand[county]+=255-wet;
        }
        double unitArea=Math.Pow(world.Recipe.ExtentMiles/(double)n,2)/255;
        foreach(var state in survey.Areas)
        {
            int i=state.Index;
            Require(survey.Areas[i]==state&&!string.IsNullOrWhiteSpace(state.Id)&&ids.Add(state.Id)&&
                !string.IsNullOrWhiteSpace(state.Name)&&names.Add(state.Name)&&survey.StateAt(state.Label)==state,
                "state has no unique identity or misplaced label");
            Require(counties[i]>0&&state.CountyCount==counties[i]&&land[i]>0&&
                Math.Abs(state.LandSquareMiles-land[i]*unitArea)<.000001&&
                Math.Abs(state.WaterSquareMiles-water[i]*unitArea)<.000001,"incorrect totals for "+state.Name);
            var ring=state.Perimeter;
            Require(ring.Count>=4&&ring[0].Equals(ring[^1]),"open state perimeter");
            double twiceArea=0;
            for(int k=1;k<ring.Count;k++)
                twiceArea+=ring[k-1].X*ring[k].Z-ring[k].X*ring[k-1].Z;
            Require(Math.Abs(Math.Abs(twiceArea)*.5/(1609.344*1609.344)-area[i])<.001,
                "county geometry does not fill "+state.Name);
        }
        if(world.Recipe.AutomaticSurvey)AutomaticSurveyCheck.CheckAreas(world,countyLand,unitArea);
    }

    static void VerifyPreviousSurvey(GeneratedWorld current)
    {
        Require(WorldRecipe.TryParse("PCW5-RV-004812-84-36-67-50-11",out var recipe),"lost PCW5 code");
        var old=GeneratedWorld.Generate(recipe);
        Check(old);
        Require(Fingerprint(old.Atlas)==Fingerprint(current.Atlas)&&ShoreHash(old)==ShoreHash(current)&&
            HeadwaterCheck.Fingerprint(old.Shores.Streams)==HeadwaterCheck.Fingerprint(current.Shores.Streams),
            "settlement distribution changed the PCW5 landscape");
        for(int i=0;i<recipe.counties;i++)
        {
            var a=old.Counties.Find("county-"+i);
            var b=current.Counties.Find(a.Id);
            Require(b!=null&&a.Name==b.Name&&a.Perimeter.Count==b.Perimeter.Count,"county changed: "+a.Id);
            for(int j=0;j<a.Perimeter.Count;j++)
                Require(a.Perimeter[j].X==b.Perimeter[j].X&&a.Perimeter[j].Z==b.Perimeter[j].Z,
                    "settlement distribution moved a county boundary");
        }
        for(int z=0;z<WorldAtlas.Size;z++)
        for(int x=0;x<WorldAtlas.Size;x++)
            if(old.CountyAt(x,z)!=current.CountyAt(x,z))
                throw new InvalidOperationException($"County survey changed at cell {x}, {z}.");
        Debug.Log("PCW5 and PCW6 share terrain, waterways, county boundaries and county ownership.");
    }

    static void VerifyCoast(GeneratedWorld world)
    {
        Require(WorldRecipe.TryParse("PCW3-CO-360183-50-50-50-50-08",out var code),"lost PCW3 code");
        var legacy=GeneratedWorld.Generate(code);
        Check(legacy);
        VerifyBends(legacy);
        VerifyHighlands(legacy);
        Require(world.Atlas.Alpine&&!legacy.Atlas.Alpine,"incorrect mountain generation version");
        for(int i=0;i<world.Atlas.Water.Length;i++)
            Require(world.Atlas.Water[i]==legacy.Atlas.Water[i],"changed the original drainage survey");
        Require(WorldRecipe.TryParse("PCW4-CO-360183-50-50-50-50-08",out var original),"lost PCW4 code");
        var pcw4=GeneratedWorld.Generate(original);
        Check(pcw4);
        for(int z=0;z<WorldAtlas.Size;z+=13)
        for(int x=0;x<WorldAtlas.Size;x+=13)
            Require(pcw4.CountyAt(x,z)==legacy.CountyAt(x,z),"PCW4 moved a county boundary");
        Require(Fingerprint(pcw4.Atlas)==Fingerprint(world.Atlas),"new borders changed terrain");
        Require(Fingerprint(world.Atlas)==0xea0c96e0u,"PCW4 coastal atlas fingerprint changed");

        var high=world.Recipe.Copy();
        high.hills=100;
        var highest=GeneratedWorld.Generate(high);
        var ground=highest.Atlas.Ground;
        int peak=0;
        for(int i=1;i<ground.Length;i++)if(ground[i]>ground[peak])peak=i;
        Require(ground[peak]==WorldAtlas.PeakLimit,"alpine terrain cannot reach the maximum height");
        const int n=WorldAtlas.Size;
        double cell=highest.CellSize;
        var summit=new MapPoint((peak%n+.5)*cell,(peak/n+.5)*cell);
        float height=new TerrainMap(world:highest).Height(summit);
        Require(height>32000&&height<=WorldAtlas.PeakLimit,"streamed alpine summit is outside limits");
    }

    static void VerifySlopes(GeneratedWorld world)
    {
        // Use physical neighbour spacing, independent of shading, camera or LOD.
        // Compare the steep fraction within the highlands so merely lowering
        // all peaks or hiding cliffs with grass cannot satisfy the test.
        static double SteepFraction(WorldAtlas atlas)
        {
            const int n=WorldAtlas.Size;
            double rise=2*atlas.CellSize*Math.Tan(35*Math.PI/180);
            int mountains=0,steep=0;
            var h=atlas.Surface;
            for(int z=1;z<n-1;z++)
            for(int x=1,i=z*n+1;x<n-1;x++,i++)
            {
                if(h[i]<10000||atlas.Water[i]!=0)continue;
                mountains++;
                float dx=h[i+1]-h[i-1],dz=h[i+n]-h[i-n];
                if(dx*dx+dz*dz>rise*rise)steep++;
            }
            Require(mountains>100000&&steep>0,"lost mountain relief at maximum Hills");
            return (double)steep/mountains;
        }
        var old=world.Recipe.Copy();
        old.version=3;
        double before=SteepFraction(WorldAtlas.Generate(old));
        double after=SteepFraction(world.Atlas);
        Require(after<before*.7,"max Hills still produces abrupt mountain slopes");
        Debug.Log($"Mountains at maximum Hills, highland slopes over 35 degrees: PCW3 {before:P1}, PCW4 {after:P1}.");
    }

    static void VerifyHighlands(GeneratedWorld world)
    {
        Require(WorldRecipe.TryParse("PCW1-CO-360183-50-50-50-50-08",out var recipe),"legacy code no longer loads");
        var previous=GeneratedWorld.Generate(recipe);
        var old=previous.Atlas;
        var current=world.Atlas;
        uint signature=Fingerprint(old);
        Require(signature==0xfe530950u,"PCW1 atlas fingerprint changed to "+signature.ToString("X"));
        Require(WorldRecipe.TryParse("PCW2-CO-360183-50-50-50-50-08",out var tall),"lost PCW2 code");
        var pcw2=GeneratedWorld.Generate(tall);
        Require(pcw2.Shores==null&&previous.Shores==null,"legacy world used smooth shoreline geometry");
        Check(pcw2);
        Check(previous);
        Require(Fingerprint(pcw2.Atlas)==0xcddb73bau,"PCW2 atlas fingerprint changed");
        Require(Fingerprint(current)==0xcddb73bau,"shore smoothing changed the underlying drainage");
        int peak=0;
        for(int i=0;i<old.Ground.Length;i++)
        {
            if(old.Ground[i]>old.Ground[peak])peak=i;
            Require(old.Water[i]==current.Water[i],"relief moved a water feature");
            if(old.Surface[i]<=600)Require(current.Ground[i]==old.Ground[i],"relief changed a lowland");
            if(current.Water[i]!=0)Require(current.Ground[i]<current.Surface[i],"raised bed above water");
        }
        Require(current.Ground[peak]==old.Ground[peak]*10&&current.Ground[peak]>30000,"summit was not lifted tenfold");
        for(int z=0;z<WorldAtlas.Size;z+=13)
        for(int x=0;x<WorldAtlas.Size;x+=13)
            Require(world.CountyAt(x,z)==previous.CountyAt(x,z),"relief moved a county line");
        var high=world.Recipe.Copy();
        high.hills=100;
        var highWorld=GeneratedWorld.Generate(high);
        Require(highWorld.Atlas.Ground[peak]==36000,"highest terrain setting cannot reach the new limit");
        const int n=WorldAtlas.Size;
        double cell=highWorld.CellSize;
        var point=new MapPoint((peak%n+.5)*cell,(peak/n+.5)*cell);
        var map=new TerrainMap(world:highWorld);
        float height=map.Height(point);
        Require(height>32000&&height<=WorldAtlas.PeakLimit,"streamed geometry lost the summit");
        Debug.Log($"Peak check passed. PCW1 {old.Ground[peak]} m, PCW2 {current.Ground[peak]} m, maximum {height} m on mesh.");
    }

    static void VerifyNetwork(TerrainMap original,TerrainMap replica)
    {
        using var host=new TerrainSession(original);
        using var guest=new TerrainSession(replica);
        host.Host(0);
        guest.Join("127.0.0.1",host.Port);
        var timer=Stopwatch.StartNew();
        while(!guest.Ready&&timer.ElapsedMilliseconds<30000)
        {host.Pump();guest.Pump();Thread.Sleep(10);}
        Require(guest.Ready,"world join failed: "+guest.Status);
        Compare(original,replica);
    }

    internal static void VerifyProgressiveReplay(TerrainMap map)
    {
        var site=map.Jurisdictions.Find("city-0").Label;
        using(var session=new TerrainSession(map))
            Require(SurveyCheck.Street(session,site,225,out var road)&&session.BuildRoad(road),"no starter street on PCW15");
        foreach(var path in map.Roads.Roads.Values)
        foreach(var station in path.Stations)
            Require(map.Height(station.Point)<station.Height,"PCW15 terrain above street centre");
        var point=new MapPoint(site.X+680,site.Z+600);
        float before=map.Height(point);
        map.BeginStroke();
        map.Dab(point,90,.5f,.1f,BrushMode.Raise,0);
        map.EndStroke();
        float edited=map.Height(point);
        Require(edited>before,"PCW15 brush had no effect");
        var file=Path.Combine(Path.GetTempPath(),"County-progressive-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            map.Save(file);
            var replay=new TerrainMap();
            replay.Load(file);
            Compare(map,replay);
            Validate(replay);
            var replica=new TerrainMap();
            VerifyNetwork(map,replica);
            Validate(replica);
            Debug.Log("PCW15 terrain, street and brush edit passed save and network replay.");
        }
        finally {if(File.Exists(file))File.Delete(file);}

        void Validate(TerrainMap other)
        {
            Require(other.Height(point)==edited&&other.Height(site)==map.Height(site)&&
                other.Roads.Roads.Count==map.Roads.Roads.Count,"lost PCW15 road or brush edit");
        }
    }

    static void Compare(TerrainMap a,TerrainMap b)
    {
        Require(a.World.Recipe.Code==b.World?.Recipe.Code&&a.Height(a.StartingPoint)==b.Height(a.StartingPoint),
            "map recipe or player edits did not survive");
        Require(a.Jurisdictions.ToJson()==b.Jurisdictions.ToJson(),"city or county geometry changed on reload");
        if(a.World.Recipe.version>=6)SurveyCheck.CompareSites(a,b);
        CompareTerrain(a,b);
    }

    static void CompareTerrain(TerrainMap a,TerrainMap b)
    {
        Require(Fingerprint(a.Atlas)==Fingerprint(b.Atlas),"full atlas mismatch");
        Require(ShoreHash(a.World)==ShoreHash(b.World),"shoreline differs after reconstruction");
        Require(HeadwaterCheck.Fingerprint(a.World.Shores.Streams)==HeadwaterCheck.Fingerprint(b.World.Shores.Streams),
            "stream geometry or water levels changed after reconstruction");
        // Visit a different set of tiles in reverse order. None of the finer
        // features may depend on the order in which the camera reached them.
        var heights=new float[1024];
        MapPoint At(int i)=>new(i*1543.63%a.ExtentMetres,(i*39059.7)%a.ExtentMetres);
        for(int i=0;i<heights.Length;i++)heights[i]=a.Height(At(i));
        for(int i=heights.Length-1;i>=0;i--)
        {
            var p=At(i);
            Require(b.Height(p)==heights[i]&&a.Fertility(p)==b.Fertility(p)&&
                a.Woodland(p.X,p.Z)==b.Woodland(p.X,p.Z)&&a.WaterLevel(p.X,p.Z)==b.WaterLevel(p.X,p.Z),
                "exploration order changed a sample");
        }
    }

    internal static void Check(GeneratedWorld world)
    {
        var map=new TerrainMap(world:world);
        var a=world.Atlas;
        if(a.Drainage!=null)DrainageCheck.Verify(a);
        var origin=world.Start;
        Require(map.Height(origin)>1.8&&map.InitialWater(origin.X,origin.Z)==0&&map.Fertility(origin)>=0,"wet spawn");
        if(world.Recipe.version>=5)
        {
            SurveyCheck.Verify(world,map);
            if(world.Recipe.version>=12)SettlementAccessCheck.VerifyLimits(world);
        }
        else Require(world.Counties.Areas.Count==world.Recipe.counties,"legacy county count mismatch");
        if(world.Recipe.version>=8)VerifyPartition(world);
        else Require(world.States==null,"legacy survey gained states");
        double area=0;
        foreach(var county in world.Counties.Areas)if(!county.IsCity)area+=county.SquareMiles;
        Require(Math.Abs(area-(world.Recipe.version>=7?250000:1000000))<.001,"counties do not cover the full map");
        double spacing=world.CellSize;
        for(int z=5;z<WorldAtlas.Size;z+=43)
        for(int x=5;x<WorldAtlas.Size;x+=31)
        {
            int i=z*WorldAtlas.Size+x;
            var p=new MapPoint((x+.5)*spacing,(z+.5)*spacing);
            byte kind=map.WaterKind(p.X,p.Z);
            if(world.Shores==null)Require(kind==a.Water[i],"refinement changed a legacy water or land anchor");
            else Require((kind!=0)==(world.Shores.Signed(p.X,p.Z)>=0),"water disagrees with curved shore");
            Require((map.Fertility(p)<0)==(kind!=0),"water assigned soil");
            if(kind!=0)Require(world.Height(p.X,p.Z)<map.WaterLevel(p.X,p.Z),"water above a dry bed");
            float h=map.Height(p);
            Require(float.IsFinite(h)&&h>=TerrainMap.MinHeight&&h<=TerrainMap.MaxHeight,"height outside limits");
            Require(world.Counties.CountyAt(p)?.Id=="county-"+world.CountyAt(x,z),"preview and playable counties differ");
            if(world.States!=null)
                Require(world.States.StateAt(p)?.Index==world.StateAt(x,z),"preview and playable states differ");
        }
        Debug.Log("Verified "+world.Recipe.Code);
    }
}
