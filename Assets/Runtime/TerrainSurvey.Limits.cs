using System;
using Point=ProjectCounty.Foundation.MapPoint;
using Vertex=ProjectCounty.Foundation.JurisdictionMap.Vertex;

namespace ProjectCounty.Foundation
{
    internal sealed partial class TerrainSurvey
    {
        // PCW13 keeps the PCW12 site, approach and reserved disc. Fit a
        // rounded block along the approach, allowing either side to grow
        // farther on good ground. Keep long enough edges for annexation
        // (36 m minimum frontage), especially at villages and hamlets.
        Vertex[] TerrainLimits(GeneratedWorld world,Point center,double radius,int axis,int index)
        {
            // A minor creek right beside the reserved street may pass
            // through its lots. Preserve room for the first homes on both
            // sides in that case. Larger rivers and lakes still bound it.
            var shores=atlas.Shores;
            bool creekSite=shores.Streams!=null&&shores.Streams.Sample(center.X,center.Z,out var creek)
                &&creek.Margin> -30&&creek.Radius<12;
            Func<double,double,float> bank=creekSite?shores.MainBank:shores.Signed;
            int count=radius<750?32:48;
            var directions=new Point[count];
            var reach=new double[count];
            var limit=new double[count];
            double start=world.Height(center.X,center.Z);
            double heading=axis*Math.PI/4+(Roll(index,20)-.5)*.24;
            double length=.80+.09*Roll(index,21),width=.59+.15*Roll(index,22);
            double power=3.2+4.8*Roll(index,23);
            double along=(Roll(index,24)-.5)*.19,across=(Roll(index,25)-.5)*.18;
            double taper=(Roll(index,26)-.5)*.32;
            for(int i=0;i<count;i++)
            {
                double angle=i*(2*Math.PI/count);
                var direction=new Point(Math.Round(Math.Cos(angle),8),Math.Round(Math.Sin(angle),8));
                directions[i]=direction;
                double u=Math.Cos(angle-heading),v=Math.Sin(angle-heading);
                double a=Math.Abs(u)/(length+Math.Sign(u)*along);
                double b=Math.Abs(v)/(width+Math.Sign(v)*across+taper*u);
                double span=radius*Math.Min(.98,Math.Pow(Math.Pow(a,power)+Math.Pow(b,power),-1/power));
                reach[i]=UsableReach(world,center,direction,start,span,bank,out limit[i]);
            }

            // Smooth across adjacent bearings, including the closing edge.
            // Soft land costs can average out. A bank or cliff remains a
            // ceiling and influences both shoulders of the bend.
            var next=new double[count];
            int passes=Math.Max(1,count*count/576);
            for(int pass=0;pass<passes;pass++)
            {
                for(int i=0;i<count;i++)
                {
                    double mean=(reach[(i+count-1)%count]+2*reach[i]+reach[(i+1)%count])*.25;
                    next[i]=Math.Min(limit[i],mean);
                }
                (reach,next)=(next,reach);
            }

            return FitBanks(center,directions,reach,bank);
        }

        Vertex[] FitBanks(Point center,Point[] directions,double[] reach,Func<double,double,float> bank)
        {
            int count=reach.Length;
            while(true)
            {
                // Taper into a narrow pass from either direction. Two laps
                // propagate the tightest constraint past the ring seam.
                double ratio=Array.Exists(reach,r=>r<120)?1.22:Math.Min(1.20,1+6.0/count);
                for(int j=0;j<2*count;j++)
                {
                    int i=j%count;
                    reach[i]=Math.Min(reach[i],ratio*reach[(i+count-1)%count]);
                }
                for(int j=2*count-1;j>=0;j--)
                {
                    int i=j%count;
                    reach[i]=Math.Min(reach[i],ratio*reach[(i+1)%count]);
                }

                // If banks have left a tiny site, keep fewer vertices so
                // enough of the perimeter still offers usable frontage.
                if(count>=16&&Array.TrueForAll(reach,r=>r*2*Math.PI/count<42))
                {
                    count/=2;
                    for(int i=0;i<count;i++)
                    {
                        directions[i]=directions[i*2];
                        reach[i]=reach[i*2];
                    }
                    Array.Resize(ref reach,count);
                    continue;
                }

                var outline=new Vertex[count+1];
                for(int i=0;i<count;i++)
                {
                    double d=Math.Min(reach[i],(reach[(i+count-1)%count]+2*reach[i]+reach[(i+1)%count])*.25);
                    outline[i]=new Vertex{x=center.X+directions[i].X*d,z=center.Z+directions[i].Z*d};
                }
                outline[^1]=outline[0];

                // Two dry endpoints can cut across the inside of a bend.
                // Retreat both ends and re-taper until every chord is clear
                // or the minimum clearance around the site is reached.
                bool changed=false;
                for(int i=0;i<count;i++)
                {
                    var a=outline[i];var b=outline[i+1];
                    double dx=b.x-a.x,dz=b.z-a.z;
                    int steps=(int)Math.Ceiling(Math.Sqrt(dx*dx+dz*dz)/10);
                    for(int k=0;k<=steps;k++)
                    {
                        if(bank(a.x+dx*k/steps,a.z+dz*k/steps)*Cell< -6)continue;
                        Retreat(i);
                        Retreat((i+1)%count);
                        break;
                    }
                }
                if(!changed)return outline;

                void Retreat(int i)
                {
                    double d=Math.Max(24,reach[i]-Math.Max(6,reach[i]*.04));
                    if(d>=reach[i])return;
                    reach[i]=d;
                    changed=true;
                }
            }
        }

        double UsableReach(GeneratedWorld world,Point center,Point dir,double start,double span,Func<double,double,float> bank,out double limit)
        {
            // Integrate the cost of crossing poor or valuable land. A single
            // fertile atlas cell used to cut off a whole side of a town.
            double previous=start,penalty=0;
            int steps=(int)Math.Ceiling(span/72);
            double step=span/steps;
            int probes=(int)Math.Ceiling(step/18);
            limit=span;
            for(int j=0;j<steps;j++)
            {
                // Probe for small creeks between height samples, refining
                // the first encounter so the line follows the near bank.
                for(int k=1;k<=probes;k++)
                {
                    double d=(j+(double)k/probes)*step;
                    if(!Bank(d))continue;
                    double dry=d-step/probes;
                    for(int n=0;n<5;n++)
                    {
                        double mid=(dry+d)*.5;
                        if(Bank(mid))d=mid;
                        else dry=mid;
                    }
                    limit=Math.Max(24,dry);
                    return Math.Min(limit,Math.Max(75,span-penalty));
                }
                double x=center.X+dir.X*(j+1)*step,z=center.Z+dir.Z*(j+1)*step;
                double h=world.Height(x,z);
                double grade=Math.Abs(h-previous)/step;
                if(grade>.15)
                {
                    limit=Math.Max(75,j*step);
                    break;
                }
                previous=h;
                double cost=Math.Max(0,grade-.035)*3;
                var land=world.Survey.CellAt((int)(x/Cell),(int)(z/Cell));
                if(!land.Wet)
                {
                    cost+=Math.Max(0,land.Agriculture-70)*.006+Math.Max(0,.5-land.Drainage)*.35;
                    cost+=Math.Max(0,land.Grade-6)*.012;
                }
                penalty+=step*Math.Min(.40,cost);
            }
            return Math.Min(limit,Math.Max(75,span-penalty));

            bool Bank(double d)=>bank(center.X+dir.X*d,center.Z+dir.Z*d)*Cell>=-12;
        }
    }
}
