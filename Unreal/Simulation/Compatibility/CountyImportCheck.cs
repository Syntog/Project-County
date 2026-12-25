// dotnet run --project CountyImportCheck.csproj -c Release -- [--classic] <Unity .county file> [...]
// By default only a disposable copy reaches the controller. With --classic the controller
// also reads the original through the game's opt-in Unity Classic listing.
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ProjectCounty.Foundation;

bool classic=args.Length>0&&args[0]=="--classic";
if(classic)args=args[1..];
if(args.Length==0)
{
    Console.Error.WriteLine("Supply one or more Unity .county paths.");
    return 2;
}
int failures=0;
foreach(string path in args)
{
    try { Verify(path,classic); }
    catch(Exception e)
    {
        Console.Error.WriteLine($"FAIL {Path.GetFileName(path)} | {e.Message}");
        failures++;
    }
}
return failures==0?0:1;

static void Require(bool valid,string message)
{
    if(!valid)throw new InvalidDataException(message);
}

static void Verify(string path,bool classic)
{
    Require(Path.GetExtension(path).Equals(".county",StringComparison.OrdinalIgnoreCase),"Expected a .county archive.");
    if(classic)
    {
        string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "AppData","LocalLow","Project County","Project County Terrain Workshop","SaveGames");
        Require(string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),dir,StringComparison.OrdinalIgnoreCase),
            "Classic checks require an original in the Unity SaveGames folder.");
    }
    using var source=File.OpenRead(path);
    byte[] before=SHA256.HashData(source);
    var temp=Directory.CreateTempSubdirectory("MilCaminos-Import-");
    try
    {
        string folder=temp.CreateSubdirectory("Import").FullName;
        string copy=Path.Combine(folder,"Test.county");
        source.Position=0;
        using(var writer=File.Create(copy))source.CopyTo(writer);
        using var player=new CountyController();
        Snapshot Send(string action,string name="",bool ok=true,double dt=0)
        {
            var state=player.Handle(new Order{action=action,name=name,saveRoot=temp.FullName,grid=65,dt=dt,value=1});
            Require(state.ok==ok,$"{action} | {state.status}");
            return state;
        }
        const string unity="Unity: Test.county";
        string entry=unity;
        if(classic)
        {
            entry="Classic: "+Path.GetFileName(path);
            Require(!Send("refresh").saves.Contains(entry),"Originals must be hidden at startup.");
            Send("load",entry,false);
            Require(Send("unitysaves").saves.Contains(entry),"Original missing after opt-in.");
        }
        var imported=Send("load",entry);
        Require(imported.saves.Contains(unity)&&imported.heights.Length==65*65,"No import or terrain in player snapshot.");
        Send("save",entry,false);
        if(classic)
        {
            Require(!Send("unitysaves").saves.Contains(entry),"Original remained visible after opt-out.");
            Send("load",entry,false);
        }
        foreach(bool unknown in new[]{true,false})
        {
            // Exercise both a foreign build and an approved header attached to
            // another build's map, using a disposable copy for each attempt.
            string invalid=Path.Combine(folder,"Invalid.county");
            File.Copy(copy,invalid,true);
            using(var zip=ZipFile.Open(invalid,ZipArchiveMode.Update))
            {
                var info=zip.GetEntry("info.json");
                JsonNode header;
                using(var stream=info.Open())header=JsonNode.Parse(stream);
                info.Delete();
                string latest="e3e535d7f92642aa9b5f9e59d8e58f32";
                string other="94dece19b79a4f33bae5a22f22e67951";
                header["format"]=3;
                header["build"]=unknown?"unsupported":(string)header["build"]==latest?other:latest;
                using var writer=zip.CreateEntry("info.json").Open();
                JsonSerializer.Serialize(writer,header);
            }
            var rejected=Send("load","Unity: Invalid.county",false);
            Require(rejected.status.Contains("build",StringComparison.OrdinalIgnoreCase)&&
                rejected.seed==imported.seed&&rejected.roads==imported.roads&&rejected.seconds==imported.seconds,
                "Bad import reached the active county or failed without a build diagnostic.");
        }
        Send("save","Migrated");
        var restored=Send("load","Migrated");
        Require(restored.seed==imported.seed&&restored.extent==imported.extent&&
            restored.roads==imported.roads&&restored.towns==imported.towns&&restored.farms==imported.farms&&
            restored.population==imported.population&&restored.jobs==imported.jobs,"Migrated settlement statistics changed.");
        Require(restored.seconds==imported.seconds&&restored.cx==imported.cx&&restored.cy==imported.cy&&
            restored.yaw==imported.yaw&&restored.pitch==imported.pitch&&restored.span==imported.span&&
            restored.heights.SequenceEqual(imported.heights),"Migrated camera, clock or terrain changed.");
        string migrated=Directory.GetFiles(Path.Combine(temp.FullName,"SaveGames"),"Migrated - *.county").Single();
        CompareArchives(copy,migrated);
        var tick=Send("tick",dt:1);
        Require(tick.seconds>restored.seconds,"The imported simulation did not advance.");
        using var check=File.OpenRead(copy);
        Require(before.SequenceEqual(SHA256.HashData(check)),"The import archive changed.");
        source.Position=0;
        Require(before.SequenceEqual(SHA256.HashData(source)),"The original archive changed.");
        Console.WriteLine($"PASS {Path.GetFileName(path)} | {restored.seed} | {restored.roads} roads, {restored.farms} farms, "+
            $"{restored.towns} towns, {restored.population} residents, {restored.jobs} jobs. Sources unchanged.");
    }
    finally { temp.Delete(true); }
}

