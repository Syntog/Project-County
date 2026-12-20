using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Area=ProjectCounty.Foundation.JurisdictionMap.Area;

namespace ProjectCounty.Foundation
{
    // Build on a worker against the immutable seed. Multiple workers may survey
    // routes, but only the coordinator chooses links, assigns IDs and makes joins.
    public sealed partial class RegionalRoads
    {
        // The survey and the final local street fallback must check the same corridor.
        internal const double StarterReach=75;
        readonly TerrainMap draft;
        readonly RegionalRouting survey;
        readonly RoadNetwork roads=new(){RegionalAccess=true};
        readonly CancellationToken token;
        readonly Action<float,string> progress;
        readonly List<Center> centers=new();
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
            internal double Length;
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
                return Join(e.A.Index,e.B.Index);
            }
            internal bool Join(int first,int second)
            {
                int a=Root(first),b=Root(second);
                if(a==b)return false;
                owner[b]=a;
                return true;
            }
        }

        RegionalRoads(GeneratedWorld world,CancellationToken token,Action<float,string> progress)
        {
            this.world=world;this.token=token;this.progress=progress;
            draft=new TerrainMap(world:world,manualRoadsOnly:true);
            roads.ExtentMetres=world.ExtentMetres;
            survey=new RegionalRouting(draft,token);
        }

        public static RoadNetwork Build(GeneratedWorld world,CancellationToken token=default,Action<float,string> progress=null)
        {
            if(world==null)throw new ArgumentNullException(nameof(world));
            token.ThrowIfCancellationRequested();
            if(!world.Recipe.regionalRoads)return new RoadNetwork{ExtentMetres=world.ExtentMetres};
            return new RegionalRoads(world,token,progress).Build();
        }

        RoadNetwork Build()
        {
            Report(0,"Laying out Main Streets");
            foreach(var area in world.Counties.Areas)
                if(area.IsCity)MainStreet(area);
            if(centers.Count==0)throw new InvalidOperationException("No dry streets were found.");
            Report(.08f,"Comparing valleys, passes and river crossings");
            ConnectTowns();
            ConnectRegions();
            Report(.93f,"Joining local streets to regional approaches");
            foreach(var center in centers)TownStreets(center);
            Report(.96f,"Extending gravel roads into farming districts");
            FieldRoads();
            Report(1,$"{centers.Count:N0} Main Streets, {linked:N0} links and {sharedApproachCount:N0} shared approaches");
            return roads;
        }

        void ConnectTowns()
        {
            var candidates=TradeRoutes();
            var components=new Components(centers.Count);
            for(int pass=0;pass<3;pass++)
            {
                token.ThrowIfCancellationRequested();
                // The first pass chooses a low-cost forest. If water or a steep
                // grade rules out a link, retry with a different pair of towns.
                var proposed=new Components(components);
                var batch=new List<Link>();
                candidates.RemoveAll(edge=>
                {
                    if(!proposed.Join(edge.from,edge.to))return false;
                    var a=centers[edge.from];var b=centers[edge.to];
                    batch.Add(new Link{A=a,B=b,Length=Separation(a.Point,b.Point)});
                    return true;
                });
                if(batch.Count==0)break;
                SurveyBatch(batch,components,pass==0?.08f:.51f+(pass-1)*.08f,
                    pass==0?.43f:.08f);
            }
            // A few later links give freight a second approach to busy centers.
            var relief=new List<Link>();
            var used=new HashSet<int>();
            foreach(var (_,from,to) in candidates)
            {
                var a=centers[from];var b=centers[to];
                if(a.Rank+b.Rank<5||a.Links>=4||b.Links>=4||used.Contains(from)||used.Contains(to))continue;
                double length=Separation(a.Point,b.Point);
                if(length>125000)continue;
                relief.Add(new Link{A=a,B=b,Length=length});used.Add(from);used.Add(to);
                if(relief.Count>=Math.Max(2,centers.Count/16))break;
            }
            if(relief.Count!=0)SurveyBatch(relief,components,.67f,.05f);
        }

        void Report(float fraction,string text)
        {
            token.ThrowIfCancellationRequested();
            progress?.Invoke(fraction,text);
        }

        internal static bool HasStarterStreet(RegionalRouting survey,MapPoint center)
        {
            // Either orientation is enough. Keep viable valley and waterfront
            // settlements even if the other street would cross a stream.
            return survey.TrySurface(new MapPoint(center.X-StarterReach,center.Z),
                       new MapPoint(center.X+StarterReach,center.Z),RoadType.LocalStreet,out _)||
                   survey.TrySurface(new MapPoint(center.X,center.Z-StarterReach),
                       new MapPoint(center.X,center.Z+StarterReach),RoadType.LocalStreet,out _);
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
            // If the wider routes fail, use the local street reserved by PCW9.
            for(int attempt=0;attempt<(world.Recipe.version>=9?7:5);attempt++)
            {
                double a=attempt switch{0=>angle,1=>-angle,2 or 6=>Math.PI*.5,_=>0};
                c.X=Math.Cos(a);c.Z=Math.Sin(a);
                c.Reach=attempt switch {3=>115,4=>72,5 or 6=>StarterReach,_=>90+c.Rank*15};
                var type=attempt>=5||c.Rank<2?RoadType.LocalStreet:c.Rank>=3?RoadType.Arterial:RoadType.Collector;
                if(!Surface(c.Offset(-c.Reach),c.Offset(c.Reach),type,0,0,out c.Main))continue;
                if(c.Rank>0)
                    Surface(c.Offset(0,-c.Reach*.82),c.Offset(0,c.Reach*.82),
                        c.Rank>=3?RoadType.Collector:RoadType.LocalStreet,0,0,out c.Across);
                centers.Add(c);
                return;
            }
            throw new InvalidOperationException("No usable road alignment at "+area.Name+".");
        }

        List<(double cost,int from,int to)> TradeRoutes()
        {
            // Dense surveys compare hundreds of thousands of pairs. Keep only
            // their sort keys here and allocate route objects for selected links.
            var candidates=new List<(double cost,int from,int to)>();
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
                        int i=(int)((a.Point.X+t*dx)/world.CellSize)+n*(int)((a.Point.Z+t*dz)/world.CellSize);
                        if(atlas.Water[i]!=0)wet++;
                        if(k>0)ascent+=Math.Abs(atlas.Surface[i]-previous);
                        previous=atlas.Surface[i];
                    }
                    if(wet>steps*.63&&length>22000)continue;
                    double cost=(length+ascent*11+wet*9500)/(1+.042*(a.Rank+b.Rank));
                    candidates.Add((cost,a.Index,b.Index));
                }
            }
            token.ThrowIfCancellationRequested();
            candidates.Sort();
            return candidates;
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
                if(!RedundantLink(link)&&(TrySharedApproach(link)||link.Route is {Count:>0}&&Install(link)))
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
        bool Install(Link link,Dictionary<int,int> groups=null)
        {
            // Only a continuation of the grid needs a tangent. A second
            // approach, a shared trunk or a mid-block landing is a junction.
            Align(link.A,link.From,link.Route[0].Start,true);
            Align(link.B,link.To,link.Route[^1].End,false);
            int initial=roads.NextId,previous=link.From;
            for(int i=0;i<link.Route.Count;i++)
            {
                token.ThrowIfCancellationRequested();
                var road=link.Route[i];
                road.id=roads.NextId;
                road.startRoadId=previous;
                road.endRoadId=i+1==link.Route.Count?link.To:0;
                if(groups!=null)roads.ClipToNetwork(ref road,groups,groups[link.To]);
                if(!roads.AddSurveyRoad(road))return RollBack();
                var path=roads.Roads[road.id];
                if(!path.Junctions.Exists(j=>j.Roads.ContainsKey(roads.Roads[previous]))||
                    road.endRoadId!=0&&!path.Junctions.Exists(j=>j.Roads.ContainsKey(roads.Roads[road.endRoadId])))
                    return RollBack();
                if(road.endRoadId!=0)break;
                previous=road.id;
            }
            for(int i=initial;i<roads.NextId;i++)
            {
                var path=roads.Roads[i];
                if(!path.Structured&&path.Length>=2600)rural.Add(path);
            }
            if(groups==null)RememberApproach(link,initial);
            return true;

            void Align(Center city,int id,MapPoint gate,bool start)
            {
                if(city==null||id!=city.Main&&id!=city.Across||Separation(city.Point,gate)<1)return;
                var street=roads.Roads[id];
                if(street.Junctions.Exists(j=>Separation(j.Point,gate)<2))return;
                survey.AlignStreet(link.Route,start,city.Point);
            }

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
            // Short streets meet the local plat inside the approach curves.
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
            if(!approaches.TryGetValue(c,out var links))return;
            var arms=new List<(int id,MapPoint point)>();
            foreach(var (first,stop,step) in links)
            {
                // Measure along the whole approach, including its new arcs.
                float run=750;
                for(int id=first;id!=stop;id+=step)
                {
                    var road=roads.Roads[id];
                    if(road.Structured||road.Road.type!=RoadType.RegionalHighway)break;
                    if(run>road.Length){run-=road.Length;continue;}
                    if(run>100&&road.Length-run>=210)
                        arms.Add((id,road.At(step>0?run:road.Length-run).Point));
                    break;
                }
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

    }
}
