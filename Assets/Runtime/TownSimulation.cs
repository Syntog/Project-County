using System;
using System.Collections.Generic;
using UnityEngine;
using System.Threading;
using System.Threading.Tasks;
using Stopwatch=System.Diagnostics.Stopwatch;

namespace ProjectCounty.Foundation
{
    public enum HousingType { House, Duplex, Apartment, Skyscraper }

    [Serializable]
    public struct TownHome
    {
        public double x,z;
        public float heading;
        public HousingType type;
        public TownParcel parcel;
        public MapPoint Point=>new(x,z);
    }

    [Serializable]
    public sealed class TownRecord
    {
        public int id;
        public double x,z,wait;
        public int[] roads;
        public TownHome[] homes;
        public bool stalled;
        public bool automatic;
        public int halfSize;
        public TownGrowthDecision decision;
        public MunicipalRecord municipality;
        public PlannedStreet[] streetPlan;
        public CityDevelopment development;
        public bool designDirty;
        public bool planSurveyed;
        public string roadPlanner;
    }

    [Serializable]
    public struct TownGrowthDecision
    {
        public int townId,review,roadId,homeIndex;
        public string action,reason;
        public int[] blockRoads;
        // Indices in the pre-construction household list. Rebuilding the same
        // centimeter-precision cuts on the guest avoids sending a city snapshot.
        public int[] trimmedLots,demolishedLots;
    }

    public sealed partial class TownSimulation
    {
        const float StreetLength=72;
        const float LocalGrowthRadius=1100;
        internal const int FrameSteps=96;
        const int MinimumDensity=6;
        static readonly float[] Headings={0,-16,18,-30,32,45};
        readonly TerrainMap map;
        readonly Dictionary<int,Town> towns=new();
        int nextId=1;
        double currentTime;
        readonly List<Town> schedule=new();
        int nextTurn;
        internal int NextTurn=>nextTurn;
#if COUNTY_ROAD_PLANNER
        // The Unreal host batches up to five simulated seconds per pump.
        // Several complete reviews can share one update on its worker thread.
        internal double FrameBudgetMilliseconds=65;
#else
        internal double FrameBudgetMilliseconds=2;
#endif
        long sampleStarted;
        int serviced;
        internal double ReviewSpeed {get;private set;}
        internal long CompletedReviews {get;private set;}
        static readonly TaskScheduler SurveyWorkers=new ConcurrentExclusiveSchedulerPair(
            TaskScheduler.Default,Math.Clamp(Environment.ProcessorCount/4,1,4)).ConcurrentScheduler;
        internal int LastFrameEvaluationCount {get;private set;}
        internal bool ReviewingGrowth=>founding!=null||schedule.Exists(t=>t.Review!=null);

        internal sealed class GrowthReview
        {
            internal readonly StreetReview Report=new();
            internal Town Town;
            internal IEnumerator<byte> Steps;
            internal bool Grew,Invalidated,Background;
            internal string Activity="Street survey";
            // Temporary failures (water, an edited reservation) must not
            // permanently remove a driveway from the city's inventory.
            HashSet<(int,float,int)> skipped;
            internal bool Skipped(LotSite site)=>skipped?.Contains((site.Road.Road.id,site.Travel,site.Side))==true;
            internal void Skip(LotSite site)=>(skipped??=new()).Add((site.Road.Road.id,site.Travel,site.Side));
            internal Task Waiting;
            internal CancellationTokenSource Cancellation;
            internal void End()
            {
                Cancellation?.Cancel();
                Steps?.Dispose();
                Cancellation?.Dispose();
            }
        }
        Town activeRoadPlanner;
        public IReadOnlyDictionary<int,Town> Towns=>towns;
        public event Action<Town> Changed;
        public event Action Reset;

        public sealed partial class Town
        {
            public readonly int Id;
            public readonly MapPoint Center;
            public JurisdictionMap.Area Limits {get;internal set;}
            internal readonly List<int> roads;
            internal readonly List<TownHome> homes;
            internal readonly List<Claim> Claims=new();
            internal readonly uint LayoutSeed;
            internal PlannedStreet[] plans=Array.Empty<PlannedStreet>();
            public IReadOnlyList<PlannedStreet> PlannedStreets=>plans;
            internal bool PlanDirty;
            internal GrowthReview Review;
            internal readonly FrontageInventory Frontage=new();
            internal readonly Queue<StreetReview> Recent=new();
            internal double Due;
            double minX,minZ,maxX,maxZ;
            public string Name=>Limits.Name;
            public IReadOnlyList<int> Roads=>roads;
            public IReadOnlyList<TownHome> Homes=>homes;
            public bool Stalled {get;internal set;}
            public TownGrowthDecision LastDecision {get;internal set;}

            internal Town(TownRecord record,double clock,JurisdictionMap.Area limits,TerrainMap map)
            {
                Id=record.id;Center=new MapPoint(record.x,record.z);
                region=map;
                policy=record.municipality??new MunicipalRecord();
                Limits=limits.WithOutline(policy.outline);
                Automatic=record.automatic;
                HalfSize=record.halfSize;
                LayoutSeed=SiteSeed(Center);
                plans=record.streetPlan??Array.Empty<PlannedStreet>();
                Development=record.development??new CityDevelopment();
                Redesign=record.designDirty;
                PlanDirty=!record.planSurveyed;
                roads=new List<int>(record.roads);
                homes=new List<TownHome>(record.homes.Length);
                Stalled=record.stalled;
                LastDecision=record.decision;
                Due=clock+record.wait;
                minX=maxX=Center.X;minZ=maxZ=Center.Z;
                foreach(var home in record.homes)Add(home);
#if COUNTY_ROAD_PLANNER
                // Existing saves retain their residents and await a player target.
                if(!policy.manualDemand)
                {
                    policy.manualDemand=true;
                    policy.targetHouseholds=Math.Min(99999,StreetHouseholds);
                }
#endif
            }

