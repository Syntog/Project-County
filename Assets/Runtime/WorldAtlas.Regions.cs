using System;
using System.Threading;
using System.Threading.Tasks;

namespace ProjectCounty.Foundation
{
    public sealed partial class WorldAtlas
    {
        // Save the constraints for finer terrain with the accepted atlas, not
        // the replaceable preview cache. Shores retains the exact bank position.
        [Flags]
        public enum Landmark : byte { None=0, Divide=1, Outlet=2, Coast=4 }
        readonly Landmark[] landmarks;
        public Landmark LandmarkAt(int x,int z)
        {
            if((uint)x>=Size||(uint)z>=Size)throw new ArgumentOutOfRangeException();
            return landmarks==null?Landmark.None:landmarks[z*Size+x];
        }

        Landmark[] TraceLandmarks(Watershed basin,int threshold)=>TraceLandmarks(basin.Links,basin.Flow,threshold);

        Landmark[] TraceLandmarks(int[] links,int[] flow,int threshold)
        {
            var marks=new Landmark[Count];
            // PCW16 keeps the mouth table for the valley and river passes.
            var outlet=Drainage?.Outlets??TraceOutlets(links,default);
            for(int i=0;i<Count;i++)
            {
                if(Water[i]==Ocean||Water[i]==Lake)continue;
                if(outlet[i]==i&&flow[i]>=threshold)marks[i]=Landmark.Outlet;
                if(Water[i]!=0)continue;
                int x=i&Mask;
                if(x>0)Check(i-1);
                if(x<Mask)Check(i+1);
                if(i>=Size)Check(i-Size);
                if(i<Count-Size)Check(i+Size);
                void Check(int j)
                {
                    if(Water[j]==Ocean)marks[i]|=Landmark.Coast;
                    if(Water[j]==0&&outlet[i]!=outlet[j]&&
                       flow[outlet[i]]>=threshold&&flow[outlet[j]]>=threshold)
                        marks[i]|=Landmark.Divide;
                }
            }
            return marks;
        }

        // PCW14. The survey spans 1,280 design units regardless of the number
        // of cells. Heights enter the same priority flood as the older worlds.
        sealed partial class Watershed
        {
            readonly RegionalLayout layout;

            sealed class RegionalLayout
            {
                public readonly double AlongX,AlongZ,Sign,Pass,Spur,Offset;
                public readonly Basin[] Vents;
                public readonly double[] Uplift;

                public RegionalLayout(Watershed map)
                {
                    double tilt=(map.Random(81)-.5)*1.5;
                    double scale=1/Math.Sqrt(1+tilt*tilt);
                    AlongX=(map.Key&4)==0?scale:tilt*scale;
                    AlongZ=(map.Key&4)==0?tilt*scale:scale;
                    Sign=(map.Key&8)==0?1:-1;
                    Pass=350*(map.Random(82)-.5);
                    Spur=200*(map.Random(83)-.5);
                    Offset=155*(map.Random(84)-.5);
                    if(map.Shape!=Landform.Islands)return;

                    // Stagger two volcanic arcs. Their common shelf is continuous
                    // beneath the water even where the individual peaks separate.
                    Vents=new Basin[10];
                    Uplift=new double[Vents.Length];
                    for(int i=0;i<Vents.Length;i++)
                    {
                        uint k=100+(uint)i*6;
                        bool outer=i>=4;
                        double s=outer?(i-6.5)*255:(i-1.5)*362;
                        double t=outer?256:-176;
                        double size=.75+.51*map.Random(k);
                        Vents[i]=new Basin(s+104*(map.Random(k+1)-.5),t+156*(map.Random(k+2)-.5),
                            (outer?116:184)*size,(outer?134:195)*(.82+.4*map.Random(k+3)),
                            map.Random(k+4)-.5);
                        Uplift[i]=(outer?430:830)+660*map.Random(k+5);
                    }
                }
            }

            static double Square(double x)=>x*x;
            static double Dome(double offset,double radius)=>Smooth(1-Math.Abs(offset)/radius);

