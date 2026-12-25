using System;
using System.IO;
using System.Threading;
using Clipper2Lib;
using ProjectCounty.Foundation;
using UnityEditor;
using UnityEngine;

public static class EconomyCheck
{
    [MenuItem("Project County/Verify Economic Growth")]
    public static void Verify()
    {
        var farm=Run(null);
        var factory=Run(IndustryKind.Factory);
        var plaza=Run(IndustryKind.Plaza);
        Require(farm.score>0&&farm.score<factory.score&&factory.score<plaza.score&&plaza.score<=100,
            $"Expected increasing economic desirability, got {farm.score}, {factory.score}, {plaza.score}.");
        Require(farm.households==0&&factory.households>0&&plaza.households>factory.households,
            $"Expected distinct settlement sizes, got {farm.households}, {factory.households}, {plaza.households} households.");
        VerifyAccessAndDemand();
        Debug.Log("Economic growth passed for farms, factories, plazas, street access and changing demand.");
    }

    static (int households,int score) Run(IndustryKind? kind)
    {
        var map=new TerrainMap(manualRoadsOnly:true);
        using var session=new TerrainSession(map);
        double middle=TerrainMap.Extent*.5;
        var center=new MapPoint(TerrainMap.ShoreX(middle)+21500,middle+8000);
        MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
        map.BeginStroke();map.Dab(center,1250,1,7,BrushMode.Flatten,100);map.EndStroke();
        Require(!session.PlaceIndustry(At(0,30),IndustryKind.Factory)&&map.Towns.Workplaces.Count==0,
            "A factory was placed without street access.");
        Require(session.BuildRoad(RoadRequest.Between(At(-800,0),At(800,0),null,
            type:kind.HasValue?RoadType.LocalStreet:RoadType.RuralGravel)),"The economy test street failed.");
        double time=session.Clock.Seconds;
        for(int i=0;i<8;i++)map.Towns.Advance(time+=5.1,_=>false);
        Require(map.Towns.Towns.Count==0,"A street without any employers founded a settlement.");

        MapPoint anchor;
        var occupied=new Paths64();
        if(kind.HasValue)
        {
            foreach(int x in new[]{-135,135})
                Require(session.BuildRoad(RoadRequest.Between(At(x,-500),At(x,500),null,type:RoadType.LocalStreet)),
                    "The economy test cross street failed.");
            var click=At(0,30);
            Require(session.PreviewIndustry(click,kind.Value,out var preview,out var error),"Industry preview failed. "+error);
            Require(session.PlaceIndustry(click,kind.Value)&&map.Towns.Workplaces.Count==1,"Industry placement failed.");
            var workplace=map.Towns.Workplaces[0];
            Require(!session.PlaceIndustry(click,kind.Value)&&map.Towns.Workplaces.Count==1,
                "A second workplace occupied the same property.");
            Require(workplace.kind==kind.Value&&JsonUtility.ToJson(preview)==JsonUtility.ToJson(workplace.site),
                "The built industry differed from the preview.");
            anchor=workplace.site.Point;
            occupied.AddRange(Polygon(workplace.site.parcel.boundary));
            session.RemoveRoad(workplace.site.parcel.roadId);
            Require(map.Roads.Roads.ContainsKey(workplace.site.parcel.roadId),"The workplace lost its only access road.");
        }
        else
        {
            for(int i=0;i<20&&map.Farms.Farms.Count==0;i++)map.Farms.Advance(time+=2,_=>false);
            Require(map.Farms.Farms.Count==1,"The rural road failed to attract a farm.");
            anchor=map.Farms.Farms[1].Home;
        }

        int roads=map.Roads.Roads.Count;
        var local=map.Towns.EconomyAt(anchor);
        Require(local.Farms+local.Factories+local.Plazas==1&&local.Score>map.Towns.EconomyAt(At(5000,0)).Score,
            "The employer's economic influence was missing or did not fall with distance.");
        map.Towns.Advance(time+=20,_=>false,false);
        Require(map.Towns.Towns.Count==0,"Paused simulation founded a settlement.");
        for(int i=0;i<3;i++)map.Towns.Advance(time+=5.1,_=>true);
        Require(map.Towns.Towns.Count==0,"A settlement grew on flooded land.");
        if(!kind.HasValue)
        {
            for(int i=0;i<150;i++)map.Towns.Advance(time+=5.1,_=>false);
            Require(local.Farms==1&&local.Households>0&&map.Towns.Towns.Count==0&&map.Roads.Roads.Count==roads,
                "A farm founded a settlement or lost its local jobs.");
            // A real industrial site on the opposite side of the road still
            // contributes demand but cannot start a town beside the farmhouse.
            double x=anchor.X-center.X,side=anchor.Z>center.Z?-1:1;
            Require(session.PlaceIndustry(At(x,side*30),IndustryKind.Factory),
                "Could not place the farm-adjacent factory.");
            Require(map.Towns.EconomyAt(anchor).Factories==1&&map.Towns.EconomyAt(map.Towns.Workplaces[0].site.Point).Farms==1,
                "The industrial site was outside farm reach.");
            for(int i=0;i<32;i++)map.Towns.Advance(time+=5.1,_=>false);
            Require(map.Towns.Towns.Count==0,"A nearby employer founded a city inside the farmhouse buffer.");
            var restored=RoundTrip(map);
            using var replay=new TerrainSession(restored);
            for(int i=1;i<=32;i++)restored.Towns.Advance(i*5.1,_=>false);
            Require(restored.Towns.Towns.Count==0&&restored.Farms.Farms.Count==1&&restored.Towns.Workplaces.Count==1,
                "Reloading the farm and nearby factory did not preserve the rural area.");
            Require(replay.PlaceIndustry(At(x>0?-660:660,side*30),IndustryKind.Factory),
                "Could not place a second factory away from the farm.");
            for(int i=33;i<=64;i++)restored.Towns.Advance(i*5.1,_=>false);
            Require(restored.Towns.Towns.Count==1&&restored.Towns.Towns[1].Automatic&&
                restored.Towns.Towns[1].Center.Equals(restored.Towns.Workplaces[1].site.Point),
                "The distant factory should be the only site to start a settlement.");
            var manual=At(x+(x>0?-155:155),side*15);
            Require(session.PlaceTown(manual)&&map.Towns.Towns.Count==1&&!map.Towns.Towns[1].Automatic,
                "The farmhouse buffer prevented a player from placing a city.");
            Debug.Log("Farm founding check passed. Jobs retained, rural area preserved on reload, distant growth and manual city allowed.");
            return (0,local.Score);
        }
        int stalled=0;
        for(int i=0;i<150&&stalled<6;i++)
        {
            map.Towns.Advance(time+=5.1,_=>false);
            if(!map.Towns.Towns.TryGetValue(1,out var active))continue;
            if(active.HouseholdCount>=active.HouseholdTarget)break;
            stalled=active.Stalled?stalled+1:0;
        }
        Require(map.Towns.Towns.Count==1,"Expected one autonomous settlement.");
        var town=map.Towns.Towns[1];
        Require(map.Roads.Roads.Count==roads+town.Roads.Count-1,
            "A road was duplicated or created outside the employment settlement.");
        int settledRoads=map.Roads.Roads.Count;
        for(int i=0;i<4;i++)map.Towns.Advance(time+=5.1,_=>false);
        Require(map.Roads.Roads.Count==settledRoads,"The town built streets after satisfying demand.");
        Debug.Log($"{kind} drew {town.HouseholdCount}/{town.HouseholdTarget} households in " +
            $"{town.Homes.Count} buildings. Desirability {local.Score}/100. {town.LastDecision.reason}");
        Require(town.Automatic&&town.Homes.Count>0&&town.HouseholdCount==town.HouseholdTarget&&
            town.HouseholdTarget==local.Households&&town.Stage==TownSimulation.Classification(town.HouseholdCount*3),
            "The settlement did not stabilize at the expected stage and demand.");
        foreach(var home in town.Homes)
        {
            var shape=Polygon(home.parcel.boundary);
            Require(map.Roads.Roads.ContainsKey(home.parcel.roadId)&&
                Math.Abs(Clipper.Area(Clipper.Intersect(shape,occupied,FillRule.NonZero)))<=.5,
                "An automatic lot overlapped occupied land or lacked road access.");
            occupied.AddRange(shape);
        }
        if(kind==IndustryKind.Factory)CheckRestore(map,town,At(-660,-30));
        return (town.HouseholdCount,local.Score);
    }

