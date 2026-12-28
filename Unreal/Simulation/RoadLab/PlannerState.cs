using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using RoadLab;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    // Sites are numbered relative to a town's founding street. Only the map's
    // land registry, physical road graph, block tracer and claim index are shared.
    sealed partial class TownPlanner(Town owner)
    {
        internal Town Town=owner;
        internal string Pending;
        internal PlanGrid Grid;
        internal readonly List<Tract> Tracts=new();
        internal readonly Dictionary<PlanSite,Tract> Platted=new();
        internal readonly Dictionary<PlanSide,Tract> PlanEdges=new();
        internal readonly HashSet<PlanSite> DeferredSites=new();
        internal readonly Dictionary<PlanSite,(int due,Holding[] owners)> RefusedSites=new();
        internal readonly HashSet<PlanSite> Frontier=new(){new(0,0)};
        internal string LastSiteFailure,Stop;
        internal readonly Dictionary<PlanSite,FlowSite> FlowSites=new();
        internal readonly Dictionary<PlanSite,List<Approach>> Arrivals=new();
        internal readonly List<Passage> Crossings=new();
        internal readonly Dictionary<LabRoute,(Claim Blocker,MapPoint From,MapPoint To)> BlockedSurveys=new();
        internal Dictionary<Block,Tract[]> BlockOwners=new();
        internal Dictionary<Paths64,Tract> EnclosedLand=new();
        internal Dictionary<Paths64,Tract[]> SharedOwners=new();
        internal int OwnerRevision=-1,OwnerPlans=-1,OwnerReleases=-1,SurveyCursor;

        internal readonly Dictionary<int,CountryRoad> CountryRoads=new();
        internal readonly Dictionary<TownParcel,RuralAddress> Addresses=new();
        internal readonly Queue<Tip> CountyTips=new();
        internal readonly HashSet<PlanSite> RuralVisited=new();
        internal readonly Dictionary<PlanSite,Spine> CountySpines=new();
        internal readonly Dictionary<int,int> StarterEnds=new();
        internal readonly List<(MapPoint Start,MapPoint End,Paths64 Strip,FarmBounds Box)> Reserves=new();
        internal readonly HashSet<int> FeederAttempts=new();
        internal readonly HashSet<PlanSite> Alternatives=new();
        internal readonly List<RuralDistrict> Districts=new();
        internal readonly Dictionary<PlanSite,RuralDistrict> Catchments=new();
        internal readonly Dictionary<PlanSite,(MapPoint A,MapPoint B,Paths64 Strip,FarmBounds Box)> PlannedLinks=new();
        internal readonly Queue<Bank> Banks=new();
        internal int RuralSkips,RuralStalls;
        internal readonly Dictionary<int,int> LaneSales=new();
        internal readonly Dictionary<int,Service> Services=new();
        internal TrafficView[] Traffic=[];
        internal readonly List<Upgrade> Upgrades=new();
        internal int LastCount=-1,LastGraph=-1,RemovalStamp=-1,LastApproachSearch=-1;
        internal bool PendingWork;
    }

    // The host completes one planner operation at a time. External queries
    // resolve their own town without changing the current operation's context.
    readonly Dictionary<int,TownPlanner> planners=new();
    TownPlanner planner=new(null);
    Town countyTown { get=>planner.Town; set=>planner.Town=value; }
    PlanGrid grid { get=>planner.Grid; set=>planner.Grid=value; }
    internal List<Tract> tracts=>planner.Tracts;
    Dictionary<PlanSite,Tract> platted=>planner.Platted;
    Dictionary<PlanSide,Tract> planEdges=>planner.PlanEdges;
    HashSet<PlanSite> deferredSites=>planner.DeferredSites;
    Dictionary<PlanSite,(int due,Holding[] owners)> refusedSites=>planner.RefusedSites;
    HashSet<PlanSite> frontier=>planner.Frontier;
    string lastSiteFailure { get=>planner.LastSiteFailure; set=>planner.LastSiteFailure=value; }
    internal string LabPlanStop { get=>planner.Stop; private set=>planner.Stop=value; }
    Dictionary<PlanSite,FlowSite> flowSites=>planner.FlowSites;
    Dictionary<PlanSite,List<Approach>> arrivals=>planner.Arrivals;
    List<Passage> crossings=>planner.Crossings;
    Dictionary<LabRoute,(Claim Blocker,MapPoint From,MapPoint To)> blockedSurveys=>planner.BlockedSurveys;
    ref Dictionary<Block,Tract[]> blockOwners=>ref planner.BlockOwners;
    ref Dictionary<Paths64,Tract> enclosedLand=>ref planner.EnclosedLand;
    ref Dictionary<Paths64,Tract[]> sharedOwners=>ref planner.SharedOwners;
    ref int ownerRevision=>ref planner.OwnerRevision;
    ref int ownerPlans=>ref planner.OwnerPlans;
    ref int ownerReleases=>ref planner.OwnerReleases;
    ref int surveyCursor=>ref planner.SurveyCursor;
    internal Dictionary<int,CountryRoad> countryRoads=>planner.CountryRoads;
    internal Dictionary<TownParcel,RuralAddress> addresses=>planner.Addresses;
    Queue<Tip> countyTips=>planner.CountyTips;
    HashSet<PlanSite> ruralVisited=>planner.RuralVisited;
    Dictionary<PlanSite,Spine> countySpines=>planner.CountySpines;
    Dictionary<int,int> starterEnds=>planner.StarterEnds;
    List<(MapPoint Start,MapPoint End,Paths64 Strip,FarmBounds Box)> reserves=>planner.Reserves;
    HashSet<int> feederAttempts=>planner.FeederAttempts;
    HashSet<PlanSite> countyAlternatives=>planner.Alternatives;
    List<RuralDistrict> districts=>planner.Districts;
    Dictionary<PlanSite,RuralDistrict> catchments=>planner.Catchments;
    Dictionary<PlanSite,(MapPoint A,MapPoint B,Paths64 Strip,FarmBounds Box)> plannedLinks=>planner.PlannedLinks;
    Queue<Bank> banks=>planner.Banks;
    internal ref int ruralSkips=>ref planner.RuralSkips;
    ref int ruralStalls=>ref planner.RuralStalls;
    Dictionary<int,int> laneSales=>planner.LaneSales;
    Dictionary<int,Service> services=>planner.Services;
    internal ref TrafficView[] traffic=>ref planner.Traffic;
    internal List<Upgrade> upgrades=>planner.Upgrades;
    ref int lastCount=>ref planner.LastCount;
    ref int lastGraph=>ref planner.LastGraph;
    ref bool pendingWork=>ref planner.PendingWork;

    internal void ResetPlanners()
    {
        planners.Clear();
        planner=new(null);
        roadEdits.Clear();
    }

    internal void RestorePlanner(Town town,string data)
    {
        // Replace loads towns before ownership. Resolve deed references after
        // the registry exists, and leave inactive towns' saves byte-for-byte intact.
        if(string.IsNullOrEmpty(data))planners.Remove(town.Id);
        else planners[town.Id]=new(town){Pending=data};
    }

    internal string SavePlanner(Town town)
    {
        if(!planners.TryGetValue(town.Id,out var state)||state.Town!=town)return null;
        return state.Pending??(state.Grid==null?null:state.Save());
    }

    TownPlanner PlannerFor(Town town)
    {
        if(!planners.TryGetValue(town.Id,out var state)||state.Town!=town)return null;
        if(state.Pending!=null)
            planners[town.Id]=state=TownPlanner.Load(this,town,state.Pending);
        return state;
    }

    internal IEnumerable<Tract> PlannedTracts(Town town)=>PlannerFor(town)?.Tracts??Enumerable.Empty<Tract>();
    internal bool HasPlanner(Town town)=>planners.TryGetValue(town.Id,out var state)&&state.Town==town&&
        (state.Grid!=null||state.Pending!=null);

    internal bool ActivatePlanner(Town town)
    {
        planner=PlannerFor(town)??(planners[town.Id]=new(town));
        if(grid==null)return false;
        var roads=map.Roads.Roads;
        if(!roads.TryGetValue(grid.Access.Road.id,out var access))
        {
            // Keep the original projection so future cells meet the same
            // survey boundaries even after the player removes the first road.
            foreach(int id in town.roads)if(roads.TryGetValue(id,out access))break;
            if(access==null)return false;
        }
        grid.Access=access;
        // Every addition increments both values. Recheck stale frontage only
        // after removals, including those made by a different city's crew.
        int stamp=map.Roads.Revision-roads.Count;
        if(planner.RemovalStamp!=stamp)
        {
            planner.RemovalStamp=stamp;
            foreach(int id in countryRoads.Keys.Where(id=>!roads.ContainsKey(id)).ToArray())
            {
                countryRoads.Remove(id);
                laneSales.Remove(id);
                services.Remove(id);
            }
            foreach(var site in countySpines.Keys.Where(site=>!countryRoads.ContainsKey(countySpines[site].Id)).ToArray())
            {
                countySpines.Remove(site);
                countyAlternatives.Remove(site);
            }
            foreach(int sign in starterEnds.Keys.Where(sign=>!countryRoads.ContainsKey(starterEnds[sign])).ToArray())
                starterEnds.Remove(sign);
            for(int n=banks.Count;n>0;n--)
            {
                var bank=banks.Dequeue();
                if(countryRoads.ContainsKey(bank.Road.Road.id))banks.Enqueue(bank);
            }
            foreach(var (site,links) in arrivals)
            {
                links.RemoveAll(a=>a.Line.builtId>0&&!roads.ContainsKey(a.Line.builtId));
                if(links.Count==0&&site.X!=0)frontier.Remove(site);
            }
            foreach(var q in tracts)
            {
                q.Shared.RemoveAll(id=>!roads.ContainsKey(id));
                // A player edit may have published a copy of the planning record.
                if(q.Id<=town.Development.districts.Count&&town.Development.districts[q.Id-1].id==q.Id)
                    q.District=town.Development.districts[q.Id-1];
            }
        }
        return true;
    }
}
