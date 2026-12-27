using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading;

namespace ProjectCounty.Foundation
{
    public sealed partial class WorldAtlas
    {
        // DrainageMap describes the county survey cells. TL8's finer channels,
        // banks and water levels remain authoritative even between samples.
        void BuildLabDrainage(CancellationToken token,out int[] links,out int[] flow)
        {
            token.ThrowIfCancellationRequested();
            links=new int[Count];
            var work=ArrayPool<int>.Shared.Rent(Count);
            try
            {
                LinkLabRivers(links,work,token);
                LinkLabSlopes(links,work,token);
                flow=new int[Count];
                AccumulateLabFlow(links,flow,work,token);
            }
            finally { ArrayPool<int>.Shared.Return(work); }
        }

        // Zero is unassigned. DrainageMap decodes -1 as a sink and -j-2 as
        // the adjacent receiver j. Visit cardinals first to break grade ties.
        static readonly int[] LabSteps={-Size,1,Size,-1,1-Size,Size+1,Size-1,-Size-1};
        static bool LabEdge(int i)=>i<Size||i>=Count-Size||(i&Mask)==0||(i&Mask)==Mask;

        static bool LabCrosses(int i,int j,int[] links)
        {
            int a=(i&~Mask)|(j&Mask),b=(j&~Mask)|(i&Mask);
            return links[a]==-b-2||links[b]==-a-2;
        }

        void LinkLabRivers(int[] links,int[] queue,CancellationToken token)
        {
            int tail=0;
            for(int i=0;i<Count;i++)
            {
                if((i&16383)==0)token.ThrowIfCancellationRequested();
                if(LabEdge(i)||Water[i]==Ocean||Water[i]==Lake)
                {
                    links[i]=-1;
                    if(Water[i]==River)queue[tail++]=i;
                    continue;
                }
                if(Water[i]!=River)continue;
                int down=-1;
                float best=0;
                for(int d=0;d<LabSteps.Length;d++)
                {
                    int j=i+LabSteps[d];
                    if(Water[j]==0||Surface[j]>Surface[i])continue;
                    float grade=(Surface[i]-Surface[j])*(d<4?1f:.70710678f);
                    if(grade<best||grade==best&&(down>=0||Water[j]==River))continue;
                    if(d>=4&&LabCrosses(i,j,links))continue;
                    down=j;
                    best=grade;
                }
                if(down<0)continue;
                links[i]=-down-2;
                queue[tail++]=i;
            }

            // Expand backwards from every known exit on a level river.
            // A channel narrower than the survey pitch can leave an isolated
            // fragment. Give that flat one closed sink rather than tracing a
            // fictitious connection across a bank or uphill to another river.
            int head=0;
            for(int seed=0;seed<Count;seed++)
            {
                if((seed&16383)==0)token.ThrowIfCancellationRequested();
                while(head<tail)
                {
                    if((head&16383)==0)token.ThrowIfCancellationRequested();
                    int i=queue[head++];
                    for(int d=0;d<LabSteps.Length;d++)
                    {
                        int j=i+LabSteps[d];
                        if((uint)j>=Count||links[j]!=0||Water[j]!=River||Surface[j]!=Surface[i])continue;
                        // All edge cells already have a link, including row ends.
                        if(d>=4&&LabCrosses(i,j,links))continue;
                        links[j]=-i-2;
                        queue[tail++]=j;
                    }
                }
                if(Water[seed]==River&&links[seed]==0)
                {
                    links[seed]=-1;
                    queue[tail++]=seed;
                }
            }
        }

        void LinkLabSlopes(int[] links,int[] queue,CancellationToken token)
        {
            // Priority flood from the crop boundary and the actual waterline.
            // Carry the spill elevation in the frontier, never in Ground or
            // Surface. Interior water cells cannot receive land directly.
            var frontier=new PriorityQueue<int,(float Level,int Cell)>();
            for(int i=0;i<Count;i++)
            {
                if((i&16383)==0)token.ThrowIfCancellationRequested();
                if(!LabEdge(i)&&(Water[i]==0||
                    Water[i-1]!=0&&Water[i+1]!=0&&Water[i-Size]!=0&&Water[i+Size]!=0))continue;
                frontier.Enqueue(i,(Water[i]==0?Ground[i]:Surface[i],i));
            }
            int visited=0;
            while(frontier.TryDequeue(out int first,out var key))
            {
                // All seeds at a common stage compete on equal footing.
                // Walk submerged depressions and flats by FIFO at that stage.
                int tail=1;
                queue[0]=first;
                while(frontier.TryPeek(out _,out var top)&&top.Level==key.Level)
                {
                    if((tail&16383)==0)token.ThrowIfCancellationRequested();
                    queue[tail++]=frontier.Dequeue();
                }
                for(int head=0;head<tail;head++)
                {
                    if((visited++&16383)==0)token.ThrowIfCancellationRequested();
                    int i=queue[head];
                    for(int d=0;d<LabSteps.Length;d++)
                    {
                        int j=i+LabSteps[d];
                        if((uint)j>=Count||links[j]!=0)continue;
                        if(d>=4)
                        {
                            if(LabCrosses(i,j,links))continue;
                            // A diagonal cannot bypass a higher saddle between
                            // two banks. The cardinal paths remain available.
                            int a=(i&~Mask)|(j&Mask),b=(j&~Mask)|(i&Mask);
                            float pass=Math.Max(key.Level,Ground[j]);
                            if(Surface[a]>pass&&Surface[b]>pass)continue;
                        }
                        links[j]=-i-2;
                        if(Ground[j]<=key.Level)queue[tail++]=j;
                        else frontier.Enqueue(j,(Ground[j],j));
                    }
                }
            }
        }

        static void AccumulateLabFlow(int[] links,int[] flow,int[] incoming,CancellationToken token)
        {
            // Once a node has no unprocessed tributaries its count slot can
            // hold the next ready node. No second full-size ordering buffer.
            Array.Clear(incoming,0,Count);
            for(int i=0;i<Count;i++)
            {
                if((i&16383)==0)token.ThrowIfCancellationRequested();
                if(links[i]>=0)throw new InvalidOperationException("Unlinked Terrain Lab survey cell.");
                int down=-links[i]-2;
                if(down>=0)incoming[down]++;
            }
            int ready=-1;
            for(int i=0;i<Count;i++)
            {
                if((i&16383)==0)token.ThrowIfCancellationRequested();
                if(incoming[i]==0){incoming[i]=ready;ready=i;}
            }
            int left=Count;
            while(ready>=0)
            {
                if((--left&16383)==0)token.ThrowIfCancellationRequested();
                int i=ready,down=-links[i]-2;
                ready=incoming[i];
                flow[i]++;
                if(down<0)continue;
                flow[down]+=flow[i];
                if(--incoming[down]==0){incoming[down]=ready;ready=down;}
            }
            if(left!=0)throw new InvalidOperationException("Cycle in the Terrain Lab survey drainage.");
        }
    }
}
