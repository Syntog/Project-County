using System;
using System.Diagnostics;
using System.Linq;
using ProjectCounty.Foundation;

// Regenerate the original capture worlds and evaluate the original assertions.
// No rendering, save imports or network services.
internal static class Replay
{
    // Same two world codes, river, employer mix and growth assertions. The
    // portable generator renumbers the first street and rejects the old factory
    // frontage. Pin the resulting surveys exactly instead of searching at run
    // time or allowing any settlement to pass. Original fixture commands remain
    // available for detecting cross-runtime differences.
    static void PortableEconomy()
    {
        Console.WriteLine("Groveton fixture on the portable map, Winter Haven, road 799.");
        CityGrowthReplay.VerifyGroveton(799,"Winter Haven");
        Console.WriteLine("Franklinville fixture on the portable map, Milwaukee, factory 7.9 m from original.");
        CityGrowthReplay.VerifyFranklinvilleGrowth(new MapPoint(358949.42610998667,442189.267288666),"Milwaukee");
    }

    static int Main(string[] args)
    {
        string[] sites=["-harrell","-barneveld","-highland","-groveton","-franklinville"];
        string[] options=args.Where(a=>a!="-growthTrace").ToArray();
        if(options.Length>1||options.Length==1&&options[0] is not ("-all" or "-long" or "-neighborhoods" or "-economy")&&!sites.Contains(options[0]))
        {
            Console.Error.WriteLine("Use no arguments for the three capture seeds, or choose -all, -economy, -long, -neighborhoods, "+
                string.Join(", ",sites)+". Add -growthTrace for detailed planner logs.");
            return 2;
        }
        var elapsed=Stopwatch.StartNew();
        try
        {
            switch(options.FirstOrDefault())
            {
                case null:CityGrowthReplay.Verify();break;
                case "-all":
                    CityGrowthReplay.Verify();
                    PortableEconomy();
                    break;
                case "-economy":PortableEconomy();break;
                case "-neighborhoods":TownSimulation.VerifyNeighborhoodGrowth();break;
                default:CityGrowthReplay.VerifyExtended(args);break;
            }
            Console.WriteLine($"City growth checks passed in {elapsed.Elapsed.TotalSeconds:F1} seconds.");
            return 0;
        }
        catch(Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
