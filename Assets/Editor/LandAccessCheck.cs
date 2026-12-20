using System;
using System.IO;
using ProjectCounty.Foundation;
using UnityEngine;

public static class LandAccessCheck
{
    public static void VerifyBounds(TerrainMap map)
    {
        double edge=map.ExtentMetres;
        foreach(double x in new[]{0,edge})
        foreach(double z in new[]{0,edge})
            if(map.Suitability.At(x,z).Access.Road!=0)
                throw new InvalidOperationException("Empty map granted road access at the rim.");
        void Outside(double x,double z)
        {
            try {map.Suitability.At(x,z);}
            catch(ArgumentOutOfRangeException){return;}
            throw new InvalidOperationException($"Survey returned access outside {edge} m at {x}, {z}.");
        }
        Outside(-1,0);
        Outside(0,-1);
        Outside(edge+1,edge);
        Outside(edge,edge+1);
    }

    // Build through the same tools as the player. The street between the two
    // approaches runs underneath the bridge and above the tunnel. Only the
    // west and east streets may join the raised and buried routes.
    public static void Run()
    {
        var map=new TerrainMap(manualRoadsOnly:true);
        VerifyBounds(map);
        using var session=new TerrainSession(map);
        var origin=map.Jurisdictions.Find("kingsford").Label;
        MapPoint At(int x,int z)=>new(origin.X+x,origin.Z+z);
        map.BeginStroke();
        map.Dab(origin,1650,1,5,BrushMode.Flatten,150);
        map.EndStroke();

        int Place(MapPoint start,MapPoint end,RoadStructure mode=RoadStructure.Surface,
            RoadType type=RoadType.LocalStreet)
        {
            var request=RoadRequest.Between(start,end,null,type:type);
            request.structure=mode;
            RoadNetwork.Path path=null;
            if(!session.BuildRoad(request,p=>path=p)||path==null||path.Road.structure!=mode)
                throw new InvalidOperationException($"Land access fixture failed to build {mode}. "+
                    session.PreviewRoad(request).Error);
            return path.Road.id;
        }

        Place(At(-360,-450),At(-360,680));
        Place(At(360,-450),At(360,680));
        Place(At(0,-450),At(0,680));
        // Include intermediate junctions between the two routes. Trips must
        // still find the detour after the short crossing disappears.
        for(int z=120;z<=360;z+=120)Place(At(-360,z),At(-520,z));
        int Bridge()=>Place(At(-360,0),At(360,0),RoadStructure.Bridge,RoadType.Collector);
        int bridge=Bridge();
        int tunnel=Place(At(-360,500),At(360,500),RoadStructure.Tunnel);
        if(!session.PlaceTown(At(360,-200)))throw new InvalidOperationException("Could not found the test town.");

        var lot=At(-390,-110);
        SiteSurvey Read(TerrainMap terrain,MapPoint point)=>terrain.Suitability.At(point.X,point.Z);
        var direct=Read(map,lot);
        if(Read(map,At(180,10)).Access.Road!=0||Read(map,At(180,510)).Access.Road!=0)
            throw new InvalidOperationException("Structure granted frontage away from the approaches.");
        var isolated=Read(map,At(25,30));
        if(isolated.Access.Road<=0||isolated.Access.Jobs!=0||isolated.Access.Freight!=0)
            throw new InvalidOperationException("A grade-separated crossing became a junction.");

        session.RemoveRoad(bridge);
        var around=Read(map,lot);
        session.RemoveRoad(tunnel);
        var cut=Read(map,lot);
        Bridge();
        var reopened=Read(map,lot);
        if(!(direct.Access.Jobs>around.Access.Jobs&&around.Access.Jobs>0&&cut.Access.Jobs==0&&
            cut.Access.Center==0&&direct.Access.Road==cut.Access.Road&&direct.Access.Freight>cut.Access.Freight&&
            direct.Access.Jobs==reopened.Access.Jobs))
            throw new InvalidOperationException($"Unexpected jobs {direct.Access.Jobs}, {around.Access.Jobs}, {cut.Access.Jobs}, {reopened.Access.Jobs}.");
        if(!(direct.Housing>around.Housing&&around.Housing>cut.Housing&&reopened.Housing==direct.Housing))
            throw new InvalidOperationException($"Unexpected housing {direct.Housing}, {around.Housing}, {cut.Housing}, {reopened.Housing}.");

        string path=Path.Combine(Path.GetTempPath(),"LandAccess-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            map.Save(path);
            var copy=new TerrainMap(manualRoadsOnly:true);
            copy.Load(path);
            if(!Read(copy,lot).Equals(reopened)||!Read(copy,At(25,30)).Equals(isolated))
                throw new InvalidOperationException("Structure access changed on save and reload.");

            // The survey cache is already warm. Jobs must appear without a
            // road revision, a simulation tick or a new settlement.
            var middle=At(25,30);
            if(!session.PlaceIndustry(At(25,-240),IndustryKind.Factory))
                throw new InvalidOperationException("Could not place the test factory.");
            var factory=Read(map,middle);
            if(factory.Access.Jobs<=0||factory.Housing<=isolated.Housing||factory.Access.Customers!=0)
                throw new InvalidOperationException("A new factory did not supply jobs independently of residents.");
            if(!session.PlaceIndustry(At(25,250),IndustryKind.Plaza))
                throw new InvalidOperationException("Could not place the test plaza.");
            var plaza=Read(map,middle);
            if(plaza.Access.Jobs<=factory.Access.Jobs||plaza.Housing<=factory.Housing||!Read(map,lot).Equals(reopened))
                throw new InvalidOperationException("Factory plaza pull or grade separation was lost.");

            int link=Place(At(-360,-370),At(0,-370));
            if(Read(map,lot).Access.Jobs<=reopened.Access.Jobs)
                throw new InvalidOperationException("A connected neighborhood could not reach the factory plaza.");
            session.RemoveRoad(link);
            if(!Read(map,lot).Equals(reopened)||!Read(map,middle).Equals(plaza))
                throw new InvalidOperationException("Industrial jobs persisted across a severed route.");
            map.Save(path);
            copy.Load(path);
            if(!Read(copy,lot).Equals(reopened)||!Read(copy,middle).Equals(plaza))
                throw new InvalidOperationException("Loading over a previous survey lost workplace routes.");
        }
        finally {if(File.Exists(path))File.Delete(path);}
        Debug.Log($"Land access OK. Housing via bridge {direct.Housing}, tunnel detour {around.Housing}, "+
            $"disconnected {cut.Housing}, reopened {reopened.Housing}. Factory jobs, grade separation and save round trip passed.");
    }
}