static void CompareArchives(string source,string target)
{
    using var input=ZipFile.OpenRead(source);
    using var output=ZipFile.OpenRead(target);
    static JsonDocument Map(ZipArchive zip)
    {
        using var stream=zip.GetEntry("map.json").Open();
        return JsonDocument.Parse(stream);
    }
    using var mapIn=Map(input);
    using var mapOut=Map(output);
    var oldMap=mapIn.RootElement;
    var newMap=mapOut.RootElement;
    // Generated jurisdictions are recovered from the exact world recipe.
    // View toggles and simulation speed are controlled by the new interface.
    foreach(var part in oldMap.EnumerateObject())
    {
        if(part.Name is "game" or "build" or "jurisdictions" or "water")continue;
        Compare(part.Value,newMap.GetProperty(part.Name),part.Name);
    }
    Compare(oldMap.GetProperty("game").GetProperty("seconds"),newMap.GetProperty("game").GetProperty("seconds"),"clock");
    static Dictionary<(int,int),float[]> Tiles(ZipArchive zip)
    {
        using var stream=zip.GetEntry("water.bin").Open();
        using var reader=new BinaryReader(stream);
        int count=reader.ReadInt32();
        var tiles=new Dictionary<(int,int),float[]>();
        for(int i=0;i<count;i++)
        {
            var key=(reader.ReadInt32(),reader.ReadInt32());
            byte[] values=reader.ReadBytes(2*WaterFlow.Count*sizeof(float));
            var samples=new float[2*WaterFlow.Count];
            Buffer.BlockCopy(values,0,samples,0,values.Length);
            tiles.Add(key,samples);
        }
        return tiles;
    }
    var a=Tiles(input);
    var b=Tiles(output);
    Require(a.Count==b.Count,"Water tile count changed.");
    foreach(int first in new[]{0,WaterFlow.Count})
    {
        double largest=0;
        foreach(var (key,values) in a)
        {
            var after=b[key];
            for(int i=first;i<first+WaterFlow.Count;i++)
            {
                largest=Math.Max(largest,Math.Abs((double)after[i]-values[i]));
            }
        }
        // The solver resamples the procedural bed. Allow one millimetre for
        // floating-point differences between the Mono and .NET math libraries.
        string kind=first==0?"Bed":"Depth";
        Console.WriteLine($"{kind} | {a.Count} tiles | maximum change {largest*1000:F4} mm.");
        Require(largest<=0.001,kind+" changed more than 1 mm during import.");
    }
}

static void Compare(JsonElement a,JsonElement b,string path)
{
    if(a.ValueKind==JsonValueKind.Array&&a.GetArrayLength()==0&&b.ValueKind==JsonValueKind.Null)return;
    Require(a.ValueKind==b.ValueKind,"Type changed at "+path);
    switch(a.ValueKind)
    {
        case JsonValueKind.Array:
            Require(a.GetArrayLength()==b.GetArrayLength(),"Length changed at "+path);
            int i=0;
            foreach(var original in a.EnumerateArray())Compare(original,b[i++],path+"[]");
            break;
        case JsonValueKind.Object:
            foreach(var property in a.EnumerateObject())
                Compare(property.Value,b.GetProperty(property.Name),path+"."+property.Name);
            break;
        case JsonValueKind.Number:
            // Unity's JSON formatter emits expanded single precision values.
            double originalValue=a.GetDouble();
            bool wasSingle=Math.Abs(originalValue-a.GetSingle())<=Math.Abs(Math.BitIncrement(originalValue)-originalValue);
            Require(originalValue==b.GetDouble()||wasSingle&&a.GetSingle()==b.GetSingle(),"Number changed at "+path);
            break;
        case JsonValueKind.String:
            Require(a.GetString()==b.GetString(),"Text changed at "+path);
            break;
    }
}
