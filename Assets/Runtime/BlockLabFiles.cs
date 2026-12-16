using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Clipper2Lib;
using UnityEngine;
using Geometry=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    internal static class BlockLabFiles
    {
        const int Schema=1,MaxBytes=32*1024*1024;
        const string Format="Project County Block Lab";
        internal static string Folder=>
#if COUNTY_CAPTURE_SMOKE
            Path.GetFullPath(Path.Combine(Application.dataPath,"..","..","Block Lab"));
#else
            Path.Combine(BuildCaptureArchive.ResolveDocumentsPath(),Format);
#endif

        // Only this header is read on import. Exported geometry is diagnostic
        // evidence, never input to the simulation or the mesh builder.
        [Serializable] class Header
        {
            public string format,kind,blockKey,savedUtc;
            public int schemaVersion;
            public BlockLabSettings settings;
        }

        [Serializable] sealed class Report : Header
        {
            public string world;
            public CaptureBuild build;
            public string units="Map x/z, dimensions and access coordinates in metres. Heading in degrees. Settings setback in feet.";
            public double blockAcres,occupiedAcres,plannedAcres,availableAcres,isolatedAcres,coveragePercent;
            public int existingLots,proposedLots,invalidLots,missingAccess,outsideLocalTarget;
            public BlockLabDiagnostics diagnostics;
            public FarmRing[] outline,land,farmed,available,isolated;
            public Span[] roads;
            public Lot[] lots;
        }

        [Serializable] sealed class Span
        {
            public int roadId;
            public string type;
            public float from,to,halfWidth;
            public FarmVertex[] centerline;
        }

        [Serializable] sealed class Lot
        {
            public bool proposed,access,invalidShape,roadOverlap,propertyOverlap;
            public double acres;
            public string localAcreage;
            // TownParcel preserves the fitted boundary, frontage, road ID,
            // access point and building dimensions alongside each home.
            public TownHome[] homes;
            public RuralLane[] lanes;
            public FarmRing[] existingLandInBlock;
        }

        internal static string[] List()
        {
            return Directory.CreateDirectory(Folder).EnumerateFiles()
                .Where(f=>IsJson(f.Name)&&(f.Attributes&FileAttributes.ReparsePoint)==0)
                .OrderByDescending(f=>f.LastWriteTimeUtc).ThenBy(f=>f.Name,StringComparer.OrdinalIgnoreCase)
                .Select(f=>f.Name).ToArray();
        }

        internal static string PresetJson(BlockLabSettings settings,string blockKey=null)
        {
            var copy=settings.Copy();
            if(string.IsNullOrEmpty(blockKey))copy.excludedRoads=Array.Empty<int>();
            return JsonUtility.ToJson(new Header{format=Format,schemaVersion=Schema,kind="preset",
                savedUtc=Utc(),settings=copy,blockKey=blockKey},true);
        }

        internal static string ReportJson(BlockLabSettings settings,BlockLabDiagnostics diagnostics,
            BlockDisplay display,TownSimulation.Block block,string world)
        {
            if(block?.Ready!=true||display?.Free==null)
                throw new InvalidOperationException("Wait for the preview to finish.");
            var face=block.Face;
            var report=new Report{
                format=Format,schemaVersion=Schema,kind="report",savedUtc=Utc(),settings=settings,
                blockKey=face.Key.ToString("X8"),world=world,build=CaptureBuild.Current(),diagnostics=diagnostics,
                blockAcres=face.Area,occupiedAcres=display.Used,plannedAcres=display.Reserved,
                coveragePercent=100*(display.Used+display.Reserved)/Math.Max(.0001,face.Area),
                availableAcres=display.Available,isolatedAcres=display.Blocked,existingLots=display.Built,
                proposedLots=block.Lots.Count,invalidLots=display.Issues,missingAccess=display.Missing,
                outsideLocalTarget=display.OutsideTarget,outline=Geometry.Rings(face.Outline),land=Geometry.Rings(face.Land),
                farmed=Geometry.Rings(display.Farmed.Rings),available=Geometry.Rings(display.Free.Rings),
                isolated=display.Isolated.SelectMany(s=>Geometry.Rings(s.Rings)).ToArray(),
                roads=face.Edges.Select(RoadSpan).ToArray(),
                lots=display.Lots.Select(l=>new Lot{
                    proposed=l.Proposed,access=l.Access,acres=l.Area,invalidShape=l.InvalidShape,
                    roadOverlap=l.RoadOverlap,propertyOverlap=l.PropertyOverlap,
                    localAcreage=l.Compliance switch{-1=>"below",0=>"within",1=>"above",_=>"outside city"},
                    homes=l.Rural?.homes??new[]{l.Home},lanes=l.Rural?.lanes,
                    existingLandInBlock=l.Proposed?null:Geometry.Rings(Clipper.Intersect(l.Plot.Rings,face.Land,FillRule.NonZero))
                }).ToArray()
            };
            // Indenting every vertex dominates file size on dense blocks.
            return JsonUtility.ToJson(report,report.lots.Length<512);
        }

        static Span RoadSpan(RoadBlocks.Edge e)
        {
            var path=new Path64();
            e.Append(path);
            var points=new FarmVertex[path.Count+1];
            for(int i=0;i<path.Count;i++)points[i]=new FarmVertex(path[i].X/Geometry.Units,path[i].Y/Geometry.Units);
            points[^1]=new FarmVertex(e.End.Point);
            return new Span{roadId=e.Street.Road.id,type=e.Street.Road.type.ToString(),
                halfWidth=e.Street.Profile.HalfWidth,from=e.From,to=e.To,centerline=points};
        }

        internal static string Save(string name,BlockLabSettings settings,string blockKey=null)=>
            Write("Preset",name,PresetJson(settings,blockKey));

        internal static string Export(string name,BlockLabSettings settings,BlockLabDiagnostics diagnostics,
            BlockDisplay display,TownSimulation.Block block,string world)=>
            Write("Report",name,ReportJson(settings,diagnostics,display,block,world));

        static string Utc()=>DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture);

        static string Write(string prefix,string name,string json)
        {
            if(Encoding.UTF8.GetByteCount(json)>MaxBytes)throw new InvalidDataException("Lab file exceeds 32 MB.");
            name=(name??"").Trim();
            if(name.Length==0)name=DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss",CultureInfo.InvariantCulture);
            if(name.Length>64||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                throw new InvalidDataException("Use a valid file name up to 64 characters.");
            var folder=Directory.CreateDirectory(Folder).FullName;
            var temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                File.WriteAllText(temp,json);
                for(int i=1;i<=999;i++)
                {
                    string filename=prefix+" - "+name+(i==1?"":$" ({i})")+".json";
                    string path=Path.Combine(folder,filename);
                    if(File.Exists(path))continue;
                    File.Move(temp,path);
                    return filename;
                }
                throw new IOException("Choose another name for this file.");
            }
            finally {if(File.Exists(temp))File.Delete(temp);}
        }

        static bool IsJson(string filename)=>!string.IsNullOrEmpty(filename)&&
            filename.IndexOfAny(Path.GetInvalidFileNameChars())<0&&
            Path.GetExtension(filename).Equals(".json",StringComparison.OrdinalIgnoreCase);

        internal static BlockLabSettings Load(string filename,out string blockKey)
        {
            if(!IsJson(filename))throw new InvalidDataException("Choose a JSON file from the Block Lab folder.");
            string path=Path.Combine(Folder,filename);
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("Copy the JSON file into the Block Lab folder.");
            using var file=File.OpenRead(path);
            if(file.Length>MaxBytes)throw new InvalidDataException("Lab file exceeds 32 MB.");
            using var reader=new StreamReader(file);
            return Parse(reader.ReadToEnd(),out blockKey);
        }

        internal static BlockLabSettings Parse(string json,out string blockKey)
        {
            blockKey=null;
            if(string.IsNullOrWhiteSpace(json)||json.Length>MaxBytes||json.IndexOf('\0')>=0)
                throw new InvalidDataException("Use a Block Lab preset or report up to 32 MB.");
            Header data;
            try {data=JsonUtility.FromJson<Header>(json);}
            catch(ArgumentException){throw new InvalidDataException("Cannot read this Block Lab JSON.");}
            if(data?.format!=Format||data.schemaVersion!=Schema||data.kind is not ("preset" or "report"))
                throw new InvalidDataException("Expected a Block Lab v1 preset or report.");
            if(!string.IsNullOrEmpty(data.blockKey))
            {
                if(data.blockKey.Length!=8||!uint.TryParse(data.blockKey,NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture,out uint key))throw new InvalidDataException("Invalid block ID.");
                blockKey=key.ToString("X8");
            }
            else if(data.kind=="report")throw new InvalidDataException("Missing report block ID.");
            var s=data.settings;
            if(s==null||!(s.acres>=.25f&&s.acres<=40&&s.aspect>=.5f&&s.aspect<=6&&
                s.setback>=0&&s.setback<=400&&Ratio(s.variation)&&Ratio(s.setbackVariation)&&Ratio(s.rearChance)))
                throw new InvalidDataException("Missing or out-of-range Block Lab settings.");
            s.excludedRoads??=Array.Empty<int>();
            if(s.excludedRoads.Length>8192||s.excludedRoads.Any(id=>id<=0||id==int.MaxValue)||
                (s.excludedRoads.Length>0&&blockKey==null))
                throw new InvalidDataException("Invalid road choices for this block.");
            return s;

            static bool Ratio(float v)=>v>=0&&v<=1;
        }
    }
}