    static void VerifyAccessAndDemand()
    {
        var map=new TerrainMap(manualRoadsOnly:true);
        using var session=new TerrainSession(map);
        double middle=TerrainMap.Extent*.5;
        var center=new MapPoint(TerrainMap.ShoreX(middle)+21500,middle+8000);
        MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
        void Road(double x1,double z1,double x2,double z2)=>Require(session.BuildRoad(
            RoadRequest.Between(At(x1,z1),At(x2,z2),null,type:RoadType.LocalStreet)),"Access test road failed.");
        map.BeginStroke();map.Dab(center,950,1,6,BrushMode.Flatten,100);map.EndStroke();
        Road(-85,0,85,0);
        Road(-300,135,300,135);
        Require(session.PlaceIndustry(At(0,24),IndustryKind.Factory),"Access fixture could not place a factory.");
        double time=session.Clock.Seconds;
        void Run(int steps,bool flooded=false)
        {
            for(int i=0;i<steps;i++)map.Towns.Advance(time+=5.1,p=>flooded&&
                (Math.Abs(p.X-center.X)>48||Math.Abs(p.Z-center.Z)>41&&Math.Abs(p.Z-center.Z-135)>34));
        }
        // With open ground, the town now supplies its own streets. Isolate the
        // disconnected frontage behind flooding until the water recedes.
        // Under the food-market economy a single processor can fit its
        // workforce on the full road. Limit the dry strip so that even
        // infill and duplex upgrades leave demand for a new street.
        Run(32,true);
        var town=map.Towns.Towns[1];
        int constrained=town.HouseholdCount;
        Require(town.Stalled&&constrained<town.HouseholdTarget&&town.Roads.Count==1,
            $"Growth ignored flooded frontage. {constrained}/{town.HouseholdTarget} households, {town.Roads.Count} streets.");
        foreach(var home in town.Homes)Require(home.parcel.roadId==1,"Housing jumped to a disconnected road.");
        Run(45);
        Require(town.HouseholdCount>constrained&&town.Roads.Count>1,
            $"Expected a new street and resumed growth as water receded. {constrained} to {town.HouseholdCount} households, {town.Roads.Count} streets.");
        int original=town.HouseholdTarget;
        var before=map.Towns.EconomyAt(center);
        if(!session.PlaceIndustry(At(-248,155),IndustryKind.Factory))
            Require(session.PlaceIndustry(At(248,155),IndustryKind.Factory),"An additional employer could not open.");
        var after=map.Towns.EconomyAt(center);
        Require(after.Score>before.Score&&after.Score<=100&&town.HouseholdTarget>=original*2&&town.HouseholdTarget<=original*2+1,
            "Nearby jobs did not raise desirability and housing demand.");
        Run(48);
        Require(map.Towns.Towns.Count==1&&town.HouseholdCount>original&&town.HouseholdCount<=town.HouseholdTarget,
            "New demand was ignored or counted in more than one settlement.");
        Debug.Log($"A short road limited the town to {constrained} households. More frontage and jobs brought it to {town.HouseholdCount}.");
    }

