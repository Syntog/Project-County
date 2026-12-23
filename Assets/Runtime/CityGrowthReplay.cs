#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
using System;
using System.Linq;
using ProjectCounty.Foundation;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using Stopwatch=System.Diagnostics.Stopwatch;

// The captures contain the camera focus and world recipe, but no map or
// founding click. Start a fresh city on each original surveyed site.
public static class CityGrowthReplay
{
#if UNITY_EDITOR
    [MenuItem("Project County/Verify City Growth on Capture Seeds")]
#endif
    public static void Verify()
    {
        Run(false,400,false);
        Run(true,400,false);
    }

    internal static void VerifyExtended(bool highland)=>Run(highland,800,true);

    static void Run(bool highland,int reviews,bool frameBudget)
    {
        string code=highland?"PCW20-CO-992145-50-50-50-50-R":"PCW20-CO-758392-50-50-50-50-R";
        string name=highland?"Highland Park":"Barneveld";
        var focus=highland?new MapPoint(414836.040,457237.620):new MapPoint(408802.144,407575.955);
        var timer=Stopwatch.StartNew();
        if(!WorldRecipe.TryParse(code,out var recipe))throw new InvalidOperationException("Unknown world "+code);
        Debug.Log($"City replay generating {name} on {code}.");
        var world=GeneratedWorld.Generate(recipe);
        var map=new TerrainMap(world:world,manualRoadsOnly:true);
        var settlement=world.Counties.Areas.Where(a=>a.IsCity&&a.Label.RelativeTo(focus).sqrMagnitude<5000*5000)
            .OrderByDescending(a=>a.Name.Equals(name,StringComparison.OrdinalIgnoreCase))
            .ThenBy(a=>a.Label.RelativeTo(focus).sqrMagnitude).FirstOrDefault();
        if(settlement==null||!settlement.Name.Equals(name,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("No matching surveyed settlement near the capture for "+name);
        map.InstallRegionalRoads(RegionalRoads.Build(world));
        using var session=new TerrainSession(map);
        var sim=map.Towns;
        var roads=map.Roads;
        // The surveyed label is on Main Street. If its frontage is blocked,
        // try the captured focus and nearby public road projections.
        var label=settlement.Label;
        bool Found(MapPoint spot)=>settlement.Contains(spot)&&session.PlaceTown(spot);
        if(!Found(label)&&!Found(focus)&&!roads.PathsNear(label,400)
            .Where(TownSimulation.HasFrontage).OrderBy(p=>p.Road.id)
            .Any(p=>Found(p.Nearest(label).Point)))
            throw new InvalidOperationException("No viable starter site in "+settlement.Name);
        var town=sim.Towns[1];
        double acres=town.Limits.SquareMiles*640;
        Debug.Log($"City replay founded {town.Name} at ({town.Center.X:F1}, {town.Center.Z:F1}) on {code}, "+
            $"{acres:F1} acres, {roads.Roads.Count} roads in region, {timer.Elapsed.TotalSeconds:F1}s.");
        double time=session.Clock.Seconds;
        double step=TownGrowthRules.Current.tuning.version_one.growth_interval_seconds;
        int annexations=0,whole=0,trimmed=0,removed=0,waiting=0,lastHome=0,lastRoad=0;
        var previous=town.Limits;
        for(int i=1;i<=reviews;i++)
        {
            time+=step;
            if(!frameBudget)sim.Advance(time,session.WaterCover);
            else
            {
                var until=timer.Elapsed.TotalSeconds+45;
                while(town.LastDecision.review<i)
                {
                    sim.AdvanceFrame(time,session.WaterCover,true);
                    if(town.Review?.Waiting is {IsCompleted:false} task)task.Wait(2);
                    if(timer.Elapsed.TotalSeconds>until)throw new TimeoutException($"Stuck on {name} review {i}.");
                }
            }
            sim.AdvanceRural(time,session.WaterCover,true);
            var decision=town.LastDecision;
            if(decision.review!=i)throw new InvalidOperationException($"Missed growth review {i} in {name}.");
            if(town.Limits.SquareMiles>previous.SquareMiles+.000001)annexations++;
            previous=town.Limits;
            if(decision.action=="Built home")lastHome=i;
            if(decision.action=="Opened street")lastRoad=i;
            if(decision.action=="Waited")waiting++;
            if(decision.blockRoads?.Length==2)whole++;
            trimmed+=decision.trimmedLots?.Length??0;
            removed+=decision.demolishedLots?.Length??0;
            if(i%50!=0)continue;
            var opened=town.Roads.Skip(1).Select(id=>roads.Roads[id]).ToArray();
            int curves=opened.Count(p=>p.Road.curved);
            int arterial=opened.Count(p=>p.Road.stagedArterial||p.Road.type==RoadType.Arterial);
            int towers=town.Homes.Count(h=>h.type==HousingType.Skyscraper);
            Debug.Log($"City replay {town.Name} at review {i}, {town.Homes.Count} street buildings, {towers} towers, "+
                $"{opened.Length} new streets, {curves} curves, {arterial} arterial segments, {whole} whole blocks, "+
                $"{annexations} annexations, {town.Limits.SquareMiles*640-acres:F1} acres gained, "+
                $"{trimmed} lots trimmed, {removed} cleared, {waiting} waits. Last new home {lastHome}, "+
                $"last street {lastRoad}. {decision.action} ({decision.reason}). {timer.Elapsed.TotalSeconds:F1}s.");
            if(opened.Any(p=>p.Road.startRoadId==0||!roads.Roads.ContainsKey(p.Road.startRoadId)||
                p.Road.turnaround&&p.Length<70))
                throw new InvalidOperationException("Detached street or undersized turnaround in "+name);
        }
        if(town.Homes.Count<100||town.Roads.Count<8||lastHome<=reviews/2||
            !highland&&!town.Roads.Skip(1).Any(id=>roads.Roads[id].Road.curved))
            throw new InvalidOperationException("The growth replay stalled prematurely in "+name);
    }
}
#endif
