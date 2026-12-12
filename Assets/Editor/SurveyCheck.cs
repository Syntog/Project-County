using System;
using System.Collections.Generic;
using ProjectCounty.Foundation;
using UnityEngine;

public static class SurveyCheck
{
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Terrain survey: "+message);
    }

    public static void Verify(GeneratedWorld world)
    {
        int count=world.Recipe.counties;
        var map=world.Counties;
        Require(map.Areas.Count==count*2,"expected one city per county");
        var edges=new HashSet<int>();
        int banks=0,sites=0,wet=0,ridges=0,survey=0,longest=0;
        double area=0;
        const int N=WorldAtlas.Size;
        const double cell=TerrainMap.Extent/N;
        for(int i=0;i<count;i++)
        {
            var county=map.Find("county-"+i);
            var city=map.Find("city-"+i);
            Require(county!=null&&!county.IsCity&&city!=null&&city.IsCity,"missing jurisdiction");
            area+=county.SquareMiles;
            Require(map.CityAt(city.Label)==city&&map.CountyAt(city.Label)==county&&
                map.RelatedAreas(city).Count==1&&map.RelatedAreas(county).Count==1,"city has wrong parent");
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
        Require(Math.Abs(area-1000000)<.001,"county partition has a gap or overlap");
        foreach(int edge in edges)
        {
            var line=map.BorderPoints(Math.Abs(edge)-1);
            if(!edges.Contains(-edge))
            {
                foreach(var p in line)
                    Require(p.x==0||p.z==0||p.x==TerrainMap.Extent||p.z==TerrainMap.Extent,"one-sided county edge");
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
        Require(banks>sites/12,"city boundaries missed the nearby banks");
        if(world.Recipe.type=="RV")Require(longest>=100,"no continuous river boundary");
        if(world.Recipe.type=="MT"&&world.Recipe.hills>=50)Require(ridges>survey/5,"mountain borders missed the ridges");
    }

    public static void FoundCity(GeneratedWorld world)
    {
        var terrain=new TerrainMap(world:world,manualRoadsOnly:true);
        using var session=new TerrainSession(terrain);
        var city=world.Counties.Find("city-0");
        var p=city.Label;
        Require(terrain.Towns.Towns.Count==0,"city founded without player input");
        Require(session.BuildRoad(RoadRequest.Between(new MapPoint(p.X-225,p.Z),
            new MapPoint(p.X+225,p.Z),null,type:RoadType.LocalStreet))&&session.PlaceTown(p),
            "could not found the city on its starter street");
        Require(terrain.Towns.Towns[1].Limits==city,"founding replaced the city's surveyed limits");
        Debug.Log("City founding passed inside "+city.Name+".");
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