            internal void Add(TownHome home){homes.Add(home);StreetHouseholds+=Units(home.type);region.Towns.HouseholdMarketChanged();Expand(home.Point);}

            void Expand(MapPoint point)
            {
                minX=Math.Min(minX,point.X);maxX=Math.Max(maxX,point.X);
                minZ=Math.Min(minZ,point.Z);maxZ=Math.Max(maxZ,point.Z);
            }

            internal double SearchRadius=>Math.Max(Math.Max(Center.X-minX,maxX-Center.X),
                Math.Max(Center.Z-minZ,maxZ-Center.Z))+LocalGrowthRadius;

            internal bool Near(MapPoint point,double pad)=>point.X>=minX-pad&&point.X<=maxX+pad&&
                point.Z>=minZ-pad&&point.Z<=maxZ+pad;
        }

        internal TownSimulation(TerrainMap map)
        {
            this.map=map;
            Changed+=_=>populationRevision++;
            Reset+=()=>{populationRevision++;ruralRevision=default;};
            map.Changed+=InvalidateReview;
            map.Committed+=samples=>{
                if(samples.Length==0)return;
                int west=int.MaxValue,east=int.MinValue,south=int.MaxValue,north=int.MinValue;
                foreach(var p in samples)
                {
                    west=Math.Min(west,p.x);east=Math.Max(east,p.x);
                    south=Math.Min(south,p.z);north=Math.Max(north,p.z);
                }
                var changed=new TerrainMap.SampleArea(west,south,east,north);
                foreach(var town in schedule)
                    if(Overlaps(changed,town.Limits.SampleBounds))town.Redesign=true;
            };
            map.Roads.Reset+=CancelReview;
            map.Roads.Reset+=ResetRuralRoads;
            ResetRuralRoads();
            map.Roads.Changed+=(path,added)=>{
                TrackRuralRoad(path,added);
                if(!path.Road.generated||path.Road.type==RoadType.Arterial)
                    foreach(var town in schedule)
                        if((town!=activeRoadPlanner||path.Road.stagedArterial)&&
                            Overlaps(path.Area,town.Limits.SampleBounds))town.Redesign=true;
                if(added)CutVacantTitles(path);
                else foreach(var town in schedule)ForgetStreet(town,path);
            };
        }

        internal void InvalidateReview(TerrainMap.SampleArea area)
        {
            if(founding!=null)
            {
                var bounds=founding.Town.Limits.SampleBounds;
                if(bounds.MinX<=area.MaxX&&bounds.MaxX>=area.MinX&&bounds.MinZ<=area.MaxZ&&bounds.MaxZ>=area.MinZ)
                    founding.Invalidated=true;
            }
            foreach(var town in schedule)
            {
                double pad=town.SearchRadius+512;
                double sample=TerrainMap.Spacing;
                // An existing road can run through the far end of this jurisdiction.
                if(area.MaxX*sample<Math.Min(town.Center.X-pad,town.Limits.minX)||
                    area.MinX*sample>Math.Max(town.Center.X+pad,town.Limits.maxX)||
                    area.MaxZ*sample<Math.Min(town.Center.Z-pad,town.Limits.minZ)||
                    area.MinZ*sample>Math.Max(town.Center.Z+pad,town.Limits.maxZ))continue;
                town.Frontage.Invalidate(area);
                town.PlanDirty=true;
                if(town.Review!=null)town.Review.Invalidated=true;
            }
        }

        void CancelReview()
        {
            CancelFounding();
            foreach(var town in schedule)
            {
                town.Review?.End();
                town.Review=null;
                town.Frontage.Reset();
            }
        }

        public Town At(MapPoint point)
        {
            Town found=null;
            double best=double.PositiveInfinity;
            foreach(var town in towns.Values)
            {
                if(!town.Limits.Contains(point))continue;
                double distance=DistanceSquared(point,town.Center);
                if(distance>=best)continue;
                best=distance;found=town;
            }
            return found;
        }

        public Town InArea(string id)
        {
            if(id!=null)foreach(var town in towns.Values)if(town.Limits.Id==id)return town;
            return null;
        }

