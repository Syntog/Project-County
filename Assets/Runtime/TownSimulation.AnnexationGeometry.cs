using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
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
            var choices=new List<AnnexParcel>();
            foreach(var option in AnnexationOptions(town,wet,null))
                if(option.parcel!=null)choices.Add(option.parcel);
            return choices.ToArray();
        }

        // At a player's request display up to six independent choices. Under
        // growth pressure consider one compact addition at a time. Null steps
        // give the scheduler a chance to pause long boundary walks.
        IEnumerable<(AnnexParcel parcel,FarmVertex[] outline,int next)> AnnexationOptions(
            Town town,Func<MapPoint,bool> wet,HashSet<int> served)
        {
            var city=MunicipalShape(town.Limits);
            var edge=city[0];
            bool growth=served!=null;
            // Once the city is filling entire blocks, look for enough depth
            // to fit a return street and its two rows of lots in one addition.
            // The compactness, land and access tests still apply to the result.
            double widthTarget=growth?300:200;
            if(growth&&town.homes.Count>=100)
                widthTarget+=Math.Min(150,Math.Sqrt(town.Development.remaining)*34);
            var fronts=new List<(double score,int order,MapPoint start,double dx,double dz,double width,bool road)>();
            for(int i=0;i<edge.Count;i++)
            {
                if(i%8==7)yield return default;
                var a=edge[i];var b=edge[(i+1)%edge.Count];
                double dx=(b.X-a.X)/Land.Units,dz=(b.Y-a.Y)/Land.Units;
                double length=Math.Sqrt(dx*dx+dz*dz);
                if(length<36)continue;
                dx/=length;dz/=length;
                int count=Math.Min(64,Math.Max(1,(int)Math.Round(length/widthTarget)));
                double width=length/count;
                // Surveyed cities use 32-48 short chords around a gently
                // rounded perimeter. Their vertices are not property lines.
                // Carry a neighborhood across shallow bends, stopping at a
                // real corner. Clip the back of the strip to the old boundary.
                double left=0,right=0;
                if(growth&&count==1&&width<widthTarget)
                {
                    if(Continues(edge[(i+edge.Count-1)%edge.Count],a))left=(widthTarget-width)*.5;
                    if(Continues(b,edge[(i+2)%edge.Count]))right=(widthTarget-width)*.5;
                }
                bool Continues(Point64 from,Point64 to)
                {
                    double x=to.X-from.X,z=to.Y-from.Y;
                    return x*dx+z*dz>.78*Math.Sqrt(x*x+z*z);
                }
                for(int j=0;j<count;j++)
                {
                    if(j%8==7)yield return default;
                    double along=width*(j+.5)+(right-left)*.5;
                    var p=new MapPoint(a.X/Land.Units+dx*along,a.Y/Land.Units+dz*along);
                    // MunicipalShape is counterclockwise. Its right hand side is outside.
                    var probe=new MapPoint(p.X+dz*110,p.Z-dx*110);
                    if(!ValidPoint(probe))continue;
                    double access=0,approach=0;
                    foreach(var road in map.Roads.PathsNear(growth?p:probe,growth?235:190))
                    {
                        if(!HasFrontage(road)&&!road.Structured)continue;
                        var hit=road.Nearest(probe);
                        double distance=Math.Sqrt(DistanceSquared(probe,hit.Point));
                        access=Math.Max(access,190-distance);
                        if(growth&&served.Contains(road.Road.id)&&HasFrontage(road))
                            approach=Math.Max(approach,235-Math.Sqrt(DistanceSquared(p,road.Nearest(p).Point)));
                    }
                    if(growth&&approach<=0)continue;
                    double radius=Math.Sqrt(DistanceSquared(p,town.Center));
                    double score=access+(growth?approach-radius*.18:
                        (map.Farms.NearFarmhouse(probe,150)?100:0)-radius*.01);
                    if(growth)
                    {
                        // Prefer filling a notch to stretching a corridor farther
                        // from the built-up area each time a through road wins.
                        double span=width*.5+25;
                        if(town.Limits.Contains(new MapPoint(probe.X+dx*span,probe.Z+dz*span)))score+=100;
                        if(town.Limits.Contains(new MapPoint(probe.X-dx*span,probe.Z-dz*span)))score+=100;
                    }
                    fronts.Add((score,fronts.Count,p,dx,dz,Math.Min(growth?widthTarget*1.2:250,width+left+right),access>65));
                }
            }
            fronts.Sort((a,b)=>a.score==b.score?a.order.CompareTo(b.order):b.score.CompareTo(a.score));

            var proposals=new List<AnnexParcel>(6);
            var taken=new Paths64(city);
            var world=Land.Box(new FarmBounds(0,0,map.ExtentMetres,map.ExtentMetres));
            // Rotate past previously examined fronts when none of the most
            // promising ones had buildable access. Manual requests stay stable.
            int start=growth&&fronts.Count>0?town.policy.frontier%fronts.Count:0;
            for(int i=0;i<fronts.Count;i++)
            {
                yield return default;
                var f=fronts[(start+i)%fronts.Count];
                if(proposals.Count>=6)break;
                MapPoint At(double along,double depth)=>new(f.start.X+f.dx*along+f.dz*depth,
                    f.start.Z+f.dz*along-f.dx*depth);
                double half=f.width*.5;
                // Stop short of a lake or ridge. A road or a bridge can still
                // lead to usable frontage on the far bank.
                int depth=0;
                int limit=growth?Math.Min((int)(widthTarget*.8),Math.Max(120,(int)f.width)):f.road?320:240;
                for(int reach=20;reach<=limit;reach+=40)
                {
                    if(Usable(At(0,reach))||Usable(At(half*.6,reach))||Usable(At(-half*.6,reach)))
                        depth=reach+20;
                    else if(!f.road)break;
                }
                if(depth<100)continue;
                double back=growth?-54:-4;
                var seed=new Paths64{Land.Path(new[]{
                    new FarmVertex(At(-half,back)),new FarmVertex(At(-half,depth)),
                    new FarmVertex(At(half,depth)),new FarmVertex(At(half,back))})};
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
                    var parcel=new AnnexParcel{
                        name=side+(farms.Count>0?" farm":f.road?" road":" lots"),
                        points=Land.Rings(part)[0].points,properties=properties,farms=farms.Count,
                        // Gross planning estimate, including space for local streets.
                        homes=(int)Math.Floor(Land.Acres(part)*4*free/samples)};
                    proposals.Add(parcel);
                    var test=proposals.ToArray();
                    int bit=1<<(test.Length-1);
                    if(!TryAnnexationOutline(town,test,bit,out var outline,out _)||
                        bit>1&&!TryAnnexationOutline(town,test,bit*2-1,out _,out _))
                    {
                        proposals.RemoveAt(test.Length-1);
                        continue;
                    }
                    if(growth)
                    {
                        proposals.Clear();
                        // Count only *new* perimeter. A long strip filling a
                        // recess can shorten the border and is worth keeping.
                        if(!CompactAddition(town.Limits,outline,part))continue;
                    }
                    else taken.AddRange(part);
                    yield return (parcel,outline,(start+i+1)%fronts.Count);
                    break;
                }
            }

            bool Usable(MapPoint p)
            {
                if(!Dry(p,wet))return false;
                // Even a level, dry field can be outside the buildable
                // drainage range. Only apply this to automatic expansion.
                if(growth&&map.World?.Survey is { } atlas&&atlas.Drainage(atlas.Index(p.X,p.Z))<.2f)return false;
                float h=map.GroundHeight(p);
                if(wet==null&&map.WaterAt(p.X,p.Z,out float level)!=0&&h<level)return false;
                return Math.Abs(map.GroundHeight(new MapPoint(p.X+16,p.Z))-h)<3.2f&&
                    Math.Abs(map.GroundHeight(new MapPoint(p.X,p.Z+16))-h)<3.2f;
            }
        }

        static bool CompactAddition(JurisdictionMap.Area previous,FarmVertex[] outline,Paths64 addition)
        {
            double perimeter=0;
            for(int i=0;i<outline.Length;i++)
                perimeter+=Math.Sqrt(DistanceSquared(outline[i].Point,outline[(i+1)%outline.Length].Point));
            for(int i=1;i<previous.Perimeter.Count;i++)
                perimeter-=Math.Sqrt(DistanceSquared(previous.Perimeter[i-1],previous.Perimeter[i]));
            // A square on a straight border adds twice its side length. Reject
            // deep, narrow projections even after clipping around occupied lots.
            return perimeter<=2.6*Math.Sqrt(Math.Abs(Clipper.Area(addition)))/Land.Units;
        }

        sealed class AnnexationAccess
        {
            internal bool Served;
            internal int Lots;
            internal PlannedStreet Street;
        }

        // An empty field beside a line on the map is insufficient. Try actual
        // frontage first, then a buildable extension from an occupied street.
        // No trial road or parcel enters the live network during this survey.
        IEnumerable<byte> FindAnnexationAccess(Town town,JurisdictionMap.Area expanded,Paths64 added,
            HashSet<int> served,AnnexationAccess proof,Func<MapPoint,bool> wet)
        {
            var box=Land.Bounds(added);
            var center=box.Center;
            var streets=NearbyStreets(center,Math.Max(box.Width,box.Height)*.5+230);
            streets.RemoveAll(p=>!HasFrontage(p)||!served.Contains(p.Road.id));
            var fronts=new BlockFrontages(this,town);
            foreach(var path in streets)
            {
                yield return 0;
                if(!box.Overlaps(new FarmBounds(path.Area.MinX*TerrainMap.Spacing,path.Area.MinZ*TerrainMap.Spacing,
                    path.Area.MaxX*TerrainMap.Spacing,path.Area.MaxZ*TerrainMap.Spacing)))continue;
                foreach(var step in Probe(path,path.Road.id,2))yield return step;
                if(proof.Served)yield break;
            }
            int attempts=0;
            foreach(var path in streets)
            {
                var at=path.Nearest(center);
                bool end=at.Distance<1||at.Distance>path.Length-1;
                // A served street can run just past the current boundary.
                // Its open end can anchor an extension if this proposal
                // includes it. TryStreet checks the entire new road against
                // the expanded limits, riverbanks and existing properties.
                if(!town.Limits.Contains(at.Point)&&
                    !(end&&OpenTip(path,at.Distance)&&Land.Contains(added,at.Point)))continue;
                if(!Dry(at.Point,wet)||town.EconomicGrowth&&Appeal(town.Employers,at.Point,path.Road.id)<1||
                    path.Road.turnaround&&at.Distance>path.Length-2*RoadNetwork.TurnaroundRadius)continue;
                var toward=Axis(at.Point,center);
                var along=at.Distance<1?-at.Direction:at.Direction;
                bool forward=end&&Vector2.Dot(along,toward)>.72f;
                var side=new Vector2(-along.y,along.x);
                var direction=forward?along:Vector2.Dot(side,toward)>0?side:-side;
                var type=forward&&Major(path.Road.type)?Role(path):
                    Role(path)==RoadType.Arterial?RoadType.Collector:RoadType.LocalStreet;
                float distance=(float)Math.Sqrt(DistanceSquared(at.Point,center));
                foreach(float offset in new[]{72f,8f,-40f})
                {
                    var target=Move(at.Point,direction,Math.Clamp(distance+offset,85,320));
                    if(!Land.Contains(added,target))continue;
                    if(++attempts>8)yield break;
                    yield return 0;
                    var request=PlannedStreet.Surveyed(at.Point,target,null,type);
                    if(type==RoadType.Arterial)
                    {
                        request.type=RoadType.Collector;
                        request.stagedArterial=true;
                    }
                    if(!TryStreet(request,expanded,wet,out var street)||street.Road.startRoadId!=path.Road.id||
                        street.Road.startRoadId==street.Road.endRoadId||!Land.Contains(added,street.Road.End)||
                        street.GradePercent>street.Profile.RecommendedGrade+1||
                        !map.Roads.HasStreetRoom(street,48)||!FitsJunctions(street)||LeavesGap(street)||
                        Major(type)&&!ReservationFree(street.Road.Start,street.Road.End,ReservedWidth(type),true))continue;
                    var plan=PlannedStreet.From(street,"Extend a city street to surveyed frontage",0);
                    if(type==RoadType.Arterial){plan.type=type;plan.width=ReservedWidth(type);}
                    if(DisplacesCorridor(town,plan))continue;
                    int minimum=TownGrowthRules.Current.tuning.version_one.minimum_street_sites;
                    foreach(var step in Probe(street,path.Road.id,minimum))yield return step;
                    if(!proof.Served)continue;
                    // Keep the ID outside the range used by active survey
                    // projects, including after the next neighborhood survey.
                    plan.project=MaxPlanLines;
                    proof.Street=plan;
                    yield break;
                }
            }

            IEnumerable<byte> Probe(RoadNetwork.Path road,int access,int required)
            {
                var lots=new List<TownHome>();
                float previous=-100;
                int tested=0;
                // SurveyStreet mixes the segment ID into its first driveway
                // offset. Match the expected opening even on this trial road.
                uint seed=town.LayoutSeed;
                if(road.Road.id==0)seed^=(uint)map.Roads.NextId;
                foreach(var site in LotSites(road,expanded,center,seed,Math.Max(box.Width,box.Height)))
                {
                    if(!box.Contains(site.Edge)||!Land.Contains(added,site.Edge)||
                        fronts.Covers(road,site.Side,site.Travel)||!Dry(site.Edge,wet))continue;
                    if(map.ManualRoadsOnly&&OwnsPoint(road.At(site.Travel).Offset(site.Side*(FrontOffset(road)+6))))continue;
                    if(site.Travel!=previous&&site.Travel-previous<12)continue;
                    previous=site.Travel;
                    if(++tested>32)yield break;
                    yield return 0;
                    if(!FitHome(site,expanded,wet,lots,out var home)||!Land.Contains(added,home.Point)||
                        town.EconomicGrowth&&Appeal(town.Employers,home.Point,access)<1||
                        map.IsProcedural&&!map.Suitability.HousingAt(home.x,home.z).Buildable||
                        map.IsProcedural&&!ValidatePrepared(site,home,wet)||
                        fronts.Overlaps(home.parcel))continue;
                    lots.Add(home);
                    if(lots.Count<required)continue;
                    proof.Served=true;
                    proof.Lots=lots.Count;
                    if(town.homes.Count<100||lots.Count>=5)yield break;
                }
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

        // Preview and host approval use the same centimeter grid as automatic
        // annexation. A drawn shape may extend inside town for easy attachment.
        internal bool TryManualExpansion(Town town,FarmVertex[] points,out FarmVertex[] outline,out string error)
        {
            outline=null;
            error="Select a developed city.";
            if(town==null||!towns.TryGetValue(town.Id,out var current)||current!=town)return false;
            error="Draw a boundary with 3 to 64 corners.";
            if(points==null||points.Length is <3 or >64)return false;
            error="Keep the shape on the map, with no crossed edges or repeated corners.";
            if(!ValidMunicipalPolygon(points,64,map.ExtentMetres))return false;
            var city=MunicipalShape(town.Limits);
            var drawn=new Paths64{Land.Path(points)};
            error="Include land outside the existing city limits.";
            if(Clipper.Difference(drawn,city,FillRule.NonZero).Count==0)return false;

            var baseline=SplitAtFrontages(city[0],drawn);
            var merged=Clipper.Union(new Paths64{baseline},drawn,FillRule.NonZero);
            error="Overlap the city or share an edge, without leaving an enclosed gap.";
            if(merged.Count!=1||merged[0].Count>4096)return false;
            var ring=Land.Rings(merged)[0].points;
            if(!ValidMunicipalPolygon(ring,4096,map.ExtentMetres)||!ContainsPrevious(town.Limits,ring))return false;
            error="The new boundary would overlap another city.";
            var neighbors=CompetingCities(town,Land.Bounds(merged));
            if(neighbors.Count>0&&Clipper.Intersect(merged,neighbors,FillRule.NonZero).Count!=0)return false;
            outline=ring;
            error=null;
            return true;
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
