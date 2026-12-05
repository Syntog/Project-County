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
            public readonly int[] OceanDistance=new int[Count];
            public readonly long[] OceanArrival=new long[Count];
        }

        readonly Dictionary<TileKey,Tile> tiles=new();
        readonly HashSet<TileKey> requested=new(), awake=new(), changed=new(), scheduled=new();
        readonly Queue<TileKey> work=new();
        readonly List<TileKey> batch=new();
        readonly Queue<(TileKey key,Tile tile,int index)> coast=new();
        bool coastChanged,smoothOcean;
        public int ActiveCount=>awake.Count;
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

        public void SetSmoothOcean(bool enabled)
        {
            if(enabled==smoothOcean)return;
            smoothOcean=enabled;
            coastChanged=!enabled;
            foreach(var (key,tile) in tiles)
            {
                if(!enabled)Array.Fill(tile.OceanArrival,long.MaxValue);
                Wake(key);
            }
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
                    if(!smoothOcean)
                    {
                        if((tile.Bed[i]<SeaLevel-.012f)!=(bed[i]<SeaLevel-.012f))coastChanged=true;
                        if(BelowSea(tile.East,i)!=BelowSea(east,i)||BelowSea(tile.North,i)!=BelowSea(north,i))coastChanged=true;
                    }
                    if(source[i]==2)tile.Depth[i]=Math.Max(0,SeaLevel-bed[i]);
                    else tile.Depth[i]=TrimDepth(tile.Depth[i],tile.Bed[i],bed[i]);
                }
            }
            if(tile.Bed==null)
            {
                Array.Fill(tile.OceanArrival,long.MaxValue);
                if(!smoothOcean)
                    for(int i=0;i<Count;i++)if(bed[i]<SeaLevel-.012f){coastChanged=true;break;}
            }
            tile.Bed=bed;tile.Source=source;tile.East=east;tile.North=north;
            WakeAdjacent(key);
            SurfaceChanged?.Invoke(key,tile.Bed,tile.Depth);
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

        public void Tick(int tileBudget=32)
        {
            if(ActiveCount==0&&!coastChanged)return;
            Steps++;
            batch.Clear();scheduled.Clear();changed.Clear();
            if(coastChanged)RebuildCoast();
            for(int i=0;i<tileBudget&&work.Count>0;i++)
            {
                TileKey key=work.Dequeue();
                awake.Remove(key);batch.Add(key);scheduled.Add(key);
            }
            foreach(TileKey key in batch)
            {
                Tile tile=tiles[key];
                if(!smoothOcean)AdvanceCoast(key,tile);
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
            foreach(TileKey key in changed)
            {
                Tile tile=tiles[key];
                for(int i=0;i<Count;i++)
                {
                    tile.Depth[i]=Math.Max(0,tile.Depth[i]+tile.Change[i]);
                    tile.Change[i]=0;
                }
                SurfaceChanged?.Invoke(key,tile.Bed,tile.Depth);
                WakeAdjacent(key);
            }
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
            if(!smoothOcean&&from.OceanArrival[i]!=long.MaxValue&&to.OceanArrival[j]!=long.MaxValue)return;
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
            work.Clear();batch.Clear();coast.Clear();coastChanged=false;
        }
    }
}
