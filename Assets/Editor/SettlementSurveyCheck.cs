using System;
using ProjectCounty.Foundation;
using UnityEditor;
using Debug=UnityEngine.Debug;

public static class SettlementSurveyCheck
{
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Settlement survey: "+message);
    }

    [MenuItem("Project County/Verify County Seats and Rural Land")]
    public static void Verify()
    {
        var world=GeneratedWorld.Generate(new WorldRecipe{version=13,type="PL",seed=360183});
        var map=new TerrainMap(world:world,manualRoadsOnly:true);
        SettlementAccessCheck.VerifyLimits(world);
        SurveyCheck.Verify(world,map);
        Require(map.Towns.Towns.Count==0,"a surveyed site started with a developed town");

        // Grow a nearby town while the administrative seat is still just a site.
        using var session=new TerrainSession(map);
        session.SetSimulationSpeed(0);
        foreach(var site in world.Counties.Areas)
        {
            if(!site.IsCity||site.IsCountySeat||site.SquareMiles<.35)continue;
            var county=world.Counties.Find(site.CountyId);
            var seat=world.Counties.SeatOf(county);
            if(!SurveyCheck.Street(session,site.Label,300,out var street)||
                !SurveyCheck.Street(session,seat.Label,225,out var main))continue;
            Require(session.BuildRoad(street)&&session.PlaceTown(site.Label),"could not found "+site.Name);
            Require(RegionalRoadCheck.AddJobs(map,session,map.Towns.InArea(site.Id)),"no local employer");
            for(int i=1;i<=5;i++)
                map.Towns.Advance(session.Clock.Seconds+i*5.1,p=>map.WaterKind(p.X,p.Z)!=0);
            Require(map.Towns.InArea(seat.Id)==null&&map.Jurisdictions.SeatOf(county)?.Id==seat.Id,
                "the developed neighbor displaced the surveyed seat");
            Require(session.BuildRoad(main)&&session.PlaceTown(seat.Label),"could not found "+seat.Name);
            var larger=map.Towns.InArea(site.Id);
            var capital=map.Towns.InArea(seat.Id);
            Require(larger!=null&&capital!=null&&larger.Residents>capital.Residents&&
                map.Jurisdictions.SeatOf(county)?.Id==seat.Id,"the county needs a larger town and its original seat");
            var copy=GameSaveCheck.RestoreSurvey(map,seat);
            WorldGenerationCheck.VerifySurveyReplay(map,copy);
            Require(copy.Jurisdictions.SeatOf(copy.Jurisdictions.Find(county.Id))?.Id==seat.Id&&
                copy.Towns.InArea(site.Id)?.Residents==larger.Residents&&
                copy.Towns.InArea(seat.Id)?.Residents==capital.Residents,"reload changed the seat or its neighbor");
            Debug.Log($"{county.Name} kept {seat.Name} ({capital.Residents} residents) as its seat beside "+
                $"{site.Name} ({larger.Residents} residents) through founding and reload.");
            return;
        }
        throw new InvalidOperationException("No county had a seat and town with street frontage.");
    }

    [MenuItem("Project County/Verify Settlement Approaches and Farms")]
    public static void VerifyLandscapes()
    {
        foreach(var recipe in new[]{
            new WorldRecipe{version=13,type="RV",seed=4812,rivers=84,lakes=36,hills=67,regionalRoads=true},
            new WorldRecipe{version=13,type="AR",seed=360183,regionalRoads=true},
            new WorldRecipe{version=13,type="MT",seed=360183,hills=100,regionalRoads=true}})
        {
            var world=GeneratedWorld.Generate(recipe);
            SurveyCheck.Verify(world);
            SettlementAccessCheck.VerifyLimits(world);
            GovernmentSurveyCheck.VerifyRegionalFarms(SettlementAccessCheck.Verify(world));
        }
        Debug.Log("Valley, island and mountain settlement checks passed.");
    }
}
