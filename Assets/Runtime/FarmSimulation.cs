using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    [Serializable] public struct FarmCell { public int x,z; public FarmVertex[] outline; }

    [Serializable]
    public sealed class FarmRecord
    {
        public int id,accessRoad,review,nextParcel,operatorId;
        public double x,z,wait;
        public float heading;
        public FarmCell[] fields;
        public FarmParcel[] parcels;
    }

    [Serializable]
    public sealed class FarmParcelChange
    {
        public int farmId,removedParcel;
        public FarmParcel[] parcels;
    }

    public sealed partial class FarmSimulation
    {
        public const double GrowthInterval=22,WoodlandChance=.09;
        internal const double YardHalf=15;
        const double BucketWidth=512,LegacyFieldSize=24*TerrainMap.Spacing;
        const double MinFrontage=42,MaxFrontage=200;
        readonly TerrainMap map;
        readonly Dictionary<int,Farm> farms=new();
        readonly Dictionary<long,List<Plot>> spatial=new();
        readonly Dictionary<long,List<Farm>> yards=new();
        readonly SortedSet<(double due,int id)> schedule=new();
        readonly Queue<int> surveys=new();
        readonly HashSet<int> surveyedRoads=new();
        int nextId=1;
        double now,nextSurvey,nextFounding,lastSimulationTime=double.NaN;
        int surveyTurn,regionSite;
        readonly Queue<(MapPoint home,double until)> foundingCooldowns=new();
        bool wasSimulating,preferGrowth;

        public IReadOnlyDictionary<int,Farm> Farms=>farms;
        public event Action<Farm,FarmParcel[]> Changed;
        public event Action<TerrainMap.SampleArea> LandChanged;
        public event Action Reset;

        public sealed class Plot
        {
            public readonly Farm Owner;
            public readonly FarmParcel Record;
            public readonly MapPoint Center;
            public readonly double Acres;
            internal readonly Paths64 Paths;
            internal readonly FarmBounds Bounds;
            public IReadOnlyList<FarmVertex> Outline=>Record.rings[0].points;
            public IReadOnlyList<FarmRing> Rings=>Record.rings;
            public bool Wooded=>Record.land==FarmLand.Woodland;

            internal Plot(Farm farm,FarmParcel record)
            {
                Owner=farm;Record=record;
                Paths=FarmPlotGeometry.Paths(record.rings);
                Bounds=FarmPlotGeometry.Bounds(Paths);
                Center=FarmPlotGeometry.Interior(Paths);
                Acres=FarmPlotGeometry.Acres(Paths);
            }
        }

        public sealed class Farm
        {
            public readonly int Id,AccessRoad;
            public readonly MapPoint Home;
            public readonly float Heading;
            internal readonly Vector2 FieldAxis;
            internal readonly List<Plot> fields=new();
            internal readonly Dictionary<int,Plot> byId=new();
            internal List<(MapPoint start,MapPoint end)> Frontier;
            internal int Review,NextParcel=1;
            internal double Due;
            public IReadOnlyList<Plot> Fields=>fields;
            public double Acres {get;internal set;}
            public int WoodlandCount {get;internal set;}
            public int WheatCount {get;internal set;}
            public int PastureCount {get;internal set;}
            public int OrchardCount {get;internal set;}
            public int OperatorId {get;internal set;}
            internal readonly double[] usage=new double[(int)FarmLand.Orchard+1];
            public double Area(FarmLand land)=>usage[(int)land];
            public double YardAcres {get;internal set;}
            public double HoldingAcres=>Acres+YardAcres;

            internal Farm(FarmRecord record,double now)
            {
                Id=record.id;AccessRoad=record.accessRoad;Home=new MapPoint(record.x,record.z);
                OperatorId=record.operatorId>0?record.operatorId:Id;
                YardAcres=FarmPlotGeometry.Acres(FarmPlotGeometry.Yard(Home));
                Heading=record.heading;Review=record.review;Due=now+record.wait;
                float radians=Heading*Mathf.Deg2Rad;
                FieldAxis=new Vector2(Mathf.Cos(radians),-Mathf.Sin(radians));
            }
        }

        internal FarmSimulation(TerrainMap map)
        {
            this.map=map;
            map.Roads.Changed+=RoadChanged;
            map.Roads.Reset+=ResetSurveys;
            map.Changed+=InvalidateFields;
            LandChanged+=InvalidateFields;
            Reset+=ForgetFields;
        }

        public static double ExpansionChance(double acres)
        {
            double scale=acres/466;
            return .60/(1+scale*scale);
        }

        public static bool NewFieldIsWoodland(int farmId,int parcelId)=>
            FarmPlotGeometry.Roll(unchecked((uint)farmId*175649u+(uint)parcelId*42589u))<WoodlandChance;

        static bool PublicAccess(RoadNetwork.Path path)=>!path.Structured&&path.Road.type is not (RoadType.Interstate or RoadType.RegionalHighway or RoadType.DividedHighway);
        static int Bucket(double coordinate)=>(int)Math.Floor(coordinate/BucketWidth);
        static long Key(int x,int z)=>((long)x<<32)|(uint)z;
        static FarmBounds Around(MapPoint p,double radius)=>new FarmBounds(p.X,p.Z,p.X,p.Z).Expanded(radius);
        static double Distance(MapPoint a,MapPoint b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z));

        static IEnumerable<long> Buckets(FarmBounds area)
        {
            int left=Bucket(area.Left),right=Bucket(area.Right),bottom=Bucket(area.Bottom),top=Bucket(area.Top);
            for(int z=bottom;z<=top;z++)
            for(int x=left;x<=right;x++)yield return Key(x,z);
        }

        void RoadChanged(RoadNetwork.Path path,bool added)
        {
            IndexFarmLane(path,added);
            if(path.Road.farmConnector)return;
            if(map.ManualRoadsOnly&&path.Road.generated&&path.Road.type is not
                (RoadType.RuralGravel or RoadType.NarrowLane or RoadType.PavedCounty or RoadType.RegionalHighway))return;
            if(added&&!map.Roads.PublishingFarmAccess&&LaneTarget(path)&&
                YardAt(path.Road.End,30)==null&&surveyedRoads.Add(path.Road.id))
            {
                surveys.Enqueue(path.Road.id);
            }
        }

        void ResetSurveys()
        {
            ForgetFields();
            ResetFarmLanes();
            surveys.Clear();surveyedRoads.Clear();
            CancelRemoteSurvey();
            foreach(var path in map.Roads.Roads.Values)RoadChanged(path,true);
            nextSurvey=now+2;
            surveyTurn=regionSite=0;
            preferGrowth=false;
        }

        Farm YardAt(MapPoint point,double radius=YardHalf)
        {
            foreach(long key in Buckets(Around(point,radius)))
                if(yards.TryGetValue(key,out var candidates))
                    foreach(var farm in candidates)
                        if(Math.Abs(point.X-farm.Home.X)<=radius&&Math.Abs(point.Z-farm.Home.Z)<=radius)return farm;
            return null;
        }

        public Farm At(MapPoint point)=>YardAt(point)??PlotAt(point)?.Owner;

        internal Plot PlotAt(MapPoint point)
        {
            if(spatial.TryGetValue(Key(Bucket(point.X),Bucket(point.Z)),out var nearby))
                foreach(var plot in nearby)
                    if(plot.Bounds.Contains(point)&&FarmPlotGeometry.Contains(plot.Paths,point))return plot;
            return null;
        }

        internal bool HasPlots=>spatial.Count>0;

        internal IEnumerable<Plot> PlotsIn(double minX,double minZ,double maxX,double maxZ)
        {
            if(spatial.Count==0)yield break;
            var bounds=new FarmBounds(minX,minZ,maxX,maxZ);
            var seen=new HashSet<Plot>();
            foreach(long key in Buckets(bounds))
                if(spatial.TryGetValue(key,out var candidates))
                    foreach(var plot in candidates)
                        if(plot.Bounds.Overlaps(bounds)&&seen.Add(plot))yield return plot;
        }

        public void Advance(double simulationTime,Func<MapPoint,bool> wet,bool simulate=true)
        {
            if(simulate&&wasSimulating&&simulationTime>=lastSimulationTime)now+=simulationTime-lastSimulationTime;
            if(simulate&&!wasSimulating&&double.IsFinite(lastSimulationTime))
            {
                nextSurvey=Math.Max(nextSurvey,now+2);
                nextFounding=Math.Max(nextFounding,now+2);
            }
            lastSimulationTime=simulationTime;
            wasSimulating=simulate;
            if(!simulate)return;
            if(livePlanning&&FinishFields(wet))
            {
                nextFounding=now+1.4;
                preferGrowth=true;
                return;
            }
            if(FarmBudgetSpent)return;
            if(!pendingSite&&FinishRemoteSurvey(wet))
            {
                nextFounding=now+1.4;
                preferGrowth=true;
                return;
            }
            bool canGrow=schedule.Count>0&&schedule.Min.due<=now;
            if(!pendingSite&&now>=nextSurvey&&now>=nextFounding&&surveys.Count>0&&(!canGrow||!preferGrowth))
            {
                nextSurvey=now+.75;
                if(Survey(wet))nextFounding=now+1.4;
                preferGrowth=true;
                return;
            }
            if(canGrow)
            {
                if(FarmBudgetSpent)return;
                var current=schedule.Min;
                schedule.Remove(current);
                var farm=farms[current.id];
                farm.Due=now+GrowthInterval;
                schedule.Add((farm.Due,farm.Id));
                preferGrowth=false;
                Grow(farm,wet);
            }
        }


        bool Survey(Func<MapPoint,bool> wet)
        {
            int turn=++surveyTurn;
            bool starterNetwork=surveyedRoads.Count<=3;
            if(map.IsProcedural&&turn%3==0)
            {
                if(remoteSurvey==null)StartRemoteSurvey(wet);
                return false;
            }
            if(!map.IsProcedural&&!map.ManualRoadsOnly&&(!starterNetwork||turn%3==0))
            {
                if(remoteSurvey!=null||StartRemoteSurvey(wet))return false;
                if(!starterNetwork&&turn%7!=0)return false;
            }
            int id=surveys.Dequeue();
            if(!map.Roads.Roads.TryGetValue(id,out var path)){surveyedRoads.Remove(id);return false;}
            surveys.Enqueue(id);
            uint seed=unchecked((uint)path.Road.id*15485863u+(uint)turn*32452843u+(uint)nextId*49979687u);
            float margin=Mathf.Min(350,path.Length*.30f);
            float station=Mathf.Lerp(margin,path.Length-margin,FarmPlotGeometry.Roll(seed));
            int side=FarmPlotGeometry.Roll(seed^0xeb44accbu)<.5f?1:-1;
            bool localFrontage=path.Road.type is RoadType.RuralGravel or RoadType.NarrowLane||
                !path.Road.generated&&path.Road.type==RoadType.LocalStreet;
            if(localFrontage&&(starterNetwork&&path.Length<2500||FarmPlotGeometry.Roll(seed^0xa13fc49bu)<.13f))
                return Found(path,station,side,wet);
            if(map.ManualRoadsOnly&&!map.IsProcedural)return false;
            float offset=FarmPlotGeometry.Roll(seed^0x9137fe21u);
            float reach=650+offset*offset*3000;
            var home=path.At(station).Offset(side*reach);
            if(!map.IsProcedural&&reach<1650)return TryFoundOffRoad(home,wet);
            QueueRemoteSurvey(home,wet);
            return false;
        }

        bool Found(RoadNetwork.Path road,float station,int side,Func<MapPoint,bool> wet)
        {
            var entry=road.At(station);
            if(!OpenFarmEntrance(road,entry)||!CanReachNetwork(road))return false;
            float setback=map.ManualRoadsOnly?35:55;
            MapPoint home=entry.Offset(side*setback);
            bool OpenYard(MapPoint yard)=>CanFoundAt(yard,wet)&&
                !map.Towns.DriveCrossesReservation(yard,entry.Point,3.3f)&&
                (!map.IsProcedural||LandAccess.ClearDriveway(map,yard,entry.Point,road.Profile.HalfWidth,wet));
            bool available=OpenYard(home);
            var other=entry.Offset(-side*setback);
            if(!map.IsProcedural||!OpenYard(other))return available&&Place(home,side,false);
            if(!available)return Place(other,-side,false);

            // Keep the seeded side on a tie. A better yard may lack space for
            // two fields, so retain the second site until the full farm fits.
            if(map.Suitability.AgricultureAt(other.X,other.Z)>map.Suitability.AgricultureAt(home.X,home.Z))
            {
                (home,other)=(other,home);
                side=-side;
            }
            return Place(home,side,true);

            bool Place(MapPoint yard,int bank,bool both)
            {
                if(livePlanning)
                {
                    QueueSite(new RemoteAccess{Home=yard,Entry=entry.Point,Target=road},bank,both);
                    return false;
                }
                return FoundRoadside(road,entry,bank,yard,wet)||both&&FoundRoadside(road,entry,-bank,other,wet);
            }
        }

        bool FoundRoadside(RoadNetwork.Path road,RoadNetwork.Station entry,int side,MapPoint home,Func<MapPoint,bool> wet)
        {
            float station=entry.Distance;
            float variation=FarmPlotGeometry.Roll((uint)(road.Road.id*9841+(int)station));
            float firstLength=160+variation*128,secondLength=190+(1-variation)*90;
            double depth=255+variation*140;
            float angle=Mathf.Atan2(entry.Direction.y,entry.Direction.x);
            var land=WorkableLand(wet);
            var first=Roadside(road,station-28-firstLength,station-28,side,depth,home,entry.Direction,land);
            var second=Roadside(road,station+28,station+28+secondLength,side,depth*.88,home,entry.Direction,land);
            if(first!=null&&second!=null)
            {
                bool before=variation<.5f;
                Vector2 outward=new(-entry.Direction.y*side,entry.Direction.x*side);
                var cutout=FarmPlotGeometry.Homestead(home,before?entry.Direction:-entry.Direction,-outward,47);
                var wrapped=Roadside(road,before?station-28-firstLength:station-28,
                    before?station+28:station+28+secondLength,side,before?depth:depth*.88,home,entry.Direction,land,cutout);
                if(wrapped!=null)
                {
                    var neighbor=before?second:first;
                    var boundary=Clipper.InflatePaths(neighbor,.05*FarmPlotGeometry.Units,JoinType.Miter,EndType.Polygon);
                    var fitted=FarmPlotGeometry.Parts(ClipType.Difference,wrapped,boundary);
                    if(fitted.Count==1&&FarmPlotGeometry.Acres(fitted[0])>=FarmPlotGeometry.Acres(wrapped)*.99&&
                        FarmPlotGeometry.Contains(fitted[0],FarmPlotGeometry.Move(home,outward,48)))
                    {
                        if(before)first=fitted[0];
                        else second=fitted[0];
                    }
                }
            }
            if(first==null&&second==null)return false;
            if(first==null)first=Adjacent(second,depth*.72,entry.Direction,land);
            if(second==null)second=Adjacent(first,depth*.72,entry.Direction,land);
            if(first==null||second==null||FarmPlotGeometry.Acres(first)+FarmPlotGeometry.Acres(second)<24)return false;
            if(FarmPlotGeometry.Overlaps(first,second)||!CanClaim(first)||!CanClaim(second))return false;
            if(map.ManualRoadsOnly)
            {
                var id=nextId;
                var facing=Direction(home,entry.Point);
                var record=new FarmRecord{id=id,accessRoad=road.Road.id,x=home.X,z=home.Z,
                    heading=Mathf.Atan2(facing.x,facing.y)*Mathf.Rad2Deg,wait=GrowthInterval,
                    parcels=StarterParcels(id,first,second,angle)};
                if(draft!=null){draft.Roadside=record;return true;}
                if(map.IsProcedural&&!CanWork(record))return false;
                Receive(record);
                foundingCooldowns.Enqueue((home,now+5));
                return true;
            }
            var driveway=entry.Offset(side*(55-(float)YardHalf));
            var request=RoadRequest.Between(entry.Point,driveway,null,type:RoadType.RuralGravel);
            return CommitFarm(home,Direction(home,driveway),angle,first,second,road.Road.id,new[]{request},wet);
        }

        Paths64 Roadside(RoadNetwork.Path road,float start,float end,int side,double depth,MapPoint home,
            Vector2 alignment,FarmPlotGeometry.WorkableGround land,Paths64 cutout=null,double minAcres=8)
        {
            start=Mathf.Clamp(start,0,road.Length);end=Mathf.Clamp(end,0,road.Length);
            if(end-start<72)return null;
            Vector2 away=new(-alignment.y*side,alignment.x*side);
            Paths64 fallback=null;
            for(int attempt=0;attempt<2;attempt++)
            {
                float inset=attempt==0?0:(end-start)*.10f;
                int divisions=Math.Max(3,(int)Math.Ceiling((end-start-2*inset)/15));
                var ring=new List<FarmVertex>(divisions*2+2);
                for(int i=0;i<=divisions;i++)
                    ring.Add(new FarmVertex(road.At(Mathf.Lerp(start+inset,end-inset,i/(float)divisions)).Point));
                MapPoint front=ring[0].Point;
                double rear=depth*(attempt==0?1:.72);
                MapPoint endPoint=ring[^1].Point;
                double back=rear+Math.Max(0,FarmPlotGeometry.Project(front,endPoint,away));
                ring.Add(new FarmVertex(FarmPlotGeometry.Move(endPoint,away,back-FarmPlotGeometry.Project(front,endPoint,away))));
                ring.Add(new FarmVertex(FarmPlotGeometry.Move(front,away,back)));
                var proposal=new Paths64{FarmPlotGeometry.Path(ring)};
                if(cutout!=null)proposal=Clipper.Difference(proposal,cutout,FillRule.NonZero);
                if(proposal.Count==0||!CanClaim(proposal))continue;
                double minimumAcres=Math.Max(minAcres,FarmPlotGeometry.Acres(proposal)*.90);
                foreach(var piece in Available(proposal,home,land,minAcres))
                {
                    double acres=FarmPlotGeometry.Acres(piece);
                    if(piece.Count==1&&acres>=minimumAcres)return piece;
                    if(acres>=minAcres&&(fallback==null||acres>FarmPlotGeometry.Acres(fallback)))fallback=piece;
                }
            }
            return fallback;
        }

        Paths64 Adjacent(Paths64 source,double depth,Vector2 alignment,FarmPlotGeometry.WorkableGround land)
        {
            if(source==null)return null;
            var ring=FarmPlotGeometry.Rings(source)[0].points;
            int longest=0;
            double length=0;
            for(int i=0;i<ring.Length;i++)
            {
                double size=Distance(ring[i].Point,ring[(i+1)%ring.Length].Point);
                if(size>length){longest=i;length=size;}
            }
            if(length<40)return null;
            var proposal=FarmPlotGeometry.RectangleBeyond(ring[longest].Point,ring[(longest+1)%ring.Length].Point,
                alignment,depth);
            Paths64 fallback=null;
            foreach(var piece in Available(Clipper.Difference(proposal,source,FillRule.NonZero),null,land))
            {
                if(FarmPlotGeometry.Acres(piece)<8)continue;
                if(FarmPlotGeometry.MostlyRectangular(piece,alignment))return piece;
                fallback??=piece;
            }
            return fallback;
        }

        void Grow(Farm farm,Func<MapPoint,bool> wet)
        {
            if(farm.Review<int.MaxValue)farm.Review++;
            if(farm.fields.Count==0)return;
            uint seed=unchecked((uint)farm.Id*65537u+(uint)farm.Review);
            double chance=ExpansionChance(farm.Acres);
            if(FarmPlotGeometry.Roll((uint)farm.Id)<.6&&farm.Acres>=58+20*FarmPlotGeometry.Roll((uint)farm.Id+921))chance*=.13;
            double roll=FarmPlotGeometry.Roll(seed);
            if(map.IsProcedural)
            {
                // No score can raise the multiplier above 1.28. Skip the survey
                // when this review cannot result in a new field.
                if(roll>=chance*1.28)return;
                chance*=.72+.0056*map.Suitability.AgricultureAt(farm.Home.X,farm.Home.Z);
            }
            if(roll>=chance||!AccessFor(farm).Complete)return;
            if(livePlanning){QueueGrowth(farm,seed);return;}
            PlanGrowth(farm,seed,wet);
        }

        void PlanGrowth(Farm farm,uint seed,Func<MapPoint,bool> wet)
        {
            var land=WorkableLand(wet);
            var infill=FindInfill(farm,land);
            if(infill!=null)
            {
                Add(infill);
                return;
            }
            if(FarmPlotGeometry.Roll(seed+479)<.72f&&TryGrowAcrossRoad(farm,land,wet))return;
            var frontier=farm.Frontier;
            int offset=(int)(FarmPlotGeometry.Roll(seed+17)*frontier.Count);
            int proposals=0;
            Paths64 fallback=null;
            double fallbackAcres=0;
            for(int attempt=0;attempt<Math.Min(24,frontier.Count)&&proposals<5;attempt++)
            {
                var (start,end)=frontier[(offset+attempt)%frontier.Count];
                double length=Distance(start,end);
                Vector2 tangent=Direction(start,end),outwards=new(tangent.y,-tangent.x);
                int open=0,openCount=0;
                for(int i=1;i<=3;i++)
                {
                    var point=FarmPlotGeometry.Move(FarmPlotGeometry.Move(start,tangent,length*i/4),outwards,24);
                    if(PlotAt(point)!=null||YardAt(point,YardHalf)!=null||!Dry(point,wet))continue;
                    open|=1<<(i-1);
                    openCount++;
                }
                if(openCount==0)continue;
                proposals++;
                double depth=Math.Clamp(length*(.90+FarmPlotGeometry.Roll(seed+(uint)(attempt+101))*.80),70,335);
                Vector2 alignment=FarmPlotGeometry.AlignedAxis(tangent,farm.FieldAxis);
                for(int variation=0;variation<2;variation++)
                {
                    double startInset=variation==0?0:(open&1)==0?.28:.06;
                    double endInset=variation==0?0:(open&4)==0?.28:.06;
                    MapPoint frontStart=FarmPlotGeometry.Move(start,tangent,length*startInset);
                    MapPoint frontEnd=FarmPlotGeometry.Move(end,tangent,-length*endInset);
                    double reach=depth*(variation==0?1:.72);
                    var proposal=FarmPlotGeometry.RectangleBeyond(frontStart,frontEnd,alignment,reach);
                    double minimumAcres=FarmPlotGeometry.Project(frontStart,frontEnd,alignment)*reach/4046.8564224*.84;
                    foreach(var piece in Available(proposal,null,land))
                    {
                        double acres=FarmPlotGeometry.Acres(piece);
                        if(acres<4.5)continue;
                        double frontage=Frontage(farm,piece,frontStart,frontEnd,tangent,outwards);
                        if(acres>=minimumAcres&&frontage>=Math.Max(28,Distance(frontStart,frontEnd)*.65)&&
                            FarmPlotGeometry.MostlyRectangular(piece,alignment)&&CanClaim(piece))
                        { Add(piece);return; }
                        if(frontage>=24&&acres>fallbackAcres&&FarmPlotGeometry.HasWorkingWidth(piece,16)&&CanClaim(piece))
                        {
                            fallback=piece;
                            fallbackAcres=acres;
                        }
                    }
                }
            }
            if(fallback!=null)Add(fallback);

            void Add(Paths64 piece)
            {
                float angle=Mathf.Atan2(farm.FieldAxis.y,farm.FieldAxis.x);
                var parcel=NewParcel(farm.Id,farm.NextParcel,piece,angle);
                if(draft!=null){draft.Expansion=parcel;return;}
                if(map.IsProcedural&&!CanExtend(farm,parcel,piece))return;
                Claim(farm,parcel);
                Changed?.Invoke(farm,new[]{parcel});
                AddGravelAccess(farm,parcel,wet);
            }
        }

        internal Paths64 FindInfill(Farm farm,FarmPlotGeometry.WorkableGround land)
        {
            const double minDepth=16,maxDepth=145,minAcres=.95;
            const int samples=6;
            var frontier=farm.Frontier??=BuildFrontier(farm);
            var depths=new double[samples];
            int proposals=0;
            for(int i=0;i<Math.Min(frontier.Count,24)&&proposals<5;i++)
            {
                var (start,end)=frontier[i];
                double length=Distance(start,end),step=length/samples;
                Vector2 axis=Direction(start,end),away=new(axis.y,-axis.x);
                MapPoint farStart=FarmPlotGeometry.Move(start,away,maxDepth);
                MapPoint farEnd=FarmPlotGeometry.Move(end,away,maxDepth);
                var bounds=new FarmBounds(Math.Min(Math.Min(start.X,end.X),Math.Min(farStart.X,farEnd.X)),
                    Math.Min(Math.Min(start.Z,end.Z),Math.Min(farStart.Z,farEnd.Z)),
                    Math.Max(Math.Max(start.X,end.X),Math.Max(farStart.X,farEnd.X)),
                    Math.Max(Math.Max(start.Z,end.Z),Math.Max(farStart.Z,farEnd.Z)));
                var nearby=new List<Plot>(PlotsIn(bounds.Left,bounds.Bottom,bounds.Right,bounds.Top));
                if(nearby.Count<2)continue;

                for(int sample=0;sample<samples;sample++)
                {
                    MapPoint origin=FarmPlotGeometry.Move(start,axis,(sample+.5)*step);
                    depths[sample]=0;
                    if(PlotAt(FarmPlotGeometry.Move(origin,away,2))!=null)continue;
                    double nearest=double.PositiveInfinity;
                    foreach(var plot in nearby)
                        nearest=Math.Min(nearest,FarmPlotGeometry.NextBoundary(plot.Paths,origin,axis,away,nearest));
                    if(nearest>=minDepth&&nearest<=maxDepth)depths[sample]=nearest;
                }

                for(int first=0;first<samples;first++)
                {
                    if(depths[first]==0)continue;
                    int last=first;
                    while(last+1<samples&&depths[last+1]>0)last++;
                    double width=(last-first+1)*step;
                    if(last>first&&width>=27)
                    {
                        double from=first*step,to=(last+1)*step;
                        MapPoint begin=FarmPlotGeometry.Move(start,axis,from);
                        MapPoint finish=FarmPlotGeometry.Move(start,axis,to);
                        var ring=new List<FarmVertex>{
                            new(FarmPlotGeometry.Move(begin,away,-.15)),
                            new(FarmPlotGeometry.Move(finish,away,-.15)),
                            new(FarmPlotGeometry.Move(finish,away,depths[last]+4))};
                        for(int sample=last;sample>=first;sample--)
                        {
                            MapPoint at=FarmPlotGeometry.Move(start,axis,(sample+.5)*step);
                            ring.Add(new FarmVertex(FarmPlotGeometry.Move(at,away,depths[sample]+4)));
                        }
                        ring.Add(new FarmVertex(FarmPlotGeometry.Move(begin,away,depths[first]+4)));
                        var proposal=new Paths64{FarmPlotGeometry.Path(ring)};
                        proposals++;
                        foreach(var piece in Available(proposal,null,land,minAcres,protectHomesteads:true))
                        {
                            if(Frontage(farm,piece,begin,finish,axis,away)<Math.Max(24,width*.55)||
                                !FarmPlotGeometry.HasWorkingWidth(piece,8)||!CanClaim(piece))continue;
                            int reachesNeighbour=0;
                            for(int sample=first;sample<=last;sample++)
                            {
                                MapPoint at=FarmPlotGeometry.Move(start,axis,(sample+.5)*step);
                                if(FarmPlotGeometry.Contains(piece,FarmPlotGeometry.Move(at,away,depths[sample]-3)))
                                    reachesNeighbour++;
                            }
                            if(reachesNeighbour*2>last-first+1)return piece;
                        }
                        if(proposals>=5)return null;
                    }
                    first=last;
                }
            }
            return null;
        }

        double Frontage(Farm farm,Paths64 piece,MapPoint start,MapPoint end,Vector2 tangent,Vector2 outwards)
        {
            double length=Distance(start,end);
            int probes=(int)Math.Ceiling(length/6);
            double spacing=length/probes,contact=0,longest=0;
            for(int i=0;i<probes;i++)
            {
                var point=FarmPlotGeometry.Move(start,tangent,(i+.5)*spacing);
                if(PlotAt(FarmPlotGeometry.Move(point,outwards,-1))?.Owner!=farm||
                    !FarmPlotGeometry.Contains(piece,FarmPlotGeometry.Move(point,outwards,1)))
                {contact=0;continue;}
                contact+=spacing;
                longest=Math.Max(longest,contact);
            }
            return longest;
        }

        static List<(MapPoint start,MapPoint end)> BuildFrontier(Farm farm)
        {
            var paths=new Paths64();
            foreach(var plot in farm.fields)paths.AddRange(plot.Paths);
            var edges=new List<(MapPoint start,MapPoint end)>();
            foreach(var piece in FarmPlotGeometry.Parts(ClipType.Union,paths))
            foreach(var ring in piece)
            {
                for(int i=0,j=ring.Count-1;i<ring.Count;j=i++)
                {
                    const double units=FarmPlotGeometry.Units;
                    MapPoint start=new(ring[j].X/units,ring[j].Y/units),end=new(ring[i].X/units,ring[i].Y/units);
                    double length=Distance(start,end);
                    if(length<MinFrontage)continue;
                    int sections=(int)Math.Ceiling(length/MaxFrontage);
                    Vector2 tangent=Direction(start,end);
                    for(int section=0;section<sections;section++)
                    {
                        var next=section+1==sections?end:FarmPlotGeometry.Move(start,tangent,length/sections);
                        edges.Add((start,next));
                        start=next;
                    }
                }
            }
            edges.Sort((a,b)=>MidpointDistance(a).CompareTo(MidpointDistance(b)));
            return edges;

            double MidpointDistance((MapPoint start,MapPoint end) edge)=>
                Distance(farm.Home,new MapPoint((edge.start.X+edge.end.X)*.5,(edge.start.Z+edge.end.Z)*.5));
        }

        static Vector2 Direction(MapPoint start,MapPoint end)=>
            new Vector2((float)(end.X-start.X),(float)(end.Z-start.Z)).normalized;

        internal void CollectTownBlockers(FarmBounds bounds,Paths64 blockers)
        {
            foreach(var plot in PlotsIn(bounds.Left,bounds.Bottom,bounds.Right,bounds.Top))blockers.AddRange(plot.Paths);
            foreach(long key in Buckets(bounds.Expanded(YardHalf)))
                if(yards.TryGetValue(key,out var list))
                    foreach(var farm in list)blockers.AddRange(FarmPlotGeometry.Yard(farm.Home));
        }

        bool CanClaim(Paths64 paths)
        {
            var bounds=FarmPlotGeometry.Bounds(paths);
            foreach(var plot in PlotsIn(bounds.Left,bounds.Bottom,bounds.Right,bounds.Top))
                // Centimetre clipping can round a shared, sloping edge differently
                // in each direction. Keep older seeds' original acceptance rule.
                if(FarmPlotGeometry.Overlaps(paths,plot.Paths)||
                    map.World?.Recipe.version>=7&&FarmPlotGeometry.Overlaps(plot.Paths,paths))return false;
            return !map.Towns.OverlapsProperty(paths,includeReservations:true);
        }

        IEnumerable<Paths64> Available(Paths64 subject,MapPoint? pendingYard,FarmPlotGeometry.WorkableGround land,
            double minAcres=2.5,bool protectHomesteads=false)
        {
            if(subject.Count==0)yield break;
            FarmBounds bounds=FarmPlotGeometry.Bounds(subject);
            var blockers=new Paths64();
            if(draft!=null)blockers.AddRange(draft.Properties);
            else map.Towns.CollectSiteBlockers(bounds,blockers);
            foreach(var plot in PlotsIn(bounds.Left,bounds.Bottom,bounds.Right,bounds.Top))blockers.AddRange(plot.Paths);
            foreach(long key in Buckets(bounds.Expanded(protectHomesteads?66:YardHalf)))
                if(yards.TryGetValue(key,out var list))
                    foreach(var farm in list)
                    {
                        Vector2 towardRoad=new(-farm.FieldAxis.y,farm.FieldAxis.x);
                        blockers.AddRange(protectHomesteads
                            ?FarmPlotGeometry.Homestead(farm.Home,farm.FieldAxis,towardRoad)
                            :FarmPlotGeometry.Yard(farm.Home));
                    }
            if(pendingYard.HasValue)blockers.AddRange(FarmPlotGeometry.Yard(pendingYard.Value));
            foreach(var road in FieldRoads(bounds.Center,Math.Max(bounds.Width,bounds.Height)*.5+35))
                blockers.AddRange(FarmPlotGeometry.Road(road));
            foreach(var piece in FarmPlotGeometry.Parts(ClipType.Difference,subject,blockers))
            {
                if(FarmPlotGeometry.Acres(piece)<minAcres)continue;
                foreach(var dryPiece in land.Clip(piece))
                    if(FarmPlotGeometry.Acres(dryPiece)>=minAcres&&FarmPlotGeometry.HasWorkingWidth(dryPiece))
                        yield return dryPiece;
            }
        }

        void AddGravelAccess(Farm farm,FarmParcel parcel,Func<MapPoint,bool> wet)
        {
            var plot=farm.byId[parcel.id];
            if(map.ManualRoadsOnly||Distance(farm.Home,plot.Center)<490)return;
            MapPoint start=default,end=default;
            double best=205;
            foreach(var road in map.Roads.PathsNear(plot.Center,325))
            {
                if(!PublicAccess(road)||!map.Roads.HasNetworkAccess(road))continue;
                var station=road.Nearest(plot.Center);
                foreach(var vertex in plot.Outline)
                {
                    double distance=Distance(station.Point,vertex.Point);
                    if(distance<32)return;
                    if(distance>=best)continue;
                    var direction=new Vector2((float)(vertex.x-station.Point.X),(float)(vertex.z-station.Point.Z)).normalized;
                    best=distance;start=station.Point;end=FarmPlotGeometry.Move(vertex.Point,direction,-10);
                }
            }
            if(best>=205)return;
            var request=RoadRequest.Between(start,end,null,type:RoadType.RuralGravel);
            var preview=map.Roads.Plan(map,request,wet);
            if(!preview.CanBuild||preview.Path.GradePercent>9||preview.Path.Road.startRoadId==0||
                PlanCuts(preview.Path).Length!=0||map.Towns.FarmLaneReserved(preview.Path))return;
            foreach(var station in preview.Path.Stations)
                if(!Dry(station.Point,wet)||Math.Abs(station.Height-map.GroundHeight(station.Point))>4)return;
            map.Roads.Build(map,request,wet,out _,out _);
        }

        FarmPlotGeometry.WorkableGround WorkableLand(Func<MapPoint,bool> wet)=>new(
            point=>Dry(point,wet)&&!(map.World?.Recipe.version>=7&&NearBank(point))&&map.Jurisdictions.CityAt(point)==null,
            point=>map.GroundGradient(point,TerrainMap.Spacing*2).sqrMagnitude<=.29f*.29f);

        bool SuitableYard(MapPoint home,Func<MapPoint,bool> wet,Plot transferring=null)
        {
            if(map.Towns.OverlapsProperty(FarmPlotGeometry.Yard(home),includeReservations:true))return false;
            float height=map.GroundHeight(home);
            for(int z=-1;z<=1;z++)
            for(int x=-1;x<=1;x++)
            {
                var p=new MapPoint(home.X+x*YardHalf,home.Z+z*YardHalf);
                if(!Dry(p,wet)||map.Jurisdictions.CityAt(p)!=null||
                    (transferring==null?At(p)!=null:PlotAt(p)!=transferring||YardAt(p)!=null)||
                    map.Roads.CoversPavement(p)||Math.Abs(map.GroundHeight(p)-height)>4)return false;
            }
            const float yardWidth=(float)(2*YardHalf);
            return !map.IsProcedural||map.Suitability.CanBuild(home,Vector2.right,yardWidth,yardWidth,wet);
        }

        bool Dry(MapPoint p,Func<MapPoint,bool> wet)=>InMap(p.X,p.Z)&&
            map.GroundHeight(p)>1.8f&&(wet==null||!wet(p));
    }
}
