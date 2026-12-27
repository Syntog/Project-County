using System;
using System.Threading;
using System.Collections.Generic;
using Vertex=ProjectCounty.Foundation.JurisdictionMap.Vertex;
using Border=ProjectCounty.Foundation.JurisdictionMap.Border;
using Area=ProjectCounty.Foundation.JurisdictionMap.AreaDefinition;
using Point=ProjectCounty.Foundation.MapPoint;
using Ring=System.Collections.Generic.List<ProjectCounty.Foundation.MapPoint>;

namespace ProjectCounty.Foundation
{
    // PCW5. Work in atlas cells, with fractional positions on the real banks.
    // Each cut crosses a single existing polygon. Its neighbours retain the
    // same vertices, including the new junctions, in the opposite direction.
    internal sealed partial class TerrainSurvey
    {
        const int N=WorldAtlas.Size;
        double Cell=>atlas.CellSize;
        readonly WorldAtlas basis,atlas;
        readonly WorldRecipe recipe;
        readonly List<Ring> polygons=new();
        readonly CancellationToken token;
        readonly ushort[] region=new ushort[N*N];
        // A dense survey needs enough buildable interior for one seat per county.
        // Only county cuts use this sample. State geometry never depends on density.
        bool[] seatLand;
        readonly HashSet<Point> junctions=new();
        readonly List<Border> borders=new();
        readonly List<Area> areas=new();

        TerrainSurvey(WorldAtlas basis,WorldAtlas atlas,WorldRecipe recipe,CancellationToken token)
        {
            this.basis=basis;this.atlas=atlas;this.recipe=recipe;this.token=token;
        }

        public static JurisdictionMap Build(WorldAtlas basis,GeneratedWorld world,out ushort[] pixels,out StateSurvey states,CancellationToken token)
        {
            var survey=new TerrainSurvey(basis,world.Atlas,world.Recipe,token);
            var rim=new Ring{new(0,0),new(N,0),new(N,N),new(0,N)};
            survey.polygons.Add(rim);
            survey.junctions.UnionWith(rim);
            StateSurvey.State[] regions=null;
            if(world.Recipe.version>=8)regions=survey.SurveyStates(rim,world);
            else survey.Divide(rim,world.Recipe.counties);
            // Once the final cut is made, reuse the split tags for permanent ownership.
            pixels=survey.region;
            Array.Clear(pixels,0,pixels.Length);
            var counties=survey.Publish(pixels,world);
            states=regions==null?null:new StateSurvey(regions,counties,world.Recipe.counties,survey.adjustedSplits);
            return counties;
        }

        static int Index(int x,int z)=>Math.Clamp(z,0,N-1)*N+Math.Clamp(x,0,N-1);
        Vertex Metres(Point p)=>new(){x=p.X*Cell,z=p.Z*Cell};
        static double Along(Point p,bool vertical)=>vertical?p.Z:p.X;
        static double Across(Point p,bool vertical)=>vertical?p.X:p.Z;
        static Point At(double along,double across,bool vertical)=>vertical?new(across,along):new(along,across);
        static double Square(double v)=>v*v;

        // A divide is higher than BOTH flanks. High plateaus and the sides of
        // steep valleys should not score like a crest. Use the same measure
        // across a city radius and across a regional survey corridor.
        static double Ridge(float[] h,int i,int step,int reach)
        {
            int d=step*reach;
            double prominence=h[i]-Math.Max(h[i-d],h[i+d]);
            return Math.Clamp(prominence/(3+reach*2),0,1);
        }

        static double Landmark(WorldAtlas a,int i,int step,bool local)
        {
            // The main valley has its own full-length border. Later cuts
            // should meet it at a tributary instead of chasing it sideways.
            if(a.Water[i]==3)return a.ValleyTrunk!=null&&a.ValleyTrunk[i]?0:1;
            int axis=step==1?i%N:i/N;
            int room=Math.Min(axis,N-1-axis);
            if(room<2)return 0;
            if(a.Water[i] is 1 or 2)
                return a.Water[i-step]==0||a.Water[i+step]==0?.55:0;
            double crest=Ridge(a.Surface,i,step,2)*.48;
            if(room>=6)crest+=Ridge(a.Surface,i,step,6)*.34;
            if(!local&&room>=18)crest+=Ridge(a.Surface,i,step,18)*.19;
            return crest;
        }

