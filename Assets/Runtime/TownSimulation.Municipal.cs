using System;
using System.Collections.Generic;
using Clipper2Lib;

namespace ProjectCounty.Foundation
{
    public enum MunicipalAction { Claim, Release, Restrict, Allow, Request, Defer, Reject, Approve, ManualExpansion }

    [Serializable] public sealed class AnnexParcel
    {
        public FarmVertex[] points;
        public PlannedStreet[] access;
        public string name;
        public int properties,farms,homes;
        public double Acres=>FarmPlotGeometry.Acres(new Paths64{FarmPlotGeometry.Path(points)});
    }

    // Keep the original world survey immutable. Only a town with a changed
    // boundary needs to store geometry. Published arrays are never edited in place.
    [Serializable] public sealed class MunicipalRecord
    {
        public string owner;
        public bool manualDemand;
        public int targetHouseholds;
        public int revision,pressure,capacity,frontier;
        public bool restricted,deferred,awaitingDevelopment;
        public FarmVertex[] outline;
        public AnnexParcel[] parcels;
        public PlannedStreet[] access;
        internal MunicipalRecord Copy()=>(MunicipalRecord)MemberwiseClone();
    }

    public sealed partial class TownSimulation
    {
        internal event Action BoundaryChanged;
        internal event Action<Town> MunicipalityChanged;

        public static string Classification(int residents)=>residents switch
        {
            <1=>"Uninhabited",<25=>"Homestead",<150=>"Hamlet",<500=>"Village",
            <2000=>"Small town",<5000=>"Town",<10000=>"Large town",<25000=>"Small city",
            <100000=>"City",<250000=>"Large city",<1000000=>"Major city",
            <5000000=>"Metropolis",_=>"Megacity"
        };

        public sealed partial class Town
        {
            readonly TerrainMap region;
            internal MunicipalRecord policy;
            public bool Claimed=>!string.IsNullOrEmpty(policy.owner);
            public bool Restricted=>policy.restricted;
            public bool Deferred=>policy.deferred;
            public int MunicipalRevision=>policy.revision;
            public int RemainingCapacity=>policy.capacity;
            internal PlannedStreet FringeStreet=>policy.access is {Length:1}?policy.access[0]:null;
            public AnnexParcel[] Proposal=>policy.parcels is {Length:>0}?policy.parcels:null;
            public int Residents {get{CountResidents();return population;}}
            public IReadOnlyDictionary<string,int> ResidentsByCounty {get{CountResidents();return distribution;}}
            readonly Dictionary<string,int> distribution=new();
            int population,ruralHouseholds,reportedHouseholds=-1,reportedFarms=-1,reportedRural=-1;
            internal int RuralHouseholds
            {
                get
                {
                    if(region.Towns.RuralHomes==0||homes.Count==0)return 0;
                    CountResidents();
                    return ruralHouseholds;
                }
            }
            JurisdictionMap.Area countedLimits;

            // County assignment follows the residence, never the headquarters.
            // A working farm contributes once and keeps its own access, land and owner.
            void CountResidents()
            {
                int farms=region.Farms.Farms.Count;
                if(countedLimits==Limits&&reportedHouseholds==StreetHouseholds&&reportedFarms==farms&&
                    reportedRural==region.Towns.RuralHomes)return;
                distribution.Clear();
                foreach(var county in region.Jurisdictions.RelatedAreas(Limits))distribution[county.Id]=0;
                population=StreetHouseholds*3;
                ruralHouseholds=0;
                if(distribution.Count==1&&region.BaseJurisdictions.CountyAt(Center) is { } only&&
                    distribution.ContainsKey(only.Id))distribution[only.Id]=population;
                else foreach(var home in homes)AddPeople(home.Point,Units(home.type)*3);
                var bounds=new FarmBounds(Limits.minX,Limits.minZ,Limits.maxX,Limits.maxZ);
                if(farms>0)foreach(var farm in region.Farms.AnnexationYards(bounds))
                    if(Limits.Contains(farm.Home)&&region.Jurisdictions.CityAt(farm.Home)?.Id==Limits.Id)
                    {population+=3;AddPeople(farm.Home,3);}
                if(region.Towns.RuralHomes>0)foreach(var claim in region.Towns.ClaimsIn(bounds))
                    if(claim.Rural!=null)foreach(var home in claim.Rural.homes)
                        if(Limits.Contains(home.Point)&&region.Jurisdictions.CityAt(home.Point)?.Id==Limits.Id)
                        {ruralHouseholds++;population+=3;AddPeople(home.Point,3);}
                reportedRural=region.Towns.RuralHomes;
                countedLimits=Limits;reportedHouseholds=StreetHouseholds;reportedFarms=farms;

                void AddPeople(MapPoint point,int count)
                {
                    string key=region.BaseJurisdictions.CountyAt(point)?.Id??"";
                    distribution.TryGetValue(key,out int current);
                    distribution[key]=current+count;
                }
            }
        }

