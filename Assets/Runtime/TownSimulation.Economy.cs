using System;
using System.Collections.Generic;
using Stopwatch=System.Diagnostics.Stopwatch;

namespace ProjectCounty.Foundation
{
    public struct EconomicOutlook
    {
        public int Score,Farms,Factories,Plazas,Groceries,Households,Jobs;
        public double MonthlyPayroll,MonthlySales,LocalGoods,ImportedGoods,ExportedGoods;
    }

    public sealed partial class TownSimulation
    {
        // A job source supports a finite number of households. Reach is in metres.
        // Network membership is captured on the main thread for immutable frontage surveys.
        internal readonly struct Employer
        {
            internal readonly MapPoint Point;
            internal readonly IndustryKind? Kind;
            internal readonly int Households,HouseholdQuints,Reach,Pull,HalfSize;
            internal readonly HashSet<int> Network;

            internal Employer(MapPoint point,IndustryKind? kind,HashSet<int> network,int? householdQuints=null)
            {
                Point=point;Kind=kind;Network=network;
                var economy=TownGrowthRules.Current.tuning.version_one.economy;
                var profile=kind switch {
                    IndustryKind.Plaza=>economy.factory_plaza,
                    IndustryKind.Factory or IndustryKind.Grocery=>economy.factory,
                    _=>economy.farm
                };
                HouseholdQuints=householdQuints??profile.households*5;Households=HouseholdQuints/5;Reach=profile.reach_m;
                Pull=kind==IndustryKind.Grocery?Math.Min(40,HouseholdQuints):profile.desirability;HalfSize=profile.starter_radius_m;
            }

            internal double Influence(MapPoint point)
            {
                double squared=DistanceSquared(point,Point);
                return squared>=Reach*Reach?0:Pull*(1-Math.Sqrt(squared)/Reach);
            }
        }

#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
        // For comparing layouts with the original pre-economy growth captures.
        // Excluded from the Windows release and disabled in all normal tests.
        internal bool ReplayHistoricDemand;
#endif

        public sealed partial class Town
        {
            public bool Automatic {get;}
            internal int HalfSize {get;}
            internal Employer[] Employers=Array.Empty<Employer>();
            int economicTarget;
            public int HouseholdTarget {get=>policy.manualDemand?policy.targetHouseholds:economicTarget;internal set=>economicTarget=value;}
#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
            public bool EconomicGrowth=>Automatic||region.IsProcedural&&!region.Towns.ReplayHistoricDemand;
#else
            public bool EconomicGrowth=>policy.manualDemand||Automatic||region.IsProcedural;
#endif
            internal int StreetHouseholds {get;private set;}
            public int HouseholdCount=>StreetHouseholds+RuralHouseholds;
            public string Stage=>Classification(Residents);

            internal static int Units(HousingType type)=>type switch {
                HousingType.Duplex=>2,HousingType.Apartment=>8,HousingType.Skyscraper=>40,_=>1
            };

            internal void SetType(int index,HousingType type)
            {
                var home=homes[index];
                StreetHouseholds+=Units(type)-Units(home.type);
                region.Towns.HouseholdMarketChanged();
                home.type=type;
                if(type!=HousingType.House&&home.parcel?.ranchId is >0)
                    home.parcel=home.parcel.WithoutRanch();
                homes[index]=home;
            }

            internal double Cadence(double interval)=>!EconomicGrowth?interval:
                interval*(HouseholdTarget switch {>=100=>.4,>=24=>.8,_=>1.5});

            internal bool CanUpgrade(TownHome home,int remaining,out double appeal)
            {
                appeal=Appeal(Employers,home.Point,home.parcel.roadId);
                var next=home.type+1;
                if(Units(next)-Units(home.type)>remaining)return false;
                return next switch {
                    HousingType.Duplex=>HouseholdTarget>=12&&appeal>=18,
                    HousingType.Apartment=>HouseholdTarget>=60&&homes.Count>=22&&appeal>=40,
                    HousingType.Skyscraper=>HouseholdTarget>=140&&homes.Count>=48&&appeal>=75,
                    _=>false
                };
            }
        }

