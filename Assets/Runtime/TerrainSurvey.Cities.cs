using System;
using System.Collections.Generic;
using Vertex=ProjectCounty.Foundation.JurisdictionMap.Vertex;
using Border=ProjectCounty.Foundation.JurisdictionMap.Border;
using Area=ProjectCounty.Foundation.JurisdictionMap.AreaDefinition;
using Point=ProjectCounty.Foundation.MapPoint;

namespace ProjectCounty.Foundation
{
    internal sealed partial class TerrainSurvey
    {
        static readonly string[] Cities={"Millhaven","Larkspur","Norwich","Bellwood","Highbank","Clifton","Ashford",
            "Dalehurst","Woodvale","Glenbrook","Oakridge","Fairhaven","Ridgemont","Springfield","Mapleton","Riverton",
            "Bridgeport","Easton","Kingston","Greenfield","Hillsboro","Westfield","Milton","Clearview"};

        const int Rays=48,Steps=26;
        const double MinRadius=2.75,Increment=.125;
        static double Radius(int step)=>MinRadius+step*Increment;

        static bool Clear(List<Point> ring,Point center,double radius)
        {
            var a=ring[^1];
            foreach(var b in ring)
            {
                double x=b.X-a.X,z=b.Z-a.Z;
                double t=Math.Clamp(((center.X-a.X)*x+(center.Z-a.Z)*z)/Math.Max(x*x+z*z,1e-12),0,1);
                if(Square(a.X+t*x-center.X)+Square(a.Z+t*z-center.Z)<radius*radius)return false;
                a=b;
            }
            return true;
        }

        // Seek a dry, gently sloping core near a useful natural boundary.
        // Reserving the full search disc guarantees containment even where
        // a concave county edge comes back around a bend.
        Area City(List<Point> county,List<int> sites,int id,out Point label)
        {
            double east=0,north=0;
            foreach(int i in sites){east+=i%N;north+=i/N;}
            east/=sites.Count;north/=sites.Count;
            label=default;
            double bestLabel=double.PositiveInfinity;
            var options=new List<(int cell,double score)>();
            foreach(int i in sites)
            {
                int x=i%N,z=i/N;
                if(x<7||x>=N-7||z<7||z>=N-7||atlas.Water[i]!=0)continue;
                var p=new Point(x+.5,z+.5);
                double distance=Square(x-east)+Square(z-north);
                if(atlas.Shores.Signed(p.X*Cell,p.Z*Cell)>-.45)continue;
                if(distance<bestLabel&&Clear(county,p,1)){label=p;bestLabel=distance;}
                double slope=0,landmark=0;
                float h=atlas.Surface[i];
                int dry=0;
                for(int dx=-1;dx<=1;dx++)
                for(int dz=-1;dz<=1;dz++)
                {
                    if(dx==0&&dz==0)continue;
                    int d=dx+dz*N;
                    slope=Math.Max(slope,Math.Abs(h-atlas.Surface[i+d]));
                    if(atlas.Water[i+d*2]==0)dry++;
                    int r=dx*dz==0?4:3;
                    int j=i+d*r;
                    landmark+=Landmark(atlas,j,dx!=0?1:N,true);
                }
                double score=landmark*16+dry*8+atlas.Fertility[i]*.55-Math.Min(120,slope*2)
                    -Math.Min(130,h*.06)-distance*.00032;
                options.Add((i,score));
            }
            options.Sort((a,b)=>a.score!=b.score?b.score.CompareTo(a.score):a.cell.CompareTo(b.cell));
            Point center=default;
            bool found=false;
            foreach(var candidate in options)
            {
                var p=new Point(candidate.cell%N+.5,candidate.cell/N+.5);
                if(!Clear(county,p,Radius(Steps-1)+.5))continue;
                // Leave room for the marker on the overview if possible.
                if(!found){center=p;found=true;}
                if(Clear(county,p,28)){center=p;break;}
            }
            if(!found)throw new InvalidOperationException("No dry city site in "+recipe.Code+", county "+id);
            if(double.IsInfinity(bestLabel))label=center;
            var points=TraceCity(center);
            borders.Add(new Border{points=points});
            return new Area{id="city-"+id,name=Cities[(recipe.seed+id*11)%Cities.Length],city=true,
                label=Metres(center),ring=new[]{borders.Count}};
        }

