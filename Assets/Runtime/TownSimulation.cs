using System;
using System.Collections.Generic;
using UnityEngine;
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
        public TownGrowthDecision decision;
    }

    [Serializable]
    public struct TownGrowthDecision
    {
        public int townId,review,roadId,homeIndex;
        public string action,reason;
    }

    public sealed partial class TownSimulation
    {
        const float StreetLength=72;
        const float LocalGrowthRadius=1100;
        internal const int MaximumHomes=2048;
        const int MaximumTowns=256;
        const int MinimumDensity=6;
        static readonly float[] Headings={0,-16,18,-30,32,45};
        static readonly float[][] StreetTurns={
            new[]{90f,-90f,0f,28f,-28f,55f,-55f},
            new[]{70f,-70f,0f,35f,-35f,90f,-90f},
            new[]{0f,30f,-30f,66f,-66f,90f,-90f}
        };
        static readonly float[][] StreetLengths={
            new[]{84f,60f,40f},new[]{66f,52f,38f},new[]{96f,68f,45f}
        };
        static readonly float[] Spacing={47,42,52};
        readonly TerrainMap map;
        readonly Dictionary<int,Town> towns=new();
        int nextId=1;
        double currentTime;
        GrowthReview review;
        internal int LastFrameEvaluationCount {get;private set;}
        internal bool ReviewingGrowth=>review!=null;

        sealed class GrowthReview
        {
            internal Town Town;
            internal IEnumerator<byte> Steps;
            internal bool Grew,Invalidated;
        }
        public IReadOnlyDictionary<int,Town> Towns=>towns;
        public event Action<Town> Changed;
        public event Action Reset;

        public sealed class Town
        {
            public readonly int Id;
            public readonly MapPoint Center;
            public readonly JurisdictionMap.Area Limits;
            internal readonly List<int> roads;
            internal readonly List<TownHome> homes;
            internal readonly List<Claim> Claims=new();
            internal readonly uint LayoutSeed;
            internal int Layout => (int)(LayoutSeed%3);
            internal double Due;
            double minX,minZ,maxX,maxZ;
            public string Name=>Limits.Name;
            public IReadOnlyList<int> Roads=>roads;
            public IReadOnlyList<TownHome> Homes=>homes;
            public bool Stalled {get;internal set;}
            public TownGrowthDecision LastDecision {get;internal set;}

            internal Town(TownRecord record,double clock,JurisdictionMap.Area limits)
            {
                Id=record.id;Center=new MapPoint(record.x,record.z);Limits=limits;
                LayoutSeed=SiteSeed(Center);
                roads=new List<int>(record.roads);
                homes=new List<TownHome>(record.homes);
                Stalled=record.stalled;
                LastDecision=record.decision;
                Due=clock+record.wait;
                minX=maxX=Center.X;minZ=maxZ=Center.Z;
                foreach(var home in homes)Expand(home.Point);
            }

            internal void Add(TownHome home){homes.Add(home);Expand(home.Point);}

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
            map.Changed+=InvalidateReview;
            map.Roads.Reset+=CancelReview;
        }

        internal void InvalidateReview(TerrainMap.SampleArea area)
        {
            if(review==null)return;
            var town=review.Town;
            const double sample=TerrainMap.Spacing;
            double radius=town.SearchRadius+512;
            if(area.MaxX*sample<town.Center.X-radius||area.MinX*sample>town.Center.X+radius||
                area.MaxZ*sample<town.Center.Z-radius||area.MinZ*sample>town.Center.Z+radius)return;
            review.Invalidated=true;
        }

        void CancelReview()
        {
            review?.Steps.Dispose();
            review=null;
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
            if(towns.Count>=MaximumTowns||nextId==int.MaxValue){error="This map has reached its town limit.";return false;}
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
                var candidates=new List<LotSite>();
                foreach(var candidate in LotSites(road,limits,site,seed))
                    if(candidate.Score<170*170)candidates.Add(candidate);
                candidates.Sort((a,b)=>{int score=a.Score.CompareTo(b.Score);return score==0?a.Side.CompareTo(b.Side):score;});
                var result=new List<TownHome>(3);
                foreach(var candidate in candidates)
                {
                    if(!FitHome(candidate,limits,site,seed,wet,result,out var lot))continue;
                    result.Add(lot);
                    if(result.Count==3)break;
                }
                return result;
            }

            Town FoundTown(List<TownHome> lots,int road,bool newStreet)
            {
                int id=nextId++;
                var founded=new Town(new TownRecord{id=id,x=site.X,z=site.Z,wait=rules.tuning.version_one.growth_interval_seconds,
                    homes=lots.ToArray(),roads=new[]{road},decision=new TownGrowthDecision{townId=id,roadId=road,
                        action="Founded",reason=newStreet?"Placed starter street and three parcels":"Used three sites on an existing street"}},
                    currentTime,limits);
                towns.Add(id,founded);
                foreach(var home in founded.Homes)IndexHome(founded,home);
                Changed?.Invoke(founded);
                return founded;
            }
        }

        public void Advance(double simulationTime,Func<MapPoint,bool> wet,bool simulate=true)=>
            AdvanceGrowth(simulationTime,wet,simulate,long.MaxValue,int.MaxValue);

        internal void AdvanceFrame(double simulationTime,Func<MapPoint,bool> wet,bool simulate)=>
            AdvanceGrowth(simulationTime,wet,simulate,Stopwatch.GetTimestamp()+Stopwatch.Frequency/550,12);

        void AdvanceGrowth(double simulationTime,Func<MapPoint,bool> wet,bool simulate,long deadline,int stepLimit)
        {
            LastFrameEvaluationCount=0;
            if(!simulate)
            {
                if(simulationTime>currentTime)
                    foreach(var town in towns.Values)town.Due+=simulationTime-currentTime;
                currentTime=simulationTime;
                CancelReview();
                return;
            }
            currentTime=simulationTime;
            if(towns.Count==0||TownGrowthRules.Current==null)return;
            if(review!=null&&review.Invalidated)CancelReview();
            if(review==null)
            {
                Town due=null;
                foreach(var town in towns.Values)
                    if(town.Due<=simulationTime&&(due==null||town.Due<due.Due||town.Due==due.Due&&town.Id<due.Id))due=town;
                if(due==null)return;
                review=new GrowthReview{Town=due};
                review.Steps=Grow(review,wet).GetEnumerator();
            }
            do
            {
                LastFrameEvaluationCount++;
                if(review.Steps.MoveNext())continue;
                var completed=review;
                CancelReview();
                var town=completed.Town;
                town.Due+=TownGrowthRules.Current.tuning.version_one.growth_interval_seconds;
                bool wasStalled=town.Stalled;
                town.Stalled=!completed.Grew;
                if(completed.Grew||wasStalled!=town.Stalled)Changed?.Invoke(town);
                return;
            }while(LastFrameEvaluationCount<stepLimit&&Stopwatch.GetTimestamp()<deadline);
        }

        List<RoadNetwork.Path> NearbyStreets(MapPoint center,double radius)
        {
            var sorted=new List<RoadNetwork.Path>(map.Roads.PathsNear(center,radius));
            sorted.Sort((a,b)=>a.Road.id.CompareTo(b.Road.id));
            return sorted;
        }

        void Decide(Town town,string action,string reason,int road=0,int homeIndex=-1)=>
            town.LastDecision=new TownGrowthDecision{townId=town.Id,review=town.LastDecision.review+1,
                action=action,reason=reason,roadId=road,homeIndex=homeIndex};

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
            var streets=NearbyStreets(town.Center,town.SearchRadius);
            var bounds=town.Limits.SampleBounds;
            streets.RemoveAll(path=>!HasFrontage(path)||path.Area.MinX>bounds.MaxX||path.Area.MaxX<bounds.MinX||
                path.Area.MinZ>bounds.MaxZ||path.Area.MaxZ<bounds.MinZ);
            if(town.homes.Count<MaximumHomes)
            {
                var candidates=new List<LotSite>();
                foreach(var path in streets)
                {
                    candidates.AddRange(LotSites(path,town.Limits,town.Center,town.LayoutSeed));
                    yield return 0;
                }
                candidates.Sort((a,b)=>
                {
                    int order=a.Score.CompareTo(b.Score);
                    if(order==0)order=a.Road.Road.id.CompareTo(b.Road.Road.id);
                    if(order==0)order=a.Travel.CompareTo(b.Travel);
                    if(order==0)order=a.Side.CompareTo(b.Side);
                    return order;
                });
                foreach(var site in candidates)
                {
                    if(!FitHome(site,town.Limits,town.Center,town.LayoutSeed,wet,null,out var home))
                    {
                        yield return 0;
                        continue;
                    }
                    town.Add(home);
                    IndexHome(town,home);
                    Decide(town,"Built home","Filled available street frontage",home.parcel.roadId,town.Homes.Count-1);
                    work.Grew=true;
                    yield break;
                }
            }

            bool reachedLimits=town.homes.Count>=MaximumHomes||streets.Exists(path=>
                NearTownEdge(path.Road.Start)||NearTownEdge(path.Road.End));
            bool NearTownEdge(MapPoint point)=>town.Limits.Contains(point)&&town.Limits.NearEdge(point,StreetLength+6);
            RoadRequest? street=null;
            double bestStreet=double.PositiveInfinity;
            string streetReason=null;
            List<TownHome> streetSites=null;
            int reviewed=0;
            bool preferJunction=town.roads.Count>1&&(town.Layout!=2||town.roads.Count%3==0);
            int first=town.LastDecision.action=="Waited"&&streets.Count>0?
                town.LastDecision.review%streets.Count:0;
            for(int i=0;i<streets.Count;i++)
            {
                var path=streets[(first+i)%streets.Count];
                var start=path.Stations[0];var end=path.Stations[^1];
                if(preferJunction)
                    foreach(byte step in TrySideStreet(path))yield return step;
                foreach(byte step in TryEnd(end,end.Direction,path.Road.id))yield return step;
                foreach(byte step in TryEnd(start,-start.Direction,0))yield return step;
                if(!preferJunction&&town.roads.Count>1)
                    foreach(byte step in TrySideStreet(path))yield return step;
                if(reviewed>=24)break;
            }
            if(street.HasValue&&TryStreet(street.Value,town.Limits,wet,out _)&&
                streetSites.FindAll(home=>DryParcel(FarmPlotGeometry.Paths(home.parcel.boundary),
                    map.GroundHeight(home.Point),wet)).Count>=TownGrowthRules.Current.tuning.version_one.minimum_street_sites&&
                map.Roads.Build(map,street.Value,wet,out _,out int id))
            {
                town.roads.Add(id);
                Decide(town,"Opened street",streetReason,id);
                work.Grew=true;
                yield break;
            }
            if(reachedLimits&&Upgrade(town,wet)){work.Grew=true;yield break;}
            Decide(town,"Waited","No usable frontage or street fit");

            IEnumerable<byte> TrySideStreet(RoadNetwork.Path path)
            {
                if(path.Road.type is RoadType.Interstate or RoadType.RegionalHighway||path.Length<70)yield break;
                var near=path.Nearest(town.Center);
                float middle=Mathf.Clamp(near.Distance,25,path.Length-25);
                float gap=Spacing[town.Layout];
                for(int i=0;i<3;i++)
                {
                    float distance=middle+(i==0?0:i==1?gap:-gap);
                    if(distance<25||distance>path.Length-25)continue;
                    var at=path.At(distance);
                    if(!town.Limits.Contains(at.Point)||path.Junctions.Exists(node=>DistanceSquared(at.Point,node.Point)<gap*gap))
                        continue;
                    Vector2 across=new(-at.Direction.y,at.Direction.x);
                    if(((town.LayoutSeed+(uint)town.roads.Count)&1)==0)across=-across;
                    foreach(byte step in Extend(at,across,0,true))yield return step;
                    foreach(byte step in Extend(at,-across,0,true))yield return step;
                }
            }

            IEnumerable<byte> TryEnd(RoadNetwork.Station end,Vector2 outward,int continuation)
            {
                if(!town.Limits.Contains(end.Point))yield break;
                foreach(byte step in Extend(end,outward,continuation,false))yield return step;
            }

            IEnumerable<byte> Extend(RoadNetwork.Station end,Vector2 outward,int continuation,bool sideStreet)
            {
                if(town.homes.Count>=MaximumHomes||town.roads.Count>=MaximumHomes||reviewed>=24)yield break;
                float[] turns=StreetTurns[town.Layout],lengths=StreetLengths[town.Layout];
                bool firstExtension=town.roads.Count==1;
                int turnCount=sideStreet?2:turns.Length;
                float handedness=((town.LayoutSeed+(uint)town.roads.Count)&1)==0?1:-1;
                int minimumSites=TownGrowthRules.Current.tuning.version_one.minimum_street_sites;
                foreach(float length in lengths)
                for(int i=0;i<turnCount;i++)
                {
                    if(reviewed>=24)yield break;
                    float turn=sideStreet?(i==0?0:26*handedness):i==0&&firstExtension?0:turns[i]*handedness;
                    if(firstExtension&&!sideStreet&&i>0&&turn==0)turn=turns[0]*handedness;
                    MapPoint destination=Move(end.Point,Rotate(outward,turn),length);
                    if(!town.Limits.ContainsSegment(end.Point,destination))continue;
                    bool curved=Mathf.Abs(turn) is >=24 and <=55;
                    MapPoint? control=curved?Move(end.Point,outward,length*.55f):null;
                    var request=RoadRequest.Between(end.Point,destination,control,continuation,RoadType.LocalStreet);
                    reviewed++;
                    bool valid=TryStreet(request,town.Limits,wet,out var proposal);
                    yield return 0;
                    if(!valid||
                        proposal.Road.startRoadId==0||proposal.Road.endRoadId==proposal.Road.startRoadId||
                        !HasStreetRoom(proposal,Spacing[town.Layout]))continue;
                    var sites=new List<TownHome>(minimumSites+1);
                    foreach(var site in LotSites(proposal,town.Limits,town.Center,town.LayoutSeed))
                    {
                        if(FitHome(site,town.Limits,town.Center,town.LayoutSeed,wet,sites,out var lot))sites.Add(lot);
                        if(sites.Count>minimumSites)break;
                        yield return 0;
                    }
                    if(sites.Count<minimumSites)continue;
                    bool link=proposal.Road.endRoadId!=0;
                    double score=proposal.Length/sites.Count+(sideStreet==preferJunction?0:7)+
                        (curved?(town.Layout==1?-8:4):0)-(link?13:0)+Mathf.Abs(turn)*.07+
                        Math.Sqrt(DistanceSquared(end.Point,town.Center))*.025;
                    if(score>=bestStreet)continue;
                    bestStreet=score;street=request;streetSites=sites;
                    streetReason=link?"Linked existing streets and opened frontage":
                        curved?"A curved branch opened usable lots":sideStreet?"A side street opened usable lots":
                        "Extended a street to open usable lots";
                }
            }
        }

        bool HasStreetRoom(RoadNetwork.Path proposal,float spacing)
        {
            // The shared junction is expected. Check parallel clearance once the
            // streets have separate frontage.
            for(float distance=18;distance<proposal.Length-10;distance+=12)
            {
                var section=proposal.At(distance);
                var nearby=map.Roads.Pick(section.Point,spacing,out _);
                if(nearby==null)continue;
                var other=nearby.Nearest(section.Point);
                if(other.Distance>9&&other.Distance<nearby.Length-9&&
                    Mathf.Abs(Vector2.Dot(section.Direction,other.Direction))>.82f)return false;
            }
            return true;
        }

        bool Upgrade(Town town,Func<MapPoint,bool> wet)
        {
            int eligible=0,index=-1;
            HousingType lowest=HousingType.Skyscraper;
            double best=double.PositiveInfinity;
            for(int i=0;i<town.homes.Count;i++)
            {
                var home=town.homes[i];
                if(!Dry(home.Point,wet)||!LotInside(town.Limits,home.Point))continue;
                eligible++;
                if(home.type==HousingType.Skyscraper||home.type>lowest)continue;
                double distance=DistanceSquared(home.Point,town.Center);
                if(home.type==lowest&&distance>=best)continue;
                index=i;lowest=home.type;best=distance;
            }
            if(index<0||eligible<MinimumDensity)return false;
            var upgraded=town.homes[index];
            upgraded.type++;
            town.homes[index]=upgraded;
            Decide(town,"Added density","Upgraded a home within its existing property",upgraded.parcel?.roadId??0,index);
            return true;
        }

        bool TryStreet(RoadRequest request,JurisdictionMap.Area limits,Func<MapPoint,bool> wet,out RoadNetwork.Path path)
        {
            var preview=map.Roads.Plan(map,request,wet);
            path=preview.Path;
            if(!preview.CanBuild||path.GradePercent>11||BlocksRoad(path)||map.Farms.BlocksRoad(path)||
                map.Farms.PlanCuts(path).Length>0)return false;
            float edge=path.Profile.HalfWidth;
            var first=path.Stations[0];
            if(!limits.ContainsSegment(first.Offset(-edge),first.Offset(edge)))return false;
            for(int i=1;i<path.Stations.Length;i++)
            {
                var a=path.Stations[i-1];var b=path.Stations[i];
                if(Mathf.Abs(map.GroundHeight(b.Point)-b.Height)>6||
                    !limits.ContainsSegment(a.Point,b.Point)||
                    !limits.ContainsSegment(a.Offset(-edge),b.Offset(-edge))||
                    !limits.ContainsSegment(a.Offset(edge),b.Offset(edge))||
                    !limits.ContainsSegment(b.Offset(-edge),b.Offset(edge)))return false;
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

        internal bool HasHomeNear(MapPoint point,float radius)
        {
            foreach(var town in towns.Values)
            {
                if(!town.Near(point,radius))continue;
                foreach(var home in town.homes)
                    if(DistanceSquared(home.Point,point)<radius*radius)return true;
            }
            return false;
        }

        internal bool RequiresRoad(int id)
        {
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

        internal TownRecord Export(Town town)=>new(){id=town.Id,x=town.Center.X,z=town.Center.Z,homes=town.homes.ToArray(),
            roads=town.roads.ToArray(),stalled=town.Stalled,decision=town.LastDecision,wait=Math.Clamp(town.Due-currentTime,-3600,3600)};

        internal TownRecord[] Export()
        {
            var records=new TownRecord[towns.Count];
            int i=0;
            foreach(var town in towns.Values)records[i++]=Export(town);
            return records;
        }

        internal static bool Valid(TownRecord record)
        {
            if(record==null||record.id<=0||record.id==int.MaxValue||!ValidPoint(new MapPoint(record.x,record.z))||
                !double.IsFinite(record.wait)||record.wait< -3600||record.wait>3600||
                !ValidDecision(record.decision)||
                record.homes==null||record.homes.Length is <3 or >MaximumHomes||
                record.roads==null||record.roads.Length is <1 or >MaximumHomes)return false;
            foreach(int road in record.roads)if(road<=0)return false;
            foreach(var home in record.homes)if(!ValidHome(home))return false;
            return true;
        }

        static bool ValidHome(TownHome home)=>ValidPoint(home.Point)&&float.IsFinite(home.heading)&&
            Mathf.Abs(home.heading)<=360&&(uint)home.type<=(uint)HousingType.Skyscraper&&ValidParcel(home.parcel);

        static bool ValidDecision(TownGrowthDecision decision)=>decision.review>=0&&
            (decision.action==null||decision.action.Length<=32)&&(decision.reason==null||decision.reason.Length<=128);

        internal void ReceiveGrowth(TownGrowthDecision decision,TownHome home,bool stalled)
        {
            if(!towns.TryGetValue(decision.townId,out var town)||!ValidDecision(decision)||
                decision.review<=town.LastDecision.review)throw new ArgumentException("Invalid city growth update.");
            switch(decision.action)
            {
                case "Built home":
                    if(decision.homeIndex!=town.Homes.Count||town.Homes.Count>=MaximumHomes||!ValidHome(home)||
                        home.parcel?.roadId!=decision.roadId)throw new ArgumentException("Invalid new city property.");
                    town.Add(home);
                    IndexHome(town,home);
                    break;
                case "Added density":
                    if((uint)decision.homeIndex>=town.Homes.Count||
                        (uint)home.type>(uint)HousingType.Skyscraper)
                        throw new ArgumentException("Invalid city density update.");
                    var previous=town.homes[decision.homeIndex];
                    previous.type=home.type;
                    town.homes[decision.homeIndex]=previous;
                    break;
                case "Opened street":
                    if(decision.roadId<=0||town.roads.Count>=MaximumHomes||town.roads.Contains(decision.roadId))
                        throw new ArgumentException("Invalid new city street.");
                    town.roads.Add(decision.roadId);
                    break;
                case "Waited":
                    break;
                default:
                    throw new ArgumentException("Unknown city growth decision.");
            }
            town.Stalled=stalled;
            town.LastDecision=decision;
            town.Due=currentTime+(TownGrowthRules.Current?.tuning.version_one.growth_interval_seconds??5);
            Changed?.Invoke(town);
        }

        internal static bool ValidSnapshot(TownRecord[] records)
        {
            if(records==null)return true;
            if(records.Length>MaximumTowns)return false;
            var seen=new HashSet<int>();
            foreach(var record in records)if(!Valid(record)||!seen.Add(record.id))return false;
            return true;
        }

        internal void Receive(TownRecord record)
        {
            if(!Valid(record)||towns.Count>=MaximumTowns&&!towns.ContainsKey(record.id))
                throw new ArgumentException("Invalid town update.");
            var town=Read(record);
            if(towns.TryGetValue(town.Id,out var previous))RemoveClaims(previous);
            towns[town.Id]=town;
            foreach(var home in town.Homes)IndexHome(town,home);
            nextId=Math.Max(nextId,town.Id+1);
            Changed?.Invoke(town);
        }

        internal void Replace(TownRecord[] records)
        {
            CancelReview();
            towns.Clear();
            parcelIndex.Clear();
            nextId=1;
            if(records!=null)foreach(var record in records)
            {
                var town=Read(record);
                towns.Add(record.id,town);
                foreach(var home in town.Homes)IndexHome(town,home,false);
                nextId=Math.Max(nextId,record.id+1);
            }
            Reset?.Invoke();
        }

        Town Read(TownRecord record)=>new(record,currentTime,
            map.BaseJurisdictions.TownLimits(record.id,new MapPoint(record.x,record.z)));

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
        static bool ValidPoint(MapPoint p)=>double.IsFinite(p.X)&&double.IsFinite(p.Z)&&
            p.X>=0&&p.Z>=0&&p.X<=TerrainMap.Extent&&p.Z<=TerrainMap.Extent;
    }
}
