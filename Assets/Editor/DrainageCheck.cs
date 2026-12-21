using System;
using ProjectCounty.Foundation;
using Debug=UnityEngine.Debug;

public static class DrainageCheck
{
    const int N=WorldAtlas.Size;

    // Verify every path by checking the local recurrence. Strictly increasing
    // area rules out cycles even if thousands of cells share one lake level.
    public static void Verify(WorldAtlas atlas)
    {
        var map=atlas.Drainage??throw new InvalidOperationException("Expected PCW16 drainage.");
        var water=atlas.Water;
        float Head(int cell)=>water[cell]==1?WaterFlow.SeaLevel:atlas.Surface[cell];
        var incoming=new int[N*N];
        int rivers=0,mouths=0,divides=0,lakeOutlets=0;
        long drained=0;
        for(int i=0;i<N*N;i++)
        {
            int next=map.Downstream(i),area=map.Catchment(i),mouth=map.Outlet(i);
            if(area<1||area>N*N||(uint)mouth>=N*N)Fail(i,"invalid area or outlet");
            if(next<0)
            {
                if(next!=-1||mouth!=i||(!Edge(i)&&water[i]!=2))Fail(i,"unexplained drainage sink");
                drained+=area;
            }
            else
            {
                if(next>=N*N||Math.Abs(next%N-i%N)>1||Math.Abs(next/N-i/N)>1)Fail(i,"nonlocal link");
                if(map.Catchment(next)<=area)Fail(i,"drainage cycle or lost upstream cells");
                incoming[next]+=area;
                if(water[i]==3&&water[next]==0)Fail(i,"river emptied onto dry land");
                if(water[i]!=0&&water[next]!=0&&!(Head(next)<=Head(i)))
                    Fail(i,"water rises downstream");
                if(water[i]==2&&water[next]==3)lakeOutlets++;
            }

            if(water[i]==3)rivers++;
            if(water[i]==1||water[i]==2)
            {
                if(mouth!=i||map.EndsAt(i)!=(water[i]==1?WorldAtlas.Destination.Ocean:WorldAtlas.Destination.Lake))
                    Fail(i,"incorrect receiving water");
                continue;
            }
            if(next<0||water[next]==1||water[next]==2)
            {
                var expected=next<0?WorldAtlas.Destination.MapEdge:
                    water[next]==1?WorldAtlas.Destination.Ocean:WorldAtlas.Destination.Lake;
                if(mouth!=i||map.EndsAt(i)!=expected)Fail(i,"incorrect mouth");
                if(water[i]==3)mouths++;
            }
            else if(mouth!=map.Outlet(next))Fail(i,"channel crossed its divide");

            int x=i%N,z=i/N;
            var mark=atlas.LandmarkAt(x,z);
            if((mark&WorldAtlas.Landmark.Outlet)!=0&&mouth!=i)Fail(i,"regional outlet moved");
            if((mark&WorldAtlas.Landmark.Divide)==0)continue;
            divides++;
            if(!(x>0&&Across(i-1)||x<N-1&&Across(i+1)||z>0&&Across(i-N)||z<N-1&&Across(i+N)))
                Fail(i,"divide has no opposite catchment");
            bool Across(int j)=>water[j]==0&&map.Outlet(j)!=mouth&&
                (atlas.LandmarkAt(j%N,j/N)&WorldAtlas.Landmark.Divide)!=0;
        }
        for(int i=0;i<N*N;i++)
            if(map.Catchment(i)!=1+incoming[i])Fail(i,"incorrect contributing area");
        if(drained!=N*N||rivers==0||mouths==0||divides==0)
            throw new InvalidOperationException("Incomplete PCW16 drainage coverage.");
        Debug.Log($"PCW16 drainage passed. {drained} cells, {rivers} river cells, {mouths} mouths, "+
            $"{lakeOutlets} lake outflows and {divides} divide cells.");
    }

    static bool Edge(int i)=>i<N||i>=N*(N-1)||i%N==0||i%N==N-1;
    static void Fail(int i,string message)=>
        throw new InvalidOperationException($"Drainage error at ({i%N}, {i/N}) {message}");
}
