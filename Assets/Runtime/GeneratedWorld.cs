using System;
using System.Threading;

namespace ProjectCounty.Foundation
{
    // All evaluations are pure functions of the locked atlas, coordinates and seed.
    // No per-chunk PRNG, mutable terrain cache, or dependence on camera LOD.
    public sealed class GeneratedWorld
    {
        public readonly WorldRecipe Recipe;
        public readonly WorldAtlas Atlas;
        public double ExtentMetres=>Atlas.ExtentMetres;
        public double CellSize=>Atlas.CellSize;
        public readonly RegionalSurvey Survey;
        public WorldShorelines Shores=>Atlas.Shores;
        public readonly ShoreSurvey Coasts;
        public readonly JurisdictionMap Counties;
        public readonly StateSurvey States;
        public readonly MapPoint Start;
        readonly ushort[] locations;
        internal readonly (long Dry,long Wet)[] CountyCoverage;
        const int N=WorldAtlas.Size;
        // Reference pitch for the original atlas displacement noise only.
        internal const double Cell=TerrainMap.Extent/N;
        public int CountyAt(int x,int z)=>locations[z*N+x];
        public int StateAt(int x,int z)=>States?.Owner(CountyAt(x,z)).Index??-1;

        public static GeneratedWorld Generate(WorldRecipe recipe)=>Generate(recipe,default);

        public static GeneratedWorld Generate(WorldRecipe recipe,CancellationToken token)
        {
            if(recipe==null||!recipe.Valid)throw new ArgumentException("Unsupported world settings.");
            token.ThrowIfCancellationRequested();
            return new GeneratedWorld(recipe.Copy(),token);
        }

        GeneratedWorld(WorldRecipe r,CancellationToken token)
        {
            Recipe=r;
            WorldAtlas reference;
            if(r.AutomaticSurvey)
            {
                // Survey the selected landscape itself. Ignore any counts left
                // on a draft copied from an older world or a previous preview.
                reference=Atlas=WorldAtlas.Generate(r,token);
                long dry=0;
                for(int z=0,i=0;z<N;z++)
                {
                    token.ThrowIfCancellationRequested();
                    for(int x=0;x<N;x++,i++)dry+=255-Atlas.Shores.Coverage(i);
                }
                double milesPerCell=(double)r.ExtentMiles/N;
                (r.states,r.counties)=WorldRecipe.CountsForLand(dry*milesPerCell*milesPerCell/255);
            }
            else
            {
                // Earlier surveys used the unamplified watershed as their reference.
                var original=new WorldRecipe {version=1,type=r.type,seed=r.seed,counties=Math.Min(r.counties,16),conversion=r.conversion};
                reference=WorldAtlas.Generate(original,token);
                token.ThrowIfCancellationRequested();
                Atlas=original.Code==r.Code?reference:WorldAtlas.Generate(r,token);
            }
            token.ThrowIfCancellationRequested();
            if(r.version>=19)Coasts=new ShoreSurvey(Atlas,token);
            Survey=new RegionalSurvey(Atlas,token);
            CountyCoverage=new (long,long)[r.counties];
            Counties=r.version>=5?TerrainSurvey.Build(reference,this,out locations,out States,token):
                WorldCounties.Survey(reference,r,out locations);
            if(r.version<5)MeasureCounties(locations,token);
            token.ThrowIfCancellationRequested();
            Start=ChooseStart();
            if(r.regionalRoads)
            {
                var target=Start;
                double nearest=double.PositiveInfinity;
                foreach(var city in Counties.Areas)
                {
                    if(!city.IsCountySeat)continue;
                    double dx=city.Label.X-target.X,dz=city.Label.Z-target.Z;
                    if(dx*dx+dz*dz>=nearest)continue;
                    nearest=dx*dx+dz*dz;
                    Start=city.Label;
                }
            }
        }

        // Retain the county surface survey used for rural reserves so opening
        // the directory never needs a second scan of four million atlas cells.
        internal void MeasureCounties(ushort[] ownership,CancellationToken token)
        {
            for(int z=0,i=0;z<N;z++)
            {
                token.ThrowIfCancellationRequested();
                for(int x=0;x<N;x++,i++)
                {
                    int wet=Shores!=null?Shores.Coverage(i):Atlas.Water[i]==0?0:255;
                    ref var area=ref CountyCoverage[ownership[i]];
                    area.Dry+=255-wet;
                    area.Wet+=wet;
                }
            }
        }

