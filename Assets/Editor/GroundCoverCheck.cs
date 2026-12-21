using System;
using System.IO;
using ProjectCounty.Foundation;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class GroundCoverCheck
{
    const double Step=TerrainMap.Spacing;
    static MapPoint Point(int x,int z)=>new(x*Step,z*Step);
    static int Grid(double metres)=>(int)Math.Round(metres/Step);

    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Ground cover: "+message);
    }

    [MenuItem("Project County/Verify Ground Cover")]
    public static void Verify()
    {
        VerifyLibrary();
        var world=GeneratedWorld.Generate(new WorldRecipe{version=18,type="MT",seed=608831});
        var map=new TerrainMap(world:world,manualRoadsOnly:true);
        VerifyTerrain(map);
        VerifyLot(map);
        Debug.Log("Ground cover passed. Swale, cliff apron, river terrace, paved verge, building pads, survey and saved grading.");
    }

    static void VerifyLibrary()
    {
        const string folder="CountyGround";
        var material=Resources.Load<Material>(folder+"/Field");
        Require(material&&material.enableInstancing&&material.mainTexture&&
            material.mainTexture==Resources.Load<Texture2D>(folder+"/GroundAtlas"),"missing instanced field material or atlas");
        int count=0;
        foreach(char group in "EF")
        for(int family=1;family<=8;family++)
        for(int shape=1;shape<=4;shape++)
        {
            int levels=group=='F'||family==1?2:family<=5?3:4;
            uint previous=uint.MaxValue;
            for(int lod=0;lod<levels;lod++)
            {
                string id=$"MC_{group}{family:D2}_{shape:D2}_LOD{lod}";
                var mesh=Resources.Load<Mesh>(folder+"/"+id);
                Require(mesh&&mesh.name==id&&mesh.vertexCount>=3&&mesh.subMeshCount==1&&
                    mesh.GetTopology(0)==MeshTopology.Triangles&&mesh.bounds.size.sqrMagnitude>0&&
                    mesh.HasVertexAttribute(VertexAttribute.Normal)&&mesh.HasVertexAttribute(VertexAttribute.Color)&&
                    mesh.HasVertexAttribute(VertexAttribute.TexCoord0),"missing geometry or vertex data for "+id);
                uint indices=mesh.GetIndexCount(0);
                Require(indices>0&&indices%3==0&&indices<previous,"invalid detail reduction for "+id);
                previous=indices;
                count++;
            }
        }
        Require(count==168&&Resources.LoadAll<Mesh>(folder).Length==count,"unexpected terrain mesh inventory");
    }

    static Vector4 Cover(TerrainMap map,int x,int z)
    {
        var grade=map.Gradient(Point(x,z));
        var normal=new Vector3(-grade.x,1,-grade.y).normalized;
        return GroundCover.Sample(map,x,z,map.Sample(x,z),normal);
    }

    static void VerifyTerrain(TerrainMap map)
    {
        // Grid stations on PCW18 Mountains 608831. The cross-section is dry,
        // away from any channel, with a shallow swale between two shoulders.
        var low=Cover(map,4724,682);
        foreach(int x in new[]{4720,4728})
        {
            var shoulder=Cover(map,x,682);
            Require(map.Sample(x,682)>map.Sample(4724,682)&&low.x>shoulder.x+.2f&&
                low.y+.15f<shoulder.y,"the low point failed to collect moisture");
        }
        var face=Cover(map,31128,53692);
        var apron=Cover(map,31132,53696);
        Require(map.Sample(31128,53692)>map.Sample(31132,53696)+40&&
            map.Gradient(Point(31128,53692)).magnitude>1&&apron.z>face.z+.4f,"loose stone missed the slope break");

        // Walk from a bend's exposed inner bar toward the higher terrace.
        var bar=Cover(map,58629,45482);
        var terrace=Cover(map,58622,45482);
        Require(map.WaterKind(58629*Step,45482*Step)==0&&map.Sample(58622,45482)>map.Sample(58629,45482)+1&&
            bar.w>.5f&&terrace.w<.1f&&bar.x>terrace.x+.4f&&bar.y<terrace.y,"river deposits did not recede above the bank");
    }

    static void VerifyLot(TerrainMap map)
    {
        var city=map.Jurisdictions.Find("city-0").Label;
        int x=Grid(city.X),z=Grid(city.Z);
        var centre=Point(x,z);
        var lot=Point(x,z+6);
        Require(Work(map,0,0)==Vector3.zero,"untouched land marked as worked");
        map.BeginStroke();
        map.Dab(centre,520,1,8,BrushMode.Flatten,map.Height(centre)-3);
        map.EndStroke();
        using(var session=new TerrainSession(map))
        {
            Require(session.BuildRoad(RoadRequest.Between(Point(x-18,z),Point(x+18,z),null,
                type:RoadType.PavedCounty)),"rejected test road");
            Require(session.PlaceTown(centre),"missing starter homes");
        }
        CheckWorks(map);
        var before=Survey(map);
        Require(before.survey.Buildable&&before.priority>0,"ineligible test lot");
        int initial=QualitySettings.GetQualityLevel();
        try
        {
            foreach(int quality in new[]{0,QualitySettings.names.Length-1})
            {
                QualitySettings.SetQualityLevel(quality,false);
                CheckWorks(map);
                VerifyTerrain(map);
                Require(before.Equals(Survey(map)),"visual quality changed the lot survey");
            }
        }
        finally {QualitySettings.SetQualityLevel(initial,false);}

        string path=Path.Combine(Path.GetTempPath(),"Ground-cover-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            map.Save(path);
            var restored=new TerrainMap(world:map.World,manualRoadsOnly:true);
            restored.Load(path);
            CheckWorks(restored);
            Require(before.Equals(Survey(restored)),"saved lot or land-use scores changed");
        }
        finally {if(File.Exists(path))File.Delete(path);}

        (float height,float soil,SiteSurvey survey,float priority) Survey(TerrainMap m)
        {
            var site=m.Suitability.At(lot.X,lot.Z);
            return (m.Height(lot),m.Fertility(lot),site,site.HousingPriority(m.ConversionPolicy,.5f));
        }

        Vector3 Work(TerrainMap m,int dx,int dz)=>new GroundWork(m,1).Sample(x+dx,z+dz,m.Sample(x+dx,z+dz));

        void CheckWorks(TerrainMap m)
        {
            var edge=Work(m,6,1);
            Require(Work(m,0,6).x>.9f&&Work(m,6,0).y==1&&edge.y>0&&edge.y<1&&
                Work(m,6,2).y==0&&Work(m,0,6).z==0,"lost cut or road shoulder");
            Require(m.Towns.Towns.Count==1&&m.Towns.Towns[1].Homes.Count>=3,"missing homes");
            foreach(var home in m.Towns.Towns[1].Homes)
                Require(Work(m,Grid(home.x)-x,Grid(home.z)-z).z==1,"unprotected building pad");
        }
    }
}
