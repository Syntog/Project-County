using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    [Serializable]
    public struct RoadRecord
    {
        public int id;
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
        public int parallelTo;
        public float offset;
        public static RoadRequest Between(MapPoint a,MapPoint b,MapPoint? bend)
        {
            MapPoint control=bend??default;
            return new RoadRequest{x0=a.X,z0=a.Z,x1=b.X,z1=b.Z,curved=bend.HasValue,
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
        const float SnapDistance=25,MinimumLength=45,MaximumLength=6500;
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
                    if(i>0)traveled+=(float)Distance(p,Stations[i-1].Point);
                    Stations[i]=new Station(p,forward,0,traveled);
                    minX=Math.Min(minX,p.X);minZ=Math.Min(minZ,p.Z);
                    maxX=Math.Max(maxX,p.X);maxZ=Math.Max(maxZ,p.Z);
                }
                for(int i=0;i<Stations.Length;i++)
                {
                    Station a=Stations[i];
                    Stations[i]=new Station(a.Point,a.Direction,Mathf.Lerp(road.y0,road.y1,a.Distance/traveled),a.Distance);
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

        public MapPoint Snap(MapPoint point)=>Endpoint(point,out var snapped)?snapped.Point:point;

        bool Endpoint(MapPoint point,out (MapPoint Point,float Height,Vector2 Outward,int Id) result)
        {
            result=default;
            double nearest=SnapDistance*SnapDistance;
            if(!buckets.TryGetValue(Key(Bucket(point.X),Bucket(point.Z)),out var spans))return false;
            foreach(Span span in spans)
            {
                RoadRecord road=span.Path.Road;
                var first=span.Path.Stations[0];
                var last=span.Path.Stations[^1];
                double atStart=Squared(first.Point,point),atEnd=Squared(last.Point,point);
                if(atStart<nearest){nearest=atStart;result=(first.Point,first.Height,-first.Direction,road.id);}
                if(atEnd<nearest){nearest=atEnd;result=(last.Point,last.Height,last.Direction,road.id);}
            }
            return result.Id!=0;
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
                parallel.lateralOffset+=request.offset;
                if(!ValidShape(parallel))return new Blueprint(null,"The offset road would extend outside the map.");
                parallel.y0=map.GroundHeight(parallel.Start)+.45f;
                parallel.y1=map.GroundHeight(parallel.End)+.45f;
                return Check(map,new Path(parallel),wet,0,0);
            }
            var start=new MapPoint(request.x0,request.z0);
            var end=new MapPoint(request.x1,request.z1);
            if(!ValidPoint(start)||!ValidPoint(end))return new Blueprint(null,"Keep the road inside the map.");
            bool joinsStart=Endpoint(start,out var aSnap),joinsEnd=Endpoint(end,out var bSnap);
            if(joinsStart)start=aSnap.Point;
            if(joinsEnd)end=bSnap.Point;
            var control=new MapPoint(request.bendX,request.bendZ);
            if(request.curved&&(joinsStart^joinsEnd)&&ValidPoint(control))
            {
                var join=joinsStart?aSnap:bSnap;
                double tangentLength=Distance(join.Point,control);
                control=Along(join.Point,join.Outward,tangentLength);
            }
            else if(request.curved&&joinsStart&&joinsEnd)
            {
                Vector2 a=aSnap.Outward,b=bSnap.Outward;
                double determinant=a.x*b.y-a.y*b.x;
                if(Math.Abs(determinant)>.0001)
                {
                    double dx=end.X-start.X,dz=end.Z-start.Z;
                    double t=(dx*b.y-dz*b.x)/determinant;
                    double u=(dx*a.y-dz*a.x)/determinant;
                    if(t>0&&u>0)control=Along(start,a,t);
                }
            }
            if(!request.curved&&(joinsStart^joinsEnd))
            {
                var join=joinsStart?aSnap:bSnap;
                MapPoint free=joinsStart?end:start;
                double along=(free.X-join.Point.X)*join.Outward.x+(free.Z-join.Point.Z)*join.Outward.y;
                if(along>0&&Math.Abs(along-Distance(join.Point,free))<Distance(join.Point,free)*.035)
                {
                    if(joinsStart)end=Along(start,join.Outward,along);
                    else start=Along(end,join.Outward,along);
                }
            }
            var road=new RoadRecord{x0=start.X,z0=start.Z,x1=end.X,z1=end.Z,
                bendX=request.curved?control.X:0,bendZ=request.curved?control.Z:0,
                curved=request.curved,y0=joinsStart?aSnap.Height:map.GroundHeight(start)+.45f,
                y1=joinsEnd?bSnap.Height:map.GroundHeight(end)+.45f};
            if(!ValidShape(road))return new Blueprint(null,"Choose a longer segment or adjust its endpoints.");
            var path=new Path(road);
            if(joinsStart&&Vector2.Dot(aSnap.Outward,path.Stations[0].Direction)<.9999f||
                joinsEnd&&Vector2.Dot(bSnap.Outward,-path.Stations[^1].Direction)<.9999f)
                return new Blueprint(path,"Line up with the road end or use a gentle curve.");
            return Check(map,path,wet,joinsStart?aSnap.Id:0,joinsEnd?bSnap.Id:0);
        }

        Blueprint Check(TerrainMap map,Path path,Func<MapPoint,bool> wet,int startId,int endId)
        {
            RoadRecord road=path.Road;
            float grade=Mathf.Abs(road.y1-road.y0)/path.Length;
            if(grade>.08f)return new Blueprint(path,"Grade exceeds 8%. Try a longer alignment.");
            string warning=grade>.04f?"Steep grade for an Interstate.":null;
            for(int i=0;i<path.Stations.Length;i++)
            {
                Station station=path.Stations[i];
                if(station.Direction.sqrMagnitude<.9f)return new Blueprint(path,"The curve doubles back on itself.");
                if(Mathf.Abs(station.Height-map.GroundHeight(station.Point))>30)
                    return new Blueprint(path,"This cut or embankment is over 30 m. Try a different route.");
                if(i>0)
                {
                    Station previous=path.Stations[i-1];
                    double flow=(station.Point.X-previous.Point.X)*previous.Direction.x+
                        (station.Point.Z-previous.Point.Z)*previous.Direction.y;
                    if(flow<=0)return new Blueprint(path,"Increase the curve radius or reduce parallel spacing.");
                    float bend=Vector2.Angle(previous.Direction,station.Direction)*Mathf.Deg2Rad;
                    if(bend>.40f)return new Blueprint(path,"The curve turns too sharply for this road.");
                    if(bend>0&&(station.Distance-previous.Distance)/bend<250)warning="Tight curve for an Interstate.";
                }
                MapPoint left=station.Offset(-PavementHalf),right=station.Offset(PavementHalf);
                if(!ValidPoint(left)||!ValidPoint(right))return new Blueprint(path,"Keep the pavement inside the map.");
                if(wet!=null&&(wet(station.Point)||wet(left)||wet(right)))
                    return new Blueprint(path,"Water crossing needs a bridge.");
                if(OverlapsPavement(station.Point,startId,endId,station.Distance,path.Length-station.Distance))
                    return new Blueprint(path,"Roads can connect at their ends. Crossings need an interchange.");
                if(Footprint(map,station)>DitchOffset+72)warning="Large cut or embankment.";
            }
            return new Blueprint(path,null,warning);
        }

        static MapPoint Along(MapPoint point,Vector2 heading,double distance)=>
            new(point.X+heading.x*distance,point.Z+heading.y*distance);

        public static float Footprint(TerrainMap map,Station station)
        {
            float h=station.Height-.85f;
            float drop=Mathf.Max(Mathf.Abs(h-map.GroundHeight(station.Offset(DitchOffset))),
                Mathf.Abs(h-map.GroundHeight(station.Offset(-DitchOffset))));
            return DitchOffset+Mathf.Clamp(drop*3,9,84);
        }

        bool OverlapsPavement(MapPoint p,int startId,int endId,float fromStart,float fromEnd)
        {
            if(!buckets.TryGetValue(Key(Bucket(p.X),Bucket(p.Z)),out var spans))return false;
            foreach(Span span in spans)
            {
                int id=span.Path.Road.id;
                if((id==startId&&fromStart<PavementHalf*2)||(id==endId&&fromEnd<PavementHalf*2))continue;
                if(Project(span,p,out _) < (PavementHalf*2-.5)*(PavementHalf*2-.5))return true;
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
            float offset=(float)Math.Sqrt(best);
            if(offset<=PavementHalf)return Profile(elevation,offset)-.32f;
            float ditch=elevation-.85f;
            if(offset<=DitchOffset)return Mathf.Lerp(Profile(elevation,PavementHalf)-.32f,ditch,
                (offset-PavementHalf)/(DitchOffset-PavementHalf));
            return Mathf.Lerp(ditch,ground,Mathf.SmoothStep(0,1,
                (offset-DitchOffset)/Mathf.Clamp(Mathf.Abs(ditch-ground)*3,9,84)));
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

        internal bool Build(TerrainMap map,RoadRequest request,Func<MapPoint,bool> wet,out string error)
        {
            Blueprint blueprint=Plan(map,request,wet);
            error=blueprint.Error;
            if(!blueprint.CanBuild)return false;
            if(nextId==int.MaxValue){error="Road ID limit reached.";return false;}
            RoadRecord road=blueprint.Path.Road;
            road.id=nextId;
            return Add(road);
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
