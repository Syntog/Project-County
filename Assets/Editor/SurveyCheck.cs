using System;
using System.Collections.Generic;
using System.IO;
using ProjectCounty.Foundation;
using UnityEngine;

public static class SurveyCheck
{
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Terrain survey: "+message);
    }

    public static void Verify(GeneratedWorld world,TerrainMap terrain=null)
    {
        int count=world.Recipe.counties;
        var map=world.Counties;
        bool distributed=world.Recipe.version>=6;
        if(distributed)VerifySites(world,terrain??new TerrainMap(world:world));
        else Require(map.Areas.Count==count*2,"expected one PCW5 city per county");
        var edges=new HashSet<int>();
        int banks=0,sites=0,wet=0,ridges=0,survey=0,longest=0;
        double area=0;
        const int N=WorldAtlas.Size;
        double cell=world.CellSize;
        for(int i=0;i<count;i++)
        {
            var county=map.Find("county-"+i);
            var city=map.Find("city-"+i);
            Require(county!=null&&!county.IsCity&&city!=null&&city.IsCity,"missing jurisdiction");
            area+=county.SquareMiles;
            Require(map.CityAt(city.Label)==city&&map.CountyAt(city.Label)==county&&
                map.RelatedAreas(city).Count==1&&(distributed||map.RelatedAreas(county).Count==1),"city has wrong parent");
            Require(world.Shores.Signed(city.Label.X,city.Label.Z)<0&&
                world.Shores.Signed(county.Label.X,county.Label.Z)<0,"label in water");
            foreach(var p in city.Perimeter)
            {
                Require(county.Contains(p,false),"city escaped its county");
                sites++;
                if(Math.Abs(world.Shores.Signed(p.X,p.Z))<.15)banks++;
            }
            foreach(int edge in county.Ring)Require(edges.Add(edge),"duplicate directed edge");
        }
        Require(Math.Abs(area-world.Recipe.ExtentMiles*world.Recipe.ExtentMiles)<.001,"county partition has a gap or overlap");
        foreach(int edge in edges)
        {
            var line=map.BorderPoints(Math.Abs(edge)-1);
            if(!edges.Contains(-edge))
            {
                foreach(var p in line)
                    Require(p.x==0||p.z==0||p.x==world.ExtentMetres||p.z==world.ExtentMetres,"one-sided county edge");
                continue;
            }
            if(edge<0)continue;
            int run=0;
            for(int k=1;k<line.Count;k++)
            {
                double x=(line[k-1].x+line[k].x)*.5,z=(line[k-1].z+line[k].z)*.5;
                survey++;
                int u=(int)(x/cell),v=(int)(z/cell);
                bool river=false;
                if(world.Shores.Signed(x,z)>=0)
                {
                    for(int a=Math.Max(u-2,0);a<=Math.Min(N-1,u+2)&&!river;a++)
                    for(int b=Math.Max(v-2,0);b<=Math.Min(N-1,v+2);b++)
                        if(world.Atlas.Water[b*N+a]==3){river=true;break;}
                }
                if(river){wet++;longest=Math.Max(longest,++run);}
                else run=0;
                if(u<6||v<6||u>=N-6||v>=N-6)continue;
                int j=v*N+u;
                var h=world.Atlas.Surface;
                if(h[j]>Math.Min(Math.Max(h[j-6],h[j+6]),Math.Max(h[j-6*N],h[j+6*N]))+15)ridges++;
            }
        }
        Debug.Log($"Survey {world.Recipe.Code} with {survey} segments, {wet} along rivers, {ridges} on ridges, longest water run {longest}, {banks}/{sites} city vertices near banks.");
        if(!distributed)Require(banks>sites/12,"city boundaries missed the nearby banks");
        if(world.Recipe.type=="RV")Require(longest>=100,"no continuous river boundary");
        if(world.Recipe.type=="MT"&&world.Recipe.hills>=50)Require(ridges>survey/5,"mountain borders missed the ridges");
    }

    static void VerifySites(GeneratedWorld world,TerrainMap terrain)
    {
        var map=world.Counties;
        using var session=new TerrainSession(terrain);
        var types=new SortedDictionary<string,int>(StringComparer.Ordinal);
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seats=new HashSet<string>();
        int counties=0,sites=0,remote=0;
        double outlying=world.ExtentMetres/4;
        foreach(var area in map.Areas)
        {
            if(!area.IsCity){counties++;continue;}
            sites++;
            var p=area.Label;
            var county=map.CountyAt(p);
            Require(county!=null&&area.CountyId==county.Id&&map.CityAt(p)==area,
                "wrong county or conflicting center for "+area.Id);
            var parents=map.RelatedAreas(area);
            Require(parents.Count==1&&parents[0]==county,"ambiguous county for "+area.Id);
            foreach(var v in area.Perimeter)
                Require(county.Contains(v,false),"a surveyed settlement crosses a county boundary");
            if(area.IsCountySeat)
                Require(seats.Add(county.Id)&&map.SeatOf(county)==area,"ambiguous seat of "+county.Id);
            Require(area.SettlementType is "Regional city" or "Small city" or "Town" or "Village" or "Hamlet",
                "unknown settlement type for "+area.Id);
            Require(!string.IsNullOrWhiteSpace(area.SiteReason),"missing site reason for "+area.Id);
            Require(names.Add(area.Name),"duplicate settlement name: "+area.Name);
            types.TryGetValue(area.SettlementType,out int frequency);
            types[area.SettlementType]=frequency+1;
            var land=terrain.Suitability.At(p.X,p.Z);
            Require(terrain.WaterKind(p.X,p.Z)==0&&land.Buildable&&session.CanPlaceTownOn(p),
                $"{area.Id} on {world.Recipe.Code} is wet or unbuildable (grade {land.Grade}, drainage {land.Drainage})");
            Require(Street(session,p,100,out _),"no usable street through "+area.Id+" on "+world.Recipe.Code);
            double dx=p.X-world.Start.X,dz=p.Z-world.Start.Z;
            if(dx*dx+dz*dz>outlying*outlying)remote++;
        }
        Require(counties==world.Recipe.counties&&seats.Count==counties,"missing county or designated seat");
        for(int i=0;i<counties;i++)
        {
            var county=map.Find("county-"+i);
            Require(map.SeatOf(county)==map.Find("city-"+i),"the founding seat lost its ID in "+county.Id);
        }
        if(world.Recipe.Code is "PCW6-RV-004812-84-36-67-50-11" or "PCW7-RV-004812-84-36-67-50-11")
            Require(types.Count>=3&&remote>0&&sites>counties,"the River Valley lacks varied, outlying settlements");
        Debug.Log($"System 02 {world.Recipe.Code}: {sites} surveyed sites, {seats.Count} seats, {types.Count} types, "+
            $"{remote} beyond {world.Recipe.ExtentMiles/4} miles from ({world.Start.X:F0}, {world.Start.Z:F0}). "+string.Join(", ",types));
    }

    public static void CompareSites(TerrainMap original,TerrainMap replay)
    {
        // Start the second inspection at the opposite end of the directory.
        // Local terrain and property queries must not change the initial survey.
        var areas=original.Jurisdictions.Areas;
        for(int i=areas.Count-1;i>=0;i--)
        {
            var a=areas[i];
            if(!a.IsCity)continue;
            var b=replay.Jurisdictions.Find(a.Id);
            Require(b!=null&&b.Label.X==a.Label.X&&b.Label.Z==a.Label.Z&&b.Name==a.Name&&
                b.SettlementType==a.SettlementType&&b.SiteReason==a.SiteReason&&
                b.CountyId==a.CountyId&&b.IsCountySeat==a.IsCountySeat,"site changed on replay: "+a.Id);
            Require(replay.Suitability.At(b.Label.X,b.Label.Z).Equals(original.Suitability.At(a.Label.X,a.Label.Z)),
                "land changed at "+a.Id);
        }
    }

    internal static bool Street(TerrainSession session,MapPoint p,double reach,out RoadRequest road)
    {
        for(int i=0;i<4;i++)
        {
            double dx=reach*Math.Cos(i*Math.PI/4),dz=reach*Math.Sin(i*Math.PI/4);
            road=RoadRequest.Between(new MapPoint(p.X-dx,p.Z-dz),new MapPoint(p.X+dx,p.Z+dz),
                null,type:RoadType.LocalStreet);
            if(session.PreviewRoad(road).CanBuild)return true;
        }
        road=default;
        return false;
    }

    public static void FoundCity(GeneratedWorld world)
    {
        var terrain=new TerrainMap(world:world,manualRoadsOnly:true);
        using var session=new TerrainSession(terrain);
        var city=world.Counties.Find("city-0");
        var p=city.Label;
        Require(terrain.Towns.Towns.Count==0,"city founded without player input");
        Require(Street(session,p,225,out var street)&&session.BuildRoad(street)&&session.PlaceTown(p),
            "could not found the city on its starter street");
        Require(terrain.Towns.Towns[1].Limits==city,"founding replaced the city's surveyed limits");
        Debug.Log("City founding passed inside "+city.Name+".");
    }

    // Fast editor-only entry point for rerunning distribution and growth on a single seed.
    [UnityEditor.MenuItem("Project County/Verify Settlement Distribution")]
    public static void VerifySettlements()
    {
        var world=GeneratedWorld.Generate(new WorldRecipe{type="PL",counties=4});
        Verify(world);
        GrowNeighbors(world);
    }

    public static void GrowNeighbors(GeneratedWorld world)
    {
        var terrain=new TerrainMap(world:world,manualRoadsOnly:true);
        using var session=new TerrainSession(terrain);
        session.SetSimulationSpeed(0);
        double seconds=session.Clock.Seconds;
        void Grow(int turns)
        {
            for(int i=0;i<turns;i++)
                terrain.Towns.Advance(seconds+=5.1,p=>terrain.WaterKind(p.X,p.Z)!=0);
        }

        // Develop the outlying community first. Its population should already
        // exceed that of the seat when both centers become active.
        foreach(var neighbor in world.Counties.Areas)
        {
            if(!neighbor.IsCity||neighbor.IsCountySeat)continue;
            var county=world.Counties.Find(neighbor.CountyId);
            var seat=world.Counties.SeatOf(county);
            if(!Street(session,neighbor.Label,300,out var marketRoad)||
                !Street(session,seat.Label,300,out var seatRoad))continue;
            Require(session.BuildRoad(marketRoad)&&session.PlaceTown(neighbor.Label),
                "could not found the second community on its surveyed street: "+neighbor.Name);
            Require(RegionalRoadCheck.AddJobs(terrain,session,terrain.Towns.InArea(neighbor.Id)),"no market employer");
            Grow(5);
            Require(session.BuildRoad(seatRoad)&&session.PlaceTown(seat.Label),
                "could not found the county seat on its surveyed street: "+seat.Name);
            var market=terrain.Towns.InArea(neighbor.Id);
            var capital=terrain.Towns.InArea(seat.Id);
            // A new economic phase field republishes the same perimeter.
            bool SameLimits(JurisdictionMap.Area a,JurisdictionMap.Area b)=>
                a.Id==b.Id&&System.Linq.Enumerable.SequenceEqual(a.Perimeter,b.Perimeter);
            Require(market!=null&&capital!=null&&SameLimits(market.Limits,neighbor)&&SameLimits(capital.Limits,seat),
                "two settlements in the same county did not retain distinct limits");
            int larger=market.HouseholdCount,smaller=capital.HouseholdCount;
            Require(larger>smaller,"the secondary town did not grow past the county seat");
            Require(RegionalRoadCheck.AddJobs(terrain,session,capital),"no employer at the seat");
            Grow(4);
            Require(market.HouseholdCount>larger&&capital.HouseholdCount>smaller,
                "two neighboring cities did not both grow on available frontage");
            Require(terrain.Jurisdictions.SeatOf(county)?.Id==seat.Id&&seat.IsCountySeat&&!neighbor.IsCountySeat,
                "the larger settlement took the administrative role");
            Debug.Log($"System 02: {county.Name} kept {seat.Name} as seat. Households grew from {smaller} to "+
                $"{capital.HouseholdCount} there and from {larger} to {market.HouseholdCount} in {neighbor.Name}.");
            RestoreMany(terrain,capital,seatRoad);
            return;
        }
        throw new InvalidOperationException("No same-county pair with usable street frontage in the Plains fixture.");
    }

    [Serializable] sealed class SeededMap
    {
        public int version=7,generator=2;
        public string worldCode;
        public TerrainMap.SavedSample[] samples=Array.Empty<TerrainMap.SavedSample>();
        public TownRecord[] towns=new TownRecord[257];
        public RoadRecord[] roads=new RoadRecord[257];
    }

    // Translate one real street and its first three lots onto distinct dry sites.
    // This exercises the public save loader without running 257 parcel searches.
    static void RestoreMany(TerrainMap original,TownSimulation.Town model,RoadRequest seatRoad)
    {
        var world=original.World;
        var fixture=new SeededMap{worldCode=world.Recipe.Code};
        var template=JsonUtility.ToJson(new TownRecord{homes=new[]{model.Homes[0],model.Homes[1],model.Homes[2]}});
        int n=0,pair=-1;
        for(int i=0;i<4096&&n<fixture.towns.Length;i++)
        {
            var p=new MapPoint(world.Start.X+1000*(i%64-32),world.Start.Z+1000*(i/64-32));
            if(world.Shores.Signed(p.X,p.Z)>-1||world.Counties.CityAt(p)!=null)continue;
            double dx=p.X-model.Center.X,dz=p.Z-model.Center.Z;
            int id=n+1;
            var road=original.Roads.Roads[model.Roads[0]].Road;
            road.id=id;road.x0+=dx;road.x1+=dx;road.z0+=dz;road.z1+=dz;
            road.y0=original.Height(road.Start)+.45f;
            road.y1=original.Height(road.End)+.45f;
            var town=JsonUtility.FromJson<TownRecord>(template);
            town.id=id;town.x=p.X;town.z=p.Z;town.roads=new[]{id};town.wait=300;
            // Two occupied towns inside even the hamlet spacing guideline
            // must still be able to add homes. Leave the other schedules idle.
            if(pair<0&&n>0&&Math.Abs(p.X-fixture.towns[n-1].x-1000)<.001&&fixture.towns[n-1].z==p.Z)
            {
                pair=id-1;
                fixture.towns[n-1].wait=town.wait=5;
            }
            town.decision=new TownGrowthDecision{townId=id,roadId=id,action="Founded"};
            for(int h=0;h<town.homes.Length;h++)
            {
                town.homes[h].x+=dx;town.homes[h].z+=dz;
                var lot=town.homes[h].parcel;
                lot.roadId=id;lot.accessX+=dx;lot.accessZ+=dz;
                foreach(var ring in lot.boundary)
                    for(int j=0;j<ring.points.Length;j++){ring.points[j].x+=dx;ring.points[j].z+=dz;}
            }
            fixture.roads[n]=road;
            fixture.towns[n++]=town;
        }
        Require(n==257&&pair>0,"missing adjacent dry sites for the large settlement fixture");
        var terrain=new TerrainMap(world:world,manualRoadsOnly:true);
        string path=Path.Combine(Path.GetTempPath(),"County-sites-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            File.WriteAllText(path,JsonUtility.ToJson(fixture));
            terrain.Load(path);
        }
        finally {if(File.Exists(path))File.Delete(path);}
        Require(terrain.Towns.Towns.Count==257&&terrain.Towns.Towns[257].Homes[0].parcel.roadId==257,
            "the save loader dropped a town or its property beyond 256");
        using var session=new TerrainSession(terrain);
        Require(RegionalRoadCheck.AddJobs(terrain,session,terrain.Towns.Towns[pair])&&
            RegionalRoadCheck.AddJobs(terrain,session,terrain.Towns.Towns[pair+1]),"missing employers in the restored pair");
        terrain.Towns.Advance(5.1,p=>terrain.WaterKind(p.X,p.Z)!=0);
        Require(terrain.Towns.Towns[pair].Homes.Count>3&&terrain.Towns.Towns[pair+1].Homes.Count>3,
            "the survey spacing prevented a pair of towns 1 km apart from adding homes");
        Require(session.BuildRoad(seatRoad)&&session.PlaceTown(model.Center)&&
            terrain.Towns.Towns.Count==258&&terrain.Towns.Towns[258].Limits.Id==model.Limits.Id,
            "a restored region prevented founding a new settlement beyond 256");
        Debug.Log("System 02 restored 257 distinct towns, grew two 1 km apart and founded settlement 258.");
    }

    public static void Stress()
    {
        foreach(int seed in new[]{0,999999,1717,428421})
        foreach(string type in new[]{"AR","MX","RV","CO","PL","GL","MT","RH"})
        {
            var r=new WorldRecipe{seed=seed,type=type,counties=seed==1717?5:16,
                lakes=seed%2==0?0:100,rivers=seed==999999?0:80,hills=seed==0?0:100};
            if(r.HasOcean)r.ocean=seed==1717?0:100;
            Verify(GeneratedWorld.Generate(r));
        }
    }
}
