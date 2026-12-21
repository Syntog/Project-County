using System;
using System.Collections.Generic;
using System.Threading;

namespace ProjectCounty.Foundation
{
    // A surveyor works against the ungraded map. Survey order and the player's
    // opening camera therefore cannot change the route chosen for a given pair.
    internal sealed partial class RegionalRouting
    {
        const int N=WorldAtlas.Size;
        readonly double Cell;
        readonly TerrainMap terrain;
        readonly GeneratedWorld world;
        readonly CancellationToken cancel;
        readonly Dictionary<int,double> costs=new();
        readonly Dictionary<int,int> previous=new();
        readonly HashSet<int> closed=new();
        readonly SortedSet<(double estimate,int index)> open=new();

        public RegionalRouting(TerrainMap draft,CancellationToken token)
        {
            terrain=draft;world=draft.World;cancel=token;
            Cell=draft.ExtentMetres/N;
        }

        static double Distance(MapPoint a,MapPoint b)
        {
            double x=b.X-a.X,z=b.Z-a.Z;
            return Math.Sqrt(x*x+z*z);
        }
        static MapPoint Mix(MapPoint a,MapPoint b,double t)=>new(a.X+(b.X-a.X)*t,a.Z+(b.Z-a.Z)*t);
        MapPoint Center(int i)=>new((i%N+.5)*Cell,(i/N+.5)*Cell);
        int CellAt(MapPoint p)=>(int)(p.Z/Cell)*N+(int)(p.X/Cell);
        bool Inside(MapPoint p,double pad)=>p.X>=pad&&p.Z>=pad&&
            p.X<=terrain.ExtentMetres-pad&&p.Z<=terrain.ExtentMetres-pad;

        // The extra directions step two cells along one axis and one along
        // the other. Check both sides of the midpoint to avoid jumping a
        // headland, and reserve room for the road's cut or fill.
        internal static bool PassableDiagonal(WorldAtlas atlas,int i,int j,int dx,int dz,double rise)
        {
            int offset=Math.Abs(dx)==2?dx/2:dz/2*N;
            if(atlas.Water[i+offset]==1||atlas.Water[j-offset]==1)return false;
            var level=atlas.Surface;
            double mid=(level[i+offset]+level[j-offset])*.5;
            double limit=2.2360679775*.5*rise+23;
            return Math.Abs(level[i]-mid)<=limit&&Math.Abs(level[j]-mid)<=limit;
        }

