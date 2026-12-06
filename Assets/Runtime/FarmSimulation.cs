using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    [Serializable]
    public struct FarmCell : IEquatable<FarmCell>
    {
        public int x,z;
        public FarmCell(int x,int z){this.x=x;this.z=z;}
        public MapPoint Center=>new((x+.5)*FarmSimulation.FieldSize,(z+.5)*FarmSimulation.FieldSize);
        internal bool Valid=>x>=0&&z>=0&&x<FarmSimulation.FieldCount&&z<FarmSimulation.FieldCount;
        public static FarmCell At(MapPoint point)=>new((int)Math.Floor(point.X/FarmSimulation.FieldSize),
            (int)Math.Floor(point.Z/FarmSimulation.FieldSize));
        public bool Equals(FarmCell other)=>x==other.x&&z==other.z;
        public override bool Equals(object obj)=>obj is FarmCell other&&Equals(other);
        public override int GetHashCode()=>HashCode.Combine(x,z);
    }

    [Serializable]
    public sealed class FarmRecord
    {
        public int id,accessRoad,review;
        public double x,z,wait;
        public float heading;
        public FarmCell[] fields;
    }

    public sealed class FarmSimulation
    {
        public const int FieldSamples=24;
        public const int FieldCount=TerrainMap.Samples/FieldSamples;
        public const double FieldSize=FieldSamples*TerrainMap.Spacing;
        public const double FieldAcres=FieldSize*FieldSize/4046.8564224;
        public const double GrowthInterval=22;
        internal const double YardHalf=15,FieldMargin=4;
        const float SurveySpacing=570,MaximumSpur=245;
        static readonly FarmCell[] Neighbors={new(1,0),new(0,1),new(-1,0),new(0,-1)};
        readonly TerrainMap map;
        readonly Dictionary<int,Farm> farms=new();
        readonly Dictionary<FarmCell,Farm> fields=new();
        readonly Dictionary<FarmCell,List<Farm>> yards=new();
        readonly SortedSet<(double due,int id)> schedule=new();
        readonly Queue<int> surveys=new();
        readonly Dictionary<int,int> surveySteps=new();
        int nextId=1;
        double now,nextSurvey;

        public IReadOnlyDictionary<int,Farm> Farms=>farms;
        public event Action<Farm,FarmCell[]> Changed;
        public event Action<TerrainMap.SampleArea> LandChanged;
        public event Action Reset;

        public sealed class Farm
        {
            public readonly int Id,AccessRoad;
            public readonly MapPoint Home;
            public readonly float Heading;
            internal readonly List<FarmCell> fields=new();
            internal readonly HashSet<FarmCell> frontier=new();
            internal readonly Queue<FarmCell> candidates=new();
            internal int Review;
            internal double Due;
            public IReadOnlyList<FarmCell> Fields=>fields;
            public double Acres=>fields.Count*FieldAcres;

            internal Farm(FarmRecord record,double now)
            {
                Id=record.id;AccessRoad=record.accessRoad;Home=new(record.x,record.z);Heading=record.heading;
                Review=record.review;Due=now+record.wait;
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

        static bool PublicAccess(RoadNetwork.Path path)=>path.Road.type is not (RoadType.Interstate or RoadType.RegionalHighway);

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
            var a=FarmCell.At(new(point.X-radius,point.Z-radius));
            var b=FarmCell.At(new(point.X+radius,point.Z+radius));
            for(int x=a.x;x<=b.x;x++)
            for(int z=a.z;z<=b.z;z++)
                if(yards.TryGetValue(new FarmCell(x,z),out var candidates))
                    foreach(var farm in candidates)
                        if(Math.Abs(point.X-farm.Home.X)<=radius&&Math.Abs(point.Z-farm.Home.Z)<=radius)return farm;
            return null;
        }

        public Farm At(MapPoint point)=>YardAt(point)??Owner(FarmCell.At(point));
        internal Farm Owner(FarmCell cell)=>fields.GetValueOrDefault(cell);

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
            // Revisit existing roads slowly so terrain edits may open land later.
            surveySteps[id]=(step+1)%(sites*2);
            surveys.Enqueue(id);
            var entry=path.At(path.Length*((step/2+.5f)/sites));
            Found(entry,step%2==0?1:-1,wet);
        }

        void Found(RoadNetwork.Station entry,int side,Func<MapPoint,bool> wet)
        {
            if(nextId==int.MaxValue||YardAt(entry.Point,420)!=null)return;
            foreach(float setback in new[]{55f,100f})
            {
                MapPoint home=entry.Offset(side*setback);
                if(!Dry(home,wet)||YardAt(home,470)!=null||Owner(FarmCell.At(home))!=null||
                    !SuitableYard(home,wet))continue;
                for(int depth=0;depth<2;depth++)
                {
                    var first=FarmCell.At(entry.Offset(side*(float)(FieldSize*(.68+depth*.58)+setback)));
                    if(!Available(first,wet,home))continue;
                    foreach(var offset in Neighbors)
                    {
                        var second=new FarmCell(first.x+offset.x,first.z+offset.z);
                        if(!Available(second,wet,home))continue;
                        var driveway=entry.Offset(side*(setback-(float)YardHalf));
                        if(!TrySpur(entry.Point,driveway,wet,first,second,out int road))continue;
                        float heading=Mathf.Atan2((float)(driveway.X-home.X),(float)(driveway.Z-home.Z))*Mathf.Rad2Deg;
                        var record=new FarmRecord{id=nextId,accessRoad=road,x=home.X,z=home.Z,
                            heading=heading,wait=GrowthInterval,fields=new[]{first,second}};
                        Receive(record);
                        return;
                    }
                }
            }
        }

        void Grow(Farm farm,Func<MapPoint,bool> wet)
        {
            if(farm.Review<int.MaxValue)farm.Review++;
            double chance=ExpansionChance(farm.Acres);
            uint preference=Mix((uint)farm.Id);
            if(preference%10<6&&farm.fields.Count>=2+(int)(preference/10%3))chance*=.13;
            double roll=Mix((uint)farm.Id*65537u+(uint)farm.Review)/4294967296d;
            if(roll>=chance||!HasAccess(farm))return;
            int attempts=Math.Min(12,farm.candidates.Count);
            for(int i=0;i<attempts;i++)
            {
                var cell=farm.candidates.Dequeue();
                if(!farm.frontier.Contains(cell))continue;
                if(Owner(cell)!=null){farm.frontier.Remove(cell);continue;}
                if(!Available(cell,wet,null)){farm.candidates.Enqueue(cell);continue;}
                AddFieldAccess(cell,farm,wet);
                Claim(farm,cell);
                Changed?.Invoke(farm,new[]{cell});
                return;
            }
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

        void AddFieldAccess(FarmCell cell,Farm farm,Func<MapPoint,bool> wet)
        {
            if(Distance(farm.Home,cell.Center)<FieldSize*1.8)return;
            RoadNetwork.Station closest=default;
            double best=MaximumSpur+1;
            MapPoint end=default;
            foreach(var road in map.Roads.PathsNear(cell.Center,FieldSize*.75+MaximumSpur))
            {
                if(!PublicAccess(road))continue;
                var station=road.Nearest(cell.Center);
                double radius=FieldSize*.5+9;
                var edge=new MapPoint(Math.Clamp(station.Point.X,cell.Center.X-radius,cell.Center.X+radius),
                    Math.Clamp(station.Point.Z,cell.Center.Z-radius,cell.Center.Z+radius));
                double distance=Distance(edge,station.Point);
                if(distance<20)return;
                if(distance>=best)continue;
                closest=station;best=distance;end=edge;
            }
            if(best<=MaximumSpur)TrySpur(closest.Point,end,wet,cell,default,out _);
        }

        bool TrySpur(MapPoint start,MapPoint end,Func<MapPoint,bool> wet,FarmCell first,FarmCell second,out int id)
        {
            id=0;
            if(Distance(start,end)>MaximumSpur)return false;
            var request=RoadRequest.Between(start,end,null,type:RoadType.RuralGravel);
            var preview=map.Roads.Plan(map,request,wet);
            if(!preview.CanBuild||preview.Path.GradePercent>9||
                !map.Roads.Roads.TryGetValue(preview.Path.Road.startRoadId,out var source)||!PublicAccess(source))return false;
            var path=preview.Path;
            if(CrossesField(path,first)||(!second.Equals(default)&&CrossesField(path,second)))return false;
            foreach(var at in path.Stations)
                if(!Dry(at.Point,wet)||Mathf.Abs(at.Height-map.GroundHeight(at.Point))>4)return false;
            return map.Roads.Build(map,request,wet,out _,out id);
        }

        bool SuitableYard(MapPoint home,Func<MapPoint,bool> wet)
        {
            float height=map.GroundHeight(home);
            for(int z=-1;z<=1;z++)
            for(int x=-1;x<=1;x++)
            {
                var point=new MapPoint(home.X+x*YardHalf,home.Z+z*YardHalf);
                if(!Dry(point,wet)||map.Jurisdictions.CityAt(point)!=null||At(point)!=null||
                    map.Roads.CoversPavement(point)||Mathf.Abs(map.GroundHeight(point)-height)>4)return false;
            }
            return true;
        }

        bool Available(FarmCell cell,Func<MapPoint,bool> wet,MapPoint? home)
        {
            if(!cell.Valid||Owner(cell)!=null||YardAt(cell.Center,FieldSize*.5+YardHalf)!=null||
                (home.HasValue&&Math.Abs(cell.Center.X-home.Value.X)<FieldSize*.5+YardHalf&&
                 Math.Abs(cell.Center.Z-home.Value.Z)<FieldSize*.5+YardHalf))return false;
            foreach(var road in map.Roads.PathsNear(cell.Center,FieldSize*.75+24))
                if(CrossesField(road,cell))return false;
            float min=float.PositiveInfinity,max=float.NegativeInfinity;
            for(int z=-2;z<=2;z++)
            for(int x=-2;x<=2;x++)
            {
                var point=new MapPoint(cell.Center.X+x*(FieldSize*.245),cell.Center.Z+z*(FieldSize*.245));
                if(!Dry(point,wet)||map.Jurisdictions.CityAt(point)!=null||map.Gradient(point).magnitude>.24f)return false;
                float height=map.GroundHeight(point);
                min=Math.Min(height,min);max=Math.Max(height,max);
            }
            return max-min<36;
        }

        bool Dry(MapPoint point,Func<MapPoint,bool> wet)=>point.X>0&&point.Z>0&&point.X<TerrainMap.Extent&&
            point.Z<TerrainMap.Extent&&map.GroundHeight(point)>1.8f&&(wet==null||!wet(point));

        static bool CrossesField(RoadNetwork.Path path,FarmCell cell)
        {
            double half=FieldSize*.5-FieldMargin+path.Profile.HalfWidth;
            MapPoint center=cell.Center;
            for(int i=1;i<path.Stations.Length;i++)
                if(Intersects(path.Stations[i-1].Point,path.Stations[i].Point,center,half))return true;
            return false;
        }

        internal bool BlocksRoad(RoadNetwork.Path path)
        {
            if(farms.Count==0)return false;
            double pad=path.Profile.HalfWidth+10;
            foreach(var station in path.Stations)
            {
                if(YardAt(station.Point,pad)!=null)return true;
                var a=FarmCell.At(new(station.Point.X-pad,station.Point.Z-pad));
                var b=FarmCell.At(new(station.Point.X+pad,station.Point.Z+pad));
                for(int x=a.x;x<=b.x;x++)
                for(int z=a.z;z<=b.z;z++)
                {
                    var cell=new FarmCell(x,z);
                    if(Owner(cell)==null)continue;
                    double half=FieldSize*.5-FieldMargin+path.Profile.HalfWidth;
                    if(Math.Abs(station.Point.X-cell.Center.X)<half&&Math.Abs(station.Point.Z-cell.Center.Z)<half)
                        return true;
                }
            }
            return false;
        }

        static bool Intersects(MapPoint a,MapPoint b,MapPoint center,double half)
        {
            double from=0,to=1;
            return Clip(a.X-center.X,b.X-a.X)&&Clip(a.Z-center.Z,b.Z-a.Z);

            bool Clip(double start,double delta)
            {
                if(Math.Abs(delta)<.0001)return Math.Abs(start)<=half;
                double first=(-half-start)/delta,last=(half-start)/delta;
                from=Math.Max(from,Math.Min(first,last));to=Math.Min(to,Math.Max(first,last));
                return from<=to;
            }
        }

        static double Distance(MapPoint a,MapPoint b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z));

        static uint Mix(uint x)
        {
            x^=x>>16;x*=0x7feb352d;x^=x>>15;x*=0x846ca68b;return x^(x>>16);
        }

        void Claim(Farm farm,FarmCell cell)
        {
            farm.frontier.Remove(cell);
            fields.Add(cell,farm);
            farm.fields.Add(cell);
            foreach(var offset in Neighbors)
            {
                var neighbor=new FarmCell(cell.x+offset.x,cell.z+offset.z);
                if(neighbor.Valid&&Owner(neighbor)==null&&farm.frontier.Add(neighbor))farm.candidates.Enqueue(neighbor);
            }
            int x=cell.x*FieldSamples,z=cell.z*FieldSamples;
            LandChanged?.Invoke(new TerrainMap.SampleArea(x,z,x+FieldSamples,z+FieldSamples));
        }

        internal void Receive(FarmRecord record)
        {
            if(!Valid(record))return;
            bool newFarm=!farms.TryGetValue(record.id,out var farm);
            foreach(var cell in record.fields)
                if(Owner(cell) is Farm other&&other!=farm)return;
            if(newFarm)
            {
                farm=new Farm(record,now);
                farms.Add(farm.Id,farm);
                schedule.Add((farm.Due,farm.Id));
                nextId=Math.Max(nextId,farm.Id+1);
                var key=FarmCell.At(farm.Home);
                if(!yards.TryGetValue(key,out var nearby))yards.Add(key,nearby=new List<Farm>());
                nearby.Add(farm);
                int x=(int)(farm.Home.X/TerrainMap.Spacing),z=(int)(farm.Home.Z/TerrainMap.Spacing);
                LandChanged?.Invoke(new TerrainMap.SampleArea(x-2,z-2,x+2,z+2));
            }
            var added=new List<FarmCell>();
            foreach(var cell in record.fields)
            {
                if(Owner(cell)!=null)continue;
                Claim(farm,cell);
                added.Add(cell);
            }
            if(added.Count>0)Changed?.Invoke(farm,added.ToArray());
        }

        internal FarmRecord Export(Farm farm,FarmCell[] selected=null)=>new(){id=farm.Id,accessRoad=farm.AccessRoad,
            x=farm.Home.X,z=farm.Home.Z,heading=farm.Heading,wait=Math.Clamp(farm.Due-now,0,GrowthInterval),
            review=farm.Review,fields=selected??farm.fields.ToArray()};

        internal FarmRecord[] Export()
        {
            var records=new FarmRecord[farms.Count];
            int i=0;
            foreach(var farm in farms.Values)records[i++]=Export(farm);
            return records;
        }

        internal void Replace(FarmRecord[] records)
        {
            farms.Clear();fields.Clear();yards.Clear();schedule.Clear();nextId=1;nextSurvey=now+2;
            ResetSurveys();
            Reset?.Invoke();
            if(records!=null)foreach(var record in records)Receive(record);
        }

        static bool Valid(FarmRecord record)
        {
            if(record==null||record.id<=0||record.id==int.MaxValue||record.accessRoad<=0||record.review<0||
                !double.IsFinite(record.x)||!double.IsFinite(record.z)||record.x<YardHalf||record.z<YardHalf||
                record.x>TerrainMap.Extent-YardHalf||record.z>TerrainMap.Extent-YardHalf||
                !float.IsFinite(record.heading)||!double.IsFinite(record.wait)||
                record.wait<0||record.wait>GrowthInterval||record.fields==null||record.fields.Length==0)return false;
            foreach(var field in record.fields)if(!field.Valid)return false;
            return true;
        }

        internal static bool ValidSnapshot(FarmRecord[] records)
        {
            if(records==null)return true;
            var ids=new HashSet<int>();
            var occupied=new HashSet<FarmCell>();
            foreach(var record in records)
            {
                if(!Valid(record)||!ids.Add(record.id))return false;
                foreach(var cell in record.fields)if(!occupied.Add(cell))return false;
            }
            return true;
        }
    }
}
