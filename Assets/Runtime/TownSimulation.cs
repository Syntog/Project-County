using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    [Serializable]
    public struct TownHome
    {
        public double x,z;
        public float heading;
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
    }

    public sealed class TownSimulation
    {
        public const double GrowthInterval=5;
        const float StreetLength=72,LotPitch=17,Setback=7;
        const int MaximumHomes=2048,MaximumTowns=256;
        static readonly float[] Headings={0,90,45,-45};
        static readonly float[] StreetTurns={0,28,-28,55,-55};
        readonly TerrainMap map;
        readonly Dictionary<int,Town> towns=new();
        int nextId=1;
        double currentTime,nextReview;
        public IReadOnlyDictionary<int,Town> Towns=>towns;
        public event Action<Town> Changed;
        public event Action Reset;

        public sealed class Town
        {
            public readonly int Id;
            public readonly MapPoint Center;
            internal readonly List<int> roads;
            internal readonly List<TownHome> homes;
            internal double Due;
            double minX,minZ,maxX,maxZ;
            public string Name=>"Town "+Id;
            public IReadOnlyList<int> Roads=>roads;
            public IReadOnlyList<TownHome> Homes=>homes;
            public bool Stalled {get;internal set;}

            internal Town(TownRecord record,double clock)
            {
                Id=record.id;Center=new MapPoint(record.x,record.z);
                roads=new List<int>(record.roads);
                homes=new List<TownHome>(record.homes);
                Stalled=record.stalled;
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

            internal bool Near(MapPoint point,double pad)=>point.X>=minX-pad&&point.X<=maxX+pad&&
                point.Z>=minZ-pad&&point.Z<=maxZ+pad;
        }

        internal TownSimulation(TerrainMap map)=>this.map=map;

        public Town At(MapPoint point)
        {
            Town found=null;
            double best=double.PositiveInfinity;
            foreach(var town in towns.Values)
            {
                if(!town.Near(point,24))continue;
                double distance=DistanceSquared(point,town.Center);
                if(distance>=best)continue;
                best=distance;found=town;
            }
            return found;
        }

        internal bool TryPlace(MapPoint site,double time,Func<MapPoint,bool> wet,out Town town,out string error)
        {
            currentTime=time;
            town=null;
            if(towns.Count>=MaximumTowns||nextId==int.MaxValue){error="This map has reached its town limit.";return false;}
            if(!Dry(site,wet)){error="Choose dry land for the town.";return false;}
            foreach(var other in towns.Values)
                if(other.Near(site,80)){error="Choose a spot farther from the existing town.";return false;}

            foreach(float angle in Headings)
            {
                Vector2 direction=Rotate(Vector2.right,angle);
                var start=Move(site,direction,-StreetLength*.5f);
                var end=Move(site,direction,StreetLength*.5f);
                var request=RoadRequest.Between(start,end,null,type:RoadType.LocalStreet);
                if(!TryStreet(request,wet,out var proposal))continue;
                var homes=new List<TownHome>(3);
                foreach(var lot in Lots(proposal))
                {
                    if(!Buildable(lot.Point,wet,homes))continue;
                    homes.Add(lot);
                    if(homes.Count==3)break;
                }
                if(homes.Count<3)continue;
                if(!map.Roads.Build(map,request,wet,out _,out int roadId))continue;
                town=new Town(new TownRecord{id=nextId++,x=site.X,z=site.Z,wait=GrowthInterval,
                    homes=homes.ToArray(),roads=new[]{roadId}},currentTime);
                towns.Add(town.Id,town);
                Changed?.Invoke(town);
                error=null;
                return true;
            }
            error="The town needs room for a starter street and three houses.";
            return false;
        }

        public void Advance(double simulationTime,Func<MapPoint,bool> wet,bool simulate=true)
        {
            currentTime=simulationTime;
            if(!simulate||simulationTime<nextReview||towns.Count==0)return;
            nextReview=simulationTime+.16;
            Town due=null;
            foreach(var town in towns.Values)
                if(town.Due<=simulationTime&&(due==null||town.Due<due.Due))due=town;
            if(due==null)return;
            due.Due=simulationTime+GrowthInterval;
            bool wasStalled=due.Stalled;
            bool grew=due.homes.Count<MaximumHomes&&Grow(due,wet);
            due.Stalled=!grew;
            if(grew||wasStalled!=due.Stalled)Changed?.Invoke(due);
        }

        bool Grow(Town town,Func<MapPoint,bool> wet)
        {
            foreach(int id in town.roads)
            {
                if(!map.Roads.Roads.TryGetValue(id,out var path))continue;
                foreach(var lot in Lots(path))
                {
                    if(!Buildable(lot.Point,wet,null))continue;
                    town.Add(lot);
                    return true;
                }
            }

            for(int i=town.roads.Count-1;i>=0;i--)
            {
                if(!map.Roads.Roads.TryGetValue(town.roads[i],out var path))continue;
                if(Extend(path.Stations[^1],path.Stations[^1].Direction,path.Road.id)||
                    Extend(path.Stations[0],-path.Stations[0].Direction,0))return true;
            }
            return false;

            bool Extend(RoadNetwork.Station end,Vector2 outward,int continuation)
            {
                foreach(float turn in StreetTurns)
                {
                    MapPoint destination=Move(end.Point,Rotate(outward,turn),StreetLength);
                    // The extension must open up vacant frontage instead of looping into the old street.
                    if(map.Roads.Pick(destination,14,out _)!=null)continue;
                    var request=RoadRequest.Between(end.Point,destination,null,continuation,RoadType.LocalStreet);
                    if(!TryStreet(request,wet,out var proposal))continue;
                    int sites=0;
                    foreach(var lot in Lots(proposal))
                    {
                        if(Buildable(lot.Point,wet,null))sites++;
                        if(sites>=2)break;
                    }
                    if(sites<2||!map.Roads.Build(map,request,wet,out _,out int id))continue;
                    town.roads.Add(id);
                    return true;
                }
                return false;
            }
        }

        bool TryStreet(RoadRequest request,Func<MapPoint,bool> wet,out RoadNetwork.Path path)
        {
            var preview=map.Roads.Plan(map,request,wet);
            path=preview.Path;
            if(!preview.CanBuild||path.GradePercent>11||BlocksRoad(path))return false;
            foreach(var station in path.Stations)
                if(Mathf.Abs(map.GroundHeight(station.Point)-station.Height)>6)return false;
            return true;
        }

        static IEnumerable<TownHome> Lots(RoadNetwork.Path path)
        {
            for(float meters=12;meters<=path.Length-10;meters+=LotPitch)
            {
                var at=path.At(meters);
                for(int side=-1;side<=1;side+=2)
                {
                    var spot=at.Offset(side*(path.Profile.HalfWidth+Setback));
                    Vector2 facing=new(at.Direction.y*side,-at.Direction.x*side);
                    yield return new TownHome{x=spot.X,z=spot.Z,heading=Mathf.Atan2(facing.x,facing.y)*Mathf.Rad2Deg};
                }
            }
        }

        bool Buildable(MapPoint point,Func<MapPoint,bool> wet,List<TownHome> pending)
        {
            if(!Dry(point,wet)||HasHomeNear(point,11)||map.Roads.Pick(point,4.7f,out _)!=null)return false;
            if(pending!=null)foreach(var home in pending)if(DistanceSquared(home.Point,point)<121)return false;
            float center=map.GroundHeight(point);
            for(int x=-1;x<=1;x+=2)
            for(int z=-1;z<=1;z+=2)
            {
                var corner=new MapPoint(point.X+x*4,point.Z+z*4);
                if(!Dry(corner,wet)||Mathf.Abs(map.GroundHeight(corner)-center)>2.6f)return false;
            }
            return true;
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

        internal bool BlocksRoad(RoadNetwork.Path path)
        {
            if(towns.Count==0)return false;
            float distance=path.Profile.HalfWidth+5;
            foreach(var at in path.Stations)if(HasHomeNear(at.Point,distance))return true;
            return false;
        }

        internal TownRecord Export(Town town)=>new(){id=town.Id,x=town.Center.X,z=town.Center.Z,homes=town.homes.ToArray(),
            roads=town.roads.ToArray(),stalled=town.Stalled,wait=Math.Clamp(town.Due-currentTime,0,GrowthInterval)};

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
                !double.IsFinite(record.wait)||record.wait<0||record.wait>GrowthInterval||
                record.homes==null||record.homes.Length is <3 or >MaximumHomes||
                record.roads==null||record.roads.Length is <1 or >MaximumHomes)return false;
            foreach(int road in record.roads)if(road<=0)return false;
            foreach(var home in record.homes)
                if(!ValidPoint(home.Point)||!float.IsFinite(home.heading)||Mathf.Abs(home.heading)>360)return false;
            return true;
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
            var town=new Town(record,currentTime);
            towns[town.Id]=town;
            nextId=Math.Max(nextId,town.Id+1);
            Changed?.Invoke(town);
        }

        internal void Replace(TownRecord[] records)
        {
            towns.Clear();
            nextId=1;
            nextReview=currentTime;
            if(records!=null)foreach(var record in records)
            {
                towns.Add(record.id,new Town(record,currentTime));
                nextId=Math.Max(nextId,record.id+1);
            }
            Reset?.Invoke();
        }

        static Vector2 Rotate(Vector2 direction,float angle)
        {
            float radians=angle*Mathf.Deg2Rad;
            float sin=Mathf.Sin(radians),cos=Mathf.Cos(radians);
            return new Vector2(direction.x*cos-direction.y*sin,direction.x*sin+direction.y*cos);
        }
        static MapPoint Move(MapPoint point,Vector2 direction,float distance)=>
            new(point.X+direction.x*distance,point.Z+direction.y*distance);
        static double DistanceSquared(MapPoint a,MapPoint b)=>(a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z);
        static bool ValidPoint(MapPoint p)=>double.IsFinite(p.X)&&double.IsFinite(p.Z)&&
            p.X>=0&&p.Z>=0&&p.X<=TerrainMap.Extent&&p.Z<=TerrainMap.Extent;
    }
}