            void SurveyAxes(Noise n,double x,double z,double u,double v,
                out double a,out double b,out double s,out double t,out double cross)
            {
                // Long and cross axes are locked to the full code. Bring adjacent
                // forms through the same warp so their shoulders meet continuously.
                a=(x-Span*.5)*layout.AlongX+(z-Span*.5)*layout.AlongZ;
                b=((z-Span*.5)*layout.AlongX-(x-Span*.5)*layout.AlongZ)*layout.Sign;
                s=a+.58*((u-x)*layout.AlongX+(v-z)*layout.AlongZ);
                t=b+.58*((v-z)*layout.AlongX-(u-x)*layout.AlongZ)*layout.Sign-layout.Offset;
                cross=t-112*n.At(s/320,0,73)-31*n.At(s/108,0,74);
            }

            double RegionalHeight(Noise n,double x,double z,double u,double v,double fine,double ridge,int j)
            {
                SurveyAxes(n,x,z,u,v,out double a,out double b,out double s,out double t,out double cross);
                double broad=n.At(s/361,t/267,71),fold=n.At(s/174,t/64,72);
                switch(Shape)
                {
                    case Landform.Plains:
                    {
                        // Very broad interfluves, falling towards a shallow swale.
                        // Keep local furrows low even on an elevated plain.
                        double channel=b*.65+cross*.35-94*n.At(a/255,0,75);
                        double shoulder=Smooth(Math.Abs(channel)/156);
                        double low=1-Smooth(Math.Abs(channel)/52);
                        return 152+.123*a+39*shoulder-11*low+24*broad+
                            (5+8*shoulder)*fold+4*n.At(s/57,t/29,76)+(1.7+2*shoulder)*fine;
                    }
                    case Landform.Hills:
                    {
                        // Soft elongated divides with tributary cuts between them.
                        double rolls=.64*fold+.36*n.At(s/78,t/38,77);
                        double hollows=Square(1-Math.Abs(n.At(u/88,v/73,78)));
                        return 182+.098*b+57*broad+179*Smooth(.51+.68*rolls)+
                            69*ridge-38*hollows+10*fine;
                    }
                    case Landform.Mountains:
                    {
                        // Two long ranges and a shorter flank across broad valley
                        // floors. Each range has a different low saddle. Tie its
                        // elevation to the floor so a crossing has dry approaches.
                        double main=Dome(cross,210);
                        double west=Dome(cross+364+58*broad,172)*Smooth((s+760)/520);
                        double east=Dome(cross-372-53*fold,180)*Smooth((640-s)/417);
                        double pass=Dome(Math.Max(0,Math.Abs(a-layout.Pass-31*n.At(b/160,0,81))-14),93);
                        double second=Dome(a-layout.Pass-246-23*fold,87);
                        double third=Dome(a-layout.Pass+270+32*broad,109);
                        double belt=main*(1-pass)+.81*west*(1-second)+.69*east*(1-third);
                        double feet=Smooth(belt*3);
                        return 267+.123*a+(.45+.55*(1-pass))*(74*broad+32*fold+6*fine)+
                            main*pass*92+west*second*60+east*third*64+
                            belt*(396+410*ridge+140*broad)+
                            feet*(220*ridge+1660*ridge*belt+27*fine);
                    }
                    case Landform.Valley:
                    {
                        double along=Step*((Key&2)!=0?j:Size-1-j);
                        double distance=Math.Abs((vertical?x:z)-centre[j]);
                        double floor=54+along*.117;
                        if(distance<=radius[j])return floor;
                        // The valley axis is smoother than the winding channel.
                        // Do not stamp a copy of every bend into both walls.
                        double bank=Math.Abs((vertical?u:v)-axis[j]);
                        double floodplain=74+31*broad+21*fold;
                        double terrace=Smooth((bank-floodplain)/48);
                        double bluff=Smooth((bank-floodplain-34)/(129+55*broad));
                        double oxbow=Smooth(.7*fold+.65)*Dome(bank-32,14);
                        return floor+7+.13*distance+2*fine+Smooth(distance/44)*
                            (5*fold-4*oxbow+terrace*(24+7*fold)+bluff*(125+385*ridge+107*broad+21*fine));
                    }
                    case Landform.GreatLakes:
                    {
                        // Each bowl reaches below the inland lake datum. Join
                        // the main lobes across a narrow sill and leave the far
                        // satellite basin behind a low, irregular peninsula.
                        double along=s+layout.Spur;
                        double side=cross+68*fold+17*fine;
                        double main=Square((along+164)/303)+Square((side+.19*along)/193);
                        double arm=Square((along-240)/185)+Square((side+74)/128);
                        double small=Square((along-95)/179)+Square((side-372)/102);
                        double rim=Math.Min(main,Math.Min(arm,small))-1+
                            .31*n.At(s/115,t/98,83)+.11*fine;
                        return 149+Math.Min(103,rim*115)+Smooth(rim/1.3)*
                            (57*broad+77*ridge+16*fine+59*fold+.062*b);
                    }
                    case Landform.Islands:
                        return Islands(s,cross,broad,fold,ridge,fine);
                    case Landform.Mixed:
                    {
                        // A high country, a terraced rim and a coastal plain.
                        // Benches follow the warped highland boundary. One low
                        // corridor continues through both steps to the plain.
                        double edge=cross+196*broad+78*fold;
                        double gap=Dome(s-layout.Pass-74*n.At(t/176,0,84),108);
                        double lower=Smooth((edge+112)/141)*(1-gap);
                        double upper=Smooth((edge-99)/94)*(1-gap);
                        double spine=Dome(edge-319,234)*(1-gap);
                        double bench=Smooth((edge-28)/39)*(1-gap);
                        return .16*t+107*broad+41*fold+8*fine+lower*(169+126*ridge+18*fine)+
                            bench*(164+22*fold)+upper*(156+63*fold+42*ridge)+spine*(172+1320*ridge);
                    }
                    default:
                    {
                        // Along the same coast alternate drowned, low estuaries
                        // and harder promontories backed by an inland range.
                        double rock=Smooth(.5+.89*n.At(s/220,0,85));
                        double inlet=n.At(s/145,t/337,86)+.47*n.At(s/64,t/146,87);
                        double shore=cross+142*inlet+85*broad+24*fold+13*fine;
                        double bluff=Smooth((shore+290)/218);
                        double inland=Dome(cross-245+115*broad,365);
                        return .39*shore+bluff*rock*(114+265*ridge)+
                            inland*(114+1580*ridge+59*fold)+(5+13*rock)*fine;
                    }
                }
            }

