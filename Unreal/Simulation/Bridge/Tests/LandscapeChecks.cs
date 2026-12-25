#if COUNTY_BRIDGE_TESTS
using System.Buffers.Binary;
using System.Text.Json;
using ProjectCounty.Foundation;

internal static class LandscapeChecks
{
    const int Side=505,Mid=252;
    internal static void Run(CountyController player,string root,Snapshot starter)
    {
        static void Check(bool valid,string issue)
        {
            if(!valid)throw new InvalidOperationException("Landscape export: "+issue);
        }
        Snapshot Send(Order order,bool ok=true)
        {
            if(order.grid==0)order.grid=starter.grid;
            var result=player.Handle(order);
            Check(result.ok==ok,order.action+" "+result.status);
            Check(result.seconds==starter.seconds&&result.population==starter.population&&
                result.cx==starter.cx&&result.cy==starter.cy&&result.span==starter.span&&
                result.saves.SequenceEqual(starter.saves),"changed the live county or save list");
            return result;
        }
        string folder=Path.Combine(root,"Landscapes");
        // A regular file occupying the destination must survive a failed export.
        using(var blocker=new FileStream(folder,FileMode.CreateNew,FileAccess.Write))blocker.WriteByte(93);
        Send(new(){action="heightmap"},false);
        Check(File.ReadAllBytes(folder).SequenceEqual(new byte[]{93}),"overwrote blocked destination");
        File.Delete(folder);

        var paths=new HashSet<string>();
        (byte[] raw,double brush) Export()
        {
            // Deliberately request the normal low-resolution viewport. Compare
            // each exported sample against an independent native-resolution read.
            Send(new(){action="heightmap"});
            var created=Directory.GetDirectories(folder).Where(path=>!paths.Contains(path)).Single();
            paths.Add(created);
            Check(!created.EndsWith(".partial")&&Directory.GetFiles(created).Length==2,"incomplete export");
            byte[] raw=File.ReadAllBytes(Path.Combine(created,"Terrain.r16"));
            Check(raw.Length==Side*Side*2,"unexpected byte count");
            using var metadata=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(created,"Terrain.json")));
            var info=metadata.RootElement;
            double Read(string key)=>info.GetProperty(key).GetDouble();
            Check(Read("width")==Side&&Read("height")==Side&&
                info.GetProperty("orientation").GetString()=="North first"&&
                info.GetProperty("byteOrder").GetString()=="little","format metadata");
            Check(info.GetProperty("world").GetString()==starter.seed&&Read("centerEast")==starter.cx&&
                Read("centerNorth")==starter.cy&&Read("spanMetres")==starter.span,"bounds or seed changed");
            Check(Math.Abs(Read("xyScale")*(Side-1)/100-starter.span)<1e-7,"horizontal scale");
            double origin=Read("zOffset")/100,unit=Read("zScale")/12800;
            var actual=Send(new(){action="view",grid=Side});
            double low=actual.heights.Min(),high=actual.heights.Max();
            Check(Math.Abs(Read("minMetres")-low)<.0001&&Math.Abs(Read("maxMetres")-high)<.0001&&
                Math.Abs(origin-(low+high)*.5)<.0001&&Math.Abs(unit-Math.Max(.001,(high-low)/62000))<1e-8,"vertical scale");
            double Sample(int x,int row)=>origin+
                (BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(2*(row*Side+x),2))-32768)*unit;
            for(int row=0;row<Side;row++)
            for(int x=0;x<Side;x++)
                if(Math.Abs(Sample(x,row)-actual.heights[(Side-1-row)*Side+x])>unit*.5+.00002)
                    throw new InvalidOperationException($"Landscape export mismatch at x={x}, north-first row={row}");
            return (raw,Sample(Mid+38,Mid+70));
        }
        var first=Export();
        double step=starter.span/(Side-1);
        Send(new(){action="raise",x=starter.cx+38*step,y=starter.cy-70*step,radius=70});
        var raised=Export();
        Check(raised.brush>first.brush+.01,"asymmetric sculpt missing at expected position");
        Send(new(){action="undo"});
        var restored=Export();
        Check(first.raw.SequenceEqual(restored.raw),"undo did not restore the height field");
        Check(paths.Count==3&&Directory.GetDirectories(folder).Length==3,"overwrote an earlier export");
        Check(Send(new(){action="view"}).heights.SequenceEqual(starter.heights),"changed the original terrain");
        Console.WriteLine("Landscape exports passed 505 x 505 north-first R16 checks, brush edits, undo and failed output.");
    }
}
#endif
