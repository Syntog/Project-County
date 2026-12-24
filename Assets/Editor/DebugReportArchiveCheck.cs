using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ProjectCounty.Foundation;
using UnityEditor;
using UnityEngine;

public static class DebugReportArchiveCheck
{
    [MenuItem("Project County/Verify Debug Report Archive")]
    public static void Verify()
    {
        string root=Path.Combine(Path.GetTempPath(),"County-report-check-"+Guid.NewGuid().ToString("N"));
        var build=new CaptureBuild{id=new string('c',40),title="Debug report feature",releasedAt="2026-12-06T16:45:00Z"};
        var files=new Dictionary<string,byte[]>{
            ["screenshot.png"]=new byte[]{137,80,78,71},
            ["diagnostic.png"]=new byte[]{137,80,78,71},
            ["report.json"]=Encoding.UTF8.GetBytes("{\"schemaVersion\":"+BuildCaptureArchive.DebugSchemaVersion+"}"),
            ["player-log.txt"]=Encoding.UTF8.GetBytes("Terrain edit completed"),
            ["block-lab.json"]=Encoding.UTF8.GetBytes("{\"schemaVersion\":1}"),
            ["city-roads.json"]=Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"cities\":[]}"),
            ["city-development.json"]=Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"cities\":[]}"),
            ["note.txt"]=Encoding.UTF8.GetBytes("Lowered the coast and rotated the camera.")
        };
        try
        {
            string location=BuildCaptureArchive.ResolveDocumentsPath(root);
            string first=Task.Run(()=>BuildCaptureArchive.SaveDebug(build,files,location)).GetAwaiter().GetResult();
            string second=Task.Run(()=>BuildCaptureArchive.SaveDebug(build,files,location)).GetAwaiter().GetResult();
            Require(first!=second&&Path.GetDirectoryName(first)==Path.GetDirectoryName(second),"Report filenames or build folders are inconsistent.");
            Require(Path.GetExtension(first)==".zip"&&
                Path.GetDirectoryName(first)==Path.Combine(root,"Project County Debug Captures","ccccccc - Debug report feature"),
                "The ZIP was saved outside its per-build debug folder.");
            using(var stream=File.OpenRead(first))
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))
            {
                Require(zip.Entries.Count==files.Count,"Debug ZIP included unexpected files.");
                foreach(var item in files)
                {
                    var entry=zip.GetEntry(item.Key);
                    Require(entry!=null,"Debug ZIP dropped "+item.Key);
                    using var contents=entry.Open();
                    using var buffer=new MemoryStream();
                    contents.CopyTo(buffer);
                    Require(item.Value.SequenceEqual(buffer.ToArray()),"Debug ZIP altered "+item.Key);
                }
            }

            var unsafeArchive=new Dictionary<string,byte[]>(files){["../outside.txt"]=new byte[]{7}};
            RequireInvalid(()=>BuildCaptureArchive.SaveDebug(build,unsafeArchive,location));
            var unsupportedVersion=new Dictionary<string,byte[]>(files){["report.json"]=Encoding.UTF8.GetBytes("{\"schemaVersion\":0}")};
            RequireInvalid(()=>BuildCaptureArchive.SaveDebug(build,unsupportedVersion,location));
            Require(Directory.GetFiles(root,"*.zip",SearchOption.AllDirectories).Length==2&&
                Directory.GetFiles(root,"*.tmp",SearchOption.AllDirectories).Length==0,"Invalid exports left a partial archive.");

            const string log="Guest 100.86.12.1:7777 and [2001:db8::abcd]:7777 checked https://example.test/invite/private-token\n"+
                "Path \"C:\\Users\\Jane Doe\\Documents\\town.json\"\n"+
                "Player Jane Doe sent edit; Authorization: Bearer demo-credential\nPosition 800.25, 44.65; time 14:06:12; shader CountyWater";
            string cleaned=DebugReportPrivacy.Redact(log,"Jane Doe");
            foreach(string secret in new[]{"100.86.12.1","2001:db8::abcd","example.test","private-token","Jane Doe","town.json","demo-credential"})
                Require(!cleaned.Contains(secret),"Debug log retained private text: "+secret);
            Require(cleaned.Contains("800.25, 44.65")&&cleaned.Contains("14:06:12")&&cleaned.Contains("CountyWater"),
                "Debug log redaction removed diagnostic coordinates, time, or shader details.");
        }
        finally {if(Directory.Exists(root))Directory.Delete(root,true);}
        Debug.Log("Debug report archive passed: versioned ZIP, same-build paths, worker export, validation and redaction.");
    }

    static void RequireInvalid(Action operation)
    {
        try {operation();}
        catch(InvalidDataException){return;}
        throw new InvalidOperationException("A malformed debug archive was accepted.");
    }

    static void Require(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException(message);
    }
}
