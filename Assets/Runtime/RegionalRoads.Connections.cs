using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ProjectCounty.Foundation
{
    public sealed partial class RegionalRoads
    {
        // A town can have a perfectly usable Main Street without being able
        // to reach another town. Trace real junctions, including crossings of
        // earlier links, before deciding where a missing road should start.
        sealed class Landing
        {
            internal Center Town;
            internal int Road,Group,Island;
            internal MapPoint Point;
            internal (MapPoint point,int id) Toward(MapPoint p)=>Town?.Gate(p)??(Point,Road);
        }

        sealed class Gap
        {
            internal Landing A,B;
            internal double Score;
            internal Link Connection;
        }

        void ConnectRegions()
        {
            const int n=WorldAtlas.Size;
            const double cell=GeneratedWorld.Cell;
            int Index(MapPoint p)=>(int)(p.X/cell)+(int)(p.Z/cell)*n;
            int[] land=null;
            var tried=new HashSet<(int,int)>();
            var failed=new List<(MapPoint A,MapPoint B)>();
            const int attempts=20;
            for(int pass=0;pass<attempts;pass++)
            {
                token.ThrowIfCancellationRequested();
                var group=new Dictionary<int,int>();
                int count=0;
                foreach(var c in centers)
                {
                    if(group.ContainsKey(c.Main))continue;
                    foreach(int id in RoadNetwork.ConnectedTo(roads.Roads[c.Main]))group.Add(id,count);
                    count++;
                }
                if(count==1)break;
                Report(.72f+.2f*pass/attempts,$"Checking gravel connections between {count} road networks");
                if(world.Recipe.HasOcean)land??=Landmasses();
                var stops=new List<Landing>();
                void Stop(int id,MapPoint p,Center town=null)
                {
                    stops.Add(new Landing{Town=town,Point=p,Road=id,Group=group[id],Island=land?[Index(p)]??1});
                }
                foreach(var c in centers)Stop(c.Main,c.Point,c);
                // Tie into a nearby through road instead of running a second
                // road all the way back to the center of the next town.
                foreach(var path in rural)
                {
                    if(path.Length<3400||!group.ContainsKey(path.Road.id))continue;
                    float mid=path.Length*.5f;
                    if(!path.Junctions.Exists(j=>Math.Abs(j.Roads[path]-mid)<160))
                        Stop(path.Road.id,path.At(mid).Point);
                }
                stops.Sort((a,b)=>a.Point.X!=b.Point.X?a.Point.X.CompareTo(b.Point.X):a.Road.CompareTo(b.Road));
                var best=new Gap[count];
                for(int i=0;i<stops.Count;i++)
                {
                    var a=stops[i];
                    if((i&63)==0)token.ThrowIfCancellationRequested();
                    for(int j=i+1;j<stops.Count;j++)
                    {
                        var b=stops[j];
                        double x=b.Point.X-a.Point.X,z=b.Point.Z-a.Point.Z;
                        if(a.Group==b.Group)continue;
                        bool strait=land!=null&&a.Island!=b.Island;
                        if(strait&&x*x+z*z>12000*12000)continue;
                        double limit=Math.Max(best[a.Group]?.Score??double.MaxValue,best[b.Group]?.Score??double.MaxValue);
                        if(x>=limit)continue;
                        double distance=Math.Sqrt(x*x+z*z);
                        if(distance>=limit||tried.Contains((a.Road,b.Road)))continue;
                        // Prefer short gaps in valleys to reaching across a
                        // nearby ridge. Avoid open sea between different islands.
                        double score=distance;
                        int steps=Math.Max(2,(int)(distance/3000));
                        double last=world.Atlas.Surface[Index(a.Point)];
                        for(int k=1;k<=steps&&score<limit;k++)
                        {
                            int p=Index(new MapPoint(a.Point.X+x*k/steps,a.Point.Z+z*k/steps));
                            if(world.Atlas.Water[p]!=0)score+=6500;
                            double elevation=world.Atlas.Surface[p];
                            score+=Math.Abs(elevation-last)*11;
                            last=elevation;
                        }
                        if(score>=limit)continue;
                        // The next-nearest landing often aims at the very
                        // same ridge. Prefer an independent pass on retries.
                        foreach(var previous in failed)
                        {
                            double delta=Math.Min(
                                Separation(a.Point,previous.A)+Separation(b.Point,previous.B),
                                Separation(a.Point,previous.B)+Separation(b.Point,previous.A));
                            if(delta<65000)score+=2*(65000-delta);
                            if(score>=limit)break;
                        }
                        if(score>=limit)continue;
                        var gap=new Gap{A=a,B=b,Score=score};
                        if(best[a.Group]==null||best[a.Group].Score>score)best[a.Group]=gap;
                        if(best[b.Group]==null||best[b.Group].Score>score)best[b.Group]=gap;
                    }
                }
                var batch=new List<Gap>();
                var components=new Components(count);
                foreach(var gap in best)
                {
                    if(gap==null||!components.Join(gap.A.Group,gap.B.Group))continue;
                    tried.Add((gap.A.Road,gap.B.Road));
                    batch.Add(gap);
                }
                if(batch.Count==0)break;
                var options=new ParallelOptions{MaxDegreeOfParallelism=workers,CancellationToken=token};
                Parallel.For(0,Math.Min(workers,batch.Count),options,worker=>
                {
                    var router=new RegionalRouting(new TerrainMap(world:world,manualRoadsOnly:true),token);
                    for(int i=worker;i<batch.Count;i+=workers)
                    {
                        var gap=batch[i];
                        // Survey the opposite descent on alternate attempts.
                        // A steep approach may need switchbacks on one side.
                        if((pass&1)!=0)(gap.A,gap.B)=(gap.B,gap.A);
                        var a=gap.A.Toward(gap.B.Point);
                        var b=gap.B.Toward(gap.A.Point);
                        gap.Connection=new Link{A=gap.A.Town,B=gap.B.Town,From=a.id,To=b.id,
                            Route=router.Gravel(a.point,b.point,pass)};
                    }
                });
                foreach(var gap in batch)
                {
                    token.ThrowIfCancellationRequested();
                    var connection=gap.Connection;
                    if(connection.Route is not {Count:>0}||!Install(connection,group))
                    {
                        failed.Add((gap.A.Point,gap.B.Point));
                        continue;
                    }
                    linked++;
                    if(connection.A!=null)connection.A.Links++;
                    if(connection.B!=null)connection.B.Links++;
                }
            }
        }

        // Rivers and lakes can be crossed or skirted. Separate ocean islands
        // only compete for a connection within reach of a practical bridge.
        int[] Landmasses()
        {
            const int n=WorldAtlas.Size;
            var water=world.Atlas.Water;
            var region=new int[n*n];
            var queue=new Queue<int>();
            int next=0;
            foreach(var c in centers)
            {
                int start=(int)(c.Point.X/GeneratedWorld.Cell)+(int)(c.Point.Z/GeneratedWorld.Cell)*n;
                if(region[start]!=0)continue;
                region[start]=++next;
                queue.Enqueue(start);
                while(queue.Count>0)
                {
                    int i=queue.Dequeue();
                    if((i&2047)==0)token.ThrowIfCancellationRequested();
                    if(i%n!=0)Visit(i-1);
                    if(i%n!=n-1)Visit(i+1);
                    if(i>=n)Visit(i-n);
                    if(i<n*(n-1))Visit(i+n);
                }
            }
            return region;

            void Visit(int i)
            {
                if(region[i]!=0||water[i]==1)return;
                region[i]=next;
                queue.Enqueue(i);
            }
        }
    }
}
