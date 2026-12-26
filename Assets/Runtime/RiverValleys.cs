using System;
using System.Collections.Generic;
using Knot=ProjectCounty.Foundation.RiverCurves.Knot;

namespace ProjectCounty.Foundation
{
    // PCW16. Work in metres along the same curves used to rasterize the
    // shoreline. A valley belongs to the accepted atlas, never to a tile.
    public sealed class RiverValleys
    {
        const int N=WorldAtlas.Size,Bins=N/2;
        readonly float cell;
        readonly int[] offsets=new int[Bins*Bins+1],indices;
        readonly Reach[] reaches;
        public int Count=>reaches.Length;
        public Reach this[int index]=>reaches[index];

        public readonly struct Station
        {
            public readonly float X,Z,Level,Radius,Width,Gorge,Bend,Depth;
            internal Station(float x,float z,float level,float radius,float width,float gorge,float bend,float depth)
            {
                X=x;Z=z;Level=level;Radius=radius;Width=width;Gorge=gorge;Bend=bend;Depth=depth;
            }
        }

        public readonly struct Reach
        {
            public readonly Station A,B;
            public readonly int From,To;
            internal Reach(Station a,Station b,int from,int to){A=a;B=b;From=from;To=to;}
        }

        static float Mix(float a,float b,float t)=>t==1?b:a+(b-a)*t;
        static float Ease(float t)
        {
            t=Math.Clamp(t,0,1);
            return t*t*(3-2*t);
        }

        // Width is the distance from the bank to undisturbed ground.
        // Larger catchments spread out, increasing gradient confines the floor.
        public static float FloorWidth(int area,float grade)
        {
            float plain=148+Math.Min(1010,4.6f*MathF.Sqrt(area));
            return plain*(1-.84f*Confinement(grade));
        }
        static float Confinement(float grade)=>Ease(grade/.052f);

        public readonly struct Section
        {
            public readonly float Head,Radius,Depth,Width,Distance,Gorge,Inside,Axis,Weight;
            internal Section(float head,float radius,float depth,float width,float distance,float gorge,float inside,float axis,float weight=1)
            {
                Head=head;Radius=radius;Depth=depth;Width=width;Distance=distance;Gorge=gorge;Inside=inside;Axis=axis;
                Weight=weight;
            }
            public static Section Creek(float head,float radius,float margin,float slope)
            {
                float gorge=Confinement(slope);
                float width=Math.Min(166,42+radius*3)*(1-.43f*gorge);
                return new Section(head,radius,Math.Clamp(.26f+.024f*radius,.26f,4),width,-margin,gorge,0,radius-margin);
            }

            // Keep a low point bar inside the curve, a short scarp outside
            // and a higher, gently pitched bench above the active floodplain.
            // Both ends of the profile have a smooth join. The signed shore
            // still owns the exact zero crossing, even on a very small creek.
            public float Bank(float natural)
            {
                if(Width<=0||Distance>=Width)return natural;
                float d=Math.Max(0,Distance),t=d/Width;
                float scale=Math.Clamp(.24f+Radius/135,.24f,1);
                float bar=Math.Max(Inside,0),cut=Math.Max(-Inside,0);
                float toe=Mix(1.65f,3.4f,Gorge)+cut*3.5f-bar*1.1f;
                float ramp=Mix(39,19,Gorge)*(1+.96f*bar-.65f*cut)*scale;
                float rise=toe*scale*Ease(d/ramp);
                float terrace=Ease((t-.33f-.10f*bar)/.13f)*scale*(3.75f+Gorge*4);
                float floor=Head+.035f+rise+d*(.003f+.065f*Gorge)+terrace;
                float join=Ease((t-.52f)/.48f);
                // Only a narrow strip of the ravine can replace its parent
                // slope. Let the far wall and the divide retain their relief.
                join=Mix(join,Ease(t),Gorge);
                return Mix(natural,floor,(1-join)*Weight);
            }
        }

        int Bin(float x)=>Math.Clamp((int)(x/(2*cell)),0,Bins-1);