        // Search the regional watershed first. Steep climbs, repeated changes
        // of direction and wide crossings compete with taking a longer pass.
        // A blocked island should only consume a bounded amount of search.
        List<MapPoint> Survey(MapPoint from,MapPoint to,MapPoint? avoid,bool gravel,bool saddle=false)
        {
            int start=CellAt(from),end=CellAt(to);
            var level=world.Atlas.Surface;
            var water=world.Atlas.Water;
            double Length(int a,int b)
            {
                int x=b%N-a%N,z=b/N-a/N;
                return Math.Sqrt(x*x+z*z);
            }
            costs.Clear();previous.Clear();closed.Clear();open.Clear();
            int limit=gravel?115000:Math.Clamp((int)(Length(start,end)*135),1800,24000);
            double slopeLimit=!gravel?.145:saddle?.24:.18;
            // On steep ground a pass can run between the eight compass bearings.
            // Try longer diagonals on the gravel survey, then fit each leg to
            // the same detailed road and bridge rules as the shorter steps.
            int reach=gravel&&world.Recipe.AutomaticSurvey&&!world.Recipe.HasOcean&&retry>=2?2:1;
            costs[start]=0;
            open.Add((0,start));
            while(open.Count>0&&closed.Count<limit)
            {
                var next=open.Min;
                open.Remove(next);
                int i=next.index;
                if(!closed.Add(i))continue;
                if((closed.Count&255)==1)cancel.ThrowIfCancellationRequested();
                if(i==end)
                {
                    var path=new List<MapPoint>{to};
                    while(i!=start)
                    {
                        i=previous[i];
                        if(i==start||water[i]!=0)continue;
                        var p=Center(i);
                        // Reserve dry tangents at every intermediate bend.
                        // Bridge ramps need room before a change in direction.
                        if(Distance(from,p)>300&&Distance(to,p)>300&&DryDistance(p)>315)path.Add(p);
                    }
                    path.Add(from);
                    path.Reverse();
                    return path;
                }
                int ix=i%N,iz=i/N;
                for(int dz=-reach;dz<=reach;dz++)
                for(int dx=-reach;dx<=reach;dx++)
                {
                    if(dx==0&&dz==0||ix+dx<1||ix+dx>=N-1||iz+dz<1||iz+dz>=N-1)continue;
                    int j=i+dx+dz*N;
                    if(closed.Contains(j)||water[j]==1)continue;
                    double step=dx==0||dz==0?1:1.41421356237;
                    if(Math.Abs(dx)==2||Math.Abs(dz)==2)
                    {
                        if(Math.Abs(dx)+Math.Abs(dz)!=3)continue;
                        step=2.2360679775;
                        if(!PassableDiagonal(world.Atlas,i,j,dx,dz,slopeLimit*Cell))continue;
                    }
                    double climb=Math.Abs(level[j]-level[i])/(Cell*step);
                    if(climb>slopeLimit)continue;
                    double cost=costs[i]+step*(1+(gravel?105:210)*climb*climb);
                    if(reach>1&&climb>.10)cost+=step*1000*(climb-.10)*(climb-.10);
                    if(water[j]!=0)cost+=step*(water[j]==3?2.2:gravel?16:5.5);
                    if(previous.TryGetValue(i,out int parent)&&i-parent!=j-i)cost+=.16;
                    if(avoid.HasValue&&Distance(Center(j),avoid.Value)<Cell*2)cost+=12;
                    if(costs.TryGetValue(j,out double known)&&known<=cost)continue;
                    costs[j]=cost;
                    previous[j]=i;
                    open.Add((cost+(gravel?1.75:1.035)*Length(j,end),j));
                }
            }
            // Only widen the coarse search if a plateau is entirely cut off.
            // Keep any usable valley route. The fine survey still has to fit
            // switchbacks with the same grade, clearance and radius limits.
            if(gravel&&!saddle&&retry>=4&&open.Count==0)
                return Survey(from,to,avoid,true,true);
            return null;
        }

        int retry;
        public List<RoadRecord> Gravel(MapPoint from,MapPoint to,int attempt)
        {
            retry=attempt;
            return Route(from,to,RoadType.RuralGravel);
        }

        public List<RoadRecord> Route(MapPoint from,MapPoint to,RoadType type,bool turnout=false)
        {
            cancel.ThrowIfCancellationRequested();
            if(!Inside(from,16)||!Inside(to,16))return null;
            if(world==null||Distance(from,to)<2*Cell)return Straight(from,to,type);
            MapPoint? avoid=null;
            for(int pass=0;pass<2;pass++)
            {
                var chain=Survey(from,to,avoid,type==RoadType.RuralGravel);
                if(chain==null)break;
                var result=new List<RoadRecord>();
                for(int i=0;i<chain.Count-1;)
                {
                    int end=Math.Min(i+14,chain.Count-1);
                    List<RoadRecord> legs=null;
                    // Advance only as far as a real grade and bank survey allows.
                    // Keep the A* bends where cutting a corner would lose the valley.
                    for(;end>i;end--)
                    {
                        var a=chain[i];var b=chain[end];
                        double length=Distance(a,b);
                        if(length>12000)continue;
                        double tolerance=pass==0?Cell*.93:Cell*.5;
                        bool fits=true;
                        for(int k=i+1;k<end;k++)
                        {
                            var p=chain[k];
                            double side=Math.Abs((p.X-a.X)*(b.Z-a.Z)-(p.Z-a.Z)*(b.X-a.X));
                            if(side>length*tolerance){fits=false;break;}
                        }
                        if(!fits)continue;
                        legs=Straight(a,b,type);
                        if(legs!=null)break;
                    }
                    if(legs==null&&type==RoadType.RuralGravel)legs=Detour(chain,i,out end);
                    if(legs==null&&type==RoadType.RuralGravel)legs=Switchbacks(chain,i,out end);
                    if(legs==null)
                    {
                        avoid=Mix(chain[i],chain[i+1],.5);
                        result.Clear();break;
                    }
                    result.AddRange(legs);
                    i=end;
                }
                if(result.Count==0)continue;
                if(turnout)return result;
                var rounded=RoundCorners(result,out avoid);
                if(rounded!=null)return rounded;
            }
            return Distance(from,to)<=12000?Straight(from,to,type):null;
        }

