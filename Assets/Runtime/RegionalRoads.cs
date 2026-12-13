using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Area=ProjectCounty.Foundation.JurisdictionMap.Area;

namespace ProjectCounty.Foundation
{
    // Build on a worker against the immutable seed. Multiple workers may survey
    // routes, but only the coordinator chooses links, assigns IDs and makes joins.
    public sealed class RegionalRoads
    {
        readonly TerrainMap draft;
        readonly RegionalRouting survey;
        readonly RoadNetwork roads=new(){RegionalAccess=true};
        readonly CancellationToken token;
        readonly Action<float,string> progress;
        readonly List<Center> centers=new();
        readonly List<Link> candidates=new();
        readonly List<RoadNetwork.Path> rural=new();
        readonly GeneratedWorld world;
        readonly int workers=Math.Clamp(Environment.ProcessorCount/3,1,5);
        int linked;

        sealed class Center
        {
            internal int Index,Rank,Main,Across,Links;
            internal Area City;
            internal MapPoint Point=>City.Label;
            internal double X,Z,Reach;
            internal MapPoint Offset(double along,double side=0)=>
                new(Point.X+along*X-side*Z,Point.Z+along*Z+side*X);
            internal (MapPoint point,int id) Gate(MapPoint toward)
            {
                double dx=toward.X-Point.X,dz=toward.Z-Point.Z;
                double east=dx*X+dz*Z,north=dz*X-dx*Z;
                if(Math.Abs(east)>=Math.Abs(north))return (Offset(Math.Sign(east)*Reach),Main);
                if(Across!=0)return (Offset(0,Math.Sign(north)*Reach*.82),Across);
                return (Point,Main);
            }
        }

        sealed class Link
        {
            internal Center A,B;
            internal double Cost,Length;
            internal bool Tried;
            internal int From,To;
            internal List<RoadRecord> Route;
        }

        sealed class Components
        {
            readonly int[] owner;
            internal Components(int count){owner=new int[count];for(int i=0;i<count;i++)owner[i]=i;}
            internal Components(Components source)=>owner=(int[])source.owner.Clone();
            int Root(int i)
            {
                while(i!=owner[i]){owner[i]=owner[owner[i]];i=owner[i];}
                return i;
            }
            internal bool Join(Link e)
            {
                int a=Root(e.A.Index),b=Root(e.B.Index);
                if(a==b)return false;
                owner[b]=a;
                return true;
            }
        }

        RegionalRoads(GeneratedWorld world,CancellationToken token,Action<float,string> progress)
        {
            this.world=world;this.token=token;this.progress=progress;
            draft=new TerrainMap(world:world,manualRoadsOnly:true);
            survey=new RegionalRouting(draft,token);
        }

        public static RoadNetwork Build(GeneratedWorld world,CancellationToken token=default,Action<float,string> progress=null)
        {
            if(world==null)throw new ArgumentNullException(nameof(world));
            token.ThrowIfCancellationRequested();
            if(!world.Recipe.regionalRoads)return new RoadNetwork();
            return new RegionalRoads(world,token,progress).Build();
        }

