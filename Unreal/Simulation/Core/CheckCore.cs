// Build with dotnet build -c Release -p:CheckCore=true. Runs without a game window.
using System;
using System.IO;
using System.Linq;
using ProjectCounty.Foundation;

static class CheckCore
{
    static void Require(bool ok,string message)
    {
        if(!ok) throw new InvalidOperationException(message);
    }
    static void Main()
    {
        var root=Directory.CreateTempSubdirectory("MilCaminos-Core-");
        try
        {
            Require(TownGrowthRules.Current!=null,"Missing city growth rules");
            var catalog=PropertyCatalog.Current.All;
            Require(catalog.Count>0 && catalog.All(p=>p.Geometry.Indices.Length>0),"Property catalog geometry");
            Console.WriteLine($"Loaded rules and {catalog.Count} models.");
            var saves=new GameSaves(root.FullName);
            CheckCity(saves);
            CheckRural(saves);
            CheckSurvey(saves);
            Console.WriteLine("CountyCore checks passed.");
        }
        finally
        {
            root.Delete(recursive:true);
        }
    }

    // Reproduce the placement and growth scenario used by StarterEconomyCheck,
    // then exercise the real .county archive code through a new map instance.
    static void CheckCity(GameSaves saves)
    {
        var map=new TerrainMap(manualRoadsOnly:true);
        using var session=new TerrainSession(map);
        double middle=TerrainMap.Extent*.5;
        MapPoint At(double x,double z)=>new(TerrainMap.ShoreX(middle)+21500+x,middle+8000+z);
        var center=At(0,0);
        map.BeginStroke();
        map.Dab(center,950,1,7,BrushMode.Flatten,100);
        map.EndStroke();
        Require(map.Undo() && map.Redo() && Math.Abs(map.Height(center)-100)<.01f,"Terrain history");
        Require(session.BuildRoad(RoadRequest.Between(At(-800,0),At(800,0),null,type:RoadType.LocalStreet)),"Road rejected");
        Require(session.PlaceIndustry(At(-100,30),IndustryKind.Grocery),"Grocery store rejected");
        double time=session.Clock.Seconds;
        for(int i=0;i<8;i++)map.Towns.Advance(time+=5.1,_=>false);
        Require(map.Towns.Towns.Count==0,"Unsupported town");
        Require(session.PlaceIndustry(At(100,30),IndustryKind.Factory),"Processor rejected");
        map.Towns.Advance(time+=5.1,_=>false);
        Require(map.Towns.Towns.Count==0,"Industry created an unrequested city");
        map.Towns.PlacePlannedCity(center,25,time,_=>false);
        Require(map.Towns.Towns.Count==1,"No player-led settlement");
        var town=map.Towns.Towns[1];
        var store=map.Towns.WorkplaceEconomy(map.Towns.Workplaces[0]);
        Require(town.HouseholdCount>0 && town.HouseholdCount<=town.HouseholdTarget,"Unsupported housing");
        Require(store.Goods>0 && store.ImportedGoods==0,"No local food");
        var state=new GameState{seconds=time,focusX=center.X,focusZ=center.Z,range=900,pitch=55,speed=1};
        saves.Write(map,null,state,"New town");
        var entry=saves.List().Single();
        var file=saves.Read(entry);
        var restored=new TerrainMap();
        restored.LoadSave(file);
        Require(file.game.seconds==time && restored.Towns.Towns[1].HouseholdCount==town.HouseholdCount &&
            restored.Towns.WorkplaceEconomy(restored.Towns.Workplaces[0]).Goods==store.Goods &&
            restored.Roads.Roads.Count==map.Roads.Roads.Count,"Save round trip changed town");
        saves.Write(map,null,state,null,entry);
        Require(saves.List().Count(e=>e.Backup)==1,"Expected a recoverable backup");
        Console.WriteLine($"Restored {town.HouseholdCount} households, {store.Goods} goods, {restored.Roads.Roads.Count} roads.");
    }

    static void CheckRural(GameSaves saves)
    {
        var map=new TerrainMap(manualRoadsOnly:true);
        using var session=new TerrainSession(map);
        double mid=TerrainMap.Extent*.5;
        MapPoint At(double x,double z)=>new(TerrainMap.ShoreX(mid)+21500+x,mid+8000+z);
        var center=At(0,0);
        map.BeginStroke();
        map.Dab(center,1500,1,7,BrushMode.Flatten,100);
        map.EndStroke();
        Require(session.BuildRoad(RoadRequest.Between(At(-800,0),At(800,0),null,type:RoadType.RuralGravel)),"Farm road");
        Require(map.Farms.TryFoundOffRoad(At(400,425),session.WaterCover),"Remote farm");
        var farm=map.Farms.Farms.Values.Single();
        Require(farm.AccessRoad!=1 && map.Farms.AccessFor(farm).Complete,"Missing farm access");
        var bed=new float[WaterFlow.Count];
        var depth=new float[WaterFlow.Count];
        bed[11]=-2.375f;depth[11]=4.125f;
        var water=WaterFrame.Pack(new WaterFlow.TileKey(3,5),bed,depth);
        var state=new GameState{focusX=center.X,focusZ=center.Z,range=900,pitch=60,speed=0};
        saves.Write(map,new[]{water},state,"Farm");
        var file=saves.Read(saves.List().Single(e=>e.Name=="Farm"));
        Require(file.water.Single().samples==water.samples,"Water samples");
        var restored=new TerrainMap();
        restored.LoadSave(file);
        var holding=restored.Farms.Farms.Values.Single();
        Require(holding.AccessRoad==farm.AccessRoad && restored.Farms.AccessFor(holding).Complete,"Farm access after load");
        Console.WriteLine($"Restored rural holding, access road {holding.AccessRoad} and water tile.");
    }

    static void CheckSurvey(GameSaves saves)
    {
        var recipe=new WorldRecipe();
        var world=GeneratedWorld.Generate(recipe);
        var map=new TerrainMap(manualRoadsOnly:true,world:world);
        var seat=map.Jurisdictions.Areas.First(a=>a.IsCountySeat);
        var point=seat.Label;
        float before=map.Height(point);
        map.BeginStroke();
        map.Dab(point,64,1,1,BrushMode.Raise,0);
        map.EndStroke();
        float raised=map.Height(point);
        Require(raised>before,"Terrain edit failed");
        var state=new GameState{focusX=point.X,focusZ=point.Z,range=1600,pitch=65,stateLines=true,boundaries=true};
        saves.Write(map,null,state,null,quick:true);
        var file=saves.Read(saves.List().Single(e=>e.Quick));
        var restored=new TerrainMap();
        restored.LoadSave(file);
        Require(file.game.boundaries && file.game.stateLines && restored.World.Recipe.Code==recipe.Code &&
            restored.Jurisdictions.CityAt(point)?.Id==seat.Id && restored.Jurisdictions.CountyAt(point)?.Id==seat.CountyId &&
            restored.Height(point)==raised,"Regenerated world differs after load");
        Console.WriteLine($"Restored {world.Recipe.Code} ({world.Recipe.counties} counties), seat {seat.Name}, terrain elevation {raised:F2} m.");
    }
}
