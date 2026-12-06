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
        public int id,accessRoad,review,nextParcel;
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
        const int SurveySpacing=560;
        readonly TerrainMap map;
        readonly Dictionary<int,Farm> farms=new();
        readonly Dictionary<long,List<Plot>> spatial=new();
        readonly Dictionary<long,List<Farm>> yards=new();
        readonly SortedSet<(double due,int id)> schedule=new();
        readonly Queue<int> surveys=new();
        readonly Dictionary<int,int> surveySteps=new();
        int nextId=1;
        double now,nextSurvey;

        public IReadOnlyDictionary<int,Farm> Farms=>farms;
        public event Action<Farm,FarmParcel[]> Changed;
        public event Action<TerrainMap.SampleArea> LandChanged;
        public event Action Reset;
        internal event Action<FarmParcelChange> Replotted;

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
            internal readonly List<Plot> fields=new();
            internal readonly Dictionary<int,Plot> byId=new();
            internal List<(MapPoint start,MapPoint end)> Frontier;
            internal int Review,NextParcel=1;
            internal double Due;
            public IReadOnlyList<Plot> Fields=>fields;
            public double Acres {get;internal set;}
            public int WoodlandCount {get;internal set;}
            public int WheatCount {get;internal set;}

            internal Farm(FarmRecord record,double now)
            {
                Id=record.id;AccessRoad=record.accessRoad;Home=new MapPoint(record.x,record.z);
                Heading=record.heading;Review=record.review;Due=now+record.wait;
            }
        }

        internal FarmSimulation(TerrainMap map)
        {
            this.map=map;
            map.Roads.Changed+=RoadChanged;
            map.Roads.Reset+=ResetSurveys;
        }

        public static double ExpansionChance(double acres)
        {
            double scale=acres/466;
            return .60/(1+scale*scale);
        }

        public static bool NewFieldIsWoodland(int farmId,int parcelId)=>
            FarmPlotGeometry.Roll(unchecked((uint)farmId*175649u+(uint)parcelId*42589u))<WoodlandChance;

        static bool PublicAccess(RoadNetwork.Path path)=>path.Road.type is not (RoadType.Interstate or RoadType.RegionalHighway);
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
            if(added&&PublicAccess(path)&&!surveySteps.ContainsKey(path.Road.id))
            {
                surveySteps.Add(path.Road.id,0);
                surveys.Enqueue(path.Road.id);
            }
        }

        void ResetSurveys()
        {
            surveys.Clear();surveySteps.Clear();
            foreach(var path in map.Roads.Roads.Values)RoadChanged(path,true);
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
            now=simulationTime;
            if(!simulate)return;
            if(schedule.Count>0&&schedule.Min.due<=now)
            {
                var current=schedule.Min;
                schedule.Remove(current);
                var farm=farms[current.id];
                farm.Due+=GrowthInterval;
                schedule.Add((farm.Due,farm.Id));
                Grow(farm,wet);
                return;
            }
            if(now<nextSurvey||surveys.Count==0)return;
            nextSurvey=now+2;
            int id=surveys.Dequeue();
            if(!map.Roads.Roads.TryGetValue(id,out var path)){surveySteps.Remove(id);return;}
            int step=surveySteps[id];
            int sites=Math.Max(1,(int)Math.Ceiling(path.Length/SurveySpacing));
            surveySteps[id]=(step+1)%(sites*2);
            surveys.Enqueue(id);
            float offset=(FarmPlotGeometry.Roll((uint)(id*983+step/2))-.5f)*.34f;
            Found(path,path.Length*((step/2+.5f+offset)/sites),step%2==0?1:-1,wet);
        }

        void Found(RoadNetwork.Path road,float station,int side,Func<MapPoint,bool> wet)
        {
            var entry=road.At(station);
            if(nextId==int.MaxValue||YardAt(entry.Point,430)!=null)return;
            MapPoint home=entry.Offset(side*55);
            if(YardAt(home,440)!=null||!SuitableYard(home,wet))return;
            float variation=FarmPlotGeometry.Roll((uint)(road.Road.id*9841+(int)station));
            float firstLength=160+variation*128,secondLength=190+(1-variation)*90;
            double depth=255+variation*140;
            float angle=Mathf.Atan2(entry.Direction.y,entry.Direction.x);
            var first=Roadside(road,station-28-firstLength,station-28,side,depth,home,wet);
            var second=Roadside(road,station+28,station+28+secondLength,side,depth*.88,home,wet);
            if(first==null&&second==null)return;
            if(first==null)first=Adjacent(second,depth*.72,wet);
            if(second==null)second=Adjacent(first,depth*.72,wet);
            if(first==null||second==null||FarmPlotGeometry.Acres(first)+FarmPlotGeometry.Acres(second)<24)return;
            if(FarmPlotGeometry.Overlaps(first,second)||!CanClaim(first)||!CanClaim(second))return;
            var driveway=entry.Offset(side*(55-(float)YardHalf));
            var request=RoadRequest.Between(entry.Point,driveway,null,type:RoadType.RuralGravel);
            var preview=map.Roads.Plan(map,request,wet);
            if(!preview.CanBuild||preview.Path.GradePercent>9||preview.Path.Road.startRoadId!=road.Road.id)return;
            foreach(var at in preview.Path.Stations)
                if(!Dry(at.Point,wet)||Math.Abs(at.Height-map.GroundHeight(at.Point))>4)return;
            Paths64 access=FarmPlotGeometry.Road(preview.Path);
            if(FarmPlotGeometry.Acres(Clipper.Intersect(first,access,FillRule.NonZero))>.002||
                FarmPlotGeometry.Acres(Clipper.Intersect(second,access,FillRule.NonZero))>.002)return;
            if(!map.Roads.Build(map,request,wet,out _,out int accessRoad))return;
            float heading=Mathf.Atan2((float)(driveway.X-home.X),(float)(driveway.Z-home.Z))*Mathf.Rad2Deg;
            int id=nextId;
            Receive(new FarmRecord{id=id,accessRoad=accessRoad,x=home.X,z=home.Z,heading=heading,wait=GrowthInterval,
                parcels=new[]{NewParcel(id,1,first,angle),NewParcel(id,2,second,angle)}});
        }

        Paths64 Roadside(RoadNetwork.Path road,float start,float end,int side,double depth,MapPoint home,Func<MapPoint,bool> wet)
        {
            start=Mathf.Clamp(start,0,road.Length);end=Mathf.Clamp(end,0,road.Length);
            if(end-start<72)return null;
            int divisions=Math.Max(3,(int)Math.Ceiling((end-start)/15));
            var ring=new List<FarmVertex>(divisions*2+2);
            for(int i=0;i<=divisions;i++)
                ring.Add(new FarmVertex(road.At(Mathf.Lerp(start,end,i/(float)divisions)).Point));
            for(int i=divisions;i>=0;i--)
            {
                float u=i/(float)divisions;
                float rear=(float)(depth*(.84+.18*u+.06*Math.Sin(u*Math.PI)));
                ring.Add(new FarmVertex(road.At(Mathf.Lerp(start,end,u)).Offset(side*rear)));
            }
            foreach(var piece in Available(new Paths64{FarmPlotGeometry.Path(ring)},home,wet))
                if(FarmPlotGeometry.Acres(piece)>=8)return piece;
            return null;
        }

        Paths64 Adjacent(Paths64 source,double depth,Func<MapPoint,bool> wet)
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
            var proposal=EdgeProposal(ring[longest].Point,ring[(longest+1)%ring.Length].Point,depth,.96);
            foreach(var piece in Available(Clipper.Difference(proposal,source,FillRule.NonZero),null,wet))
                if(FarmPlotGeometry.Acres(piece)>=8)return piece;
            return null;
        }

        void Grow(Farm farm,Func<MapPoint,bool> wet)
        {
            if(farm.Review<int.MaxValue)farm.Review++;
            if(farm.fields.Count==0)return;
            uint seed=unchecked((uint)farm.Id*65537u+(uint)farm.Review);
            double chance=ExpansionChance(farm.Acres);
            if(FarmPlotGeometry.Roll((uint)farm.Id)<.6&&farm.Acres>=58+20*FarmPlotGeometry.Roll((uint)farm.Id+921))chance*=.13;
            if(FarmPlotGeometry.Roll(seed)>=chance||!HasAccess(farm))return;
            var frontier=farm.Frontier??=BuildFrontier(farm);
            int offset=(int)(FarmPlotGeometry.Roll(seed+17)*frontier.Count);
            int proposals=0;
            for(int attempt=0;attempt<Math.Min(24,frontier.Count)&&proposals<5;attempt++)
            {
                var (start,end)=frontier[(offset+attempt)%frontier.Count];
                double length=Distance(start,end);
                Vector2 tangent=Direction(start,end),outwards=new(tangent.y,-tangent.x);
                int open=0;
                for(int i=1;i<=3;i++)
                {
                    var point=FarmPlotGeometry.Move(FarmPlotGeometry.Move(start,tangent,length*i/4),outwards,24);
                    if(PlotAt(point)==null&&YardAt(point,YardHalf)==null&&Dry(point,wet))open++;
                }
                if(open<2)continue;
                proposals++;
                double depth=Math.Min(145+FarmPlotGeometry.Roll(seed+(uint)(attempt+101))*200,length*1.75+45);
                var proposal=EdgeProposal(start,end,depth,.93);
                foreach(var available in Available(proposal,null,wet))
                foreach(var piece in FarmPlotGeometry.RemoveNarrowGrowth(available))
                {
                    double acres=FarmPlotGeometry.Acres(piece);
                    if(acres<2.5)continue;
                    const double probeStep=6;
                    int probes=(int)Math.Ceiling(length/probeStep);
                    double spacing=length/probes,contact=0,longestContact=0;
                    Plot source=null;
                    bool singleSource=true;
                    for(int i=0;i<probes;i++)
                    {
                        var point=FarmPlotGeometry.Move(start,tangent,(i+.5)*spacing);
                        var neighbour=PlotAt(FarmPlotGeometry.Move(point,outwards,-1));
                        if(neighbour?.Owner!=farm||!FarmPlotGeometry.Contains(piece,FarmPlotGeometry.Move(point,outwards,1)))
                        {contact=0;continue;}
                        contact+=spacing;
                        longestContact=Math.Max(contact,longestContact);
                        source??=neighbour;
                        singleSource&=source==neighbour;
                    }
                    if(longestContact<Math.Max(34,length*.40))continue;
                    if(acres<8)
                    {
                        if(!singleSource)continue;
                        var adjoining=new Paths64(source.Paths);
                        adjoining.AddRange(piece);
                        var joined=FarmPlotGeometry.Parts(ClipType.Union,adjoining);
                        if(joined.Count!=1||FarmPlotGeometry.Perimeter(joined[0])-FarmPlotGeometry.Perimeter(source.Paths)>longestContact||
                            !CanClaim(joined[0],source))continue;
                        var replacement=new FarmParcel{id=source.Record.id,land=source.Record.land,
                            rowAngle=source.Record.rowAngle,rings=FarmPlotGeometry.Rings(joined[0])};
                        var change=new FarmParcelChange{farmId=farm.Id,removedParcel=source.Record.id,parcels=new[]{replacement}};
                        ApplyCuts(new[]{change});Replotted?.Invoke(change);
                        return;
                    }
                    if(!CanClaim(piece))continue;
                    float angle=Mathf.Atan2(tangent.y,tangent.x);
                    var parcel=NewParcel(farm.Id,farm.NextParcel,piece,angle);
                    Claim(farm,parcel);
                    Changed?.Invoke(farm,new[]{parcel});
                    AddGravelAccess(farm,parcel,wet);
                    return;
                }
            }
        }

        static List<(MapPoint start,MapPoint end)> BuildFrontier(Farm farm)
        {
            var paths=new Paths64();
            foreach(var plot in farm.fields)paths.AddRange(plot.Paths);
            var edges=new List<(MapPoint start,MapPoint end)>();
            foreach(var piece in FarmPlotGeometry.Parts(ClipType.Union,paths))
            {
                var ring=piece[0];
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
            return edges;
        }

        static Vector2 Direction(MapPoint start,MapPoint end)=>
            new Vector2((float)(end.X-start.X),(float)(end.Z-start.Z)).normalized;

        static Paths64 EdgeProposal(MapPoint start,MapPoint end,double depth,double width)
        {
            Vector2 tangent=Direction(start,end);
            Vector2 outwards=new(tangent.y,-tangent.x);
            double inset=(1-width)*Distance(start,end)*.5;
            start=FarmPlotGeometry.Move(start,tangent,inset-2);
            end=FarmPlotGeometry.Move(end,tangent,-inset+2);
            return new Paths64{FarmPlotGeometry.Path(new[]{new FarmVertex(FarmPlotGeometry.Move(start,outwards,-.12)),
                new FarmVertex(FarmPlotGeometry.Move(end,outwards,-.12)),
                new FarmVertex(FarmPlotGeometry.Move(FarmPlotGeometry.Move(end,tangent,depth*.10),outwards,depth*.79)),
                new FarmVertex(FarmPlotGeometry.Move(FarmPlotGeometry.Move(start,tangent,-depth*.12),outwards,depth))})};
        }

        bool CanClaim(Paths64 paths,Plot except=null)
        {
            var bounds=FarmPlotGeometry.Bounds(paths);
            foreach(var plot in PlotsIn(bounds.Left,bounds.Bottom,bounds.Right,bounds.Top))
                if(plot!=except&&FarmPlotGeometry.Overlaps(paths,plot.Paths))return false;
            return true;
        }

        IEnumerable<Paths64> Available(Paths64 subject,MapPoint? pendingYard,Func<MapPoint,bool> wet)
        {
            if(subject.Count==0)yield break;
            FarmBounds bounds=FarmPlotGeometry.Bounds(subject);
            var blockers=new Paths64();
            foreach(var plot in PlotsIn(bounds.Left,bounds.Bottom,bounds.Right,bounds.Top))blockers.AddRange(plot.Paths);
            foreach(long key in Buckets(bounds.Expanded(YardHalf)))
                if(yards.TryGetValue(key,out var list))
                    foreach(var farm in list)blockers.AddRange(FarmPlotGeometry.Yard(farm.Home));
            if(pendingYard.HasValue)blockers.AddRange(FarmPlotGeometry.Yard(pendingYard.Value));
            foreach(var road in map.Roads.PathsNear(bounds.Center,Math.Max(bounds.Width,bounds.Height)*.5+35))
                blockers.AddRange(FarmPlotGeometry.Road(road));
            foreach(var piece in FarmPlotGeometry.Parts(ClipType.Difference,subject,blockers))
                if(FarmPlotGeometry.Acres(piece)>=2.5&&FarmPlotGeometry.HasWorkingWidth(piece)&&Suitable(piece,wet))
                    yield return piece;
        }

        bool HasAccess(Farm farm)
        {
            if(map.Roads.Roads.TryGetValue(farm.AccessRoad,out var access))
                foreach(var junction in access.Junctions)
                    foreach(var road in junction.Roads.Keys)
                        if(road!=access&&PublicAccess(road))return true;
            foreach(var road in map.Roads.PathsNear(farm.Home,65))
                if(road.Road.id!=farm.AccessRoad&&PublicAccess(road)&&Distance(road.Nearest(farm.Home).Point,farm.Home)<=42)
                    return true;
            return false;
        }

        void AddGravelAccess(Farm farm,FarmParcel parcel,Func<MapPoint,bool> wet)
        {
            var plot=farm.byId[parcel.id];
            if(Distance(farm.Home,plot.Center)<490)return;
            MapPoint start=default,end=default;
            double best=205;
            foreach(var road in map.Roads.PathsNear(plot.Center,325))
            {
                if(!PublicAccess(road))continue;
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
                PlanCuts(preview.Path).Length!=0)return;
            foreach(var station in preview.Path.Stations)
                if(!Dry(station.Point,wet)||Math.Abs(station.Height-map.GroundHeight(station.Point))>4)return;
            map.Roads.Build(map,request,wet,out _,out _);
        }

        bool Suitable(Paths64 paths,Func<MapPoint,bool> wet)
        {
            FarmBounds bounds=FarmPlotGeometry.Bounds(paths);
            foreach(var point in paths[0])
                if(!Dry(new MapPoint(point.X/FarmPlotGeometry.Units,point.Y/FarmPlotGeometry.Units),wet))return false;
            int cols=Math.Clamp((int)Math.Ceiling(bounds.Width/60),2,12);
            int rows=Math.Clamp((int)Math.Ceiling(bounds.Height/60),2,12);
            bool visited=false;
            for(int z=0;z<rows;z++)
            for(int x=0;x<cols;x++)
            {
                var p=new MapPoint(bounds.Left+bounds.Width*(x+.5)/cols,bounds.Bottom+bounds.Height*(z+.5)/rows);
                if(!FarmPlotGeometry.Contains(paths,p))continue;
                if(!Dry(p,wet)||map.Gradient(p).magnitude>.29f||map.Jurisdictions.CityAt(p)!=null)return false;
                visited=true;
            }
            if(visited)return true;
            var center=FarmPlotGeometry.Interior(paths);
            return Dry(center,wet)&&map.Gradient(center).magnitude<=.29f&&map.Jurisdictions.CityAt(center)==null;
        }

        bool SuitableYard(MapPoint home,Func<MapPoint,bool> wet)
        {
            float height=map.GroundHeight(home);
            for(int z=-1;z<=1;z++)
            for(int x=-1;x<=1;x++)
            {
                var p=new MapPoint(home.X+x*YardHalf,home.Z+z*YardHalf);
                if(!Dry(p,wet)||map.Jurisdictions.CityAt(p)!=null||At(p)!=null||
                    map.Roads.CoversPavement(p)||Math.Abs(map.GroundHeight(p)-height)>4)return false;
            }
            return true;
        }

        bool Dry(MapPoint p,Func<MapPoint,bool> wet)=>p.X>=0&&p.Z>=0&&p.X<=TerrainMap.Extent&&p.Z<=TerrainMap.Extent&&
            map.GroundHeight(p)>1.8f&&(wet==null||!wet(p));
    }
}