        RoadNetwork Build()
        {
            Report(0,"Laying out Main Streets");
            foreach(var area in world.Counties.Areas)
                if(area.IsCity)MainStreet(area);
            if(centers.Count==0)throw new InvalidOperationException("No dry streets were found.");
            Report(.08f,"Comparing valleys, passes and river crossings");
            TradeRoutes();
            var components=new Components(centers.Count);
            for(int pass=0;pass<6;pass++)
            {
                // The first pass chooses a low-cost forest. If water or a steep
                // grade rules out a link, retry with a different pair of towns.
                var proposed=new Components(components);
                var batch=new List<Link>();
                foreach(var e in candidates)
                {
                    if(e.Tried||!proposed.Join(e))continue;
                    batch.Add(e);
                }
                if(batch.Count==0)break;
                SurveyBatch(batch,components,pass==0?.08f:.57f+(pass-1)*.05f,
                    pass==0?.49f:.05f);
            }
            // A few later links give freight a second approach to busy centers.
            var relief=new List<Link>();
            var used=new HashSet<int>();
            foreach(var e in candidates)
            {
                if(e.Tried||e.A.Rank+e.B.Rank<5||e.Length>125000||
                    e.A.Links>=4||e.B.Links>=4||used.Contains(e.A.Index)||used.Contains(e.B.Index))continue;
                relief.Add(e);used.Add(e.A.Index);used.Add(e.B.Index);
                if(relief.Count>=Math.Max(2,centers.Count/16))break;
            }
            if(relief.Count!=0)SurveyBatch(relief,components,.82f,.07f);
            Report(.89f,"Joining local streets to regional approaches");
            foreach(var center in centers)TownStreets(center);
            Report(.94f,"Extending gravel roads into farming districts");
            FieldRoads();
            Report(1,$"{centers.Count:N0} Main Streets and {linked:N0} regional links surveyed");
            return roads;
        }

        void Report(float fraction,string text)
        {
            token.ThrowIfCancellationRequested();
            progress?.Invoke(fraction,text);
        }

        void MainStreet(Area area)
        {
            token.ThrowIfCancellationRequested();
            int rank=area.SettlementType switch
            {
                "Regional city"=>4,"Small city"=>3,"Town"=>2,"Village"=>1,_=>0
            };
            var c=new Center{City=area,Rank=rank,Index=centers.Count};
            if(area.IsCountySeat)c.Rank=Math.Max(2,rank);
            double angle=(((int)(area.PhaseAngle*1000)%11)-5)*.096;
            if(world.Recipe.type=="PL"&&c.Index%3!=0)angle=0;
            // A survey guaranteed dry east-west frontage, even if the preferred
            // grid follows a ridge or rotated town plat and will not fit.
            for(int attempt=0;attempt<5;attempt++)
            {
                double a=attempt switch{0=>angle,1=>-angle,2=>Math.PI*.5,_=>0};
                c.X=Math.Cos(a);c.Z=Math.Sin(a);
                c.Reach=attempt switch {3=>115,4=>72,_=>90+c.Rank*15};
                var type=c.Rank>=3?RoadType.Arterial:c.Rank>=2?RoadType.Collector:RoadType.LocalStreet;
                if(!Surface(c.Offset(-c.Reach),c.Offset(c.Reach),type,0,0,out c.Main))continue;
                if(c.Rank>0)
                    Surface(c.Offset(0,-c.Reach*.82),c.Offset(0,c.Reach*.82),
                        c.Rank>=3?RoadType.Collector:RoadType.LocalStreet,0,0,out c.Across);
                centers.Add(c);
                return;
            }
            throw new InvalidOperationException("No usable road alignment at "+area.Name+".");
        }

        void TradeRoutes()
        {
            // Compare only plausible neighbors. Penalize broad water and rough
            // watersheds before paying for a high resolution road alignment.
            const int n=WorldAtlas.Size;
            var atlas=world.Atlas;
            foreach(var a in centers)
            {
                token.ThrowIfCancellationRequested();
                for(int j=a.Index+1;j<centers.Count;j++)
                {
                    var b=centers[j];
                    double dx=b.Point.X-a.Point.X,dz=b.Point.Z-a.Point.Z;
                    double length=Math.Sqrt(dx*dx+dz*dz);
                    if(length>295000)continue;
                    int steps=Math.Max(3,(int)(length/3500)),wet=0;
                    double ascent=0,previous=0;
                    for(int k=0;k<=steps;k++)
                    {
                        double t=k/(double)steps;
                        int i=(int)((a.Point.X+t*dx)/GeneratedWorld.Cell)+n*(int)((a.Point.Z+t*dz)/GeneratedWorld.Cell);
                        if(atlas.Water[i]!=0)wet++;
                        if(k>0)ascent+=Math.Abs(atlas.Surface[i]-previous);
                        previous=atlas.Surface[i];
                    }
                    if(wet>steps*.63&&length>22000)continue;
                    double cost=(length+ascent*11+wet*9500)/(1+.042*(a.Rank+b.Rank));
                    candidates.Add(new Link{A=a,B=b,Length=length,Cost=cost});
                }
            }
            candidates.Sort((a,b)=>a.Cost!=b.Cost?a.Cost.CompareTo(b.Cost):
                a.A.Index!=b.A.Index?a.A.Index.CompareTo(b.A.Index):a.B.Index.CompareTo(b.B.Index));
        }