        readonly List<Employer> employers=new(),unserved=new();
        readonly Dictionary<int,HashSet<int>> components=new();
        readonly List<FarmSimulation.Farm> newEmployers=new();
        internal void FarmAdded(FarmSimulation.Farm farm)
        {
            if(economicRevision.farms>=0)newEmployers.Add(farm);
        }
        internal void FarmsReset()
        {
            newEmployers.Clear();
            economicRevision.farms=-1;
        }
        (int roads,int farms,int industry,int towns) economicRevision=(-1,-1,-1,-1);
        GrowthReview founding;
        int nextEmployer;
        double nextFounding;
        internal int FoundingCursor=>nextEmployer;
        internal double FoundingWait=>founding==null?Math.Clamp(nextFounding-currentTime,0,3600):0;

        public EconomicOutlook EconomyAt(MapPoint point)
        {
            RefreshEconomy();
            var result=new EconomicOutlook();
            double score=0;
            int householdQuints=0;
            foreach(var source in employers)
            {
                double pull=source.Influence(point);
                if(DistanceSquared(point,source.Point)>=(double)source.Reach*source.Reach)continue;
                score+=pull*(1-score/100);
                householdQuints+=source.HouseholdQuints;
                switch(source.Kind)
                {
                    case IndustryKind.Plaza:result.Plazas++;break;
                    case IndustryKind.Grocery:result.Groceries++;break;
                    case IndustryKind.Factory:result.Factories++;break;
                    default:result.Farms++;break;
                }
            }
            foreach(var pair in workplaceEconomy)
            {
                double reach=pair.Key.kind==IndustryKind.Plaza?TownGrowthRules.Current.tuning.version_one.economy.factory_plaza.reach_m:TownGrowthRules.Current.tuning.version_one.economy.factory.reach_m;
                if(DistanceSquared(point,pair.Key.site.Point)>=reach*reach)continue;
                var business=pair.Value;
                result.Jobs+=business.Jobs;result.MonthlySales+=business.Sales;result.MonthlyPayroll+=business.Payroll;
                if(pair.Key.kind==IndustryKind.Grocery){result.LocalGoods+=business.LocalGoods;result.ImportedGoods+=business.ImportedGoods;}
                else result.ExportedGoods+=business.ExportedGoods;
            }
            result.Households=householdQuints/5;
            result.Score=(int)Math.Round(score);
            return result;
        }

        // Overlapping job markets reinforce one another, with diminishing returns.
        // A road across a river or a gap needs a real connection to qualify.
        static double Appeal(Employer[] sources,MapPoint point,int roadId)
        {
            double score=0;
            foreach(var source in sources)
                if(source.Network.Contains(roadId))score+=source.Influence(point)*(1-score/100);
            return score;
        }

        void ResetEconomy(int cursor,double wait)
        {
            newEmployers.Clear();
            economicRevision=(-1,-1,-1,-1);
            components.Clear();employers.Clear();unserved.Clear();
            workplaceEconomy=new Dictionary<Workplace,WorkplaceEconomics>();householdMarketDirty=true;
            nextEmployer=cursor;nextFounding=currentTime+wait;
        }

