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
            public byte[] Source;
            public readonly float[] Depth=new float[Count], Change=new float[Count];
        }

        readonly Dictionary<TileKey,Tile> tiles=new();
        readonly HashSet<TileKey> requested=new(), awake=new(), changed=new(), scheduled=new();
        readonly Queue<TileKey> work=new();
        readonly List<TileKey> batch=new();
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

        public void SetTerrain(TileKey key,float[] bed,byte[] source,float[] initial=null)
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
                    if(source[i]==2)tile.Depth[i]=Math.Max(0,SeaLevel-bed[i]);
            }
            tile.Bed=bed;tile.Source=source;
            WakeAdjacent(key);
            SurfaceChanged?.Invoke(key,tile.Bed,tile.Depth);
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
            if(work.Count==0)return;
            Steps++;
            batch.Clear();scheduled.Clear();changed.Clear();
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
                    if(x+1<Side)Exchange(key,tile,i,key,tile,i+1);
                    if(z+1<Side)Exchange(key,tile,i,key,tile,i+Side);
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
                if(found)Exchange(key,tile,a,neighbor,next,b);
                else if(tile.Depth[a]>.08f && tile.Source[a]!=2 &&
                    (tile.Source[a]!=1 || Math.Abs(tile.Bed[a]+tile.Depth[a]-TerrainMap.LakeHeight)>.04f) &&
                    (tile.Source[a]!=3 || Math.Abs(tile.Bed[a]+tile.Depth[a]-SeaLevel)>.04f) &&
                    requested.Add(neighbor))
                    TerrainNeeded?.Invoke(neighbor);
            }
        }

        void Exchange(TileKey a,Tile from,int i,TileKey b,Tile to,int j)
        {
            float first=from.Bed[i]+from.Depth[i],second=to.Bed[j]+to.Depth[j];
            if(first<second)
            {
                Transfer(b,to,j,second,a,from,i,first);
                return;
            }
            Transfer(a,from,i,first,b,to,j,second);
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
            work.Clear();batch.Clear();
        }
    }
}