        // Prefer a gently sloping, fertile overlook near water, with space to build.
        MapPoint ChooseStart()
        {
            int best=-1;
            double bestScore=double.NegativeInfinity;
            for(int z=6;z<N-6;z+=3)
            for(int x=6;x<N-6;x+=3)
            {
                int i=z*N+x;
                if(Atlas.Water[i]!=0||Atlas.Ground[i]<4)continue;
                float h=Atlas.Ground[i];
                double dx=x-N*.5,dz=z-N*.5;
                double score=Atlas.Fertility[i]*.15-(dx*dx+dz*dz)*.00012-Math.Max(0,h-160)*.05;
                if(score+22<=bestScore)continue;
                if(Shores!=null&&Shores.Signed((x+.5)*CellSize,(z+.5)*CellSize)>-.5f)continue;
                float variation=0;
                bool wet=false,near=false;
                for(int a=-1;a<=1;a++)
                for(int b=-1;b<=1;b++)
                {
                    int d=a*N+b;
                    wet|=Atlas.Water[i+d]!=0;
                    near|=Atlas.Water[i+3*d]!=0||Atlas.Water[i+5*d]!=0;
                    variation=Math.Max(variation,Math.Abs(h-Atlas.Ground[i+d]));
                }
                score+=(near?22:0)-(wet?100:0)-variation*.8;
                if(score>bestScore){bestScore=score;best=i;}
            }
            if(best<0)throw new InvalidOperationException("No dry starting point found.");
            return new MapPoint((best%N+.5)*CellSize,(best/N+.5)*CellSize);
        }

        static uint Mix(uint value)
        {
            unchecked
            {
                value=(value^(value>>16))*0x7feb352du;
                value=(value^(value>>15))*0x846ca68bu;
                return value^(value>>16);
            }
        }
        static float Lerp(float a,float b,float t)=>a+(b-a)*t;
        static float Clamp(float f)=>Math.Max(0,Math.Min(1,f));
        static float Smooth(float t)=>t*t*(3-2*t);
        static float Corner(uint h)=>(Mix(h)>>8)*(1f/8388608)-1;
        internal static uint DetailSeed(int seed)=>Mix((uint)seed+0x4317bu);
        float Noise(double x,double z,double period,uint salt)=>Noise(Atlas.DetailKey,x,z,period,salt);
        static float Noise(uint key,double x,double z,double period,uint salt)
        {
            x/=period;z/=period;
            int i=(int)x,j=(int)z;
            float u=Smooth((float)(x-i)),v=Smooth((float)(z-j));
            unchecked
            {
                const uint a=0x9e3779b9u,b=0x85ebca6bu;
                uint k=(key^salt)+(uint)i*a+(uint)j*b;
                return Lerp(Lerp(Corner(k),Corner(k+a),u),Lerp(Corner(k+b),Corner(k+b+a),u),v);
            }
        }

        // Evaluate the displacement in the original atlas coordinates so its
        // offsets stay proportional to cell size. Ground detail stays in metres.
        void Grid(double x,double z,out int i,out float u,out float v)=>Grid(Atlas,x,z,out i,out u,out v);

        static void Grid(WorldAtlas atlas,double x,double z,out int i,out float u,out float v)
        {
            uint key=atlas.DetailKey;
            x=Math.Clamp(x,0,atlas.ExtentMetres)*atlas.DetailScale;
            z=Math.Clamp(z,0,atlas.ExtentMetres)*atlas.DetailScale;
            double a=(x+78*Noise(key,x,z,2048,51)+17*Noise(key,x,z,294,76)+5*Noise(key,x,z,71,81))/Cell-.5;
            double b=(z+78*Noise(key,x,z,1710,82)+17*Noise(key,x,z,318,97)+5*Noise(key,x,z,86,18))/Cell-.5;
            a=Math.Clamp(a,0,N-1);b=Math.Clamp(b,0,N-1);
            int k=Math.Min((int)a,N-2),l=Math.Min((int)b,N-2);
            i=l*N+k;u=(float)(a-k);v=(float)(b-l);
        }

