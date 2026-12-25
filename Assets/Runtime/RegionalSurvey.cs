using System;
using System.Threading.Tasks;

namespace ProjectCounty.Foundation
{
    // A land-use survey is derived from the finished physical world. Never feed
    // occupancy, roads, or the conversion preference back into its watershed.
    public sealed class RegionalSurvey
    {
        const int N=WorldAtlas.Size;
        readonly float Cell;
        readonly WorldAtlas atlas;
        // Four bytes per atlas cell (16 MiB per world). Grade in quarter-percent
        // steps, water and drainage in percent, 5x5 connected count + port flag.
        readonly byte[] grade=new byte[N*N],fresh=new byte[N*N],
            drainage=new byte[N*N],room=new byte[N*N];
        readonly float AcresPerCell;

        internal RegionalSurvey(WorldAtlas world,System.Threading.CancellationToken token=default)
        {
            atlas=world;
            Cell=(float)world.CellSize;
            AcresPerCell=Cell*Cell/4046.8564f;
            var options=new ParallelOptions{CancellationToken=token,MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount-1,1,8)};
            // Finish every grade before reading any neighbours' results.
            Parallel.For(0,N,options,z=>{
                var h=world.Surface;
                for(int x=0,i=z*N;x<N;x++,i++)
                {
                    if(world.Water[i]!=0)continue;
                    float rise=0;
                    if(x>0)rise=Math.Abs(h[i]-h[i-1]);
                    if(x<N-1)rise=Math.Max(rise,Math.Abs(h[i+1]-h[i]));
                    if(z>0)rise=Math.Max(rise,Math.Abs(h[i]-h[i-N]));
                    if(z<N-1)rise=Math.Max(rise,Math.Abs(h[i+N]-h[i]));
                    grade[i]=(byte)Math.Min(255,rise*(400/Cell)+.5f);
                }
            });
            Parallel.For(0,N,options,z=>{
                for(int x=0;x<N;x++)Measure(x,z);
            });
        }

        // Four-way flood fill within a window. Adjacent rows cannot wrap and
        // diagonal contacts across a stream cannot connect two fields.
        static byte Connected(uint dry)
        {
            const uint west=1u|1u<<5|1u<<10|1u<<15|1u<<20;
            uint seen=dry&(1u<<12);
            while(true)
            {
                uint beside=(seen&~west)>>1|(seen&~(west<<4))<<1;
                uint next=seen|((beside|seen<<5|seen>>5)&dry);
                if(seen==next)break;
                seen=next;
            }
            byte count=0;
            while(seen!=0){seen&=seen-1;count++;}
            return count;
        }

        void Measure(int x,int z)
        {
            int i=z*N+x;
            if(atlas.Water[i]!=0)return;
            float height=atlas.Surface[i],head=float.NegativeInfinity;
            int water=0,ocean=0;
            bool coast=false;
            uint dry=0;
            for(int dz=Math.Max(-2,-z);dz<=Math.Min(2,N-1-z);dz++)
            for(int dx=Math.Max(-2,-x);dx<=Math.Min(2,N-1-x);dx++)
            {
                int j=i+dz*N+dx;
                byte kind=atlas.Water[j];
                if(kind==0)
                {
                    if(grade[j]<60)dry|=1u<<((dz+2)*5+dx+2);
                    continue;
                }
                int d2=dx*dx+dz*dz;
                if(d2<=2)head=Math.Max(head,atlas.Surface[j]);
                if(kind==1){ocean++;coast|=d2<=2;}
                else water=Math.Max(water,Math.Max(0,110-d2*11-(int)Math.Min(100,Math.Abs(height-atlas.Surface[j]))));
            }
            fresh[i]=(byte)water;
            // Low banks can be dry today yet poorly drained. Salt water adds
            // exposure, never irrigation. A protected inlet helps freight.
            drainage[i]=(byte)Math.Clamp(20+20*(height-head),10,100);
            room[i]=(byte)(Connected(dry)|(coast&&ocean<=10?128:0));
        }

        internal int Index(double x,double z)=>
            Math.Clamp((int)(x/Cell),0,N-1)+Math.Clamp((int)(z/Cell),0,N-1)*N;
        internal float Fresh(int i)=>fresh[i]*.01f;
        internal float Drainage(int i)=>drainage[i]*.01f;
        internal bool Harbor(int i)=>(room[i]&128)!=0;
        internal float Room(int i)=>(room[i]&31)/25f;

        // Base scores are available everywhere even before a terrain tile is
        // streamed. Use TerrainMap.Suitability.At for actual placement decisions.
        public SiteSurvey CellAt(int x,int z,SiteAccess access=default)
        {
            if((uint)x>=N||(uint)z>=N)throw new ArgumentOutOfRangeException();
            int i=z*N+x;
            return new SiteSurvey(atlas.Water[i]!=0,grade[i]*.25f,atlas.Fertility[i],
#if COUNTY_UNREAL
                Fresh(i),Drainage(i),Harbor(i),AcresPerCell*(room[i]&31),Room(i),access,!atlas.LegacyUnrealSurvey);
#else
                Fresh(i),Drainage(i),Harbor(i),AcresPerCell*(room[i]&31),Room(i),access);
#endif
        }
    }
}
