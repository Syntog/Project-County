using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public enum HousingType { House, Duplex, Apartment, Skyscraper }

    [Serializable]
    public struct TownHome
    {
        public double x,z;
        public float heading;
        public HousingType type;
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
        double currentTime,nextReview;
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
            internal readonly uint LayoutSeed;
            internal int Layout => (int)(LayoutSeed%3);
            internal double Due;
            double minX,minZ,maxX,maxZ;
            public string Name=>Limits.Name;
            public IReadOnlyList<int> Roads=>roads;
            public IReadOnlyList<TownHome> Homes=>homes;
            public bool Stalled {get;internal set;}

            internal Town(TownRecord record,double clock,JurisdictionMap.Area limits)
            {
                Id=record.id;Center=new MapPoint(record.x,record.z);Limits=limits;
                LayoutSeed=SiteSeed(Center);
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
            if(towns.Count>=MaximumTowns||nextId==int.MaxValue){error="This map has reached its town limit.";return false;}
            if(!Dry(site,wet)){error="Choose dry land for the town.";return false;}
            var limits=map.BaseJurisdictions.TownLimits(nextId,site);
            if(InArea(limits.Id)!=null){error="This city is already growing.";return false;}
            if(map.BaseJurisdictions.Find(limits.Id)==null)
                foreach(var area in map.Jurisdictions.Areas)
                    if(area.IsCity&&limits.Overlaps(area)){error="Choose inside a city or farther from its limits.";return false;}
            foreach(var other in towns.Values)
                if(other.Near(site,80)){error="Choose a spot farther from the existing town.";return false;}

            int firstHeading=(int)(SiteSeed(site)%Headings.Length);
            for(int option=0;option<Headings.Length;option++)
            {
                float angle=Headings[(firstHeading+option)%Headings.Length];
                Vector2 direction=Rotate(Vector2.right,angle);
                var start=Move(site,direction,-StreetLength*.5f);
                var end=Move(site,direction,StreetLength*.5f);
                var request=RoadRequest.Between(start,end,null,type:RoadType.LocalStreet);
                if(!TryStreet(request,limits,wet,out var proposal))continue;
                var homes=new List<TownHome>(3);
                foreach(var lot in Lots(proposal,limits))
                {
                    if(!Buildable(lot.Point,limits,wet,homes))continue;
                    homes.Add(lot);
                    if(homes.Count==3)break;
                }
                if(homes.Count<3)continue;
                if(!map.Roads.Build(map,request,wet,out _,out int roadId))continue;
                town=new Town(new TownRecord{id=nextId++,x=site.X,z=site.Z,wait=GrowthInterval,
                    homes=homes.ToArray(),roads=new[]{roadId}},currentTime,limits);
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
            bool grew=Grow(due,wet);
            due.Stalled=!grew;
            if(grew||wasStalled!=due.Stalled)Changed?.Invoke(due);
        }

        bool Grow(Town town,Func<MapPoint,bool> wet)
        {
            var streets=new List<RoadNetwork.Path>();
            var bounds=town.Limits.SampleBounds;
            TownHome? nearest=null;
            double best=double.PositiveInfinity;
            foreach(var path in map.Roads.Roads.Values)
            {
                if(path.Road.type==RoadType.Interstate||path.Area.MinX>bounds.MaxX||path.Area.MaxX<bounds.MinX||
                    path.Area.MinZ>bounds.MaxZ||path.Area.MaxZ<bounds.MinZ)continue;
                streets.Add(path);
                if(town.homes.Count>=MaximumHomes)continue;
                foreach(var lot in Lots(path,town.Limits))
                {
                    double score=DistanceSquared(town.Center,lot.Point);
                    if(score>=best||!Buildable(lot.Point,town.Limits,wet,null))continue;
                    best=score;
                    nearest=lot;
                }
            }
            if(nearest.HasValue)
            {
                town.Add(nearest.Value);
                return true;
            }
            bool reachedLimits=false;
            bool preferJunction=town.roads.Count>1&&(town.Layout!=2||town.roads.Count%3==0);
            foreach(var path in streets)
            {
                var start=path.Stations[0];var end=path.Stations[^1];
                if(preferJunction&&TrySideStreet(path))return true;
                if(TryEnd(end,end.Direction,path.Road.id)||TryEnd(start,-start.Direction,0))return true;
                if(!preferJunction&&town.roads.Count>1&&TrySideStreet(path))return true;
            }
            return reachedLimits&&Upgrade(town,wet);

            bool TrySideStreet(RoadNetwork.Path path)
            {
                if(path.Road.type is RoadType.Interstate or RoadType.RegionalHighway||path.Length<70)return false;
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
                    if(Extend(at,across,0,true)||Extend(at,-across,0,true))return true;
                }
                return false;
            }

            bool TryEnd(RoadNetwork.Station end,Vector2 outward,int continuation)
            {
                if(!town.Limits.Contains(end.Point))return false;
                reachedLimits|=town.Limits.NearEdge(end.Point,StreetLength+6);
                return town.homes.Count<MaximumHomes&&town.roads.Count<MaximumHomes&&Extend(end,outward,continuation,false);
            }

            bool Extend(RoadNetwork.Station end,Vector2 outward,int continuation,bool sideStreet)
            {
                if(town.homes.Count>=MaximumHomes||town.roads.Count>=MaximumHomes)return false;
                float[] turns=StreetTurns[town.Layout],lengths=StreetLengths[town.Layout];
                bool firstExtension=town.roads.Count==1;
                int turnCount=sideStreet?1:turns.Length;
                float handedness=((town.LayoutSeed+(uint)town.roads.Count)&1)==0?1:-1;
                foreach(float length in lengths)
                for(int i=0;i<turnCount;i++)
                {
                    float turn=i==0&&(sideStreet||firstExtension)?0:turns[i]*handedness;
                    if(firstExtension&&i>0&&turn==0)turn=turns[0]*handedness;
                    MapPoint destination=Move(end.Point,Rotate(outward,turn),length);
                    if(!town.Limits.ContainsSegment(end.Point,destination))continue;
                    var request=RoadRequest.Between(end.Point,destination,null,continuation,RoadType.LocalStreet);
                    if(!TryStreet(request,town.Limits,wet,out var proposal)||
                        proposal.Road.startRoadId==0||proposal.Road.endRoadId==proposal.Road.startRoadId||
                        !HasStreetRoom(proposal,Spacing[town.Layout]))continue;
                    int sites=0;
                    foreach(var lot in Lots(proposal,town.Limits))
                    {
                        if(Buildable(lot.Point,town.Limits,wet,null))sites++;
                        if(sites>=2)break;
                    }
                    if(sites<2||!map.Roads.Build(map,request,wet,out _,out int id))continue;
                    town.roads.Add(id);
                    return true;
                }
                return false;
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
            return true;
        }

        bool TryStreet(RoadRequest request,JurisdictionMap.Area limits,Func<MapPoint,bool> wet,out RoadNetwork.Path path)
        {
            var preview=map.Roads.Plan(map,request,wet);
            path=preview.Path;
            if(!preview.CanBuild||path.GradePercent>11||BlocksRoad(path))return false;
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

        static IEnumerable<TownHome> Lots(RoadNetwork.Path path,JurisdictionMap.Area limits)
        {
            for(float meters=12;meters<=path.Length-10;meters+=LotPitch)
            {
                var at=path.At(meters);
                if(!limits.Contains(at.Point))continue;
                for(int side=-1;side<=1;side+=2)
                {
                    var spot=at.Offset(side*(path.Profile.HalfWidth+Setback));
                    Vector2 facing=new(at.Direction.y*side,-at.Direction.x*side);
                    yield return new TownHome{x=spot.X,z=spot.Z,heading=Mathf.Atan2(facing.x,facing.y)*Mathf.Rad2Deg};
                }
            }
        }

        bool Buildable(MapPoint point,JurisdictionMap.Area limits,Func<MapPoint,bool> wet,List<TownHome> pending)
        {
            if(!LotInside(limits,point)||!Dry(point,wet)||HasHomeNear(point,11)||
                map.Farms.At(point)!=null||map.Roads.CoversPavement(point))return false;
            if(pending!=null)foreach(var home in pending)if(DistanceSquared(home.Point,point)<121)return false;
            float center=map.GroundHeight(point);
            for(int x=-1;x<=1;x+=2)
            for(int z=-1;z<=1;z+=2)
            {
                var corner=new MapPoint(point.X+x*4,point.Z+z*4);
                if(!Dry(corner,wet)||map.Farms.At(corner)!=null||map.Roads.CoversPavement(corner)||
                    Mathf.Abs(map.GroundHeight(corner)-center)>2.6f)return false;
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
                if(!ValidPoint(home.Point)||!float.IsFinite(home.heading)||Mathf.Abs(home.heading)>360||
                    (uint)home.type>(uint)HousingType.Skyscraper)return false;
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
            var town=Read(record);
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
                towns.Add(record.id,Read(record));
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
