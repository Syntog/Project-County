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
        var map=atlas.Drainage??throw new InvalidOperationException("Expected drainage.");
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
                if(atlas.CorrectedRivers&&i%N!=next%N&&i/N!=next/N)
                {
                    int a=i/N*N+next%N,b=next/N*N+i%N;
                    if(map.Downstream(a)==b||map.Downstream(b)==a)Fail(i,"crossed diagonal flow");
                }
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
        Debug.Log($"Drainage passed. {drained} cells, {rivers} river cells, {mouths} mouths, "+
            $"{lakeOutlets} lake outflows and {divides} divide cells.");
    }

    // Check the actual displaced coordinates as well as the drainage grid.
    // An X cuts through the interiors of both segments. Real confluences
    // meet at a shared endpoint and must be retained.
    public static void VerifyChannels(WorldAtlas atlas)
    {
        var rivers=atlas.Shores.Valleys;
        var creeks=atlas.Shores.Streams;
        // MainSegments repeats narrow river reaches for the fine water mask.
        int total=rivers.Count+creeks.Count-creeks.MainSegments;
        var offsets=new int[N*N+1];
        int[] ids=null;
        Index();
        for(int i=1;i<offsets.Length;i++)offsets[i]+=offsets[i-1];
        ids=new int[offsets[^1]];
        Index();
        for(int cell=0;cell<N*N;cell++)
        for(int i=offsets[cell];i<offsets[cell+1]-1;i++)
        {
            var a=Read(ids[i]);
            for(int j=i+1;j<offsets[cell+1];j++)
                if(a.Crosses(Read(ids[j])))Fail(cell,$"channel axes {ids[i]} and {ids[j]} cross without joining");
        }
        Debug.Log($"Verified {total} river and tributary segments without crossings.");

        Axis Read(int i)
        {
            if(i<rivers.Count)
            {
                var r=rivers[i];
                return new Axis(r.A.X,r.A.Z,r.B.X,r.B.Z);
            }
            var s=creeks[creeks.MainSegments+i-rivers.Count];
            return new Axis(s.X0,s.Z0,s.X1,s.Z1);
        }
        int Bin(float v)=>Math.Clamp((int)(v/atlas.CellSize),0,N-1);
        void Index()
        {
            for(int i=0;i<total;i++)
            {
                var a=Read(i);
                int x0=Bin(Math.Min(a.X,a.U)),x1=Bin(Math.Max(a.X,a.U));
                int z0=Bin(Math.Min(a.Z,a.V)),z1=Bin(Math.Max(a.Z,a.V));
                for(int z=z0;z<=z1;z++)
                for(int x=x0;x<=x1;x++)
                {
                    int cell=z*N+x;
                    if(ids==null)offsets[cell]++;else ids[--offsets[cell]]=i;
                }
            }
        }
    }

    readonly struct Axis
    {
        public readonly float X,Z,U,V;
        public Axis(float x,float z,float u,float v){X=x;Z=z;U=u;V=v;}
        double Side(float x,float z)=>(x-X)*(double)(V-Z)-(z-Z)*(double)(U-X);
        public bool Crosses(Axis other)=>Side(other.X,other.Z)*Side(other.U,other.V)<0&&
            other.Side(X,Z)*other.Side(U,V)<0;
    }

    static bool Edge(int i)=>i<N||i>=N*(N-1)||i%N==0||i%N==N-1;
    static void Fail(int i,string message)=>
        throw new InvalidOperationException($"Drainage error at ({i%N}, {i/N}) {message}");
}
