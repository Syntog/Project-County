using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // Each row runs counterclockwise around the camera tile, starting at the
    // southwest corner. The near tile and each row share their four diagonals.
    uint[] labHorizon=[];
    const float DryHorizon=-9999;
    readonly record struct HorizonSite(float Ground,float Water,int Tint);
    (TerrainMap map,LabTerrainField lab,int revision,int roads) horizonSource;
    (double x,double z,double width) horizonWindow;
    int horizonWaterRevision;
    (int population,int farms,int jobs,int phases) horizonDevelopment;
    float[] distantGroves=[];
    float[] distantHeights=[],distantWater=[],naturalWater=[];
    int[] distantColors=[];
    MapPoint[] horizonLocations=[];
    Dictionary<long,HorizonSite> horizonPage=new(),oldHorizonPage=new();

    // Source pages use absolute quarter-metre coordinates. Adjacent cameras
    // and successive detail bands can share the same physical samples.
    HorizonSite ReadHorizonSite(int x,int z)
    {
        int limit=(int)(Map.ExtentMetres*4);
        x=Math.Clamp(x,0,limit);z=Math.Clamp(z,0,limit);
        long key=((long)x<<32)|(uint)z;
        if(horizonPage.TryGetValue(key,out var site))return site;
        if(!oldHorizonPage.TryGetValue(key,out site))
        {
            var p=new MapPoint(x*.25,z*.25);
            float h=Map.Height(p);
            float w=TerrainSession.SurfaceAt(Map,null,p,true);
            site=new(h,float.IsFinite(w)?w:DryHorizon,ColorAt(p,h,0,""));
        }
        if(horizonPage.Count>=32768)
        {
            oldHorizonPage.Clear();
            (horizonPage,oldHorizonPage)=(oldHorizonPage,horizonPage);
        }
        horizonPage.Add(key,site);
        return site;
    }

    HorizonSite ReadHorizon(MapPoint p,int step,int index)
    {
        if(Map.Atlas?.Lab is {} lab)
        {
            // The old horizon interpolator can put a neighboring lake's
            // stage over a dry slope. Sample the actual ring coordinate.
            var sample=RenderLabPoint(lab,p.X,p.Z,step*.25);
            WriteLabLayers(labHorizon,index,p,sample);
            float ground=Map.LabHeight(p,sample.Ground);
            return new(ground,NaturalLabWater(sample,ground),LabColor(p,ground,sample.Slope,sample));
        }
        int x=(int)(4*p.X/step)*step,z=(int)(4*p.Z/step)*step;
        float u=(float)((4*p.X-x)/step),v=(float)((4*p.Z-z)/step);
        var a=ReadHorizonSite(x,z);
        var b=ReadHorizonSite(x+step,z);
        var c=ReadHorizonSite(x,z+step);
        var d=ReadHorizonSite(x+step,z+step);
        float h=(a.Ground*(1-u)+b.Ground*u)*(1-v)+(c.Ground*(1-u)+d.Ground*u)*v;
        // Choose the nearest source rather than interpolating across a dry
        // bank or between a high lake and a lower river.
        var nearest=v<.5f?(u<.5f?a:b):(u<.5f?c:d);
        int rgb=Blend(Blend(a.Tint,b.Tint,u),Blend(c.Tint,d.Tint,u),v);
        return new(h,nearest.Water>h?nearest.Water:DryHorizon,rgb);
    }

    // Select a stable subset of the same 8.5 m planting lattice as the near
    // forest. These are anchor positions only. Unreal projects each stand to
    // its rendered triangle so a coarse hill never leaves floating trees.
    float[] HorizonGroves(Snapshot s)
    {
        if(s.span>((s.grid is 169 or 505)?26000:16000))return [];
        int stride=1;
        while(s.span/(8.5*stride)>58)stride*=2;
        double spacing=8.5*stride,reach=1.55*s.span;
        float clearance=(float)Math.Min(26,4+s.span*.005);
        var candidates=new List<float>(4800);
        int endX=(int)((s.cx+reach)/spacing),endY=(int)((s.cy+reach)/spacing);
        for(int row=(int)((s.cy-reach)/spacing);row<=endY;row++)
        for(int col=(int)((s.cx-reach)/spacing);col<=endX;col++)
        {
            int i=col*stride,j=row*stride;
            for(int size=stride;size>1;size/=2)
            {
                int choice=(int)(Hash(i/size,j/size)&3);
                i+=(choice&1)*(size/2);
                j+=(choice>>1)*(size/2);
            }
            uint hash=Hash(i+397,j-587);
            double x=(i+.09+((hash>>8)&255)*(.82/256))*8.5;
            double z=(j+.09+((hash>>16)&255)*(.82/256))*8.5;
            if(x<clearance||z<clearance||x>s.extent-clearance||z>s.extent-clearance)continue;
            double distance=Math.Max(Math.Abs(x-s.cx),Math.Abs(z-s.cy));
            if(distance<s.span*.5+clearance||distance>reach)continue;
            double fade=Math.Clamp((reach-distance)/(.85*s.span),0,1);
            if((hash&255)>=fade*256)continue;
            var p=new MapPoint(x,z);
            float density;
            if(Map.IsProcedural||!MarketGroves(p,Map.Height(p),out density))
            {
                if(Map.ForestCleared(p))continue;
                density=Map.World?.ForestCover(x,z)??Map.Woodland(x,z);
            }
            if(density*fade*256<=(hash&255)||Map.Towns.ClearsTrees(p)||Map.Roads.Pick(p,clearance+12,out _)!=null||
                ((Map.Atlas?.Lab==null||HasWaterPage(p))&&Session.WaterCover(p))||Map.Farms.PlotAt(p)?.Wooded==false)continue;
            candidates.Add((float)x);
            candidates.Add((float)z);
        }
        // Thin dense regions evenly rather than cutting off one side.
        if(candidates.Count<=12000)return candidates.ToArray();
        var reduced=new float[12000];
        for(int i=0;i<reduced.Length;i+=2)
        {
            int site=(i*candidates.Count/reduced.Length)&~1;
            reduced[i]=candidates[site];reduced[i+1]=candidates[site+1];
        }
        return reduced;
    }

    void Horizon(Snapshot s)
    {
        bool lab=Map.Atlas?.Lab!=null;
        int HorizonSide=lab?96:48,HorizonRows=lab?64:32,HorizonCount=4*HorizonSide*HorizonRows;
        var source=(Map,Map.Atlas?.Lab,game.GroundRevision,Map.Roads.Revision);
        var view=(s.cx,s.cy,s.span);
        var renew=horizonSource!=source||horizonWindow!=view;
        if(horizonSource!=source)
        {
            horizonPage.Clear();oldHorizonPage.Clear();
            horizonSource=source;
        }
        // Preserve the legacy backdrop. TL8's outermost band only needs to
        // reach the furthest edge, so spend the rings inside the actual map.
        s.horizonScale=Math.Clamp(s.extent/s.span*2,3,12);
        if(Map.Atlas?.Lab!=null && s.span<s.extent)
        {
            double reach=Math.Max(Math.Max(s.cx,s.extent-s.cx),Math.Max(s.cy,s.extent-s.cy));
            s.horizonScale=Math.Clamp(2*reach/s.span,1.000001,12);
        }
        if(renew)
        {
            horizonLocations=new MapPoint[HorizonCount];
            naturalWater=new float[HorizonCount];
            labHorizon=lab?new uint[4*HorizonCount]:[];
            distantHeights=new float[HorizonCount];
            distantColors=new int[HorizonCount];
            int i=0;
            for(int row=1;row<=HorizonRows;row++)
            {
                double radius=.5*s.span*Math.Pow(s.horizonScale,(double)row/HorizonRows);
                int step=1<<Math.Max(0,Math.ILogB(12*radius/HorizonSide));
                for(int side=0;side<4;side++)
                for(int j=0;j<HorizonSide;j++,i++)
                {
                    double t=2.0*j/HorizonSide-1;
                    double dx=side switch {0=>t,1=>1,2=>-t,_=>-1};
                    double dz=side switch {0=>-1,1=>t,2=>1,_=>-t};
                    // CountyHorizon.inl clips each TL8 vertex to this exact
                    // site. A river on the boundary must end at that bank.
                    var p=Bound(new(s.cx+dx*radius,s.cy+dz*radius));
                    horizonLocations[i]=p;
                    var site=ReadHorizon(p,step,i);
                    distantHeights[i]=site.Ground;
                    distantColors[i]=site.Tint;
                    naturalWater[i]=site.Water;
                }
            }
            horizonWindow=view;
        }
        var development=(s.population,s.farms,s.jobs,Map.Towns.PhaseRevision);
        if(renew||development!=horizonDevelopment||horizonWaterRevision!=game.WaterRevision)
        {
            distantGroves=HorizonGroves(s);
            horizonDevelopment=development;
        }
        if(s.naturalView)s.horizonGroves=distantGroves;
        if(renew||horizonWaterRevision!=game.WaterRevision)
        {
            // Never mutate a previously delivered snapshot. Replay can retain it.
            distantWater=(float[])naturalWater.Clone();
            var surfaces=game.Water.Surfaces;
            if(surfaces.Count>0)
            {
                int tiles=Map.SampleCount/WaterFlow.Side;
                for(int i=0;i<HorizonCount;i++)
                {
                    var p=horizonLocations[i];
                    if(!surfaces.ContainsKey(WaterWorld.TileAt(p.X,p.Z,tiles)))continue;
                    float level=TerrainSession.SurfaceAt(Map,surfaces,p,true);
                    distantWater[i]=float.IsFinite(level)&&level>distantHeights[i]?level:DryHorizon;
                }
            }
            horizonWaterRevision=game.WaterRevision;
        }
        s.horizonHeights=distantHeights;
        s.horizonColors=distantColors;
        s.labHorizon=labHorizon;
        s.horizonWater=distantWater;
    }
}
