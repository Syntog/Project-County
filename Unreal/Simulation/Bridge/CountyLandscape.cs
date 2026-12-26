using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // Export physical ground from the simulation, including brush edits, rather
    // than enlarging the visible LOD. Landscape uses 8 x 8 components of 63 quads.
    void ExportLandscape(Snapshot result)
    {
        Require(!Session.IsGuest&&!Session.IsHost,"Disconnect before exporting a landscape.");
        const int side=505;
        double span=Math.Clamp(game.Span,28,Map.ExtentMetres),half=span*.5;
        double east=Math.Clamp(game.Focus.X,half,Map.ExtentMetres-half);
        double north=Math.Clamp(game.Focus.Z,half,Map.ExtentMetres-half);
        double spacing=span/(side-1);
        float min=float.MaxValue,max=float.MinValue;
        var heights=new float[side*side];
        var samples=new Dictionary<long,float>(TerrainMap.SampleKeys);
        for(int y=0;y<side;y++)
        {
            // At regional scale distant rows can have no samples in common.
            if(samples.Count>131072)samples.Clear();
            for(int x=0;x<side;x++)
            {
                var p=Bound(new(east+(x-252)*spacing,north+(252-y)*spacing));
                float h=Map.Height(p,samples);
                Require(float.IsFinite(h),"Terrain contains an invalid elevation.");
                heights[y*side+x]=h;
            }
        }
        RefineRoadGrades(heights,side,new Window(east-half,north-half,east+half,north+half),spacing,northFirst:true);
        foreach(float h in heights){min=Math.Min(h,min);max=Math.Max(h,max);}
        // Mid-gray is the actor origin. One unit of Landscape height at
        // ScaleZ=1 is 1/128 cm. Reserve a little headroom for editor sculpting.
        double center=(min+max)*.5;
        double unit=Math.Max(.001,(max-min)/62000.0);
        string root=Path.Combine(Path.GetDirectoryName(saves.Folder),"Landscapes");
        Directory.CreateDirectory(root);
        Require(PlainDirectory(new DirectoryInfo(root)),"Landscape directory unavailable.");
        string id="County_"+Guid.NewGuid().ToString("N");
        string output=Path.Combine(root,id);
        string pending=output+".partial";
        Directory.CreateDirectory(pending);
        string data=Path.Combine(pending,"Terrain.r16"),info=Path.Combine(pending,"Terrain.json");
        try
        {
            using(var writer=new BinaryWriter(new FileStream(data,FileMode.CreateNew,FileAccess.Write,FileShare.None)))
                foreach(float h in heights)
                    writer.Write((ushort)Math.Clamp((int)Math.Round((h-center)/unit)+32768,0,65535));
            var metadata=new {
                width=side,height=side,orientation="North first",byteOrder="little",
                world=Map.World?.Recipe.Code??"Cedar Coast",centerEast=east,centerNorth=north,spanMetres=span,
                minMetres=min,maxMetres=max,xyScale=spacing*100,zScale=unit*12800,zOffset=center*100
            };
            using(var stream=new FileStream(info,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                JsonSerializer.Serialize(stream,metadata,new JsonSerializerOptions{WriteIndented=true});
            Directory.Move(pending,output);
        }
        catch
        {
            File.Delete(data);File.Delete(info);
            if(Directory.Exists(pending))Directory.Delete(pending);
            throw;
        }
        result.status=$"Exported {side} x {side} Landscape | {span/1000:N2} km | {min:N1} to {max:N1} m. Select Open exports.";
    }
}
