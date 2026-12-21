using System;
using System.Collections.Generic;
using Clipper2Lib;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    public sealed partial class FarmSimulation
    {
        internal IEnumerable<Farm> AnnexationYards(FarmBounds bounds)
        {
            var search=bounds.Expanded(YardHalf);
            foreach(long key in Buckets(search))
                if(yards.TryGetValue(key,out var list))
                    foreach(var farm in list)if(search.Contains(farm.Home))yield return farm;
        }
    }

    public sealed partial class TownSimulation
    {
        // Survey outward from existing edges. Each group touches the old line
        // independently so leaving an intervening group out remains possible.
        internal AnnexParcel[] SurveyAnnexation(Town town,Func<MapPoint,bool> wet)
        {
            var city=MunicipalShape(town.Limits);
            var edge=city[0];
            var fronts=new List<(double score,int order,MapPoint start,double dx,double dz,double width,bool road)>();
            for(int i=0;i<edge.Count;i++)
            {
                var a=edge[i];var b=edge[(i+1)%edge.Count];
                double dx=(b.X-a.X)/Land.Units,dz=(b.Y-a.Y)/Land.Units;
                double length=Math.Sqrt(dx*dx+dz*dz);
                if(length<36)continue;
                dx/=length;dz/=length;
                int count=Math.Min(64,Math.Max(1,(int)Math.Round(length/200)));
                double width=length/count;
                for(int j=0;j<count;j++)
                {
                    var p=new MapPoint(a.X/Land.Units+dx*width*(j+.5),a.Y/Land.Units+dz*width*(j+.5));
                    // MunicipalShape is counterclockwise. Its right hand side is outside.
                    var probe=new MapPoint(p.X+dz*110,p.Z-dx*110);
                    if(!ValidPoint(probe))continue;
                    double access=0;
                    foreach(var road in map.Roads.PathsNear(probe,190))
                    {
                        if(!HasFrontage(road)&&!road.Structured)continue;
                        var hit=road.Nearest(probe);
                        double distance=Math.Sqrt(DistanceSquared(probe,hit.Point));
                        access=Math.Max(access,190-distance);
                    }
                    double score=access+(map.Farms.NearFarmhouse(probe,150)?100:0)
                        -Math.Sqrt(DistanceSquared(p,town.Center))*.01;
                    fronts.Add((score,fronts.Count,p,dx,dz,Math.Min(250,width),access>65));
                }
            }
            fronts.Sort((a,b)=>a.score==b.score?a.order.CompareTo(b.order):b.score.CompareTo(a.score));

            var proposals=new List<AnnexParcel>(6);
            var taken=new Paths64(city);
            var world=Land.Box(new FarmBounds(0,0,map.ExtentMetres,map.ExtentMetres));
            foreach(var f in fronts)
            {
                if(proposals.Count>=6)break;
                MapPoint At(double along,double depth)=>new(f.start.X+f.dx*along+f.dz*depth,
                    f.start.Z+f.dz*along-f.dx*depth);
                double half=f.width*.5;
                // Stop short of a lake or ridge. A road or a bridge can still
                // lead to usable frontage on the far bank.
                int depth=0;
                for(int reach=20;reach<=(f.road?320:240);reach+=40)
                {
                    if(Usable(At(0,reach))||Usable(At(half*.6,reach))||Usable(At(-half*.6,reach)))
                        depth=reach+20;
                    else if(!f.road)break;
                }
                if(depth<100)continue;
                var seed=new Paths64{Land.Path(new[]{
                    new FarmVertex(At(-half,-4)),new FarmVertex(At(-half,depth)),
                    new FarmVertex(At(half,depth)),new FarmVertex(At(half,-4))})};
                var addition=new Paths64(seed);
                var exclude=new Paths64(taken);
                // Follow existing lots instead of bisecting each one at an
                // arbitrary distance. A field can join without changing its owner.
                foreach(var lot in AnnexationLots(Land.Bounds(seed)))
                {
                    if(!Land.Overlaps(seed,lot.shape))continue;
                    if(Land.Contains(seed,lot.center))addition.AddRange(lot.shape);
                    else exclude.AddRange(lot.shape);
                }
                addition=Clipper.Intersect(addition,world,FillRule.NonZero);
                if(addition.Count==0)continue;
                exclude.AddRange(CompetingCities(town,Land.Bounds(addition)));
                foreach(var part in Land.Parts(ClipType.Difference,addition,exclude))
                {
                    if(part.Count!=1||part[0].Count>1024||Land.Acres(part)<1||!Land.HasWorkingWidth(part,14))continue;
                    var box=Land.Bounds(part);
                    int free=0,samples=0;
                    for(int row=0;row<5;row++)
                    for(int col=0;col<5;col++)
                    {
                        var p=new MapPoint(box.Left+(col+.5)*box.Width/5,box.Bottom+(row+.5)*box.Height/5);
                        if(!Land.Contains(part,p))continue;
                        samples++;
                        if(Usable(p)&&!map.Roads.CoversPavement(p)&&!OwnsPoint(p)&&map.Farms.At(p)==null)free++;
                    }
                    if(free<3)continue;
                    var farms=new HashSet<int>();
                    int properties=0;
                    foreach(var lot in AnnexationLots(box))
                    {
                        if(!Land.Overlaps(part,lot.shape))continue;
                        properties++;
                        if(lot.farm!=0)farms.Add(lot.farm);
                    }
                    string side=Math.Abs(f.dz)>=Math.Abs(f.dx)?(f.dz>0?"East":"West"):(f.dx>0?"South":"North");
                    proposals.Add(new AnnexParcel{
                        name=side+(farms.Count>0?" farm":f.road?" road":" lots"),
                        points=Land.Rings(part)[0].points,properties=properties,farms=farms.Count,
                        // Gross planning estimate, including space for local streets.
                        homes=(int)Math.Floor(Land.Acres(part)*4*free/samples)});
                    var test=proposals.ToArray();
                    int bit=1<<(test.Length-1);
                    if(!TryAnnexationOutline(town,test,bit,out _,out _)||
                        bit>1&&!TryAnnexationOutline(town,test,bit*2-1,out _,out _))
                    {
                        proposals.RemoveAt(test.Length-1);
                        continue;
                    }
                    taken.AddRange(part);
                    break;
                }
            }
            return proposals.ToArray();

            bool Usable(MapPoint p)
            {
                if(!Dry(p,wet))return false;
                float h=map.GroundHeight(p);
                if(wet==null&&map.WaterAt(p.X,p.Z,out float level)!=0&&h<level)return false;
                return Math.Abs(map.GroundHeight(new MapPoint(p.X+16,p.Z))-h)<3.2f&&
                    Math.Abs(map.GroundHeight(new MapPoint(p.X,p.Z+16))-h)<3.2f;
            }
        }

        IEnumerable<(Paths64 shape,MapPoint center,int farm)> AnnexationLots(FarmBounds b)
        {
            foreach(var farm in map.Farms.AnnexationYards(b))
                yield return (Land.Yard(farm.Home),farm.Home,farm.Id);
            foreach(var plot in map.Farms.PlotsIn(b.Left,b.Bottom,b.Right,b.Top))
                yield return (plot.Paths,plot.Center,plot.Owner.Id);
            foreach(var claim in ClaimsIn(b))
                yield return (claim.Shape,claim.Home.Point,0);
        }

        internal static Paths64 MunicipalShape(JurisdictionMap.Area area)
        {
            var points=new FarmVertex[area.Perimeter.Count-1];
            for(int i=0;i<points.Length;i++)points[i]=new FarmVertex(area.Perimeter[i]);
            return new Paths64{Land.Path(points)};
        }

        Paths64 CompetingCities(Town town,FarmBounds bounds)
        {
            var blocked=new Paths64();
            foreach(var area in map.Jurisdictions.Areas)
            {
                if(!area.IsCity||area.Id==town.Limits.Id||area.minX>bounds.Right||area.maxX<bounds.Left||
                    area.minZ>bounds.Top||area.maxZ<bounds.Bottom)continue;
                blocked.AddRange(MunicipalShape(area));
            }
            return blocked;
        }

        internal bool TryAnnexationOutline(Town town,AnnexParcel[] parcels,int mask,
            out FarmVertex[] outline,out string error)
        {
            outline=null;
            error="Select one or more proposed parcels.";
            if(parcels==null||parcels.Length is <1 or >6||mask<=0||mask>=(1<<parcels.Length))return false;
            var city=MunicipalShape(town.Limits);
            var selected=new Paths64();
            for(int i=0;i<parcels.Length;i++)
            {
                if((mask&(1<<i))==0)continue;
                var points=parcels[i]?.points;
                error="A proposal has an invalid boundary.";
                if(!ValidMunicipalPolygon(points,1024,map.ExtentMetres))return false;
                var part=new Paths64{Land.Path(points)};
                // A neighbor may have grown while the request was deferred.
                error="That land is already inside another municipality.";
                var blocked=CompetingCities(town,Land.Bounds(part));
                if(blocked.Count>0&&Land.Overlaps(part,blocked))return false;
                error="The proposed parcels overlap.";
                if(selected.Count>0&&Land.Overlaps(selected,part))return false;
                selected.AddRange(part);
            }

            error="Choose parcels that connect to the city without enclosing a gap.";
            // Projections along sloping edges round to the nearest centimeter.
            // Put those same vertices on the baseline to avoid hairline gaps.
            var baseline=SplitAtFrontages(city[0],selected);
            var merged=Clipper.Union(new Paths64{baseline},selected,FillRule.NonZero);
            if(merged.Count!=1||merged[0].Count>4096||
                Math.Abs(Clipper.Area(merged)-Clipper.Area(baseline)-Clipper.Area(selected))>Land.Units*Land.Units)return false;
            var ring=Land.Rings(merged)[0].points;
            if(!ValidMunicipalPolygon(ring,4096,map.ExtentMetres)||!ContainsPrevious(town.Limits,ring))return false;
            outline=ring;
            error=null;
            return true;
        }

        static Path64 SplitAtFrontages(Path64 city,Paths64 additions)
        {
            var result=new Path64();
            var splits=new List<(double distance,Point64 point)>();
            for(int i=0;i<city.Count;i++)
            {
                var a=city[i];var b=city[(i+1)%city.Count];
                result.Add(a);
                double x=b.X-a.X,y=b.Y-a.Y,length=x*x+y*y;
                splits.Clear();
                foreach(var part in additions)
                foreach(var p in part)
                {
                    double dx=p.X-a.X,dy=p.Y-a.Y,along=dx*x+dy*y;
                    if(along<=0||along>=length)continue;
                    double cross=x*dy-y*dx;
                    if(cross*cross<=2*length)splits.Add((along,p));
                }
                splits.Sort((p,q)=>p.distance.CompareTo(q.distance));
                foreach(var split in splits)if(result[^1]!=split.point)result.Add(split.point);
            }
            return result;
        }

        // Same validation for a proposal, an approved perimeter and a restored
        // save. Test in the exact fixed-point space used to merge the parcels.
        internal static bool ValidMunicipalPolygon(FarmVertex[] points,int max,double extent=TerrainMap.Extent)
        {
            if(points==null||points.Length<3||points.Length>max)return false;
            foreach(var p in points)if(!ValidPoint(p.Point,extent))return false;
            var path=Land.Path(points);
            if(Clipper.Area(path)<Land.Units*Land.Units||new HashSet<Point64>(path).Count!=path.Count)return false;
            var edges=new (long start,int edge)[path.Count];
            for(int i=0;i<path.Count;i++)edges[i]=(Math.Min(path[i].X,path[(i+1)%path.Count].X),i);
            Array.Sort(edges);
            for(int s=0;s<edges.Length;s++)
            {
                int i=edges[s].edge;
                var a=path[i];var b=path[(i+1)%path.Count];
                for(int t=s+1;t<edges.Length&&edges[t].start<=Math.Max(a.X,b.X);t++)
                {
                    int j=edges[t].edge;
                    if(Math.Abs(i-j)==1||Math.Abs(i-j)==path.Count-1)continue;
                    var c=path[j];var d=path[(j+1)%path.Count];
                    if(Math.Max(a.Y,b.Y)<Math.Min(c.Y,d.Y)||Math.Max(c.Y,d.Y)<Math.Min(a.Y,b.Y))continue;
                    if(Side(a,b,c)*Side(a,b,d)<=0&&Side(c,d,a)*Side(c,d,b)<=0)return false;
                }
            }
            return true;
            static int Side(Point64 a,Point64 b,Point64 c)=>
                Math.Sign((b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X));
        }
    }
}