            double Islands(double s,double cross,double broad,double fold,double ridge,double fine)
            {
                double nearest=100,next=100;
                int peak=0;
                for(int k=0;k<layout.Vents.Length;k++)
                {
                    double d=layout.Vents[k].Distance(s,cross);
                    if(d<nearest){next=nearest;nearest=d;peak=k;}
                    else if(d<next)next=d;
                }
                double shelf=Dome(cross,675);
                double gap=Smooth((next-nearest)/(.61+.21*fold));
                double core=1-nearest+.23*broad+.4*fold+.21*fine;
                // Cut channels across the saddles. Vent height varies only
                // where the nearest peak has real influence, never at a seam.
                double mass=Smooth(core)*gap;
                double apron=104*core+185*shelf-(110+48*broad)*(1-gap)+
                    (84*ridge+16*fine-28)*Smooth((nearest-.18)/.59);
                return apron+mass*(layout.Uplift[peak]*(.44+.76*ridge)+35*fine);
            }

            double SeaShare()
            {
                double tide=Random(12);
                return Shape==Landform.Islands?.54+.08*tide:Shape==Landform.Mixed?.1+.12*tide:.14+.26*tide;
            }

            // PCW20. Work near the prospective tide line before routing any
            // rivers. Then a newly opened bay and its catchment share the same
            // outlet. Keep broad divides and submarine saddles out of the pass.
            void ShapeTidalBand(Noise noise,CancellationToken token)
            {
                var heights=new int[65536];
                foreach(ushort h in Bed)heights[h]++;
                int rank=(int)(Count*SeaShare()),tide=0;
                while(rank>=heights[tide])rank-=heights[tide++];
                double strength=(Coast-50)/50.0;
                double reach=16*(Shape==Landform.Islands?85:50);
                var original=(ushort[])Bed.Clone();
                Parallel.For(0,Size,new ParallelOptions{MaxDegreeOfParallelism=workers.MaxDegreeOfParallelism,
                    CancellationToken=token},z=>
                {
                    int south=Math.Max(0,z-7)*Size,north=Math.Min(Size-1,z+7)*Size;
                    for(int x=0,i=z*Size;x<Size;x++,i++)
                    {
                        int h=original[i];
                        double weight=1-Smooth(Math.Abs(h-tide)/reach-.5);
                        if(weight<=0)continue;
                        // Low complexity rounds the narrow spits. High
                        // complexity adds shorter alternating points and cuts.
                        int left=Math.Max(0,x-7),right=Math.Min(Size-1,x+7);
                        double mean=(original[south+left]+original[south+right]+original[north+left]+original[north+right]+
                            2*(original[south+x]+original[north+x]+original[z*Size+left]+original[z*Size+right]))/12.0;
                        double delta=.64*Math.Clamp(h-mean,-.18*reach,.18*reach);
                        if(strength>0)
                            delta+=.13*reach*(noise.At(x/10.5,z/10.5,93)+.46*noise.At(x/4.2,z/4.2,94));
                        Bed[i]=(ushort)Math.Clamp((int)(h+strength*weight*delta+.5),1,64000);
                    }
                });
            }