        void SurveyBatch(List<Link> batch,Components components,float start,float span)
        {
            int count=0;
            var gate=new object();
            var options=new ParallelOptions{MaxDegreeOfParallelism=workers,CancellationToken=token};
            Parallel.For(0,Math.Min(workers,batch.Count),options,worker=>
            {
                var router=new RegionalRouting(new TerrainMap(world:world,manualRoadsOnly:true),token);
                for(int i=worker;i<batch.Count;i+=workers)
                {
                    token.ThrowIfCancellationRequested();
                    var link=batch[i];
                    var a=link.A.Gate(link.B.Point);var b=link.B.Gate(link.A.Point);
                    link.From=a.id;link.To=b.id;
                    var type=link.Length>48000||link.A.Rank+link.B.Rank>=5?RoadType.RegionalHighway:RoadType.PavedCounty;
                    link.Route=router.Route(a.point,b.point,type);
                    lock(gate)
                    {
                        count++;
                        Report(start+span*.9f*count/batch.Count,$"Surveying connections    {count:N0} / {batch.Count:N0}");
                    }
                }
            });
            foreach(var link in batch)
            {
                token.ThrowIfCancellationRequested();
                link.Tried=true;
                if(link.Route is not {Count:>0})continue;
                if(Install(link))
                {
                    components.Join(link);
                    link.A.Links++;link.B.Links++;linked++;
                }
                link.Route=null;
            }
        }

        bool Surface(MapPoint a,MapPoint b,RoadType type,int start,int end,out int id)
        {
            id=0;
            if(!survey.TrySurface(a,b,type,out var road))return false;
            road.id=roads.NextId;
            road.startRoadId=start;road.endRoadId=end;
            if(!roads.AddSurveyRoad(road))return false;
            id=road.id;
            return true;
        }

        // No partial routes. Each leg must connect via the actual junction graph
        // including the last approach, with no accidental transfer on a span.
        bool Install(Link link)
        {
            int initial=roads.NextId,previous=link.From;
            for(int i=0;i<link.Route.Count;i++)
            {
                var road=link.Route[i];
                road.id=roads.NextId;
                road.startRoadId=previous;
                road.endRoadId=i+1==link.Route.Count?link.To:0;
                if(!roads.AddSurveyRoad(road))return RollBack();
                var path=roads.Roads[road.id];
                if(!path.Junctions.Exists(j=>j.Roads.ContainsKey(roads.Roads[previous]))||
                    road.endRoadId!=0&&!path.Junctions.Exists(j=>j.Roads.ContainsKey(roads.Roads[link.To])))
                    return RollBack();
                previous=road.id;
            }
            for(int i=initial;i<roads.NextId;i++)
            {
                var path=roads.Roads[i];
                if(!path.Structured&&path.Length>=2600)rural.Add(path);
            }
            return true;

            bool RollBack()
            {
                for(int i=roads.NextId-1;i>=initial;i--)roads.Remove(i);
                return false;
            }
        }

