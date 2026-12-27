using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace ProjectCounty.Foundation
{
    // Blittable, shared with CountyLab::Point. Metres east/north, county sea
    // datum, rise/run, and normalized habitat factors. Dry stage may be zero.
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct LabTerrainPoint
    {
        internal readonly float Ground,Stage,Slope,Moisture,Fertility,Cover,FlowX,FlowZ;
        readonly int kind,biome;
        internal readonly uint Banks,Climate;
        internal byte Water=>(byte)kind;
        internal byte Biome=>(byte)biome;
        internal float Surface=>Math.Max(Ground,Stage);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct LabPlant
    {
        internal readonly double East,North;
        internal readonly float Ground,Scale,Spread,Turn;
        internal readonly int Slot;
        internal readonly uint Seed;
    }

    // A handle belongs to the immutable atlas. P/Invoke pins its lifetime for
    // each read, including workers finishing a cancelled preview.
    internal sealed class LabTerrainField : SafeHandleZeroOrMinusOneIsInvalid
    {
        const string Library="CountyTerrainLab";
        const long NativeBytes=144L*1024*1024;
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
        static extern IntPtr CountyLabCreate(int region,int seed,int rivers,int lakes,int hills,int ocean,
            int relief,int ruggedness,int erosion,int moisture,int forest,int wetlands,int coast);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
        static extern void CountyLabDestroy(IntPtr field);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
        static extern int CountyLabPlantRow(LabTerrainField field,int layer,int start,int row,int stride,
            double pitch,float fade,[Out] LabPlant[] sites,int count);
        internal int PlantRow(int layer,int start,int row,int stride,double pitch,float fade,LabPlant[] sites)=>
            CountyLabPlantRow(this,layer,start,row,stride,pitch,fade,sites,sites.Length);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
        static extern float CountyLabHeight(LabTerrainField field,double x,double z,out float stage,out int water);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
        static extern void CountyLabSample(LabTerrainField field,double x,double z,double pitch,out LabTerrainPoint point);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
        static extern void CountyLabRow(LabTerrainField field,double x,double z,double step,double pitch,
            [Out] LabTerrainPoint[] points,int count);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
        static extern void CountyLabChannels(LabTerrainField field,[In,Out] byte[] fieldData,int resolution);

        internal LabTerrainField(WorldRecipe r,int region) : base(true)
        {
            if(Marshal.SizeOf<LabPlant>()!=40)throw new InvalidOperationException("Invalid Terrain Lab planting layout.");
            if(r.ExtentMetres!=402336 || Marshal.SizeOf<LabTerrainPoint>()!=48)
                throw new InvalidOperationException("Invalid Terrain Lab map size or sample layout.");
            SetHandle(CountyLabCreate(region,r.seed,r.rivers,r.lakes,r.hills,r.ocean,
                r.relief,r.ruggedness,r.erosion,r.moisture,r.forest,r.wetlands,r.coast));
            if(IsInvalid)throw new InvalidOperationException("Terrain Lab could not generate the regional survey.");
            GC.AddMemoryPressure(NativeBytes);
        }
        protected override bool ReleaseHandle()
        {
            CountyLabDestroy(handle);
            GC.RemoveMemoryPressure(NativeBytes);
            return true;
        }

        // Roads, terrain edits, farms and water repeatedly ask about the same
        // sites. Keep values local to the worker without retaining old atlases.
        static long nextId;
        readonly long id=Interlocked.Increment(ref nextId);
        struct Entry
        {
            public long Id;
            public double X,Z;
            public bool Full;
            public byte Water;
            public float Ground,Stage;
            public LabTerrainPoint Point;
        }
        [ThreadStatic] static Entry[] cache;
        ref Entry Lookup(double x,double z)
        {
            cache??=new Entry[4096];
            int index=unchecked((x.GetHashCode()*397)^z.GetHashCode());
            index^=(int)((uint)index>>16);
            ref var e=ref cache[index&4095];
            if(e.Id!=id || e.X!=x || e.Z!=z)e=default;
            return ref e;
        }
        internal LabTerrainPoint Sample(double x,double z,double pitch=0)
        {
            if(pitch>0)
            {
                CountyLabSample(this,x,z,pitch,out var coarse);
                return coarse;
            }
            ref var e=ref Lookup(x,z);
            if(!e.Full)
            {
                CountyLabSample(this,x,z,0,out var point);
                e=new Entry{Id=id,X=x,Z=z,Full=true,Point=point,Ground=point.Ground,Stage=point.Stage,Water=point.Water};
            }
            return e.Point;
        }
        internal float Height(double x,double z)=>Bed(x,z).Ground;
        internal bool IsWet(double x,double z)=>Bed(x,z).Water!=0;
        internal float Surface(double x,double z)
        {
            ref var e=ref Bed(x,z);
            return Math.Max(e.Ground,e.Stage);
        }
        internal byte WaterAt(double x,double z,out float level,out float ground)
        {
            ref var e=ref Bed(x,z);
            level=e.Stage;
            ground=e.Ground;
            return e.Water;
        }
        ref Entry Bed(double x,double z)
        {
            ref var e=ref Lookup(x,z);
            if(e.Id!=id)
            {
                float height=CountyLabHeight(this,x,z,out float stage,out int water);
                e=new Entry{Id=id,X=x,Z=z,Ground=height,Stage=stage,Water=(byte)water};
            }
            return ref e;
        }
        internal void SampleRow(double x,double z,double step,double pitch,LabTerrainPoint[] points)=>
            CountyLabRow(this,x,z,step,pitch,points,points.Length);
        internal void DrawChannels(byte[] field)
        {
            const int size=WorldShorelines.Resolution;
            if(field.Length!=size*size)throw new ArgumentException("Invalid bank raster.",nameof(field));
            CountyLabChannels(this,field,size);
        }
    }
}
