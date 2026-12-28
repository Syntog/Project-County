using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // The renderer receives fresh shape lists and immutable tile arrays. Keep
    // those exact frames instead of issuing edits a second time to a live map.
    readonly List<(Snapshot Frame,string Action,long Bytes)> history=new();
    int reviewIndex=-1;
    long historyBytes;
    bool recording;
    Snapshot live;

    void ResetRecording()
    {
        recording=false;
        history.Clear();
        historyBytes=0;
    }

    void RecordFrame(Snapshot frame,string action)
    {
        const long budget=48L<<20;
        long bytes=2048L+(frame.grid*frame.grid+frame.horizonHeights.Length)*12L+
            (frame.labSurface.Length+frame.labHorizon.Length+frame.analysis.Length)*4L+
            frame.horizonGroves.Length*4L+frame.shapes.Count*144L+(frame.riverDisplay?.Length??0)*4L;
        if(bytes>budget)return;
        while(history.Count>=180||historyBytes+bytes>budget)
        {
            historyBytes-=history[0].Bytes;
            history.RemoveAt(0);
        }
        history.Add((frame,action,bytes));
        historyBytes+=bytes;
    }

    Snapshot Review(Order order,string action)
    {
        if(reviewIndex<0)
        {
            if(game==null||history.Count==0||Session.IsGuest||Session.IsHost)
            {
                var failure=new Snapshot{ok=false,status="Start a recording in an offline county first."};
                if(game!=null)Capture(failure,order);
                return failure;
            }
            recording=false;
            live=new Snapshot{status="Back in your live county. Press Space to resume."};
            Capture(live,order);
            reviewIndex=0;
        }
        else if(action=="live")
        {
            var restored=live;
            live=null;
            reviewIndex=-1;
            return restored;
        }
        else if(action=="step")
        {
            int shift=order.value<0?-1:1;
            reviewIndex=order.kind=="start"?0:order.kind=="end"?history.Count-1:
                Math.Clamp(reviewIndex+shift,0,history.Count-1);
        }
        else return history[reviewIndex].Frame.WithStatus("Leave replay before editing the live county.",false);
        var item=history[reviewIndex];
        return item.Frame.WithStatus($"Replay {reviewIndex+1}/{history.Count}   |   {item.Action}   |   {item.Frame.seconds:F1} s");
    }

    void WriteReport(Order order,Snapshot response)
    {
        Require(!Session.IsGuest,"Ask the host to capture a report.");
        Require(Guid.TryParseExact(order.kind,"N",out _),"Invalid report identifier.");
        var folder=new DirectoryInfo(Path.Combine(Path.GetDirectoryName(saves.Folder),"Reports",order.kind));
        Require(PlainDirectory(folder),"Capture folder unavailable.");
        string FileInCapture(string name)=>Path.Combine(folder.FullName,name);
        var attachments=new[]{"screenshot.png","diagnostic.png","frames.csv","workshop.txt"};
        foreach(string name in attachments)
        {
            var file=new FileInfo(FileInCapture(name));
            Require(file.Exists&&file.Length is >0 and <=134217728&&(file.Attributes&FileAttributes.ReparsePoint)==0,
                "Missing or invalid capture attachment.");
        }
        string target=FileInCapture("CountyReport.zip");
        string temp=FileInCapture("Writing-"+Guid.NewGuid().ToString("N")+".tmp");
        bool include=order.value==1;
        var meta=new {
            schemaVersion=1,engine="Unreal",capturedAt=DateTimeOffset.UtcNow,
            mapId=Map.World?.Recipe.Code??"Cedar Coast",focusX=game.Focus.X,focusZ=game.Focus.Z,
            range=game.Span,heading=game.Yaw,pitch=game.Pitch,simulatedSeconds=game.Seconds,
            brushRadius=order.radius,overlay=order.overlay,includeMap=include,note=order.name??"",
            roads=Map.Roads.Roads.Count,farms=Map.Farms.Farms.Count,towns=Map.Towns.Towns.Count,
            session=Session.IsHost?"Host":"Offline",
            recentFrames=history.Select(x=>new {action=x.Action,x.Frame.seconds,x.Frame.population,x.Frame.jobs,x.Frame.roads})
        };
        try
        {
            using(var zip=ZipFile.Open(temp,ZipArchiveMode.Create))
            {
                void Write(string name,object value)
                {
                    using var stream=zip.CreateEntry(name).Open();
                    JsonSerializer.Serialize(stream,value,new JsonSerializerOptions{WriteIndented=true});
                }
                Write("report.json",meta);
                if(blockReport!=null&&sourceBlock!=null)
                {
                    var lab=LabReport(new Order{kind=sourceBlock.Face.Key.ToString("X8")});
                    if(lab.ok)
                    {
                        using var entry=zip.CreateEntry("block-lab.json").Open();
                        using var writer=new StreamWriter(entry);
                        writer.Write(lab.detail);
                    }
                }
                Write("city-development.json",Map.Towns.Towns.Values.Select(t=>new {
                    t.Id,stage=t.Stage.ToString(),t.Residents,t.HouseholdCount,t.HouseholdTarget,
                    roads=t.Roads.Count,t.Restricted,t.Claimed,t.Deferred,proposedParcels=t.Proposal?.Length??0
                }));
                foreach(string name in attachments)
                    zip.CreateEntryFromFile(FileInCapture(name),name,name.EndsWith(".png")?CompressionLevel.NoCompression:CompressionLevel.Fastest);
                if(include)
                {
                    var copy=new GameSaves(folder.FullName);
                    Require(!Directory.Exists(copy.Folder),"A snapshot already exists in this capture.");
                    WriteArchive(copy,"Snapshot");
                    string path=copy.List().Single(v=>v.Name=="Snapshot").Path;
                    zip.CreateEntryFromFile(path,"Snapshot.county",CompressionLevel.NoCompression);
                    File.Delete(path);
                    Directory.Delete(copy.Folder);
                }
            }
            File.Move(temp,target);
        }
        finally {File.Delete(temp);}
        response.status="Saved CountyReport.zip in Reports / "+order.kind[..8]+"...  Press F7 to view reports.";
    }
}