        void TownStreets(Center c)
        {
            token.ThrowIfCancellationRequested();
            if(c.Across==0)return;
            // Short streets meet the local plat. The approach can remain diagonal.
            int side=c.Index%2==0?1:-1;
            double half=c.Reach*.63;
            for(int i=0;i<(c.Rank>=3?2:1);i++,side=-side)
            {
                double r=side*half;
                if(!Surface(c.Offset(-half,r),c.Offset(half,r),RoadType.LocalStreet,0,0,out int cross))continue;
                Surface(c.Offset(half,0),c.Offset(half,r),RoadType.LocalStreet,c.Main,cross,out _);
                if(c.Rank>=2)Surface(c.Offset(-half,0),c.Offset(-half,r),RoadType.LocalStreet,c.Main,cross,out _);
            }
            if(c.Rank<3||c.Links<2||c.Index%3!=0)return;
            // A small number of important approaches gained a relief road on
            // the outskirts. Join two real outer arms without cutting Main Street.
            var arms=new List<(int id,MapPoint point)>();
            foreach(var road in roads.PathsNear(c.Point,400))
            {
                if(road.Structured||road.Length<960||road.Road.type!=RoadType.RegionalHighway)continue;
                if(road.Road.startRoadId==c.Main||road.Road.startRoadId==c.Across)
                    arms.Add((road.Road.id,road.At(750).Point));
                else if(road.Road.endRoadId==c.Main||road.Road.endRoadId==c.Across)
                    arms.Add((road.Road.id,road.At(road.Length-750).Point));
            }
            for(int i=0;i<arms.Count;i++)
            for(int j=0;j<i;j++)
            {
                var a=arms[i];var b=arms[j];
                double x=(a.point.X+b.point.X)*.5-c.Point.X,z=(a.point.Z+b.point.Z)*.5-c.Point.Z;
                if(x*x+z*z<320*320||x*x+z*z>695*695)continue;
                if(Surface(a.point,b.point,RoadType.DividedHighway,a.id,b.id,out _))return;
            }
        }

        void FieldRoads()
        {
            // Sample long existing links. Prefer fertile districts and keep
            // intervening farmland open rather than lining every road with lots.
            int made=0;
            foreach(var road in rural)
            {
                token.ThrowIfCancellationRequested();
                var p=road.At(road.Length*.5f);
                int cell=(int)(p.Point.X/GeneratedWorld.Cell)+(int)(p.Point.Z/GeneratedWorld.Cell)*WorldAtlas.Size;
                int soil=world.Atlas.Fertility[cell];
                if(soil<30||made>0&&(road.Road.id*37L+world.Recipe.seed)%100>soil*.48)continue;
                if(!FarmDistrict(road,p))continue;
                if(++made>=centers.Count)break;
            }
            // Even a steep, sparsely settled map can have an isolated lane.
            if(made==0)foreach(var c in centers)
            {
                var street=roads.Roads[c.Main];
                if(FarmDistrict(street,street.At(street.Length*.27f)))break;
            }
        }

        bool FarmDistrict(RoadNetwork.Path approach,RoadNetwork.Station entry)
        {
            // The survey grid is cardinal. The pre-existing diagonal road stays
            // in place, with junctions where it crosses the new section lines.
            bool vertical=Math.Abs(entry.Direction.x)>=Math.Abs(entry.Direction.y);
            MapPoint At(double across,double along)=>new(entry.Point.X+(vertical?along:across),
                entry.Point.Z+(vertical?across:along));
            double unit=world.Recipe.type=="PL"?804.672:510;
            for(int attempt=0;attempt<3;attempt++,unit*=.55)
            {
                if(!Surface(At(-unit,0),At(unit,0),RoadType.RuralGravel,0,0,out int west))continue;
                int side=approach.Road.id%2==0?1:-1;
                double outer=unit*side;
                if(!roads.Roads[west].Junctions.Exists(j=>j.Roads.ContainsKey(approach))||
                    !Surface(At(unit,0),At(unit,outer),RoadType.RuralGravel,west,0,out int north))
                {
                    roads.Remove(west);
                    continue;
                }
                Surface(At(unit,outer),At(-unit,outer),RoadType.RuralGravel,north,0,out int east);
                if(east!=0)Surface(At(-unit,outer),At(-unit,0),RoadType.RuralGravel,east,west,out _);
                // Private access ends at the holding, without forcing a loop.
                Surface(At(unit,outer*.52),At(unit+Math.Min(310,unit*.58),outer*.52),RoadType.NarrowLane,north,0,out _);
                return true;
            }
            return false;
        }
    }
}
