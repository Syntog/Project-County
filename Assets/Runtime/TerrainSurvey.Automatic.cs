using System;
using System.Collections.Generic;
using Point=ProjectCounty.Foundation.MapPoint;
using Ring=System.Collections.Generic.List<ProjectCounty.Foundation.MapPoint>;

namespace ProjectCounty.Foundation
{
    internal sealed partial class TerrainSurvey
    {
        // PCW11. Approximate land areas (sq mi) at successive 5% bands.
        // Relative weights keep the national count fixed. Every state gets
        // small districts, a broad middle and a few much larger rural counties.
        static readonly int[] SizeBands={
            260,325,370,410,438,465,505,535,565,600,
            630,670,708,786,870,975,1200,1650,2850,4400
        };
        int adjustedSplits;
        TerrainMap seatTerrain;
        RegionalRouting seatStreets;

        // A flat shelf above a cliff can fit a street but still have no way
        // down to the rest of the region. For inland worlds, survey potential
        // seats and other settlements in the largest connected travel area.
        // Coastal worlds deliberately allow independent island networks.
        bool[] accessible;

        bool[] InlandAccess()
        {
            var level=atlas.Surface;
            var seen=new bool[N*N];
            var result=new bool[N*N];
            var queue=new List<int>();
            int largest=0;
            // A nearly maximum grade on the regional grid leaves no room
            // for a local spur or a hollow. For PCW15, look for a way in at
            // the recommended paved county road grade. The detailed survey
            // still checks every actual road, including steeper gravel legs.
            double rise=Cell*(recipe.version>=15?.08:.119);
            for(int z=1;z<N-1;z++)
            for(int x=1;x<N-1;x++)
            {
                int start=z*N+x;
                if(seen[start]||atlas.Water[start]==1)continue;
                queue.Clear();
                queue.Add(start);
                seen[start]=true;
                int land=0;
                for(int k=0;k<queue.Count;k++)
                {
                    if((k&4095)==0)token.ThrowIfCancellationRequested();
                    int i=queue[k],u=i%N,v=i/N;
                    if(atlas.Water[i]==0)land++;
                    for(int dz=-2;dz<=2;dz++)
                    for(int dx=-2;dx<=2;dx++)
                    {
                        int j=i+dz*N+dx;
                        if(u+dx<1||u+dx>=N-1||v+dz<1||v+dz>=N-1||seen[j]||atlas.Water[j]==1)continue;
                        int d=dx*dx+dz*dz;
                        if(d is not (1 or 2 or 5)||Square(level[i]-level[j])>rise*rise*d)continue;
                        if(d==5&&!RegionalRouting.PassableDiagonal(atlas,i,j,dx,dz,rise))continue;
                        seen[j]=true;
                        queue.Add(j);
                    }
                }
                if(land<=largest)continue;
                largest=land;
                Array.Clear(result,0,result.Length);
                foreach(int i in queue)result[i]=true;
            }
            return result;
        }

        double[] CountyWeights(int state,int count)
        {
            var sizes=new double[count];
            for(int i=0;i<count;i++)
            {
                int band=Math.Min(SizeBands.Length-1,(2*i+1)*SizeBands.Length/(2*count));
                sizes[i]=SizeBands[band]*(.92+.16*Roll(i,100+state));
            }
            // Keep similar targets near each other without lining the counties
            // up by size. Each state's sequence is independent of other states.
            for(int i=count-1;i>0;i--)
            {
                int j=i-(int)(Draw(i,110+state)%Math.Min(i+1,6));
                (sizes[i],sizes[j])=(sizes[j],sizes[i]);
            }
            if(Roll(state,120)<.5)Array.Reverse(sizes);
            var sums=new double[count+1];
            for(int i=0;i<count;i++)sums[i+1]=sums[i]+sizes[i];
            return sums;
        }

        // Split near the middle of the remaining area along the long axis.
        // A large county can occupy one side opposite several small counties.
        // Limit the skew of a single cut so small neighbors aren't thin strips.
        static (int first,double fraction) SplitTarget(double[] sums,int offset,int count)
        {
            double total=sums[offset+count]-sums[offset];
            int first=1;
            double best=double.MaxValue;
            for(int n=1;n<count;n++)
            {
                double delta=Math.Abs(sums[offset+n]-sums[offset]-total*.5);
                if(delta<best){first=n;best=delta;}
            }
            return (first,Math.Clamp((sums[offset+first]-sums[offset])/total,.31,.69));
        }

        // Before committing a final cut to neighboring rings, prove each
        // new county has space for a seat, a starter street and frontage.
        // A tiny island without a seat stays part of a larger jurisdiction.
        bool ViableCounty(Ring ring,bool strict)
        {
            var sites=Land(ring);
            if(sites.Count<4)return false;
            if(strict)
            {
                int x0=N,x1=0,z0=N,z1=0;
                foreach(int i in sites)
                {
                    x0=Math.Min(x0,i%N);x1=Math.Max(x1,i%N);
                    z0=Math.Min(z0,i/N);z1=Math.Max(z1,i/N);
                }
                int w=x1-x0+8,h=z1-z0+8;
                if(Math.Max(w,h)>4*Math.Min(w,h))return false;
            }
            // Start in the interior of the scan, avoiding repeated probes at
            // the tips. The final survey still ranks all viable sites by merit.
            bool CanSeat(int i)
            {
                var p=new Point(i%N+.5,i/N+.5);
                if(atlas.Shores.Signed(p.X*Cell,p.Z*Cell)>-.45||
                    !Clear(ring,p,strict?5:Radius(Steps-1)*Scale[1]+.1))return false;
                var center=Metres(p).Point;
                return Usable(seatTerrain,center,true)&&RegionalRoads.HasStarterStreet(seatStreets,center);
            }
            for(int k=0;k<sites.Count;k++)
                if(CanSeat(sites[(sites.Count/2+k)%sites.Count]))return true;
#if COUNTY_UNREAL
            // On TL8 mountains an entire buildable valley can fit between
            // the 1.57 km survey probes. Before rejecting a county, search
            // the same interior cells as the final seat placement pass.
            if(atlas.Lab!=null)
            {
                bool found=false;
                Rows(ring,1,(z,left,right)=>
                {
                    if(found||z<8||z>=N-8)return;
                    token.ThrowIfCancellationRequested();
                    for(int x=Math.Max(8,left);x<Math.Min(N-8,right);x++)
                    {
                        int i=z*N+x;
                        if(atlas.Water[i]!=0||Evaluate(seatTerrain.World,i,0).Reason==null||!CanSeat(i))continue;
                        found=true;
                        break;
                    }
                });
                return found;
            }
#endif
            return false;
        }
    }
}
