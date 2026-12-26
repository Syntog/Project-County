#if COUNTY_BRIDGE_TESTS
using System.Text.Json;
using ProjectCounty.Foundation;

static class MarketChecks
{
    public static void Validate(CountyController player,Snapshot state)
    {
        var report=player.Handle(new Order{action="market",cx=state.cx,cy=state.cy});
        using var doc=JsonDocument.Parse(report.detail);
        var data=doc.RootElement;
        var rows=data.GetProperty("rows").EnumerateArray().ToArray();
        double Total(string key)=>rows.Sum(r=>r.GetProperty(key).GetDouble());
        bool Shop(JsonElement r)=>r.GetProperty("store").GetBoolean();
        double Volume(bool retail)=>rows.Where(r=>Shop(r)==retail).Sum(r=>r.GetProperty("local").GetDouble());
        if(!report.ok||report.seconds!=state.seconds||rows.Length!=2||report.jobs!=state.jobs||
            Total("jobs")!=state.jobs||data.GetProperty("markets").GetInt32()!=1||
            Volume(true)<=0||Math.Abs(Volume(true)-Volume(false))>.01||
            Volume(true)!=data.GetProperty("local").GetDouble()||
            Math.Abs(Total("sales")-Total("payroll")-Total("cost")-Total("profit"))>.01||
            data.GetProperty("places").GetArrayLength()==0||
            !state.shapes.Any(s=>s.type=="house"&&s.x2>0&&s.y2>0))
            throw new Exception("Settlement access, monthly accounts or local wholesale flow are inconsistent.");
        Console.WriteLine($"Cedar Works | {state.jobs} jobs | {Volume(true)} local units | retail {data.GetProperty("retail")}");
    }
}
#endif
