#if COUNTY_BRIDGE_TESTS
using System.IO.Compression;
using System.Text.Json;
using ProjectCounty.Foundation;

static class WorkshopChecks
{
    public static void Run(CountyController player,string root,Snapshot initial)
    {
        static void Verify(bool ok,string what)
        {
            if(!ok)throw new InvalidOperationException("Workshop: "+what);
        }
        Snapshot Send(Order order,bool ok=true)
        {
            order.grid=65;
            var frame=player.Handle(order);
            Verify(frame.ok==ok,order.action+" "+frame.status);
            return frame;
        }
        double x=initial.cx,y=initial.cy;
        var area=Send(new(){action="area",x=x,y=y,x2=x+30.48,y2=y+132.77088});
        Verify(area.detail.Contains("acres")&&area.detail.Contains("1.00"),area.detail);
        Verify(Send(new(){action="measure",x=x,y=y,x2=x+100,y2=y}).detail.Contains("E 90"),"Bearing");
        Send(new(){action="replay"},false);
        Send(new(){action="record"});
        var weak=Send(new(){action="raise",x=x,y=y-220,x2=.2,radius=80});
        Send(new(){action="undo"});
        var strong=Send(new(){action="raise",x=x,y=y-220,x2=1,radius=80});
        Verify(!weak.heights.SequenceEqual(strong.heights),"Strength has no effect");
        Send(new(){action="stoprecord"});
        Verify(Send(new(){action="replay"}).heights.SequenceEqual(initial.heights),"Rewind");
        Verify(Send(new(){action="step"}).heights.SequenceEqual(weak.heights),"Step");
        Send(new(){action="save",name="Forbidden"},false);
        Send(new(){action="new",kind="starter"},false);
        Send(new(){action="tick",dt=120},false);
        Send(new(){action="raise",x=x,y=y},false);
        Verify(Send(new(){action="step",kind="end"}).heights.SequenceEqual(strong.heights),"Last frame");
        Verify(Send(new(){action="step",value=-1}).heights.SequenceEqual(initial.heights),"Previous");
        var live=Send(new(){action="live"});
        Verify(live.seconds==initial.seconds&&live.heights.SequenceEqual(strong.heights)&&!live.saves.Contains("Forbidden"),"Live world changed");
        Send(new(){action="undo"});
        Send(new(){action="report",kind="../outside"},false);
        foreach(bool include in new[]{false,true})
        {
            var id=Guid.NewGuid().ToString("N");
            var dir=Directory.CreateDirectory(Path.Combine(root,"Reports",id)).FullName;
            foreach(var name in new[]{"screenshot.png","diagnostic.png","frames.csv","workshop.txt","unrelated.txt"})
                File.WriteAllText(Path.Combine(dir,name),"Test attachment");
            var result=Send(new(){action="report",kind=id,name="Test",value=include?1:0});
            Verify(result.saves.Length==initial.saves.Length,"Reports leaked into saves");
            using var report=ZipFile.OpenRead(Path.Combine(dir,"CountyReport.zip"));
            Verify(report.GetEntry("unrelated.txt")==null,"Unexpected attachment");
            using var data=report.GetEntry("report.json").Open();
            using var document=JsonDocument.Parse(data);
            Verify(document.RootElement.GetProperty("includeMap").GetBoolean()==include,"Privacy flag");
            var archive=report.GetEntry("Snapshot.county");
            Verify((archive!=null)==include,"Map opt-in ignored");
            if(include)
            {
                using var input=archive.Open();
                using var copy=new ZipArchive(input,ZipArchiveMode.Read);
                Verify(copy.Entries.Count>0,"Empty snapshot archive");
            }
        }
        Verify(Send(new(){action="view"}).heights.SequenceEqual(initial.heights),"Failed to restore map");
    }
}
#endif
