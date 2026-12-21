using System;
using Point=ProjectCounty.Foundation.MapPoint;
using Vertex=ProjectCounty.Foundation.JurisdictionMap.Vertex;

namespace ProjectCounty.Foundation
{
    internal sealed partial class TerrainSurvey
    {
        // PCW12 leaves at least 90% of the dry area outside starting limits.
        // All distances here are in atlas cells. The allowance is only used
        // during generation and never constrains later municipal growth.
        struct RuralReserve
        {
            public double Remaining;
            public Point Field;
        }

        RuralReserve[] RuralReserves(ushort[] ownership)
        {
            var reserves=new RuralReserve[polygons.Count];
            for(int i=0;i<ownership.Length;i++)
            {
                if(i%N==0)token.ThrowIfCancellationRequested();
                reserves[ownership[i]].Remaining+=255-atlas.Shores.Coverage(i);
            }
            for(int i=0;i<reserves.Length;i++)reserves[i].Remaining*=.10/255;
            return reserves;
        }

        // Retain a useful piece of countryside even when nearly all of the
        // county's dry area is steep. Land() returns the same accessible,
        // gently graded samples used to establish the county in the first place.
        Point OpenField(GeneratedWorld world,Site seat,double radius)
        {
            var ring=polygons[seat.County];
            Point field=default;
            double best=-1;
            foreach(int i in Land(ring))
            {
                int x=i%N,z=i/N;
                var p=new Point(x+.5,z+.5);
                if(Square(p.X-seat.Center.X)+Square(p.Z-seat.Center.Z)<=Square(radius+1))continue;
                var land=world.Survey.CellAt(x,z);
                double score=land.Agriculture+world.Survey.Room(i)*20-land.Grade;
                if(score<=best||atlas.Shores.Signed(p.X*Cell,p.Z*Cell)>-.45||!Clear(ring,p,1))continue;
                best=score;
                field=p;
            }
            return field;
        }

        // Look past the short starter street for an approach long enough to
        // reach the next atlas cell. Test without building roads so switching
        // the road option cannot move sites. A single way in suits a harbor.
        int Approach(RegionalSurvey survey,Point p,int index)
        {
            // Rank both sides together so the long axis follows a valley
            // floor or waterfront even if another direction is also drivable.
            Span<int> scores=stackalloc int[4];
            for(int ray=0;ray<4;ray++)
            {
                int step=ray switch{0=>1,1=>N+1,2=>N,_=>N-1};
                int east=index+step,west=index-step;
                scores[ray]=survey.CellAt(east%N,east/N).Transportation+
                    survey.CellAt(west%N,west/N).Transportation;
            }
            for(int attempt=0;attempt<4;attempt++)
            {
                int ray=0;
                for(int i=1;i<4;i++)if(scores[i]>scores[ray])ray=i;
                scores[ray]=-1;
                double angle=ray*Math.PI/4;
                double dx=Math.Cos(angle)*Cell,dz=Math.Sin(angle)*Cell;
                for(int side=-1;side<=1;side+=2)
                {
                    var end=new Point(p.X+dx*side,p.Z+dz*side);
                    if(seatStreets.TrySurface(p,end,RoadType.LocalStreet,out _))return ray;
                }
            }
            return -1;
        }

        bool SurveyLimits(GeneratedWorld world,Site site,int rank,bool seat,ref RuralReserve reserve,out Vertex[] limits)
        {
            limits=null;
            double radius=Math.Min(Radius(Steps-1)*Scale[rank],Math.Sqrt(reserve.Remaining/Math.PI));
            if(radius*Cell<(seat?180:120))return false;
            var p=site.Center;
            if(!seat&&reserve.Field.X!=0&&
                Square(p.X-reserve.Field.X)+Square(p.Z-reserve.Field.Z)<=Square(radius+1))return false;

            var center=Metres(p).Point;
            int axis=Approach(world.Survey,center,site.Index);
            if(!seat&&axis<0)return false;
            // Seats retain their reserved starter street even in tight passes.
            // Each ray stays inside the disc already checked against county
            // edges and all previous settlements by TrySite.
            if(seat)reserve.Field=OpenField(world,site,radius);
            limits=recipe.version>=13
                ? TerrainLimits(world,center,radius*Cell,Math.Max(0,axis),site.Index)
                : TownOutline(world,center,radius*Cell,Math.Max(0,axis),seat);
            // Charge the enclosing disc, a conservative bound on polygon area.
            reserve.Remaining=Math.Max(0,reserve.Remaining-Math.PI*Square(radius));
            return true;
        }

