using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using ProjectCounty.Foundation;

internal static class AlpineChecks
{
    public const string Seed="PCW20-MT-360183-50-50-50-50-A085067050050050050050";
    public const int Side=505,East=132000,North=232000,Width=10000;
    // Pin both assets to the original unedited Shipping heightmap export.
    public const string HeightDigest="524237901448466D1E2D8D575D694C4936D3DA9BA38551B489E1B6281BB1187A";
    const string SettingsDigest="F624AFE6D98052F969602E414C7B318CCCD3C1906F6F2C2F9B812311C6474746";

    static void Require(bool condition,string message)
    {
        if(!condition)throw new InvalidDataException(message);
    }

    public static void Validate(string folder,Snapshot? view=null)
    {
        var data=File.ReadAllBytes(Path.Combine(folder,"Terrain.r16"));
        var meta=File.ReadAllBytes(Path.Combine(folder,"Terrain.json"));
        Require(data.Length==Side*Side*2,"Unexpected Terrain.r16 size.");
        Require(Convert.ToHexString(SHA256.HashData(data))==HeightDigest,"Height data differs from the approved Alpine Pass.");
        Require(Convert.ToHexString(SHA256.HashData(meta))==SettingsDigest,"Landscape settings differ from the approved Alpine Pass.");
        using var json=JsonDocument.Parse(meta);
        var info=json.RootElement;
        double Number(string key)=>info.GetProperty(key).GetDouble();
        Require(Number("width")==Side&&Number("height")==Side&&
            Number("centerEast")==East&&Number("centerNorth")==North&&Number("spanMetres")==Width&&
            info.GetProperty("world").GetString()==Seed&&info.GetProperty("orientation").GetString()=="North first"&&
            info.GetProperty("byteOrder").GetString()=="little","Unexpected map extent, seed or orientation.");
        double unit=Number("zScale")/12800,origin=Number("zOffset")/100;
        Require(Math.Abs(Number("xyScale")*(Side-1)/100-Width)<1e-7&&unit>0,"Invalid scale.");
        if(view==null)return;
        Require(view.cx==East&&view.cy==North&&view.span==Width&&view.grid==Side,"Unexpected sampled region.");
        double maxError=0;
        for(int row=0;row<Side;row++)
        for(int x=0;x<Side;x++)
        {
            int sample=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan((row*Side+x)*2,2));
            double decoded=origin+(sample-32768)*unit;
            double model=view.heights[(Side-1-row)*Side+x];
            maxError=Math.Max(maxError,Math.Abs(decoded-model));
        }
        Require(maxError<=unit*.5+.001,"Height conversion exceeds R16 precision.");
        Console.WriteLine($"Verified {Side*Side} north-first samples. Maximum quantization error {maxError:F5} m.");
    }

    public static void Compare(string generated,string reference)
    {
        foreach(string name in new[]{"Terrain.r16","Terrain.json"})
        {
            var actual=File.ReadAllBytes(Path.Combine(generated,name));
            var prior=Path.Combine(reference,name);
            Require(new FileInfo(prior).Length==actual.Length&&actual.SequenceEqual(File.ReadAllBytes(prior)),
                $"'{prior}' differs from newly generated {name}.");
        }
        Console.WriteLine($"Both files are byte-identical to {reference}.");
    }
}
