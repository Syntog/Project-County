using System;
using ProjectCounty.Foundation;
using UnityEditor;
using Debug=UnityEngine.Debug;

public static class TerrainControlsCheck
{
    const int N=WorldAtlas.Size;
    const uint Coastal=0xB5B45276u;

    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("PCW20 terrain controls: "+message);
    }

    struct Survey
    {
        public uint Hash;
        public double Elevation,Roughness,ValleyWidth,Soil,Woodland,BankSoil;
        public int CoastEdges;
    }

    [MenuItem("Project County/Verify Terrain Controls")]
    public static void Verify()
    {
        // The same seed and preset exercise the single-entry watershed
        // cache. Keep measurements only, not eleven full atlases.
        var recipe=new WorldRecipe {version=20,type="CO",seed=360183};
        var baseline=Inspect(recipe);
        Require(baseline.Hash==Coastal,"the default coast differs from PCW19");
        void Check(string name,Action<WorldRecipe> change,Func<Survey,double> measure,bool increases=true)
        {
            var edited=recipe.Copy();
            change(edited);
            var result=Inspect(edited);
            double before=measure(baseline),after=measure(result);
            Debug.Log($"PCW20 {name} 50 to 100. {before:F3} to {after:F3} for {edited.Code}.");
            Require(result.Hash!=baseline.Hash&&(increases?after>before:after<before),name+" had the wrong effect");
        }
        Check("mean elevation",r=>r.relief=100,m=>m.Elevation);
        Check("ridge contrast",r=>r.ruggedness=100,m=>m.Roughness);
        Check("valley width",r=>r.erosion=100,m=>m.ValleyWidth);
        Check("soil fertility",r=>r.moisture=100,m=>m.Soil);
        Check("forest cover",r=>r.forest=100,m=>m.Woodland);
        Check("wetland bank fertility",r=>r.wetlands=100,m=>m.BankSoil,false);
        Check("coast edges",r=>r.coast=100,m=>m.CoastEdges);
        Require(Inspect(recipe).Hash==baseline.Hash,"restoring the preset reused the altered coast");
        Require(Inspect(new WorldRecipe {version=20,type="AR",seed=440809}).Hash==0xEC67C226u,
            "the default archipelago differs from PCW19");
        Require(Inspect(new WorldRecipe {version=20,type="GL",seed=360183}).Hash==0x3B18BED6u,
            "the default inland lake differs from PCW19");
        Debug.Log("PCW20 passed all seven control directions, preset restoration and three PCW19 signatures.");
    }

    // Keep the full preset matrix separate from the routine Windows build.
    [MenuItem("Project County/Verify All Terrain Control Extremes")]
    public static void VerifyExhaustive()
    {
        foreach(string type in new[]{"PL","RH","MT","RV","GL","CO","AR","MX"})
        {
            var recipe=new WorldRecipe {version=20,type=type,seed=type=="AR"?440809:360183};
            foreach(int v in new[]{50,0,100})
            {
                recipe.relief=recipe.ruggedness=recipe.erosion=recipe.moisture=recipe.forest=recipe.wetlands=v;
                recipe.coast=recipe.HasOcean?v:50;
                var m=Inspect(recipe,true);
                Debug.Log($"PCW20 drainage passed for {recipe.Code} with signature {m.Hash:X8}.");
            }
        }
        Debug.Log("PCW20 passed all eight presets at default and both combined advanced extremes.");
    }

    static Survey Inspect(WorldRecipe recipe,bool drainage=false)
    {
        string code=recipe.Code;
        Require(WorldRecipe.TryParse(code,out var restored)&&restored.Code==code,"could not restore "+code);
        var atlas=WorldAtlas.Generate(restored);
        if(drainage)DrainageCheck.Verify(atlas);
        var water=atlas.Water;
        var heights=atlas.Surface;
        var m=new Survey {Hash=WorldGenerationCheck.Fingerprint(atlas)};
        int dry=0,open=0,banks=0,buildable=0;
        for(int z=1;z<N-1;z++)
        for(int x=1,i=z*N+1;x<N-1;x++,i++)
        {
            if((water[i]==1)!=(water[i+1]==1))m.CoastEdges++;
            if((water[i]==1)!=(water[i+N]==1))m.CoastEdges++;
            if(water[i]!=0)continue;
            dry++;
            m.Elevation+=heights[i];
            m.Soil+=atlas.Fertility[i];
            m.Woodland+=atlas.Forest[i];
            if((water[i-1]|water[i+1]|water[i-N]|water[i+N])!=0)
            {
                banks++;
                m.BankSoil+=atlas.Fertility[i];
                continue;
            }
            open++;
            m.Roughness+=Math.Abs(heights[i]-.25*(heights[i-1]+heights[i+1]+heights[i-N]+heights[i+N]));
            if(Math.Abs(heights[i+1]-heights[i])<atlas.CellSize*.05&&
                Math.Abs(heights[i+N]-heights[i])<atlas.CellSize*.05)buildable++;
        }
        var valleys=atlas.Shores.Valleys;
        Require(dry>N*N/10&&open>0&&banks>0&&valleys.Count>0&&buildable>1000,"unusable terrain in "+code);
        Require((m.CoastEdges>0)==recipe.HasOcean,"wrong ocean presence for "+code);
        for(int i=0;i<valleys.Count;i++)m.ValleyWidth+=valleys[i].A.Width;
        m.Elevation/=dry;m.Soil/=dry;m.Woodland/=dry;
        m.Roughness/=open;m.BankSoil/=banks;m.ValleyWidth/=valleys.Count;
        return m;
    }
}
