using System;
using System.Threading.Tasks;

namespace ProjectCounty.Foundation
{
    // The atlas owns drainage, survey scale and levels.
    // This field owns the sub-cell bank position for every tile, zoom and
    // gameplay query. One byte per texel, 128 at the bank, positive inward.
    public sealed class WorldShorelines
    {
        const int N=WorldAtlas.Size;
        public const int Resolution=N*4;
        public readonly byte[] Distance=new byte[Resolution*Resolution];
        public readonly HeadwaterNetwork Streams;
        public readonly RiverValleys Valleys;
        public readonly double CellSize;
        readonly double extent,texelsPerMetre;

#if COUNTY_UNREAL
        readonly LabTerrainField lab;
        internal WorldShorelines(WorldAtlas atlas,LabTerrainField field,ParallelOptions options)
        {
            lab=field;
            extent=atlas.ExtentMetres;
            texelsPerMetre=Resolution/extent;
            CellSize=atlas.CellSize;
            Basins(atlas,Distance,options);
            field.DrawChannels(Distance);
        }
#endif

        internal WorldShorelines(WorldAtlas atlas,RiverCurves curves,ParallelOptions workers)
        {
            extent=atlas.ExtentMetres;
            texelsPerMetre=Resolution/extent;
            CellSize=atlas.CellSize;
            var field=new byte[Distance.Length];
            Basins(atlas,field,workers);
            var noise=curves.Noise;
            Streams=curves.Draw(field,out Valleys);

            // Displace the union once in world space. Both sides of each
            // river and all tributaries move together, even at tile seams.
            Parallel.For(0,Resolution,workers,z=>
            {
                for(int x=0,i=z*Resolution;x<Resolution;x++,i++)
                {
                    int value=field[i];
                    if(value==0||value==255){Distance[i]=(byte)value;continue;}
                    Displacement(noise,x,z,out double dx,out double dz);
                    double fade=Math.Min(1,Math.Min(value,255-value)/55.0);
                    Distance[i]=(byte)(Sample(field,x+fade*dx,z+fade*dz)+.5f);
                }
            });
        }

        internal static void Displacement(WorldAtlas.Noise noise,double x,double z,out double dx,out double dz)
        {
            double a=x*.8+z*.6,b=z*.8-x*.6;
            dx=1.29*noise.At(a/21,b/21,1)+.32*noise.At(x/7.1,z/7.1,2)+.055*noise.At(a/3,b/3,3);
            dz=1.29*noise.At(a/21,b/21,4)+.32*noise.At(x/7.1,z/7.1,5)+.055*noise.At(a/3,b/3,6);
        }

        // Convert a river knot back from the displaced shoreline texture to
        // metres. Creeks and their receiving valleys must share this transform.
        internal static (float x,float z) Anchor(WorldAtlas.Noise noise,float cellSize,float x,float z)
        {
            double a=x*4-.5,b=z*4-.5,u=a,v=b;
            for(int k=0;k<5;k++)
            {
                Displacement(noise,u,v,out double dx,out double dz);
                u=a-dx;v=b-dz;
            }
            return ((float)((u+.5)*cellSize/4),(float)((v+.5)*cellSize/4));
        }

        // Interpolate broad water bodies with a separable cubic kernel.
        // Mostly B-spline, with a little Catmull-Rom to keep small islands
        // and one-cell ponds. A one-cell river is drawn separately as a path.
        readonly struct Filter
        {
            readonly int i,j,k,l;
            readonly float a,b,c,d;
            public Filter(int p)
            {
                int cell=(p+2)/4-1;
                float t=(p-1.5f)*.25f-cell,u=1-t;
                i=Math.Max(0,cell-1);j=Math.Max(0,cell);
                k=Math.Min(N-1,cell+1);l=Math.Min(N-1,cell+2);
                a=u*u*(u-t)*.125f;
                b=(4-6*t*t+3*t*t*t)*.125f+(.25f-.625f*t*t+.375f*t*t*t);
                c=(4-6*u*u+3*u*u*u)*.125f+(.25f-.625f*u*u+.375f*u*u*u);
                d=t*t*(t-u)*.125f;
            }
            public byte Read(byte[] data,int offset,int stride)
            {
                int first=data[offset+i*stride],second=data[offset+j*stride];
                int third=data[offset+k*stride],last=data[offset+l*stride];
                if(first==second&&first==third&&first==last)return (byte)first;
                return (byte)Math.Clamp((int)(a*first+b*second+c*third+d*last+.5f),0,255);
            }
        }

