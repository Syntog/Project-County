#if COUNTY_BRIDGE_TESTS
using ProjectCounty.Foundation;

static class AgricultureChecks
{
    public static void Validate(CountyController player,Snapshot field)
    {
        void Check(bool ok,string what)
        {
            if(!ok)throw new Exception("Agriculture: "+what);
        }
        var farm=field.shapes.First(s=>s.type=="farm");
        var drive=field.shapes.Single(s=>s.type=="ag-drive" && s.x==farm.x && s.y==farm.y);
        double length=Math.Sqrt(Math.Pow(drive.x2-drive.x,2)+Math.Pow(drive.y2-drive.y,2));
        Check(length is >0 and <=42.01,"driveway must follow the working road");
        Snapshot Read(string action,double x,double y,double span=700)=>player.Handle(new Order{
            action=action,grid=65,x=x,y=y,cx=farm.x,cy=farm.y,span=span});
        var yard=Read("inspect",farm.x,farm.y);
        Check(yard.ok && yard.detail.Contains("Farmyard") && yard.detail.Contains("Operator") &&
            yard.detail.Contains("Access road"),"farm survey omitted ownership or access");
        Check(yard.shapes.Count(s=>s.type=="ag-holding" && s.color==0xffb531)==4,"survey must outline the four sides of the yard");
        var rows=yard.shapes.Where(s=>s.type is "ag-wheat" or "ag-orchard" or "ag-swath").ToList();
        Check(rows.Count>0 && yard.shapes.Any(s=>s.type is "ag-edge" or "ag-fence"),"crop or boundary geometry missing");
        var row=rows[rows.Count/2];
        var parcel=Read("inspect",(row.x+row.x2)/2,(row.y+row.y2)/2);
        string use=row.type switch{"ag-wheat"=>"Wheat","ag-orchard"=>"Orchard",_=>"Pasture"};
        Check(parcel.ok && parcel.detail.Contains(use) && parcel.detail.Contains("Reachable"),"wrong field or road access at row midpoint");
        var survey=player.Handle(new Order{action="view",layers="parcels",grid=65});
        Check(survey.ok && survey.shapes.Any(s=>s.type=="ag-holding" && s.color==0xffb531) &&
            survey.shapes.Any(s=>s.type=="field" && s.yaw==.5) && !survey.shapes.Any(s=>s.type==row.type),
            "parcel overlay must highlight the pinned field and suppress crop rows");
        var overview=Read("view",0,0,7200);
        Check(overview.shapes.Any(s=>s.type=="field") && !overview.shapes.Any(s=>s.type.StartsWith("ag-")),
            "regional level of detail must keep crop coverage and omit fine objects");
        var restored=player.Handle(new Order{action="view",cx=field.cameraX,cy=field.cameraY,
            span=field.cameraSpan,yaw=field.yaw,pitch=field.pitch,grid=65});
        Check(restored.ok && restored.farms==field.farms && restored.roads==field.roads &&
            restored.population==field.population && restored.seconds==field.seconds,"inspection changed simulation state");
        Console.WriteLine($"Farm {farm.x:F1}, {farm.y:F1} | {farm.z2:F1} ac | {rows.Count} rows | {length:F1} m driveway");
    }
}
#endif