        // Keep surveyed sites under county government until founding. Count
        // each farm and rural household in exactly one of the two columns.
        readonly Dictionary<string,int> incorporatedTotals=new();
        readonly Dictionary<string,int> ruralTotals=new();
        readonly Dictionary<string,int> siteTotals=new();
        (int Farms,int Homes,int Towns,JurisdictionMap Limits) ruralRevision;
        long censusRevision=-1;
        public int CountyResidents(string countyId)
        {
            var count=CountyCensus(countyId);
            return count.Incorporated+count.Unincorporated;
        }

        internal (int Incorporated,int Unincorporated) CountyCensus(string countyId)
        {
            Recount();
            if(countyId==null)return default;
            incorporatedTotals.TryGetValue(countyId,out int town);
            ruralTotals.TryGetValue(countyId,out int rural);
            return (town,rural);
        }

        internal int SurveyedResidents(string siteId)
        {
            Recount();
            return siteTotals.TryGetValue(siteId,out int count)?count:0;
        }

        void Recount()
        {
            // A new street house does not require locating every farmhouse
            // on the map again. A new town or an annexation does.
            var revision=(map.Farms.Farms.Count,RuralHomes,towns.Count,map.Jurisdictions);
            if(ruralRevision!=revision)
            {
                ruralTotals.Clear();
                siteTotals.Clear();
                foreach(var farm in map.Farms.Farms.Values)CountRural(farm.Home);
                foreach(var property in ruralProperties)
                    foreach(var home in property.homes)CountRural(home.Point);
                ruralRevision=revision;
            }
            else if(censusRevision==populationRevision)return;
            incorporatedTotals.Clear();
            foreach(var town in schedule)
                foreach(var entry in town.ResidentsByCounty)
                {
                    incorporatedTotals.TryGetValue(entry.Key,out int previous);
                    incorporatedTotals[entry.Key]=previous+entry.Value;
                }
            censusRevision=populationRevision;

            void CountRural(MapPoint point)
            {
                var city=map.Jurisdictions.CityAt(point);
                if(city!=null)
                {
                    if(InArea(city.Id)!=null)return;
                    siteTotals.TryGetValue(city.Id,out int n);
                    siteTotals[city.Id]=n+3;
                }
                string key=map.BaseJurisdictions.CountyAt(point)?.Id??"";
                ruralTotals.TryGetValue(key,out int previous);
                ruralTotals[key]=previous+3;
            }
        }
        long populationRevision;

        void ReviewBoundary(Town town,bool grew)
        {
            var policy=town.policy;
            if(grew&&town.LastDecision.action is "Built home" or "Built rural property" or "Opened street" or "Regional link")
            {
                policy.awaitingDevelopment=false;
                policy.access=null;
                policy.pressure=0;
            }
            if(town.EconomicGrowth&&town.HouseholdCount>=town.HouseholdTarget)policy.pressure=0;
        }

