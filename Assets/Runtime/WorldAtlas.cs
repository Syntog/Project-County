using System;
using System.Threading;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace ProjectCounty.Foundation
{
    // A row runs west to east. Row 0 is the south edge. The overview and all
    // streamed tiles read these same samples at the centres of the 2048² cells.
    public sealed partial class WorldAtlas
    {
        public const int Size=2048;
        public const float PeakLimit=36000;
        public readonly double ExtentMetres,CellSize;
#if COUNTY_UNREAL
        internal readonly bool LegacyUnrealSurvey;
#endif
        public readonly bool HighPeaks,Alpine;
        public readonly bool CorrectedRivers,GradedRivers;
        internal readonly int RiverThreshold;
        internal readonly uint DetailKey;
        internal readonly float DetailAmplitude;
        // Signed PCW20 adjustments, fixed at survey time. Zero is the
        // original preset for every control, including earlier codes.
        internal readonly float Ruggedness,Erosion,Moisture,Wetlands;
        readonly float forestShift;
        internal readonly double DetailScale;
        public readonly WorldShorelines Shores;
        internal readonly bool[] ValleyTrunk;

        // PCW2 raises highlands after routing drainage. The curve is monotone,
        // keeping outlets and lake planes intact. Low plains stay at their old
        // elevations, while summits above 2,500 m reach ten times their height.
        static float RaiseHighlands(float h)
        {
            if(h<=600)return h;
            float t=Math.Min(1,(h-600)/1900);
            return Math.Min(PeakLimit,h*(1+9*t*t*(3-2*t)));
        }

        // PCW4 spreads the climb over a wider elevation band. Use one
        // monotone curve for every lake, river and ridge. Extending its upper
        // bound for very high surveys avoids slicing summits into plateaus.
        static float AlpineHeight(float h,float summit)
        {
            if(h<=520)return h;
            float t=(h-520)/(summit-520);
            return Math.Min(PeakLimit,h+(PeakLimit-summit)*t*t*(1.25f+.25f*t-.5f*t*t));
        }

        // Grade the valley shoulders before sculpting local relief. A steep
        // channel gets space for a wider transition out to the original slope.
        // Competing banks take the lower envelope, without touching wet cells.
        internal void ShapeRiverBanks(List<int> channels)
        {
            float limitScale=1-.45f*Erosion;
            float minimumRise=Erosion>0?3:42*limitScale;
            foreach(int i in channels)
            {
                int x=i%Size,z=i/Size;
                float head=Surface[i];
                for(int b=Math.Max(0,z-4);b<=Math.Min(Size-1,z+4);b++)
                for(int a=Math.Max(0,x-4);a<=Math.Min(Size-1,x+4);a++)
                {
                    int j=b*Size+a;
                    if(Water[j]!=0||Surface[j]<head+minimumRise)continue;
                    int d=(x-a)*(x-a)+(z-b)*(z-b);
                    if(d>=25)continue;
                    float distance=MathF.Sqrt(d);
                    float limit=head+26*distance+16*d;
                    if(Erosion!=0)limit=head+(limit-head)*limitScale;
                    // Lowland rivers have no steep scarp to cut. Widen
                    // their bench while keeping freeboard above the river.
                    if(Erosion>0)limit=Math.Min(limit,Surface[j]-.32f*Erosion*Math.Min(42,Surface[j]-head-3));
                    if(Surface[j]<=limit)continue;
                    float fade=(float)Smooth((distance-1.5)/3.5);
                    Ground[j]=Math.Min(Ground[j],limit+(Surface[j]-limit)*fade);
                }
            }
            for(int i=0;i<Count;i++)if(Water[i]==0)Surface[i]=Ground[i];
        }

        // Blend several scales of the same uplift into the foothills. A
        // summed-area table keeps the cost independent of the radius and
        // lets every worker read the same original heights. Keep the fine
        // ridgeline detail and fade out smoothly at drainage and summits.
        void ShapeFoothills()
        {
            var bank=Distances(false,true);
            const int stride=Size+1;
            var sums=new double[stride*stride];
            for(int z=0,i=0;z<Size;z++)
            {
                double row=0;
                for(int x=0,p=(z+1)*stride+1;x<Size;x++,i++,p++)
                {
                    row+=Surface[i];
                    sums[p]=sums[p-stride]+row;
                }
            }

            double Mean(int x,int z,int radius)
            {
                int left=Math.Max(0,x-radius),right=Math.Min(Size,x+radius+1);
                int south=Math.Max(0,z-radius)*stride,north=Math.Min(Size,z+radius+1)*stride;
                return (sums[north+right]-sums[north+left]-sums[south+right]+sums[south+left])
                    /((right-left)*((north-south)/stride));
            }

            Parallel.For(0,Size,workers,z=>
            {
                for(int x=0,i=z*Size,p=(z+1)*(Size+2)+1;x<Size;x++,i++,p++)
                {
                    float h=Surface[i];
                    if(Water[i]!=0||h<=320&&Ruggedness==0)continue;
                    double shaped=h;
                    if(h>320)
                    {
                        double weight=Smooth((h-320)/640.0)*Smooth(bank[p]/24.0)*(1-Smooth((h-24000)/12000.0));
                        double shape=.32*(Mean(x,z,2)-h)+.23*(Mean(x,z,7)-h)+.14*(Mean(x,z,18)-h);
                        shaped=h+shape*weight;
                    }
                    // Sharpen or soften the short ridges around the regional
                    // mean. Leave water, valley toes and the summit cap alone.
                    if(Ruggedness!=0&&bank[p]>6)
                    {
                        double limit=Math.Min(32,h*.11);
                        double contrast=Math.Clamp(shaped-Mean(x,z,3),-limit,limit);
                        shaped=Math.Min(PeakLimit,shaped+.68*Ruggedness*contrast*Smooth((bank[p]-6)/12.0));
                    }
                    Ground[i]=Surface[i]=(float)shaped;
                }
            });
        }

        // Compress just the color scale so different ridges remain legible on
        // the map. Geometry, soil and river levels use the full height.
        internal float MapTone(float h)
        {
            if(!HighPeaks||h<=600)return h;
            return 600+MathF.Sqrt((h-600)*256+16384)-128;
        }
        const int Count=Size*Size, Mask=Size-1, Datum=16000;
        const byte Ocean=1, Lake=2, River=3;
        public readonly float[] Ground=new float[Count], Surface=new float[Count];
        public readonly byte[] Water=new byte[Count], Fertility=new byte[Count], Forest=new byte[Count];

        // Pin only the last watershed. Slider edits reuse it, never modify it.
        static readonly object gate=new object();
        static readonly ParallelOptions workers=new ParallelOptions {
            MaxDegreeOfParallelism=Math.Max(1,Math.Min(8,Environment.ProcessorCount-1))
        };
        static Watershed cached;
        enum Landform { Coastal, Plains, Mountains, Hills, GreatLakes, Valley, Islands, Mixed }

        static Landform Preset(string type)
        {
            switch(type)
            {
                case "CO": return Landform.Coastal;
                case "PL": return Landform.Plains;
                case "MT": return Landform.Mountains;
                case "RH": return Landform.Hills;
                case "GL": return Landform.GreatLakes;
                case "RV": return Landform.Valley;
                case "AR": return Landform.Islands;
                case "MX": return Landform.Mixed;
                default: throw new ArgumentException("Unknown landscape type.",nameof(type));
            }
        }

        public static WorldAtlas Generate(WorldRecipe r)=>Generate(r,default);

        internal static WorldAtlas Generate(WorldRecipe r,CancellationToken token)
        {
            if(r==null)throw new ArgumentNullException(nameof(r));
            var shape=Preset(r.type);
            uint key=Mix((uint)r.seed+1729u);
            int rivers=r.rivers,lakes=r.lakes,hills=r.hills,ocean=r.ocean;
            lock(gate)
            {
                token.ThrowIfCancellationRequested();
#if COUNTY_UNREAL
                if(r.version>=21)
                {
                    cached=null;
                    return new WorldAtlas(r,(int)shape,token);
                }
#endif
                bool regional=r.version>=14,planar=r.version>=17;
                // Coast complexity changes the raw basin before flooding.
                // All other sliders consume that immutable survey afterwards.
                int coast=r.version>=20&&r.HasOcean?r.coast:50;
                if(cached==null||cached.Shape!=shape||cached.Key!=key||cached.Regional!=regional||
                    cached.Planar!=planar||cached.Coast!=coast)
                    cached=new Watershed(shape,key,regional,planar,coast,token);
                token.ThrowIfCancellationRequested();
                return new WorldAtlas(cached,rivers,lakes,hills,ocean,r,token);
            }
        }

        // Fixed hash, interpolation order and height quantisation. No engine
        // Perlin noise, global RNG, system time or thread-dependent reductions.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static uint Mix(uint x)
        {
            unchecked
            {
                x=(x^(x>>16))*0x7feb352d;
                x=(x^(x>>15))*0x846ca68b;
                return x^(x>>16);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static double Unit(double v)=>v<0?0:v>1?1:v;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static double Smooth(double v)
        {
            v=Unit(v);
            return v*v*(3-2*v);
        }

        internal sealed class Noise
        {
            readonly float[] samples=new float[512*512];
            public Noise(uint seed)
            {
                for(int i=0;i<samples.Length;i++)
                    samples[i]=(float)(Mix((uint)i^seed)/2147483648.0-1);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public double At(double x,double z,int salt)
            {
                int ix=(int)x,iz=(int)z;
                if(x<ix)ix--;
                if(z<iz)iz--;
                double u=x-ix,v=z-iz;
                double a=u*u*(3-2*u),b=v*v*(3-2*v);
                int x0=(ix+salt*73)&511,x1=(x0+1)&511;
                int z0=((iz+salt*41)&511)<<9,z1=(z0+512)&262143;
                return (samples[z0+x0]*(1-a)+samples[z0+x1]*a)*(1-b)
                      +(samples[z1+x0]*(1-a)+samples[z1+x1]*a)*b;
            }
        }

        readonly struct Basin
        {
            public readonly double X,Z,Rx,Rz;
            readonly double skew;
            public Basin(double x,double z,double rx,double rz,double skew)
            { X=x;Z=z;Rx=rx;Rz=rz;this.skew=skew; }

            public double Distance(double x,double z)
            {
                double a=(x-X+(z-Z)*skew)/Rx,b=(z-Z)/Rz;
                return a*a+b*b;
            }
        }

        // All heights in the drainage pass are unsigned sixteenths of a
        // metre above Datum. Zero is reserved for an undiscovered cell.
        sealed partial class Watershed
        {
            public readonly uint Key;
            public readonly Landform Shape;
            public readonly ushort[] Bed=new ushort[Count], Spill=new ushort[Count];
            public readonly int[] Flow=new int[Count],Links=new int[Count];
            public readonly bool[] ValleyTrunk;
            public readonly byte[] Soil=new byte[Count], Woodland=new byte[Count];
            public readonly int[] Sea=new int[101], LakeDepth=new int[101];
            public readonly bool Tidal,Planar;
            public readonly int Coast;
            const double Span=1280, Step=Span/Size;
            readonly double[] centre, radius, axis;
            readonly bool vertical;

            public bool Regional=>layout!=null;
            public Watershed(Landform shape,uint key,bool regional,bool planar,int coast,CancellationToken token)
            {
                Key=key;Shape=shape;Planar=planar;Coast=coast;
                Tidal=shape==Landform.Coastal||shape==Landform.Mixed||shape==Landform.Islands;
                var noise=new Noise(key);
                var soil=new Noise(Mix(key^0x534f494c));
                if(regional)layout=new RegionalLayout(this);
                var basins=regional?null:Basins();
                if(shape==Landform.Valley)
                {
                    ValleyTrunk=new bool[Count];
                    vertical=(key&1)==0;
                    centre=new double[Size];
                    if(regional)axis=new double[Size];
                    radius=new double[Size];
                    double drift=Random(66)-.5;
                    for(int i=0;i<Size;i++)
                    {
                        double t=(i+.5)*Step;
                        double bend=Span*(.5+drift*(t/Span-.5)*.75)+117*noise.At(t/301,0,50)
                            +43*noise.At(t/101,0,51)+14*noise.At(t/37,0,52)+3*noise.At(t/11,0,53);
                        if(regional)
                        {
                            axis[i]=Span*(.5+drift*(t/Span-.5)*.75)+117*noise.At(t/301,0,50)+47*noise.At(t/182,0,55);
                            bend+=56*noise.At(t/182,0,55)+16*noise.At(t/67,0,56);
                        }
                        // A continuous valley trunk enters from outside the world.
                        centre[i]=i==0?bend:Math.Max(centre[i-1]-Step,Math.Min(centre[i-1]+Step,bend));
                        radius[i]=Step*(1.55+.48*noise.At(t/50,0,54));
                    }
                }
                Parallel.For(0,Size,new ParallelOptions{MaxDegreeOfParallelism=workers.MaxDegreeOfParallelism,
                    CancellationToken=token},z=>MakeRow(z,noise,soil,basins));
                if(Tidal&&Coast!=50)ShapeTidalBand(noise,token);
                RouteWater(token);
                token.ThrowIfCancellationRequested();
                ChooseLakeDepths();
            }

            double Random(uint i)=>Mix(unchecked(Key+i))/4294967296.0;

            Basin[] Basins()
            {
                if(Shape==Landform.GreatLakes)
                {
                    double side=Random(60)<.5?1:-1,tilt=Random(61)*1.2-.6;
                    return new[]{
                        new Basin(Span*(.5+side*.27),Span*(.25+Random(62)*.5),
                            240+Random(63)*75,255+Random(64)*150,tilt),
                        new Basin(Span*(.5-side*.24),Span*(.18+Random(65)*.64),
                            145+Random(66)*75,158+Random(67)*100,tilt*.5)
                    };
                }
                if(Shape!=Landform.Islands)return Array.Empty<Basin>();
                var islands=new List<Basin>();
                for(uint k=60;k<560&&islands.Count<14;k+=5)
                {
                    double x=Span*(.045+.91*Random(k)),z=Span*(.045+.91*Random(k+1));
                    double rx=68+138*Random(k+2),rz=74+130*Random(k+3);
                    bool separated=true;
                    foreach(var other in islands)
                    {
                        double dx=x-other.X,dz=z-other.Z,d=(rx+rz+other.Rx+other.Rz)*.425;
                        if(dx*dx+dz*dz<d*d){separated=false;break;}
                    }
                    if(separated)islands.Add(new Basin(x,z,rx,rz,1.4*Random(k+4)-.7));
                }
                return islands.ToArray();
            }

            static double Shore(Basin[] basins,double x,double z)
            {
                double distance=6;
                foreach(var basin in basins)
                    distance=Math.Min(distance,basin.Distance(x,z));
                return distance;
            }

            static double Ridge(Noise noise,double x,double z)
            {
                double sum=0,weight=1,amp=.53;
                x/=132;z/=132;
                for(int j=0;j<7;j++)
                {
                    double bump=1-Math.Abs(noise.At(x,z,20+j));
                    double signal=bump*bump*weight;
                    sum+=amp*signal;
                    weight=Unit(.18+1.8*signal);
                    amp*=.55;
                    double next=x*1.64-z*1.23;
                    z=x*1.23+z*1.64;
                    x=next;
                }
                return sum;
            }

            static void WarpSurvey(Noise n,double x,double z,double a,double b,out double u,out double v)
            {
                u=x+96*n.At(a/255,b/255,1)+21*n.At(x/67,z/67,2)+5*n.At(a/17,b/17,3);
                v=z+96*n.At(a/255,b/255,4)+21*n.At(x/67,z/67,5)+5*n.At(a/17,b/17,6);
            }

            void MakeRow(int row,Noise n,Noise soil,Basin[] basins)
            {
                double dx=(Mix(unchecked(Key+1))&1)!=0?1:-1,dz=(Random(2)-.5)*2.5;
                double z=(row+.5)*Step;
                int soilMean=55;
                switch(Shape)
                {
                    case Landform.Plains: soilMean+=10;break;
                    case Landform.Valley: soilMean+=7;break;
                    case Landform.GreatLakes: soilMean+=4;break;
                    case Landform.Hills: soilMean+=3;break;
                    case Landform.Mountains: soilMean-=2;break;
                    case Landform.Islands: soilMean-=3;break;
                }
                for(int col=0,i=row*Size;col<Size;col++,i++)
                {
                    // Rotate successive octaves and warp the survey to break up axial ridges.
                    double x=(col+.5)*Step,a=x*.8-z*.6,b=z*.8+x*.6;
                    WarpSurvey(n,x,z,a,b,out double u,out double v);
                    double p=.6*u+.8*v,q=.8*u-.6*v;
                    double fine=n.At(p/29,q/29,14)+.52*n.At(u/13,v/13,15)
                        +.25*n.At(a/6,b/6,16)+.12*n.At(x/2.9,z/2.9,17);
                    double shelf=0,range=0;
                    if(!Regional)
                    {
                        shelf=dx*(x/Span-.5)+dz*(z/Span-.5)+.5*n.At(p/495,q/495,7)
                            +.26*n.At(u/226,v/226,8)+.135*n.At(p/98,q/98,9)+.065*fine;
                        range=Smooth(.22+.78*shelf+.61*n.At(p/260,q/260,10)+.21*n.At(u/102,v/102,11));
                    }
                    double ridge=Shape==Landform.Plains?0:Ridge(n,u,v);
                    double h;
                    if(Regional)
                        h=RegionalHeight(n,x,z,u,v,fine,ridge,vertical?row:col);
                    else switch(Shape)
                    {
                        case Landform.Plains:
                            double bench=Smooth(.46+.95*n.At(p/220,q/220,40));
                            h=154+79*shelf+23*bench+9*n.At(u/86,v/86,41)+4*fine;
                            break;
                        case Landform.Hills:
                            double downs=n.At(p/155,q/155,40)+.42*n.At(u/63,v/63,41);
                            h=118+116*shelf+196*Smooth(.48+.57*downs)+238*ridge+19*fine;
                            break;
                        case Landform.Mountains:
                            double belt=Smooth(.49+.88*n.At(p/381,q/183,40)+.31*n.At(u/151,v/151,41));
                            h=333+277*shelf+(184+1930*ridge)*belt+(15+26*belt)*fine;
                            break;
                        case Landform.Valley:
                            int j=vertical?row:col;
                            double along=Step*((Key&2)!=0?j:Size-1-j);
                            double dist=Math.Abs((vertical?x:z)-centre[j]);
                            double floodplain=62+32*n.At(p/210,q/210,40)+17*n.At(u/85,v/85,41);
                            double bluff=Smooth((dist-floodplain)/160);
                            h=43+along*.104;
                            if(dist>radius[j])
                                h+=9+dist*.087+3*fine+bluff*(92+(330+920*range)*ridge+125*n.At(p/105,q/105,42)+16*fine);
                            break;
                        case Landform.GreatLakes:
                            double rim=Shore(basins,u,v)-1+.42*n.At(p/102,q/102,40)+.18*fine+.25*n.At(u/183,v/183,41);
                            h=154+Math.Min(86,rim*121)+Smooth(rim/.9)*(52*shelf+35*ridge+10*fine+220*range*range);
                            break;
                        case Landform.Islands:
                            double core=1-Shore(basins,.2*x+.8*u,.2*z+.8*v)
                                +.57*n.At(p/108,q/108,40)+.35*n.At(u/43,v/43,41)+.19*fine;
                            h=103*core+Smooth(core)*(55+820*ridge*(.35+.65*range));
                            break;
                        case Landform.Mixed:
                            double foothills=Smooth(.31+.36*shelf+.82*n.At(p/350,q/310,40));
                            double cliffs=Smooth(.41+.75*n.At(u/166,v/166,41));
                            h=181*shelf+(5+12*foothills)*fine+
                                foothills*foothills*(127+164*ridge+1970*cliffs*ridge);
                            break;
                        default:
                            h=shelf*345+range*range*(200+2390*ridge)+(12+40*range)*fine;
                            break;
                    }
                    if(!Tidal&&Shape!=Landform.GreatLakes)h=Math.Max(18,h);
                    Bed[i]=(ushort)Math.Max(1,Math.Min(64000,(int)(Datum+h*16+.5)));
                    double material=soilMean+26*soil.At(a/188,b/188,1)+14*soil.At(x/61,z/61,2)+
                        6*soil.At(a/18,b/18,3)+3*soil.At(x/5,z/5,4);
                    Soil[i]=(byte)(material+.5);
                    double woods=.58*n.At(u/145,v/145,32)+.34*n.At(p/40,q/40,33)
                        +.18*n.At(x/11,z/11,34)+.1*n.At(a/4,b/4,35);
                    if(Shape==Landform.Plains)woods-=.2;
                    Woodland[i]=(byte)(100*Smooth(.41+1.3*woods)+.5);
                }
            }

            // FIFO height buckets implement a priority flood. A depression
            // receives its rim elevation, so a lake has one flat water level.
            // Flow follows previously removed cells, never uphill or in cycles.
            void RouteWater(CancellationToken token)
            {
                int[] head=new int[65536],tail=new int[65536],links=Links,order=new int[Count];
                int[] offsets={-Size,1,Size,-1,1-Size,Size+1,Size-1,-Size-1};
                int lake=Shape==Landform.GreatLakes?Datum+185*16:0;
                for(int i=0;i<Count;i++)
                {
                    if(i>=Size&&i<Count-Size&&(i&Mask)!=0&&(i&Mask)!=Mask&&Bed[i]>lake-56*16)continue;
                    int level=Math.Max((int)Bed[i],lake);
                    Spill[i]=(ushort)level;
                    if(head[level]==0)head[level]=i+1;
                    else links[tail[level]]=i+1;
                    tail[level]=i;
                }
                int count=0;
                for(int h=1;h<head.Length;h++)
                {
                    int entry=head[h];
                    while(entry!=0)
                    {
                        int i=entry-1,x=i&Mask,down=-1,bestDrop=-1;
                        uint tie=0;
                        if((count&16383)==0)token.ThrowIfCancellationRequested();
                        order[count++]=i;
                        for(int k=0;k<8;k++)
                        {
                            int j=i+offsets[k];
                            if((uint)j>=Count||Math.Abs((j&Mask)-x)>1)continue;
                            int level=Spill[j];
                            if(level==0)
                            {
                                level=Math.Max((int)Bed[j],h);
                                Spill[j]=(ushort)level;
                                if(head[level]==0)head[level]=j+1;
                                else links[tail[level]]=j+1;
                                tail[level]=j;
                            }
                            else if(links[j]<0)
                            {
                                int drop=(h-level)*(k<4?1000:707);
                                if(drop<bestDrop)continue;
                                // At most one diagonal can carry flow through a square.
                                // Both ends of an existing crossing link are already
                                // downhill candidates along the sides of this cell.
                                if(Planar&&k>=4)
                                {
                                    int a=(i&~Mask)|(j&Mask),b=(j&~Mask)|x;
                                    if(links[a]==-b-2||links[b]==-a-2)continue;
                                }
                                // A repeatable tie break breaks up straight lines across flats.
                                uint rank=Mix((uint)(i*8+k)^Key);
                                if(drop==bestDrop&&rank<=tie)continue;
                                down=j;bestDrop=drop;tie=rank;
                            }
                        }
                        if(x==0||x==Mask||i<Size||i>=Count-Size||Bed[i]<=lake-56*16)down=-1;
                        entry=links[i];
                        // While queued, links contains a one-based next index.
                        // After removal, reuse its storage for the downstream index.
                        links[i]=-down-2;
                    }
                }
                for(int k=count-1;k>=0;k--)
                {
                    int i=order[k],down=-links[i]-2;
                    Flow[i]++;
                    if(down>=0)Flow[down]+=Flow[i];
                }
                if(Shape==Landform.Valley)
                {
                    for(int j=0;j<Size;j++)
                    {
                        int lo=Math.Max(0,(int)((centre[j]-radius[j])/Step-.5));
                        int hi=Math.Min(Mask,(int)((centre[j]+radius[j])/Step-.5));
                        for(int t=lo;t<=hi;t++)
                            if(Math.Abs((t+.5)*Step-centre[j])<=radius[j])
                            {
                                int i=vertical?j*Size+t:t*Size+j;
                                Flow[i]+=ValleyFlowBonus;
                                ValleyTrunk[i]=true;
                            }
                    }
                }
                double share=SeaShare();
                for(int v=0;v<=100;v++)
                    Sea[v]=Tidal?Spill[order[(int)(Count*(share+.00085*(v-50)))]]:Datum;
            }

            // Set a fill threshold from the available depressions. Thresholds
            // use the original shoreline, independent of later ocean edits.
            void ChooseLakeDepths()
            {
                double share;
                switch(Shape)
                {
                    case Landform.Plains: share=.016;break;
                    case Landform.Mountains: share=.021;break;
                    case Landform.Hills: share=.03;break;
                    case Landform.Islands: share=.004;break;
                    case Landform.Valley: share=.021;break;
                    case Landform.Mixed: share=.032;break;
                    case Landform.GreatLakes:
                        for(int v=0;v<=100;v++)LakeDepth[v]=456-3*v;
                        return;
                    default: share=.026;break;
                }
                var histogram=new int[65536];
                int sea=Sea[50];
                for(int i=0;i<Count;i++)
                    if(Spill[i]>sea&&Spill[i]>Bed[i])histogram[Spill[i]-Bed[i]]++;
                double target=Count*share*(.67+.66*Random(29));
                int bin=histogram.Length-1,count=0;
                for(int v=0;v<=100;v++)
                {
                    while(bin>1&&count<target*(.3+.014*v))count+=histogram[bin--];
                    LakeDepth[v]=bin+1;
                }
            }
        }

        WorldAtlas(Watershed baseMap,int rivers,int lakes,int hills,int ocean,WorldRecipe recipe,CancellationToken token)
        {
            // Each atlas fixes the chosen water levels and the regional layout.
            // The next preview may replace the cache without affecting this one.
            ExtentMetres=recipe.ExtentMetres;
#if COUNTY_UNREAL
            LegacyUnrealSurvey=recipe.LegacyUnrealSurvey;
#endif
            CellSize=ExtentMetres/Size;
            DetailScale=TerrainMap.Extent/ExtentMetres;
            DetailKey=GeneratedWorld.DetailSeed(recipe.seed);
            int version=recipe.version;
            if(version>=20)
            {
                Ruggedness=(recipe.ruggedness-50)/50f;
                Erosion=(recipe.erosion-50)/50f;
                Moisture=(recipe.moisture-50)/50f;
                forestShift=(recipe.forest-50)/50f;
                Wetlands=(recipe.wetlands-50)/50f;
            }
            DetailAmplitude=(.8f+hills*.004f)*(1+.47f*Ruggedness);
            HighPeaks=version>=2;
            Alpine=version>=4;
            CorrectedRivers=version>=17;
            GradedRivers=version>=18;
            ValleyTrunk=baseMap.ValleyTrunk;
            int sea=baseMap.Sea[ocean],lakeDepth=baseMap.LakeDepth[lakes];
            int threshold=RiverThreshold=1150+(100-rivers)*(100-rivers);
            double relief=(1+(hills-50)*.0045)/16.0;
            // Scale the entire vertical survey before the common alpine
            // curve and grade pass, including lake planes and outlets.
            if(version>=20)relief*=1+(recipe.relief-50)*.0056;
            float summit=3600;
            if(Alpine)
            {
                int highest=0;
                foreach(ushort s in baseMap.Spill)if(s>highest)highest=s;
                summit=Math.Max(summit,(float)((highest-sea)*relief)+3);
            }
            Parallel.For(0,Size,workers,row=>{
                int end=(row+1)*Size;
                for(int i=row*Size;i<end;i++)
                {
                    int spill=baseMap.Spill[i],bed=baseMap.Bed[i];
                    if(spill<=sea)
                    {
                        Water[i]=Ocean;
                        Ground[i]=(float)Math.Max(-870,(bed-sea)/16.0-2);
                        continue;
                    }
                    float original=(float)Math.Min(summit,(spill-sea)*relief);
                    float level=Alpine?AlpineHeight(original,summit):
                        HighPeaks?Math.Min(PeakLimit-3,RaiseHighlands(original)):original;
                    if(version>=16)level=Math.Max(WaterFlow.SeaLevel,level);
                    int depth=spill-bed;
                    if(depth>=lakeDepth)
                    {
                        Water[i]=Lake;
                        Surface[i]=level;
                        Ground[i]=level-(float)Math.Min(360,2+(depth-lakeDepth)*.045);
                    }
                    else if(baseMap.Flow[i]>=threshold)
                    {
                        Water[i]=River;
                        Surface[i]=level;
                        Ground[i]=level-(float)Math.Min(12,2.5+baseMap.Flow[i]*.00006);
                    }
                    else Ground[i]=Surface[i]=Alpine?AlpineHeight(original+3,summit):
                        HighPeaks?RaiseHighlands(original+3):level+3;
                }
            });
            token.ThrowIfCancellationRequested();
            if(GradedRivers)ConnectLakes(baseMap,sea,relief,summit);
            var curves=version>=3?new RiverCurves(this,baseMap.Links,baseMap.Flow,baseMap.Key):null;
            if(Alpine)ShapeFoothills();
            if(version>=16)Drainage=new DrainageMap(this,baseMap.Links,baseMap.Flow,token);
            if(baseMap.Regional)landmarks=TraceLandmarks(baseMap,threshold);
            var fresh=Distances(false);
            var salt=baseMap.Tidal?Distances(true):null;
            Parallel.For(0,Size,workers,z=>ScoreSoil(z,baseMap,fresh,salt));
            token.ThrowIfCancellationRequested();
            if(curves!=null)Shores=new WorldShorelines(this,curves,workers);
            if(version>=19&&baseMap.Tidal)baseMap.ShapeShelf(this,token);
        }

        // Two-pass chamfer distance, in thirds of a cell. A padded border
        // prevents a water cell on the east coast influencing the west coast.
        byte[] Distances(bool marine,bool anyWater=false)
        {
            const int stride=Size+2;
            var d=new byte[stride*stride];
            Array.Fill(d,(byte)255);
            for(int z=0,i=0;z<Size;z++)
            {
                int p=(z+1)*stride+1;
                for(int x=0;x<Size;x++,i++,p++)
                {
                    int start=anyWater?(Water[i]!=0?0:255):
                        marine?(Water[i]==Ocean?0:255):(Water[i]==River?0:Water[i]==Lake?11:255);
                    int direct=Math.Min(d[p-1],d[p-stride])+3;
                    int diagonal=Math.Min(d[p-stride-1],d[p-stride+1])+4;
                    d[p]=(byte)Math.Min(start,Math.Min(direct,diagonal));
                }
            }
            for(int z=Size;z>0;z--)
            {
                int end=z*stride;
                for(int p=end+Size;p>end;p--)
                {
                    int direct=Math.Min(d[p+1],d[p+stride])+3;
                    int diagonal=Math.Min(d[p+stride-1],d[p+stride+1])+4;
                    d[p]=(byte)Math.Min((int)d[p],Math.Min(direct,diagonal));
                }
            }
            return d;
        }

        void ScoreSoil(int z,Watershed basis,byte[] fresh,byte[] salt)
        {
            // Use surface elevations to avoid penalising soil beside deep water.
            int north=Math.Min(z+2,Mask)*Size,south=Math.Max(z-2,0)*Size;
            int p=(z+1)*(Size+2)+1;
            for(int x=0,i=z*Size;x<Size;x++,i++,p++)
            {
                if(Water[i]!=0){Fertility[i]=255;continue;}
                float e=Surface[i],a=Surface[i-Math.Min(x,2)],b=Surface[i+Math.Min(Mask-x,2)];
                float c=Surface[north+x],d=Surface[south+x];
                double gx=a-b,gz=c-d,steep=Unit(Math.Sqrt(gx*gx+gz*gz)/230);
                double relief=Math.Max(-1,Math.Min(1,((a+b+c+d)*.25-e)/45));
                double alluvium=Unit(1-fresh[p]/55.0),coast=salt==null?0:Unit(1-salt[p]/27.0);
                double altitude=Unit((e-200)/2100);
                double score=basis.Soil[i]+(23*alluvium*alluvium+10*relief)*(1-steep)
                    -22*steep-39*altitude-30*coast*coast;
                double woods=basis.Woodland[i];
                if(Erosion!=0)score+=Erosion*9*alluvium*alluvium*(1-steep);
                if(Moisture!=0)score+=Moisture*(22-10*steep-6*altitude);
                if(forestShift!=0)
                    woods+=forestShift*(forestShift>0?.58*(100-woods):.86*woods);
                if(Wetlands!=0)
                {
                    // Saturated low ground loses farmland and dense tree
                    // cover. Keep the adjustment local to flat riparian land.
                    double fringe=Math.Max(Unit(1-fresh[p]/24.0),coast);
                    double saturation=Wetlands*fringe*fringe*(1-steep);
                    score-=18*saturation;
                    woods*=1-.55*Math.Max(0,saturation);
                }
                Fertility[i]=(byte)Math.Min(100,Math.Max(0,(int)(score+.5)));
                Forest[i]=(byte)(woods*(1-Smooth((e-1600)/1100.0))+.5);
            }
        }
    }
}
