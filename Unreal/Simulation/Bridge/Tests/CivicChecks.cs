#if COUNTY_BRIDGE_TESTS
using System.Text.Json;
using ProjectCounty.Foundation;

internal static class CivicChecks
{
    public static void Run(DirectoryInfo root)
    {
        using var controller=new CountyController();
        static void Check(bool condition,string context)
        {
            if(!condition)throw new InvalidOperationException("City council | "+context);
        }
        Snapshot Send(Order order,bool ok=true)
        {
            order.saveRoot=root.FullName;
            order.grid=33;
            var frame=controller.Handle(order);
            Check(frame.ok==ok,$"{order.action} {order.kind} {frame.status}");
            return frame;
        }
        var start=Send(new(){action="new",kind="starter",span=1800});
        double x=start.cx,y=start.cy;
        var home=start.shapes.First(s=>s.type=="house");
        foreach(string layer in new[]{"pressure","neighborhoods","subdivisions","localplans"})
        {
            var hover=Send(new(){action="phasehover",kind=layer,x=home.x,y=home.y});
            Check(hover.name==layer&&hover.shapes.Count==0&&hover.detail.Contains("Target")&&
                hover.detail.Contains("job-supported homes")&&hover.detail.Contains("vacant"),"growth reading "+layer);
        }
        var afterHover=Send(new(){action="view"});
        Check(afterHover.cx==x&&afterHover.cy==y&&afterHover.seconds==start.seconds,"hover changed the county");
        int id=0,revision=0;
        Snapshot Read(string outline="")=>Send(new(){action="council",x=x,y=y,townId=id,municipalRevision=revision,
            name=outline,value=23});
        JsonElement Survey(Snapshot frame)
        {
            Check(frame.name=="23"&&frame.grid==3&&frame.shapes.Any(s=>s.type=="limit"),"missing council response geometry");
            using var doc=JsonDocument.Parse(frame.detail);
            var data=doc.RootElement.Clone();
            id=data.GetProperty("townId").GetInt32();
            revision=data.GetProperty("revision").GetInt32();
            return data;
        }
        Snapshot Decide(string action,bool ok=true,int mask=0,string outline="")=>
            Send(new(){action="municipal",kind=action,x=x,y=y,townId=id,municipalRevision=revision,
                value=mask,name=outline},ok);
        var local=Survey(Read());
        Check(id>0&&!local.GetProperty("claimed").GetBoolean()&&local.GetProperty("manage").GetBoolean(),"starting policy");
        Send(new(){action="municipal",kind="Claim",townId=id+1,municipalRevision=revision,x=x,y=y},false);
        double oldArea=local.GetProperty("acres").GetDouble();
        Decide("Claim");
        Decide("Request",false); // The claim changed policy. The previous revision must be rejected.
        Check(Survey(Read()).GetProperty("changed").GetBoolean(),"detect stale review");
        Decide("Request");
        var plan=Read();
        var review=Survey(plan);
        var parcels=review.GetProperty("parcels");
        Check(parcels.GetArrayLength() is >0 and <=6,"proposal available");
        for(int i=0;i<parcels.GetArrayLength();i++)
            Check(parcels[i].GetProperty("acres").GetDouble()>0&&plan.shapes.Any(s=>s.type=="parcel"&&s.color==i+1),
                "map parcel and acreage match proposal");
        Decide("Approve",false); // The native UI cannot turn selecting none into approving all.
        Decide("Defer");
        Decide("Approve",false,1);
        Check(Survey(Read()).GetProperty("deferred").GetBoolean(),"deferred survey");
        Decide("Approve",mask:1);
        var approved=Survey(Read());
        Check(approved.GetProperty("acres").GetDouble()>oldArea&&approved.GetProperty("parcels").GetArrayLength()==0,
            "selected annexation");
        string polygon=FormattableString.Invariant($"{x-850},{y-900};{x+850},{y-900};{x+850},{y+900};{x-850},{y+900}");
        var invalid=Read("1,2;3,4;5,6");
        Check(!string.IsNullOrEmpty(Survey(invalid).GetProperty("error").GetString())&&
            !invalid.shapes.Any(s=>s.type=="addition"),"invalid sketch diagnosis");
        var preview=Read(polygon);
        var proposed=Survey(preview);
        double added=proposed.GetProperty("added").GetDouble();
        Check(added>0&&preview.shapes.Any(s=>s.type=="addition"),"missing new land preview");
        var unchanged=Survey(Read());
        Check(unchanged.GetProperty("acres").GetDouble()==approved.GetProperty("acres").GetDouble()&&
            unchanged.GetProperty("revision").GetInt32()==approved.GetProperty("revision").GetInt32(),"preview mutated city");
        Decide("ManualExpansion",outline:polygon);
        var expanded=Survey(Read());
        Check(Math.Abs(expanded.GetProperty("acres").GetDouble()-approved.GetProperty("acres").GetDouble()-added)<.02,
            "preview and final acreage differ");
        Decide("Restrict");
        Check(Survey(Read()).GetProperty("restricted").GetBoolean(),"city restriction");
        Decide("Request",false);
        Decide("Allow");
        Check(!Survey(Read()).GetProperty("restricted").GetBoolean(),"requests enabled");
        Decide("Release");
        Check(!Survey(Read()).GetProperty("claimed").GetBoolean(),"autonomous city");
        Console.WriteLine("Growth overlays, council review, revision checks, parcel selection and manual annexation passed.");
    }
}
#endif