        // Only a failed search for usable lots and streets increases pressure.
        // A successful scheduled upgrade near jobs never invokes this check.
        IEnumerable<byte> CheckExpansion(GrowthReview work,Func<MapPoint,bool> wet)
        {
            var town=work.Town;
            var policy=town.policy;
            if(town.roads.Count==0||Unmet(town)==0)yield break;
            if(policy.restricted||town.Proposal!=null)
            {
                work.Report.annexation=policy.restricted?"Expansion restricted":"Awaiting review of a proposal";
                yield break;
            }
            if(policy.pressure<2&&(policy.pressure<0||town.Automatic||policy.awaitingDevelopment||
                town.homes.Exists(home=>home.type<HousingType.Apartment&&Dry(home.Point,wet))))
            {
                work.Report.annexation=policy.pressure<0?"Allow time for another frontage search":"Checking sustained demand";
                policy.pressure++;
                yield break;
            }
            if(!town.homes.Exists(home=>Dry(home.Point,wet)))
            {work.Report.annexation="No dry homes";policy.pressure=-9;yield break;}

            int revision=policy.revision,roads=map.Roads.Revision;
            int examined=0,next=0;
            var limits=town.Limits;
            AnnexParcel best=null;
            FarmVertex[] bestOutline=null;
            AnnexationAccess accessProof=null;
            double bestValue=double.NegativeInfinity;
            var served=new HashSet<int>(town.roads);
            foreach(var home in town.homes)if(home.parcel!=null)served.Add(home.parcel.roadId);
            // New land must be within reach of an occupied or city-built street.
            // Rotating the shortlist lets another side recover after an edit,
            // flooding or a failed expansion, without growing every review.
            foreach(var option in AnnexationOptions(town,wet,served))
            {
                yield return 0;
                if(ChangedDuringSurvey())yield break;
                if(option.parcel==null)continue;
                work.Report.boundaryOptions=++examined;
                next=option.next;
                var added=new Paths64{FarmPlotGeometry.Path(option.parcel.points)};
                var expanded=limits.WithOutline(option.outline);
                var proof=new AnnexationAccess();
                foreach(var step in FindAnnexationAccess(town,expanded,added,served,proof,wet))
                {
                    yield return step;
                    if(ChangedDuringSurvey())yield break;
                }
                if(proof.Served)
                {
                    // In a mature city a minimum-sized extension can require
                    // another annexation after only two sales. Compare real
                    // fits on up to four fronts, favoring existing pavement
                    // and smaller additions when the same number fit.
                    double acres=FarmPlotGeometry.Acres(added);
                    double value=proof.Lots+(proof.Street==null?.45:0)-acres*.023;
                    if(value>bestValue)
                    {
                        best=option.parcel;bestOutline=option.outline;accessProof=proof;bestValue=value;
                        work.Report.boundaryLots=proof.Lots;
                        work.Report.boundaryAcres=acres;
                    }
                    if(town.homes.Count<100||proof.Lots>=4)break;
                }
                if(examined>=4)break;
            }
            if(best!=null)
            {
                // Each option already passed TryAnnexationOutline on its own.
                policy.pressure=-9;
                policy.frontier=0;
                var access=accessProof.Street==null?null:new[]{accessProof.Street};
                if(town.Claimed)
                {
                    work.Report.annexation="Proposed "+best.name+" for approval";
                    best.access=access;
                    policy.parcels=new[]{best};policy.capacity=0;policy.deferred=false;
                }
                else
                {
                    Expand(town,bestOutline,duringReview:true);
                    policy.access=access;
                    work.Report.annexation="Approved "+best.name;
                    Decide(town,"Waited",accessProof.Street==null?"Expanded along available road frontage":
                        "Expanded for a surveyed neighborhood street");
                    work.Grew=true;
                }
                PublishPolicy(town);
                yield break;
            }
            // A built-up city with no stock should rotate to another frontage
            // sooner. Retain the longer rest for a successful expansion.
            policy.pressure=town.homes.Count>=100&&town.Development.remaining>=4&&examined>0?-3:-9;
            policy.frontier=next;
            work.Report.annexation=examined==0?"No compact dry land beside a city road":
                "No usable frontage or extension on "+examined+" surveyed parcels";

            bool ChangedDuringSurvey()=>town.policy!=policy||policy.revision!=revision||
                map.Roads.Revision!=roads||town.Limits!=limits||work.Invalidated;
        }

        // Vacant sites are an estimate at review time. Include reserved lots and
        // feasible frontage without counting several alignments of the same home.
        int Vacancies(Town town,Func<MapPoint,bool> wet)
        {
            var candidates=new List<MapPoint>();
            var plan=new BlockFrontages(this,town);
            foreach(var block in plan.Blocks)
                foreach(var lot in block.Lots)
                    if(town.Limits.Contains(lot.home.Point))candidates.Add(lot.home.Point);
            const int budget=256;
            int probes=0;
            foreach(var street in GrowthStreets(town))
            {
                if(!HasFrontage(street))continue;
                foreach(var site in LotSites(street,town.Limits,town.Center,town.LayoutSeed))
                {
                    if(++probes>budget)return candidates.Count;
                    if(plan.Covers(street,site.Side,site.Travel))continue;
                    if(candidates.Exists(p=>DistanceSquared(site.Edge,p)<24*24))continue;
                    if(FitHome(site,town.Limits,wet,null,out var home)&&!plan.Overlaps(home.parcel)&&
                        !candidates.Exists(p=>DistanceSquared(home.Point,p)<24*24))candidates.Add(home.Point);
                }
            }
            return candidates.Count;
        }

