using System;
using System.Diagnostics;
using System.Linq;
using ProjectCounty.Foundation;

// Regenerate the original capture worlds and evaluate the original assertions.
// No rendering, save imports or network services.
internal static class Replay
{
    static void Economy()
    {
        // The capture pins road 801. Check its original name as well.
        CityGrowthReplay.VerifyGroveton(801,"Groveton");
        CityGrowthReplay.VerifyFranklinvilleGrowth();
    }

    static void SurveyCompatibility()
    {
        const string code="PCW20-CO-374776-50-50-50-50-R";
        const string site="site-2655242";
        if(!WorldRecipe.TryParse(code,out var recipe))throw new InvalidOperationException(code);
        var current=new TerrainMap(world:GeneratedWorld.Generate(recipe));
        var json=current.CreateSave(Array.Empty<WaterFrame>());
        var archive=System.Text.Json.Nodes.JsonNode.Parse(json).AsObject();
        if(!archive.Remove("unitySettlementScores") || current.World.Counties.Find(site)?.Name!="Groveton")
            throw new InvalidOperationException("Missing current survey marker or Groveton.");

        // An earlier UE save uses exactly the same PCW code. Exercise cache
        // invalidation in both directions, including a re-save and a guest join.
        var prior=TerrainMap.ParseSave(archive.ToJsonString(),current);
        if(prior.validatedWorld.Counties.Find(site)?.Name!="Winter Haven")
            throw new InvalidOperationException("Old Unreal survey was not restored.");
        var restored=new TerrainMap(world:prior.validatedWorld);
        var again=TerrainMap.ParseSave(restored.CreateSave(Array.Empty<WaterFrame>()),restored);
        if(again.validatedWorld!=restored.World || current.ResolveWorld(code,true).Counties.Find(site)?.Name!="Winter Haven")
            throw new InvalidOperationException("Legacy survey changed on re-save or remote reset.");
        var fresh=TerrainMap.ParseSave(json,restored);
        if(fresh.validatedWorld.Counties.Find(site)?.Name!="Groveton")
            throw new InvalidOperationException("Current save reused a legacy survey.");
        Console.WriteLine("Unity-compatible and earlier Unreal settlement maps kept distinct.");
    }

    static int Main(string[] args)
    {
        string[] sites=["-harrell","-barneveld","-highland","-groveton","-franklinville"];
        string[] options=args.Where(a=>a!="-growthTrace").ToArray();
        if(options.Length>1||options.Length==1&&options[0] is not ("-all" or "-long" or "-neighborhoods" or "-economy" or "-survey")&&!sites.Contains(options[0]))
        {
            Console.Error.WriteLine("Use no arguments for the three capture seeds, or choose -all, -economy, -survey, -long, -neighborhoods, "+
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
                    Economy();
                    SurveyCompatibility();
                    break;
                case "-economy":Economy();break;
                case "-survey":SurveyCompatibility();break;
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
