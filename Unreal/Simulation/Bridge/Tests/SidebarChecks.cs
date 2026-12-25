#if COUNTY_BRIDGE_TESTS
using ProjectCounty.Foundation;
using System.Text.Json;

internal sealed class SidebarChecks(Func<Order,bool,Snapshot> send)
{
    static void Check(bool value,string detail)
    {
        if(!value)throw new InvalidDataException("Sidebar | "+detail);
    }

    public void Verify(Snapshot before)
    {
        JsonElement Read(string kind,double value=0)
        {
            var frame=send(new(){action="sidebar",kind=kind,x=before.cx,y=before.cy,value=value},true);
            Check(frame.grid==3&&frame.name==kind&&frame.seed==before.seed,kind);
            using var parsed=JsonDocument.Parse(frame.detail);
            return parsed.RootElement.Clone();
        }
        for(int i=0;i<6;i++)
        {
            var scores=Read("land",i).GetProperty("values");
            int Score(string key)=>int.Parse(scores.GetProperty(key).GetString()!);
            Check(Score("property")==Score("score"+i)&&Score("combined")==
                (65*Score("area")+35*Score("property")+50)/100,"site and area blend");
        }
        var government=Read("address");
        Check(government.GetProperty("rows").GetArrayLength()==4&&
            government.GetProperty("values").TryGetProperty("density",out _),"government links");
        var city=Read("cities");
        Check(city.GetProperty("rows").GetArrayLength()>0&&
            city.GetProperty("values").GetProperty("sales").GetString()!.Contains("Jobs"),"city economy");
        Check(Read("summary").GetProperty("rows").GetArrayLength()==6,"farm totals");
        var next=Read("next");
        Check(next.GetProperty("rows").GetArrayLength()==9&&
            next.GetProperty("values").TryGetProperty("operator",out _),"farm access");
        var after=send(new(){action="view"},true);
        Check(before.cx==after.cx&&before.cy==after.cy&&before.span==after.span&&before.seconds==after.seconds&&
            before.farms==after.farms&&before.towns==after.towns&&before.heights.SequenceEqual(after.heights),
            "A read-only inspection moved or modified the county.");
        Console.WriteLine("Survey scores, local government, city economy and farm readouts passed.");
    }
}
#endif