        // Weights are interpolated first, keeping shores sub-cell and lake surfaces
        // flat. A slight overlap at diagonal crossings joins eight-way river paths.
        byte Water(int i,float u,float v,out float level,out float depth,out float cover)
        {
            var water=Atlas.Water;
            int j=i+1,k=i+N,l=k+1;
            level=depth=cover=0;
            if((water[i]|water[j]|water[k]|water[l])==0)return 0;
            float total=0,wetHeight=0,bed=0,strongest=0;
            byte kind=0;
            void Add(int q,float w)
            {
                if(water[q]==0)return;
                total+=w;
                wetHeight+=Atlas.Surface[q]*w;
                bed+=Atlas.Ground[q]*w;
                if(w>strongest){strongest=w;kind=water[q];}
            }
            Add(i,(1-u)*(1-v));Add(j,u*(1-v));Add(k,(1-u)*v);Add(l,u*v);
            if(total<=0)return 0;
            level=kind==1?WaterFlow.SeaLevel:wetHeight/total;
            depth=Math.Max(.6f,level-bed/total);
            cover=total+(kind==3?.07f:0);
            return cover>=.5f?kind:(byte)0;
        }

        // The PCW3 field determines which side of the bank we are on. Use
        // the watershed only for physical properties. A curved channel can
        // leave the four nearest atlas samples, especially on tight bends.
        byte Channel(int i,float u,float v,float cover,out float level,out float depth)
        {
            level=depth=0;
            if(cover<=0)return 0;
            int x=i%N,z=i/N;
            float total=0,head=0,bed=0,strongest=0;
            int nearest=i;
            byte kind=0;
            void Gather(int radius)
            {
                int left=Math.Max(-x,1-radius),right=Math.Min(N-1-x,radius);
                int south=Math.Max(-z,1-radius),north=Math.Min(N-1-z,radius);
                for(int b=south;b<=north;b++)
                for(int a=left;a<=right;a++)
                {
                    int j=i+b*N+a;
                    byte wet=Atlas.Water[j];
                    if(wet==0)continue;
                    float w=radius*radius-(a-u)*(a-u)-(b-v)*(b-v);
                    if(w<=0)continue;
                    w=w*w*w;
                    total+=w;
                    head+=Atlas.Surface[j]*w;
                    bed+=Atlas.Ground[j]*w;
                    if(w>strongest){strongest=w;kind=wet;nearest=j;}
                }
            }
            Gather(2);
            if(total==0)Gather(4);
            if(total==0)return 0;
            // A lake has its own spill elevation. Nearby reaches, or a
            // second lake on another terrace, must not tilt its surface.
            level=kind==1?WaterFlow.SeaLevel:kind==2&&Coasts!=null?Atlas.Surface[nearest]:head/total;
            depth=Math.Max(.6f,level-bed/total);
            return kind;
        }

