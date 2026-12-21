using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation
{
    // The flood's links give us the actual channel, even when two streams
    // run beside each other. Never infer connections from wet neighbours.
    internal sealed class RiverCurves
    {
        const int Size=WorldAtlas.Size, Scale=4, Width=Size*Scale;
        const byte River=3, Lake=2;

        internal readonly struct Knot
        {
            public readonly float X,Z,R;
            public Knot(float x,float z,float r) { X=x; Z=z; R=r; }
        }

        // Horizontal metres, measured along the displaced centreline. Leave
        // a small margin for float precision at high mountain elevations.
        internal const float GradeLimit=.12f;
        readonly WorldAtlas atlas;
        readonly int[] links,flow;
        readonly byte[] water,primary;
        readonly List<int> streams=new();
        internal readonly WorldAtlas.Noise Noise;

        internal RiverCurves(WorldAtlas atlas,int[] links,int[] flow,uint key)
        {
            this.atlas=atlas;
            this.links=links;
            this.flow=flow;
            water=atlas.Water;
            primary=new byte[water.Length];
            Noise=new WorldAtlas.Noise(key^0x735f97u);
            Collect();
            if(atlas.GradedRivers)SelectChannels();
        }

        bool Stream(int i)=>i>=0&&water[i]==River&&atlas.ValleyTrunk?[i]!=true;
        int Next(int i)=>-links[i]-2;
        int Prev(int i)
        {
            int code=primary[i]-1;
            return code<0?-1:i+(code/3-1)*Size+code%3-1;
        }

        void Collect()
        {
            // Encode the strongest incoming link in one byte per cell.
            // At a fork the shared knot follows the larger river, and all
            // tributaries join that same point. Break ties in atlas order.
            for(int i=0;i<water.Length;i++)
            {
                if(water[i]!=River&&water[i]!=Lake)continue;
                if(Stream(i))streams.Add(i);
                int j=Next(i);
                if(!Stream(j))continue;
                int p=Prev(j);
                if(p<0||flow[i]>flow[p])
                    primary[j]=(byte)(1+(i/Size-j/Size+1)*3+i%Size-j%Size+1);
            }
        }

        // Uphill from an impossible drop, leave the runoff in the drainage
        // graph, but no permanent channel. Do this before foothills, soils,
        // the shoreline mask and valley geometry are derived from the atlas.
        void SelectChannels()
        {
            var downstream=streams.ToArray();
            Array.Sort(downstream,(a,b)=>flow[b].CompareTo(flow[a]));
            var rejected=new HashSet<int>();
            var levels=new Dictionary<int,float>();
            var outlets=new HashSet<int>();
            for(int i=0;i<water.Length;i++)
                if(water[i]==Lake&&Stream(Next(i)))outlets.Add(Next(i));
            while(true)
            {
                levels.Clear();
                foreach(int i in downstream)
                {
                    if(!Stream(i))continue;
                    int q=Next(i);
                    if(q<0)continue;
                    if(rejected.Contains(q)){rejected.Add(i);continue;}
                    float start=atlas.Surface[i];
                    float end=water[q]==1?WaterFlow.SeaLevel:
                        levels.TryGetValue(q,out float h)?h:atlas.Surface[q];
                    if(start==end)continue;
                    float level=Math.Min(start,end+AllowedDrop(i,q));
                    if(start==level)continue;
                    // Distribute a short rapid over the approach. Keep lake
                    // planes fixed and never chase the river up a cliff.
                    if(outlets.Contains(i)||start-level>atlas.CellSize*.375)rejected.Add(i);
                    else levels[i]=level;
                }
                if(rejected.Count==0)break;
                foreach(int i in rejected)
                {
                    water[i]=0;
                    atlas.Ground[i]=atlas.Surface[i];
                }
                // A new source can change the primary incoming bend. Check
                // its new shape too. Every pass removes at least one cell.
                rejected.Clear();
                streams.Clear();
                Array.Clear(primary,0,primary.Length);
                Collect();
            }
            foreach(var pair in levels)
            {
                int i=pair.Key;
                atlas.Ground[i]-=atlas.Surface[i]-pair.Value;
                atlas.Surface[i]=pair.Value;
            }
            atlas.ShapeRiverBanks(streams);
        }

        float AllowedDrop(int i,int q)
        {
            int p=Prev(i),next=Stream(q)?Next(q):-1;
            Knot b=Smooth(i),c=Stream(q)?Smooth(q):Centre(q,b.R);
            Knot a=p<0?Reflect(b,c):Stream(p)?Smooth(p):Centre(p,b.R);
            Knot d=next<0?Reflect(c,b):Stream(next)?Smooth(next):Centre(next,c.R);
            (float x,float z) Anchor(Knot k)=>WorldShorelines.Anchor(Noise,(float)atlas.CellSize,k.X,k.Z);
            // RiverValleys interpolates one third of the drop on each of
            // these three chords, even on tight bends of unequal length.
            var last=Anchor(b);
            float shortest=float.MaxValue;
            for(int n=1;n<=3;n++)
            {
                var point=Anchor(n==3?c:Interpolate(a,b,c,d,n/3f));
                float dx=point.x-last.x,dz=point.z-last.z;
                shortest=Math.Min(shortest,dx*dx+dz*dz);
                last=point;
            }
            return 3*(GradeLimit-.001f)*MathF.Sqrt(shortest);
        }

        // Widen gradually after the last headwater forks. Lake outlets,
        // the valley trunk and established main channels keep their widths.
        float Radius(int i)
        {
            float radius=.38f+.14f*flow[i]/(flow[i]+18000f);
            if(!atlas.Alpine)return radius;
            // Carry a lake's smaller discharge as a creek. Only widen it
            // gradually once it collects the flow of a full river.
            if(atlas.GradedRivers&&flow[i]<atlas.RiverThreshold)
                return .04f+.07f*MathF.Sqrt((float)flow[i]/atlas.RiverThreshold);
            for(int n=0;n<12;n++)
            {
                i=Prev(i);
                if(i<0||atlas.GradedRivers&&flow[i]<atlas.RiverThreshold)
                {
                    float t=n/12f;
                    return .11f+(radius-.11f)*t*t*(3-2*t);
                }
                if(!Stream(i))break;
            }
            return radius;
        }
        Knot Centre(int i,float r)=>new Knot(i%Size+.5f,i/Size+.5f,r);

        // Smooth along the channel, never across the map. A symmetric
        // binomial filter removes stair steps and short doglegs.
        // Limit drift so tight bends stay near their original valleys.
        static readonly int[] weights={11440,8008,4368,1820,560,120,16,1};
        Knot Smooth(int i)
        {
            int p=Prev(i),q=Next(i);
            float r=Radius(i);
            if(p<0||q<0)return Centre(i,r);
            int x=i%Size,z=i/Size,dx=0,dz=0;
            for(int k=0;k<weights.Length;k++)
            {
                dx+=weights[k]*(p%Size+q%Size-2*x);
                dz+=weights[k]*(p/Size+q/Size-2*z);
                if(Stream(p)&&Prev(p)>=0)p=Prev(p);
                if(Stream(q)&&Next(q)>=0)q=Next(q);
            }
            float scale=1f/65536f;
            float square=(float)dx*dx+(float)dz*dz;
            if(square>98304f*98304f)scale=1.5f/MathF.Sqrt(square);
            return new Knot(x+.5f+dx*scale,z+.5f+dz*scale,r);
        }

        internal HeadwaterNetwork Draw(byte[] distance,out RiverValleys valleys)
        {
            valleys=null;
            var noise=Noise;

            foreach(int i in streams)
            {
                int p=Prev(i),q=Next(i);
                Knot b=Smooth(i);
                // The artificially widened valley trunk and lakes are
                // area masks. Extend each outflow into the water itself.
                if(p>=0&&!Stream(p))Stroke(distance,Centre(p,b.R),b);
                if(q<0)
                {
                    // An outlet on the boundary must meet the map edge.
                    int x=i%Size,z=i/Size;
                    Stroke(distance,b,new Knot(b.X+(x==0?-1:x==Size-1?1:0),
                        b.Z+(z==0?-1:z==Size-1?1:0),b.R));
                    continue;
                }
                Knot c=Stream(q)?Smooth(q):Centre(q,b.R);
                int next=Stream(q)?Next(q):-1;
                Knot a=p<0?Reflect(b,c):Stream(p)?Smooth(p):Centre(p,b.R);
                Knot d=next<0?Reflect(c,b):Stream(next)?Smooth(next):Centre(next,c.R);
                Curve(distance,a,b,c,d);
            }
            if(!atlas.Alpine)return null;
            if(atlas.Drainage!=null)valleys=new RiverValleys(atlas,streams,Smooth,Prev,noise);
            var sources=new List<int>();
            foreach(int i in streams)if(Prev(i)<0)sources.Add(i);
            return new HeadwaterNetwork(atlas,links,flow,noise,sources,Smooth,Prev,valleys,distance);
        }

        static Knot Reflect(Knot a,Knot b)=>new Knot(2*a.X-b.X,2*a.Z-b.Z,a.R);

        // Catmull-Rom between filtered knots B and C. At four texels per
        // cell, three segments keep chord error below the sampling footprint.
        static void Curve(byte[] field,Knot a,Knot b,Knot c,Knot d)
        {
            Knot prev=b;
            for(int k=1;k<3;k++)
            {
                var point=Interpolate(a,b,c,d,k/3f);
                Stroke(field,prev,point);
                prev=point;
            }
            Stroke(field,prev,c);
        }

        internal static Knot Interpolate(Knot a,Knot b,Knot c,Knot d,float t)
        {
            float u=1-t,s=t*t*(3-2*t),h=.5f*t*u;
            return new Knot(
                b.X+(c.X-b.X)*s+h*(u*(c.X-a.X)-t*(d.X-b.X)),
                b.Z+(c.Z-b.Z)*s+h*(u*(c.Z-a.Z)-t*(d.Z-b.Z)),
                b.R+(c.R-b.R)*t);
        }

        // Rasterize a tapered capsule at texel centres. Union by maximum
        // keeps a constant width on diagonals and at overlapping segment caps.
        static void Stroke(byte[] field,Knot a,Knot b)
        {
            float ax=a.X*Scale-.5f,az=a.Z*Scale-.5f,bx=b.X*Scale-.5f,bz=b.Z*Scale-.5f;
            float dx=bx-ax,dz=bz-az,square=dx*dx+dz*dz,inv=square>0?1/square:0;
            float radius=a.R*Scale,dr=(b.R-a.R)*Scale,pad=(Math.Max(a.R,b.R)+1)*Scale;
            int x0=Math.Max(0,(int)(Math.Min(ax,bx)-pad)),x1=Math.Min(Width-1,(int)(Math.Max(ax,bx)+pad));
            int z0=Math.Max(0,(int)(Math.Min(az,bz)-pad)),z1=Math.Min(Width-1,(int)(Math.Max(az,bz)+pad));
            for(int z=z0;z<=z1;z++)
            for(int x=x0,index=z*Width+x0;x<=x1;x++,index++)
            {
                float px=x-ax,pz=z-az;
                float t=(px*dx+pz*dz)*inv;
                t=t<0?0:t>1?1:t;
                px-=t*dx;
                pz-=t*dz;
                float r=radius+t*dr,dist2=px*px+pz*pz;
                float limit=r+(128-field[index])*(Scale/128f);
                if(limit<=0||dist2>=limit*limit)continue;
                int value=(int)(128.5f+(r-MathF.Sqrt(dist2))*(128f/Scale));
                if(value>field[index])field[index]=(byte)Math.Min(255,value);
            }
        }
    }
}