        // Scan a polygon once per row of interest. Samples are cell centres.
        // This raster is derived from the exact shared edges used in play.
        static void Rows(Ring ring,int stride,Action<int,int,int> visit)
        {
            double bottom=N,top=0;
            foreach(var p in ring){bottom=Math.Min(bottom,p.Z);top=Math.Max(top,p.Z);}
            var lines=new List<double>[N/stride];
            Point a=ring[^1];
            foreach(var b in ring)
            {
                int first=(int)Math.Ceiling((Math.Min(a.Z,b.Z)-.5)/stride);
                int last=(int)Math.Ceiling((Math.Max(a.Z,b.Z)-.5)/stride);
                for(int k=first;k<last;k++)
                {
                    double x=a.X+(b.X-a.X)*((k*stride+.5-a.Z)/(b.Z-a.Z));
                    (lines[k]??=new List<double>()).Add(x);
                }
                a=b;
            }
            for(int j=(int)bottom/stride;j<lines.Length&&j*stride<top;j++)
            {
                var line=lines[j];
                if(line==null)continue;
                line.Sort();
                for(int k=1;k<line.Count;k+=2)
                {
                    int start=(int)Math.Ceiling((line[k-1]-.5)/stride)*stride;
                    int end=(int)Math.Ceiling((line[k]-.5)/stride)*stride;
                    if(end>start)visit(j*stride,start,end);
                }
            }
        }

        // A river segment can run exactly through a cell centre. Rows uses
        // half-open spans, whereas picking a shared edge in play returns the
        // first surveyed area. Resolve these ties only on the final raster.
        void ResolveEdges(IReadOnlyList<Ring> rings,ushort[] owners)
        {
            for(int id=0;id<rings.Count;id++)
            {
                var ring=rings[id];
                var a=ring[^1];
                foreach(var b in ring)
                {
                    int x0=(int)Math.Ceiling(Math.Min(a.X,b.X)-.5);
                    int z0=(int)Math.Ceiling(Math.Min(a.Z,b.Z)-.5);
                    int x1=(int)Math.Floor(Math.Max(a.X,b.X)-.5);
                    int z1=(int)Math.Floor(Math.Max(a.Z,b.Z)-.5);
                    for(int z=z0;z<=z1;z++)
                    for(int x=x0;x<=x1;x++)
                    {
                        int i=z*N+x;
                        if(id<owners[i]&&JurisdictionMap.OnEdge(Metres(a).Point,Metres(b).Point,
                            new Point((x+.5)*Cell,(z+.5)*Cell)))owners[i]=(ushort)id;
                    }
                    a=b;
                }
            }
        }

        List<int> Land(Ring ring)
        {
            var land=new List<int>();
            Rows(ring,8,(z,left,right)=>{
                for(int x=left;x<right;x+=8)
                    if(seatLand==null?basis.Water[z*N+x]==0:seatLand[(z/8)*(N/8)+x/8])land.Add(z*N+x);
            });
            return land;
        }