            // Join successive vents in the same warped coordinates as the peaks.
            // The crest dips between cones, leaving deeper passes across the arc.
            double ArcShelf(double s,double cross,int first,int last)
            {
                var vents=layout.Vents;
                int k=first;
                while(k+1<last&&s>vents[k+1].X)k++;
                Basin a=vents[k],b=vents[k+1];
                double along=Smooth((s-a.X)/(b.X-a.X));
                double axis=a.Z+(b.Z-a.Z)*along;
                double radius=a.Rz+(b.Rz-a.Rz)*along;
                double end=Math.Max(0,Math.Max(a.X-s,s-b.X));
                double saddle=4*along*(1-along);
                return Dome(end,radius)*Dome(cross-axis,radius*(1.45-.26*saddle))*(1-.55*saddle);
            }

            // PCW19. Apply after drainage and bank tracing. Only the ocean bed
            // changes, never the shared watershed, water footprint or sea plane.
            public void ShapeShelf(WorldAtlas atlas,CancellationToken token)
            {
                // Only the broad uplift needs a second survey. Interpolate its
                // strength across the original, full-resolution seabed relief.
                const int step=8,stride=Size/step+1;
                var shelf=new float[stride*stride];
                var n=new Noise(Key);
                Parallel.For(0,stride,workers,row=>{
                    double z=(row*step+.5)*Step;
                    for(int col=0;col<stride;col++)
                    {
                        double x=(col*step+.5)*Step;
                        WarpSurvey(n,x,z,x*.8-z*.6,z*.8+x*.6,out double u,out double v);
                        double bank=.5+.5*n.At(u/135,v/87,92);
                        double lift=.0014*bank;
                        if(Shape==Landform.Islands)
                        {
                            SurveyAxes(n,x,z,u,v,out _,out _,out double s,out _,out double cross);
                            double crest=ArcShelf(s,cross,0,3)+ArcShelf(s,cross,4,layout.Vents.Length-1);
                            lift=.0016*Dome(cross,630)+(.010+.005*bank)*crest;
                        }
                        shelf[row*stride+col]=(float)lift;
                    }
                });
                token.ThrowIfCancellationRequested();
                Parallel.For(0,Size,workers,z=>{
                    double fz=(z%step)/(double)step;
                    for(int x=0,i=z*Size;x<Size;x++,i++)
                    {
                        if(atlas.Water[i]!=Ocean)continue;
                        int p=z/step*stride+x/step;
                        double fx=(x%step)/(double)step;
                        double south=shelf[p]*(1-fx)+shelf[p+1]*fx;
                        double north=shelf[p+stride]*(1-fx)+shelf[p+stride+1]*fx;
                        double lift=south*(1-fz)+north*fz;
                        // Keep the 2 m flooded minimum. A gently sloping shelf
                        // steepens offshore and rolls out into the deep basin.
                        double d=-atlas.Ground[i]-2;
                        double slope=.75+Smooth(d/160);
                        atlas.Ground[i]=(float)(-2-d*slope/(1+d*(.0009+lift)));
                    }
                });
                token.ThrowIfCancellationRequested();
            }
        }
    }
}