        // Main rivers use the atlas. For a narrow creek, shape the bank and
        // bed to its local width, and use the head interpolated along its path.
        byte Hydrology(double x,double z,int i,float u,float v,out float level,out float depth,out float cover,
            out float margin,out RiverValleys.Section section,out byte body,bool ground=false)
        {
            section=default;
            body=0;
            if(Shores==null)
            {
                byte legacy=Water(i,u,v,out level,out depth,out cover);
                margin=cover-.5f;
                return legacy;
            }
            margin=Shores.MainBank(x,z);
            HeadwaterNetwork.Hit creek=default;
            float mainMargin=-170;
            bool fine=Shores.Streams!=null&&Shores.Streams.Sample(x,z,out creek,out mainMargin);
            bool useCreek=fine&&creek.Margin>margin*CellSize;
            if(ground&&Atlas.CorrectedRivers&&fine&&creek.Margin<0&&margin<0)
            {
                // Shape a single parent valley under all tributaries. The
                // fine mask ends at 170 m, so fade its dry extension first.
                float narrow=mainMargin/(float)CellSize;
                margin=Lerp(margin,Math.Max(margin,narrow),Smooth(Clamp((170+mainMargin)/95)));
                useCreek=false;
            }
            if(Shores.Valleys!=null)
            {
                if(useCreek)margin=creek.Margin/(float)CellSize;
                section=Shores.Valleys.Sample(x,z,margin);
                if(fine&&creek.Index<Shores.Streams.MainSegments)useCreek=false;
                else if(fine&&creek.Margin>=0&&section.Width>0)
                    useCreek=creek.Axis<section.Axis;
            }
            if(useCreek)
            {
                if(Shores.Valleys==null)margin=creek.Margin/(float)CellSize;
                level=creek.Head;
                depth=Math.Clamp(.26f+.024f*creek.Radius,.26f,4f);
                float valley=Clamp((level-300)/1700);
                float width=creek.Margin<0?Math.Min(330,110+creek.Radius*3+200*valley):Math.Max(8,creek.Radius*3);
                cover=Clamp(.5f+creek.Margin/width);
                if(Shores.Valleys!=null)
                {
                    var s=Shores.Streams[creek.Index];
                    float dx=s.X1-s.X0,dz=s.Z1-s.Z0;
                    float slope=(s.H0-s.H1)/Math.Max(1,MathF.Sqrt(dx*dx+dz*dz));
                    float radius=creek.Radius;
                    if(Atlas.CorrectedRivers&&section.Width>0)
                    {
                        // At the join the bed must have the receiving
                        // channel's full depth on both sides of its axis.
                        float join=Smooth(Clamp(1-(section.Axis-creek.Axis)/Math.Max(1,section.Radius)));
                        depth=Lerp(depth,section.Depth,join);
                        radius=Lerp(radius,section.Radius,join);
                    }
                    section=RiverValleys.Section.Creek(level,radius,creek.Margin,slope);
                }
                return margin>=0?(byte)3:(byte)0;
            }
            cover=Clamp(.5f+margin);
            body=Channel(i,u,v,cover,out level,out depth);
            byte kind=cover>=.5f?body:(byte)0;
            if(section.Width>0)
            {
                level=section.Weight==1?section.Head:Lerp(level,section.Head,section.Weight);
                depth=Lerp(depth,section.Depth,section.Weight);
                if(margin>=0&&(kind==0||section.Axis<=section.Radius))return 3;
            }
            return kind;
        }

        // A read-only view of the same local head and bend used by the bed.
        internal RiverValleys.Section BankAt(double x,double z,out float level)
        {
#if COUNTY_UNREAL
            // The lab has already carved its channels. It has no second
            // RiverValleys cross-section to superimpose on the sampled bank.
            if(Atlas.Lab!=null)
            {
                WaterAt(x,z,out level);
                return default;
            }
#endif
            Grid(x,z,out int i,out float u,out float v);
            Hydrology(x,z,i,u,v,out level,out _,out _,out _,out var section,out _);
            return section;
        }

        internal byte WaterAt(double x,double z,out float level)
        {
#if COUNTY_UNREAL
            if(Atlas.Lab is {} lab)return lab.WaterAt(x,z,out level,out _);
#endif
            Grid(x,z,out int i,out float u,out float v);
            return Hydrology(x,z,i,u,v,out level,out _,out _,out _,out _,out _);
        }

        internal float ShoreSample(double x,double z,out float level)
        {
#if COUNTY_UNREAL
            if(Atlas.Lab!=null)
            {
                WaterAt(x,z,out level);
                return Math.Clamp(Shores.Signed(x,z),-.5f,.5f);
            }
#endif
            Grid(x,z,out int i,out float u,out float v);
            Hydrology(x,z,i,u,v,out level,out _,out _,out float margin,out _,out _);
            return Shores==null?margin:Math.Clamp(margin,-.5f,.5f);
        }

        // Use a cubic profile over the foothills so the atlas lattice
        // leaves no sharp changes of slope between the streamed vertices.
        static float Cubic(float a,float b,float c,float d,float t)
        {
            float s=t*t*(3-2*t);
            return b+(c-b)*s+.5f*t*(1-t)*((1-t)*(c-a)-t*(d-b));
        }
        internal static float StreamGrade(WorldAtlas atlas,float x,float z)
        {
#if COUNTY_UNREAL
            if(atlas.Lab is {} lab)return lab.Surface(x,z);
#endif
            Grid(atlas,x,z,out int i,out float u,out float v);
            var g=atlas.Surface;
            float h=Lerp(Lerp(g[i],g[i+1],u),Lerp(g[i+N],g[i+N+1],u),v);
            return Math.Clamp(Foothill(g,i,u,v,h)-2,.3f,WorldAtlas.PeakLimit-1);
        }