        // One ravine or steep cell must not discard a whole regional route.
        // Look for a short turnout on either slope and rejoin the surveyed
        // valley beyond the blockage. Every leg gets the normal bank checks.
        List<RoadRecord> Detour(List<MapPoint> chain,int i,out int end)
        {
            var a=chain[i];
            double h0=terrain.GroundHeight(a);
            for(int advance=1;advance<=5&&i+advance<chain.Count;advance++)
            {
                end=i+advance;
                var b=chain[end];
                double h1=terrain.GroundHeight(b);
                double len=Distance(a,b);
                if(len<1)continue;
                double nx=(b.Z-a.Z)/len,nz=(a.X-b.X)/len;
                double offset=Math.Sqrt(Math.Max(0,Math.Pow((h1-h0)/.226,2)-len*len*.25));
                for(double r=Math.Max(180,offset);r<Math.Max(3000,len*1.4);r*=1.42)
                for(int side=-1;side<=1;side+=2)
                for(int j=0;j<3;j++)
                {
                    var m=Mix(a,b,j==0?.5:j==1?.25:.75);
                    var p=new MapPoint(m.X+nx*r*side,m.Z+nz*r*side);
                    if(!Inside(p,20)||DryDistance(p)<36)continue;
                    double h=terrain.GroundHeight(p);
                    if(Math.Abs(h-h0)>Distance(a,p)*.119||Math.Abs(h1-h)>Distance(p,b)*.119)continue;
                    var first=Straight(a,p,RoadType.RuralGravel);
                    if(first==null)continue;
                    var last=Straight(p,b,RoadType.RuralGravel);
                    if(last==null)continue;
                    first.AddRange(last);
                    return first;
                }
            }
            end=i;
            return null;
        }

        // Above the foothills a direct grade may be impossible in either
        // direction. Search a finer grid for switchbacks across the contours.
        // Validate each step against the same terrain and bridge rules before
        // expanding it. Rejoin the coarse route as soon as the pass clears.
        List<RoadRecord> Switchbacks(List<MapPoint> chain,int first,out int end)
        {
            // Vary the spacing on repeat surveys of the same pass. Otherwise
            // each attempt can land on exactly the same blocked switchback.
            double step=(retry%5) switch {1=>167,2=>228,3=>141,4=>265,_=>195};
            var start=chain[first];
            end=first;
            var goal=chain[Math.Min(first+2,chain.Count-1)];
            var pending=new SortedSet<(double score,int x,int z)>();
            var best=new Dictionary<(int,int),double>();
            var via=new Dictionary<(int,int),List<RoadRecord>>();
            var parent=new Dictionary<(int,int),(int,int)>();
            var explored=new HashSet<(int,int)>();
            var samples=new Dictionary<(int,int),double>();
            best[(0,0)]=0;
            pending.Add((0,0,0));
            MapPoint Point(int x,int z)=>new(start.X+x*step,start.Z+z*step);
            double Height(int x,int z)
            {
                if(samples.TryGetValue((x,z),out double value))return value;
                var p=Point(x,z);
                return samples[(x,z)]=!Inside(p,20)||DryDistance(p)<35?double.NaN:terrain.GroundHeight(p);
            }
            while(pending.Count>0&&explored.Count<520)
            {
                var item=pending.Min;
                pending.Remove(item);
                var key=(item.x,item.z);
                if(!explored.Add(key))continue;
                cancel.ThrowIfCancellationRequested();
                var p=Point(item.x,item.z);
                double h=Height(item.x,item.z);
                if(double.IsNaN(h))continue;
                if(key!=(0,0))
                {
                    for(int j=first+1;j<chain.Count&&j<=first+4;j++)
                    {
                        var q=chain[j];
                        double len=Distance(p,q);
                        if(len>3600||Math.Abs(terrain.GroundHeight(q)-h)>.119*len)continue;
                        var last=Straight(p,q,RoadType.RuralGravel);
                        if(last==null)continue;
                        var result=new List<RoadRecord>();
                        var path=new Stack<List<RoadRecord>>();
                        for(var at=key;at!=(0,0);at=parent[at])path.Push(via[at]);
                        foreach(var leg in path)result.AddRange(leg);
                        result.AddRange(last);
                        end=j;
                        return result;
                    }
                }
                for(int dx=-2;dx<=2;dx++)
                for(int dz=-2;dz<=2;dz++)
                {
                    if(dx==0&&dz==0)continue;
                    int x=item.x+dx,z=item.z+dz;
                    if(explored.Contains((x,z)))continue;
                    var q=Point(x,z);
                    double d=Distance(p,q);
                    double cost=best[key]+d;
                    if(parent.TryGetValue(key,out var prior))
                    {
                        var before=Point(prior.Item1,prior.Item2);
                        double dot=((p.X-before.X)*(q.X-p.X)+(p.Z-before.Z)*(q.Z-p.Z))/(Distance(p,before)*d);
                        cost+=170*(1-dot);
                    }
                    if(best.TryGetValue((x,z),out double old)&&old<=cost)continue;
                    double height=Height(x,z);
                    if(double.IsNaN(height)||Math.Abs(height-h)>.119*d)continue;
                    var leg=Straight(p,q,RoadType.RuralGravel);
                    if(leg==null)continue;
                    best[(x,z)]=cost;
                    parent[(x,z)]=key;
                    via[(x,z)]=leg;
                    double remaining=Math.Max(Distance(q,goal),Math.Abs(height-terrain.GroundHeight(goal))/.119);
                    pending.Add((cost+1.3*remaining,x,z));
                }
            }
            return null;
        }

