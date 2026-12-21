using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation
{
    // Small channels can be far narrower than an atlas texel. Keep their
    // geometry in metres and index the same segments for the CPU and GPU.
    public sealed class HeadwaterNetwork
    {
        const int N=WorldAtlas.Size;
        internal const int BendSteps=6;
        public readonly float CellSize;
        internal readonly int[] Offsets=new int[N*N+1],Indices;
        internal readonly Segment[] Segments;
        public readonly int[] Sources;
        public readonly int Forks,Springs;
        readonly bool valleys;
        public readonly int MainSegments;
        internal readonly RiverTerrain Terrain;
        public int Count=>Segments.Length;
        public int ReferenceCount=>Indices.Length;
        public Segment this[int index]=>Segments[index];

        public readonly struct Segment
        {
            public readonly float X0,Z0,X1,Z1,R0,R1,H0,H1;
            internal Segment(Point a,Point b)
            {
                X0=a.X;Z0=a.Z;R0=a.R;H0=a.H;
                X1=b.X;Z1=b.Z;R1=b.R;H1=b.H;
            }
        }

        internal readonly struct Point
        {
            public readonly float X,Z,R,H;
            public Point(float x,float z,float radius,float head){X=x;Z=z;R=radius;H=head;}
        }

        internal readonly struct Hit
        {
            public readonly float Margin,Radius,Head,Axis;
            public readonly int Index;
            public Hit(float margin,float radius,float head,float axis,int index)
            {Margin=margin;Radius=radius;Head=head;Axis=axis;Index=index;}
        }

        int Bin(float v)=>Math.Clamp((int)(v/CellSize),0,N-1);

        internal bool Sample(double x,double z,out Hit result)=>Sample(x,z,out result,out _);
        internal bool Sample(double x,double z,out Hit result,out float mainMargin)
        {
            float px=(float)x,pz=(float)z;
            int cell=Bin(px)+N*Bin(pz);
            result=default;
            float best=-170;
            mainMargin=-170;
            for(int k=Offsets[cell];k<Offsets[cell+1];k++)
            {
                ref readonly Segment s=ref Segments[Indices[k]];
                float dx=s.X1-s.X0,dz=s.Z1-s.Z0,ax=px-s.X0,az=pz-s.Z0;
                float t=Math.Clamp((dx*ax+dz*az)/Math.Max(.0001f,dx*dx+dz*dz),0,1);
                ax-=dx*t;az-=dz*t;
                float r=s.R0+(s.R1-s.R0)*t;
                float axis=MathF.Sqrt(ax*ax+az*az),margin=r-axis;
                if(Indices[k]<MainSegments)mainMargin=Math.Max(mainMargin,margin);
                // The union owns the wet mask. At a fork interpolate the
                // head on the nearest wet branch, even if it is narrower.
                if(valleys&&best>=0&&margin>=0)
                {
                    if(axis>=result.Axis)
                    {
                        if(margin>best)
                            result=new Hit(best=margin,result.Radius,result.Head,result.Axis,result.Index);
                        continue;
                    }
                }
                else if(margin<=best)continue;
                best=Math.Max(best,margin);
                result=new Hit(best,r,valleys&&t==1?s.H1:s.H0+(s.H1-s.H0)*t,axis,Indices[k]);
            }
            return best>-170;
        }

        internal HeadwaterNetwork(WorldAtlas atlas,int[] links,int[] flow,WorldAtlas.Noise noise,
            List<int> sources,Func<int,RiverCurves.Knot> mainKnot,Func<int,int> previous,RiverValleys rivers,byte[] shore)
        {
            CellSize=(float)atlas.CellSize;
            valleys=rivers!=null;
            Sources=sources.ToArray();
            var segments=new List<Segment>();
            if(valleys)
            {
                // A thin main channel can disappear during shoreline
                // filtering. Trace its exact physical bends into the same
                // fine mask as the creeks, with no second spline at joins.
                Point Fine(RiverValleys.Station p)=>new(p.X,p.Z,p.Radius*.88f,p.Level);
                for(int i=0;i<rivers.Count;i++)
                {
                    var r=rivers[i];
                    if(Math.Min(r.A.Radius,r.B.Radius)<CellSize*.32f)
                        segments.Add(new Segment(Fine(r.A),Fine(r.B)));
                }
                MainSegments=segments.Count;
            }
            var pending=new Stack<(int cell,Point here,Point below,int bend)>();
            var feeders=new int[8];
            int[] offsets={-N,1,N,-1,1-N,N+1,N-1,-N-1};
            int Next(int i)=>-links[i]-2;

            // Follow only true upstream links in this watershed. Catchment
            // size decreases upstream, so secondary forks terminate naturally.
            int Incoming(int i,int minimum,int[] store=null)
            {
                int count=0,top=-1;
                foreach(int delta in offsets)
                {
                    int j=i+delta;
                    if((uint)j>=N*N||Math.Abs(j%N-i%N)>1||Next(j)!=i||
                        flow[j]<minimum||atlas.Water[j]!=0)continue;
                    if(atlas.GradedRivers)
                    {
                        // A rejected major reach must stay dry. Require more
                        // contributing area on steep, exposed mountain faces.
                        if(flow[j]>=atlas.RiverThreshold)continue;
                        float height=atlas.Surface[j];
                        float alpine=Math.Clamp((height-650)/3600,0,1);
                        float slope=Math.Clamp((height-atlas.Surface[i])/(CellSize*.10f),0,1);
                        double variation=noise.At((j%N)/8.0,(j/N)/8.0,27);
                        if(flow[j]<minimum*(1+alpine*3+slope*2)*(1+.42*variation))continue;
                    }
                    if(top<0||flow[j]>flow[top])top=j;
                    if(store!=null)store[count++]=j;
                }
                return store==null?top:count;
            }

            // Invert the shoreline displacement at the join. Coordinates are
            // in texel-centred space here, exactly as in WorldShorelines.
            Point Anchor(float x,float z,float radius,float head)
            {
                var anchor=WorldShorelines.Anchor(noise,CellSize,x,z);
                return new Point(anchor.x,anchor.z,radius,head);
            }
            Point Main(int i)
            {
                var k=mainKnot(i);
                return Anchor(k.X,k.Z,k.R*CellSize*.88f,atlas.Surface[i]);
            }

            foreach(int root in Sources)
            {
                int minimum=Math.Max(7,flow[root]/(atlas.Surface[root]>650?140:85));
                if(atlas.GradedRivers)minimum=Math.Max(9,flow[root]/85);
                Point start=Main(root),below=start;
                // Bridge the taper where the rasterized river becomes too
                // narrow to survive filtering. The last link is fully submerged.
                int cursor=root;
                int primary=Incoming(root,minimum);
                Point last=primary<0?start:Knot(primary,Incoming(primary,minimum)),join=start;
                if(valleys&&Next(root)>=0&&atlas.Water[Next(root)]==3)below=Main(Next(root));
                for(int k=0;!valleys&&k<6;k++)
                {
                    int j=Next(cursor);
                    if(j<0)
                    {
                        int x=cursor%N,z=cursor/N;
                        var outlet=new Point(x==0?0:x==N-1?N*CellSize:join.X,
                            z==0?0:z==N-1?N*CellSize:join.Z,join.R,join.H);
                        Bend(join,outlet,last,outlet,segments,null);
                        break;
                    }
                    if(atlas.Water[j]!=3||previous(j)!=cursor||atlas.ValleyTrunk?[j]==true)
                    {
                        // Short headwaters may flow directly into a lake or
                        // an established channel before the raster gets wide.
                        Point target=atlas.Water[j]==3&&atlas.ValleyTrunk?[j]!=true?
                            Main(j):Anchor(j%N+.5f,j/N+.5f,join.R,
                                atlas.Drainage!=null&&atlas.Water[j]==1?WaterFlow.SeaLevel:atlas.Surface[j]);
                        var mouth=new Point(target.X,target.Z,join.R,Math.Min(join.H,target.H));
                        if(k==0)below=mouth;
                        Bend(join,mouth,last,mouth,segments,null);
                        break;
                    }
                    Point end=Main(j);
                    if(k==0)below=end;
                    int next=Next(j);
                    Point ahead=next>=0&&atlas.Water[next]==3&&atlas.ValleyTrunk?[next]!=true?Main(next):end;
                    Bend(join,end,last,ahead,segments,null);
                    last=join;
                    cursor=j;
                    join=end;
                }
                pending.Push((root,start,below,-1));
                while(pending.Count>0)
                {
                    var (cell,here,down,bend)=pending.Pop();
                    int count=Incoming(cell,minimum,feeders);
                    int accepted=0;
                    if(!atlas.GradedRivers&&count>1)Forks++;
                    for(int n=0;n<count;n++)
                    {
                        int j=feeders[n],up=Incoming(j,minimum);
                        Point source=Knot(j,up);
                        if(atlas.CorrectedRivers&&up<0&&source.X==here.X&&source.Z==here.Z)continue;
                        Point ahead=up<0?source:Knot(up,Incoming(up,minimum));
                        // Guarantee a single shared, non-rising level through
                        // every confluence, even on a filled depression.
                        // PCW17 solves the complete network after laying out
                        // its curves. Keep only its fixed receiving level here.
                        float head=atlas.CorrectedRivers?here.H:Math.Max(here.H,GeneratedWorld.StreamGrade(atlas,source.X,source.Z));
                        source=new Point(source.X,source.Z,Math.Min(here.R,source.R),head);
                        // At forks a long downstream tangent can pull a short
                        // spring through another arm before their shared end.
                        int first=segments.Count;
                        Bend(source,here,ahead,atlas.CorrectedRivers&&count>1?here:down,segments,atlas.CorrectedRivers?null:atlas);
                        if(atlas.GradedRivers)
                        {
                            if(!RiverTerrain.Fit(atlas,segments,first,here.H))
                            {
                                segments.RemoveRange(first,BendSteps);
                                continue;
                            }
                            source=new Point(source.X,source.Z,source.R,segments[first].H0);
                            accepted++;
                        }
                        if(up<0)Springs++;
                        else pending.Push((j,source,here,first));
                    }
                    if(atlas.GradedRivers)
                    {
                        if(accepted>1)Forks++;
                        if(accepted==0&&bend>=0)
                        {
                            // No viable continuation. Taper this new spring
                            // without moving its downstream junction.
                            float r=segments[bend+BendSteps-1].R1;
                            for(int k=0;k<BendSteps;k++)
                            {
                                var s=segments[bend+k];
                                segments[bend+k]=new Segment(new Point(s.X0,s.Z0,r*(k/(float)BendSteps),s.H0),
                                    new Point(s.X1,s.Z1,r*((k+1)/(float)BendSteps),s.H1));
                            }
                            Springs++;
                        }
                    }
                }

                Point Knot(int i,int up)
                {
                    int j=Next(i),k=Next(j);
                    if(k<0)k=j;
                    int p=up<0?i:up,q=up<0?-1:Incoming(up,minimum);
                    if(q<0)q=p;
                    float x=(6*(i%N)+4*(j%N+p%N)+k%N+q%N)/16f+.5f;
                    float z=(6*(i/N)+4*(j/N+p/N)+k/N+q/N)/16f+.5f;
                    // Smoothing a tight corner can move a spring across a
                    // divide into a lower lake. Follow the bank gradient to
                    // leave room for the creek before displacing both shores.
                    if(valleys)
                    {
                        foreach(int delta in offsets)
                        {
                            int adjacent=i+delta;
                            if((uint)adjacent>=N*N||Math.Abs(adjacent%N-i%N)>1||
                                atlas.Water[adjacent] is not (1 or 2))continue;
                            float Bank(float u,float v)=>WorldShorelines.Sample(shore,u*4-.5,v*4-.5);
                            for(int n=0;n<4&&Bank(x,z)>107;n++)
                            {
                                float dx=Bank(x-.2f,z)-Bank(x+.2f,z),dz=Bank(x,z-.2f)-Bank(x,z+.2f);
                                float step=.18f/Math.Max(1,MathF.Sqrt(dx*dx+dz*dz));
                                x+=dx*step;z+=dz*step;
                            }
                            break;
                        }
                    }
                    float share=(float)flow[i]/flow[root];
                    float r=up<0?0:start.R*(.74f*MathF.Sqrt(share)+.26f*share);
                    return Anchor(x,z,r,0);
                }
            }

            Segments=segments.ToArray();
            if(atlas.CorrectedRivers)Terrain=new RiverTerrain(atlas,this);
            // Prefix sum builds compact per-cell lists. Include a halo for
            // both the sloping banks and the shader's pixel footprint.
            Index(false);
            for(int k=1;k<Offsets.Length;k++)Offsets[k]+=Offsets[k-1];
            Indices=new int[Offsets[N*N]];
            Index(true);
            void Index(bool fill)
            {
                for(int k=0;k<Segments.Length;k++)
                {
                    ref readonly Segment s=ref Segments[k];
                    float pad=170+Math.Max(s.R0,s.R1);
                    int x0=Bin(Math.Min(s.X0,s.X1)-pad),x1=Bin(Math.Max(s.X0,s.X1)+pad);
                    int z0=Bin(Math.Min(s.Z0,s.Z1)-pad),z1=Bin(Math.Max(s.Z0,s.Z1)+pad);
                    for(int z=z0;z<=z1;z++)
                    for(int x=x0;x<=x1;x++)
                    {
                        int i=z*N+x;
                        if(fill)Indices[--Offsets[i]]=k;
                        else Offsets[i]++;
                    }
                }
            }
        }

        static void Bend(Point a,Point b,Point before,Point after,List<Segment> segments,WorldAtlas terrain)
        {
            // Centreline tangents follow the primary inflow. Interpolate
            // head and width monotonically even on a tight switchback.
            Point previous=a;
            for(int n=1;n<=BendSteps;n++)
            {
                float t=n/(float)BendSteps,u=1-t,h=.5f*t*u,v=t*t*(3-2*t);
                Point p=n==BendSteps?b:new Point(
                    a.X+(b.X-a.X)*v+h*(u*(b.X-before.X)-t*(after.X-a.X)),
                    a.Z+(b.Z-a.Z)*v+h*(u*(b.Z-before.Z)-t*(after.Z-a.Z)),
                    a.R+(b.R-a.R)*t,a.H+(b.H-a.H)*t);
                // On steep terrain the displaced centre can be hundreds of
                // metres above or below the original drainage cell. Follow
                // the actual slope between the two fixed junction levels.
                if(n<BendSteps&&terrain!=null&&a.H>320)
                {
                    float grade=GeneratedWorld.StreamGrade(terrain,p.X,p.Z);
                    p=new Point(p.X,p.Z,p.R,Math.Clamp(grade,b.H,previous.H));
                }
                segments.Add(new Segment(previous,p));
                previous=p;
            }
        }
    }
}