        // Share the existing bank index with regional rendering. A bend
        // spanning multiple bins must appear only once in the output.
        internal void CollectReaches(double west,double south,double east,double north,HashSet<int> result)
        {
            int left=Bin((float)west),right=Bin((float)east);
            int bottom=Bin((float)south),top=Bin((float)north);
            for(int z=bottom;z<=top;z++)
            for(int x=left;x<=right;x++)
            {
                int bin=z*Bins+x;
                for(int j=offsets[bin];j<offsets[bin+1];j++)result.Add(indices[j]);
            }
        }

        internal RiverValleys(WorldAtlas atlas,List<int> channels,Func<int,Knot> knot,
            Func<int,int> previous,WorldAtlas.Noise noise)
        {
            var drainage=atlas.Drainage;
            cell=(float)atlas.CellSize;
            var list=new List<Reach>(channels.Count*3);
            int Next(int i)=>drainage.Downstream(i);
            bool Stream(int i)=>i>=0&&atlas.Water[i]==3&&atlas.ValleyTrunk?[i]!=true;
            Knot Centre(int i,float r)=>new(i%N+.5f,i/N+.5f,r);
            float Level(int i)=>atlas.Water[i]==1?WaterFlow.SeaLevel:atlas.Surface[i];
            Station At(Knot k,float head,float width,float gorge,float bend,float depth)
            {
                var p=WorldShorelines.Anchor(noise,cell,k.X,k.Z);
                return new Station(p.x,p.z,head,k.R*cell,width,gorge,bend,depth);
            }
            Station Node(int i,Knot k)
            {
                int p=previous(i),q=Next(i);
                float grade=0,turn=0;
                if(p>=0&&q>=0)
                {
                    var a=Stream(p)?knot(p):Centre(p,k.R);
                    var b=Stream(q)?knot(q):Centre(q,k.R);
                    turn=Turn(a,k,b);
                    grade=Math.Max(0,Level(p)-Level(q))/(2*cell);
                }
                else if(q>=0)grade=Math.Max(0,Level(i)-Level(q))/cell;
                int area=drainage.Catchment(i);
                float depth=Math.Clamp(1.3f+MathF.Sqrt(area)*.018f,1.3f,12);
                // The erosion slider changes the valley floor, independent
                // of the river radius, grade and receiving water level.
                float width=FloorWidth(area,grade)*(1+.4f*atlas.Erosion);
                return At(k,Level(i),width,Confinement(grade),turn,depth);
            }
            Station Mouth(int i,Station channel)
            {
                return At(Centre(i,channel.Radius/cell),Level(i),channel.Width,channel.Gorge,0,channel.Depth);
            }
            foreach(int i in channels)
            {
                int p=previous(i),q=Next(i);
                var b=knot(i);
                Station start=Node(i,b);
                if(p>=0&&!Stream(p))list.Add(new Reach(Mouth(p,start),start,p,i));
                if(q<0)
                {
                    float x=i%N==0?0:i%N==N-1?N*cell:start.X;
                    float z=i/N==0?0:i/N==N-1?N*cell:start.Z;
                    list.Add(new Reach(start,new Station(x,z,start.Level,start.Radius,start.Width,
                        start.Gorge,0,start.Depth),i,-1));
                    continue;
                }
                var c=Stream(q)?knot(q):Centre(q,b.R);
                int next=Stream(q)?Next(q):-1;
                var a=p<0?Reflect(b,c):Stream(p)?knot(p):Centre(p,b.R);
                var d=next<0?Reflect(c,b):Stream(next)?knot(next):Centre(next,c.R);
                Station end=Stream(q)?Node(q,c):Mouth(q,start),last=start;
                for(int j=1;j<=3;j++)
                {
                    float t=j/3f;
                    var s=j==3?end:At(RiverCurves.Interpolate(a,b,c,d,t),Mix(start.Level,end.Level,t),
                        Mix(start.Width,end.Width,t),Mix(start.Gorge,end.Gorge,t),Mix(start.Bend,end.Bend,t),
                        Mix(start.Depth,end.Depth,t));
                    list.Add(new Reach(last,s,i,q));last=s;
                }
            }
            if(atlas.ValleyTrunk!=null)AddTrunk(atlas,noise,list);
            reaches=list.ToArray();
            Index(false);
            for(int i=1;i<offsets.Length;i++)offsets[i]+=offsets[i-1];
            indices=new int[offsets[^1]];
            Index(true);

            void Index(bool fill)
            {
                for(int j=0;j<reaches.Length;j++)
                {
                    ref readonly var r=ref reaches[j];
                    float pad=Math.Max(r.A.Radius+r.A.Width,r.B.Radius+r.B.Width)+cell*.45f;
                    int left=Bin(Math.Min(r.A.X,r.B.X)-pad),right=Bin(Math.Max(r.A.X,r.B.X)+pad);
                    int bottom=Bin(Math.Min(r.A.Z,r.B.Z)-pad),top=Bin(Math.Max(r.A.Z,r.B.Z)+pad);
                    for(int z=bottom;z<=top;z++)
                    for(int x=left;x<=right;x++)
                    {
                        int i=z*Bins+x;
                        if(fill)indices[--offsets[i]]=j;else offsets[i]++;
                    }
                }
            }
        }
        static Knot Reflect(Knot a,Knot b)=>new(2*a.X-b.X,2*a.Z-b.Z,a.R);
        static float Turn(Knot a,Knot b,Knot c)
        {
            float dx=b.X-a.X,dz=b.Z-a.Z,ex=c.X-b.X,ez=c.Z-b.Z;
            float product=MathF.Sqrt((dx*dx+dz*dz)*(ex*ex+ez*ez));
            return Math.Clamp(5*(dx*ez-dz*ex)/Math.Max(.0001f,product),-1,1);
        }
        // The wide River Valley trunk is an area mask, often several cells
        // across. Build one cross-section per row, not a river per wet pixel.
        void AddTrunk(WorldAtlas atlas,WorldAtlas.Noise noise,List<Reach> list)
        {
            var mask=atlas.ValleyTrunk;
            bool vertical=Array.IndexOf(mask,true,0,N)>=0;
            int Cell(int row,int col)=>vertical?row*N+col:col*N+row;
            var widths=new Knot[N];
            var ids=new int[N];
            for(int row=0;row<N;row++)
            {
                int first=0;
                while(first<N&&!mask[Cell(row,first)])first++;
                if(first==N)throw new InvalidOperationException("Missing river valley cross-section.");
                int last=first;
                while(last+1<N&&mask[Cell(row,last+1)])last++;
                ids[row]=Cell(row,(first+last)/2);
                float center=(first+last+1)*.5f,radius=(last-first+1)*.5f;
                widths[row]=vertical?new Knot(center,row+.5f,radius):new Knot(row+.5f,center,radius);
            }
            Knot Mean(int row)
            {
                float x=0,z=0,r=0;
                for(int k=-3;k<=3;k++)
                {
                    var s=widths[Math.Clamp(row+k,0,N-1)];
                    x+=s.X;z+=s.Z;r+=s.R;
                }
                return new Knot(x/7,z/7,r/7);
            }
            bool forward=atlas.Surface[ids[0]]>atlas.Surface[ids[N-1]];
            int prior=-1,upstream=0;
            Station lastStation=default;
            for(int k=0;k<N;k++)
            {
                int row=forward?k:N-1-k,side=forward?8:-8;
                var s=Mean(row);
                var pt=WorldShorelines.Anchor(noise,cell,s.X,s.Z);
                int id=ids[row];
                upstream=Math.Max(upstream,atlas.Drainage.Catchment(id));
                float areaWidth=FloorWidth(upstream,0);
                float bend=Turn(Mean(row-side),s,Mean(row+side));
                var current=new Station(pt.x,pt.z,atlas.Surface[id],s.R*cell,
                    Math.Max(areaWidth,cell*(1.5f+s.R))*(1+.4f*atlas.Erosion),0,bend,9);
                if(k>0)list.Add(new Reach(lastStation,current,prior,id));
                lastStation=current;prior=id;
            }
        }

