using System;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    const int OverviewSize=256;
    string overviewSeed;
    int[] overviewLand;
    // The wire format includes a height and water plane even for a color-only raster.
    readonly float[] overviewPlane=new float[OverviewSize*OverviewSize];

    Snapshot CaptureOverview()
    {
        var seed=Map.World?.Recipe.Code??"Cedar Coast";
        double extent=Map.ExtentMetres;
        if(overviewLand==null||overviewSeed!=seed)
        {
            overviewLand=OverviewLand(Map,extent);
            overviewSeed=seed;
        }
        // Redraw from the cached relief to clear demolished roads. No detailed scene
        // objects or full-map terrain tiles are requested from the simulation.
        int[] pixels=(int[])overviewLand.Clone();
        foreach(var path in Map.Roads.Roads.Values)OverviewRoad(path,extent,pixels);
        return new Snapshot
        {
            seed=seed,grid=OverviewSize,extent=extent,span=extent,cx=extent*.5,cy=extent*.5,
            heights=overviewPlane,water=overviewPlane,colors=pixels,roads=Map.Roads.Roads.Count
        };
    }

    static int[] OverviewLand(TerrainMap map,double extent)
    {
        const int size=OverviewSize,stride=WorldAtlas.Size/size;
        var pixels=new int[size*size];
        var atlas=map.Atlas;
        for(int z=0;z<size;z++)
        for(int x=0;x<size;x++)
        {
            double tone,wet;
            if(atlas==null)
            {
                tone=TerrainMap.BaseHeight((x+.5)*extent/size,(z+.5)*extent/size);
                wet=tone<=0?1:0;
            }
            else
            {
                // Integrate the shoreline over the entire pixel, including channels
                // that pass between atlas cell centers on older generated landscapes.
                int start=z*stride*WorldAtlas.Size+x*stride;
                int mid=start+stride/2*(WorldAtlas.Size+1);
                int coverage=0;
                bool river=false;
                for(int row=0;row<stride;row++)
                for(int k=start+row*WorldAtlas.Size,end=k+stride;k<end;k++)
                {
                    int fraction=atlas.Shores==null?(atlas.Water[k]==0?0:255):atlas.Shores.Coverage(k);
                    coverage+=fraction;
                    if(fraction>0&&atlas.Water[k]==3)river=true;
                }
                tone=atlas.Shores==null?atlas.Ground[mid]:atlas.MapTone(atlas.Surface[mid]);
                wet=coverage*(river?3.5:1)/(255*stride*stride);
            }
            int land=Blend(0x43745a,0xbeb078,tone/450);
            // World Z increases northwards. Texture rows run top to bottom.
            pixels[(size-1-z)*size+x]=Blend(land,0x205572,wet);
        }
        return pixels;
    }

    static void OverviewRoad(RoadNetwork.Path path,double extent,int[] pixels)
    {
        const int size=OverviewSize;
        var type=path.Road.type;
        int color=type switch
        {
            RoadType.Interstate or RoadType.DividedHighway or RoadType.RegionalHighway=>0xff8b73,
            RoadType.PavedCounty=>0xffe292,
            RoadType.Arterial=>0xffb268,
            RoadType.Collector=>0xa1c7ff,
            RoadType.RuralGravel or RoadType.NarrowLane=>0xddb090,
            _=>0xf1f5fc
        };
        int Project(double value)=>Math.Clamp((int)(value/extent*size),0,size-1);
        var stations=path.Stations;
        if(stations.Length==0)return;
        int x=Project(stations[0].Point.X),y=size-1-Project(stations[0].Point.Z);
        pixels[y*size+x]=color;
        // Decimate by world scale, always including the final station.
        double last=0;
        for(int i=1;i<stations.Length;i++)
        {
            if(i<stations.Length-1 && (!path.Road.curved || stations[i].Distance-last<extent/(size*3)))continue;
            last=stations[i].Distance;
            int nextX=Project(stations[i].Point.X),nextY=size-1-Project(stations[i].Point.Z);
            int steps=Math.Max(Math.Abs(nextX-x),Math.Abs(nextY-y));
            for(int j=1;j<=steps;j++)
            {
                double t=j/(double)steps;
                int a=(int)Math.Round(x+(nextX-x)*t),b=(int)Math.Round(y+(nextY-y)*t);
                pixels[b*size+a]=color;
            }
            x=nextX;y=nextY;
        }
    }
}
