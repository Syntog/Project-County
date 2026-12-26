using System;
using System.Buffers;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // The simulation grades the saved 12.28 m lattice. At street scale Unreal
    // can resolve many vertices inside one such cell. Interpolating the four
    // corners alone rounds off ramps and can bury a road at the foot of a cut.
    // Reconstruct the foundation from the same station elevations on the
    // display lattice. Landscape collision, the mesh and R16 use this pass.
    // The map, plot heights, drainage calculations and saved edits stay intact.
    bool NeedsRoadGrades(int side,double step)=>step<12 && step*(side-1)<5200 && Map.Roads.Roads.Count!=0;

    void RefineRoadGrades(float[] terrain,int side,Window tileBounds,double step,bool northFirst=false)
    {
        if(!NeedsRoadGrades(side,step))return;
        double span=step*(side-1);
        double detail=Math.Min(1,Math.Min((12-step)/6,(5200-span)/2100));
        // A cell touching the deck can have one corner a full diagonal away.
        double pad=Math.Max(.4,step*Math.Sqrt(2));
        const double spacing=TerrainMap.Spacing;
        var coverage=ArrayPool<float>.Shared.Rent(terrain.Length);
        var bed=ArrayPool<float>.Shared.Rent(terrain.Length);
        try
        {
            Array.Fill(coverage,float.PositiveInfinity,0,terrain.Length);
            foreach(var path in Map.Roads.Roads.Values)
            {
                var b=path.Area;
                if(b.MaxX*spacing<tileBounds.West||b.MaxZ*spacing<tileBounds.South||
                   b.MinX*spacing>tileBounds.East||b.MinZ*spacing>tileBounds.North)continue;
                var profile=path.Profile;
                double width=profile.HalfWidth,radius=width+pad+5;
                for(int k=1;k<path.Stations.Length;k++)
                {
                    var a=path.Stations[k-1];
                    var z=path.Stations[k];
                    if(!tileBounds.Crosses(a.Point,z.Point,radius))continue;
                    if(!path.Structured)Raster(a,z);
                    else
                    {
                        // Never fill under a span or remove a tunnel roof.
                        // Span limits need not coincide with sampled stations.
                        if(a.Distance<path.SpanStart)
                            Raster(a,z.Distance>path.SpanStart?path.At(path.SpanStart):z);
                        if(z.Distance>path.SpanEnd)
                            Raster(a.Distance<path.SpanEnd?path.At(path.SpanEnd):a,z);
                    }
                }

                void Raster(RoadNetwork.Station a,RoadNetwork.Station z)
                {
                    double x=a.Point.X-tileBounds.West,y=a.Point.Z-tileBounds.South;
                    double dx=z.Point.X-a.Point.X,dy=z.Point.Z-a.Point.Z;
                    double length2=dx*dx+dy*dy;
                    if(length2<1e-6)return;
                    int i0=Math.Max(0,(int)Math.Ceiling((Math.Min(x,x+dx)-radius)/step));
                    int i1=Math.Min(side-1,(int)Math.Floor((Math.Max(x,x+dx)+radius)/step));
                    int j0=Math.Max(0,(int)Math.Ceiling((Math.Min(y,y+dy)-radius)/step));
                    int j1=Math.Min(side-1,(int)Math.Floor((Math.Max(y,y+dy)+radius)/step));
                    for(int j=j0;j<=j1;j++)
                    {
                        double v=j*step-y;
                        int row=(northFirst?side-1-j:j)*side;
                        for(int i=i0;i<=i1;i++)
                        {
                            double u=i*step-x;
                            double along=(u*dx+v*dy)/length2;
                            if(path.Structured)
                            {
                                double distance=a.Distance+along*(z.Distance-a.Distance);
                                // Carry the final tunnel ramp just past the
                                // portal's facade. The liner masks the seam.
                                double overlap=path.Road.structure==RoadStructure.Tunnel?Math.Min(2,pad):0;
                                if(distance>path.SpanStart+overlap&&distance<path.SpanEnd-overlap)continue;
                            }
                            double t=Math.Clamp(along,0,1);
                            double ex=u-dx*t,ey=v-dy*t,dist2=ex*ex+ey*ey;
                            if(dist2>=radius*radius)continue;
                            int at=row+i;
                            double distanceToCenter=Math.Sqrt(dist2);
                            float edge=(float)(distanceToCenter-width-pad);
                            if(edge>=coverage[at])continue;
                            float center=(float)(a.Height+(z.Height-a.Height)*t);
                            float grade=profile.Elevation(center,(float)Math.Min(width,distanceToCenter))-.32f;
                            // Bring the shallow drainage swale closer to the
                            // verge where the grid resolves a rural shoulder.
                            if(profile.Ditches&&edge>0)
                            {
                                float drain=Math.Min(1,edge*.5f);
                                grade+=(center-profile.GradeDepth-grade)*drain;
                            }
                            coverage[at]=edge;
                            bed[at]=grade;
                        }
                    }
                }
            }
            for(int i=0;i<terrain.Length;i++)
            {
                if(coverage[i]>=5)continue;
                double t=Math.Clamp(coverage[i]/5,0,1);
                terrain[i]+=(float)((bed[i]-terrain[i])*detail*(1-t*t*(3-2*t)));
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(coverage);
            ArrayPool<float>.Shared.Return(bed);
        }
    }
}
