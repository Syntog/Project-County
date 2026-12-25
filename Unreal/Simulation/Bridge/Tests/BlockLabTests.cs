#if COUNTY_BRIDGE_TESTS
using ProjectCounty.Foundation;

static class BlockLabTests
{
    // The bridge suite has just finished building a 500 x 190 metre enclosure.
    internal static void Check(CountyController player,Snapshot before,double x,double y)
    {
        static void Expect(bool ok,string reason)
        {
            if(!ok)throw new InvalidOperationException("Block Lab: "+reason);
        }
        Snapshot Run(Order o,bool accepted=true)
        {
            o.grid=65;
            var result=player.Handle(o);
            Expect(result.ok==accepted,$"{o.action} {o.kind} returned {result.status}");
            Expect(result.seconds==before.seconds&&result.population==before.population&&result.roads==before.roads&&
                result.farms==before.farms&&result.towns==before.towns,"A preview changed the active county.");
            return result;
        }
        const string settings="1,1.5,22,1.9,35,30,15";
        Snapshot Preview(string data)=>Run(new(){action="block",kind="custom",name=data,x=x,y=y-340});
        static IEnumerable<(double,double,double,double,double,double,int)> Lots(Snapshot frame)=>
            frame.shapes.Where(s=>s.type=="field").Select(s=>(s.x,s.y,s.x2,s.y2,s.width,s.depth,s.color));
        var first=Preview(settings);
        var roads=first.detail.Split('\n').Where(s=>s.StartsWith('#')).Select(s=>s[1..].Split('|')[0]).ToArray();
        Expect(roads.Length>=4&&roads.All(id=>int.Parse(id)>0),"Missing selectable road IDs.");
        Expect(!first.detail.StartsWith("0 lots")&&first.detail.Contains("Site issues")&&first.detail.Contains("Layout trials"),
            "Expected lots and the site survey.");
        var other=Preview("2,1.5,22,1.9,35,30,15");
        Expect(!Lots(first).SequenceEqual(Lots(other)),"Changing the seed had no effect.");
        var closed=Preview(settings+","+string.Join(',',roads));
        Expect(closed.detail.StartsWith("0 lots")&&closed.detail.Contains("No eligible frontage")&&
            roads.All(id=>closed.detail.Contains("#"+id+"|")),"Zero-frontage layouts must keep access controls.");
        var reopened=Preview(settings);
        Expect(first.detail==reopened.detail&&Lots(first).SequenceEqual(Lots(reopened)),"Pinned layout did not reproduce.");
        Expect(Run(new(){action="view"}).detail==first.detail,"Camera movement dropped the block.");
        var key=first.detail.Split('\n').Single(line=>line.StartsWith('@')).Split('|')[0][1..];
        var access=Run(new(){action="block",kind="custom",name=settings,x=x,y=y-340,continuation=1});
        var houses=Run(new(){action="block",kind="custom",name=settings,x=x,y=y-340,continuation=2});
        Expect(access.detail==first.detail&&access.detail.Contains("\n^")&&houses.detail==first.detail&&
            houses.shapes.Count(s=>s.type is "house" or "building")>first.shapes.Count(s=>s.type is "house" or "building"),
            "Alternate views must use the same layout and draw detached homes.");
        var exported=player.Handle(new(){action="labreport",kind=key});
        Expect(exported.ok,exported.status);
        using var report=System.Text.Json.JsonDocument.Parse(exported.detail);
        var data=report.RootElement;
        Expect(data.GetProperty("blockKey").GetString()==key&&data.GetProperty("settings").GetProperty("seed").GetInt32()==1&&
            data.GetProperty("lots")[0].GetProperty("homes")[0].GetProperty("parcel").GetProperty("boundary").GetArrayLength()>0&&
            data.GetProperty("roads").GetArrayLength()>=4,"Incomplete portable report.");
        Run(new(){action="block",kind="custom",name="1,auto,25,1.55,40,55,20",value=41,x=x,y=y-340},false);
        Run(new(){action="block",kind="custom",name="1,auto,25,1.55,40,55,20",value=2,x=x,y=y-340});
        var survey=Run(new(){action="block",kind="streets",overlay="streets",x=x,y=y-490});
        Expect(survey.detail.Contains("Existing road")||survey.detail.Contains("reserved")||
            survey.detail.Contains("Suggestion only"),"Street inspection lost its selection.");
        Expect(Run(new(){action="view",overlay="streets"}).detail==survey.detail,"Street pick lost on camera refresh.");
        Expect(!Lots(Run(new(){action="clearblock"})).Any(),"Detached polygons survived a clear.");
        Expect(!player.Handle(new(){action="labreport",kind=key}).ok,"A cleared preview cannot be exported.");
    }
}
#endif