        double DryDistance(MapPoint p)
        {
            if(world?.Shores!=null)return -world.Shores.Signed(p.X,p.Z)*Cell;
            return terrain.WaterKind(p.X,p.Z)==0?30:-1;
        }

        // Check the whole road corridor, including narrow tributaries that
        // can slip entirely between adjacent road stations. Take short steps
        // at the banks and skip ahead only on unambiguous dry or open water.
        bool SurveyLine(MapPoint a,MapPoint b,RoadType type,List<(double start,double end)> crossings)
        {
            cancel.ThrowIfCancellationRequested();
            double length=Distance(a,b),radius=RoadProfile.For(type).HalfWidth;
            if(length<Math.Max(12,radius*2.56)||length>12000||
                !Inside(a,radius)||!Inside(b,radius))return false;
            double ox=(b.Z-a.Z)*radius/length,oz=(a.X-b.X)*radius/length;
            double start=-1;
            for(double t=0;;)
            {
                var p=Mix(a,b,t/length);
                double dry=DryDistance(p)-radius-2;
                if(dry<70&&dry>-50)
                {
                    dry=Math.Min(dry,DryDistance(new MapPoint(p.X+ox,p.Z-oz))-2);
                    dry=Math.Min(dry,DryDistance(new MapPoint(p.X-ox,p.Z+oz))-2);
                }
                if(dry<=0)
                {
                    if(crossings==null||t==0||t==length)return false;
                    if(start<0)start=t;
                }
                else if(start>=0)
                {
                    int last=crossings.Count-1;
                    if(last>=0&&start-crossings[last].end<395)
                        crossings[last]=(crossings[last].start,t);
                    else crossings.Add((start,t));
                    start=-1;
                }
                if(t==length)return true;
                t=Math.Min(length,t+Math.Clamp(Math.Abs(dry)*.4,3,65));
            }
        }

        public bool TrySurface(MapPoint from,MapPoint to,RoadType type,out RoadRecord road)
        {
            road=default;
            return SurveyLine(from,to,type,null)&&Profile(from,to,type,out road);
        }

