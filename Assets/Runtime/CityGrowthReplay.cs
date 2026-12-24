#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
using System;
using System.Linq;
using ProjectCounty.Foundation;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using Stopwatch=System.Diagnostics.Stopwatch;

// Rebuild the capture worlds without importing old saves. Harrell records the
// exact town center. Older captures only identify the surveyed settlement.
public static class CityGrowthReplay
{
    enum Site { Barneveld, HighlandPark, Harrell }

#if UNITY_EDITOR
    [MenuItem("Project County/Verify City Growth on Capture Seeds")]
#endif
    public static void Verify()
    {
        Run(Site.Harrell,180,false);
        Run(Site.Barneveld,400,false);
        Run(Site.HighlandPark,400,false);
    }

    internal static void VerifyExtended(string[] args)
    {
        if(args.Contains("-harrell"))Run(Site.Harrell,180,true);
        else if(args.Contains("-barneveld"))Run(Site.Barneveld,300,true);
        else Run(args.Contains("-highland")?Site.HighlandPark:Site.Barneveld,800,true);
    }

    static void Run(Site site,int reviews,bool frameBudget)
    {
        var (name,code,focus)=site switch
        {
            Site.Harrell=>("Harrell","PCW20-CO-407167-50-50-50-50-R",new MapPoint(289832.1669921875,439486.98498535159)),
            Site.HighlandPark=>("Highland Park","PCW20-CO-992145-50-50-50-50-R",new MapPoint(414836.040,457237.620)),
            _=>("Barneveld","PCW20-CO-758392-50-50-50-50-R",new MapPoint(408802.144,407575.955))
        };
        var timer=Stopwatch.StartNew();
        if(!WorldRecipe.TryParse(code,out var recipe))throw new InvalidOperationException("Unknown world "+code);
        Debug.Log($"City replay generating {name} on {code}.");
        var world=GeneratedWorld.Generate(recipe);
        // Include Harrell's generated farm approaches. Road IDs affect the
        // driveway samples. Keep the older control runs on their original map.
        var map=site==Site.Harrell?FarmSimulation.BuildRegion(world,default,null):
            new TerrainMap(world:world,manualRoadsOnly:true);
        var settlement=world.Counties.Areas.Where(a=>a.IsCity&&a.Label.RelativeTo(focus).sqrMagnitude<5000*5000)
            .OrderByDescending(a=>a.Name.Equals(name,StringComparison.OrdinalIgnoreCase))
            .ThenBy(a=>a.Label.RelativeTo(focus).sqrMagnitude).FirstOrDefault();
        if(settlement==null||!settlement.Name.Equals(name,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("No matching surveyed settlement near the capture for "+name);
        if(site!=Site.Harrell)map.InstallRegionalRoads(RegionalRoads.Build(world));
        using var session=new TerrainSession(map);
        var sim=map.Towns;
        var roads=map.Roads;
        // The surveyed label is on Main Street. If its frontage is blocked,
        // try the captured focus and nearby public road projections.
        var label=settlement.Label;
        bool Found(MapPoint spot)=>settlement.Contains(spot)&&session.PlaceTown(spot);
        if(site==Site.Harrell)
        {
            if(!Found(focus)||sim.Towns[1].Roads[0]!=285)
                throw new InvalidOperationException("Harrell did not start on the captured arterial.");
        }
        else if(!Found(label)&&!Found(focus)&&!roads.PathsNear(label,400)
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
        int longestGap=0,probes=0,low=0,earlyRoads=0,retries=0,refits=0;
        int joint=0,multiple=0,developmentChecks=0,fronts=0;
        bool trace=Environment.GetCommandLineArgs().Contains("-growthTrace");
        double planningTime=0,peakPlanning=0,peakStep=0;
        double districts=0,corridors=0,subdivisions=0,access=0,construction=0;
        string slowest="";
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
            var review=town.LastReview;
            if(review==null||review.review!=i||string.IsNullOrEmpty(review.streetDecision)||
                review.verifiedSpareLots>review.lotReserveTarget||review.lotRejections?.Count>8||
                review.frontageExhausted&&!review.streetAttempted&&review.streetDecision!="Awaiting subdivision frontage"||
                review.failedPlacements>0&&review.lotRetries==0)
                throw new InvalidOperationException("Missing or inconsistent street review in "+name+" at "+i);
            if(review.lotReserveTarget>0)probes++;
            if(review.streetDecision=="Low supply of buildable lots")
            {
                low++;
                if(decision.action=="Opened street")earlyRoads++;
            }
            retries+=review.lotRetries;
            if(review.lotRejections?.FirstOrDefault(r=>r.stage=="refit") is { } refit&&++refits==1)
                Debug.Log($"City replay {name} first rejected refit at review {i} on road {refit.roadId}, "+
                    $"{refit.reason}. Decision {decision.action}.");
            if(decision.review!=i)throw new InvalidOperationException($"Missed growth review {i} in {name}.");
            if(town.Development.lastAccess==i&&decision.action=="Built rural property")
                throw new InvalidOperationException("A rural property preempted the first street lot after opening access.");
            if(town.Limits.SquareMiles>previous.SquareMiles+.000001)annexations++;
            previous=town.Limits;
            if(decision.action=="Built home")lastHome=i;
            if(decision.action=="Opened street"||review.independentStreets>0)lastRoad=i;
            var development=town.Development;
            if(trace&&(review.boundaryLots>0||review.independentStreets>0||review.accessDecision!=null||
                decision.action=="Opened street"||i%50==0))
                Debug.Log($"Growth {name} {i}, {town.Homes.Count} buildings, {decision.reason}, "+
                    (review.accessDecision!=null?review.accessDecision+", ":"")+
                    $"{review.independentStreets} independent streets, {review.boundaryOptions} boundaries, "+
                    $"{review.boundaryLots} verified lots on {review.boundaryAcres:F1} acres. "+
                    string.Join(", ",development.districts.Select(d=>$"N{d.id} {d.homes} homes {d.pressure} demand {d.stalls} misses")));
            if(review.independentStreets>0&&decision.action=="Built home")joint++;
            if(review.subdivisionsOpened>1)multiple++;
            if(review.planningSteps>0)developmentChecks++;
            planningTime+=review.planningMilliseconds;
            peakPlanning=Math.Max(peakPlanning,review.planningMilliseconds);
            if(review.peakPlanningStepMs>peakStep){peakStep=review.peakPlanningStepMs;slowest=review.peakPlanningPhase;}
            districts+=review.districtMilliseconds;corridors+=review.corridorMilliseconds;
            subdivisions+=review.subdivisionMilliseconds;construction+=review.constructionMilliseconds;
            access+=review.accessMilliseconds;
            fronts=Math.Max(fronts,development.subdivisions.Count(s=>s.Committed));
            foreach(var project in development.subdivisions)
            {
                if(project.opened==i)whole+=project.streets.Length/2;
                if(project.Committed&&decision.action=="Built home"&&project.Contains(town.Homes[decision.homeIndex].Point))
                    throw new InvalidOperationException("New home inside an unfinished project.");
                if(project.Built&&project.streets.Any(l=>!roads.Roads.ContainsKey(l.builtId)))
                    throw new InvalidOperationException("Open subdivision with missing streets.");
            }
            if(decision.action=="Waited")waiting++;
            if(decision.blockRoads?.Length==2)whole++;
            trimmed+=decision.trimmedLots?.Length??0;
            removed+=decision.demolishedLots?.Length??0;
            int gap=i-Math.Max(lastRoad,lastHome);
            if(gap==12&&longestGap<12)
                Debug.Log($"City replay {name} first 12 reviews without new frontage or buildings at {i}: "+
                    JsonUtility.ToJson(town.Recent.Last()));
            longestGap=Math.Max(longestGap,gap);
            if(i%50!=0&&i!=reviews&&!(site==Site.Harrell&&(i==56||i==136)))continue;
            var opened=town.Roads.Skip(1).Select(id=>roads.Roads[id]).ToArray();
            int curves=opened.Count(p=>p.Road.curved);
            int arterial=opened.Count(p=>p.Road.stagedArterial||p.Road.type==RoadType.Arterial);
            int towers=town.Homes.Count(h=>h.type==HousingType.Skyscraper);
            if(!TownSimulation.ValidDevelopment(development,map.ExtentMetres)||
                development.districts.Sum(d=>d.forecast)!=development.forecast||
                development.available!=development.districts.Sum(d=>d.available)||
                development.committed!=development.districts.Sum(d=>d.committed)||
                development.remaining!=Math.Max(0,development.forecast-development.committed-development.available))
                throw new InvalidOperationException("Invalid neighborhood plan or double-counted demand in "+name+" at "+i);
            Debug.Log($"Planner {name} at {i}, {development.districts.Count} areas, {development.opened} opened, "+
                $"{development.subdivisions.Count(s=>s.Built&&s.occupied==0)} empty, "+
                $"{development.subdivisions.Count(s=>s.Built&&s.occupied==0&&s.Expired(i))} aged empty, "+
                $"{development.rejected} rejected, {development.newStreets} independent streets, {joint} with homes, "+
                $"{fronts} peak queued, {multiple} shared openings, {development.majorBuilt} major, "+
                $"{development.promoted.Length} promoted, {development.corridors.Count} routes, "+
                $"{development.forecast} projected, {development.available} unsold, {development.committed} committed. "+
                $"Planning {planningTime/Math.Max(1,developmentChecks):F2} ms per survey, {peakPlanning:F2} ms peak, "+
                $"{peakStep:F2} ms longest step ({slowest}). "+
                $"Cumulative ms districts {districts:F0}, routes {corridors:F0}, subdivisions {subdivisions:F0}, "+
                $"access {access:F0}, construction {construction:F0}. "+
                $"Last arterial review {development.arterialDecision}.");
            Debug.Log($"City replay {town.Name} at review {i}, {town.Homes.Count} street buildings, {towers} towers, "+
                $"{opened.Length} new streets, {curves} curves, {arterial} arterial segments, {whole} whole blocks, "+
                $"{annexations} annexations, {town.Limits.SquareMiles*640-acres:F1} acres gained, "+
                $"{trimmed} lots trimmed, {removed} cleared, {waiting} waits. Last new home {lastHome}, "+
                $"last street {lastRoad}, longest gap {longestGap}, {town.HouseholdCount} households. "+
                $"{decision.action} ({decision.reason}). {timer.Elapsed.TotalSeconds:F1}s.");
            if(opened.Any(p=>p.Road.startRoadId==0||!roads.Roads.ContainsKey(p.Road.startRoadId)||
                p.Road.turnaround&&p.Length<70))
                throw new InvalidOperationException("Detached street or undersized turnaround in "+name);

            // The 1.1 capture had 43 street buildings and 11 roads at review 136.
            // Demand kept converting homes after the last street (54) and home (56).
            if(site==Site.Harrell&&i==136&&(town.Homes.Count<=43||town.Roads.Count<=11||
                lastRoad<=54||lastHome<=56||longestGap>=40))
                throw new InvalidOperationException("Harrell stopped opening streets or building new homes.");
            // Healthy Barneveld had 90 buildings, 13 new streets and one complete
            // block at 100. Allow variation while guarding against road oversupply.
            if(site==Site.Barneveld&&i==100&&(town.Homes.Count<75||opened.Length<7||
                opened.Length>20||whole==0||whole*3>=opened.Length||towers>0))
                throw new InvalidOperationException("Barneveld lost its mix of infill, single streets and whole blocks.");
            if(i==800&&(lastHome<=650||towers>0||development.subdivisions.Count(s=>s.Built&&
                s.occupied==0&&s.Expired(i))>Math.Max(2,development.opened/8)||
                site==Site.Barneveld&&(town.Homes.Count<400||curves<3||whole<2)))
                throw new InvalidOperationException("Long-run growth or subdivision occupancy regressed in "+name);
        }
        Debug.Log($"City replay {name} checked supply {probes} times, found {low} shortages, opened {earlyRoads} streets ahead of demand, "+
            $"retried {retries} placements and rejected refits in {refits} reviews.");
        if(developmentChecks==0||joint==0||town.Development.opened<1||town.Homes.Count<(site==Site.Harrell?60:100)||town.Roads.Count<8||lastHome<=reviews/2||
            site==Site.Barneveld&&!town.Roads.Skip(1).Any(id=>roads.Roads[id].Road.curved))
            throw new InvalidOperationException("The growth replay stalled prematurely in "+name);
    }
}
#endif