        internal bool TryPlace(MapPoint site,double time,Func<MapPoint,bool> wet,out Town town,out string error)
        {
            currentTime=time;
            town=null;
            var rules=TownGrowthRules.Current;
            if(rules==null){error="City placement is disabled because the growth rules could not be loaded.";return false;}
            if(nextId==int.MaxValue){error="No settlement identifiers remain.";return false;}
            if(!Dry(site,wet)){error="Choose dry land for the town.";return false;}
            var limits=map.BaseJurisdictions.TownLimits(nextId,site);
            if(InArea(limits.Id)!=null){error="This city is already growing.";return false;}
            if(map.BaseJurisdictions.Find(limits.Id)==null)
                foreach(var area in map.Jurisdictions.Areas)
                    if(area.IsCity&&limits.Overlaps(area)){error="Choose inside a city or farther from its limits.";return false;}
            foreach(var other in towns.Values)
                if(other.Near(site,80)){error="Choose a spot farther from the existing town.";return false;}

            uint seed=SiteSeed(site);
            var initialRoads=NearbyStreets(site,135);
            foreach(var road in initialRoads)
            {
                var lots=StarterHomes(road);
                if(lots.Count<3)continue;
                town=FoundTown(lots,road.Road.id,false);
                error=null;
                return true;
            }
            // Placing a city authorizes its own local streets even when automatic
            // regional roads and farm access are disabled.
            int firstHeading=(int)(seed%Headings.Length);
            for(int option=0;option<Headings.Length;option++)
            {
                float angle=Headings[(firstHeading+option)%Headings.Length];
                Vector2 direction=Rotate(Vector2.right,angle);
                var start=Move(site,direction,-StreetLength*.5f);
                var end=Move(site,direction,StreetLength*.5f);
                var request=RoadRequest.Between(start,end,null,type:RoadType.LocalStreet);
                if(!TryStreet(request,limits,wet,out var proposal))continue;
                var homes=StarterHomes(proposal);
                if(homes.Count<3||!map.Roads.Build(map,request,wet,out _,out int roadId))continue;
                foreach(var home in homes)home.parcel.roadId=roadId;
                town=FoundTown(homes,roadId,true);
                error=null;
                return true;
            }
            error="The town needs room for three parcels with street access.";
            return false;

            List<TownHome> StarterHomes(RoadNetwork.Path road)
            {
                if(!map.ManualRoadsOnly&&!map.IsProcedural)
                {
                    var sites=new List<LotSite>(LotSites(road,limits,site,seed,180));
                    sites.RemoveAll(candidate=>candidate.Score>=170*170);
                    sites.Sort(CompareSites);
                    var homes=new List<TownHome>(3);
                    foreach(var candidate in sites)
                    {
                        if(FitHome(candidate,limits,wet,homes,out var lot))homes.Add(lot);
                        if(homes.Count==3)break;
                    }
                    return homes;
                }
                float origin=road.Nearest(site).Distance;
                var range=map.ManualRoadsOnly?DrivewayRange(limits.SettlementPhase(site)):new Vector2(170,170);
                // The along-road distance starts at the clicked point's projection.
                var frontage=new StreetFrontage(new List<LotSite>(LotSites(road,limits,site,seed,range.y+135)));
                var result=new List<TownHome>(3);
                while(result.Count<3)
                {
                    var preferredLot=new FrontageChoice();
                    var fallback=new FrontageChoice();
                    int compared=0;
                    foreach(int index in frontage.Around(origin,range.y))
                    {
                        var candidate=frontage.Sites[index];
                        if(!map.ManualRoadsOnly&&candidate.Score>=170*170)continue;
                        if(!FitHome(candidate,limits,wet,result,out var lot,out bool preferred))continue;
                        if(preferred)
                        {
                            if(!ConsiderHousing(preferredLot,candidate,lot,result.Count))continue;
                            if(!map.IsProcedural||++compared>=HousingShortlist)break;
                        }
                        else if(Mathf.Abs(candidate.Travel-origin)<=range.x&&(!fallback.Site.HasValue||map.IsProcedural))
                            ConsiderHousing(fallback,candidate,lot,result.Count);
                    }
                    var selected=preferredLot.Site.HasValue?preferredLot.Home:fallback.Home;
                    if(selected.parcel==null)break;
                    result.Add(selected);
                }
                return result;
            }

            Town FoundTown(List<TownHome> lots,int road,bool newStreet)
            {
                int id=nextId++;
                var founded=new Town(new TownRecord{id=id,x=site.X,z=site.Z,wait=rules.tuning.version_one.growth_interval_seconds,
                    homes=lots.ToArray(),roads=new[]{road},decision=new TownGrowthDecision{townId=id,roadId=road,
                        action="Founded",reason=newStreet?"Placed starter street and three parcels":"Used three sites on an existing street"}},
                    currentTime,limits,map);
                CancelFounding();
                towns.Add(id,founded);
                schedule.Add(founded);
                foreach(var home in founded.Homes)IndexHome(founded,home);
                Changed?.Invoke(founded);
                return founded;
            }
        }

        public void Advance(double simulationTime,Func<MapPoint,bool> wet,bool simulate=true)=>
            AdvanceGrowth(simulationTime,wet,simulate,long.MaxValue,int.MaxValue);

        internal void AdvanceFrame(double simulationTime,Func<MapPoint,bool> wet,bool simulate)=>
            AdvanceGrowth(simulationTime,wet,simulate,Stopwatch.GetTimestamp()+(long)(Stopwatch.Frequency*.001*FrameBudgetMilliseconds),FrameSteps);