        static float Detail(WorldAtlas atlas,double x,double z,float h)
        {
            float scale=atlas.DetailAmplitude*(1+Clamp((h-80)/1050)*4.2f);
            uint key=atlas.DetailKey;
            return scale*(6*Noise(key,x,z,1140,831)+2.8f*Noise(key,x,z,462,119)+
                1.05f*Noise(key,x,z,187,654)+.34f*Noise(key,x,z,68,845)+.09f*Noise(key,x,z,29,932));
        }

        internal static float ChannelGrade(WorldAtlas atlas,float x,float z,float radius)
        {
#if COUNTY_UNREAL
            if(atlas.Lab is {} lab)return lab.Surface(x,z);
#endif
            float h=StreamGrade(atlas,x,z)+2;
            float cut=1.8f+Math.Min(4,radius*.11f);
            return Math.Max(WaterFlow.SeaLevel,h+Math.Min(0,Detail(atlas,x,z,h))*Clamp(h/10)-cut);
        }

        static float Foothill(float[] g,int i,float u,float v,float linear)
        {
            if(linear<=320||i%N==0||i%N>=N-2||i<N||i>=N*(N-2))return linear;
            float Row(int j)=>Cubic(g[j-1],g[j],g[j+1],g[j+2],u);
            float h=Cubic(Row(i-N),Row(i),Row(i+N),Row(i+2*N),v);
            return Lerp(linear,h,.92f*Smooth(Clamp((linear-320)/640)));
        }

        // A meandering low line between two broader shoulders. On a hillside
        // filter along the fall line so short tributary hollows run downhill.
        // Interpolate the parent gradient before normalizing it. Rotating the
        // entire world position by a changing gradient would tear the field.
        float LocalRelief(double x,double z,int i,float u,float v,float cover)
        {
            if(cover>=.45f)return 0;
            // Skip the full region and nation meshes, which use only
            // existing regional anchors.
            double ax=x/CellSize,az=z/CellSize;
            double fx=ax-Math.Round(ax),fz=az-Math.Round(az);
            if(fx==0&&fz==0)return 0;
            var g=Atlas.Surface;
            int left=i%N==0?0:-1,right=i%N==N-2?1:2;
            int down=i<N?0:-N,up=i>=N*(N-2)?N:2*N;
            float Across(int j)=>Lerp(g[j+1]-g[j+left],g[j+right]-g[j],u);
            float Along(int j)=>Lerp(g[j+N]-g[j+down],g[j+up]-g[j],v);
            float dx=Lerp(Across(i),Across(i+N),v);
            float dz=Lerp(Along(i),Along(i+1),u);
            float rise=MathF.Sqrt(dx*dx+dz*dz);
            float slope=rise/(float)(2*CellSize);
            float inverse=1/Math.Max(12,rise);
            // A fixed rotation breaks up the survey axes. Positive offsets
            // keep the noise lattice in its original positive quadrant.
            double a=ExtentMetres+.8*x+.6*z,b=ExtentMetres+.8*z-.6*x;
            double east=(.8*dx+.6*dz)*inverse,north=(.8*dz-.6*dx)*inverse;
            double p=a+65*Noise(a,b,345,323)+10*Noise(a,b,97,324);
            double q=b+59*Noise(a,b,318,325)+9*Noise(a,b,89,326);
            float Fold(double width,uint salt)
            {
                double ex=east*width*.88,ez=north*width*.88;
                float value=.46f*Noise(p,q,width,salt)+.27f*(Noise(p+ex,q+ez,width,salt)+Noise(p-ex,q-ez,width,salt));
                float hollow=1-Smooth(Clamp(Math.Abs(value)*2.6f));
                return .38f+.55f*value-hollow;
            }
            // Flat island benches and valley floors have little room for a
            // street. Keep them gentler than the surrounding foothills.
            float rolling=Recipe.type switch
            {
                "PL"=>.44f,"RV"=>.32f,"GL"=>.38f,"RH"=>.54f,"MT"=>.18f,"AR"=>.16f,_=>.36f
            };
            float side=Smooth(Clamp((slope-.045f)*5));
            float strength=(.8f+Recipe.hills*.004f)*(rolling+side*Math.Min(10,13*slope));
            strength*=1+.65f*Atlas.Ruggedness;
            float relief=3.4f*Fold(191,327)+1.28f*Fold(81,328)+
                .42f*Noise(p,q,41,329)+.17f*Noise(a,b,22,330);

            // Keep the regional mesh samples and marked survey centres fixed.
            // The bank blend below still owns the final approach to the water.
            int cx=Math.Clamp((int)ax,0,N-1),cz=Math.Clamp((int)az,0,N-1);
            float weight=Smooth(Clamp((float)((fx*fx+fz*fz)*42)));
            if(Atlas.LandmarkAt(cx,cz)!=WorldAtlas.Landmark.None)
            {
                double mx=ax-cx-.5,mz=az-cz-.5;
                weight*=Smooth(Clamp((float)((mx*mx+mz*mz)*6)));
            }
            return relief*strength*weight*Smooth(Clamp((.45f-cover)*3));
        }

