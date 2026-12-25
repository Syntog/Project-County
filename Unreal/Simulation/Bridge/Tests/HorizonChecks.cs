#if COUNTY_BRIDGE_TESTS
using ProjectCounty.Foundation;

internal static class HorizonChecks
{
    internal static void Run(CountyController player,Snapshot starter)
    {
        static void Check(bool test,string issue)
        {
            if(!test)throw new InvalidOperationException("Distant terrain: "+issue);
        }
        Snapshot View(double x,double z,double span,string layer="")
        {
            var result=player.Handle(new Order{action="view",cx=x,cy=z,span=span,
                grid=starter.grid,horizon=true,overlay=layer});
            Check(result.ok&&result.horizonScale is >1 and <=12,"invalid radius");
            Check(result.horizonHeights.Length==6144&&result.horizonWater.Length==6144&&
                result.horizonColors.Length==6144,"invalid dimensions");
            Check(result.horizonHeights.All(float.IsFinite)&&result.horizonWater.All(float.IsFinite),"non-finite samples");
            Check(result.naturalView==(layer==""),"overlay shading");
            Check(result.seconds==starter.seconds&&result.population==starter.population,"view advanced simulation");
            return result;
        }
        double x=starter.cx,z=starter.cy;
        var first=View(x,z,2700);
        Check(first.horizonHeights.Max()-first.horizonHeights.Min()>1,"uniform heights");
        Check(first.horizonColors.Distinct().Count()>25,"uniform biomes");
        Check(first.horizonGroves.Length is >0 and <=12000,"distant forest absent");
        for(int i=0;i<first.horizonGroves.Length;i+=2)
            Check(Math.Max(Math.Abs(first.horizonGroves[i]-x),Math.Abs(first.horizonGroves[i+1]-z))>1350,
                "distant grove enters editable tile");
        var again=View(x,z,2700,"slope");
        Check(again.horizonGroves.Length==0,"forest hides overlay");
        Check(ReferenceEquals(first.horizonHeights,again.horizonHeights)&&
            ReferenceEquals(first.horizonColors,again.horizonColors),"stationary camera resampled");
        var moved=View(x+600,z,2700);
        Check(!first.horizonHeights.SequenceEqual(moved.horizonHeights),"pan reused stale terrain");
        var coast=View(x-21000,z,5400);
        Check(coast.horizonWater.Any(w=>w>-9000)&&coast.horizonWater.Any(w=>w<-9000),"shoreline missing");
        View(0,0,1000);
        View(x,z,starter.extent);
        var returned=View(x,z,2700);
        Check(first.horizonHeights.SequenceEqual(returned.horizonHeights)&&
            first.horizonColors.SequenceEqual(returned.horizonColors),"returning to camera changed the terrain");
        var original=View(x,z,starter.span);
        Check(original.heights.SequenceEqual(starter.heights),"editable terrain changed");
        Console.WriteLine("Passed horizon coverage, caching, panning, biome, water and edge checks.");
    }
}
#endif