        internal void RefreshEconomy()
        {
            var revision=(map.Roads.TopologyRevision,map.Farms.Farms.Count,workplaces.Count,towns.Count);
            if(TownGrowthRules.Current==null)return;
            bool salesChanged=householdMarketDirty&&workplaces.Exists(s=>s.kind==IndustryKind.Grocery);
            if(economicRevision==revision&&!salesChanged){RefreshPhases(false);return;}
            RefreshStarterMarkets();
            int farmReach=TownGrowthRules.Current.tuning.version_one.economy.farm.reach_m;
            bool append=!salesChanged&&economicRevision.roads==map.Roads.TopologyRevision&&economicRevision.industry==workplaces.Count&&
                economicRevision.towns==towns.Count&&economicRevision.farms>=0&&
                economicRevision.farms+newEmployers.Count==map.Farms.Farms.Count;
            if(economicRevision.roads!=map.Roads.TopologyRevision)components.Clear();
            economicRevision=revision;
            var assigned=new Dictionary<Town,List<Employer>>();
            if(append)
            {
                // Adding a farm within an existing network leaves the other job
                // markets intact. Keep the immutable arrays in active surveys.
                foreach(var farm in newEmployers)
                {
                    if(unserved.RemoveAll(e=>DistanceSquared(e.Point,farm.Home)<(double)farmReach*farmReach)>0)
                        CancelFounding();
                    Register(farm.Home,farm.AccessRoad,null);
                }
            }
            else
            {
                CancelFounding();
                employers.Clear();unserved.Clear();
                foreach(var item in workplaces)
                    if(workplaceEconomy.TryGetValue(item,out var finances))
                        Register(item.site.Point,item.site.parcel.roadId,item.kind,finances.HouseholdQuints);
                foreach(var farm in map.Farms.Farms.Values)Register(farm.Home,farm.AccessRoad,null);
            }
            newEmployers.Clear();
            foreach(var town in schedule)
            {
                if(!assigned.TryGetValue(town,out var local)&&append)continue;
                var sources=local?.ToArray()??Array.Empty<Employer>();
                if(System.Linq.Enumerable.SequenceEqual(town.Employers,sources))continue;
                town.Employers=sources;
                town.HouseholdTarget=0;
                if(town.EconomicGrowth)
                {
                    int quints=0;
                    foreach(var source in sources)quints+=source.HouseholdQuints;
                    town.HouseholdTarget=quints/5;
                }
                town.Frontage.Reset();
                if(town.Review!=null)town.Review.Invalidated=true;
            }
            RefreshPhases(true);

            void Register(MapPoint point,int roadId,IndustryKind? kind,int? householdQuints=null)
            {
                if(!map.Roads.Roads.TryGetValue(roadId,out var path))return;
                int component=map.Roads.ComponentId(path);
                if(!components.TryGetValue(component,out var network))
                {
                    network=RoadNetwork.ConnectedTo(path);
                    components[component]=network;
                }
                var source=new Employer(point,kind,network,householdQuints);
                employers.Add(source);
                // Allocate the demand once, even if two centers can reach this employer.
                Town owner=At(point);
                if(owner!=null&&!network.Contains(owner.roads[0]))owner=null;
                if(owner==null&&map.BaseJurisdictions.CityAt(point)==null)
                {
                    double nearest=Math.Pow(Math.Min(400,source.Reach),2);
                    foreach(var town in schedule)
                    {
                        if(!town.EconomicGrowth||!network.Contains(town.roads[0]))continue;
                        double d=DistanceSquared(town.Center,point);
                        if(d<nearest){owner=town;nearest=d;}
                    }
                }
                if(owner==null)
                {
                    // Farms still supply jobs and demand to existing settlements.
                    // Only industry outside farmhouse reach can start a new one.
                    if(kind.HasValue&&kind!=IndustryKind.Grocery&&source.Households>0&&!map.Farms.NearFarmhouse(point,farmReach))
                        unserved.Add(source);
                    return;
                }
                if(!assigned.TryGetValue(owner,out var group))
                    assigned[owner]=group=append?new List<Employer>(owner.Employers):new List<Employer>();
                group.Add(source);
            }
        }