        void PublishPolicy(Town town)
        {
            town.policy.revision++;
            MunicipalityChanged?.Invoke(town);
        }

        void Expand(Town town,FarmVertex[] outline,bool duringReview=false)
        {
            var previous=town.Limits;
            town.policy.outline=outline;
            town.policy.awaitingDevelopment=true;
            town.policy.frontier=0;
            town.Limits=town.Limits.WithOutline(outline);
            town.PlanDirty=true;
            if(!duringReview){town.Review?.End();town.Review=null;}
            town.Frontage.Reset();
            if(Blocks.Count>0)
            {
                var changed=FarmPlotGeometry.Bounds(Clipper.Difference(MunicipalShape(town.Limits),
                    MunicipalShape(previous),FillRule.NonZero));
                foreach(var block in Blocks)
                {
                    var box=block.Face.Box;
                    if(!Overlaps(town.Limits.SampleBounds,box.Samples))continue;
                    // Phase depends on the nearest boundary. A retained edge
                    // closer than any moved edge at every point in this block
                    // means the interior survey remains valid.
                    var c=box.Center;
                    double dx=Math.Max(0,Math.Max(changed.Left-c.X,c.X-changed.Right));
                    double dz=Math.Max(0,Math.Max(changed.Bottom-c.Z,c.Z-changed.Top));
                    double clearance=Math.Sqrt(dx*dx+dz*dz)-Math.Sqrt(box.Width*box.Width+box.Height*box.Height)-.1;
                    if(clearance>0&&previous.NearEdge(c,(float)clearance))continue;
                    block.Invalidate("City limits changed");
                }
            }
            economicRevision=(-1,-1,-1,-1);
            CancelFounding();
            BoundaryChanged?.Invoke();

        }

        static bool Overlaps(TerrainMap.SampleArea a,TerrainMap.SampleArea b)=>
            a.MinX<=b.MaxX&&a.MaxX>=b.MinX&&a.MinZ<=b.MaxZ&&a.MaxZ>=b.MinZ;

        internal bool ManageCity(int id,MunicipalAction action,int revision,int mask,string player,bool offline,
            Func<MapPoint,bool> wet,out string status,FarmVertex[] points=null)
        {
            status="Select a developed city.";
            if(!towns.TryGetValue(id,out var town))return false;
            if(town.Claimed&&town.policy.owner!=player&&!offline)
            {status="Another player controls this city.";return false;}
            var state=town.policy;
            if(state.revision!=revision){status="The city has changed. Review the current boundary.";return false;}
            status="This action is unavailable.";
            if(action==MunicipalAction.ManualExpansion)
            {
                if(!TryManualExpansion(town,points,out var merged,out status))return false;
                state.access=null;
                Expand(town,merged);
                Clear();
                status=town.Name+" has expanded.";
            }
            else if(action==MunicipalAction.Claim)
            {
                if(town.Claimed)return false;
                state.owner=player;
                status=town.Name+" claimed. Boundaries still follow development automatically.";
            }
            else
            {
                if(!town.Claimed)return false;
                switch(action)
                {
                    case MunicipalAction.Release:
                        state.owner=null;state.restricted=false;Clear();
                        status=town.Name+" can expand independently.";
                        break;
                    case MunicipalAction.Restrict:
                        if(state.restricted)return false;
                        state.restricted=true;Clear();
                        status="Annexation requests stopped.";
                        break;
                    case MunicipalAction.Allow:
                        if(!state.restricted)return false;
                        state.restricted=false;
                        status="Annexation requests enabled.";
                        break;
                    case MunicipalAction.Request:
                        if(state.restricted||town.Proposal!=null)return false;
                        var parcels=SurveyAnnexation(town,wet);
                        if(parcels==null||parcels.Length==0)
                        {status="No eligible adjoining land was found.";return false;}
                        state.parcels=parcels;
                        state.capacity=Vacancies(town,wet);
                        status="Review the proposed land for "+town.Name+".";
                        break;
                    case MunicipalAction.Defer:
                        if(town.Proposal==null||state.deferred)return false;
                        state.deferred=true;
                        status="Request saved for later.";
                        break;
                    case MunicipalAction.Reject:
                        if(town.Proposal==null)return false;
                        Clear();status="Request rejected. City limits unchanged.";
                        break;
                    case MunicipalAction.Approve:
                        if(town.Proposal==null||state.restricted)return false;
                        if(!TryAnnexationOutline(town,state.parcels,mask,out var outline,out status))return false;
                        state.access=null;
                        for(int i=0;i<state.parcels.Length;i++)
                            if((mask&(1<<i))!=0&&state.parcels[i].access is {Length:1} street)
                            {state.access=street;break;}
                        Expand(town,outline);
                        Clear();status=town.Name+" has expanded.";
                        break;
                    default:return false;
                }
            }
            state.pressure=action is MunicipalAction.Reject or MunicipalAction.Approve or MunicipalAction.ManualExpansion?-9:0;
            PublishPolicy(town);
            return true;

            void Clear(){state.parcels=null;state.deferred=false;state.capacity=0;}
        }