        // Survey outward from the connected center in metres. Stop at the
        // first bank or steep slope, even if buildable ground resumes beyond
        // it. On open plains longer blocks run along the street approach.
        Vertex[] TownOutline(GeneratedWorld world,Point center,double radius,int axis,bool seat)
        {
            var directions=new Point[Rays];
            var reaches=new double[Rays];
            double start=world.Height(center.X,center.Z);
            double core=seat?180:120;
            for(int k=0;k<Rays;k++)
            {
                double angle=k*(2*Math.PI/Rays);
                double dx=Math.Round(Math.Cos(angle),8),dz=Math.Round(Math.Sin(angle),8);
                directions[k]=new Point(dx,dz);
                double bearing=angle-axis*(Math.PI/4);
                double span=radius/Math.Max(Math.Abs(Math.Cos(bearing))/.85,Math.Abs(Math.Sin(bearing))/.62);
                double goal=Math.Max(core,Math.Min(radius*.97,span));
                double previous=start;
                int steps=Math.Clamp((int)Math.Ceiling(goal/75),6,22);
                double step=goal/steps;
                double reach=0;
                for(int j=1;j<=steps;j++)
                {
                    double d=j*step,x=center.X+dx*d,z=center.Z+dz*d;
                    // A small tributary can fit entirely between two height
                    // probes. Use finer spacing than the two bank setbacks,
                    // then stop on this side even when the next lot is dry.
                    int samples=(int)Math.Ceiling(step/20);
                    bool bank=false;
                    for(int sample=1;sample<=samples;sample++)
                    {
                        double along=d-step+step*sample/samples;
                        if(atlas.Shores.Signed(center.X+dx*along,center.Z+dz*along)*Cell< -12)continue;
                        reach=Math.Max(0,along-step/samples);
                        bank=true;
                        break;
                    }
                    if(bank)break;
                    double h=world.Height(x,z);
                    double grade=Math.Abs(h-previous)/step;
                    if(grade>.15)break;
                    previous=h;
                    var land=world.Survey.CellAt((int)(x/Cell),(int)(z/Cell));
                    // A coarse shoreline cell may straddle dry banks. The
                    // subcell shore and actual surface above take precedence.
                    if(!land.Wet&&(!land.Buildable||land.Grade>14))break;
                    reach=d;
                    if(d>=goal*.55&&(grade>.09||!land.Wet&&(land.Drainage<.4||land.Agriculture>80)))break;
                }
                reaches[k]=Math.Max(core,reach);
            }

            // Keep both sides of each projection close enough to form a
            // block. Two laps in either direction include the closing edge.
            for(int i=0;i<2*Rays;i++)
            {
                int k=i%Rays;
                reaches[k]=Math.Min(reaches[k],1.22*reaches[(k+Rays-1)%Rays]);
            }
            for(int i=2*Rays-1;i>=0;i--)
            {
                int k=i%Rays;
                reaches[k]=Math.Min(reaches[k],1.22*reaches[(k+1)%Rays]);
            }
            // Round isolated projections without expanding through a bank.
            var outline=new Vertex[Rays+1];
            for(int k=0;k<Rays;k++)
            {
                double smooth=(reaches[(k+Rays-1)%Rays]+2*reaches[k]+reaches[(k+1)%Rays])*.25;
                double distance=Math.Min(reaches[k],smooth);
                outline[k]=new Vertex{x=center.X+directions[k].X*distance,z=center.Z+directions[k].Z*distance};
            }
            outline[^1]=outline[0];
            return outline;
        }
    }
}