        List<RoadNetwork.Path> GrowthStreets(Town town)
        {
            var streets=town.Automatic?new List<RoadNetwork.Path>():NearbyStreets(town.Center,town.SearchRadius);
            var seen=new HashSet<int>();
            if(!town.Automatic)
            {
                foreach(var s in streets)seen.Add(s.Road.id);
                // New streets near a distant employer can be beyond the
                // founding center's search radius before the first sale.
                foreach(int id in town.roads)
                    if(seen.Add(id)&&map.Roads.Roads.TryGetValue(id,out var path))streets.Add(path);
            }
            foreach(var source in town.Employers)
            {
                if(!town.Automatic&&(source.Households<8||DistanceSquared(source.Point,town.Center)<
                    Math.Pow(Math.Max(0,town.SearchRadius-source.Reach),2)))continue;
                foreach(var path in map.Roads.PathsNear(source.Point,source.Reach))
                    if(source.Network.Contains(path.Road.id)&&seen.Add(path.Road.id))streets.Add(path);
            }
            streets.Sort((a,b)=>a.Road.id.CompareTo(b.Road.id));
            return streets;
        }

        void CancelFounding()
        {
            if(founding==null)return;
            founding.End();
            founding=null;
            nextFounding=currentTime;
        }

        // Survey one proposed settlement at a time using the ordinary parcel worker.
        // Nothing enters the directory, save or network until the first home actually fits.
        void AdvanceFounding(Func<MapPoint,bool> wet,double interval,long deadline)
        {
            if(unserved.Count==0||nextId==int.MaxValue)return;
            bool background=deadline!=long.MaxValue;
            if(founding?.Invalidated==true)CancelFounding();
            if(founding==null)
            {
                if(currentTime<nextFounding)return;
                nextFounding=currentTime+interval;
                nextEmployer%=unserved.Count;
                var source=unserved[nextEmployer];
                if(!Dry(source.Point,wet)){nextEmployer++;return;}
                var point=source.Point;
                int size=source.HalfSize;
                var limits=map.BaseJurisdictions.TownLimits(nextId,point,size);
                if(map.BaseJurisdictions.Find(limits.Id)==null)
                {
                    while(OverlapsCity(limits))
                    {
                        size/=2;
                        if(size<60){nextEmployer++;return;}
                        limits=map.BaseJurisdictions.TownLimits(nextId,point,size);
                    }
                }
                var record=new TownRecord{id=nextId,x=point.X,z=point.Z,automatic=true,halfSize=size,
                    roads=Array.Empty<int>(),homes=Array.Empty<TownHome>()};
                var proposed=new Town(record,currentTime,limits,map){Employers=new[]{source},HouseholdTarget=source.Households};
                proposed.Limits=proposed.Limits.WithActivity();
                proposed.Limits.LocalActivity.Field=PhaseField.Build(proposed);
                founding=new GrowthReview{Town=proposed,Background=background};
                founding.Steps=Grow(founding,wet).GetEnumerator();
            }
            while(!background||LastFrameEvaluationCount<FrameSteps/3&&Stopwatch.GetTimestamp()<deadline)
            {
                if(background&&founding.Waiting is {IsCompleted:false})return;
                LastFrameEvaluationCount++;
                if(founding.Steps.MoveNext())continue;
                var town=founding.Town;
                founding.End();
                founding=null;
                // A successful site drops out of the queue. Rotate past blocked sites.
                if(town.homes.Count==0){nextEmployer++;return;}
                int road=town.homes[0].parcel.roadId;
                town.roads.Add(road);
                town.Due=currentTime+town.Cadence(interval);
                town.LastDecision=new TownGrowthDecision{townId=town.Id,roadId=road,action="Founded",
                    reason="First household near local jobs"};
                nextId++;
                towns.Add(town.Id,town);
                schedule.Add(town);
                RefreshEconomy();
                Changed?.Invoke(town);
                return;
            }

            bool OverlapsCity(JurisdictionMap.Area candidate)
            {
                foreach(var area in map.Jurisdictions.Areas)
                    if(area.IsCity&&candidate.Overlaps(area))return true;
                return false;
            }
        }
    }
}
