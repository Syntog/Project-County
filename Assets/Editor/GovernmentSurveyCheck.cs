using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using ProjectCounty.Foundation;
using UnityEditor;
using Debug=UnityEngine.Debug;
using Totals=ProjectCounty.Foundation.GovernmentSurvey.Totals;

public static class GovernmentSurveyCheck
{
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Government survey: "+message);
    }

    static bool Near(double a,double b)=>Math.Abs(a-b)<.000001;

    static void Check(Totals area,int incorporated,int rural,string name)
    {
        Require(area.Incorporated==incorporated&&area.Unincorporated==rural&&
            area.Residents==incorporated+rural,"incorrect household totals for "+name);
        Require(area.Land>0&&area.Water>=0&&Near(area.Density,area.Residents/area.Land),
            "incorrect area or land density for "+name);
    }

    [MenuItem("Project County/Verify Government and Population")]
    public static void Verify()
    {
        VerifyAnnexation();
        var world=GeneratedWorld.Generate(new WorldRecipe{version=13,type="CO",seed=731946});
        var map=new TerrainMap(world:world,manualRoadsOnly:true);
        var survey=new GovernmentSurvey(map);
        var seat=world.Counties.Find("city-"+(world.Recipe.counties-1));
        var county=world.Counties.Find(seat.CountyId);
        var before=survey.At(seat.Label);
        Require(before.State==world.States.StateFor(county)&&before.County==county&&before.City==seat&&
            before.Town==null&&before.Authority==county.Name&&before.Provider==county.Name,
            "a surveyed seat displaced its county government before founding");
        Check(survey.Nation(),0,0,"undeveloped nation");
        Check(survey.County(county),0,0,county.Name);
        var rural=survey.Unincorporated(county);
        Require(Near(rural.Land,survey.County(county).Land),"surveyed sites removed undeveloped land");
        using var session=new TerrainSession(map);
        session.SetSimulationSpeed(0);
        Require(SurveyCheck.Street(session,seat.Label,225,out var road)&&session.BuildRoad(road)&&
            session.PlaceTown(seat.Label),"could not found "+seat.Name);
        var town=map.Towns.InArea(seat.Id);
        var after=survey.At(seat.Label);
        Require(town!=null&&after.Town==town&&after.Authority==town.Name&&after.Provider==county.Name,
            "founding did not change local authority or changed county services");
        int people=town.HouseholdCount*3;
        var city=survey.City(seat);
        Check(city,people,0,town.Name);
        Require(people>0&&Near(city.Land+city.Water,seat.SquareMiles),"incorrect city area or population");
        Require(Near(survey.Unincorporated(county).Land+city.Land,rural.Land),
            "founding did not remove the city's land from the rural area");
        CheckNation(map,survey,new Dictionary<string,int>(),county.Id,people);
        Debug.Log("Government survey passed founding, annexation, county services, population and area checks.");
    }

    // Reuse the regional road and farm tests' actual holdings. Determine
    // expected residents from farmhouse locations independently of the census.
    internal static void VerifyRegionalFarms(TerrainMap map)
    {
        var survey=new GovernmentSurvey(map);
        var farms=new Dictionary<string,int>();
        foreach(var farm in map.Farms.Farms.Values)
        {
            var county=map.Jurisdictions.CountyAt(farm.Home);
            var address=survey.At(farm.Home);
            Require(county!=null&&address.State==map.World.States.StateFor(county)&&address.County==county&&
                address.City==null&&address.Authority==county.Name&&address.Provider==county.Name,
                "incorrect government at farm "+farm.Id);
            farms.TryGetValue(county.Id,out int previous);
            farms[county.Id]=previous+3;
        }
        CheckNation(map,survey,farms,null,0);
    }

    static void CheckNation(TerrainMap map,GovernmentSurvey survey,Dictionary<string,int> farms,
        string foundingCounty,int people)
    {
        var states=map.World.States;
        int total=0;
        foreach(var state in states.Areas)
        {
            double land=0,water=0;
            int local=0,rural=0;
            foreach(var county in map.Jurisdictions.Areas)
            {
                if(county.IsCity||states.StateFor(county)!=state)continue;
                farms.TryGetValue(county.Id,out int outside);
                int inside=county.Id==foundingCounty?people:0;
                var part=survey.County(county);
                Check(part,inside,outside,county.Name);
                local+=inside;rural+=outside;
                land+=part.Land;water+=part.Water;
            }
            var region=survey.State(state);
            Check(region,local,rural,state.Name);
            Require(Near(region.Land,land)&&Near(region.Water,water)&&Near(land,state.LandSquareMiles)&&
                Near(water,state.WaterSquareMiles),"county areas disagree with "+state.Name);
            total+=region.Residents;
        }
        var nation=survey.Nation();
        Check(nation,people,map.Farms.Farms.Count*3,"nation");
        Require(nation.Residents==total&&Near(nation.Land,states.LandSquareMiles)&&
            Near(nation.Water,states.WaterSquareMiles),"nation disagrees with its states");
    }

    // Keep the same survey open across approval. The farm joins Millhaven
    // but keeps its physical county and its countywide service provider.
    static void VerifyAnnexation()
    {
        var map=MunicipalCheck.Create();
        using var session=new TerrainSession(map);
        session.SetSimulationSpeed(0);
        var survey=new GovernmentSurvey(map);
        var home=map.Farms.Farms[1].Home;
        var west=map.Jurisdictions.Find("west");
        var east=map.Jurisdictions.Find("east");
        var before=survey.At(home);
        Require(before.County==east&&before.City==null&&before.Authority==east.Name&&before.Provider==east.Name,
            "farm outside town is not governed by East County");
        Require(session.PlaceTown(map.Jurisdictions.Find("millhaven").Label),"could not found Millhaven");
        var town=map.Towns.Towns[1];
        int people=town.HouseholdCount*3;
        Check(survey.County(east),0,3,east.Name);
        Check(survey.County(west),people,0,west.Name);
        Check(survey.Nation(),people,3,"before annexation");
        var countryside=survey.Unincorporated(east);
        Check(countryside,0,3,"rural East County");
        var initial=survey.City(town.Limits);
        Check(initial,people,0,town.Name);
        Require(session.ManageCity(town.Id,MunicipalAction.Claim,town.MunicipalRevision)&&
            session.ManageCity(town.Id,MunicipalAction.Request,town.MunicipalRevision)&&town.Proposal!=null,
            "missing city expansion proposal");
        // A parcel containing a field alone does not move the household.
        Point64 Grid(MapPoint p)=>new(Math.Round(p.X*100),Math.Round(p.Z*100));
        int farm=Array.FindIndex(town.Proposal,p=>Clipper.PointInPolygon(Grid(home),
            new Path64(p.points.Select(v=>Grid(v.Point))))==PointInPolygonResult.IsInside);
        Require(farm>=0&&session.ManageCity(town.Id,MunicipalAction.Approve,town.MunicipalRevision,1<<farm),
            "could not approve the farm parcel");
        var after=survey.At(home);
        Require(after.Town==town&&after.City?.Id==town.Limits.Id&&after.Authority==town.Name&&
            after.County?.Id==east.Id&&after.Provider==east.Name&&survey.FoundingCounty(after.City)?.Id==west.Id,
            "annexation lost the physical county or changed the founding county");
        Check(survey.County(east),3,0,east.Name);
        Check(survey.County(west),people,0,west.Name);
        Check(survey.Nation(),people+3,0,"after annexation");
        var remaining=survey.Unincorporated(east);
        Check(remaining,0,0,"rural East County after annexation");
        Require(remaining.Land<countryside.Land,"rural area still includes the annexed farm");
        var expanded=survey.City(town.Limits);
        Check(expanded,people+3,0,town.Name);
        Require(expanded.Land+expanded.Water>initial.Land+initial.Water&&
            Near(expanded.Land+expanded.Water,town.Limits.SquareMiles)&&
            town.ResidentsByCounty[east.Id]==3&&town.ResidentsByCounty[west.Id]==people,
            "city area or population split did not refresh on approval");
    }
}