        void AdvanceGrowth(double simulationTime,Func<MapPoint,bool> wet,bool simulate,long deadline,int stepLimit)
        {
            LastFrameEvaluationCount=0;
            RefreshEconomy();
            if(deadline!=long.MaxValue)
            {
                long now=Stopwatch.GetTimestamp();
                if(sampleStarted==0||!simulate){sampleStarted=now;serviced=0;ReviewSpeed=0;}
                else if(now-sampleStarted>=Stopwatch.Frequency)
                {
#if COUNTY_ROAD_PLANNER
                    ReviewSpeed=schedule.Count==0?0:serviced*ReviewSeconds*
#else
                    ReviewSpeed=schedule.Count==0||TownGrowthRules.Current==null?0:serviced*TownGrowthRules.Current.tuning.version_one.growth_interval_seconds*
#endif
                        Stopwatch.Frequency/(schedule.Count*(double)(now-sampleStarted));
                    sampleStarted=now;serviced=0;
                }
            }
            if(!simulate)
            {
                CancelFounding();
                nextFounding+=Math.Max(0,simulationTime-currentTime);
                if(simulationTime>currentTime)
                    foreach(var town in towns.Values)town.Due+=simulationTime-currentTime;
#if COUNTY_ROAD_PLANNER
                tenureClock+=Math.Max(0,simulationTime-currentTime);
#endif
                currentTime=simulationTime;
                foreach(var town in schedule)
                {
                    town.Review?.End();
                    town.Review=null;
                }
                return;
            }
            currentTime=simulationTime;
            if(TownGrowthRules.Current==null)return;
#if COUNTY_ROAD_PLANNER
            AdvanceRegion(simulationTime,wet,deadline,stepLimit);
#else
            bool background=deadline!=long.MaxValue;
            double interval=TownGrowthRules.Current.tuning.version_one.growth_interval_seconds;
            AdvanceFounding(wet,interval,deadline);
            if(schedule.Count==0||Stopwatch.GetTimestamp()>=deadline)return;
            int skipped=0,completed=0;
            do
            {
                var town=schedule[nextTurn];
                nextTurn=(nextTurn+1)%schedule.Count;
                var work=town.Review;
                if(work!=null&&work.Invalidated)
                {
                    work.End();
                    town.Review=work=null;
                }
                if(town.Due>simulationTime||(background&&work?.Waiting is {IsCompleted:false}))
                {
                    skipped++;
                    continue;
                }
                skipped=0;
                if(work==null)
                {
                    work=new GrowthReview{Town=town,Background=background};
                    work.Steps=Grow(work,wet).GetEnumerator();
                    town.Review=work;
                }
                // A large city's first survey can span hundreds of small
                // steps. Share the frame in short turns weighted by the
                // number of buildings, while preserving both frame limits.
                int steps=background?Math.Min(FrameSteps/8,1+town.homes.Count/20):1;
                bool more;
                // A local street finishing its own construction is not an
                // external map edit. Keep existing neighborhood alignments.
                activeRoadPlanner=town;
                try
                {
                    do
                    {
                        LastFrameEvaluationCount++;
                        work.Report.steps++;
                        more=work.Steps.MoveNext();
                    }while(more&&--steps>0&&!work.Invalidated&&work.Waiting==null&&
                        LastFrameEvaluationCount<stepLimit&&Stopwatch.GetTimestamp()<deadline);
                }
                finally{activeRoadPlanner=null;}
                if(more)continue;
                work.End();
                town.Review=null;
                // Preserve near-term demand without replaying minutes of overdue ticks.
                double cadence=town.Cadence(interval);
                town.Due=Math.Max(town.Due+cadence,simulationTime-3*cadence);
                bool wasStalled=town.Stalled;
                town.Stalled=!work.Grew&&work.Report.independentStreets==0;
                town.RecordReview(work.Report,currentTime);
                if(!town.Stalled||wasStalled!=town.Stalled)Changed?.Invoke(town);
                ReviewBoundary(town,!town.Stalled);
                completed++;CompletedReviews++;if(background)serviced++;
            }while(skipped<schedule.Count&&(background||completed<schedule.Count)&&
                LastFrameEvaluationCount<stepLimit&&Stopwatch.GetTimestamp()<deadline);
#endif
        }

        List<RoadNetwork.Path> NearbyStreets(MapPoint center,double radius)
        {
            var sorted=new List<RoadNetwork.Path>(map.Roads.PathsNear(center,radius));
            sorted.Sort((a,b)=>a.Road.id.CompareTo(b.Road.id));
            return sorted;
        }

        void Decide(Town town,string action,string reason,int road=0,int homeIndex=-1,int[] blockRoads=null)
        {
            town.LastDecision=new TownGrowthDecision{townId=town.Id,review=town.LastDecision.review+1,
                action=action,reason=reason,roadId=road,homeIndex=homeIndex,blockRoads=blockRoads};
            NoteDevelopment(town);
        }

        // Track actual sales and construction in the saved plan. Capturing
        // diagnostics or reloading the session must never change the cadence.
        void NoteDevelopment(Town town)
        {
            var decision=town.LastDecision;
            if(decision.action=="Built home")
            {
                town.Development.lastHome=decision.review;
                RecordLotSale(town,town.homes[decision.homeIndex]);
            }
            if(decision.action=="Opened street")
            {
                town.Development.lastRoad=decision.review;
                var approaches=town.Development.approaches;
                TrackOpenRoute(town.Development,decision.roadId);
                if(decision.blockRoads!=null)
                    foreach(int other in decision.blockRoads)TrackOpenRoute(town.Development,other);
                if(approaches!=town.Development.approaches)RefreshReservations(town);
            }
        }

        internal TownGrowthDecision[] GrowthDecisions()
        {
            var result=new TownGrowthDecision[towns.Count];
            int count=0;
            foreach(var town in towns.Values)result[count++]=town.LastDecision;
            return result;
        }