        public List<RoadRecord> Straight(MapPoint from,MapPoint to,RoadType type)
        {
            var water=new List<(double start,double end)>();
            if(!SurveyLine(from,to,type,water))return null;
            var result=new List<RoadRecord>();
            double length=Distance(from,to);
            var at=from;
            foreach(var span in water)
            {
                // An island in a large inland lake can need a longer span.
                // Keep the full deck and both approaches within one record.
                if(span.end-span.start>(type==RoadType.RuralGravel?11500:5200))return null;
                // Keep the span straight. Reserve pavement for a tangent
                // before each ramp, or seek a different crossing.
                double Approach(double bank)=>bank>=275?bank-175:Math.Min(100,bank-115);
                double approach=Approach(span.start),departure=Approach(length-span.end);
                if(approach<58||departure<58)return null;
                var west=Mix(from,to,approach/length);
                var east=Mix(to,from,departure/length);
                if(!Surface(at,west)||!Bridge(west,east,type,span.start-Distance(from,west),
                    Distance(from,east)-span.end,out var bridge))return null;
                result.Add(bridge);
                at=east;
            }
            return Surface(at,to)?result:null;

            bool Surface(MapPoint a,MapPoint b)
            {
                if(Distance(a,b)<.001)return true;
                if(!Profile(a,b,type,out var road))return false;
                result.Add(road);return true;
            }
        }

        RoadRecord Road(MapPoint a,MapPoint b,RoadType type)=>new(){
            generated=true,type=type,x0=a.X,z0=a.Z,x1=b.X,z1=b.Z,
            y0=terrain.GroundHeight(a)+.45f,y1=terrain.GroundHeight(b)+.45f
        };

        bool Profile(MapPoint a,MapPoint b,RoadType type,out RoadRecord road)
        {
            road=Road(a,b,type);
            double length=Distance(a,b);
            double grade=Math.Min(.119,(RoadProfile.For(type).RecommendedGrade+2)*.01);
            if(Math.Abs(road.y1-road.y0)>length*grade)return false;
            int n=Math.Max(2,(int)Math.Ceiling(length/96));
            double step=grade*length/n;
            var heights=new float[n+1];
            heights[0]=road.y0;heights[n]=road.y1;
            for(int i=1;i<n;i++)
            {
                var p=Mix(a,b,i/(double)n);
                float ground=terrain.GroundHeight(p)+.45f;
                double low=Math.Max(heights[i-1]-step,road.y1-(n-i)*step);
                double high=Math.Min(heights[i-1]+step,road.y1+(n-i)*step);
                heights[i]=(float)Math.Max(low,Math.Min(high,ground));
                if(Math.Abs(heights[i]-ground)>(type==RoadType.RuralGravel?24:10))return false;
            }
            road.groundProfile=heights;
            return true;
        }

        bool Bridge(MapPoint a,MapPoint b,RoadType type,double first,double last,out RoadRecord road)
        {
            road=Road(a,b,type);
            double length=Distance(a,b);
            if(first<56||last<56)return false;
            road.structure=RoadStructure.Bridge;
            road.spanStart=(float)((first-16)/length);
            road.spanEnd=(float)(1-(last-16)/length);
            road.lift=5;
            // The generated and restored bridge use the same deck and ramp
            // interpolation. Reject any buried span or flooded approach.
            for(int attempt=0;attempt<3;attempt++)
            {
                var path=new RoadNetwork.Path(road);
                if(path.GradePercent>12.4f)return false;
                float shortfall=0;
                // A narrow creek may run between the normal deck stations.
                int steps=(int)Math.Ceiling(path.Length/5);
                for(int j=0;j<=steps;j++)
                for(int side=-1;side<=1;side++)
                {
                    var s=path.At(path.Length*j/steps);
                    var p=s.Offset(side*path.Profile.HalfWidth);
                    if(terrain.WaterAt(p.X,p.Z,out float level)!=0)
                    {
                        if(!path.OnSpan(s.Distance))return false;
                        shortfall=Math.Max(shortfall,level+3.4f-s.Height);
                    }
                    else if(path.OnSpan(s.Distance))
                        shortfall=Math.Max(shortfall,terrain.GroundHeight(p)+1.8f-s.Height);
                }
                if(shortfall<=0)return true;
                road.lift+=(float)Math.Ceiling(shortfall+.5f);
                if(road.lift>24)return false;
            }
            return false;
        }
    }
}