        // Route a closed succession of cross-sections around the chosen site.
        // Penalise changes in radius and crossing water. Favour the near bank
        // of a channel or lake, and actual crests over uniform high ground.
        Vertex[] TraceCity(Point center,double scale=1)
        {
            // Align the longest dimension with the local contour. On open
            // land the survey closes with straighter sections. Rough ground
            // shortens the reach, and a bank or crest can override either.
            int origin=Index((int)center.X,(int)center.Z);
            var h=atlas.Surface;
            double dx=h[origin+3]-h[origin-3],dz=h[origin+3*N]-h[origin-3*N];
            double length=Math.Sqrt(dx*dx+dz*dz);
            if(length<.01){dx=1;dz=0;}
            else {dx/=length;dz/=length;}
            var directions=new Point[Rays];
            var cost=new double[Rays,Steps];
            Point Position(int k,int j)=>new(center.X+directions[k].X*Radius(j)*scale,center.Z+directions[k].Z*Radius(j)*scale);
            int anchor=0,seedRadius=0;
            double best=double.PositiveInfinity;
            for(int k=0;k<Rays;k++)
            {
                double angle=k*(Math.PI*2/Rays);
                double x=Math.Round(Math.Cos(angle),8),z=Math.Round(Math.Sin(angle),8);
                directions[k]=new Point(x,z);
                int axis=Math.Abs(x)>Math.Abs(z)?1:N;
                double across=Math.Abs(dx*x+dz*z),along=Math.Abs(dz*x-dx*z);
                double reach=1/Math.Max(across/3.65,along/4.75);
                double crossing=0;
                for(int j=0;j<Steps;j++)
                {
                    var p=Position(k,j);
                    int i=Index((int)p.X,(int)p.Z);
                    double margin=atlas.Shores.Signed(p.X*Cell,p.Z*Cell);
                    double bank=Math.Max(0,1-3*Math.Abs(margin+.035));
                    double crest=atlas.Water[i]==0?Landmark(atlas,i,axis,true):0;
                    double grade=Math.Abs(h[i]-h[origin])/Radius(j);
                    double target=reach-Math.Min(.9,grade*.047);
                    double value=.23*Square(Radius(j)-target)+crossing+Math.Max(0,margin)*2.5
                        -Math.Max(1.8*bank,crest);
                    cost[k,j]=value;
                    if(value<best){best=value;anchor=k;seedRadius=j;}
                    if(margin>0)crossing+=.28;
                }
            }

            var previous=new double[Steps];var next=new double[Steps];
            var back=new int[Rays+1,Steps];
            Array.Fill(previous,double.PositiveInfinity);
            previous[seedRadius]=0;
            for(int t=1;t<=Rays;t++)
            {
                int k=(anchor+t)%Rays;
                for(int j=0;j<Steps;j++)
                {
                    double least=double.PositiveInfinity;
                    for(int n=Math.Max(0,j-5);n<=Math.Min(Steps-1,j+5);n++)
                    {
                        double penalty=previous[n]+.035*Square(n-j);
                        if(penalty<least){least=penalty;back[t,j]=n;}
                    }
                    next[j]=least+cost[k,j];
                }
                (previous,next)=(next,previous);
            }
            var result=new Vertex[Rays+1];
            int step=seedRadius;
            for(int t=Rays;t>0;t--)
            {
                int k=(anchor+t)%Rays;
                result[k]=Metres(Position(k,step));
                step=back[t,step];
            }
            result[^1]=result[0];
            return result;
        }
    }
}