        StateSurvey.State[] SurveyStates(Ring rim,GeneratedWorld world)
        {
            // Finish every state first. The county count must never affect
            // a route, a trunk river choice, or a state-to-state junction.
            Divide(rim,recipe.states);
            var roots=polygons.ToArray();
            var land=new long[roots.Length];
            var water=new long[roots.Length];
            var outlines=new Point[roots.Length][];
            var labels=new Point[roots.Length];
            void Tally(int id,int cell)
            {
                int wet=atlas.Shores.Coverage(cell);
                land[id]+=255-wet;
                water[id]+=wet;
            }
            for(int i=0;i<roots.Length;i++)
            {
                var ring=roots[i];
                labels[i]=Metres(CountyLabel(Land(ring))).Point;
                // County T-junctions will insert vertices in both neighbouring
                // rings. Snapshot the permanent state boundary before that.
                var points=outlines[i]=new Point[ring.Count+1];
                for(int k=0;k<ring.Count;k++)points[k]=Metres(ring[k]).Point;
                points[^1]=points[0];
                Rows(ring,1,(z,x,end)=>{
                    if(recipe.version>=14)Array.Fill(region,(ushort)i,z*N+x,end-x);
                    else for(int cell=z*N+x;cell<z*N+end;cell++)Tally(i,cell);
                });
            }
            if(recipe.version>=14)
            {
                ResolveEdges(roots,region);
                for(int cell=0;cell<region.Length;cell++)Tally(region[cell],cell);
            }

            // Reserve a county for every state. Distribute the rest by dry
            // area using odd divisors, breaking ties in stable survey order.
            var counts=new int[roots.Length];
            Array.Fill(counts,1);
            for(int n=roots.Length;n<recipe.counties;n++)
            {
                int next=0;
                for(int i=1;i<roots.Length;i++)
                    if(land[i]*(2*counts[next]+1)>land[next]*(2*counts[i]+1))next=i;
                counts[next]++;
            }

            if(recipe.AutomaticSurvey)
            {
                // Site tests need the actual terrain and street grades, even
                // when roads are disabled. No county boundaries exist yet.
                if(!recipe.HasOcean)accessible=InlandAccess();
                seatTerrain=new TerrainMap(Catalog(),world:world);
                seatStreets=new RegionalRouting(seatTerrain,token);
            }
            if(recipe.counties>16||recipe.AutomaticSurvey)
            {
                seatLand=new bool[(N/8)*(N/8)];
                for(int z=8;z<N-8;z+=8)
                for(int x=8;x<N-8;x+=8)
                {
                    int i=z*N+x;
                    if(atlas.Water[i]==0&&world.Survey.CellAt(x,z).Grade<=8&&Evaluate(world,i,0).Reason!=null)
                        seatLand[(z/8)*(N/8)+x/8]=true;
                }
            }
            var stateNames=recipe.version>=9?PlaceNames.Shuffle(PlaceNames.States,recipe.seed,0x53544154):null;
            var states=new StateSurvey.State[roots.Length];
            var counties=new List<Ring>(recipe.counties);
            double unit=Square((double)recipe.ExtentMiles/N)/255;
            for(int i=0;i<roots.Length;i++)
            {
                states[i]=new StateSurvey.State(recipe.seed,stateNames?[i],i,counts[i],labels[i],outlines[i],
                    land[i]*unit,water[i]*unit);
                Divide(roots[i],counts[i],counties,recipe.AutomaticSurvey?CountyWeights(i,counts[i]):null);
            }
            // Use the same order for county IDs, atlas ownership and edge picks.
            polygons.Clear();
            polygons.AddRange(counties);
            return states;
        }