        IEnumerable<byte> Grow(GrowthReview work,Func<MapPoint,bool> wet)
        {
            var town=work.Town;
            var report=work.Report;
            bool strong=StrongDemand(town);
            report.households=town.HouseholdCount;
            report.streetHouseholds=town.StreetHouseholds;
            report.unmetHouseholds=town.EconomicGrowth?Unmet(town):-1;
            report.sustainedDemand=strong;
            // A road edit, a refreshed employment network or a save can
            // interrupt a frame after publication but before the first sale.
            // Resume that same housing review without a second road budget.
            var design=town.Development;
            if(design.review==town.LastDecision.review+1&&design.openedRoads.Length>0)
            {
                report.independentRoadIds=design.openedRoads;
                report.independentStreets=design.openedRoads.Length;
                report.arterialsOpened=design.lastArterial==design.review?1:0;
                foreach(var s in design.subdivisions)if(s.opened==design.review)report.subdivisionsOpened++;
                report.development="Resumed after streets opened";
                if(design.lastAccess==design.review)report.accessDecision="Opened access to annexed land";
                report.streetAttempted=true;
            }
            else foreach(byte step in ReviewRegionalLink(work,wet))yield return step;
            if(work.Grew){report.streetDecision="Regional link";yield break;}
            if(town.EconomicGrowth&&town.HouseholdCount>=town.HouseholdTarget)
            {
                if(town.PlanDirty&&town.plans.Length>0)
                    foreach(var step in SurveyStreets(work,GrowthStreets(town),wet))yield return step;
                foreach(var step in ReviewDevelopment(work,wet))yield return step;
                report.streetDecision="Local housing demand met";
                Decide(town,"Waited","Local housing demand met");
                yield break;
            }
            var streets=GrowthStreets(town);
            var bounds=town.Limits.SampleBounds;
            streets.RemoveAll(path=>!HasFrontage(path)||path.Area.MinX>bounds.MaxX||path.Area.MaxX<bounds.MinX||
                path.Area.MinZ>bounds.MaxZ||path.Area.MaxZ<bounds.MinZ);
            // A prospective job settlement must actually place its first household
            // before reserving land or spending on a street.
            if(town.roads.Count>0&&!town.policy.awaitingDevelopment&&(town.PlanDirty||town.plans.Length==0&&town.LastDecision.review%6==0||
                town.LastDecision.review%12==11))
                foreach(var step in SurveyStreets(work,streets,wet))yield return step;
            foreach(var step in ReviewDevelopment(work,wet))yield return step;
            if(report.independentStreets>0)
            {
                streets=GrowthStreets(town);
                streets.RemoveAll(path=>!HasFrontage(path)||path.Area.MinX>bounds.MaxX||path.Area.MaxX<bounds.MinX||
                    path.Area.MinZ>bounds.MaxZ||path.Area.MaxZ<bounds.MinZ);
            }
            bool constructing=town.Development.subdivisions.Exists(s=>s.Committed);
            // Opening the surveyed approach clears the municipal request.
            // Protect the first ordinary street lot for the rest of this
            // review, including a reload between construction and housing.
            bool newAccess=town.policy.awaitingDevelopment||town.Development.lastAccess==town.LastDecision.review+1;
            work.Activity="Checking available lots";
            bool coordinated=constructing||report.independentStreets>0||
                town.Development.subdivisions.Exists(s=>s.stage==SubdivisionStage.Planned)&&
                town.LastDecision.review-town.Development.lastRoad<12;
            if(town.EconomicGrowth&&town.HouseholdTarget>=24&&town.LastDecision.review%4==3&&Upgrade(town,wet,true))
            {report.streetDecision="Scheduled housing near jobs";work.Grew=true;yield break;}
            // A steady supply of short new streets can otherwise keep the normal
            // frontage search in the core forever, even after a large annexation.
            if(RuralEnabled&&!newAccess&&town.homes.Count>=6&&town.LastDecision.review%12==9)
            {
                foreach(byte step in ReviewOutskirts(work,streets,wet))yield return step;
                if(work.Grew){report.streetDecision="Rural frontage";yield break;}
            }
            // A failed winner is not a vacancy. Try alternatives within this
            // review so the same driveway cannot indefinitely defer new roads.
            const int maxRetries=3;
            for(int attempt=0;attempt<=maxRetries;attempt++)
            {
                report.lotRetries=attempt;
                var frontage=new FrontageChoice();
                foreach(byte step in FindFrontage(work,streets,wet,frontage))yield return step;
                report.checkedFrontage=true;
                if(frontage.Site is not LotSite site)break;
                report.foundFrontage=true;

                // Sell surveyed blocks as drawn. Only hold back ordinary
                // roadside lots to open a street ahead of new households.
                if(attempt==0&&(!frontage.Reserved||frontage.Surveyed!=null)&&town.roads.Count>0&&report.independentStreets==0)
                {
                    report.streetConsidered=true;
                    bool open=!frontage.Reserved&&!coordinated&&NeedsStreetReview(town,site);
                    report.streetDecision=open?"Neighborhood street due":coordinated?
                        "Fill existing frontage while streets progress":"Fill existing frontage";
                    int target=open?0:ReserveTarget(town,strong);
                    if(target>0)
                    {
                        var reserve=new LotReserve(frontage.Home,target);
                        report.lotReserveTarget=target;
                        var probe=new FrontageChoice{Enclosed=frontage.Enclosed};
                        foreach(byte step in FindFrontage(work,streets,wet,probe,reserve))yield return step;
                        report.verifiedSpareLots=reserve.Count;
                        report.reserveSitesChecked=reserve.Checked;
                        // A truncated survey cannot establish a shortage.
                        open=!reserve.Done;
                        report.streetDecision=open?"Low supply of buildable lots":
                            reserve.Count>=target?"Enough spare lots":"Lot survey limit reached";
                    }
                    if(open)
                    {
                        report.streetAttempted=true;
                        if(constructing)report.streetDecision="Low supply, complete approved streets first";
                        else
                        {
                            work.Activity="Checking a new street";
                            // A recent opening can supply the next row of
                            // lots. Complete through links during infill and
                            // always act on a verified shortage.
                            bool linksOnly=!strong&&target==0&&town.Development.available>=5&&
                                town.LastDecision.review-town.Development.lastRoad<7;
                            if(linksOnly)report.streetDecision="Check through connections before expanding";
                            foreach(byte step in OpenStreet(work,streets,site,wet,linksOnly))yield return step;
                            if(work.Grew)yield break;
                            work.Activity="Checking available lots";
                        }
                    }
                }
                else if(attempt==0)report.streetDecision=frontage.Surveyed!=null?"Use surveyed subdivision lot":
                    frontage.Reserved?"Use surveyed block lot":
                    coordinated?"Fill existing frontage while streets progress":"First building";

                // Keep the first lot on newly annexed frontage for a street
                // home. A deep rural property can otherwise close the entire
                // approach that justified the expansion on the previous turn.
                if(!frontage.Reserved&&!newAccess&&
                    !(town.LastDecision.action=="Opened street"&&town.LastDecision.roadId==site.Road.Road.id)&&
                    GrowOutskirts(town,site,wet,frontage.Enclosed)){work.Grew=true;yield break;}
                var home=frontage.Home;
                // Comparing sites can span frames. Recheck water and ownership
                // before publishing the winner in case the surroundings changed.
                bool valid=ValidatePrepared(site,home,wet,out string why);
                if(valid&&frontage.Reserved&&frontage.Surveyed==null&&!StillReserved(home))
                {valid=false;why="Block reservation changed";}
                if(valid&&!frontage.Reserved&&frontage.Enclosed?.Overlaps(home.parcel)==true)
                {valid=false;why="Overlaps a planned block lot";}
                if(valid)
                {
                    town.Add(home);
                    IndexHome(town,home);
                    report.prioritySubdivision=home.parcel.subdivisionId;
                    Decide(town,"Built home",frontage.Surveyed!=null?"Occupied a surveyed subdivision lot":
                        town.EconomicGrowth?"Housing near local jobs":"Filled available street frontage",
                        home.parcel.roadId,town.Homes.Count-1);
                    work.Grew=true;
                    yield break;
                }
                report.RejectLot(site,"placement",why,final:true);
                work.Skip(site);
                town.Frontage.Ready.Remove((site.Road.Road.id,site.Travel,site.Side));
            }

            report.frontageExhausted=true;
            if(constructing||report.independentStreets>0)
            {
                report.streetDecision="Awaiting subdivision frontage";
                Decide(town,"Waited",report.independentStreets>0?"New streets opened":"Subdivision construction pending");
                yield break;
            }
            if(town.roads.Count>0)
            {
                // Try the wider search, extensions and short branches that a
                // speculative review with an available lot skips.
                report.streetConsidered=report.streetAttempted=true;
                report.streetDecision=report.foundFrontage?"Selected lots failed final checks":"No usable frontage";
                work.Activity="Searching for more frontage";
                foreach(byte step in OpenStreet(work,streets,null,wet))yield return step;
                if(work.Grew)yield break;
            }
            else report.streetDecision="No street in this settlement";

            work.Activity="Surveying land for expansion";
            foreach(byte step in CheckExpansion(work,wet))yield return step;
            if(work.Grew)yield break;
            if(Upgrade(town,wet)){work.Grew=true;yield break;}
            Decide(town,"Waited",town.EconomicGrowth?"No suitable frontage near jobs":"No usable frontage or street fit");
        }

