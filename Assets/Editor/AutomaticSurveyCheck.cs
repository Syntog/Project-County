using System;
using ProjectCounty.Foundation;
using UnityEditor;
using Debug=UnityEngine.Debug;

public static class AutomaticSurveyCheck
{
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Automatic survey: "+message);
    }

    [MenuItem("Project County/Verify Automatic Survey")]
    public static void Verify()
    {
        foreach(var (land,states,counties) in new[]{
            (951d,2,4),(100000d,2,105),(125000d,2,131),(125000.01,3,131),(175000d,3,184),
            (187500d,3,197),(187500.01,4,197),(200000d,4,210),(225000d,4,237),(250000d,4,263)})
            Require(WorldRecipe.CountsForLand(land)==(states,counties),"incorrect counts for "+land+" sq mi");

        const string code="PCW11-CO-731946-50-50-50-50";
        Require(new WorldRecipe().Code=="PCW20-CO-360183-50-50-50-50","unexpected new world code");
        const string advanced="-A000025100075040060100";
        var full=new WorldRecipe{type="AR",seed=0,rivers=100,lakes=100,hills=100,ocean=100,
            relief=0,ruggedness=25,erosion=100,moisture=75,forest=40,wetlands=60,coast=100,
            conversion=LandConversion.Unrestricted,regionalRoads=true};
        Require(full.Code=="PCW20-AR-000000-100-100-100-100"+advanced+"-U-R"&&
            WorldRecipe.TryParse(full.Code.ToLowerInvariant(),out var options)&&options.Code==full.Code&&
            options.relief==0&&options.ruggedness==25&&options.erosion==100&&options.moisture==75&&
            options.forest==40&&options.wetlands==60&&options.coast==100,"advanced controls changed order");
        string presetCode=new WorldRecipe().Code;
        foreach(string bad in new[]{code+advanced,presetCode.Replace("-CO-","-PL-")+advanced,
            presetCode+"-A050050050050050050050",presetCode+advanced[..^1],presetCode+advanced+"1",
            presetCode+advanced.Replace("100","101"),presetCode+advanced.Replace("025","2X5"),
            presetCode+"-U"+advanced,presetCode+advanced+advanced,presetCode+advanced+"-R-U"})
            Require(!WorldRecipe.TryParse(bad,out _),"accepted invalid settings "+bad);
        foreach(string preset in new[]{code,"PCW12-CO-731946-50-50-50-50","PCW13-CO-731946-50-50-50-50",
            "PCW14-CO-731946-50-50-50-50","PCW15-CO-731946-50-50-50-50","PCW16-CO-731946-50-50-50-50",
            "PCW17-CO-147850-50-50-50-50","PCW17-MT-608831-50-50-50-50","PCW18-MT-608831-50-50-50-50",
            "PCW18-AR-440809-50-50-50-50","PCW19-AR-440809-50-50-50-50","PCW19-GL-742196-50-80-50-50",
            "PCW20-CO-360183-50-50-50-50","PCW20-CO-360183-50-50-50-50-A000025100075040060100"})
        {
            foreach(string suffix in new[]{"","-U","-R","-U-R"})
                Require(WorldRecipe.TryParse(preset+suffix,out var parsed)&&parsed.Code==preset+suffix&&
                    parsed.AutomaticSurvey&&parsed.regionalRoads==suffix.EndsWith("-R",StringComparison.Ordinal)&&
                    (parsed.conversion==LandConversion.Unrestricted)==suffix.Contains("-U"),"lost options in "+preset+suffix);
            foreach(string suffix in new[]{"-08","-08-04","-300-04-R","-U-04","-R-U"})
                Require(!WorldRecipe.TryParse(preset+suffix,out _),"accepted invalid code "+preset+suffix);
        }

        // Upgrading an old draft may leave its old counts in memory. A fresh
        // parse of the saved code has neither hint and must rebuild the same map.
        Require(WorldRecipe.TryParse(code,out var recipe),"could not read "+code);
        recipe.counties=300;
        recipe.states=2;
        var preview=GeneratedWorld.Generate(recipe);
        Require(preview.Recipe.Code==code&&preview.Counties.MapId==code,"manual counts entered the map identity");
        WorldGenerationCheck.Check(preview);
        var map=new TerrainMap(world:preview,manualRoadsOnly:true);
        var seat=map.Jurisdictions.Find("city-"+(preview.Recipe.counties-1));
        using(var session=new TerrainSession(map))
        {
            Require(SurveyCheck.Street(session,seat.Label,225,out var road)&&session.BuildRoad(road)&&
                session.PlaceTown(seat.Label),"could not found the last county seat");
        }
        var restored=GameSaveCheck.RestoreSurvey(map,seat);
        WorldGenerationCheck.VerifySurveyReplay(map,restored);
        Require(restored.World.Recipe.counties==preview.Recipe.counties&&
            restored.World.Recipe.states==preview.Recipe.states&&restored.Towns.InArea(seat.Id)!=null,
            "reload changed the automatic survey or lost its founded seat");
        Debug.Log("Automatic county survey passed preview, founding, save and replay.");
    }

    // Use the same complete ownership scan that checks the state totals.
    // Polygon area alone includes water, especially in island counties.
    internal static void CheckAreas(GeneratedWorld world,long[] dry,double unitArea)
    {
        var recipe=world.Recipe;
        var survey=world.States;
        double land=survey.LandSquareMiles;
        int states=Math.Clamp((int)Math.Ceiling(land/62500),2,4);
        int counties=Math.Max(4,(int)Math.Floor(land/951+.5));
        Require(recipe.states==states&&recipe.counties==counties,"counts disagree with dry land for "+recipe.Code);
        Array.Sort(dry);
        Require(dry[0]>0,"water-only county in "+recipe.Code);
        double q1=dry[counties/4]*unitArea,median=dry[counties/2]*unitArea,q3=dry[3*counties/4]*unitArea;
        if(counties>=50)Require(q3>q1*1.2,"little variation in county land area for "+recipe.Code);
        Debug.Log($"Automatic survey {recipe.Code}, {land:F1} sq mi dry, {states} states, {counties} counties, "+
            $"land min/Q1/median/Q3/max {dry[0]*unitArea:F1}/{q1:F1}/{median:F1}/{q3:F1}/{dry[^1]*unitArea:F1} sq mi, "+
            $"{survey.AdjustedSplits} adjusted splits.");
    }

    [MenuItem("Project County/Verify Automatic Survey Landscapes")]
    public static void VerifyPresets()
    {
        // Include near-dry, lake-heavy and mountainous worlds as well as
        // scattered islands. SurveyCheck tests street access even without roads.
        foreach(var recipe in new[]{
            new WorldRecipe{type="AR",seed=873451,ocean=100,hills=100,rivers=100,lakes=100},
            new WorldRecipe{type="CO",seed=731946,regionalRoads=true},
            new WorldRecipe{type="PL",seed=360183,rivers=0,lakes=0,hills=0},
            new WorldRecipe{type="MT",seed=180129,hills=100,regionalRoads=true},
            new WorldRecipe{type="RH",seed=284862,hills=85},
            new WorldRecipe{type="RV",seed=4812,rivers=84,lakes=36,hills=67,regionalRoads=true},
            new WorldRecipe{type="GL",seed=742196,lakes=100,rivers=80},
            new WorldRecipe{type="MX",seed=192356,rivers=90,hills=96,ocean=78,regionalRoads=true}})
            WorldGenerationCheck.Check(GeneratedWorld.Generate(recipe));
        Debug.Log("All eight automatic survey landscapes passed.");
    }
}