        void Divide(Ring ring,int count,List<Ring> leaves=null,double[] weights=null,int offset=0)
        {
            token.ThrowIfCancellationRequested();
            if(count==1){leaves?.Add(ring);return;}
            var land=Land(ring);
            // The two banks can have different tributaries. Ignore landmarks
            // beyond the parent divide so each side meets it independently.
            // Each successful split increases the tag, so no clear is needed.
            ushort tag=(ushort)polygons.Count;
            Rows(ring,1,(z,x,end)=>Array.Fill(region,tag,z*N+x,end-x));
            int first=count/2;
            double fraction=(double)first/count;
            if(weights!=null)(first,fraction)=SplitTarget(weights,offset,count);
            var xs=new int[N];var zs=new int[N];
            foreach(int i in land){xs[i%N]++;zs[i/N]++;}
            int Quantile(int[] bins,double fraction)
            {
                int target=(int)(land.Count*fraction);
                for(int i=0;i<N;i++)if((target-=bins[i])<0)return i;
                return N/2;
            }
            bool trunk=atlas.ValleyTrunk!=null&&polygons.Count==1;
            bool vertical=Quantile(xs,.93)-Quantile(xs,.07)>Quantile(zs,.93)-Quantile(zs,.07);
            if(trunk)
            {
                vertical=false;
                for(int x=0;x<N;x++)if(atlas.ValleyTrunk[x]){vertical=true;break;}
            }

            // A very concave coastline can cut a proposed path several times.
            // Keep only the interior run that best balances the available land.
            // Retry across the other axis before falling back to a short survey.
            for(int attempt=0;attempt<4;attempt++,vertical=!vertical)
            {
                var bins=vertical?xs:zs;
                if(weights!=null&&attempt==2)
                {
                    first=count/2;
                    fraction=(double)first/count;
                }
                int center=Quantile(bins,fraction);
                int half=Math.Clamp((Quantile(bins,.94)-Quantile(bins,.06))/5,16,232);
                var course=Route(ring,vertical,center,attempt<2?half:0,trunk&&attempt==0);
                if(!Cut(ring,course,vertical,land.Count,first,count,fraction,attempt<2,out var left,out var right))continue;
                if(attempt>0)adjustedSplits++;
                polygons.Remove(ring);
                polygons.Add(left);polygons.Add(right);
                Divide(left,first,leaves,weights,offset);
                Divide(right,count-first,leaves,weights,offset+first);
                return;
            }
            throw new InvalidOperationException($"No continuous land division for {recipe.Code} ({count} districts, {land.Count} candidate sites, offset {offset}).");
        }

        // Dynamic programming on successive cross-sections. A long continuous
        // river or crest beats a series of jumps to unrelated nearby features.
        double[] Route(Ring ring,bool vertical,int center,int half,bool trunk)
        {
            int start=N,end=0;
            foreach(var p in ring)
            {
                start=Math.Min(start,(int)Along(p,vertical));
                end=Math.Max(end,(int)Math.Ceiling(Along(p,vertical)));
            }
            var course=new double[N+1];
            int offset=vertical?1:N;
            if(trunk)
            {
                for(int t=0;t<N;t++)
                {
                    int total=0,wet=0;
                    for(int x=0,i=vertical?t*N:t;x<N;x++,i+=offset)
                        if(atlas.ValleyTrunk[i]){total+=x;wet++;}
                    course[t]=wet>0?(double)total/wet+.5:center+.5;
                }
            }
            else
            {
                int lo=Math.Max(1,center-half),hi=Math.Max(lo,Math.Min(N-2,center+half)),width=hi-lo+1;
                var turns=new sbyte[width*(end-start)];
                var previous=new double[width];var next=new double[width];
                for(int t=start;t<end;t++)
                {
                    for(int x=lo,i=vertical?t*N+lo:t+lo*N;x<=hi;x++,i+=offset)
                    {
                        int j=x-lo;
                        double best=previous[j];
                        int step=0;
                        for(int d=Math.Max(-2,-j);d<=Math.Min(2,width-1-j);d++)
                        {
                            double cost=previous[j+d]+.14*d*d;
                            if(cost<best){best=cost;step=d;}
                        }
                        double deviation=(double)(x-center)/(half+1);
                        next[j]=region[i]==polygons.Count?
                            best+.86*deviation*deviation-Landmark(basis,i,offset,false):best;
                        turns[(t-start)*width+j]=(sbyte)step;
                    }
                    (previous,next)=(next,previous);
                }
                int selected=0;
                for(int k=1;k<width;k++)if(previous[k]<previous[selected])selected=k;
                for(int t=end-1;t>=start;t--)
                {
                    course[t]=lo+selected+.5;
                    selected+=turns[(t-start)*width+selected];
                }
            }

            // Sample the visible river, including its bend smoothing and bank
            // displacement. Positions between controls stay monotone along t.
            var result=new double[N+1];
            double Raw(int t)=>course[Math.Clamp(t,start,end-1)];
            for(int t=start;t<=end;t++)
            {
                double middle=(Raw(t-1)+Raw(t))*.5;
                double smooth=(Raw(t-3)+5*Raw(t-2)+20*middle+5*Raw(t+1)+Raw(t+2))/32;
                int i=vertical?Index((int)middle,t):Index(t,(int)middle);
                if(half>0&&(trunk||basis.Water[i]==3||atlas.Water[i]==3||
                    atlas.Water[Math.Max(0,i-(vertical?N:1))]==3))
                {
                    double best=0;
                    for(int k=-14;k<=14;k++)
                    {
                        double s=middle+k*.125;
                        if(s<=.25||s>=N-.25)continue;
                        var p=At(t,s,vertical);
                        double score=atlas.Shores.MainBank(p.X*Cell,p.Z*Cell)-.00095*k*k;
                        if(score>best){best=score;smooth=s;}
                    }
                }
                // Separate exact hits on previous junctions from true crossings.
                result[t]=Math.Clamp(smooth,.25,N-.25)+polygons.Count*.000001;
            }
            // Keep the survey within a fraction of the water's centre
            // while filtering the last quarter-cell steps in the bank field.
            double before=result[start];
            for(int t=start+1;t<end;t++)
            {
                double here=result[t];
                result[t]=here+Math.Clamp((before+result[t+1]-2*here)*.26,-.16,.16);
                before=here;
            }
            return result;
        }