        // Shape both sides of a bank in metres. Cuts in a ledge line up
        // across the waterline. Shoals and pools always remain submerged.
        float ShoreHeight(double x,double z,float margin,float level,float original,float relief,float weight)
        {
            bool wet=margin>=0;
            float d=Math.Abs(margin)*(float)CellSize;
            float reach=wet?310:192;
            if(d>=reach||weight<=0)return original;
            var p=Coasts.Sample(x,z);
            if(p.Weight<=0)return original;
            float bend=Noise(x,z,107,631);
            float cut=Noise(x,z,34,632);
            float rock=p.Rock;
            float beach=(1-rock)*(1-p.Marsh);
            float slope=.012f*p.Marsh+.054f*beach*(1-.70f*p.Shelter)+.39f*rock;
            float ramp=d*slope*(1+.32f*bend+.12f*cut);
            float ledge=Smooth(Clamp((d+7*cut+10*bend-13)/8));
            ramp+=rock*(wet?2.1f:3.2f)*ledge;
            if(wet)
            {
                float bar=Clamp(1-Math.Abs(d-46-19*bend-7*cut)/19);
                float pool=Smooth(Clamp((cut-.15f)*2))*Smooth(Clamp(d/12))*(1-Smooth(Clamp((d-30)/45)));
                ramp*=1-.68f*Smooth(bar)*beach;
                ramp+=pool*(.36f+.96f*rock);
            }
            // A low bluff runs out of relief quickly. Round the shoulder
            // over to the plain, or into the basin below the waterline.
            float limit=Math.Max(wet?.6f:1.8f,relief)+rock*(wet?1.5f:2.5f);
            if(ramp>limit*.5f)ramp=limit*(1-.25f*limit/ramp);
            float exposure=wet?55+58*p.Shelter:24+34*p.Shelter;
            float fade=Smooth(Clamp((d-exposure)/(reach-exposure)));
            float target=wet?level-Math.Max(.12f,ramp):level+Math.Max(.08f,ramp);
            float shaped=Lerp(original,target,weight*p.Weight*(1-fade));
            return wet?Math.Min(level-.08f,shaped):Math.Max(level+.06f,shaped);
        }

