using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // Only natural habitat is read on workers. One private height cache per
    // lane, with no references to the live edit, road or parcel collections.
    // An invalidation during growth is harmless. The main thread will apply
    // the current land use when it takes the completed result.
    internal sealed class ForestStream
    {
        const int BatchSize=6;
        sealed class Lane
        {
            public TerrainMap Terrain;
            public Task Work;
            public int Used,Count;
            public readonly (int x,int z)[] Keys=new (int,int)[BatchSize];
            public readonly ForestPatch[] Results=new ForestPatch[BatchSize];

            public void Start(GeneratedWorld world,Vector3[] sizes)
            {
                if(Terrain==null||Used>=384)
                {
                    Terrain=new TerrainMap(world:world);
                    Used=0;
                }
                Used+=Count;
                Work=Task.Run(()=>
                {
                    for(int i=0;i<Count;i++)
                        Results[i]=ForestPatch.Grow(Terrain,Keys[i].x,Keys[i].z,sizes);
                });
            }
        }

        readonly GeneratedWorld world;
        readonly Vector3[] sizes;
        readonly Lane[] lanes=new Lane[Math.Clamp(Environment.ProcessorCount/4,1,4)];
        readonly Dictionary<(int,int),ForestPatch> pending=new();
        readonly List<(int,int)> dropped=new();

        public ForestStream(GeneratedWorld world,Vector3[] sizes)
        {
            this.world=world;this.sizes=sizes;
            for(int i=0;i<lanes.Length;i++)lanes[i]=new Lane();
        }

        public void Collect()
        {
            foreach(var lane in lanes)
            {
                if(lane.Work==null||!lane.Work.IsCompleted)continue;
                lane.Work.GetAwaiter().GetResult();
                for(int i=0;i<lane.Count;i++)
                {
                    pending[lane.Keys[i]]=lane.Results[i];
                    lane.Results[i]=null;
                }
                lane.Count=0;
                lane.Work=null;
            }
        }

        public bool Take((int,int) key,out ForestPatch patch)
        {
            if(!pending.TryGetValue(key,out patch)||patch==null)return false;
            pending.Remove(key);
            return true;
        }

        // Submit only the best requests in the current view. Do not leave a
        // backlog of work behind a moving camera. A null entry is in flight.
        public void Dispatch(List<(int x,int z)> order,HashSet<(int,int)> wanted)
        {
            dropped.Clear();
            foreach(var pair in pending)
                if(pair.Value!=null&&!wanted.Contains(pair.Key))dropped.Add(pair.Key);
            foreach(var key in dropped)pending.Remove(key);
            int index=0;
            foreach(var lane in lanes)
            {
                if(lane.Work!=null)continue;
                if(pending.Count>=lanes.Length*BatchSize*2)break;
                while(index<order.Count&&lane.Count<BatchSize)
                {
                    var key=order[index++];
                    if(pending.TryAdd(key,null))lane.Keys[lane.Count++]=key;
                }
                if(lane.Count>0)lane.Start(world,sizes);
            }
        }
    }
}
