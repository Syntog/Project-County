using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // Preserve the first seven serialized IDs for existing roads and saves.
    public enum RoadType { Interstate, RegionalHighway, Arterial, Collector, RuralGravel, LocalStreet, NarrowLane,
        PavedCounty, DividedHighway }

    public sealed class RoadProfile
    {
        const float Foot=.3048f;
        // Ultimate half section: three lanes, half a median, shoulder, walk
        // and drainage. Only two lanes of pavement go down on opening day.
        public const float ArterialSetback=(3*11+6+3+5+3)*Foot;
        public readonly string Name;
        public readonly int LanesPerSide,RecommendedGrade,RecommendedTurn;
        public readonly float Lane,Shoulder,InsideShoulder,MedianHalf,TurnHalf,Sidewalk,CurveRadius;
        public readonly bool Gravel,Ditches;
        public float TravelEdge=>MedianHalf+TurnHalf+InsideShoulder+LanesPerSide*Lane;
        public float HalfWidth=>TravelEdge+Shoulder+Sidewalk;
        // Keep the heightfield triangles below the deck and curbs, even when
        // a road edge lies between the vertices of a sloping terrain cell.
        public float FoundationHalf=>HalfWidth+(float)TerrainMap.Spacing*1.45f;
        public float GradingEdge=>FoundationHalf+(Ditches?5:1.5f);
        public float GradeDepth=>Ditches?.85f:.36f;

        RoadProfile(string name,int lanes,float lane,int grade,int turn,float radius,float shoulder=0,
            float inside=0,float median=0,float turnLane=0,float sidewalk=0,bool gravel=false,bool ditches=false)
        {
            Name=name;LanesPerSide=lanes;Lane=lane*Foot;Shoulder=shoulder*Foot;InsideShoulder=inside*Foot;
            MedianHalf=median*.5f;TurnHalf=turnLane*Foot*.5f;Sidewalk=sidewalk*Foot;
            RecommendedGrade=grade;RecommendedTurn=turn;CurveRadius=radius;Gravel=gravel;Ditches=ditches;
        }

        static readonly RoadProfile[] profiles={
            new("Interstate",2,12,4,30,250,shoulder:10,inside:4,median:12,ditches:true),
            new("Regional Highway",1,12,6,45,130,shoulder:4,ditches:true),
            new("City Arterial",2,11,6,60,65,turnLane:12,sidewalk:5),
            new("Collector",1,10,8,75,35,sidewalk:5),
            new("Rural Gravel",1,10,10,85,27,shoulder:2,gravel:true,ditches:true),
            new("Local Street",1,9,10,90,22,sidewalk:5),
            new("Narrow Lane",1,6,12,90,12),
            new("Paved County Road",1,10,8,65,40,shoulder:3,ditches:true),
            new("Divided Highway",2,11,6,45,140,shoulder:4,inside:2,median:12*Foot,ditches:true)
        };
        public static int Count=>profiles.Length;
        public static bool Valid(RoadType type)=>(uint)type<profiles.Length;
        public static RoadProfile For(RoadType type)=>profiles[(int)type];
        public float Elevation(float center,float offset)
        {
            float d=Mathf.Abs(offset);
            if(MedianHalf>0&&d<MedianHalf)return center-.65f*(1-Mathf.SmoothStep(0,1,d/MedianHalf));
            float crown=Gravel?.035f:.02f;
            return center-(d-MedianHalf)*crown;
        }
    }

    [Serializable]
    public struct RoadRecord
    {
        public int id,startRoadId,endRoadId;
        public bool stagedArterial;
        public RoadType type;
        public double x0,z0,x1,z1,bendX,bendZ,controlX,controlZ,viaX,viaZ;
        public float y0,y1;
        public float lateralOffset;
        public bool curved,cubic,loop;
        public bool generated;
        public bool farmConnector;
        public bool turnaround;
        public RoadStructure structure;
        public float lift,spanStart,spanEnd;
        public float[] groundProfile; public bool labGraded;
        public MapPoint Start=>RoadNetwork.Center(this,0);
        public MapPoint End=>RoadNetwork.Center(this,1);
        internal MapPoint BaseStart=>new(x0,z0);
        internal MapPoint BaseEnd=>new(x1,z1);
        public MapPoint Bend=>new(bendX,bendZ);
        internal MapPoint Control=>new(controlX,controlZ);
        internal MapPoint Via=>new(viaX,viaZ);
    }

    [Serializable]
    public struct RoadRequest
    {
        public RoadType type;
        public double x0,z0,x1,z1,bendX,bendZ;
        public bool curved;
        public int parallelTo,fromRoadEnd;
        // A surveyed street may start at an existing endpoint as a T-junction.
        // Preserve its surveyed bearing instead of bending it into a continuation.
        internal bool surveyed,stagedArterial;
        internal bool turnaround;
        public RoadStructure structure;
        public float lift;
        public float offset;
        public static RoadRequest Between(MapPoint a,MapPoint b,MapPoint? bend,int fromRoadEnd=0,RoadType type=RoadType.Interstate)
        {
            MapPoint control=bend??default;
            return new RoadRequest{type=type,x0=a.X,z0=a.Z,x1=b.X,z1=b.Z,curved=bend.HasValue,fromRoadEnd=fromRoadEnd,
                bendX=control.X,bendZ=control.Z};
        }
    }

    public sealed partial class RoadNetwork
    {
        internal const float MaximumFootprint=125;
        public const float MaximumSpacing=220;
        // Radius to the outside of the sidewalk at a local cul-de-sac.
        public const float TurnaroundRadius=14;
        const float SnapDistance=25,MaximumLength=6500;
        const float EndpointSnapDistance=12;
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
            public RoadProfile Profile=>RoadProfile.For(Road.type);
            // A two-lane first stage leaves the future sidewalks outside the
            // developable parcel, even across a save or a late multiplayer join.
            internal float LandHalfWidth=>Road.stagedArterial?RoadProfile.ArterialSetback:Profile.HalfWidth;
            internal bool CollectorRoute;
            public readonly Station[] Stations;
            public readonly TerrainMap.SampleArea Area;
            internal readonly List<Junction> Junctions=new();
            internal Clipper2Lib.Paths64 ParcelCorridor;
            Clipper2Lib.Paths64 measuredCorridor;
            FarmBounds corridorBounds;
            internal FarmBounds LabCorridorBounds
            {
                get
                {
                    var shape=FarmPlotGeometry.Road(this);
                    if(shape!=measuredCorridor)
                    {
                        measuredCorridor=shape;
                        corridorBounds=FarmPlotGeometry.Bounds(shape);
                    }
                    return corridorBounds;
                }
            }
            public float Length=>Stations[^1].Distance;
            public float GradePercent {get;private set;}
            public bool Structured=>Road.structure!=RoadStructure.Surface;
            public float SpanStart=>Road.spanStart*Length;
            public float SpanEnd=>Road.spanEnd*Length;
            public bool OnSpan(float travel)=>Structured&&travel>=SpanStart-.01f&&travel<=SpanEnd+.01f;
            internal bool Interior(float travel)=>Structured&&travel>1.5f&&travel<Length-1.5f;
            public float CurveAngle {get;}

            internal Path(RoadRecord road)
            {
                Road=road;
                double length=Distance(road.BaseStart,road.BaseEnd);
                if(road.curved)
                {
                    length=Distance(road.BaseStart,road.Bend)+Distance(road.Bend,road.cubic?road.Control:road.BaseEnd);
                    if(road.cubic)length+=Distance(road.Control,road.BaseEnd);
                    if(road.loop)length+=Distance(road.Bend,road.Via)+Distance(road.Via,road.Control);
                    length+=Math.Abs(road.lateralOffset)*Math.PI;
                }
                bool fillet=road.generated&&road.cubic;
                double step=fillet?10:road.generated&&road.structure==RoadStructure.Bridge?14:
                    road.generated||road.farmConnector?96:Math.Clamp(Profile.HalfWidth,2.5f,9);
                int segments=Math.Clamp((int)Math.Ceiling(length/step),2,4000);
                // Preserve old quadratic stations, including restored junctions.
                // A short new hairpin needs several samples even on a small arc.
                if(fillet)segments=Math.Max(segments,(int)Math.Ceiling(
                    Vector2.Angle(Heading(road,0),Heading(road,1))/4.5));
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
                        BaseElevation(a.Distance),a.Distance);
                    if(i>0&&(Structured||road.labGraded))
                    {
                        var prev=Stations[i-1];
                        GradePercent=Math.Max(GradePercent,100*Math.Abs(Stations[i].Height-prev.Height)/Math.Max(.01f,a.Distance-prev.Distance));
                    }
                }
                if(!Structured&&!road.labGraded)GradePercent=Mathf.Abs(road.y1-road.y0)*100/GradeLength;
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

            // Keep one full station level before the curb turns.
            float GradeLength=>Road.turnaround?Mathf.Max(1,Length-TurnaroundRadius-5):Length;

            internal float BaseElevation(float travel)
            {
                float ratio=Length>0?Mathf.Clamp01(travel/GradeLength):0;
                if(Structured)return Mathf.Lerp(Road.y0,Road.y1,ratio)+
                    (Road.structure==RoadStructure.Bridge?1:-1)*Rise(Length,travel,Road.lift,Road.generated);
                if(Road.groundProfile is not {Length:>=2})return Mathf.Lerp(Road.y0,Road.y1,ratio);
                float position=ratio*(Road.groundProfile.Length-1);
                int index=Math.Min((int)position,Road.groundProfile.Length-2);
                return Mathf.Lerp(Road.groundProfile[index],Road.groundProfile[index+1],position-index);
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

        Dictionary<int,Path> roads=new();
        Dictionary<long,List<Span>> buckets=new();
        Dictionary<long,List<Path>> pathBuckets=new();
        int nextId=1;
        internal int NextId=>nextId;
        int networkRevision=-1;
        internal bool RegionalAccess {get;set;}
        internal double ExtentMetres {get;set;}=TerrainMap.Extent;
        sealed class NetworkGroup
        {
            internal int Id,Count;
            internal bool PublicRoad,Town;
        }
        readonly Dictionary<int,NetworkGroup> networkGroups=new();
        NetworkGroup mainNetwork;
        internal int Revision {get;private set;}
        // Public roads, removals and links between networks change the region.
        // Adding a private branch only affects the roads along its route.
        internal int TopologyRevision {get;private set;}
        public IReadOnlyDictionary<int,Path> Roads=>roads;
        public event Action<Path,bool> Changed;
        internal event Action<Path,FarmParcelChange[]> Built;
        internal int BuildingRoadId {get;private set;}
        public event Action Reset;

        static double Distance(MapPoint a,MapPoint b)=>Math.Sqrt(Squared(a,b));
        static double Squared(MapPoint a,MapPoint b)=>(a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z);
        static MapPoint Mix(MapPoint a,MapPoint b,double t)=>new(a.X+(b.X-a.X)*t,a.Z+(b.Z-a.Z)*t);
        static bool ValidPoint(MapPoint p,double extent)=>double.IsFinite(p.X)&&double.IsFinite(p.Z)&&
            p.X>=0&&p.Z>=0&&p.X<=extent&&p.Z<=extent;
        static int Bucket(double p)=>(int)Math.Floor(p/BucketSize);
        static long Key(int x,int z)=>((long)x<<32)|(uint)z;

        static Vector2 Heading(RoadRecord road,double t)
        {
            double x=road.x1-road.x0,z=road.z1-road.z0;
            if(road.cubic)
            {
                Cubic(road,ref t,out var a,out var b,out var c,out var d);
                double s=1-t;
                x=s*s*(b.X-a.X)+2*s*t*(c.X-b.X)+t*t*(d.X-c.X);
                z=s*s*(b.Z-a.Z)+2*s*t*(c.Z-b.Z)+t*t*(d.Z-c.Z);
            }
            else if(road.curved)
            {
                x=(1-t)*(road.bendX-road.x0)+t*(road.x1-road.bendX);
                z=(1-t)*(road.bendZ-road.z0)+t*(road.z1-road.bendZ);
            }
            return new Vector2((float)x,(float)z).normalized;
        }

        internal static MapPoint Center(RoadRecord road,double t)
        {
            MapPoint p;
            if(road.cubic)
            {
                double u=t;
                Cubic(road,ref u,out var a,out var b,out var c,out var d);
                p=Mix(Mix(Mix(a,b,u),Mix(b,c,u),u),Mix(Mix(b,c,u),Mix(c,d,u),u),u);
            }
            else
                p=road.curved?Mix(Mix(road.BaseStart,road.Bend,t),Mix(road.Bend,road.BaseEnd,t),t):
                    Mix(road.BaseStart,road.BaseEnd,t);
            if(road.lateralOffset==0)return p;
            Vector2 forward=Heading(road,t);
            return new MapPoint(p.X-forward.y*road.lateralOffset,p.Z+forward.x*road.lateralOffset);
        }

        static void Cubic(RoadRecord road,ref double t,out MapPoint a,out MapPoint b,out MapPoint c,out MapPoint d)
        {
            a=road.BaseStart;b=road.Bend;c=road.Control;d=road.BaseEnd;
            if(!road.loop)return;
            var tangent=new Vector2((float)(d.X-a.X),(float)(d.Z-a.Z));
            double handle=tangent.magnitude*.24;
            tangent.Normalize();
            if(t<=.5)
            {
                d=road.Via;c=Along(d,-tangent,handle);t*=2;
            }
            else
            {
                a=road.Via;b=Along(a,tangent,handle);t=t*2-1;
            }
        }

        static bool ValidShape(RoadRecord road,double extent)
        {
            if(!ValidStructure(road)||!RoadProfile.Valid(road.type)||!float.IsFinite(road.lateralOffset)||Math.Abs(road.lateralOffset)>extent||
                !ValidPoint(road.BaseStart,extent)||!ValidPoint(road.BaseEnd,extent)||!ValidPoint(road.Start,extent)||!ValidPoint(road.End,extent)||
                Distance(road.Start,road.End)<(road.type==RoadType.Interstate?45:Math.Max(12,RoadProfile.For(road.type).HalfWidth*2.55))||
                Distance(road.Start,road.End)>(road.generated||road.farmConnector?14000:MaximumLength))return false;
            if(road.stagedArterial&&(road.type!=RoadType.Collector||road.curved||road.structure!=RoadStructure.Surface))return false;
            if(road.farmConnector&&(road.type!=RoadType.RuralGravel||road.lateralOffset!=0||
                road.curved&&(!road.generated||!road.cubic)))return false;
            if(road.turnaround&&(road.type!=RoadType.LocalStreet||road.endRoadId!=0||road.structure!=RoadStructure.Surface||
                road.generated||road.lateralOffset!=0||Distance(road.Start,road.End)<3*TurnaroundRadius||
                road.End.X<TurnaroundRadius||road.End.Z<TurnaroundRadius||
                road.End.X>extent-TurnaroundRadius||road.End.Z>extent-TurnaroundRadius))return false;
            if(road.groundProfile is {Length:>0}&&(!(road.generated||road.farmConnector||road.labGraded)||road.groundProfile.Length is <2 or >256||
                Array.Exists(road.groundProfile,h=>!float.IsFinite(h)||h<TerrainMap.MinHeight||h>TerrainMap.MaxHeight+1)))return false;
            if(road.cubic)
                return road.curved&&ValidPoint(road.Bend,extent)&&ValidPoint(road.Control,extent)&&(!road.loop||ValidPoint(road.Via,extent))&&
                    Distance(road.BaseStart,road.Bend)>1&&Distance(road.BaseEnd,road.Control)>1&&
                    Distance(road.BaseStart,road.Bend)+Distance(road.Bend,road.Control)+Distance(road.Control,road.BaseEnd)
                        <MaximumLength*2.6;
            return !road.curved||(ValidPoint(road.Bend,extent)&&Distance(road.BaseStart,road.Bend)>6&&
                Distance(road.BaseEnd,road.Bend)>6&&
                Distance(road.BaseStart,road.Bend)+Distance(road.Bend,road.BaseEnd)<MaximumLength*1.6);
        }

        internal static bool ValidRecord(RoadRecord road,double extent=TerrainMap.Extent)=>road.id>0&&road.id<int.MaxValue&&ValidShape(road,extent)&&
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
            if(FindJunction(point,10) is Junction existing)
            {
                Path path=existing.Primary;
                return new Connection(path,existing.Point,existing.Height);
            }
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
                float reach=Mathf.Min(SnapDistance,span.Path.Profile.HalfWidth+8);
                if(span.Path.Structured||distance>=nearest||distance>reach*reach)continue;
                nearest=distance;
                centerline=new Connection(span.Path,Mix(a.Point,b.Point,t),Mathf.Lerp(a.Height,b.Height,t));
            }
            return endpoint.Id!=0?endpoint:centerline;

            void CheckEndpoint(Station end,Vector2 outward,Path path)
            {
                double distance=Squared(end.Point,point);
                float reach=Mathf.Min(EndpointSnapDistance,path.Profile.HalfWidth+5);
                if(distance>=nearestEndpoint||distance>reach*reach)return;
                nearestEndpoint=distance;
                endpoint=new Connection(path,end.Point,end.Height,outward);
            }
        }

        public Blueprint Plan(TerrainMap map,RoadRequest request,Func<MapPoint,bool> wet)
        {
            if(!RoadProfile.Valid(request.type))return new Blueprint(null,"Choose a road type.");
            if(request.turnaround&&(request.type!=RoadType.LocalStreet||request.parallelTo!=0||
                request.structure!=RoadStructure.Surface))return new Blueprint(null,"A turnaround needs a local surface street.");
            var profile=RoadProfile.For(request.type);
            if(request.parallelTo!=0)
            {
                if(!roads.TryGetValue(request.parallelTo,out Path source)||
                    !float.IsFinite(request.offset)||Mathf.Abs(request.offset)<ParallelMinimum(source.Profile,profile)||
                    Mathf.Abs(request.offset)>MaximumSpacing)
                    return new Blueprint(null,"Select a road and choose valid spacing.");
                RoadRecord parallel=source.Road;
                parallel.type=request.type;
                parallel.id=0;
                parallel.startRoadId=parallel.endRoadId=0;
                parallel.generated=false;parallel.farmConnector=false;parallel.groundProfile=null;
                parallel.turnaround=false;parallel.stagedArterial=false;
                parallel.lateralOffset+=request.offset;
                if(!ValidShape(parallel,ExtentMetres))return new Blueprint(null,"The offset road would extend outside the map.");
                parallel.y0=map.GroundHeight(parallel.Start)+.45f;
                parallel.y1=map.GroundHeight(parallel.End)+.45f;
                return Design(map,parallel,request,wet);
            }
            var start=new MapPoint(request.x0,request.z0);
            var end=new MapPoint(request.x1,request.z1);
            if(!ValidPoint(start,ExtentMetres)||!ValidPoint(end,ExtentMetres))return new Blueprint(null,"Keep the road inside the map.");
            var aSnap=FindConnection(start);
            if(request.fromRoadEnd!=0&&roads.TryGetValue(request.fromRoadEnd,out var previous))
            {
                var last=previous.Stations[^1];
                if(Squared(start,last.Point)<1&&FindJunction(start,1)==null)
                    aSnap=new Connection(previous,last.Point,last.Height,last.Direction);
            }
            var bSnap=FindConnection(end);
            bool joinsStart=aSnap.Id!=0,joinsEnd=bSnap.Id!=0;
            if(request.turnaround&&joinsEnd)return new Blueprint(null,"A turnaround needs an open end.");
            if(joinsStart)start=aSnap.Point;
            if(joinsEnd)end=bSnap.Point;
            var control=new MapPoint(request.bendX,request.bendZ);
            if(request.curved&&ValidPoint(control,ExtentMetres))
            {
                var join=joinsStart&&!joinsEnd?aSnap:joinsEnd&&!joinsStart?bSnap:default;
                Vector2 handle=new((float)(control.X-join.Point.X),(float)(control.Z-join.Point.Z));
                if(Vector2.Dot(handle.normalized,join.Outward)>.985f)
                    control=Along(join.Point,join.Outward,handle.magnitude);
            }
            var road=new RoadRecord{type=request.type,startRoadId=aSnap.Id,endRoadId=bSnap.Id,x0=start.X,z0=start.Z,x1=end.X,z1=end.Z,
                turnaround=request.turnaround,stagedArterial=request.stagedArterial,
                bendX=request.curved?control.X:0,bendZ=request.curved?control.Z:0,
                curved=request.curved,y0=joinsStart?aSnap.Height:map.GroundHeight(start)+.45f,
                y1=joinsEnd?bSnap.Height:map.GroundHeight(end)+.45f};
            if(!request.surveyed)SmoothJoin(ref road,aSnap,bSnap,control);
            if(!ValidShape(road,ExtentMetres))return new Blueprint(null,"Choose a longer segment or adjust its endpoints.");
            return Design(map,road,request,wet);
        }

        Blueprint Check(TerrainMap map,Path path,Func<MapPoint,bool> wet,bool preview=true)
        {
            RoadRecord road=path.Road;
            var profile=path.Profile;
            string warning=path.GradePercent>profile.RecommendedGrade?"Above the recommended grade for this road.":
                path.CurveAngle>profile.RecommendedTurn?"Above the recommended turn angle for this road.":null;
            var contacts=FindContacts(path);
            if(preview)AttachPreview(path,contacts);
            if(road.turnaround&&!FitsTurnaround(map,path,wet))
                return new Blueprint(path,"The turnaround needs clear, dry, nearly level ground.");
            for(int i=0;i<path.Stations.Length;i++)
            {
                Station station=path.Stations[i];
                if(station.Direction.sqrMagnitude<.9f)return new Blueprint(path,"The curve doubles back on itself.");
                if(warning==null&&!path.OnSpan(station.Distance)&&Mathf.Abs(station.Height-map.GroundHeight(station.Point))>30)
                    warning="Deep cut or high embankment.";
                if(i>0)
                {
                    Station previous=path.Stations[i-1];
                    double flow=(station.Point.X-previous.Point.X)*previous.Direction.x+
                        (station.Point.Z-previous.Point.Z)*previous.Direction.y;
                    if(road.lateralOffset!=0&&flow<=0)
                        return new Blueprint(path,"This inside offset folds over. Reduce spacing or use the outside.");
                    float bend=Vector2.Angle(previous.Direction,station.Direction)*Mathf.Deg2Rad;
                    if(warning==null&&bend>0&&(station.Distance-previous.Distance)/bend<profile.CurveRadius)
                        warning="Tight curve for this road type.";
                }
                MapPoint left=station.Offset(-profile.HalfWidth),right=station.Offset(profile.HalfWidth);
                if(!ValidPoint(left,ExtentMetres)||!ValidPoint(right,ExtentMetres))return new Blueprint(path,"Keep the pavement inside the map.");
                if(CrossesWater(map,path,station,station.Point,wet)||CrossesWater(map,path,station,left,wet)||
                    CrossesWater(map,path,station,right,wet))
                    return new Blueprint(path,road.structure==RoadStructure.Bridge?
                        "Raise the bridge or move both ends farther inland.":"Water crossing needs a bridge.");
                if(OverlapsPavement(path,station,contacts)||turnarounds!=0&&i>0&&HitsTurnaround(new Span(path,i-1)))
                    return new Blueprint(path,"This alignment overlaps existing pavement. Move it or make a clearer junction.");
            }
            return new Blueprint(path,null,warning);

        }

        public static float ParallelMinimum(RoadProfile source,RoadProfile target)=>
            Mathf.Ceil(source.HalfWidth+target.HalfWidth+6);

        static MapPoint Along(MapPoint point,Vector2 heading,double distance)=>
            new(point.X+heading.x*distance,point.Z+heading.y*distance);

        public static float Footprint(TerrainMap map,Station station,int side,RoadProfile profile)
        {
            float ditch=station.Height-profile.GradeDepth;
            float change=map.GroundHeight(station.Offset(side*profile.GradingEdge))-ditch;
            return profile.GradingEdge+SlopeWidth(change);
        }

        static float SlopeWidth(float change)=>Mathf.Clamp(change>0?change*.65f:-change*3,9,84);

        internal static float GradedHeight(float elevation,float offset,float ground,RoadProfile profile)
        {
            if(offset<=profile.FoundationHalf)return profile.Elevation(elevation,Mathf.Min(offset,profile.HalfWidth))-.32f;
            float ditch=elevation-profile.GradeDepth;
            if(offset<=profile.GradingEdge)return Mathf.Lerp(profile.Elevation(elevation,profile.HalfWidth)-.32f,ditch,
                (offset-profile.FoundationHalf)/(profile.GradingEdge-profile.FoundationHalf));
            return Mathf.Lerp(ditch,ground,Mathf.SmoothStep(0,1,(offset-profile.GradingEdge)/SlopeWidth(ground-ditch)));
        }

        public Path Pick(MapPoint p,float radius,out float side)
        {
            side=0;
            Path best=null;
            double nearest=radius*radius;
            if(!buckets.TryGetValue(Key(Bucket(p.X),Bucket(p.Z)),out var spans))return null;
            foreach(Span span in spans)
            {
                double distance=SurfaceDistance(span,p,out float t,out _);
                if(distance>=nearest)continue;
                nearest=distance;best=span.Path;
                Station a=best.Stations[span.Index],b=best.Stations[span.Index+1];
                MapPoint center=Mix(a.Point,b.Point,t);
                side=(float)((p.Z-center.Z)*a.Direction.x-(p.X-center.X)*a.Direction.y);
            }
            return best;
        }

        internal bool HasStreetRoom(Path proposal,float spacing)
        {
            for(float distance=18;distance<proposal.Length-10;distance+=12)
            {
                var section=proposal.At(distance);
                if(!buckets.TryGetValue(Key(Bucket(section.Point.X),Bucket(section.Point.Z)),out var spans))continue;
                foreach(var span in spans)
                {
                    if(Project(span,section.Point,out float t)>=spacing*spacing)continue;
                    var a=span.Path.Stations[span.Index];
                    var b=span.Path.Stations[span.Index+1];
                    float along=Mathf.Lerp(a.Distance,b.Distance,t);
                    if(along<=9||along>=span.Path.Length-9)continue;
                    if(t<=0||t>=1)
                    {
                        var point=t<=0?a:b;
                        double forward=(section.Point.X-point.Point.X)*point.Direction.x+
                            (section.Point.Z-point.Point.Z)*point.Direction.y;
                        if(Math.Abs(forward)>1)continue;
                    }
                    if(Mathf.Abs(Vector2.Dot(section.Direction,Vector2.Lerp(a.Direction,b.Direction,t)))>.82f)return false;
                }
            }
            return true;
        }

        static double Project(Span span,MapPoint p,out float t)=>Project(span,p,out t,out _);

        static double Project(Span span,MapPoint p,out float t,out float extended)
        {
            MapPoint a=span.Path.Stations[span.Index].Point,b=span.Path.Stations[span.Index+1].Point;
            double dx=b.X-a.X,dz=b.Z-a.Z,length=dx*dx+dz*dz;
            extended=length>.00001?(float)(((p.X-a.X)*dx+(p.Z-a.Z)*dz)/length):0;
            t=Mathf.Clamp01(extended);
            return Squared(p,Mix(a,b,t));
        }

        internal float Grade(double x,double z,float ground)
        {
            if(!buckets.TryGetValue(Key(Bucket(x),Bucket(z)),out var spans))return ground;
            var p=new MapPoint(x,z);
            double best=MaximumFootprint*MaximumFootprint;
            double bestEdge=double.PositiveInfinity;
            float elevation=0;
            RoadProfile profile=null;
            bool underDeck=false,approach=false;
            float roadCeiling=float.PositiveInfinity;
            foreach(Span span in spans)
            {
                double d=SurfaceDistance(span,p,out float t,out float extended);
                if(span.Path.Structured)
                {
                    if(OffGround(span,t))continue;
                    // Never extend an approach into the protected section just
                    // because a different segment's projection clamps to its end.
                    var a=span.Path.Stations[span.Index];var b=span.Path.Stations[span.Index+1];
                    var closest=t<.5f?a:b;
                    double along=(x-closest.Point.X)*closest.Direction.x+(z-closest.Point.Z)*closest.Direction.y;
                    if(span.Path.OnSpan(closest.Distance+(float)along))continue;
                }
                var candidate=span.Path.Profile;
                // A terrain triangle can span several stations of a climb.
                // Extend each segment's grade across the triangle. Clamping
                // to a distant downhill endpoint dug a trench under bends.
                if(span.Path.Road.generated&&!span.Path.Structured&&d<candidate.FoundationHalf*candidate.FoundationHalf)
                {
                    var a=span.Path.Stations[span.Index];var b=span.Path.Stations[span.Index+1];
                    float y=Mathf.LerpUnclamped(a.Height,b.Height,extended);
                    roadCeiling=Math.Min(roadCeiling,y-.32f);
                }
                bool deck=d<=candidate.HalfWidth*candidate.HalfWidth;
                double distanceToEdge=Math.Sqrt(d)-candidate.HalfWidth;
                if(d>=MaximumFootprint*MaximumFootprint||(underDeck&&!deck)||
                    (underDeck&&deck&&d>=best)||(!underDeck&&!deck&&distanceToEdge>=bestEdge))continue;
                underDeck=deck;
                bestEdge=distanceToEdge;
                best=d;profile=span.Path.Profile;
                approach=span.Path.Road.structure==RoadStructure.Tunnel;
                elevation=Mathf.Lerp(span.Path.Stations[span.Index].Height,span.Path.Stations[span.Index+1].Height,t);
            }
            // A terrain triangle can span the full width of a street. Leave
            // room for its outer vertices below the portal approach as well.
            float offset=(float)Math.Sqrt(best);
            if(approach)offset=Math.Max(0,offset-(float)TerrainMap.Spacing*.58f);
            float graded=profile==null?ground:GradedHeight(elevation,offset,ground,profile);
            return Math.Min(roadCeiling,underDeck?graded:GradeJunction(p,graded));
        }

        internal bool ClearsTrees(MapPoint point)
        {
            if(!buckets.TryGetValue(Key(Bucket(point.X),Bucket(point.Z)),out var spans))return false;
            foreach(var span in spans)
            {
                float edge=span.Path.Profile.HalfWidth+(span.Path.Profile.Ditches?5:1.5f);
                if(SurfaceDistance(span,point,out float t,out _)<edge*edge&&!(span.Path.Road.structure==RoadStructure.Tunnel&&OffGround(span,t)))return true;
            }
            return false;
        }

        internal bool CoversPavement(MapPoint point)
        {
            if(!buckets.TryGetValue(Key(Bucket(point.X),Bucket(point.Z)),out var spans))return false;
            foreach(var span in spans)
            {
                float width=span.Path.Profile.HalfWidth;
                if(SurfaceDistance(span,point,out float t,out _)<width*width&&!OffGround(span,t))return true;
            }
            return false;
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
            if(map.Towns.BlocksRoad(blueprint.Path)){error="This road would cross an occupied property.";return false;}
            if(map.Farms.BlocksRoad(blueprint.Path)){error="This road would cross a farmhouse.";return false;}
            if(nextId==int.MaxValue){error="Road ID limit reached.";return false;}
            RoadRecord road=blueprint.Path.Road;
            road.id=nextId;
            var cuts=map.Farms.PlanCuts(blueprint.Path);
            if(cuts.Length>0&&!map.Farms.PreservesAccess(blueprint.Path,cuts))
            {error="Add a lane to the remaining farm fields first.";return false;}
            BuildingRoadId=road.id;
            try
            {
                if(!Add(road))return false;
                map.Farms.ApplyCuts(cuts);
                Built?.Invoke(roads[road.id],cuts);
            }
            finally {BuildingRoadId=0;}
            id=road.id;
            return true;
        }

        internal IEnumerable<Path> PathsNear(MapPoint point,double radius)
        {
            var found=new HashSet<Path>();
            for(int z=Bucket(point.Z-radius);z<=Bucket(point.Z+radius);z++)
            for(int x=Bucket(point.X-radius);x<=Bucket(point.X+radius);x++)
                if(pathBuckets.TryGetValue(Key(x,z),out var paths))
                    foreach(var path in paths)if(found.Add(path))yield return path;
        }

        internal bool Add(RoadRecord road,bool notify=true)
        {
            if(!ValidRecord(road,ExtentMetres)||roads.ContainsKey(road.id))return false;
            var path=new Path(road);
            return Register(path,notify);
        }

        // A switchback may meet the destination network well before the
        // planned landing. End at that actual surface junction instead of
        // doubling back over the same pavement. Keep the surveyed grade.
        internal void ClipToNetwork(ref RoadRecord road,Dictionary<int,int> groups,int destination)
        {
            if(road.curved||road.structure!=RoadStructure.Surface)return;
            var path=new Path(road);
            float end=path.Length;
            foreach(var hit in FindContacts(path))
            {
                int id=hit.Other.Road.id;
                if(hit.Other.Structured||hit.Travel<18||hit.Travel>=end||
                    !groups.TryGetValue(id,out int group)||group!=destination)continue;
                end=hit.Travel;
                road.endRoadId=id;
                road.x1=hit.Point.X;road.z1=hit.Point.Z;
            }
            if(end==path.Length)return;
            int n=Math.Max(2,(int)Math.Ceiling(end/96));
            var heights=road.groundProfile=new float[n+1];
            for(int i=0;i<=n;i++)heights[i]=path.BaseElevation(end*i/n);
            road.y1=heights[n];
        }

        // RegionalRouting checks the terrain and pavement edges off-thread.
        // Test each surveyed segment against earlier alignments before indexing.
        internal bool AddSurveyRoad(RoadRecord road)
        {
            if(!ValidRecord(road,ExtentMetres)||roads.ContainsKey(road.id))return false;
            var path=new Path(road);
            var contacts=FindContacts(path);
            foreach(var station in path.Stations)
                if(OverlapsPavement(path,station,contacts))return false;
            return Register(path,false);
        }

        bool Register(Path path,bool notify,bool staged=false)
        {
            var road=path.Road;
            roads.Add(road.id,path);
            nextId=Math.Max(nextId,road.id+1);
            Index(path,true);
            RegisterJunctions(path,true,notify);
            Revision++;
            if(!staged)TopologyRevision++;
            if(notify)Changed?.Invoke(path,true);
            return true;
        }

        internal bool Remove(int id)
        {
            if(!roads.Remove(id,out Path path))return false;
            Index(path,false);
            RegisterJunctions(path,false,true);
            Revision++;
            TopologyRevision++;
            Changed?.Invoke(path,false);
            return true;
        }

        void Index(Path path,bool add)
        {
            if(path.Road.turnaround)turnarounds+=add?1:-1;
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
                        if(!pathBuckets.TryGetValue(key,out var paths))pathBuckets[key]=paths=new();
                        if(paths.Count==0||paths[^1]!=path)paths.Add(path);
                    }
                    else if(buckets.TryGetValue(key,out var list))
                    {
                        if(list.RemoveAll(span=>span.Path==path)==0)continue;
                        var paths=pathBuckets[key];
                        paths.Remove(path);
                        if(paths.Count==0)pathBuckets.Remove(key);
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
            Array.Sort(result,(a,b)=>a.id.CompareTo(b.id));
            return result;
        }

        internal void Replace(RoadRecord[] replacement,int firstUnusedId=1)
        {
            roads.Clear();buckets.Clear();pathBuckets.Clear();junctionBuckets.Clear();nextId=firstUnusedId;
            turnarounds=0;
            if(replacement!=null)
            {
                var ordered=(RoadRecord[])replacement.Clone();
                Array.Sort(ordered,(a,b)=>a.id.CompareTo(b.id));
                foreach(RoadRecord road in ordered)Add(road,false);
            }
            Revision++;
            TopologyRevision++;
            Reset?.Invoke();
        }

        internal void Accept(RoadNetwork ready)
        {
            roads=ready.roads;
            buckets=ready.buckets;
            pathBuckets=ready.pathBuckets;
            junctionBuckets=ready.junctionBuckets;
            turnarounds=ready.turnarounds;
            nextId=Math.Max(nextId,ready.nextId);
            Revision++;
            TopologyRevision++;
            Reset?.Invoke();
        }

        // Label all components once, using real junctions rather than stored
        // parent IDs. Removing a middle leg can isolate several shared branches.
        void IndexNetworks()
        {
            if(networkRevision==Revision)return;
            networkGroups.Clear();
            mainNetwork=null;
            var pending=new Queue<Path>();
            foreach(var root in roads.Values)
            {
                if(networkGroups.ContainsKey(root.Road.id))continue;
                var group=new NetworkGroup{Id=root.Road.id};
                networkGroups.Add(root.Road.id,group);
                pending.Enqueue(root);
                while(pending.TryDequeue(out var path))
                {
                    var road=path.Road;
                    group.Count++;
                    group.Id=Math.Min(group.Id,road.id);
                    if(!road.farmConnector)
                    {
                        group.PublicRoad=true;
                        if(road.generated&&road.type is RoadType.LocalStreet or RoadType.Arterial or RoadType.Collector)
                            group.Town=true;
                    }
                    foreach(var junction in path.Junctions)
                        foreach(var neighbor in junction.Roads.Keys)
                            if(networkGroups.TryAdd(neighbor.Road.id,group))pending.Enqueue(neighbor);
                }
            }
            // Classic maps use the largest generated network. Preserve the
            // original generated-road iteration order when sizes tie.
            if(!RegionalAccess)
                foreach(var path in roads.Values)
                {
                    if(!path.Road.generated||path.Road.farmConnector)continue;
                    var group=networkGroups[path.Road.id];
                    if(mainNetwork==null||group.Count>mainNetwork.Count)mainNetwork=group;
                }
            networkRevision=Revision;
        }

        internal int ComponentId(Path path)
        {
            IndexNetworks();
            return networkGroups.TryGetValue(path.Road.id,out var group)?group.Id:0;
        }

        internal bool SameNetwork(Path a,Path b)
        {
            int id=ComponentId(a);
            return id!=0&&id==ComponentId(b);
        }

        internal bool HasNetworkAccess(Path path)
        {
            IndexNetworks();
            if(!networkGroups.TryGetValue(path.Road.id,out var group))return false;
            if(RegionalAccess)return group.Town;
            return mainNetwork!=null?group==mainNetwork:group.PublicRoad&&path.Junctions.Count>0;
        }

        internal bool AddGenerated(TerrainMap map,RoadRecord road,Func<MapPoint,bool> wet)
        {
            if(!ValidRecord(road,ExtentMetres))return false;
            var path=new Path(road);
            return Check(map,path,wet).CanBuild&&!map.Towns.BlocksRoad(path)&&!map.Farms.BlocksRoad(path)&&
                map.Farms.PlanCuts(path).Length==0&&Add(road,false);
        }

        internal static HashSet<int> ConnectedTo(Path root)
        {
            var reached=new HashSet<int>{root.Road.id};
            var pending=new Queue<Path>();
            pending.Enqueue(root);
            while(pending.Count>0)
                foreach(var junction in pending.Dequeue().Junctions)
                    foreach(var road in junction.Roads.Keys)
                        if(reached.Add(road.Road.id))pending.Enqueue(road);
            return reached;
        }
    }
}
