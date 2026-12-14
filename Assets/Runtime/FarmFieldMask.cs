using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    internal static class FarmFieldMask
    {
        const double EdgeBand=2.4;
        const double SegmentReach=1.25;
        internal static byte RowAngle(FarmParcel parcel)=>
            (byte)Mathf.RoundToInt(Mathf.Repeat(parcel.rowAngle+Mathf.PI,Mathf.PI*2)/(Mathf.PI*2)*255);

        readonly struct ParcelCover
        {
            public readonly FarmBounds Bounds;
            public readonly FarmRing[] Rings;
            public readonly byte Tone,Pattern,Cover;
            public ParcelCover(FarmBounds bounds,FarmRing[] rings,byte tone,byte pattern,byte cover)
            {Bounds=bounds;Rings=rings;Tone=tone;Pattern=pattern;Cover=cover;}
        }

        internal static Color32[] Bake(FarmSimulation farms,double left,double bottom,double span,int resolution,
            out Color32[] edges)
        {
            return Bake(Fields(),left,bottom,span,resolution,true,out edges);

            IEnumerable<ParcelCover> Fields()
            {
                double padding=span/resolution*EdgeBand;
                foreach(var plot in farms.PlotsIn(left-padding,bottom-padding,left+span+padding,bottom+span+padding))
                {
                    if(plot.Record.land==FarmLand.Verge)continue;
                    byte tint=(byte)(FarmPlotGeometry.Roll(unchecked((uint)(plot.Owner.Id*8437+plot.Record.id)))*255);
                    // Keep the original wheat and woodland codes. The land
                    // shader samples these categories at texel centres.
                    byte cover=plot.Record.land switch
                    {
                        FarmLand.Pasture=>64,FarmLand.Orchard=>192,FarmLand.Woodland=>255,_=>128
                    };
                    yield return new ParcelCover(plot.Bounds,plot.Record.rings,tint,RowAngle(plot.Record),cover);
                }
            }
        }

        internal static Color32[] BakeCity(TownSimulation towns,double left,double bottom,double span,int resolution)
        {
            return Bake(Lawns(),left,bottom,span,resolution,false,out _);

            IEnumerable<ParcelCover> Lawns()
            {
                double padding=span/resolution*EdgeBand;
                var area=new FarmBounds(left-padding,bottom-padding,left+span+padding,bottom+span+padding);
                foreach(var claim in towns.ClaimsIn(area))
                    if(claim.Rural!=null)
                    {
                        foreach(var home in claim.Rural.homes)
                        {
                            var lawn=TownSimulation.RuralLawn(home);
                            var b=FarmPlotGeometry.Bounds(FarmPlotGeometry.Paths(lawn));
                            if(b.Overlaps(area))yield return new ParcelCover(b,lawn,(byte)(claim.SurfaceVariant*51),0,255);
                        }
                    }
                    else if(claim.Boundary is {Length:>0})
                        yield return new ParcelCover(claim.Bounds,claim.Boundary,(byte)(claim.SurfaceVariant*51),0,255);
            }
        }

        static Color32[] Bake(IEnumerable<ParcelCover> parcels,double left,double bottom,double span,int resolution,
            bool trackEdges,out Color32[] edges)
        {
            double spacing=span/resolution;
            int width=resolution+2,area=width*width;
            double band=spacing*EdgeBand;
            double reach=spacing*SegmentReach,range=band+reach;
            Color32[] pixels=null;
            edges=null;
            bool[] inside=null;
            float[] distance=null,nearestEdge=null;
            var cuts=new List<double>();
            foreach(var plot in parcels)
            {
                var b=plot.Bounds;
                int xMin=Math.Max(0,PixelMin(b.Left-band,left)),xMax=Math.Min(width-1,PixelMax(b.Right+band,left));
                int zMin=Math.Max(0,PixelMin(b.Bottom-band,bottom)),zMax=Math.Min(width-1,PixelMax(b.Top+band,bottom));
                if(xMin>xMax||zMin>zMax)continue;
                pixels??=new Color32[area];inside??=new bool[area];distance??=new float[area];
                if(trackEdges&&edges==null)
                {
                    edges=new Color32[area];
                    nearestEdge=new float[area];
                    Array.Fill(nearestEdge,(float)(band*band));
                }
                for(int row=zMin;row<=zMax;row++)
                {
                    Array.Clear(inside,row*width+xMin,xMax-xMin+1);
                    Array.Fill(distance,(float)band,row*width+xMin,xMax-xMin+1);
                    cuts.Clear();
                    double z=Sample(row,bottom);
                    foreach(var ring in plot.Rings)
                    {
                        var points=ring.points;
                        for(int i=0,j=points.Length-1;i<points.Length;j=i++)
                        {
                            var a=points[j];var c=points[i];
                            if((a.z>z)!=(c.z>z))cuts.Add(a.x+(c.x-a.x)*(z-a.z)/(c.z-a.z));
                        }
                    }
                    cuts.Sort();
                    for(int i=1;i<cuts.Count;i+=2)
                    {
                        int first=Math.Max(xMin,PixelMin(cuts[i-1],left));
                        int last=Math.Min(xMax,PixelMax(cuts[i],left));
                        if(first<=last)Array.Fill(inside,true,row*width+first,last-first+1);
                    }
                }
                foreach(var ring in plot.Rings)
                {
                    var points=ring.points;
                    for(int i=0,j=points.Length-1;i<points.Length;j=i++)
                    {
                        var a=points[j];var c=points[i];
                        double dx=c.x-a.x,dz=c.z-a.z,length=dx*dx+dz*dz;
                        if(length<1e-6)continue;
                        double meters=Math.Sqrt(length),tx=dx/meters,tz=dz/meters;
                        int low=Math.Max(zMin,PixelMin(Math.Min(a.z,c.z)-band,bottom));
                        int high=Math.Min(zMax,PixelMax(Math.Max(a.z,c.z)+band,bottom));
                        for(int row=low;row<=high;row++)
                        {
                            double z=Sample(row,bottom);
                            double t0=0,t1=1;
                            if(Math.Abs(dz)>.0001)
                            {
                                double p=(z-band-a.z)/dz,q=(z+band-a.z)/dz;
                                t0=Math.Clamp(Math.Min(p,q),0,1);t1=Math.Clamp(Math.Max(p,q),0,1);
                            }
                            double edge0=a.x+t0*dx,edge1=a.x+t1*dx;
                            int first=Math.Max(xMin,PixelMin(Math.Min(edge0,edge1)-band,left));
                            int last=Math.Min(xMax,PixelMax(Math.Max(edge0,edge1)+band,left));
                            for(int x=first;x<=last;x++)
                            {
                                double px=Sample(x,left)-a.x,pz=z-a.z;
                                double t=Math.Clamp((px*dx+pz*dz)/length,0,1);
                                px-=t*dx;pz-=t*dz;
                                int at=row*width+x;
                                double squared=px*px+pz*pz;
                                if(squared<distance[at]*distance[at])distance[at]=(float)Math.Sqrt(squared);
                                // Keep a field boundary even when both sides are cultivated.
                                if(!trackEdges||squared>=nearestEdge[at])continue;
                                nearestEdge[at]=(float)squared;
                                double back=Math.Min(t*meters,reach),forward=Math.Min((1-t)*meters,reach);
                                edges[at]=new Color32(Offset(-px-tx*back),Offset(-pz-tz*back),
                                    Offset(-px+tx*forward),Offset(-pz+tz*forward));
                            }
                        }
                    }
                }
                for(int z=zMin;z<=zMax;z++)
                for(int x=xMin;x<=xMax;x++)
                {
                    int at=z*width+x;
                    int coverage=(int)Math.Round(127.5*(1+(inside[at]?1:-1)*distance[at]/band));
                    if(coverage<=pixels[at].r)continue;
                    pixels[at]=new Color32((byte)coverage,plot.Tone,plot.Pattern,plot.Cover);
                }
            }
            return pixels;

            int PixelMin(double amount,double origin)=>(int)Math.Ceiling((amount-origin)/spacing+.5);
            int PixelMax(double amount,double origin)=>(int)Math.Floor((amount-origin)/spacing+.5);
            double Sample(int pixel,double origin)=>origin+(pixel-.5)*spacing;
            byte Offset(double offset)=>(byte)Math.Round(Math.Clamp(127.5*(1+offset/range),0,255));
        }

        internal static float DistanceRange(double span,int resolution)=>(float)(span/resolution*EdgeBand);
        internal static float SegmentRange(double span,int resolution)=>(float)(span/resolution*(EdgeBand+SegmentReach));
    }
}
