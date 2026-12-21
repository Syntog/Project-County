using System;
using System.Collections.Generic;
using Segment=ProjectCounty.Foundation.HeadwaterNetwork.Segment;
using Point=ProjectCounty.Foundation.HeadwaterNetwork.Point;

namespace ProjectCounty.Foundation
{
    // PCW17. Fit the tributaries to the detailed ground once at generation.
    // The channel renderer, simulation and surveys all read the adjusted heads.
    internal sealed class RiverTerrain
    {
        const int N=WorldAtlas.Size;
        const int Steps=HeadwaterNetwork.BendSteps;
        readonly HeadwaterNetwork streams;
        readonly byte[] support=new byte[N*N];

        internal RiverTerrain(WorldAtlas atlas,HeadwaterNetwork streams)
        {
            this.streams=streams;
            var segments=streams.Segments;
            int start=streams.MainSegments;
            if(!atlas.GradedRivers)FitLegacy(atlas,segments,start);

            // A filled depression cannot discharge below its outlet. Where
            // negative relief would undercut that level, damp it across the
            // surrounding basin instead of piling up a thin strip of ground.
            for(int i=0;i<support.Length;i++)
                if(atlas.Water[i]==3||atlas.Water[i]==2)Protect(i%N,i/N,atlas.Surface[i]);
            for(int j=start;j<segments.Length;j+=Steps)
            {
                ref readonly var s=ref segments[j];
                Protect(s.X0/streams.CellSize-.5f,s.Z0/streams.CellSize-.5f,s.H0);
            }
            void Protect(float x,float z,float level)
            {
                int left=Math.Max(0,(int)x-1),right=Math.Min(N-1,(int)x+2);
                int bottom=Math.Max(0,(int)z-1),top=Math.Min(N-1,(int)z+2);
                for(int b=bottom;b<=top;b++)
                for(int a=left;a<=right;a++)
                {
                    float d=(a-x)*(a-x)+(b-z)*(b-z);
                    if(d>=4)continue;
                    int id=b*N+a;
                    float room=Math.Max(0,atlas.Surface[id]-level-3);
                    float effect=(1-Ease((d-1)/3))*(1-Ease(room/46));
                    support[id]=Math.Max(support[id],(byte)(255*effect));
                }
            }
        }

        // PCW18. Work up one bend at a time, keeping a shared receiving
        // level at every junction. If the next bend would trench or perch
        // the creek, leave that slope to unchannelled runoff.
        internal static bool Fit(WorldAtlas atlas,List<Segment> segments,int first,float head)
        {
            for(int j=first+Steps-1;j>=first;j--)
            {
                var s=segments[j];
                float dx=s.X1-s.X0,dz=s.Z1-s.Z0;
                float rise=(RiverCurves.GradeLimit-.001f)*MathF.Sqrt(dx*dx+dz*dz);
                float floor=GeneratedWorld.StreamGrade(atlas,s.X0,s.Z0)+2;
                float desired=GeneratedWorld.ChannelGrade(atlas,s.X0,s.Z0,s.R0);
                float level=Math.Clamp(Math.Max(floor-12,desired),head,head+rise);
                if(floor-level>20||level-floor>7)return false;
                segments[j]=new Segment(new Point(s.X0,s.Z0,s.R0,level),new Point(s.X1,s.Z1,s.R1,head));
                head=level;
            }
            return true;
        }

        static void FitLegacy(WorldAtlas atlas,Segment[] segments,int start)
        {
            var caps=new float[segments.Length-start];
            var junctions=new Dictionary<(float,float),float>();
            // Branches were emitted from mouths towards springs, with each
            // bend in flow order. Propagate the lowest incoming elevation
            // downstream before imposing the receiving river's water level.
            for(int i=segments.Length-Steps;i>=start;i-=Steps)
            {
                ref readonly var a=ref segments[i];
                float cap=junctions.TryGetValue((a.X0,a.Z0),out float h)?h:float.MaxValue;
                for(int j=i;j<i+Steps;j++)
                {
                    ref readonly var s=ref segments[j];
                    cap=Math.Min(cap,GeneratedWorld.ChannelGrade(atlas,s.X0,s.Z0,s.R0));
                    caps[j-start]=cap;
                }
                ref readonly var b=ref segments[i+Steps-1];
                var end=(b.X1,b.Z1);
                if(!junctions.TryGetValue(end,out h)||cap<h)junctions[end]=cap;
            }
            junctions.Clear();
            for(int i=start;i<segments.Length;i+=Steps)
            {
                var b=segments[i+Steps-1];
                float head=junctions.TryGetValue((b.X1,b.Z1),out float h)?h:b.H1;
                for(int j=i+Steps-1;j>=i;j--)
                {
                    var s=segments[j];
                    float upstream=Math.Max(head,caps[j-start]);
                    segments[j]=new Segment(new Point(s.X0,s.Z0,s.R0,upstream),new Point(s.X1,s.Z1,s.R1,head));
                    head=upstream;
                }
                var a=segments[i];
                junctions[(a.X0,a.Z0)]=head;
            }
        }

        static float Ease(float f)
        {
            f=Math.Clamp(f,0,1);
            return f*f*(3-2*f);
        }

        internal float SupportedDetail(int i,float u,float v,float detail)
        {
            if(detail>=0)return detail;
            float lo=support[i]+u*(support[i+1]-support[i]);
            float hi=support[i+N]+u*(support[i+N+1]-support[i+N]);
            return detail*(1-.96f*(lo+v*(hi-lo))/255);
        }

        // A creek cuts into the existing valley floor. The support of every
        // profile ends smoothly inside the 170 m halo of the spatial index.
        // Blend overlapping flanks rather than switching the entire hillside
        // to the nearest creek when its margin overtakes the main river.
        internal float Bank(double x,double z,float mainDistance,float land)
        {
            float px=(float)x,pz=(float)z;
            int cell=Math.Clamp((int)(px/streams.CellSize),0,N-1)+N*Math.Clamp((int)(pz/streams.CellSize),0,N-1);
            float influence=0,sum=0,target=0;
            for(int k=streams.Offsets[cell];k<streams.Offsets[cell+1];k++)
            {
                int index=streams.Indices[k];
                if(index<streams.MainSegments)continue;
                ref readonly var s=ref streams.Segments[index];
                float ax=px-s.X0,az=pz-s.Z0,dx=s.X1-s.X0,dz=s.Z1-s.Z0;
                float square=Math.Max(.0001f,dx*dx+dz*dz);
                float t=Math.Clamp((ax*dx+az*dz)/square,0,1);
                ax-=dx*t;az-=dz*t;
                float radius=s.R0+(s.R1-s.R0)*t;
                float d=Math.Max(0,MathF.Sqrt(ax*ax+az*az)-radius);
                float width=Math.Min(166,96+radius*2);
                if(d>=width)continue;
                float head=s.H0+(s.H1-s.H0)*t;
                float strength=1-Ease((d/width-.23f)/.77f);
                strength*=Ease(mainDistance/Math.Max(1,d*1.65f));
                float rise=.035f+(.5f+radius*.035f)*Ease(d/24)+d*.025f;
                float weight=strength/((d+1)*(d+1));
                target+=(head+rise)*weight;
                sum+=weight;
                influence=Math.Max(influence,strength);
            }
            return sum>0?land+(target/sum-land)*influence:land;
        }
    }
}
