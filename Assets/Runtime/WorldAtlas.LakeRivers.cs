using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation
{
    public sealed partial class WorldAtlas
    {
        // PCW18. A stream can carry a lake's discharge long before it has
        // the catchment of a major river. Use the actual spill path, including
        // shallow shelves which were left dry by the lake depth threshold.
        void ConnectLakes(Watershed basin,int sea,double relief,float summit)
        {
            int Next(int i)=>-basin.Links[i]-2;
            int minimum=Math.Max(80,RiverThreshold/16);
            int[] offsets={-Size,1,Size,-1,1-Size,Size+1,Size-1,-Size-1};
            var visited=new byte[Count];
            var lake=new List<int>();
            var boundary=new List<int>();
            var outlets=new List<int>();
            for(int root=0;root<Count;root++)
            {
                if(Water[root]!=Lake||visited[root]!=0)continue;
                lake.Clear();
                lake.Add(root);
                visited[root]=1;
                boundary.Clear();
                outlets.Clear();
                for(int n=0;n<lake.Count;n++)
                {
                    int i=lake[n],down=Next(i);
                    if(down>=0&&Water[down]!=Lake&&basin.Flow[i]>=minimum)outlets.Add(i);
                    foreach(int delta in offsets)
                    {
                        int j=i+delta;
                        if((uint)j>=Count||Math.Abs((i&Mask)-(j&Mask))>1)continue;
                        if(Water[j]==Lake&&visited[j]==0&&Surface[i]==Surface[j])
                        {
                            visited[j]=1;
                            lake.Add(j);
                        }
                        if(Water[j]==0&&Next(j)==i&&basin.Flow[j]>=minimum)boundary.Add(j);
                    }
                }
                // A flat lake can drain via many equal-height links. Prefer
                // the strongest exit and skip short loops back into this pool.
                int best=-1;
                foreach(int i in outlets)
                {
                    if(best>=0&&basin.Flow[best]>=basin.Flow[i])continue;
                    int j=Next(i);
                    while(j>=0&&Water[j]==0)j=Next(j);
                    if(j>=0&&visited[j]==1)continue;
                    best=i;
                }
                foreach(int i in lake)visited[i]=2;
                if(best>=0)
                    for(int j=Next(best);j>=0&&Water[j]==0;j=Next(j))Channel(j);

                // Give each substantial tributary its own mouth in the lake.
                // Headwaters can follow the upstream links from there.
                foreach(int i in boundary)
                {
                    bool fed=false;
                    foreach(int delta in offsets)
                    {
                        int j=i+delta;
                        if((uint)j<Count&&Math.Abs((i&Mask)-(j&Mask))<=1&&Next(j)==i&&
                            Water[j]!=Lake&&basin.Flow[j]>=minimum/4){fed=true;break;}
                    }
                    if(fed)Channel(i);
                }
            }
            void Channel(int i)
            {
                float original=(float)Math.Min(summit,(basin.Spill[i]-sea)*relief);
                Water[i]=River;
                Surface[i]=Math.Max(WaterFlow.SeaLevel,AlpineHeight(original,summit));
                Ground[i]=Surface[i]-(float)Math.Min(12,2.5+basin.Flow[i]*.00006);
            }
        }
    }
}