        readonly struct Crossing
        {
            public readonly int Edge;
            public readonly Point P;
            public readonly double T,Position;
            public Crossing(int edge,Point p,double t,double position)
            {Edge=edge;P=p;T=t;Position=position;}
        }

        bool Cut(Ring ring,double[] course,bool vertical,int landCount,int first,int count,
            double fraction,bool strict,out Ring left,out Ring right)
        {
            var hits=new List<Crossing>();
            double Value(double t)
            {
                int j=Math.Min((int)t,N-1);
                return course[j]+(t-j)*(course[j+1]-course[j]);
            }
            for(int edge=0;edge<ring.Count;edge++)
            {
                Point a=ring[edge],b=ring[(edge+1)%ring.Count];
                double t0=Along(a,vertical),t1=Along(b,vertical);
                double s0=Across(a,vertical),s1=Across(b,vertical);
                double prev=0,delta=s0-Value(t0);
                int direction=t0<t1?1:-1;
                int step=direction>0?(int)t0+1:(int)Math.Ceiling(t0)-1;
                while(prev<1)
                {
                    double next=(step-t1)*direction<0?(step-t0)/(t1-t0):1;
                    double diff=s0+next*(s1-s0)-Value(next==1?t1:step);
                    if((delta<0)!=(diff<0))
                    {
                        double u=prev+(next-prev)*delta/(delta-diff);
                        var p=new Point(a.X+u*(b.X-a.X),a.Z+u*(b.Z-a.Z));
                        hits.Add(new Crossing(edge,p,Along(p,vertical),edge+u));
                    }
                    prev=next;delta=diff;step+=direction;
                }
            }
            hits.Sort((a,b)=>a.T.CompareTo(b.T));
            left=right=null;
            double best=double.MaxValue;
            Crossing from=default,to=default;
            for(int k=1;k<hits.Count;k+=2)
            {
                var start=hits[k-1];var end=hits[k];
                if(end.T-start.T<3)continue;
                Ring Half(Crossing a,Crossing b)
                {
                    var result=new Ring{a.P};
                    int stop=b.Edge+(b.Position<a.Position?ring.Count:0);
                    for(int j=a.Edge+1;j<=stop;j++)result.Add(ring[j%ring.Count]);
                    result.Add(b.P);
                    if(b.T<a.T)
                        for(int t=(int)Math.Floor(b.T)+1;t<a.T;t++)result.Add(At(t,course[t],vertical));
                    else
                        for(int t=(int)Math.Ceiling(b.T)-1;t>a.T;t--)result.Add(At(t,course[t],vertical));
                    return result;
                }
                var lower=vertical?Half(end,start):Half(start,end);
                int n=Land(lower).Count;
                int minimum=seatLand==null?32:4;
                if(n<minimum*first||landCount-n<minimum*(count-first))continue;
                double imbalance=Math.Abs((double)n/landCount-fraction);
                if(imbalance>=best)continue;
                best=imbalance;
                left=lower;
                right=vertical?Half(start,end):Half(end,start);
                from=start;to=end;
            }
            if(left==null)return false;
            if(recipe.version>=10)RefineCut(ring,course,vertical,first,count,ref from,ref to,ref left,ref right);

            if(seatTerrain!=null)
            {
                if(strict&&Math.Abs((double)Land(left).Count/landCount-fraction)>.16)return false;
                if(first==1&&!ViableCounty(left,strict)||count-first==1&&!ViableCounty(right,strict))return false;
            }

            // Insert each new T-junction into the neighbour on the other side
            // of the old edge. Both owners will reference one signed polyline.
            junctions.Add(from.P);junctions.Add(to.P);
            foreach(var neighbour in polygons)
            {
                if(neighbour==ring)continue;
                for(int j=neighbour.Count-1;j>=0;j--)
                {
                    static bool Same(Point p,Point q)=>p.X==q.X&&p.Z==q.Z;
                    bool Opposite(Crossing c)=>Same(neighbour[j],ring[(c.Edge+1)%ring.Count])&&
                        Same(neighbour[(j+1)%neighbour.Count],ring[c.Edge]);
                    bool a=Opposite(from),b=Opposite(to);
                    if(a&&b&&from.Position>to.Position){neighbour.Insert(j+1,to.P);neighbour.Insert(j+1,from.P);}
                    else
                    {
                        if(a)neighbour.Insert(j+1,from.P);
                        if(b)neighbour.Insert(j+1,to.P);
                    }
                }
            }
            return true;
        }