        static void Basins(WorldAtlas atlas,byte[] field,ParallelOptions workers)
        {
            var mask=new byte[N*N];
            for(int i=0;i<mask.Length;i++)
                if(atlas.Water[i]==1||atlas.Water[i]==2||atlas.ValleyTrunk!=null&&atlas.ValleyTrunk[i])
                    mask[i]=255;
            // Remove cell-sized steps before upsampling a coastline or the
            // broad valley river. Keep the original support of small ponds.
            var broad=new byte[mask.Length];
            Parallel.For(0,N,workers,z=>
            {
                for(int x=0,i=z*N;x<N;x++,i++)
                {
                    if(atlas.Water[i]==2){broad[i]=255;continue;}
                    int left=Math.Max(0,x-1),right=Math.Min(N-1,x+1);
                    int low=Math.Max(0,z-1)*N,mid=z*N,high=Math.Min(N-1,z+1)*N;
                    int corners=mask[low+left]+mask[low+right]+mask[high+left]+mask[high+right];
                    int sides=mask[low+x]+mask[high+x]+mask[mid+left]+mask[mid+right];
                    broad[i]=(byte)((corners+2*sides+4*mask[i]+8)/16);
                }
            });
            var filters=new Filter[Resolution];
            for(int x=0;x<Resolution;x++)filters[x]=new Filter(x);
            var rows=new byte[Resolution*N];
            Parallel.For(0,N,workers,z=>
            {
                for(int x=0;x<Resolution;x++)
                    rows[z*Resolution+x]=filters[x].Read(broad,z*N,1);
            });
            // Convert coverage to an approximate signed distance with unit
            // slope at the shore. A small bias keeps diagonal inlets open.
            var distance=new byte[256];
            for(int i=0;i<256;i++)
            {
                float t=(i-125)/255f;
                distance[i]=(byte)Math.Clamp((int)(128.5f+128*t*(1.85f+1.5f*t*t)),0,255);
            }
            Parallel.For(0,Resolution,workers,z=>
            {
                Filter f=filters[z];
                for(int x=0,i=z*Resolution;x<Resolution;x++,i++)
                    field[i]=distance[f.Read(rows,x,Resolution)];
            });
        }

        internal static float Sample(byte[] field,double x,double z)
        {
            x=Math.Clamp(x,0,Resolution-1);z=Math.Clamp(z,0,Resolution-1);
            int col=Math.Min((int)x,Resolution-2),row=Math.Min((int)z,Resolution-2);
            int i=row*Resolution+col;
            float u=(float)(x-col),v=(float)(z-row);
            float low=field[i]+(field[i+1]-field[i])*u;
            float high=field[i+Resolution]+(field[i+Resolution+1]-field[i+Resolution])*u;
            return low+(high-low)*v;
        }

        // Bilinear interpolation still leaves small corners where the bank
        // crosses a texel. Match CountyShore in SurfaceSampling.cginc on both
        // sides of every tile edge, including the outer rim of the map.
        readonly struct Spline
        {
            readonly int i,j,k,l;
            readonly float a,b,c,d;
            public Spline(double p,int stride)
            {
                int cell=(int)Math.Floor(p);
                float t=(float)(p-cell),u=1-t;
                i=Math.Max(0,cell-1)*stride;j=Math.Max(0,cell)*stride;
                k=Math.Min(Resolution-1,cell+1)*stride;l=Math.Min(Resolution-1,cell+2)*stride;
                a=u*u*u/6;b=(4-6*t*t+3*t*t*t)/6;
                d=t*t*t/6;c=1-a-b-d;
            }
            float Row(byte[] data,int start)=>
                a*data[start+i]+b*data[start+j]+c*data[start+k]+d*data[start+l];
            public float Read(byte[] data,Spline x)=>
                a*x.Row(data,i)+b*x.Row(data,j)+c*x.Row(data,k)+d*x.Row(data,l);
        }

        public float Signed(double x,double z)
        {
            float margin=MainBank(x,z);
#if COUNTY_UNREAL
            // Preserve distance for search and ranking. The wet/dry decision
            // comes from the physical channel even below raster resolution.
            if(lab!=null && lab.IsWet(x,z)!=(margin>=0))
                return margin>=0?-.001f:.001f;
#endif
            if(Streams!=null&&Streams.Sample(x,z,out var creek))
                margin=Math.Max(margin,creek.Margin/(float)CellSize);
            return margin;
        }

        internal float MainBank(double x,double z)
        {
            var row=new Spline(Math.Clamp(z,0,extent)*texelsPerMetre-.5,Resolution);
            var col=new Spline(Math.Clamp(x,0,extent)*texelsPerMetre-.5,1);
            return (row.Read(Distance,col)-128)/128f;
        }

        // Downsample area, not signed distance. Thin channels can still
        // cover a fraction of an overview pixel even when its centre is dry.
        public byte Coverage(int i)
        {
            int start=(i/N*Resolution+i%N)*4;
            if(Distance[start]==0||Distance[start]==255)
            {
                byte s=Distance[start];
                if(Distance[start+3]==s&&Distance[start+3*Resolution]==s&&Distance[start+3*Resolution+3]==s)return s;
            }
            int sum=0;
            for(int j=start;j<start+4*Resolution;j+=Resolution)
                for(int k=j;k<j+4;k++)sum+=Math.Clamp(128+(Distance[k]-128)*8,0,255);
            return (byte)((sum+8)/16);
        }
    }
}