        bool StillReserved(TownHome home)
        {
            if(!CurrentBlocks)return false;
            foreach(var block in Blocks)
                if(block.Ready&&block.Face.Box.Contains(home.Point))
                    foreach(var lot in block.Lots)
                        if(lot.home.parcel==home.parcel)return true;
            return false;
        }

        bool Upgrade(Town town,Func<MapPoint,bool> wet,bool jobs=false)
        {
            int eligible=0,index=-1;
            int remaining=town.HouseholdTarget-town.HouseholdCount;
            HousingType lowest=HousingType.Skyscraper;
            double best=double.PositiveInfinity;
            for(int i=0;i<town.homes.Count;i++)
            {
                var home=town.homes[i];
                if(!Dry(home.Point,wet)||!LotInside(town.Limits,home.Point))continue;
                eligible++;
                if(home.type==HousingType.Skyscraper)continue;
                double distance=DistanceSquared(home.Point,town.Center);
                if(town.EconomicGrowth)
                {
                    if(!town.CanUpgrade(home,remaining,out double appeal))continue;
                    distance-=appeal*100000;
                    if(distance>=best)continue;
                }
                else if(home.type>lowest||home.type==lowest&&distance>=best)continue;
                if(map.IsProcedural&&home.parcel?.boundary is {Length:>0}&&
                    (!map.Roads.Roads.TryGetValue(home.parcel.roadId,out var road)||!HasFrontage(road)||
                     !DryHome(home.Point,road.Nearest(home.parcel.Access),road.Profile.HalfWidth,
                         home.parcel.buildingWidth,home.parcel.buildingDepth,wet)))continue;
                index=i;lowest=home.type;best=distance;
            }
            if(index<0||eligible<MinimumDensity)return false;
            town.SetType(index,town.homes[index].type+1);
            Decide(town,"Added density",jobs?"Added housing near jobs":"Redeveloped after checking available lots and streets",
                town.homes[index].parcel?.roadId??0,index);
            return true;
        }

        bool TryStreet(RoadRequest request,JurisdictionMap.Area limits,Func<MapPoint,bool> wet,out RoadNetwork.Path path,
            RoadNetwork network=null,bool inspectProperty=false,StreetReview diagnostic=null,string labStage=null)
        {
            var preview=(network??map.Roads).Plan(map,request,wet);
            path=preview.Path;
            bool Reject(string reason){diagnostic?.Reject(request,reason,preview.Path);return false;}
            if(!preview.CanBuild)return Reject(preview.Error??"Road plan rejected");
            if(path.GradePercent>11f)return Reject("Excess grade");
            if(!StreetGround(path,wet,out var ground))return Reject(ground);
            if(IntersectsSurvey(FarmPlotGeometry.Road(path)))return Reject("Crosses a surveyed subdivision lot");
            if(!inspectProperty&&BlocksRoad(path))return Reject("Occupied property");
            if(map.Farms.BlocksRoad(path)||map.Farms.PlanCuts(path).Length>0)return Reject("Farm property");
#if COUNTY_ROAD_PLANNER
            if(labStage!=null)
            {
                // Administrative limits follow a successful plan. Only terrain, property,
                // existing towns and the physical world boundary constrain the survey.
                foreach(var station in path.Stations)
                    if(Mathf.Abs(map.GroundHeight(station.Point)-station.Height)>RoadLab.Tuning.F("gradingLimit"))
                        return Reject("Excess grading");
                if(ConflictingCity(limits,path))return Reject("Another city occupies this corridor");
                return true;
            }
#endif
            if(path.Road.turnaround)
                for(int k=0;k<16;k++)
                    if(!limits.ContainsSegment(path.Road.End,Move(path.Road.End,Rotate(Vector2.right,k*22.5f),
                        RoadNetwork.TurnaroundRadius)))return Reject("Turnaround outside limits");
            float edge=path.LandHalfWidth;
            var first=path.Stations[0];
            if(!limits.ContainsSegment(first.Offset(-edge),first.Offset(edge)))return Reject("Outside city limits");
            for(int i=1;i<path.Stations.Length;i++)
            {
                var a=path.Stations[i-1];var b=path.Stations[i];
                if(Mathf.Abs(map.GroundHeight(b.Point)-b.Height)>6)return Reject("Excess grading");
                if(!limits.ContainsSegment(a.Point,b.Point)||
                    !limits.ContainsSegment(a.Offset(-edge),b.Offset(-edge))||
                    !limits.ContainsSegment(a.Offset(edge),b.Offset(edge))||
                    !limits.ContainsSegment(b.Offset(-edge),b.Offset(edge)))return Reject("Outside city limits");
            }
            return true;
        }