        static float Project(in Reach r,float px,float pz,out float t,out float side)
        {
            float dx=r.B.X-r.A.X,dz=r.B.Z-r.A.Z;
            float ax=px-r.A.X,az=pz-r.A.Z;
            t=Math.Clamp((dx*ax+dz*az)/Math.Max(.001f,dx*dx+dz*dz),0,1);
            ax-=dx*t;az-=dz*t;
            side=dx*az-dz*ax;
            return ax*ax+az*az;
        }

        // Beyond an endpoint the extension of its tangent can cross dry
        // land. Fade the left/right bias there, instead of flipping signs.
        static float Inside(in Reach r,float t,float cross)
        {
            float dx=r.B.X-r.A.X,dz=r.B.Z-r.A.Z;
            float both=Ease(cross*cross/Math.Max(1,48*48*(dx*dx+dz*dz)));
            return Mix(r.A.Bend,r.B.Bend,t)*Math.Sign(cross)*both;
        }

        // Water follows the closest point on its own reach. Dry ground
        // between two bends shares the transition between their profiles.
        internal Section Sample(double x,double z,float margin)
        {
            float px=(float)x,pz=(float)z;
            int bin=Bin(px)+Bins*Bin(pz);
            int best=-1;
            float distance2=float.MaxValue,second=float.MaxValue,position=0,side=0;
            for(int j=offsets[bin];j<offsets[bin+1];j++)
            {
                float d=Project(reaches[indices[j]],px,pz,out float t,out float cross);
                if(d>=distance2){second=Math.Min(second,d);continue;}
                second=distance2;
                distance2=d;position=t;best=indices[j];
                side=cross;
            }
            if(best<0)return default;
            ref readonly var a=ref reaches[best].A;
            ref readonly var b=ref reaches[best].B;
            float radius=Mix(a.Radius,b.Radius,position);
            float width=Mix(a.Width,b.Width,position);
            float axis=MathF.Sqrt(distance2),away=axis-radius;
            if(away>width+cell*.45f||away>cell*.55f&&margin>=0)return default;
            float head=Mix(a.Level,b.Level,position);
            float gorge=Mix(a.Gorge,b.Gorge,position);
            float bend=margin<0?Inside(reaches[best],position,side):0;
            float span=.16f*cell,band=span*(2*axis+span);
            if(margin<0&&second<distance2+band)
            {
                // Compact support keeps a switch of nearest reach from
                // cutting a straight step across a peninsula. Only the dry
                // flank blends. The head at the waterline remains exact.
                float sum=1,levels=head;
                for(int j=offsets[bin];j<offsets[bin+1];j++)
                {
                    if(indices[j]==best)continue;
                    ref readonly var r=ref reaches[indices[j]];
                    float d=Project(r,px,pz,out float t,out float cross);
                    if(d>=distance2+band)continue;
                    float w=Ease(1-(d-distance2)/band);
                    sum+=w;
                    radius+=w*Mix(r.A.Radius,r.B.Radius,t);
                    width+=w*Mix(r.A.Width,r.B.Width,t);
                    gorge+=w*Mix(r.A.Gorge,r.B.Gorge,t);
                    bend+=w*Inside(r,t,cross);
                    levels+=w*Mix(r.A.Level,r.B.Level,t);
                }
                radius/=sum;width/=sum;gorge/=sum;bend/=sum;
                head=Mix(head,levels/sum,Ease(-margin*cell/span));
                away=axis-radius;
            }
            // Within the shore field use its exact zero. Beyond its one-cell
            // support, continue to the far terrace using the centreline.
            float distance=Mix(-margin*cell,away,Ease((-margin-.42f)/.55f));
            // A narrow ravine can end before the shoreline smoothing does.
            // Carry its head all the way through that transition. At a mouth,
            // fade the profile where the shore belongs to the receiving water.
            if(distance>=width&&margin<=-.5f)return default;
            float weight=1-Ease(((away-Math.Max(0,distance))/cell-.07f)/.36f);
            if(weight<=0)return default;
            return new Section(head,radius,Mix(a.Depth,b.Depth,position),width,distance,gorge,bend,axis,weight);
        }
    }
}
