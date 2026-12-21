using System;
using System.Collections.Generic;
using ProjectCounty.Foundation;
using UnityEditor;
using Debug=UnityEngine.Debug;

public static class RegionalLandformCheck
{
    const int N=WorldAtlas.Size;

    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Regional terrain: "+message);
    }

    static void VerifyCoast()
    {
        // Exercise both directions of the watershed cache with the same seed and preset.
        const string coast="PCW14-CO-360183-50-50-50-50";
        var original=Generate(coast);
        uint first=WorldGenerationCheck.Fingerprint(original);
        uint old=WorldGenerationCheck.Fingerprint(Generate("PCW13-CO-360183-50-50-50-50"));
        Require(first!=old,"PCW14 and PCW13 shared a watershed");
        var replay=Generate(coast);
        Require(WorldGenerationCheck.Fingerprint(replay)==first,"reopening the same code moved the coast");
        var found=WorldAtlas.Landmark.None;
        for(int z=0;z<N;z++)
        for(int x=0;x<N;x++)
        {
            var mark=original.LandmarkAt(x,z);
            if(mark!=replay.LandmarkAt(x,z))throw new InvalidOperationException("Regional landmarks moved");
            found|=mark;
        }
        Require(found==(WorldAtlas.Landmark.Divide|WorldAtlas.Landmark.Outlet|WorldAtlas.Landmark.Coast),
            "missing coastal watershed landmarks");
        Inspect(replay,"CO");
        Debug.Log($"Regional terrain replay passed. PCW13 coast {old:X8}, PCW14 coast {first:X8}.");
    }

    [MenuItem("Project County/Verify Regional Landforms")]
    public static void Verify()
    {
        VerifyCoast();
        double Sample(string type)=>Inspect(Generate($"PCW14-{type}-360183-50-50-50-50"),type);
        double plains=Sample("PL"),hills=Sample("RH"),mountains=Sample("MT");
        Require(plains>0&&hills>plains*2&&mountains>hills*2,
            $"expected increasing local relief, got {plains:F1}, {hills:F1}, {mountains:F1} m");
        Require(Sample("MX")>plains*2,"mixed world lost its uplands");
        Sample("GL");
        Sample("RV");
        Sample("AR");
        Debug.Log("All eight PCW14 landforms passed.");
    }

    static WorldAtlas Generate(string code)
    {
        Require(WorldRecipe.TryParse(code,out var recipe)&&recipe.Code==code,"invalid code "+code);
        var atlas=WorldAtlas.Generate(recipe);
        Require(recipe.ExtentMiles==500&&atlas.ExtentMetres==804672&&atlas.CellSize*N==804672,
            "incorrect scale for "+code);
        return atlas;
    }

    static double Inspect(WorldAtlas atlas,string type)
    {
        // Compare dry ground over ~4 miles in both directions. Ignore ocean depth,
        // lake beds and the absolute elevation of a plateau when measuring relief.
        int count=0,gentle=0,ocean=0;
        double relief=0;
        var water=atlas.Water;
        var h=atlas.Ground;
        for(int z=0;z<N-16;z+=8)
        for(int x=0;x<N-16;x+=8)
        {
            int i=z*N+x;
            if(water[i]==1)ocean++;
            if(water[i]!=0||water[i+16]!=0||water[i+16*N]!=0)continue;
            relief+=Math.Abs(h[i+16]-h[i])+Math.Abs(h[i+16*N]-h[i]);
            count++;
            if(atlas.Fertility[i]>=50&&Math.Max(Math.Abs(h[i+1]-h[i]),Math.Abs(h[i+N]-h[i]))<atlas.CellSize*.05)
                gentle++;
        }
        Require(gentle>100,type+" lacks gentle, fertile land");
        Require((ocean>0)==(type=="CO"||type=="AR"||type=="MX"),type+" ocean presence");
        // The default mountain passes should join the valley floors across both
        // axes below 750 m. Allow river crossings, but not routes through lakes.
        if(type=="MT")
            Require(Regions(i=>water[i]!=2&&atlas.Surface[i]<750,N,axes:2)>0,"lost the low mountain passes");
        if(type=="AR")
            Require(Regions(i=>water[i]!=1,N*N/400)>=3,"expected three substantial islands separated by sea");
        if(type=="GL")
            Require(Regions(i=>water[i]==2,N*N/25)>0,"missing large connected inland lake");
        if(type=="RV")
            Require(Regions(i=>water[i]>=2,N,axes:1)>0,"river does not join opposite map edges");
        return relief/(2*count);
    }

    // Use the drainage grid's eight-neighbour connectivity. Count land across
    // river mouths and inland lakes so a river cannot masquerade as a strait.
    static int Regions(Func<int,bool> include,int minimum,int axes=0)
    {
        var seen=new bool[N*N];
        var queue=new Queue<int>();
        int regions=0;
        for(int start=0;start<seen.Length;start++)
        {
            if(seen[start]||!include(start))continue;
            seen[start]=true;
            queue.Enqueue(start);
            int cells=0;
            bool west=false,east=false,south=false,north=false;
            while(queue.Count>0)
            {
                int i=queue.Dequeue(),x=i%N,z=i/N;
                cells++;
                west|=x==0;east|=x==N-1;south|=z==0;north|=z==N-1;
                for(int b=Math.Max(0,z-1);b<=Math.Min(N-1,z+1);b++)
                for(int a=Math.Max(0,x-1);a<=Math.Min(N-1,x+1);a++)
                {
                    int j=b*N+a;
                    if(seen[j]||!include(j))continue;
                    seen[j]=true;
                    queue.Enqueue(j);
                }
            }
            int spans=(west&&east?1:0)+(south&&north?1:0);
            if(cells>=minimum&&spans>=axes)regions++;
        }
        return regions;
    }
}