    static TerrainMap RoundTrip(TerrainMap original)
    {
        string path=Path.Combine(Path.GetTempPath(),"County-economy-"+Guid.NewGuid().ToString("N")+".json");
        var restored=new TerrainMap(manualRoadsOnly:true);
        try{original.Save(path);restored.Load(path);}
        finally{if(File.Exists(path))File.Delete(path);}
        return restored;
    }

    static void CheckRestore(TerrainMap original,TownSimulation.Town town,MapPoint secondFactory)
    {
        var restored=RoundTrip(original);
        CheckCopy(restored);
        var remote=new TerrainMap(manualRoadsOnly:true);
        using var host=new TerrainSession(restored);
        using var guest=new TerrainSession(remote);
        host.SetSimulationSpeed(0);
        host.Host(0);guest.Join("127.0.0.1",host.Port);
        Wait(()=>guest.Ready);
        CheckCopy(remote);
        Require(guest.PlaceIndustry(secondFactory,IndustryKind.Factory),"Guest could not request a workplace.");
        Wait(()=>restored.Towns.Workplaces.Count==2&&remote.Towns.Workplaces.Count==2);
        Require(JsonUtility.ToJson(restored.Towns.Workplaces[1])==JsonUtility.ToJson(remote.Towns.Workplaces[1]),
            "Replicated workplace geometry differed from the host.");
        host.SetAutomaticFarms(false);
        host.SetSimulationSpeed(10);
        Wait(()=>remote.Towns.Towns.TryGetValue(2,out var newTown)&&newTown.HouseholdCount>=4);
        var local=restored.Towns.Towns[2];
        var replica=remote.Towns.Towns[2];
        Require(replica.Automatic&&local.HouseholdTarget==replica.HouseholdTarget&&
            JsonUtility.ToJson(local.Homes[0])==JsonUtility.ToJson(replica.Homes[0]),
            "A live guest did not receive the new settlement and its first home.");

        void CheckCopy(TerrainMap copy)
        {
            Require(copy.Towns.Workplaces.Count==1&&
                JsonUtility.ToJson(copy.Towns.Workplaces[0])==JsonUtility.ToJson(original.Towns.Workplaces[0])&&
                copy.Towns.Towns.TryGetValue(town.Id,out var other)&&other.Automatic&&
                other.HouseholdCount==town.HouseholdCount&&other.HouseholdTarget==town.HouseholdTarget,
                "Restoring or joining lost the workplace or its settlement demand.");
        }
        void Wait(Func<bool> done)
        {
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while(!done()&&watch.ElapsedMilliseconds<8000){host.Pump();guest.Pump();Thread.Sleep(8);}
            Require(done(),"Economic update did not synchronize. "+host.Status+" / "+guest.Status);
        }
    }

    static Paths64 Polygon(System.Collections.Generic.IReadOnlyList<FarmRing> rings)
    {
        var region=new Paths64();
        foreach(var ring in rings)
        {
            var path=new Path64();
            foreach(var v in ring.points)path.Add(new Point64(Math.Round(v.x*100),Math.Round(v.z*100)));
            region.Add(path);
        }
        return region;
    }

    static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
}
