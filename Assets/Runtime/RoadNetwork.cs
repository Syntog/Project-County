using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    [Serializable]
    public struct RoadRecord
    {
        public int id,startRoadId,endRoadId;
        public double x0,z0,x1,z1,bendX,bendZ;
        public float y0,y1;
        public float lateralOffset;
        public bool curved;
        public MapPoint Start=>RoadNetwork.Center(this,0);
        public MapPoint End=>RoadNetwork.Center(this,1);
        internal MapPoint BaseStart=>new(x0,z0);
        internal MapPoint BaseEnd=>new(x1,z1);
        public MapPoint Bend=>new(bendX,bendZ);
    }

    [Serializable]
    public struct RoadRequest
    {
        public double x0,z0,x1,z1,bendX,bendZ;
        public bool curved;
        public int parallelTo,fromRoadEnd;
        public float offset;
        public static RoadRequest Between(MapPoint a,MapPoint b,MapPoint? bend,int fromRoadEnd=0)
        {
            MapPoint control=bend??default;
            return new RoadRequest{x0=a.X,z0=a.Z,x1=b.X,z1=b.Z,curved=bend.HasValue,fromRoadEnd=fromRoadEnd,
                bendX=control.X,bendZ=control.Z};
        }
    }

    public sealed class RoadNetwork
    {
        public const float LaneWidth=3.6576f,OutsideShoulder=3.048f,InsideShoulder=1.2192f;
        public const float MedianHalf=6f;
        public const float PavementHalf=MedianHalf+InsideShoulder+2*LaneWidth+OutsideShoulder;
        public const float DitchOffset=PavementHalf+5;
        public const float MaximumFootprint=DitchOffset+84;
        public const float MinimumSpacing=42,MaximumSpacing=220;
        public const float RecommendedGrade=4,RecommendedCurveAngle=30;
        const float SnapDistance=25,MinimumLength=45,MaximumLength=6500;
        const float EndpointSnapDistance=12,JunctionApproach=115;
        const double BucketSize=128;

        public readonly struct Station
        {
            public readonly MapPoint Point;
            public readonly Vector2 Direction;
            public readonly float Height,Distance;
            public Station(MapPoint point,Vector2 direction,float height,float distance)
            {Point=point;Direction=direction;Height=height;Distance=distance;}
            public MapPoint Offset(float meters)=>new(Point.X-Direction.y*meters,Point.Z+Direction.x*meters);
        }

        public sealed class Path
        {
            public readonly RoadRecord Road;
            public readonly Station[] Stations;
            public readonly TerrainMap.SampleArea Area;
            public float Length=>Stations[^1].Distance;
            public float GradePercent=>Mathf.Abs(Road.y1-Road.y0)*100/Length;
            public float CurveAngle {get;}

            internal Path(RoadRecord road)
            {
                Road=road;
                double length=Distance(road.BaseStart,road.BaseEnd);
                if(road.curved)length=Distance(road.BaseStart,road.Bend)+Distance(road.Bend,road.BaseEnd)
                    +Math.Abs(road.lateralOffset)*Math.PI;
                int segments=Math.Clamp((int)Math.Ceiling(length/9),2,1400);
                Stations=new Station[segments+1];
                float traveled=0;
                double minX=road.Start.X,maxX=minX,minZ=road.Start.Z,maxZ=minZ;
                for(int i=0;i<=segments;i++)
                {
                    double t=i/(double)segments;
                    MapPoint p=Center(road,t);
                    Vector2 forward=Heading(road,t);
                    if(i>0)
                    {
                        traveled+=(float)Distance(p,Stations[i-1].Point);
                        CurveAngle+=Vector2.Angle(Stations[i-1].Direction,forward);
                    }
                    Stations[i]=new Station(p,forward,0,traveled);
                    minX=Math.Min(minX,p.X);minZ=Math.Min(minZ,p.Z);
                    maxX=Math.Max(maxX,p.X);maxZ=Math.Max(maxZ,p.Z);
                }
                for(int i=0;i<Stations.Length;i++)
                {
                    Station a=Stations[i];
                    Stations[i]=new Station(a.Point,a.Direction,
                        Mathf.Lerp(road.y0,road.y1,traveled>0?a.Distance/traveled:0),a.Distance);
                }
                Area=new TerrainMap.SampleArea((int)Math.Floor((minX-MaximumFootprint)/TerrainMap.Spacing),
                    (int)Math.Floor((minZ-MaximumFootprint)/TerrainMap.Spacing),
                    (int)Math.Ceiling((maxX+MaximumFootprint)/TerrainMap.Spacing),
                    (int)Math.Ceiling((maxZ+MaximumFootprint)/TerrainMap.Spacing));
            }

            public Station At(float meters)
            {
                int a=0,b=Stations.Length-1;
                while(b-a>1)
                {
                    int mid=(a+b)/2;
                    if(Stations[mid].Distance<=meters)a=mid;else b=mid;
                }
                Station first=Stations[a],last=Stations[b];
                float t=Mathf.InverseLerp(first.Distance,last.Distance,meters);
                return new Station(Mix(first.Point,last.Point,t),Vector2.Lerp(first.Direction,last.Direction,t).normalized,
                    Mathf.Lerp(first.Height,last.Height,t),meters);
            }

            public Station Nearest(MapPoint point)
            {
                float along=0;
                double nearest=double.PositiveInfinity;
                for(int i=0;i<Stations.Length-1;i++)
                {
                    double distance=Project(new Span(this,i),point,out float t);
                    if(distance>=nearest)continue;
                    nearest=distance;
                    along=Mathf.Lerp(Stations[i].Distance,Stations[i+1].Distance,t);
                }
                return At(along);
            }

            public float SideAt(MapPoint point)
            {
                Station nearest=Nearest(point);
                return (float)((point.Z-nearest.Point.Z)*nearest.Direction.x-
                    (point.X-nearest.Point.X)*nearest.Direction.y);
            }
        }

        public readonly struct Blueprint
        {
            public readonly Path Path;
            public readonly string Error,Warning;
            public Blueprint(Path path,string error=null,string warning=null){Path=path;Error=error;Warning=warning;}
            public bool CanBuild=>Path!=null&&Error==null;
        }

        readonly struct Span
        {
            public readonly Path Path;
            public readonly int Index;
            public Span(Path path,int index){Path=path;Index=index;}
        }

        readonly struct Connection
        {
            public readonly Path Path;
            public readonly MapPoint Point;
            public readonly float Height;
            public readonly Vector2 Outward;
            public int Id=>Path?.Road.id??0;
            public Connection(Path path,MapPoint point,float height,Vector2 outward=default)
            {Path=path;Point=point;Height=height;Outward=outward;}
        }

        readonly Dictionary<int,Path> roads=new();
        readonly Dictionary<long,List<Span>> buckets=new();
        int nextId=1;
        public IReadOnlyDictionary<int,Path> Roads=>roads;
        public event Action<Path,bool> Changed;
        public event Action Reset;

        static double Distance(MapPoint a,MapPoint b)=>Math.Sqrt(Squared(a,b));
        static double Squared(MapPoint a,MapPoint b)=>(a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z);
        static MapPoint Mix(MapPoint a,MapPoint b,double t)=>new(a.X+(b.X-a.X)*t,a.Z+(b.Z-a.Z)*t);
        static bool ValidPoint(MapPoint p)=>double.IsFinite(p.X)&&double.IsFinite(p.Z)&&
            p.X>=0&&p.Z>=0&&p.X<=TerrainMap.Extent&&p.Z<=TerrainMap.Extent;
        static int Bucket(double p)=>(int)Math.Floor(p/BucketSize);
        static long Key(int x,int z)=>((long)x<<32)|(uint)z;

        static Vector2 Heading(RoadRecord road,double t)
        {
            double x=road.x1-road.x0,z=road.z1-road.z0;
            if(road.curved)
            {
                x=(1-t)*(road.bendX-road.x0)+t*(road.x1-road.bendX);
                z=(1-t)*(road.bendZ-road.z0)+t*(road.z1-road.bendZ);
            }
            return new Vector2((float)x,(float)z).normalized;
        }

        internal static MapPoint Center(RoadRecord road,double t)
        {
            double s=1-t;
            MapPoint p=road.curved?new MapPoint(s*s*road.x0+2*s*t*road.bendX+t*t*road.x1,
                s*s*road.z0+2*s*t*road.bendZ+t*t*road.z1):Mix(road.BaseStart,road.BaseEnd,t);
            if(road.lateralOffset==0)return p;
            Vector2 forward=Heading(road,t);
            return new MapPoint(p.X-forward.y*road.lateralOffset,p.Z+forward.x*road.lateralOffset);
        }

        static bool ValidShape(RoadRecord road)
        {
            if(!float.IsFinite(road.lateralOffset)||Math.Abs(road.lateralOffset)>TerrainMap.Extent||
                !ValidPoint(road.BaseStart)||!ValidPoint(road.BaseEnd)||!ValidPoint(road.Start)||!ValidPoint(road.End)||
                Distance(road.Start,road.End)<MinimumLength||Distance(road.Start,road.End)>MaximumLength)return false;
            return !road.curved||(ValidPoint(road.Bend)&&Distance(road.BaseStart,road.Bend)>6&&
                Distance(road.BaseEnd,road.Bend)>6&&
                Distance(road.BaseStart,road.Bend)+Distance(road.Bend,road.BaseEnd)<MaximumLength*1.6);
        }

        internal static bool ValidRecord(RoadRecord road)=>road.id>0&&road.id<int.MaxValue&&ValidShape(road)&&
            float.IsFinite(road.y0)&&float.IsFinite(road.y1)&&road.y0>=TerrainMap.MinHeight&&road.y1>=TerrainMap.MinHeight&&
            road.y0<=TerrainMap.MaxHeight+1&&road.y1<=TerrainMap.MaxHeight+1;

        public MapPoint Snap(MapPoint point)=>Snap(point,out _);
        public MapPoint Snap(MapPoint point,out bool attached)
        {
            var join=FindConnection(point);
            attached=join.Id!=0;
            return attached?join.Point:point;
        }

        Connection FindConnection(MapPoint point)
        {
            Connection endpoint=default,centerline=default;
            double nearestEndpoint=EndpointSnapDistance*EndpointSnapDistance;
            double nearest=SnapDistance*SnapDistance;
            if(!buckets.TryGetValue(Key(Bucket(point.X),Bucket(point.Z)),out var spans))return default;
            foreach(Span span in spans)
            {
                var a=span.Path.Stations[span.Index];
                var b=span.Path.Stations[span.Index+1];
                if(span.Index==0)CheckEndpoint(a,-a.Direction,span.Path);
                if(span.Index==span.Path.Stations.Length-2)CheckEndpoint(b,b.Direction,span.Path);
                double distance=Project(span,point,out float t);
                if(distance>=nearest)continue;
                nearest=distance;
                centerline=new Connection(span.Path,Mix(a.Point,b.Point,t),Mathf.Lerp(a.Height,b.Height,t));
            }
            return endpoint.Id!=0?endpoint:centerline;

            void CheckEndpoint(Station end,Vector2 outward,Path path)
            {
                double distance=Squared(end.Point,point);
                if(distance>=nearestEndpoint)return;
                nearestEndpoint=distance;
                endpoint=new Connection(path,end.Point,end.Height,outward);
            }
        }

        public Blueprint Plan(TerrainMap map,RoadRequest request,Func<MapPoint,bool> wet)
        {
            if(request.parallelTo!=0)
            {
                if(!roads.TryGetValue(request.parallelTo,out Path source)||
                    !float.IsFinite(request.offset)||Mathf.Abs(request.offset)<MinimumSpacing||
                    Mathf.Abs(request.offset)>MaximumSpacing)
                    return new Blueprint(null,"Select an Interstate and choose valid spacing.");
                RoadRecord parallel=source.Road;
                parallel.id=0;
                parallel.startRoadId=parallel.endRoadId=0;
                parallel.lateralOffset+=request.offset;
                if(!ValidShape(parallel))return new Blueprint(null,"The offset road would extend outside the map.");
                parallel.y0=map.GroundHeight(parallel.Start)+.45f;
                parallel.y1=map.GroundHeight(parallel.End)+.45f;
                return Check(map,new Path(parallel),wet,default,default);
            }
            var start=new MapPoint(request.x0,request.z0);
            var end=new MapPoint(request.x1,request.z1);
            if(!ValidPoint(start)||!ValidPoint(end))return new Blueprint(null,"Keep the road inside the map.");
            var aSnap=FindConnection(start);
            if(request.fromRoadEnd!=0&&roads.TryGetValue(request.fromRoadEnd,out var previous))
            {
                var last=previous.Stations[^1];
                if(Squared(start,last.Point)<1)aSnap=new Connection(previous,last.Point,last.Height,last.Direction);
            }
            var bSnap=FindConnection(end);
            bool joinsStart=aSnap.Id!=0,joinsEnd=bSnap.Id!=0;
            if(joinsStart)start=aSnap.Point;
            if(joinsEnd)end=bSnap.Point;
            var control=new MapPoint(request.bendX,request.bendZ);
            if(request.curved&&ValidPoint(control))
            {
                var join=joinsStart&&!joinsEnd?aSnap:joinsEnd&&!joinsStart?bSnap:default;
                Vector2 handle=new((float)(control.X-join.Point.X),(float)(control.Z-join.Point.Z));
                if(Vector2.Dot(handle.normalized,join.Outward)>.985f)
                    control=Along(join.Point,join.Outward,handle.magnitude);
            }
            var road=new RoadRecord{startRoadId=aSnap.Id,endRoadId=bSnap.Id,x0=start.X,z0=start.Z,x1=end.X,z1=end.Z,
                bendX=request.curved?control.X:0,bendZ=request.curved?control.Z:0,
                curved=request.curved,y0=joinsStart?aSnap.Height:map.GroundHeight(start)+.45f,
                y1=joinsEnd?bSnap.Height:map.GroundHeight(end)+.45f};
            if(!ValidShape(road))return new Blueprint(null,"Choose a longer segment or adjust its endpoints.");
            return Check(map,new Path(road),wet,aSnap,bSnap);
        }

        Blueprint Check(TerrainMap map,Path path,Func<MapPoint,bool> wet,Connection start,Connection end)
        {
            RoadRecord road=path.Road;
            string warning=path.GradePercent>RecommendedGrade?"Above the recommended Interstate grade.":
                path.CurveAngle>RecommendedCurveAngle?"Above the recommended Interstate turn angle.":null;
            for(int i=0;i<path.Stations.Length;i++)
            {
                Station station=path.Stations[i];
                if(station.Direction.sqrMagnitude<.9f)return new Blueprint(path,"The curve doubles back on itself.");
                if(warning==null&&Mathf.Abs(station.Height-map.GroundHeight(station.Point))>30)
                    warning="Deep cut or high embankment.";
                if(i>0)
                {
                    Station previous=path.Stations[i-1];
                    double flow=(station.Point.X-previous.Point.X)*previous.Direction.x+
                        (station.Point.Z-previous.Point.Z)*previous.Direction.y;
                    if(road.lateralOffset!=0&&flow<=0)
                        return new Blueprint(path,"This inside offset folds over. Reduce spacing or use the outside.");
                    float bend=Vector2.Angle(previous.Direction,station.Direction)*Mathf.Deg2Rad;
                    if(warning==null&&bend>0&&(station.Distance-previous.Distance)/bend<250)
                        warning="Tight curve for an Interstate.";
                }
                MapPoint left=station.Offset(-PavementHalf),right=station.Offset(PavementHalf);
                if(!ValidPoint(left)||!ValidPoint(right))return new Blueprint(path,"Keep the pavement inside the map.");
                if(wet!=null&&(wet(station.Point)||wet(left)||wet(right)))
                    return new Blueprint(path,"Water crossing needs a bridge.");
                if(OverlapsPavement(station,start,end,path.Length-station.Distance))
                    return new Blueprint(path,"Crossings need a junction. Snap the start or end to the existing road.");
            }
            return new Blueprint(path,null,warning);
        }

        static MapPoint Along(MapPoint point,Vector2 heading,double distance)=>
            new(point.X+heading.x*distance,point.Z+heading.y*distance);

        public static float Footprint(TerrainMap map,Station station,int side)
        {
            float ditch=station.Height-.85f;
            float change=map.GroundHeight(station.Offset(side*DitchOffset))-ditch;
            return DitchOffset+SlopeWidth(change);
        }

        static float SlopeWidth(float change)=>Mathf.Clamp(change>0?change*.65f:-change*3,9,84);

        internal static float GradedHeight(float elevation,float offset,float ground)
        {
            if(offset<=PavementHalf)return Profile(elevation,offset)-.32f;
            float ditch=elevation-.85f;
            if(offset<=DitchOffset)return Mathf.Lerp(Profile(elevation,PavementHalf)-.32f,ditch,
                (offset-PavementHalf)/(DitchOffset-PavementHalf));
            return Mathf.Lerp(ditch,ground,Mathf.SmoothStep(0,1,(offset-DitchOffset)/SlopeWidth(ground-ditch)));
        }

        bool OverlapsPavement(Station station,Connection start,Connection end,float fromEnd)
        {
            MapPoint p=station.Point;
            if(!buckets.TryGetValue(Key(Bucket(p.X),Bucket(p.Z)),out var spans))return false;
            foreach(Span span in spans)
            {
                int id=span.Path.Road.id;
                double separation=Project(span,p,out float t);
                if(separation>=(PavementHalf*2-.5)*(PavementHalf*2-.5))continue;
                var road=span.Path.Road;
                MapPoint projected=Mix(span.Path.Stations[span.Index].Point,span.Path.Stations[span.Index+1].Point,t);
                if(Approaches(start,station.Distance)||Approaches(end,fromEnd))continue;
                return true;

                bool Approaches(Connection join,float travel)
                {
                    if(join.Id==0||travel>JunctionApproach||
                        Squared(projected,join.Point)>JunctionApproach*JunctionApproach)return false;
                    if(travel>8&&separation<.25&&Squared(projected,join.Point)>64)return false;
                    return id==join.Id||
                        (road.startRoadId==join.Id&&Squared(road.Start,join.Point)<1)||
                        (road.endRoadId==join.Id&&Squared(road.End,join.Point)<1)||
                        Squared(road.Start,join.Point)<1||Squared(road.End,join.Point)<1;
                }
            }
            return false;
        }

        public Path Pick(MapPoint p,float radius,out float side)
        {
            side=0;
            Path best=null;
            double nearest=radius*radius;
            if(!buckets.TryGetValue(Key(Bucket(p.X),Bucket(p.Z)),out var spans))return null;
            foreach(Span span in spans)
            {
                double distance=Project(span,p,out float t);
                if(distance>=nearest)continue;
                nearest=distance;best=span.Path;
                Station a=best.Stations[span.Index],b=best.Stations[span.Index+1];
                MapPoint center=Mix(a.Point,b.Point,t);
                side=(float)((p.Z-center.Z)*a.Direction.x-(p.X-center.X)*a.Direction.y);
            }
            return best;
        }

        static double Project(Span span,MapPoint p,out float t)
        {
            MapPoint a=span.Path.Stations[span.Index].Point,b=span.Path.Stations[span.Index+1].Point;
            double dx=b.X-a.X,dz=b.Z-a.Z,length=dx*dx+dz*dz;
            t=length>.00001?(float)Math.Clamp(((p.X-a.X)*dx+(p.Z-a.Z)*dz)/length,0,1):0;
            return Squared(p,Mix(a,b,t));
        }

        internal float Grade(double x,double z,float ground)
        {
            if(!buckets.TryGetValue(Key(Bucket(x),Bucket(z)),out var spans))return ground;
            var p=new MapPoint(x,z);
            double best=MaximumFootprint*MaximumFootprint;
            float elevation=0;
            bool found=false;
            foreach(Span span in spans)
            {
                double d=Project(span,p,out float t);
                if(d>=best)continue;
                best=d;found=true;
                elevation=Mathf.Lerp(span.Path.Stations[span.Index].Height,span.Path.Stations[span.Index+1].Height,t);
            }
            if(!found)return ground;
            return GradedHeight(elevation,(float)Math.Sqrt(best),ground);
        }

        public static float Profile(float elevation,float offset)
        {
            float d=Mathf.Abs(offset);
            return d<MedianHalf
                ? elevation-.65f*(1-Mathf.SmoothStep(0,1,d/MedianHalf))
                : elevation-(d-MedianHalf)*.02f;
        }

        public bool Overlaps(int x,int z,int size)
        {
            foreach(Path path in roads.Values)if(path.Area.Overlaps(x,z,size))return true;
            return false;
        }

        internal bool Build(TerrainMap map,RoadRequest request,Func<MapPoint,bool> wet,out string error,out int id)
        {
            id=0;
            Blueprint blueprint=Plan(map,request,wet);
            error=blueprint.Error;
            if(!blueprint.CanBuild)return false;
            if(nextId==int.MaxValue){error="Road ID limit reached.";return false;}
            RoadRecord road=blueprint.Path.Road;
            road.id=nextId;
            if(!Add(road))return false;
            id=road.id;
            return true;
        }

        internal bool Add(RoadRecord road,bool notify=true)
        {
            if(!ValidRecord(road)||roads.ContainsKey(road.id))return false;
            var path=new Path(road);
            roads.Add(road.id,path);
            nextId=Math.Max(nextId,road.id+1);
            Index(path,true);
            if(notify)Changed?.Invoke(path,true);
            return true;
        }

        internal bool Remove(int id)
        {
            if(!roads.Remove(id,out Path path))return false;
            Index(path,false);
            Changed?.Invoke(path,false);
            return true;
        }

        void Index(Path path,bool add)
        {
            for(int i=0;i<path.Stations.Length-1;i++)
            {
                MapPoint a=path.Stations[i].Point,b=path.Stations[i+1].Point;
                for(int z=Bucket(Math.Min(a.Z,b.Z)-MaximumFootprint);z<=Bucket(Math.Max(a.Z,b.Z)+MaximumFootprint);z++)
                for(int x=Bucket(Math.Min(a.X,b.X)-MaximumFootprint);x<=Bucket(Math.Max(a.X,b.X)+MaximumFootprint);x++)
                {
                    long key=Key(x,z);
                    if(add)
                    {
                        if(!buckets.TryGetValue(key,out var list))buckets[key]=list=new();
                        list.Add(new Span(path,i));
                    }
                    else if(buckets.TryGetValue(key,out var list))
                    {
                        list.RemoveAll(span=>span.Path==path);
                        if(list.Count==0)buckets.Remove(key);
                    }
                }
            }
        }

        internal RoadRecord[] Export()
        {
            var result=new RoadRecord[roads.Count];
            int i=0;
            foreach(Path path in roads.Values)result[i++]=path.Road;
            return result;
        }

        internal void Replace(RoadRecord[] replacement)
        {
            roads.Clear();buckets.Clear();nextId=1;
            if(replacement!=null)foreach(RoadRecord road in replacement)Add(road,false);
            Reset?.Invoke();
        }
    }
}
