using System;
using System.Threading;

namespace ProjectCounty.Foundation
{
    public readonly struct ShoreProfile
    {
        public readonly float Rock,Shelter,Marsh,Weight;
        internal ShoreProfile(float rock,float shelter,float marsh,float weight)
        {
            Rock=rock;Shelter=shelter;Marsh=marsh;Weight=weight;
        }
    }

    // PCW19. Keep attributes of the bank separate from the signed water
    // boundary. This field can change the cross-section, never the topology.
    public sealed class ShoreSurvey
    {
        const int N=WorldAtlas.Size;
        readonly ushort[] profiles=new ushort[N*N];
        readonly double inverse;

        internal ShoreSurvey(WorldAtlas atlas,CancellationToken token)
        {
            inverse=1/atlas.CellSize;
            var water=atlas.Water;
            var height=atlas.Surface;
            // Work on a two-cell apron on both sides. The interior of an
            // ocean needs neither a slope survey nor a search for coves.
            for(int z=0,i=0;z<N;z++)
            {
                token.ThrowIfCancellationRequested();
                for(int x=0;x<N;x++,i++)
                {
                    byte kind=water[i];
                    if(kind!=1&&kind!=2)continue;
                    if((x==0||water[i-1]==kind)&&(x==N-1||water[i+1]==kind)&&
                       (z==0||water[i-N]==kind)&&(z==N-1||water[i+N]==kind))continue;
                    for(int b=Math.Max(0,z-2);b<=Math.Min(N-1,z+2);b++)
                    for(int a=Math.Max(0,x-2);a<=Math.Min(N-1,x+2);a++)
                        profiles[b*N+a]=1;
                }
            }
            for(int z=0,i=0;z<N;z++)
            {
                token.ThrowIfCancellationRequested();
                for(int x=0;x<N;x++,i++)
                {
                    if(profiles[i]==0)continue;
                    int nearest=100,bank=i;
                    float upland=0,total=0;
                    for(int b=Math.Max(0,z-2);b<=Math.Min(N-1,z+2);b++)
                    for(int a=Math.Max(0,x-2);a<=Math.Min(N-1,x+2);a++)
                    {
                        int j=b*N+a,d=(a-x)*(a-x)+(b-z)*(b-z);
                        if(water[j]==0)
                        {
                            float w=1f/(1+d);
                            upland+=height[j]*w;total+=w;
                        }
                        else if(water[j]<=2&&d<nearest){nearest=d;bank=j;}
                    }
                    if(total==0){profiles[i]=0;continue;}
                    float head=water[bank]==1?WaterFlow.SeaLevel:height[bank];
                    float rise=Math.Max(0,upland/total-head);
                    // A sheltered inlet has land on multiple sides even at
                    // the longer fetch. A projecting point faces open water.
                    int open=0;
                    for(int r=3;r<=6;r+=3)
                    for(int b=-r;b<=r;b+=r)
                    for(int a=-r;a<=r;a+=r)
                        if((a!=0||b!=0)&&water[Math.Clamp(z+b,0,N-1)*N+Math.Clamp(x+a,0,N-1)]==water[bank])open++;
                    float shelter=Ease((11-open)/7f);
                    // On the coastal plain an exposed bluff may be only
                    // 4–6 m high. Inland relief alone misses these points.
                    float bluff=Ease((open-6)/6f)*Ease((rise-3)/3f);
                    float rock=Math.Max(Ease((rise-6)/37f),bluff)*(1-.36f*shelter);
                    float marsh=Ease((16-rise)/11f)*shelter;
                    float wetlands=atlas.Wetlands;
                    if(wetlands<0)marsh*=1+wetlands;
                    else if(wetlands>0)
                    {
                        // More wetland allows marshes farther up sheltered
                        // banks, keeping exposed rock and high bluffs dry.
                        float reach=Ease((16+14*wetlands-rise)/(11+6*wetlands));
                        float quiet=Ease((11+3*wetlands-open)/(7+2*wetlands));
                        marsh=Math.Max(marsh,reach*quiet*(1-rock));
                    }
                    profiles[i]=(ushort)(0x8000|Pack(rock)<<10|Pack(shelter)<<5|Pack(marsh));
                }
            }
        }

        static int Pack(float t)=>(int)(31*t+.5f);
        static float Ease(float t)
        {
            t=Math.Clamp(t,0,1);
            return t*t*(3-2*t);
        }

        internal ShoreProfile At(int i)
        {
            int bits=profiles[i];
            return new ShoreProfile(((bits>>10)&31)/31f,((bits>>5)&31)/31f,(bits&31)/31f,bits>>15);
        }

        public ShoreProfile Sample(double x,double z)
        {
            double a=Math.Clamp(x*inverse-.5,0,N-1),b=Math.Clamp(z*inverse-.5,0,N-1);
            int col=Math.Min((int)a,N-2),row=Math.Min((int)b,N-2),i=row*N+col;
            float u=(float)(a-col),v=(float)(b-row);
            float weight=0,rock=0,shelter=0,marsh=0;
            void Add(int j,float w)
            {
                if(profiles[j]==0)return;
                var p=At(j);
                weight+=w;rock+=p.Rock*w;shelter+=p.Shelter*w;marsh+=p.Marsh*w;
            }
            Add(i,(1-u)*(1-v));Add(i+1,u*(1-v));Add(i+N,(1-u)*v);Add(i+N+1,u*v);
            return weight>0?new ShoreProfile(rock/weight,shelter/weight,marsh/weight,weight):default;
        }
    }
}
