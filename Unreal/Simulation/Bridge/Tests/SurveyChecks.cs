#if COUNTY_BRIDGE_TESTS
using ProjectCounty.Foundation;

internal static class SurveyChecks
{
    internal static void Run(CountyController player,string root,Snapshot starter)
    {
        static void Check(bool valid,string reason)
        {
            if(!valid)throw new InvalidOperationException("Survey check failed | "+reason);
        }
        Snapshot View(string layer,string action="view",double cx=0,double cy=0,int grid=65)
        {
            var frame=player.Handle(new Order{action=action,overlay=layer,x=starter.cx,y=starter.cy,
                saveRoot=root,grid=grid,cx=cx,cy=cy});
            Check(frame.ok&&frame.population==starter.population&&frame.jobs==starter.jobs&&
                frame.seconds==starter.seconds&&frame.roads==starter.roads,layer+" changed the simulation");
            Check(frame.colors.Length==grid*grid&&frame.heights.All(float.IsFinite),layer+" invalid surface");
            return frame;
        }
        View("housing","inspect");
        foreach(string use in new[]{"agriculture","housing","commerce","industry","settlement","transportation"})
        {
            var frame=View(use);
            Check(frame.detail.Contains("Pin")&&frame.detail.Contains("Combined")&&frame.detail.Contains("Site"),frame.detail);
            Check(frame.naturalView&&frame.colors.SequenceEqual(starter.colors)&&
                frame.analysis.Length==frame.grid*frame.grid&&frame.analysis.Any(c=>(uint)c>>24 is >0 and <255),
                use+" translucent heat map absent or ground changed");
            var again=View(use);
            // Startup water tiles can finish asynchronously even while paused.
            // Only require a cache hit for two reads of the same inputs.
            for(int retry=0;retry<12 && (!ReferenceEquals(frame.water,again.water)||
                !ReferenceEquals(frame.heights,again.heights));retry++)
            {
                frame=again;
                again=View(use);
            }
            Check(ReferenceEquals(frame.analysis,again.analysis),use+" cache miss");
            Check(View(use+"-area").detail==frame.detail&&View(use+"-site").detail==frame.detail,use+" pin changed");
        }
        Check(View("government").detail.Contains("Local authority"),"No authority");
        Check(View("nation").detail.Contains("counties"),"No national totals");
        foreach(string layer in new[]{"county","city","state","rural","pressure","neighborhoods",
            "streets","subdivisions","arterials","widening","roadnet","structures","depth","shoreline","phases","parcels"})
            Check(View(layer).detail.Contains("Pin"),layer+" reading absent");
        var rim=View("housing","view",starter.extent,starter.extent,129);
        Check(rim.detail.Contains("Pin")&&rim.cx+rim.span*.5<=rim.extent,"Map edge");
        var restored=View("","view",starter.cx,starter.cy,starter.grid);
        Check(restored.colors.SequenceEqual(starter.colors)&&restored.heights.SequenceEqual(starter.heights),
            "Survey modified terrain");
        Console.WriteLine("Passed land use, site and area heat maps, jurisdiction, planning and boundary checks.");
    }
}
#endif
