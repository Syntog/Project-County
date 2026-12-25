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
        if(args.Contains("-franklinville"))VerifyFranklinvilleGrowth();
        else if(args.Contains("-groveton"))VerifyGroveton();
        else if(args.Contains("-harrell"))Run(Site.Harrell,180,true);
        else if(args.Contains("-barneveld"))Run(Site.Barneveld,300,true);
        else Run(args.Contains("-highland")?Site.HighlandPark:Site.Barneveld,800,true);
    }

    // Use today's regional roads, farm layer and job-driven housing rules on
    // the same map as the two misleading service polygons in the captures.
    public static void VerifyGroveton()
    {
        const string code="PCW20-CO-374776-50-50-50-50-R";
        var focus=new MapPoint(406483.4178466797,509443.9987792969);
        if(!WorldRecipe.TryParse(code,out var recipe))throw new InvalidOperationException(code);
        Debug.Log("City replay generating Groveton on "+code);
        var map=FarmSimulation.BuildRegion(GeneratedWorld.Generate(recipe),default,null);
        using var session=new TerrainSession(map);
        var sim=map.Towns;
        if(!session.PlaceTown(focus)||sim.Towns[1].Roads[0]!=801)throw new InvalidOperationException("Groveton starter road changed.");
        var t=sim.Towns[1];
        sim.RefreshEconomy();
        int initial=t.HouseholdCount;
        double now=session.Clock.Seconds;
        for(int i=0;i<10;i++)sim.Advance(now+=8,session.WaterCover);
        Debug.Log($"Groveton before adding work, {t.HouseholdCount} households, {t.HouseholdTarget} supported.");
        if(!t.EconomicGrowth||t.HouseholdCount>Math.Max(initial,t.HouseholdTarget))
            throw new InvalidOperationException("Groveton grew without local employers.");
        var roads=map.Roads.PathsNear(focus,640).Where(TownSimulation.HasFrontage)
            .OrderBy(p=>p.Nearest(focus).Point.RelativeTo(focus).sqrMagnitude).ThenBy(p=>p.Road.id);
        bool employer=false;
        foreach(var road in roads)
        {
            for(float d=46;d<road.Length-45&&!employer;d+=22)
                foreach(int side in new[]{-1,1})
                {
                    var p=road.At(d).Offset(side*34);
                    if(!t.Limits.Contains(p)||!session.PlaceIndustry(p,IndustryKind.Plaza))continue;
                    employer=true;
                    break;
                }
            if(employer)break;
        }
        sim.RefreshEconomy();
        if(!employer||t.HouseholdTarget<=t.HouseholdCount)throw new InvalidOperationException("No connected work in Groveton.");
        Debug.Log($"Groveton after adding work on road {sim.Workplaces[0].site.parcel.roadId}, {t.HouseholdTarget} households supported.");
        for(int i=1;i<=165;i++)
        {
            sim.Advance(now+=8,session.WaterCover);
            var city=t.Development;
            if(t.HouseholdCount>t.HouseholdTarget||!TownSimulation.ValidDevelopment(city,map.ExtentMetres))
                throw new InvalidOperationException($"Groveton exceeded paid employment or lost its survey at {i}.");
            if(i%25==0||i==165)
            {
                sim.CheckSurveyOwnership(t);
                Debug.Log($"Groveton review {t.LastDecision.review}, {t.HouseholdCount}/{t.HouseholdTarget} households, "+
                    $"{t.Roads.Count} streets, {city.opened} subdivisions, {city.subdivisions.Sum(s=>s.occupied)} sold, "+
                    $"{city.available} available, {city.committed} queued, {city.remaining} needed, {city.relocations} moved. "+
                    $"{t.LastDecision.action}, {t.LastDecision.reason}.");
            }
        }
        if(t.Development.opened<1||!t.Development.subdivisions.Any(s=>s.occupied>0)||t.HouseholdCount<=initial||
            t.HouseholdCount==t.HouseholdTarget&&(t.Development.forecast>0||t.Development.committed>0))
            throw new InvalidOperationException("Groveton did not serve the new employer with surveyed lots.");
        Debug.Log("Groveton economic replay passed.");
    }

    public static void VerifyFranklinvilleGrowth()
    {
        const string code="PCW20-CO-186952-50-50-50-50-R";
        if(!WorldRecipe.TryParse(code,out var recipe))throw new InvalidOperationException(code);
        var focus=new MapPoint(358950.92463966855,442181.5585940239);
        var river=new MapPoint(358955,441354);
        Debug.Log("City replay generating Franklinville on "+code);
        var map=FarmSimulation.BuildRegion(GeneratedWorld.Generate(recipe),default,null);
        var sim=map.Towns;
        using var session=new TerrainSession(map);
        if(!session.PlaceIndustry(focus,IndustryKind.Factory))
            throw new InvalidOperationException("Could not place the original Franklinville employer.");
        double time=session.Clock.Seconds;
        sim.Advance(time+=8,session.WaterCover);
        if(!sim.Towns.TryGetValue(1,out var t)||!t.Automatic||!t.EconomicGrowth||t.Name!="Franklinville"||
            t.Center.RelativeTo(focus).sqrMagnitude>1)
            throw new InvalidOperationException("The Franklinville employment center did not match the capture.");
        Debug.Log($"Franklinville founded on road {t.Roads[0]} at ({t.Center.X:F2}, {t.Center.Z:F2}).");

        // The archive has no employer list. Add connected jobs progressively
        // toward the captured river to exercise real construction pressure.
        int first=map.Roads.NextId;
        double closest=double.PositiveInfinity;
        for(int turn=1;turn<=320;turn++)
        {
            if((turn-1)%12==0&&sim.Workplaces.Count<9)
            {
                var roads=map.Roads.PathsNear(focus,1250).Where(p=>TownSimulation.HasFrontage(p)&&
                    map.Roads.SameNetwork(map.Roads.Roads[t.Roads[0]],p))
                    .OrderBy(p=>p.Nearest(river).Point.RelativeTo(river).sqrMagnitude).ThenBy(p=>p.Road.id);
                int before=sim.Workplaces.Count;
                foreach(var r in roads)
                {
                    for(float pos=r.Length-45;pos>45&&before==sim.Workplaces.Count;pos-=28)
                    foreach(int side in new[]{1,-1})
                    {
                        var p=r.At(pos).Offset(side*35);
                        if(t.Limits.Contains(p)&&session.PlaceIndustry(p,IndustryKind.Plaza))break;
                    }
                    if(before!=sim.Workplaces.Count)break;
                }
            }
            sim.Advance(time+=8,session.WaterCover);
            if(turn%40!=0)continue;
            sim.CheckSurveyOwnership(t);
            foreach(int id in t.Roads)
            {
                if(id<first)continue;
                var road=map.Roads.Roads[id];
                if(!sim.ClearOfChannel(road))
                    throw new InvalidOperationException($"New Franklinville road {id} crossed water.");
                closest=Math.Min(closest,road.Nearest(river).Point.RelativeTo(river).magnitude);
            }
            Debug.Log($"Franklinville {turn} reviews, {t.HouseholdCount}/{t.HouseholdTarget} households, "+
                $"{sim.Workplaces.Count} employers, {t.Roads.Count} streets, {t.Development.opened} subdivisions, "+
                $"nearest new street {closest:F1} m from the old block center.");
        }
        if(t.Roads.Count<5||t.Development.opened==0||t.HouseholdCount<24)
            throw new InvalidOperationException("No substantial Franklinville construction for the river replay.");
        Debug.Log("Franklinville economic replay passed.");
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
        sim.ReplayHistoricDemand=true;
        Debug.Log("Layout comparison using sustained demand from the pre-economy captures.");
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
            if(i%100==0||i==reviews)sim.CheckSurveyOwnership(town);
            Debug.Log($"Planner {name} at {i}, {development.districts.Count} areas, {development.opened} opened, "+
                $"{development.subdivisions.Count(s=>s.Built&&s.occupied==0)} empty, "+
                $"{development.subdivisions.Count(s=>s.Built&&s.occupied==0&&s.Aged(i))} aged empty, "+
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
                s.occupied==0&&s.Aged(i))>Math.Max(2,development.opened/8)||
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
