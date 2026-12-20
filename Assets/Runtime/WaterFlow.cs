using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace ProjectCounty.Foundation
{
    // This solver owns no Unity objects. Terrain samples are supplied by the main thread.
    public sealed class WaterFlow
    {
        public const int Side=TerrainMap.TileResolution;
        public const int Count=Side*Side;
        public const int TileCount=TerrainMap.Samples/Side;
        public const float SeaLevel=.22f;
        public const float TickSeconds=.08f;
        const float Dry=.018f;
        const float FluxScale=.19f;
        const int SurgePasses=16;
        const int DeepSurgePasses=64;
        const int SurgeCellBudget=12288;
        const int ShelfReach=18;
        const float DeepDrawdown=4;
        const float SeaMinimumDepth=.006f;
        const float SeaMinimumHead=.005f;
        const float SurgeMinimumTransfer=.003f;

        public readonly struct TileKey : IEquatable<TileKey>
        {
            public readonly int X,Z;
            public TileKey(int x,int z) { X=x;Z=z; }
            public bool Valid=>InBounds(TileCount);
            public bool InBounds(int count)=>X>=0&&Z>=0&&X<count&&Z<count;
            public bool Equals(TileKey other)=>X==other.X&&Z==other.Z;
            public override bool Equals(object obj)=>obj is TileKey key&&Equals(key);
            public override int GetHashCode()=>X*397^Z;
        }

        sealed class Tile
        {
            public float[] Bed;
            public float[] East, North;
            public float[] NaturalHead;
            public byte[] Source;
            public readonly float[] Depth=new float[Count], Change=new float[Count];
            public readonly bool[] PendingChange=new bool[Count];
            public readonly List<int> ChangedCells=new();
            public bool[] SeaWater,SurgeQueued;
        }

        readonly Dictionary<TileKey,Tile> tiles=new();
        readonly HashSet<TileKey> requested=new(), awake=new(), changed=new(), scheduled=new();
        readonly Queue<TileKey> work=new();
        readonly List<TileKey> batch=new();
        readonly Queue<(TileKey key,Tile tile,int index)> surge=new();
        readonly HashSet<TileKey> published=new();
        bool deepDrawdown;
        internal int TilesPerSide {get;set;}=TileCount;
        public int ActiveCount=>Math.Max(awake.Count,surge.Count>0?1:0);
        public long Steps { get; private set; }
        public event Action<TileKey> TerrainNeeded;
        public event Action<TileKey,float[],float[]> SurfaceChanged;

        void Wake(TileKey key)
        {
            if(tiles.ContainsKey(key)&&awake.Add(key))work.Enqueue(key);
        }

        void WakeAdjacent(TileKey key)
        {
            Wake(key);Wake(new TileKey(key.X-1,key.Z));Wake(new TileKey(key.X+1,key.Z));
            Wake(new TileKey(key.X,key.Z-1));Wake(new TileKey(key.X,key.Z+1));
        }

        public void SetTerrain(TileKey key,float[] bed,byte[] source,float[] initial=null,float[] east=null,float[] north=null,
            bool originalWater=false,float[] naturalHead=null)
        {
            if(!key.InBounds(TilesPerSide)||bed.Length!=Count||source.Length!=Count||naturalHead!=null&&naturalHead.Length!=Count)return;
            requested.Remove(key);
            bool newTile=!tiles.TryGetValue(key,out Tile tile);
            if(newTile)
            {
                tile=new Tile();
                tiles.Add(key,tile);
            }
            float[] previousBed=tile.Bed;
            tile.Bed=bed;tile.Source=source;tile.East=east;tile.North=north;
            tile.NaturalHead=naturalHead;
            for(int i=0;i<Count;i++)
            {
                if(source[i]==2)
                    tile.Depth[i]=Math.Max(0,SeaLevel-bed[i]);
                else if(newTile)
                {
                    if(initial==null)continue;
                    tile.Depth[i]=initial[i];
                    if(source[i]!=3||initial[i]<=Dry)continue;
                    MarkSeawater(tile,i);
                    if(originalWater&&SeaLevel-bed[i]-initial[i]>.02f&&HasOpenShelf(key,tile,i))
                        tile.Depth[i]=SeaLevel-bed[i];
                }
                else if(source[i]==3&&tile.SeaWater?[i]==true&&tile.Depth[i]>Dry&&bed[i]<previousBed[i]&&
                    HasOpenShelf(key,tile,i))
                    tile.Depth[i]=Math.Max(tile.Depth[i],Math.Min(SeaLevel,previousBed[i]+tile.Depth[i])-bed[i]);
                else tile.Depth[i]=TrimDepth(tile.Depth[i],previousBed[i],bed[i]);
                if(tile.SeaWater!=null&&tile.Depth[i]<=0)tile.SeaWater[i]=false;
            }
            WakeAdjacent(key);
            SurfaceChanged?.Invoke(key,tile.Bed,tile.Depth);
        }

        // Verify an open-water connection only for an already-wet natural shelf cell being excavated.
        // A newly breached or isolated basin still receives water through local transfers.
        bool HasOpenShelf(TileKey key,Tile tile,int index)
        {
            return ReachesOcean(-1,0)||ReachesOcean(1,0)||ReachesOcean(0,-1)||ReachesOcean(0,1);

            bool ReachesOcean(int dx,int dz)
            {
                var currentKey=key;
                var current=tile;
                int cell=index;
                for(int i=0;i<ShelfReach;i++)
                {
                    if(!TryNeighbor(currentKey,current,cell,dx,dz,out var nextKey,out var next,out int target,out float sill)||
                        Math.Max(sill,next.Bed[target])>=SeaLevel-SeaMinimumHead)break;
                    if(next.Source[target]==2)return true;
                    if(next.Source[target]!=3)break;
                    currentKey=nextKey;current=next;cell=target;
                }
                return false;
            }
        }

        // Terrain occupies the space below the existing surface. It cannot lift that surface.
        internal static float TrimDepth(float depth,float oldBed,float newBed)=>
            Math.Max(0,depth-Math.Max(0,newBed-oldBed));

        public void Pour(TileKey key,int x,int z,float depth)
        {
            if(!tiles.TryGetValue(key,out Tile tile)||x<0||z<0||x>=Side||z>=Side||depth<=0)return;
            int index=z*Side+x;
            if(tile.Source[index]!=2)tile.Depth[index]+=depth;
            WakeAdjacent(key);
        }

        public float DepthAt(TileKey key,int x,int z)=>tiles.TryGetValue(key,out Tile tile)?tile.Depth[z*Side+x]:0;

        internal WaterFrame[] CaptureSave()
        {
            var frames=new WaterFrame[tiles.Count];
            int i=0;
            foreach(var (key,tile) in tiles)
                frames[i++]=WaterFrame.Pack(key,tile.Bed,tile.Depth);
            return frames;
        }

        internal void WriteSave(System.IO.BinaryWriter writer)
        {
            writer.Write(tiles.Count);
            int length=Count*sizeof(float);
            var bytes=new byte[length*2];
            foreach(var (key,tile) in tiles)
            {
                Buffer.BlockCopy(tile.Bed,0,bytes,0,length);
                Buffer.BlockCopy(tile.Depth,0,bytes,length,length);
                writer.Write(key.X);writer.Write(key.Z);writer.Write(bytes);
            }
        }

        public void Tick(int tileBudget=32,long surgeDeadline=long.MaxValue)
        {
            if(ActiveCount==0)return;
            Steps++;
            batch.Clear();scheduled.Clear();changed.Clear();
            published.Clear();
            deepDrawdown=false;
            for(int i=0;i<tileBudget&&work.Count>0;i++)
            {
                TileKey key=work.Dequeue();
                awake.Remove(key);batch.Add(key);scheduled.Add(key);
            }
            foreach(TileKey key in batch)
            {
                Tile tile=tiles[key];
                for(int z=0;z<Side;z++)
                for(int x=0;x<Side;x++)
                {
                    int i=z*Side+x;
                    if(x+1<Side)Exchange(key,tile,i,key,tile,i+1,Edge(tile.East,i));
                    if(z+1<Side)Exchange(key,tile,i,key,tile,i+Side,Edge(tile.North,i));
                }
                Boundary(key,tile,1,0);Boundary(key,tile,0,1);
                Boundary(key,tile,-1,0);Boundary(key,tile,0,-1);
            }
            CommitChanges();
            // Work on cells reached by actual seawater flux. Keep the ordinary tick
            // rate for inland water and bound the additional work per simulation tick.
            int remaining=SurgeCellBudget;
            for(int pass=0;pass<(deepDrawdown?DeepSurgePasses:SurgePasses)&&surge.Count>0&&remaining>0;pass++)
            {
                int count=Math.Min(remaining,surge.Count);
                remaining-=count;
                for(int i=0;i<count;i++)
                {
                    if((i&255)==0&&Stopwatch.GetTimestamp()>=surgeDeadline)
                    {
                        remaining=0;
                        break;
                    }
                    var (key,tile,index)=surge.Dequeue();
                    tile.SurgeQueued[index]=false;
                    AdvanceSurge(key,tile,index);
                }
                CommitChanges();
            }
            foreach(TileKey key in published)
            {
                Tile tile=tiles[key];
                SurfaceChanged?.Invoke(key,tile.Bed,tile.Depth);
                WakeAdjacent(key);
            }
        }

        void CommitChanges()
        {
            foreach(TileKey key in changed)
            {
                Tile tile=tiles[key];
                foreach(int i in tile.ChangedCells)
                {
                    tile.Depth[i]=Math.Max(0,tile.Depth[i]+tile.Change[i]);
                    tile.Change[i]=0;
                    tile.PendingChange[i]=false;
                    if(tile.SeaWater!=null&&tile.Depth[i]<=0)tile.SeaWater[i]=false;
                }
                tile.ChangedCells.Clear();
                published.Add(key);
            }
            changed.Clear();
        }

        static void MarkSeawater(Tile tile,int index)
        {
            tile.SeaWater??=new bool[Count];
            tile.SeaWater[index]=true;
        }

        void QueueSurge(TileKey key,Tile tile,int index)
        {
            tile.SurgeQueued??=new bool[Count];
            if(tile.SurgeQueued[index])return;
            tile.SurgeQueued[index]=true;
            surge.Enqueue((key,tile,index));
        }

        void AdvanceSurge(TileKey key,Tile tile,int index)
        {
            if(tile.Depth[index]<=SeaMinimumDepth||!IsSeawater(tile,index))return;
            Move(-1,0);Move(1,0);Move(0,-1);Move(0,1);

            void Move(int dx,int dz)
            {
                if(!TryNeighbor(key,tile,index,dx,dz,out var target,out var destination,out int nextIndex,out float sill))return;
                if(deepDrawdown)
                {
                    TransferDeep(key,tile,index,target,destination,nextIndex,sill);
                    return;
                }
                Transfer(key,tile,index,tile.Bed[index]+tile.Depth[index],target,destination,nextIndex,
                    Math.Max(destination.Bed[nextIndex]+destination.Depth[nextIndex],sill),true);
            }
        }

        bool TryNeighbor(TileKey key,Tile tile,int index,int dx,int dz,
            out TileKey target,out Tile destination,out int nextIndex,out float sill)
        {
            int nx=index%Side+dx,nz=index/Side+dz;
            target=key;destination=tile;nextIndex=0;sill=0;
            if(nx<0||nx>=Side||nz<0||nz>=Side)
            {
                target=new TileKey(key.X+dx,key.Z+dz);
                if(!tiles.TryGetValue(target,out destination))return false;
                nx=(nx+Side)%Side;nz=(nz+Side)%Side;
            }
            nextIndex=nz*Side+nx;
            sill=dx>0?Edge(tile.East,index):dx<0?Edge(destination.East,nextIndex):
                dz>0?Edge(tile.North,index):Edge(destination.North,nextIndex);
            return true;
        }

        void TransferDeep(TileKey source,Tile from,int i,TileKey target,Tile to,int j,float sill)
        {
            bool oceanFrom=from.Source[i]==2,oceanTo=to.Source[j]==2;
            if(oceanFrom&&oceanTo)return;
            float fromDepth=from.Depth[i]+from.Change[i],toDepth=to.Depth[j]+to.Change[j];
            if(fromDepth<=SeaMinimumDepth)return;
            float head=from.Bed[i]+fromDepth,receivingHead=to.Bed[j]+toDepth;
            float gap=head-Math.Max(sill,receivingHead);
            if(gap<=SeaMinimumHead)return;
            // Solve the next edge against the pending water levels. A deeper drop gets
            // a stronger discharge, limited by water above the sill and pair equalization.
            float exchangeLimit=(head-receivingHead)*(oceanFrom||oceanTo?.95f:.49f);
            float moved=Math.Min(exchangeLimit,gap*.88f);
            if(!oceanFrom)moved=Math.Min(moved,fromDepth*.78f);
            if(moved<=.0007f)return;
            ApplyTransfer(source,from,i,target,to,j,moved,oceanFrom,oceanTo,true);
        }

        void Boundary(TileKey key,Tile tile,int dx,int dz)
        {
            var neighbor=new TileKey(key.X+dx,key.Z+dz);
            if(!neighbor.InBounds(TilesPerSide))return;
            bool found=tiles.TryGetValue(neighbor,out Tile next);
            if(found&&(dx<0||dz<0)&&scheduled.Contains(neighbor))return;
            for(int i=0;i<Side;i++)
            {
                int a=dx==1?i*Side+Side-1:dx==-1?i*Side:dz==1?(Side-1)*Side+i:i;
                int b=dx==1?i*Side:dx==-1?i*Side+Side-1:dz==1?i:(Side-1)*Side+i;
                if(found)
                {
                    float edge=dx==1?Edge(tile.East,a):dx==-1?Edge(next.East,b):
                        dz==1?Edge(tile.North,a):Edge(next.North,b);
                    Exchange(key,tile,a,neighbor,next,b,edge);
                }
                else if(tile.Depth[a]>.08f && tile.Source[a]!=2 &&
                    (tile.Source[a]!=1 || Math.Abs(tile.Bed[a]+tile.Depth[a]-(tile.NaturalHead?[a]??TerrainMap.LakeHeight))>.04f) &&
                    (tile.Source[a]!=3 || Math.Abs(tile.Bed[a]+tile.Depth[a]-SeaLevel)>.04f) &&
                    requested.Add(neighbor))
                    TerrainNeeded?.Invoke(neighbor);
            }
        }

        static float Edge(float[] edge,int index)=>edge==null?float.NegativeInfinity:edge[index];
        static bool IsSeawater(Tile tile,int index)=>tile.Source[index]==2||tile.SeaWater?[index]==true;

        void Exchange(TileKey a,Tile from,int i,TileKey b,Tile to,int j,float edge)
        {
            float first=from.Bed[i]+from.Depth[i],second=to.Bed[j]+to.Depth[j];
            if(first<second)
            {
                Transfer(b,to,j,second,a,from,i,Math.Max(first,edge));
                return;
            }
            Transfer(a,from,i,first,b,to,j,Math.Max(second,edge));
        }

        void Transfer(TileKey source,Tile from,int i,float head,TileKey target,Tile to,int j,float lower,bool surgePass=false)
        {
            bool seaFlow=IsSeawater(from,i);
            if(from.Depth[i]<=(seaFlow?SeaMinimumDepth:Dry))return;
            bool oceanFrom=from.Source[i]==2,oceanTo=to.Source[j]==2;
            if(oceanFrom&&oceanTo)return;
            // The undisturbed slope of a generated river represents a steady
            // through-flow. Only exchange the additional head from a pour, cut
            // or obstruction, so activating a tile cannot drain the river.
            // The same correction avoids tiny shoreline transfers when a
            // dry cell center is a few cm above its interpolated bed.
            if(from.Source[i]!=0&&from.NaturalHead!=null&&to.NaturalHead!=null)
                lower=Math.Max(lower,to.Bed[j]+to.Depth[j]+Math.Max(0,from.NaturalHead[i]-to.NaturalHead[j]));
            float difference=head-Math.Max(lower,to.Bed[j]);
            if(difference<=(seaFlow?SeaMinimumHead:Dry))return;
            float capacity=from.Depth[i]*.24f,flux=difference*FluxScale;
            if(surgePass&&to.Depth[j]<.24f&&difference>.12f)
            {
                // The leading water can surge into a dry cell while the wake behind it
                // uses the ordinary exchange. Account for both cells' pending transfers.
                if(!oceanFrom)capacity=from.Depth[i]*.48f;
                flux=Math.Max(0,difference-Math.Max(0,to.Change[j]))*.36f;
            }
            if(surgePass&&!oceanFrom)capacity=Math.Min(capacity,from.Depth[i]+from.Change[i]);
            float moved=Math.Min(capacity,flux);
            if(moved<=(seaFlow?.0007f:.003f))return;
            if(seaFlow&&to.Bed[j]<SeaLevel-DeepDrawdown&&to.Bed[j]+to.Depth[j]<SeaLevel-.03f)
                deepDrawdown=true;
            ApplyTransfer(source,from,i,target,to,j,moved,oceanFrom,oceanTo,seaFlow);
        }

        void ApplyTransfer(TileKey source,Tile from,int i,TileKey target,Tile to,int j,float moved,
            bool oceanFrom,bool oceanTo,bool seaFlow)
        {
            if(!oceanFrom)AddChange(source,from,i,-moved);
            if(!oceanTo)AddChange(target,to,j,moved);
            if(seaFlow)
            {
                bool keepSurging=moved>=SurgeMinimumTransfer||(!oceanTo&&to.Depth[j]<.45f);
                if(!oceanTo)
                {
                    MarkSeawater(to,j);
                    if(keepSurging)QueueSurge(target,to,j);
                }
                if(keepSurging)QueueSurge(source,from,i);
            }
        }

        void AddChange(TileKey key,Tile tile,int index,float amount)
        {
            tile.Change[index]+=amount;
            if(tile.PendingChange[index])return;
            tile.PendingChange[index]=true;
            if(tile.ChangedCells.Count==0)changed.Add(key);
            tile.ChangedCells.Add(index);
        }

        public void Clear()
        {
            tiles.Clear();requested.Clear();awake.Clear();changed.Clear();scheduled.Clear();
            work.Clear();batch.Clear();surge.Clear();published.Clear();
        }
    }
}