        JurisdictionMap Catalog()=>new(new JurisdictionMap.Definition{mapId=recipe.Code,zoomScale=1,
            borders=borders.ToArray(),areas=areas.ToArray()},derived:true);

        JurisdictionMap Publish(ushort[] pixels,GeneratedWorld world)
        {
            // Split once at each junction, not once per atlas cell.
            var countyNames=recipe.version>=9?PlaceNames.Shuffle(PlaceNames.Counties,recipe.seed,0x434f554e):null;
            var shared=new Dictionary<(Point,Point),int>();
            for(int id=0;id<polygons.Count;id++)
            {
                token.ThrowIfCancellationRequested();
                var polygon=polygons[id];
                var ring=new List<int>();
                int start=0;
                for(int k=1;k<=polygon.Count;k++)
                {
                    Point end=polygon[k%polygon.Count];
                    if(!junctions.Contains(end))continue;
                    // Two arcs enclosing a bend may share both junctions.
                    // Identify the reverse path by its first directed segment.
                    if(shared.TryGetValue((polygon[start],polygon[(start+1)%polygon.Count]),out int edge))ring.Add(-edge);
                    else
                    {
                        var points=new Vertex[k-start+1];
                        for(int j=start;j<=k;j++)points[j-start]=Metres(polygon[j%polygon.Count]);
                        borders.Add(new Border{points=points});
                        shared.Add((end,polygon[k-1]),borders.Count);
                        ring.Add(borders.Count);
                    }
                    start=k;
                }
                Rows(polygon,1,(z,x,until)=>Array.Fill(pixels,(ushort)id,z*N+x,until-x));
                var sites=Land(polygon);
                Point label;
                Area city=null;
                if(recipe.version>=6)label=CountyLabel(sites);
                else city=City(polygon,sites,id,out label);
                areas.Add(new Area{id="county-"+id,name=countyNames?[id]??WorldCounties.CountyName(recipe.seed,id),
                    label=Metres(label),ring=ring.ToArray()});
                if(city!=null)areas.Add(city);
            }
            if(recipe.version>=14)ResolveEdges(polygons,pixels);
            world.MeasureCounties(pixels,token);
            if(recipe.version>=6)Distribute(world,pixels);
            return Catalog();
        }
    }
}