        static bool LotInside(JurisdictionMap.Area limits,MapPoint point)
        {
            const float margin=6;
            var a=new MapPoint(point.X-margin,point.Z-margin);
            var b=new MapPoint(point.X+margin,point.Z-margin);
            var c=new MapPoint(point.X+margin,point.Z+margin);
            var d=new MapPoint(point.X-margin,point.Z+margin);
            return limits.ContainsSegment(a,b)&&limits.ContainsSegment(b,c)&&
                limits.ContainsSegment(c,d)&&limits.ContainsSegment(d,a);
        }

        bool Dry(MapPoint point,Func<MapPoint,bool> wet)=>ValidPoint(point)&&
            map.GroundHeight(point)>WaterFlow.SeaLevel+.12f&&(wet==null||!wet(point));

        internal bool RequiresRoad(int id)
        {
            if(ruralRoads.Contains(id))return true;
            foreach(var workplace in workplaces)if(workplace.site.parcel.roadId==id)return true;
            foreach(var town in towns.Values)
                foreach(var home in town.Homes)
                    if(home.parcel?.roadId==id)return true;
            return false;
        }

        internal bool BlocksRoad(RoadNetwork.Path path)
        {
            if(parcelIndex.Count==0)return false;
            var area=path.Area;
            var blockers=new Clipper2Lib.Paths64();
            CollectPropertyBlockers(new FarmBounds(area.MinX*TerrainMap.Spacing,area.MinZ*TerrainMap.Spacing,
                area.MaxX*TerrainMap.Spacing,area.MaxZ*TerrainMap.Spacing),blockers);
            return blockers.Count>0&&Math.Abs(Clipper2Lib.Clipper.Area(Clipper2Lib.Clipper.Intersect(
                FarmPlotGeometry.Road(path),blockers,Clipper2Lib.FillRule.NonZero)))>.5;
        }

        internal TownRecord Export(Town town,bool includePlanner=true)=>new(){id=town.Id,x=town.Center.X,z=town.Center.Z,homes=town.homes.ToArray(),
#if COUNTY_ROAD_PLANNER
            roadPlanner=includePlanner?SavePlanner(town):null,
#endif
            development=town.Development,designDirty=town.Redesign,
            automatic=town.Automatic,halfSize=town.HalfSize,municipality=town.policy.Copy(),streetPlan=town.plans,planSurveyed=!town.PlanDirty,
            roads=town.roads.ToArray(),stalled=town.Stalled,decision=town.LastDecision,wait=Math.Clamp(town.Due-currentTime,-3600,3600)};

        internal TownRecord[] Export(bool includePlanner=true)
        {
            var records=new TownRecord[towns.Count];
            int i=0;
            foreach(var town in towns.Values)records[i++]=Export(town,includePlanner);
            return records;
        }

        internal static bool Valid(TownRecord record,double extent=TerrainMap.Extent)
        {
            if(record==null||record.id<=0||record.id==int.MaxValue||!ValidPoint(new MapPoint(record.x,record.z),extent)||
                !double.IsFinite(record.wait)||record.wait< -3600||record.wait>3600||
                !ValidDecision(record.decision)||!ValidPlan(record.streetPlan,extent)||
                record.homes==null||record.homes.Length<(record.municipality?.manualDemand==true?0:record.automatic?1:3)||!ValidPolicy(record.municipality,extent)||
                (record.automatic?record.halfSize is <60 or >600:record.halfSize!=0)||
                record.roads==null||record.roads.Length<1)return false;
            var ids=new HashSet<int>();
            foreach(int road in record.roads)if(road<=0||!ids.Add(road))return false;
            if(!ValidDevelopment(record.development,extent,ids))return false;
            foreach(var home in record.homes)
                if(!ValidHome(home,extent)||record.automatic&&home.parcel?.boundary is not {Length:>0})return false;
            return ValidSales(record.development,record.homes);
        }

        static bool ValidHome(TownHome home,double extent,bool tower=false)=>ValidPoint(home.Point,extent)&&float.IsFinite(home.heading)&&
            Mathf.Abs(home.heading)<=360&&(uint)home.type<=(uint)HousingType.Skyscraper&&ValidParcel(home.parcel,extent,tower)&&
            (home.type==HousingType.House||home.parcel?.ranchId is null or 0);

        static bool ValidDecision(TownGrowthDecision decision)=>decision.review>=0&&
            decision.blockRoads is not {Length:>4096}&&
            ValidAcquisition(decision)&&
            (decision.action==null||decision.action.Length<=32)&&(decision.reason==null||decision.reason.Length<=512);