        public float Height(double x,double z)
        {
#if COUNTY_UNREAL
            // PCW21 uses the final bed in physical metres, including local
            // relief. The atlas remains a coarse survey for regional planning.
            if(Atlas.Lab is {} lab)return lab.Height(x,z);
#endif
            Grid(x,z,out int i,out float u,out float v);
            // Carve the bed once at the curved channel. The old gridded bed
            // would otherwise remain visible as a trench on the dry side.
            var g=Shores==null?Atlas.Ground:Atlas.Surface;
            float h=Lerp(Lerp(g[i],g[i+1],u),Lerp(g[i+N],g[i+N+1],u),v);
            if(Atlas.Alpine)h=Foothill(g,i,u,v,h);
            byte kind=Hydrology(x,z,i,u,v,out float level,out float depth,out float cover,out float margin,out var section,out byte body,true);
            bool coast=Coasts!=null&&(body==1||body==2);
            if(kind!=0)
            {
                float taper=Clamp((cover-.5f)*(kind==3?7:3.1f));
                if(section.Width>0)
                {
                    float fraction=Clamp(-section.Distance/Math.Max(1,section.Radius));
                    taper=Lerp(taper,1-(1-fraction)*(1-fraction),section.Weight);
                }
                float bed=level-Math.Max(.04f,depth*taper);
                if(coast&&kind!=3)bed=ShoreHeight(x,z,margin,level,bed,depth,1-section.Weight);
                return Math.Max(TerrainMap.MinHeight,bed);
            }
            // Octaves around 98 m and 12 m sample spacing. Detail tapers to
            // zero toward water and low plains, increasing on steeper uplands.
            float detail=Detail(Atlas,x,z,h);
            if(Atlas.CorrectedRivers)detail=Shores.Streams.Terrain.SupportedDetail(i,u,v,detail);
            if(Recipe.version>=15)detail+=LocalRelief(x,z,i,u,v,cover);
            float land=Math.Max(.55f,h+detail*Clamp(h/10));
            // Blend the ravine into the bank that surrounds it. Switching
            // directly to the unsmoothed hillside leaves a ledge on steep runs.
            if(cover>0)
            {
                float bank=Smooth(Clamp(cover*2));
                float toe=level+.03f+(.5f-cover)*4;
                if(Atlas.Alpine)land=Lerp(land,toe,bank);
                else land=Math.Max(toe,Lerp(land,toe,bank));
            }
            if(coast)land=ShoreHeight(x,z,margin,level,land,h-level,1-section.Weight);
            if(section.Width>0)land=section.Bank(land);
            if(Atlas.CorrectedRivers)land=Shores.Streams.Terrain.Bank(x,z,-margin*(float)CellSize,land);
            return Math.Min(Atlas.HighPeaks?WorldAtlas.PeakLimit:3800f,land);
        }

        float Field(byte[] data,int i,float u,float v)
        {
            float a=0,w=0;
            void Add(int n,float weight)
            {
                if(Atlas.Water[n]!=0)return;
                a+=data[n]*weight;w+=weight;
            }
            Add(i,(1-u)*(1-v));Add(i+1,u*(1-v));Add(i+N,(1-u)*v);Add(i+N+1,u*v);
            return w>0?a/w:0;
        }
        public float Fertility(double x,double z)
        {
#if COUNTY_UNREAL
            if(Atlas.Lab is {} lab)
            {
                var point=lab.Sample(x,z);
                return point.Water==0?100*Clamp(point.Fertility):-1;
            }
#endif
            Grid(x,z,out int i,out float u,out float v);
            if(Shores!=null?Shores.Signed(x,z)>=0:Water(i,u,v,out _,out _,out _)!=0)return -1;
            return Math.Clamp(Field(Atlas.Fertility,i,u,v)+5*Noise(x,z,514,997)+2*Noise(x,z,103,998),0,100);
        }
        public float Woodland(double x,double z)
        {
#if COUNTY_UNREAL
            if(Atlas.Lab is {} lab)
            {
                var point=lab.Sample(x,z);
                return point.Water==0?Clamp(point.Cover):0;
            }
#endif
            Grid(x,z,out int i,out float u,out float v);
            return Clamp(.01f*Field(Atlas.Forest,i,u,v)+.24f*Noise(x,z,465,776)+.12f*Noise(x,z,139,774));
        }

        // The refined river can expose a bank inside four wet atlas cells.
        // Extend the surrounding woodland across that gap for drawing only.
        // The survey and farm simulation keep their original Woodland values.
        internal float ForestCover(double x,double z)
        {
#if COUNTY_UNREAL
            if(Atlas.Lab!=null)return Woodland(x,z);
#endif
            Grid(x,z,out int i,out float u,out float v);
            var water=Atlas.Water;
            var trees=Atlas.Forest;
            float woods=Lerp(Lerp(Bank(i),Bank(i+1),u),Lerp(Bank(i+N),Bank(i+N+1),u),v);
            return Clamp(.01f*woods+.24f*Noise(x,z,465,776)+.12f*Noise(x,z,139,774));

            float Bank(int cell)
            {
                if(water[cell]==0)return trees[cell];
                int cx=cell%N,cz=cell/N;
                int sum=0,count=0;
                for(int j=Math.Max(0,cz-1);j<=Math.Min(N-1,cz+1);j++)
                for(int k=Math.Max(0,cx-1);k<=Math.Min(N-1,cx+1);k++)
                {
                    int q=j*N+k;
                    if(water[q]!=0)continue;
                    sum+=trees[q];count++;
                }
                return count>0?sum/(float)count:0;
            }
        }
    }
}
