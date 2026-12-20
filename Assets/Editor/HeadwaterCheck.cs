using System;
using System.Collections.Generic;
using ProjectCounty.Foundation;
using UnityEngine;

public static class HeadwaterCheck
{
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Headwaters: "+message);
    }

    public static uint Fingerprint(HeadwaterNetwork streams,float scale=1)
    {
        uint hash=2166136261u;
        void Add(float value)=>hash=unchecked((hash^(uint)BitConverter.SingleToInt32Bits(value))*16777619u);
        for(int i=0;i<streams.Count;i++)
        {
            var s=streams[i];
            Add(s.X0*scale);Add(s.Z0*scale);Add(s.R0*scale);Add(s.H0);
            Add(s.X1*scale);Add(s.Z1*scale);Add(s.R1*scale);Add(s.H1);
        }
        return hash;
    }

    public static void CompareScale(HeadwaterNetwork old,HeadwaterNetwork current)
    {
        // Only horizontal coordinates and channel widths halve. Heights stay in metres.
        Require(current.CellSize*2==old.CellSize&&current.Count==old.Count&&current.Count>0&&
            Fingerprint(current,2)==Fingerprint(old),"stream positions, widths or water levels changed with scale");
    }

    public static void VerifyDenseMountains(int version=WorldRecipe.CurrentVersion)
    {
        var world=GeneratedWorld.Generate(new WorldRecipe{version=version,type="MT",rivers=100,hills=100});
        var streams=world.Shores.Streams;
        // The GPU index is stored in a 32-bit float. Stay within its integer precision.
        Require(streams.ReferenceCount<(1<<24),"stream bins exceed texture addressing precision");
        Require(streams.Forks>streams.Sources.Length,"lost mountain tributaries");
        for(int i=0;i<streams.Count;i+=37)
        {
            var s=streams[i];
            Require(s.H0>=s.H1&&s.R1>=s.R0,"mountain channel runs uphill or narrows");
        }
        Debug.Log($"Maximum Hills and Rivers test passed with {streams.Springs} springs and {streams.ReferenceCount} stream references.");
    }

    public static void Verify(GeneratedWorld world)
    {
        var streams=world.Shores.Streams;
        Require(streams!=null&&streams.Sources.Length>0,"no catchments");
        Require(streams.CellSize==world.CellSize,"stream index has the wrong pitch");
        uint hash=Fingerprint(streams,world.Recipe.version>=7?2:1);
        Require(hash==0xb11e337cu,"PCW4 stream fingerprint changed to "+hash.ToString("X8"));
        Debug.Log($"Headwaters {streams.Sources.Length} roots, {streams.Forks} forks, {streams.Springs} springs, "+
            $"{streams.Count} segments, fingerprint {hash:X8}");
        Require(streams.Forks>streams.Sources.Length*2&&streams.Springs>streams.Forks,"missing branch generations");
        var map=new TerrainMap(world:world);
        var inflow=new HashSet<(float,float)>();
        for(int i=0;i<streams.Count;i++)
        {
            var s=streams[i];
            Require(s.R0>=0&&s.R1>=s.R0,"channel narrows downstream");
            Require(s.H0>=s.H1,"uphill section");
            inflow.Add((s.X1,s.Z1));
            if(i%71!=0)continue;
            double x=(s.X0+s.X1)*.5,z=(s.Z0+s.Z1)*.5;
            Require(world.Shores.Signed(x,z)>=0&&map.WaterKind(x,z)!=0,"gap on a creek");
            Require(world.Fertility(x,z)<0&&world.Height(x,z)<map.WaterLevel(x,z),"exposed creek bed");
        }
        for(int i=0;i<streams.Count;i++)
        {
            var s=streams[i];
            if(s.R0>0)Require(inflow.Contains((s.X0,s.Z0)),"untapered source");
        }
    }
}
