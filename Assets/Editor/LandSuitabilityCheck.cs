using System;
using System.Diagnostics;
using System.IO;
using ProjectCounty.Foundation;
using UnityEditor;
using UnityEngine;
using Debug=UnityEngine.Debug;

public static class LandSuitabilityCheck
{
    const string Valley="PCW5-RV-004812-84-36-67-50-11";

    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("System 01: "+message);
    }

    [MenuItem("Project County/Verify Land Suitability")]
    public static void Verify()
    {
        Require(WorldRecipe.TryParse(Valley,out var recipe)&&recipe.conversion==LandConversion.Organic&&
            recipe.Code==Valley,"legacy world code changed");
        Require(WorldRecipe.TryParse(Valley+"-U",out var open)&&open.conversion==LandConversion.Unrestricted&&
            open.Code==Valley+"-U"&&!WorldRecipe.TryParse(Valley+"-X",out _),"conversion policy did not round trip");
        var world=GeneratedWorld.Generate(recipe);
        var map=new TerrainMap(world:world,manualRoadsOnly:true);
        var repeated=new TerrainMap(world:GeneratedWorld.Generate(recipe),manualRoadsOnly:true);
        var alternate=new TerrainMap(world:GeneratedWorld.Generate(open),manualRoadsOnly:true);
        CheckSeed(map,repeated,alternate);
        CheckTerrain(map);
        CheckWater(map);
        LandAccessCheck.Run();
        var fertile=map.Suitability.At(world.Start.X,world.Start.Z);
        Require(fertile.Buildable&&fertile.Fertility>60&&
            fertile.HousingPriority(LandConversion.Organic,0)<fertile.HousingPriority(LandConversion.Organic,1)&&
            fertile.HousingPriority(LandConversion.Organic,1)<fertile.HousingPriority(LandConversion.Unrestricted,0),
            "organic conversion pressure did not relax with demand");
        foreach(var candidate in new[]{map,alternate})CheckGrowth(candidate);
        CheckFactory(new TerrainMap(world:world,manualRoadsOnly:true));
        CheckFarms(repeated);
        Debug.Log("System 01 passed: seed, slope, soil, channel, connected acres, access, growth policies and restored use.");
    }

    public static void VerifyScale(GeneratedWorld legacy,TerrainMap map)
    {
        const int N=WorldAtlas.Size;
        // A full 5 x 5 dry neighbourhood now spans a quarter of its former acreage.
        const double fullAcres=25*640.0*500*500/(N*N);
        int fields=0,banks=0,steeper=0;
        var world=map.World;
        var h=world.Atlas.Surface;
        for(int z=2;z<N-2;z+=11)
        for(int x=2;x<N-2;x+=13)
        {
            var before=legacy.Survey.CellAt(x,z);
            var after=world.Survey.CellAt(x,z);
            Require(before.Wet==after.Wet&&before.Fertility==after.Fertility&&
                before.FreshWater==after.FreshWater&&before.Drainage==after.Drainage,
                "rescaling changed the soil or moisture at a survey cell");
            if(after.Wet)continue;
            int i=z*N+x;
            double rise=Math.Max(Math.Max(Math.Abs(h[i]-h[i-1]),Math.Abs(h[i]-h[i+1])),
                Math.Max(Math.Abs(h[i]-h[i-N]),Math.Abs(h[i]-h[i+N])));
            double percent=Math.Min(63.75,rise*100/world.CellSize);
            Require(Math.Abs(after.Grade-percent)<=.12501,"regional grade does not reflect horizontal distance");
            if(after.Grade>before.Grade)steeper++;
            Require(after.ConnectedAcres<=fullAcres+.001,"connected acreage exceeds the survey window");
            if(Math.Abs(after.ConnectedAcres-fullAcres)<.001)
            {
                Require(Math.Abs(after.ConnectedAcres*4-before.ConnectedAcres)<.001,"dry field acreage did not scale");
                fields++;
            }
            if(after.FreshWater<=0)continue;
            var local=map.Suitability.At((x+.5)*world.CellSize,(z+.5)*world.CellSize);
            if(local.Wet)continue;
            Require(local.FreshWater>=after.FreshWater&&local.Drainage<=after.Drainage,
                "local water survey used the wrong regional cell");
            banks++;
        }
        Require(fields>0&&banks>0&&steeper>0,"missing full fields, freshwater banks or steeper gradients");
        CheckWater(map);
        LandAccessCheck.VerifyBounds(map);
    }

    static void CheckSeed(TerrainMap a,TerrainMap b,TerrainMap other)
    {
        var clock=Stopwatch.StartNew();
        int dry=0,wet=0;
        const int N=WorldAtlas.Size;
        double cell=a.World.CellSize;
        double fieldThreshold=3800*Math.Pow(a.World.Recipe.ExtentMiles/1000.0,2);
        SiteSurvey low=default,high=default;
        for(int z=0;z<N;z+=11)
        for(int x=0;x<N;x+=13)
        {
            SiteSurvey s=a.World.Survey.CellAt(x,z);
            Require(s.Equals(b.World.Survey.CellAt(x,z))&&s.Equals(other.World.Survey.CellAt(x,z)),
                "the same physical settings produced different terrain surveys");
            if(s.Wet){wet++;continue;}
            dry++;
            if(s.Grade<=3&&s.ConnectedAcres>fieldThreshold&&s.FreshWater==0&&s.Drainage==1)
            {
                if(low.Fertility==0||s.Fertility<low.Fertility)low=s;
                if(s.Fertility>high.Fertility)high=s;
            }
            if(x%7!=0||z%7!=0)continue;
            double east=(x+.5)*cell,north=(z+.5)*cell;
            var actual=a.Suitability.At(east,north);
            Require(actual.Equals(b.Suitability.At(east,north))&&actual.Equals(other.Suitability.At(east,north)),
                "local scores changed for the same terrain and tick");
            foreach(int score in new[]{actual.Settlement,actual.Agriculture,actual.Housing,
                actual.Commerce,actual.Industry,actual.Transportation})
                Require(score>=0&&score<=100,"score out of range");
        }
        Require(dry>10000&&wet>0&&high.Fertility>low.Fertility+20&&high.Agriculture>low.Agriculture,
            "fertility did not benefit otherwise comparable fields");
        Debug.Log($"System 01 compared {dry+wet} regional sites across three runs in {clock.ElapsedMilliseconds} ms. "+
            $"Soil {low.Fertility} vs {high.Fertility} produced agriculture {low.Agriculture} vs {high.Agriculture}.");
    }

    static void Flatten(TerrainMap map,MapPoint p,float radius,float h)
    {
        map.BeginStroke();
        map.Dab(p,radius,1,12,BrushMode.Flatten,h);
        map.EndStroke();
    }

    static void CheckTerrain(TerrainMap map)
    {
        const double step=TerrainMap.Spacing;
        var start=map.StartingPoint;
        var p=new MapPoint(Math.Round(start.X/step)*step,Math.Round(start.Z/step)*step);
        var original=map.Suitability.At(p.X,p.Z);
        Flatten(map,p,260,100);
        var field=map.Suitability.At(p.X,p.Z);
        Require(field.Buildable&&field.Grade<.1f&&field.ConnectedAcres>7,"valley floor unavailable");
        Flatten(map,p,22,150);
        var shelf=map.Suitability.At(p.X,p.Z);
        var cliff=map.Suitability.At(p.X+step,p.Z);
        Require(!cliff.Buildable&&cliff.Grade>40&&cliff.Housing<field.Housing,"cliff eligible for housing");
        Require(shelf.Grade<.1f&&shelf.ConnectedAcres<1&&shelf.Settlement<field.Settlement,
            "isolated shelf scored like the contiguous plain");
        Require(map.Undo()&&field.Equals(map.Suitability.At(p.X,p.Z))&&map.Undo()&&
            original.Equals(map.Suitability.At(p.X,p.Z)),"terrain undo left stale survey data");
        Debug.Log($"System 01 settlement, plain {field.Settlement} on {field.ConnectedAcres:F2} acres, "+
            $"shelf {shelf.Settlement} on {shelf.ConnectedAcres:F2} acres.");
    }

    static void CheckWater(TerrainMap map)
    {
        const int N=WorldAtlas.Size;
        double cell=map.World.CellSize;
        for(int z=1;z<N-1;z++)
        for(int x=1;x<N-1;x++)
        {
            if(map.Atlas.Water[z*N+x]!=3)continue;
            double east=(x+.5)*cell,north=(z+.5)*cell;
            if(map.WaterKind(east,north)!=3)continue;
            for(double bank=east+8;bank<east+2*cell;bank+=8)
            {
                if(map.WaterKind(bank,north)!=0)continue;
                var channel=map.Suitability.At(bank-8,north);
                var dry=map.Suitability.At(bank,north);
                Require(channel.Wet&&!channel.Buildable&&channel.Housing==0&&channel.Agriculture==0&&
                    !dry.Wet&&!map.Suitability.CanBuild(new MapPoint(bank,north),Vector2.right,24,16,null),
                    "a dry centre admitted a house extending into the river");
                var p=map.StartingPoint;
                Require(map.Suitability.CanBuild(p,Vector2.right,24,16,null)&&
                    !map.Suitability.CanBuild(p,Vector2.right,24,16,q=>Math.Abs(q.X-p.X-4)<.2),
                    "temporary flood inside a dry perimeter was missed");
                return;
            }
        }
        throw new InvalidOperationException("Expected a river bank on the valley map.");
    }

    static void CheckGrowth(TerrainMap map)
    {
        var p=map.World.Counties.Find("city-0").Label;
        Flatten(map,p,750,100);
        using var session=new TerrainSession(map);
        var before=map.Suitability.At(p.X,p.Z);
        Require(session.BuildRoad(RoadRequest.Between(new MapPoint(p.X-250,p.Z),new MapPoint(p.X+250,p.Z),
            null,type:RoadType.LocalStreet)),"valley street rejected");
        var connected=map.Suitability.At(p.X,p.Z);
        Require(connected.Housing>before.Housing&&connected.Access.Road>0,"new street did not improve local access");
        Require(session.PlaceTown(p),"valley town rejected");
        var town=map.Towns.Towns[1];
        var occupied=map.Suitability.At(p.X,p.Z);
        Require(town.Homes.Count==3&&occupied.Housing>connected.Housing&&occupied.Commerce>connected.Commerce,
            "new activity failed to update jobs or retail access");
        foreach(var home in town.Homes)
        {
            var lot=map.Suitability.At(home.x,home.z);
            Require(lot.Buildable&&lot.Access.Road>0&&home.parcel!=null,"starter home lacks dry frontage");
        }
        CheckSave(map,p);
        Debug.Log($"System 01 {map.ConversionPolicy}, housing {before.Housing} → {connected.Housing} → "+
            $"{occupied.Housing}. Restored {town.Homes.Count} homes with the original survey and policy.");
    }

    static void CheckFactory(TerrainMap map)
    {
        var center=map.World.Counties.Find("city-0").Label;
        MapPoint At(int x,int z)=>new(center.X+x,center.Z+z);
        Flatten(map,center,750,100);
        using var session=new TerrainSession(map);
        void Street(MapPoint a,MapPoint b)=>Require(session.BuildRoad(
            RoadRequest.Between(a,b,null,type:RoadType.LocalStreet)),"factory test street rejected");
        Street(At(-250,0),At(250,0));
        // An isolated block inside the surveyed city must not attract households
        // from the factory until a street actually connects it to the employer.
        Street(At(-90,90),At(90,90));
        Street(At(90,90),At(90,180));
        Street(At(90,180),At(-90,180));
        Street(At(-90,180),At(-90,90));
        Require(session.PlaceIndustry(At(0,25),IndustryKind.Factory),"valley factory rejected");
        var workplace=map.Towns.Workplaces[0];
        double time=session.Clock.Seconds;
        for(int i=0;i<8;i++)map.Towns.Advance(time+=5.1,p=>map.WaterKind(p.X,p.Z)!=0);
        Require(map.Towns.Towns.Count==1&&map.Towns.Towns.TryGetValue(1,out var town)&&town.Automatic&&
            town.HouseholdCount>=3&&town.HouseholdCount<=town.HouseholdTarget,
            "factory demand did not attract households on the generated map");
        foreach(var home in map.Towns.Towns[1].Homes)
        {
            var site=map.Suitability.At(home.x,home.z);
            Require(home.parcel.roadId==workplace.site.parcel.roadId&&site.Buildable&&site.Access.Jobs>0,
                "automatic housing grew on disconnected or unsuitable land");
        }
    }

    static void CheckFarms(TerrainMap map)
    {
        var p=map.StartingPoint;
        Require(map.Jurisdictions.CityAt(p)==null,"farm fixture overlaps a city");
        Flatten(map,p,1800,100);
        using var session=new TerrainSession(map);
        Require(session.BuildRoad(RoadRequest.Between(new MapPoint(p.X-720,p.Z),new MapPoint(p.X+720,p.Z),
            null,type:RoadType.RuralGravel)),"valley farm road rejected");
        for(int i=0;i<32&&map.Farms.Farms.Count==0;i++)
            map.Farms.Advance(i*2,q=>map.WaterKind(q.X,q.Z)!=0);
        Require(map.Farms.Farms.Count>0,"dry farmland was never occupied");
        var farm=map.Farms.Farms[1];
        var field=map.Suitability.At(farm.Home.X,farm.Home.Z);
        Require(!field.Wet&&farm.Fields.Count>=2&&field.Agriculture>0,"invalid farm site");
        CheckSave(map,farm.Home);
        Debug.Log($"System 01 saved and restored farm with {farm.Fields.Count} plots, agriculture {field.Agriculture}.");
    }

    static void CheckSave(TerrainMap map,MapPoint p)
    {
        string path=Path.Combine(Path.GetTempPath(),"Site-survey-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            var site=map.Suitability.At(p.X,p.Z);
            map.Save(path);
            var copy=new TerrainMap(manualRoadsOnly:true);
            copy.Load(path);
            Require(map.World.Recipe.Code==copy.World.Recipe.Code&&map.ConversionPolicy==copy.ConversionPolicy&&
                copy.Suitability.At(p.X,p.Z).Equals(site)&&map.Towns.Towns.Count==copy.Towns.Towns.Count&&
                map.Farms.Farms.Count==copy.Farms.Farms.Count&&map.Roads.Roads.Count==copy.Roads.Roads.Count,
                "saved land use, world code or scores changed");
            foreach(var town in map.Towns.Towns.Values)
            {
                var restored=copy.Towns.Towns[town.Id].Homes;
                Require(restored.Count==town.Homes.Count,"home count changed");
                for(int i=0;i<restored.Count;i++)
                {
                    var before=town.Homes[i];
                    var after=restored[i];
                    // JsonUtility can round a world coordinate by one double precision
                    // step. Compare positions within a nanometre and the parcel exactly.
                    Require(Math.Abs(before.x-after.x)<=1e-9&&Math.Abs(before.z-after.z)<=1e-9,
                        "home position changed");
                    Require(before.type==after.type&&before.heading==after.heading&&
                        JsonUtility.ToJson(before.parcel)==JsonUtility.ToJson(after.parcel),"home parcel changed");
                }
            }
            foreach(var farm in map.Farms.Farms.Values)
                Require(copy.Farms.At(farm.Home)?.Acres==farm.Acres,"farm acreage or ownership changed");
        }
        finally {if(File.Exists(path))File.Delete(path);}
    }
}
