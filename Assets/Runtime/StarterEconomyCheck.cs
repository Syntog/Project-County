using System;
using System.IO;
using ProjectCounty.Foundation;
using UnityEngine;

public static class StarterEconomyCheck
{
    public static void Verify()
    {
        var idle=StarterEconomy.Grocery(0,0);
        Require(idle.Jobs==0&&idle.Households==0&&idle.Sales==0,"A shop without customers created jobs.");
        var store=StarterEconomy.Grocery(1920,1920);
        var factory=StarterEconomy.Processor(40,store.LocalGoods);
        Require(factory.Jobs==34&&factory.Households==27&&factory.Profit>0,"Export contract cannot support its workers.");
        Require(store.Jobs==2&&store.Households==1&&store.Profit>0,"Local demand did not support grocery jobs.");
        Require(StarterEconomy.Processor(40,0).Jobs<factory.Jobs,"Local demand did not increase processor jobs.");
        Require(factory.LocalGoods==store.LocalGoods&&factory.LocalGoods+factory.ExportedGoods==factory.Goods,
            "Local transfers double-counted goods.");
        Require(store.LocalGoods+store.ImportedGoods==store.Goods,"Store inventory is not balanced.");
        var imported=StarterEconomy.Grocery(1920,0);
        Require(imported.ImportedGoods==1920&&imported.Profit<store.Profit,"External supply was not priced separately.");
        var saturated=StarterEconomy.Grocery(1e9,1e9);
        Require(saturated.Jobs==StarterEconomy.GroceryMaxJobs&&saturated.Goods==9600,"Capacity exceeded.");
        // Integration: build existing road and place both new commercial and legacy industrial sites.
        var map=new TerrainMap(manualRoadsOnly:true);
        using var session=new TerrainSession(map);
        double middle=TerrainMap.Extent*.5;
        var center=new MapPoint(TerrainMap.ShoreX(middle)+21500,middle+8000);
        MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
        map.BeginStroke();map.Dab(center,950,1,7,BrushMode.Flatten,100);map.EndStroke();
        Require(session.BuildRoad(RoadRequest.Between(At(-800,0),At(800,0),null,type:RoadType.LocalStreet)),
            "Could not lay the test road.");
        Require(session.PlaceIndustry(At(-100,30),IndustryKind.Grocery),"Grocery parcel failed.");
        Require(map.Towns.WorkplaceEconomy(map.Towns.Workplaces[0]).Jobs==0,"Empty grocery created employment.");
        double time=session.Clock.Seconds;
        for(int i=0;i<8;i++)map.Towns.Advance(time+=5.1,_=>false);
        Require(map.Towns.Towns.Count==0,"An empty store founded an unsupported settlement.");
        Require(session.PlaceIndustry(At(100,30),IndustryKind.Factory),"Processor parcel failed.");
        Require(map.Towns.WorkplaceEconomy(map.Towns.Workplaces[1]).Households==25,"Processor demand was not derived.");
        for(int i=0;i<160;i++)map.Towns.Advance(time+=5.1,_=>false);
        Require(map.Towns.Towns.Count==1,"Expected one industry-led settlement.");
        var town=map.Towns.Towns[1];
        var grocery=map.Towns.WorkplaceEconomy(map.Towns.Workplaces[0]);
        Require(town.HouseholdCount>0&&town.HouseholdCount<=town.HouseholdTarget,
            "Homes exceeded economically supported demand.");
        Require(grocery.Goods>0&&grocery.ImportedGoods==0,"Connected store did not buy local food.");
        string path=Path.Combine(Path.GetTempPath(),"County-food-economy-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            map.Save(path);
            var restored=new TerrainMap(manualRoadsOnly:true);
            restored.Load(path);
            var restoredStore=restored.Towns.WorkplaceEconomy(restored.Towns.Workplaces[0]);
            Require(restored.Towns.Workplaces[0].kind==IndustryKind.Grocery&&
                restoredStore.Jobs==grocery.Jobs&&restoredStore.Goods==grocery.Goods&&
                restored.Towns.Towns[1].HouseholdTarget==town.HouseholdTarget,
                "Save/reload changed the grocery model or market.");
        }
        finally{if(File.Exists(path))File.Delete(path);}
        var modelRoot=new GameObject("Economy model test");
        try
        {
            using var view=new TownView(modelRoot.transform,map);
            bool storeMesh=false,factoryMesh=false;
            foreach(var filter in modelRoot.GetComponentsInChildren<MeshFilter>(true))
            {
                if(filter.sharedMesh==null||filter.sharedMesh.vertexCount==0)continue;
                if(filter.sharedMesh.name=="Grocery store")storeMesh=true;
                if(filter.sharedMesh.name=="Food processor")factoryMesh=true;
            }
            Require(storeMesh&&factoryMesh,"The processor or grocery building did not generate a mesh.");
        }
        finally{UnityEngine.Object.Destroy(modelRoot);}
        VerifyGeneratedCity();
        Debug.Log($"Starter economy passed: {town.HouseholdCount}/{town.HouseholdTarget} homes; {grocery.Jobs} grocery jobs, {grocery.LocalGoods} local goods/month.");
    }
    static void VerifyGeneratedCity()
    {
        Require(WorldRecipe.TryParse("PCW5-RV-004812-84-36-67-50-11-U",out var recipe),"Seeded fixture recipe invalid.");
        var map=new TerrainMap(manualRoadsOnly:true,world:GeneratedWorld.Generate(recipe));
        var center=map.World.Counties.Find("city-0").Label;
        MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
        map.BeginStroke();map.Dab(center,750,1,12,BrushMode.Flatten,100);map.EndStroke();
        using var session=new TerrainSession(map);
        Require(session.BuildRoad(RoadRequest.Between(At(-350,0),At(350,0),null,type:RoadType.LocalStreet))&&
            session.PlaceTown(center),"Could not place a generated city.");
        var town=map.Towns.Towns[1];
        Require(town.EconomicGrowth&&!town.Automatic,"Placed city is not using the economic gate.");
        int initial=town.HouseholdCount;
        double time=session.Clock.Seconds;
        for(int i=0;i<15;i++)map.Towns.Advance(time+=5.1,_=>false);
        Require(town.HouseholdCount==initial&&town.HouseholdTarget==0&&town.Development.forecast==0,
            "Placed city grew without employment.");
        Require(session.PlaceIndustry(At(-260,30),IndustryKind.Factory)||
            session.PlaceIndustry(At(260,30),IndustryKind.Factory),"Could not place processor in generated city.");
        map.Towns.RefreshEconomy();
        Require(town.HouseholdTarget>initial,"New employer did not support housing in the placed city.");
        for(int i=0;i<20;i++)map.Towns.Advance(time+=5.1,_=>false);
        Require(town.HouseholdCount<=town.HouseholdTarget&&town.Development.forecast<=(int)Math.Ceiling(town.HouseholdTarget*1.2),
            "Neighborhood planning exceeded economically supported housing demand.");
    }
    static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
}
