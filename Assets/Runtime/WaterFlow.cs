using System;
using System.Collections.Generic;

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
        const int CoastCellsPerTick=4;
        const int DrainPasses=9;

        public readonly struct TileKey : IEquatable<TileKey>
        {
            public readonly int X,Z;
            public TileKey(int x,int z) { X=x;Z=z; }
            public bool Valid => X>=0&&Z>=0&&X<TileCount&&Z<TileCount;
            public bool Equals(TileKey other)=>X==other.X&&Z==other.Z;
            public override bool Equals(object obj)=>obj is TileKey key&&Equals(key);
            public override int GetHashCode()=>X*397^Z;
        }

        sealed class Tile
        {
            public float[] Bed;
            public float[] East, North;
            public byte[] Source;
            public readonly float[] Depth=new float[Count], Change=new float[Count];
            public float[] Displaced;
            public float[] Drain,DrainChange;
            public readonly int[] OceanDistance=new int[Count];
            public readonly long[] OceanArrival=new long[Count];
        }

        readonly Dictionary<TileKey,Tile> tiles=new();
        readonly HashSet<TileKey> requested=new(), awake=new(), changed=new(), scheduled=new();
        readonly Queue<TileKey> work=new();
        readonly List<TileKey> batch=new();
        readonly HashSet<TileKey> published=new(),drainQueued=new();
        readonly Queue<TileKey> drainage=new();
        readonly Queue<(TileKey key,Tile tile,int index)> coast=new();
        readonly (TileKey key,Tile tile,int index,float weight)[] outlets=new (TileKey,Tile,int,float)[4];
        bool coastChanged;
        public int ActiveCount=>Math.Max(awake.Count,drainage.Count);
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

        public void SetTerrain(TileKey key,float[] bed,byte[] source,float[] initial=null,float[] east=null,float[] north=null)
        {
            if(!key.Valid||bed.Length!=Count||source.Length!=Count)return;
            requested.Remove(key);
            if(!tiles.TryGetValue(key,out Tile tile))
            {
                tile=new Tile();
                tiles.Add(key,tile);
                for(int i=0;i<Count;i++)
                {
                    if(source[i]==2)tile.Depth[i]=Math.Max(0,SeaLevel-bed[i]);
                    else if(initial!=null)tile.Depth[i]=initial[i];
                }
            }
            else
            {
                for(int i=0;i<Count;i++)
                {
                    if((tile.Bed[i]<SeaLevel-.012f)!=(bed[i]<SeaLevel-.012f))coastChanged=true;
                    if(BelowSea(tile.East,i)!=BelowSea(east,i)||BelowSea(tile.North,i)!=BelowSea(north,i))coastChanged=true;
                    if(source[i]==2)tile.Depth[i]=Math.Max(0,SeaLevel-bed[i]);
                    else
                    {
                        float pushed=Math.Min(tile.Depth[i],Math.Max(0,bed[i]-tile.Bed[i]));
                        if(pushed<=0)continue;
                        tile.Displaced??=new float[Count];
                        tile.Displaced[i]+=pushed;
                        tile.Depth[i]-=pushed;
                    }
                }
            }
            if(tile.Bed==null)
            {
                Array.Fill(tile.OceanArrival,long.MaxValue);
                for(int i=0;i<Count;i++)if(bed[i]<SeaLevel-.012f){coastChanged=true;break;}
            }
            tile.Bed=bed;tile.Source=source;tile.East=east;tile.North=north;
            WakeAdjacent(key);
            QueueDrain(key);
            QueueDrain(new TileKey(key.X-1,key.Z));QueueDrain(new TileKey(key.X+1,key.Z));
            QueueDrain(new TileKey(key.X,key.Z-1));QueueDrain(new TileKey(key.X,key.Z+1));
            if(tile.Displaced==null)SurfaceChanged?.Invoke(key,tile.Bed,tile.Depth);
        }

        public void Pour(TileKey key,int x,int z,float depth)
        {
            if(!tiles.TryGetValue(key,out Tile tile)||x<0||z<0||x>=Side||z>=Side||depth<=0)return;
            int index=z*Side+x;
            if(tile.Source[index]!=2)tile.Depth[index]+=depth;
            WakeAdjacent(key);
        }

        public float DepthAt(TileKey key,int x,int z)=>tiles.TryGetValue(key,out Tile tile)?tile.Depth[z*Side+x]:0;

        public void Tick(int tileBudget=32)
        {
            if(ActiveCount==0&&!coastChanged)return;
            Steps++;
            batch.Clear();scheduled.Clear();changed.Clear();published.Clear();
            if(coastChanged)RebuildCoast();
            for(int i=0;i<tileBudget&&work.Count>0;i++)
            {
                TileKey key=work.Dequeue();
                awake.Remove(key);batch.Add(key);scheduled.Add(key);
            }
            foreach(TileKey key in batch)
            {
                Tile tile=tiles[key];
                ReleaseDisplaced(key,tile);
                AdvanceCoast(key,tile);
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
            // Only water moved by a terrain raise gets extra transport passes.
            for(int pass=0;pass<DrainPasses&&drainage.Count>0;pass++)
            {
                int count=Math.Min(tileBudget,drainage.Count);
                for(int i=0;i<count;i++)
                {
                    TileKey key=drainage.Dequeue();
                    drainQueued.Remove(key);
                    DrainDownhill(key,tiles[key]);
                }
                CommitChanges();
            }
            foreach(TileKey key in published)
            {
                Tile tile=tiles[key];
                SurfaceChanged?.Invoke(key,tile.Bed,tile.Depth);
            }
        }

        void CommitChanges()
        {
            foreach(TileKey key in changed)
            {
                Tile tile=tiles[key];
                for(int i=0;i<Count;i++)
                {
                    tile.Depth[i]=Math.Max(0,tile.Depth[i]+tile.Change[i]);
                    tile.Change[i]=0;
                    if(tile.Drain!=null)
                    {
                        tile.Drain[i]=Math.Max(0,Math.Min(tile.Depth[i],tile.Drain[i]+tile.DrainChange[i]));
                        tile.DrainChange[i]=0;
                    }
                }
                published.Add(key);
                WakeAdjacent(key);
            }
            changed.Clear();
        }

        void AddDrain(TileKey key,Tile tile,int index,float volume)
        {
            tile.Drain??=new float[Count];
            tile.DrainChange??=new float[Count];
            tile.DrainChange[index]+=volume;
            QueueDrain(key);
        }

        void QueueDrain(TileKey key)
        {
            if(tiles.TryGetValue(key,out Tile tile)&&tile.Drain!=null&&drainQueued.Add(key))
                drainage.Enqueue(key);
        }

        void DrainDownhill(TileKey key,Tile tile)
        {
            for(int i=0;i<Count;i++)
            {
                float amount=tile.Drain[i];
                if(amount<=.012f){tile.Drain[i]=0;continue;}
                bool moved=false,waiting=false;
                float head=tile.Bed[i]+tile.Depth[i];
                Move(-1,0);Move(1,0);Move(0,-1);Move(0,1);
                if(moved)QueueDrain(key);
                else if(!waiting)tile.Drain[i]=0;

                void Move(int dx,int dz)
                {
                    if(!TryNeighbor(key,tile,i,dx,dz,out var target,out var to,out int j,out float edge))
                    {
                        waiting|=target.Valid;
                        return;
                    }
                    if(to.OceanArrival[j]!=long.MaxValue&&to.OceanArrival[j]>Steps)return;
                    float gap=head-Math.Max(edge,to.Bed[j]+to.Depth[j]);
                    float volume=Math.Min(amount*.24f,gap*FluxScale);
                    if(volume<=.003f)return;
                    tile.Change[i]-=volume;
                    tile.DrainChange[i]-=volume;
                    changed.Add(key);moved=true;
                    if(to.Source[j]==2)return;
                    to.Change[j]+=volume;
                    AddDrain(target,to,j,volume);
                    changed.Add(target);
                }
            }
        }

        bool TryNeighbor(TileKey key,Tile tile,int index,int dx,int dz,out TileKey target,out Tile to,
            out int other,out float edge)
        {
            int x=index%Side+dx,z=index/Side+dz;
            target=key;to=tile;other=0;edge=0;
            if(x<0||x>=Side||z<0||z>=Side)
            {
                target=new TileKey(key.X+(x<0?-1:x>=Side?1:0),key.Z+(z<0?-1:z>=Side?1:0));
                if(!tiles.TryGetValue(target,out to))
                {
                    if(target.Valid&&requested.Add(target))TerrainNeeded?.Invoke(target);
                    return false;
                }
                x=(x+Side)%Side;z=(z+Side)%Side;
            }
            other=z*Side+x;
            edge=dx>0?Edge(tile.East,index):dx<0?Edge(to.East,other):
                dz>0?Edge(tile.North,index):Edge(to.North,other);
            return true;
        }

        void ReleaseDisplaced(TileKey key,Tile tile)
        {
            if(tile.Displaced==null)return;
            for(int i=0;i<Count;i++)
            {
                float volume=tile.Displaced[i];
                if(volume<=0)continue;
                int count=0;
                float sum=0,head=tile.Bed[i]+tile.Depth[i]+volume;
                AddOutlet(-1,0);AddOutlet(1,0);AddOutlet(0,-1);AddOutlet(0,1);
                changed.Add(key);
                if(count==0)
                {
                    tile.Change[i]+=volume;
                    AddDrain(key,tile,i,volume);
                    continue;
                }
                for(int j=0;j<count;j++)
                {
                    var outlet=outlets[j];
                    if(outlet.tile.Source[outlet.index]==2)continue;
                    float transfer=volume*(outlet.weight/sum);
                    outlet.tile.Change[outlet.index]+=transfer;
                    AddDrain(outlet.key,outlet.tile,outlet.index,transfer);
                    changed.Add(outlet.key);
                }

                void AddOutlet(int dx,int dz)
                {
                    if(!TryNeighbor(key,tile,i,dx,dz,out var target,out var to,out int index,out float edge))return;
                    if(to.OceanArrival[index]!=long.MaxValue&&to.OceanArrival[index]>Steps)return;
                    float gap=head-Math.Max(edge,to.Bed[index]+to.Depth[index]);
                    if(gap<=Dry||to.Bed[index]>=tile.Bed[i]-.01f)return;
                    float weight=gap*gap;
                    sum+=weight;outlets[count++]=(target,to,index,weight);
                }
            }
            tile.Displaced=null;
        }

        void RebuildCoast()
        {
            coastChanged=false;
            coast.Clear();
            foreach(var (key,tile) in tiles)
            {
                Array.Fill(tile.OceanDistance,-1);
                for(int i=0;i<Count;i++)
                {
                    if(tile.Source[i]!=2||tile.Bed[i]>=SeaLevel-.012f)continue;
                    tile.OceanDistance[i]=0;
                    coast.Enqueue((key,tile,i));
                }
            }
            while(coast.TryDequeue(out var cell))
            {
                int x=cell.index%Side,z=cell.index/Side;
                CoastNeighbor(cell.key,cell.tile,x-1,z,cell.index);
                CoastNeighbor(cell.key,cell.tile,x+1,z,cell.index);
                CoastNeighbor(cell.key,cell.tile,x,z-1,cell.index);
                CoastNeighbor(cell.key,cell.tile,x,z+1,cell.index);
            }
            foreach(var (key,tile) in tiles)
            {
                bool filling=false;
                for(int i=0;i<Count;i++)
                {
                    int distance=tile.OceanDistance[i];
                    if(distance<0)
                    {
                        tile.OceanArrival[i]=long.MaxValue;
                        continue;
                    }
                    tile.OceanArrival[i]=Math.Min(tile.OceanArrival[i],Steps+distance/CoastCellsPerTick);
                    filling|=Math.Abs(SeaLevel-tile.Bed[i]-tile.Depth[i])>.004f;
                }
                if(filling)Wake(key);
            }
        }

        void CoastNeighbor(TileKey key,Tile tile,int x,int z,int source)
        {
            int distance=tile.OceanDistance[source]+1;
            var from=tile;
            if(x<0||x>=Side||z<0||z>=Side)
            {
                key=new TileKey(key.X+(x<0?-1:x>=Side?1:0),key.Z+(z<0?-1:z>=Side?1:0));
                if(!tiles.TryGetValue(key,out tile))return;
                x=(x+Side)%Side;z=(z+Side)%Side;
            }
            int index=z*Side+x;
            if(tile.OceanDistance[index]>=0||tile.Bed[index]>=SeaLevel-.012f)return;
            int fromX=source%Side,fromZ=source/Side;
            float edge;
            if(ReferenceEquals(from,tile))
                edge=x>fromX?Edge(from.East,source):x<fromX?Edge(tile.East,index):
                    z>fromZ?Edge(from.North,source):Edge(tile.North,index);
            else
                edge=fromX==Side-1&&x==0?Edge(from.East,source):fromX==0&&x==Side-1?Edge(tile.East,index):
                    fromZ==Side-1&&z==0?Edge(from.North,source):Edge(tile.North,index);
            if(edge>=SeaLevel-.012f)return;
            tile.OceanDistance[index]=distance;
            coast.Enqueue((key,tile,index));
        }

        void AdvanceCoast(TileKey key,Tile tile)
        {
            for(int i=0;i<Count;i++)
            {
                if(tile.OceanArrival[i]==long.MaxValue)continue;
                float delta=SeaLevel-tile.Bed[i]-tile.Depth[i];
                if(Math.Abs(delta)<=.004f)continue;
                if(Steps<tile.OceanArrival[i]){Wake(key);continue;}
                tile.Change[i]+=Math.Abs(delta)<.065f?delta:delta*.54f;
                changed.Add(key);
            }
        }

        void Boundary(TileKey key,Tile tile,int dx,int dz)
        {
            var neighbor=new TileKey(key.X+dx,key.Z+dz);
            if(!neighbor.Valid)return;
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
                    (tile.Source[a]!=1 || Math.Abs(tile.Bed[a]+tile.Depth[a]-TerrainMap.LakeHeight)>.04f) &&
                    (tile.Source[a]!=3 || Math.Abs(tile.Bed[a]+tile.Depth[a]-SeaLevel)>.04f) &&
                    requested.Add(neighbor))
                    TerrainNeeded?.Invoke(neighbor);
            }
        }

        static float Edge(float[] edge,int index)=>edge==null?float.NegativeInfinity:edge[index];
        static bool BelowSea(float[] edge,int index)=>Edge(edge,index)<SeaLevel-.012f;

        void Exchange(TileKey a,Tile from,int i,TileKey b,Tile to,int j,float edge)
        {
            if(from.OceanArrival[i]!=long.MaxValue&&to.OceanArrival[j]!=long.MaxValue)return;
            float first=from.Bed[i]+from.Depth[i],second=to.Bed[j]+to.Depth[j];
            if(first<second)
            {
                Transfer(b,to,j,second,a,from,i,Math.Max(first,edge));
                return;
            }
            Transfer(a,from,i,first,b,to,j,Math.Max(second,edge));
        }

        void Transfer(TileKey source,Tile from,int i,float head,TileKey target,Tile to,int j,float lower)
        {
            if(from.Depth[i]<=Dry)return;
            float difference=head-Math.Max(lower,to.Bed[j]);
            if(difference<=Dry)return;
            bool oceanFrom=from.Source[i]==2,oceanTo=to.Source[j]==2;
            if(oceanFrom&&oceanTo)return;
            float moved=Math.Min(from.Depth[i]*.24f,difference*FluxScale);
            if(moved<=.003f)return;
            if(!oceanFrom){from.Change[i]-=moved;changed.Add(source);}
            if(!oceanTo){to.Change[j]+=moved;changed.Add(target);}
        }

        public void Clear()
        {
            tiles.Clear();requested.Clear();awake.Clear();changed.Clear();scheduled.Clear();
            published.Clear();drainQueued.Clear();drainage.Clear();
            work.Clear();batch.Clear();coast.Clear();coastChanged=false;
        }
    }
}