        internal void ReceiveMunicipality(int id,MunicipalRecord record)
        {
            if(!towns.TryGetValue(id,out var town)||record==null||!ValidPolicy(record,map.ExtentMetres)||
                record.revision<=town.MunicipalRevision)throw new ArgumentException("Invalid municipal update.");
            bool expanded=record.outline is {Length:>0}&&!SameOutline(town.policy.outline,record.outline);
            if(expanded&&!ContainsPrevious(town.Limits,record.outline))
                throw new ArgumentException("A municipal update removed territory.");
            town.policy=record;
            if(record.manualDemand)town.HouseholdTarget=record.targetHouseholds;
            if(expanded)Expand(town,record.outline);
            MunicipalityChanged?.Invoke(town);

            static bool SameOutline(FarmVertex[] before,FarmVertex[] after)
            {
                if(before==null||before.Length!=after.Length)return false;
                for(int i=0;i<before.Length;i++)if(before[i].x!=after[i].x||before[i].z!=after[i].z)return false;
                return true;
            }
        }

        static bool ValidPolicy(MunicipalRecord record,double extent)
        {
            if(record==null)return true;
            bool pending=record.parcels is {Length:>0};
            if(record.targetHouseholds is <0 or >99999||record.revision<0||record.revision==int.MaxValue||record.owner?.Length>80||
                record.pressure is <-9 or >2||record.frontier<0||record.capacity<0||record.parcels?.Length>6||
                record.access is {Length:>1}||!ValidPlan(record.access,extent)||
                (pending||record.restricted)&&string.IsNullOrEmpty(record.owner)||
                record.restricted&&pending||record.deferred&&!pending||
                record.outline is {Length:>0}&&!ValidMunicipalPolygon(record.outline,4096,extent))return false;
            if(pending)foreach(var parcel in record.parcels)
                if(parcel==null||parcel.name==null||parcel.name.Length>96||parcel.farms<0||
                    parcel.access is {Length:>1}||!ValidPlan(parcel.access,extent)||
                    parcel.properties<0||parcel.homes<0||!ValidMunicipalPolygon(parcel.points,1024,extent))return false;
            return true;
        }

        static bool ContainsPrevious(JurisdictionMap.Area area,FarmVertex[] outline)
        {
            var expanded=area.WithOutline(outline);
            if(!expanded.Contains(area.Label,false)||expanded.SquareMiles<=area.SquareMiles)return false;
            // Compare on the same centimeter grid as the union, allowing only
            // tiny slivers where a new vertex rounded onto a diagonal edge.
            var remainder=Clipper.Difference(MunicipalShape(area),MunicipalShape(expanded),FillRule.NonZero);
            return FarmPlotGeometry.Acres(remainder)<.002;
        }

        internal static bool ValidBoundaries(JurisdictionMap basis,TownRecord[] records)
        {
            if(records==null||!Array.Exists(records,r=>r.municipality?.outline is {Length:>0}))return true;
            var limits=new List<JurisdictionMap.Area>();
            foreach(var area in basis.Areas)if(area.IsCity)limits.Add(area);
            foreach(var record in records)
            {
                var site=basis.TownLimits(record.id,new MapPoint(record.x,record.z),record.automatic?record.halfSize:200);
                if(basis.Find(site.Id)==null)limits.Add(site);
            }
            foreach(var record in records)
            {
                if(record.municipality?.outline is not {Length:>0} outline)continue;
                var original=basis.TownLimits(record.id,new MapPoint(record.x,record.z),record.automatic?record.halfSize:200);
                if(!ContainsPrevious(original,outline))return false;
                var expanded=original.WithOutline(outline);
                foreach(var other in limits)
                    if(other.Id!=original.Id&&other.Overlaps(expanded)&&
                        FarmPlotGeometry.Overlaps(MunicipalShape(other),MunicipalShape(expanded)))return false;
                limits.Add(expanded);
            }
            return true;
        }
    }
}
