using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using static ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    // Cached map-space geometry. A horizontal sweep gives disjoint trapezoids
    // even for curved blocks, concave lots and interior holes.
    internal sealed class BlockDisplay
    {
        internal sealed class Shape
        {
            internal readonly Paths64 Rings;
            internal readonly List<MapPoint> Fill=new();
            internal Shape(Paths64 paths)
            {
                Rings=paths;
                // Draw triangles as quads with a repeated vertex. This avoids scanning
                // every edge at every vertex height for large disconnected land areas.
                if(Clipper.Triangulate(paths,out var triangles,useDelaunay:false)==TriangulateResult.success)
                {
                    foreach(var triangle in triangles)
                    {
                        foreach(var point in triangle)Fill.Add(new MapPoint(point.X/Units,point.Y/Units));
                        Fill.Add(Fill[^1]);
                    }
                    return;
                }
                var levels=new SortedSet<long>();
                foreach(var path in paths)foreach(var p in path)levels.Add(p.Y);
                var cuts=new List<(double low,double high)>();
                long? previous=null;
                foreach(long top in levels)
                {
                    long bottom=previous??top;
                    previous=top;
                    if(bottom==top)continue;
                    cuts.Clear();
                    foreach(var path in paths)
                    for(int i=0,j=path.Count-1;i<path.Count;j=i++)
                    {
                        var a=path[j];var b=path[i];
                        if(Math.Min(a.Y,b.Y)>bottom||Math.Max(a.Y,b.Y)<top)continue;
                        double dx=(double)(b.X-a.X)/(b.Y-a.Y);
                        cuts.Add((a.X+dx*(bottom-a.Y),a.X+dx*(top-a.Y)));
                    }
                    cuts.Sort((a,b)=>(a.low+a.high).CompareTo(b.low+b.high));
                    for(int i=1;i<cuts.Count;i+=2)
                    {
                        var left=cuts[i-1];var right=cuts[i];
                        Fill.Add(new MapPoint(left.low/Units,bottom/Units));
                        Fill.Add(new MapPoint(right.low/Units,bottom/Units));
                        Fill.Add(new MapPoint(right.high/Units,top/Units));
                        Fill.Add(new MapPoint(left.high/Units,top/Units));
                    }
                }
            }
        }

        internal sealed class Lot
        {
            internal Shape Plot;
            internal TownHome Home;
            internal readonly RuralProperty Rural;
            int connectedLanes;
            internal bool Connected(int index)=>(connectedLanes&(1<<index))!=0;
            internal bool Proposed,Access,InvalidShape,RoadOverlap,PropertyOverlap;
            internal bool Invalid=>InvalidShape||RoadOverlap||PropertyOverlap;
            internal int Compliance;
            internal double Area;

            internal Lot(TerrainMap map,TownSimulation.Claim claim):this(map,claim.Home,claim.Shape,false,claim.Rural){}

            internal Lot(TerrainMap map,TownHome home,Paths64 paths,bool proposed,RuralProperty rural=null)
            {
                Proposed=proposed;Home=home;Plot=new Shape(paths);Rural=rural;
                Area=Acres(paths);
                var parcel=home.parcel;
                var city=map.Jurisdictions.CityAt(home.Point);
                Compliance=2;
                if(city!=null)
                {
                    var target=TownSimulation.AcreRange(city.SettlementPhase(parcel?.Access??home.Point));
                    Compliance=Area<target.x?-1:Area>target.y?1:0;
                }
                InvalidShape=Area<.02||!Contains(paths,home.Point)||!HasWorkingWidth(paths,3);
                if(parcel==null||!map.Roads.Roads.TryGetValue(parcel.roadId,out var road))return;
                if(rural!=null)
                {
                    // A rear lot can turn after the access strip. Test the surveyed
                    // width of every drive but count the shared property only once.
                    Access=true;
                    for(int i=0;i<rural.homes.Length;i++)
                    {
                        var dwelling=rural.homes[i];
                        var lane=rural.lanes[i];
                        if(!Contains(paths,dwelling.Point))InvalidShape=true;
                        var entry=lane.points[0].Point;
                        var nearest=road.Nearest(entry).Point;
                        double dx=nearest.X-entry.X,dz=nearest.Z-entry.Z;
                        if(dwelling.parcel.roadId==parcel.roadId&&dx*dx+dz*dz<=1&&
                            TownSimulation.ContainsRuralLane(paths,lane))connectedLanes|=1<<i;
                        else Access=false;
                    }
                }
                else
                {
                    var p=road.Nearest(parcel.Access).Point;
                    double dx=p.X-parcel.accessX,dz=p.Z-parcel.accessZ;
                    Access=dx*dx+dz*dz<=1;
                    // Check the driveway up to the right of way, not across the sidewalk.
                    double length=Math.Sqrt(Math.Pow(home.x-p.X,2)+Math.Pow(home.z-p.Z,2));
                    double margin=road.Profile.HalfWidth+(road.Profile.Ditches?2.5:1)+.6;
                    for(double distance=margin;Access&&distance<length;distance+=2)
                        Access=Contains(paths,new MapPoint(p.X+(home.x-p.X)*distance/length,p.Z+(home.z-p.Z)*distance/length));
                }
                var bounds=Bounds(paths);
                foreach(var street in map.Roads.PathsNear(bounds.Center,Math.Max(bounds.Width,bounds.Height)*.5+35))
                    if(Overlaps(paths,Road(street))){RoadOverlap=true;break;}
            }
        }

        internal Shape Land,Free,Farmed;
        internal readonly List<Shape> Isolated=new();
        internal readonly List<Lot> Lots=new();
        internal readonly int Revision;
        internal int Built,Issues,Missing,OutsideTarget,InvalidShapes,RoadOverlaps,PropertyOverlaps;
        internal double Used,Reserved,Available,Blocked;

        internal BlockDisplay(TownSimulation.Block block)=>Revision=block.Revision;

        internal IEnumerable<byte> Build(TerrainMap map,TownSimulation.Block block)
        {
            var face=block.Face;
            Land=new Shape(face.Land);
            if(face.Box.Width>5000||face.Box.Height>5000)yield break;
            yield return 0;
            var occupied=new Paths64();
            map.Farms.CollectTownBlockers(face.Box,occupied);
            Farmed=new Shape(Clipper.Intersect(face.Land,occupied,FillRule.NonZero));
            Used=Acres(Farmed.Rings);
            var claims=new List<TownSimulation.Claim>();
            foreach(var claim in map.Towns.ClaimsIn(face.Box))
                if(face.Contains(claim.Home.Point))claims.Add(claim);
            foreach(var claim in claims)
            {
                yield return 0;
                Add(new Lot(map,claim));Built++;
            }
            // A utilization preview can be built before the planner has a complete reservation set.
            if(block.Ready)foreach(var item in block.Lots.ToArray())
            {
                yield return 0;
                Add(new Lot(map,item.home,Paths(item.home.parcel.boundary),true));
            }

            var free=new Paths64();
            var accessBand=Clipper.InflatePaths(face.Land,-2*Units,JoinType.Miter,EndType.Polygon);
            var approaches=new Dictionary<RoadNetwork.Path,Paths64>();
            foreach(var part in Parts(ClipType.Difference,face.Land,occupied))
            {
                yield return 0;
                if(Acres(part)<.0001)continue;
                // Contact with the *block perimeter* is required. A fence shared
                // only with neighboring lots gives no public access.
                bool reachable=false;
                if(HasWorkingWidth(part,3)&&Acres(Clipper.Difference(part,accessBand,FillRule.NonZero))>.002)
                    foreach(var e in face.Edges)
                    {
                        if(e.Street.Road.type is RoadType.Interstate or RoadType.RegionalHighway or RoadType.DividedHighway)continue;
                        if(!approaches.TryGetValue(e.Street,out var near))
                            approaches[e.Street]=near=Clipper.InflatePaths(Road(e.Street),1.5*Units,JoinType.Miter,EndType.Polygon);
                        if(Acres(Clipper.Intersect(part,near,FillRule.NonZero))>.0018){reachable=true;break;}
                    }
                if(reachable){free.AddRange(part);Available+=Acres(part);}
                else{Isolated.Add(new Shape(part));Blocked+=Acres(part);}
            }
            Free=new Shape(free);
            foreach(var lot in Lots)
            {
                if(lot.Invalid)Issues++;
                if(lot.InvalidShape)InvalidShapes++;
                if(lot.RoadOverlap)RoadOverlaps++;
                if(lot.PropertyOverlap)PropertyOverlaps++;
            }

            void Add(Lot lot)
            {
                var paths=lot.Plot.Rings;
                if(Overlaps(paths,occupied))
                {
                    lot.PropertyOverlap=true;
                    foreach(var other in Lots)if(Overlaps(paths,other.Plot.Rings))other.PropertyOverlap=true;
                }
                occupied.AddRange(paths);Lots.Add(lot);
                if(lot.Proposed)Reserved+=lot.Area;else Used+=lot.Area;
                if(!lot.Access)Missing++;
                if(Math.Abs(lot.Compliance)==1)OutsideTarget++;
            }
        }
    }
}