        internal void ReceiveGrowth(TownGrowthDecision decision,TownHome home,bool stalled)
        {
            if(!towns.TryGetValue(decision.townId,out var town)||!ValidDecision(decision)||
                decision.review<=town.LastDecision.review)
                throw new ArgumentException("Invalid city growth update.");
            switch(decision.action)
            {
                case "Built home":
                    if(decision.homeIndex!=town.Homes.Count||!ValidHome(home,map.ExtentMetres)||
                        home.parcel?.roadId!=decision.roadId)throw new ArgumentException("Invalid new city property.");
                    town.Add(home);
                    IndexHome(town,home);
                    break;
                case "Added density":
                    if((uint)decision.homeIndex>=town.Homes.Count||
                        (uint)home.type>(uint)HousingType.Skyscraper)
                        throw new ArgumentException("Invalid city density update.");
                    town.SetType(decision.homeIndex,home.type);
                    break;
                case "Opened street":
                    if(decision.roadId<=0||town.roads.Contains(decision.roadId)||!map.Roads.Roads.ContainsKey(decision.roadId))
                        throw new ArgumentException("Invalid new city street.");
                    if(decision.blockRoads is {Length:>0} block)
                    {
                        var seen=new HashSet<int>{decision.roadId};
                        foreach(var id in block)
                            if(!seen.Add(id)||!map.Roads.Roads.ContainsKey(id)||town.roads.Contains(id))
                                throw new ArgumentException("Invalid block project.");
                    }
                    ReceiveAcquisition(town,decision);
                    town.roads.Add(decision.roadId);
                    if(decision.blockRoads!=null)town.roads.AddRange(decision.blockRoads);
                    break;
                case "Regional link": // The regional authority owns this road.
                case "Built rural property": // Property geometry arrives through RuralAdded.
                case "Waited":
                    break;
                default:
                    throw new ArgumentException("Unknown city growth decision.");
            }
            town.Stalled=stalled;
            town.LastDecision=decision;
            NoteDevelopment(town);
            ReviewBoundary(town,!stalled);
            town.Due=currentTime+(TownGrowthRules.Current?.tuning.version_one.growth_interval_seconds??5);
            Changed?.Invoke(town);
        }

        internal static bool ValidSnapshot(TownRecord[] records,double extent=TerrainMap.Extent)
        {
            if(records==null)return true;
            var seen=new HashSet<int>();
            foreach(var record in records)if(!Valid(record,extent)||!seen.Add(record.id))return false;
            return true;
        }

        internal void Receive(TownRecord record)
        {
            if(!Valid(record,map.ExtentMetres))
                throw new ArgumentException("Invalid town update.");
            var town=Read(record);
            if(towns.TryGetValue(town.Id,out var previous))
            {
                previous.Review?.End();
                schedule[schedule.IndexOf(previous)]=town;
                RemoveClaims(previous);
            }
            else schedule.Add(town);
            towns[town.Id]=town;
            ApplyDevelopment(town,town.Development);
            foreach(var home in town.Homes)IndexHome(town,home);
            nextId=Math.Max(nextId,town.Id+1);
            economicRevision.towns=-1;
            RefreshReservations(town);
            Changed?.Invoke(town);
        }

        internal void Replace(TownRecord[] records,double seconds=0,int turn=0,
            Workplace[] industry=null,int foundingCursor=0,double foundingWait=0,RuralState ruralState=null)
        {
            CancelReview();
            currentTime=seconds;
#if COUNTY_ROAD_PLANNER
            ResetPlanners();
            RestoreOwnership(null);
            tenureClock=seconds;
#endif
            towns.Clear();schedule.Clear();nextTurn=turn;sampleStarted=0;ReviewSpeed=0;CompletedReviews=0;
            parcelIndex.Clear();
            workplaces.Clear();
            if(industry!=null)foreach(var item in industry)
            {
                workplaces.Add(item);
                IndexClaim(new Claim(item.site),false);
            }
            ResetEconomy(foundingCursor,foundingWait);
            nextId=1;
            if(records!=null)foreach(var record in records)
            {
                var town=Read(record);
                towns.Add(record.id,town);schedule.Add(town);
#if COUNTY_ROAD_PLANNER
                RestorePlanner(town,record.roadPlanner);
#endif
                ApplyDevelopment(town,town.Development);
                foreach(var home in town.Homes)IndexHome(town,home,false);
                nextId=Math.Max(nextId,record.id+1);
            }
            ReplaceRural(ruralState);
            RefreshReservations();
            Reset?.Invoke();
        }

        Town Read(TownRecord record)=>new(record,currentTime,
            map.BaseJurisdictions.TownLimits(record.id,new MapPoint(record.x,record.z),record.automatic?record.halfSize:200),map);

        static Vector2 Rotate(Vector2 direction,float angle)
        {
            float radians=angle*Mathf.Deg2Rad;
            float sin=Mathf.Sin(radians),cos=Mathf.Cos(radians);
            return new Vector2(direction.x*cos-direction.y*sin,direction.x*sin+direction.y*cos);
        }
        static MapPoint Move(MapPoint point,Vector2 direction,float distance)=>
            new(point.X+direction.x*distance,point.Z+direction.y*distance);
        static double DistanceSquared(MapPoint a,MapPoint b)=>(a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z);
        static uint SiteSeed(MapPoint point)
        {
            uint seed=unchecked((uint)Math.Round(point.X)*52733u^(uint)Math.Round(point.Z)*7867u);
            seed=(seed^(seed>>16))*0x7feb352du;
            seed=(seed^(seed>>15))*0x846ca68bu;
            return seed^(seed>>16);
        }
        bool ValidPoint(MapPoint p)=>ValidPoint(p,map.ExtentMetres);
        static bool ValidPoint(MapPoint p,double extent)=>double.IsFinite(p.X)&&double.IsFinite(p.Z)&&
            p.X>=0&&p.Z>=0&&p.X<=extent&&p.Z<=extent;
    }
}
