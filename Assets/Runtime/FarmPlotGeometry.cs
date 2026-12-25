using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    [Serializable]
    public struct FarmVertex
    {
        public double x,z;
        public FarmVertex(double x,double z){this.x=x;this.z=z;}
        public FarmVertex(MapPoint point):this(point.X,point.Z){}
        public MapPoint Point=>new(x,z);
    }

    [Serializable]
    public sealed class FarmRing
    {
        public FarmVertex[] points;
    }

    public enum FarmLand { Wheat, Woodland, Verge, Pasture, Orchard }

    [Serializable]
    public sealed class FarmParcel
    {
        public int id;
        public FarmLand land;
        public float rowAngle;
        public FarmRing[] rings;
    }

    internal readonly struct FarmBounds
    {
        public readonly double Left,Bottom,Right,Top;
        public FarmBounds(double left,double bottom,double right,double top)
        {Left=left;Bottom=bottom;Right=right;Top=top;}
        public double Width=>Right-Left;
        public double Height=>Top-Bottom;
        public MapPoint Center=>new((Left+Right)*.5,(Bottom+Top)*.5);
        public bool Overlaps(FarmBounds other)=>Left<=other.Right&&Right>=other.Left&&Bottom<=other.Top&&Top>=other.Bottom;
        public bool Contains(MapPoint p)=>p.X>=Left&&p.X<=Right&&p.Z>=Bottom&&p.Z<=Top;
        public FarmBounds Expanded(double padding)=>new(Left-padding,Bottom-padding,Right+padding,Top+padding);
        public TerrainMap.SampleArea Samples=>new((int)Math.Floor(Left/TerrainMap.Spacing),(int)Math.Floor(Bottom/TerrainMap.Spacing),
            (int)Math.Ceiling(Right/TerrainMap.Spacing),(int)Math.Ceiling(Top/TerrainMap.Spacing));
    }

    internal static class FarmPlotGeometry
    {
        // Centimeter precision keeps clipping predictable across platforms and saves.
        public const double Units=100;
        const double AcresPerUnit=1d/(Units*Units*4046.8564224);

        static Point64 Point(double x,double z)=>new((long)Math.Round(x*Units),(long)Math.Round(z*Units));
        public static FarmBounds Bounds(Paths64 paths)
        {
            Rect64 box=Clipper.GetBounds(paths);
            return new FarmBounds(box.left/Units,box.top/Units,box.right/Units,box.bottom/Units);
        }
        public static double Acres(Paths64 paths)=>Math.Abs(Clipper.Area(paths))*AcresPerUnit;

        public static Path64 Path(IEnumerable<FarmVertex> vertices,bool outer=true)
        {
            var path=new Path64();
            foreach(var p in vertices)path.Add(Point(p.x,p.z));
            if(Clipper.IsPositive(path)!=outer)path.Reverse();
            return path;
        }

        public static Paths64 Paths(FarmRing[] rings)
        {
            var paths=new Paths64();
            for(int i=0;i<rings.Length;i++)paths.Add(Path(rings[i].points,i==0));
            return paths;
        }

        public static Paths64 OrientedPaths(FarmRing[] rings)
        {
            var result=new Paths64(rings.Length);
            foreach(var ring in rings)
            {
                var path=new Path64(ring.points.Length);
                foreach(var v in ring.points)path.Add(Point(v.x,v.z));
                result.Add(path);
            }
            return result;
        }

        public static FarmRing[] Rings(Paths64 paths)
        {
            var rings=new FarmRing[paths.Count];
            for(int i=0;i<paths.Count;i++)
            {
                var path=paths[i];
                var vertices=new FarmVertex[path.Count];
                for(int j=0;j<vertices.Length;j++)vertices[j]=new FarmVertex(path[j].X/Units,path[j].Y/Units);
                rings[i]=new FarmRing{points=vertices};
            }
            return rings;
        }

        public static Paths64 Box(FarmBounds b)=>new(){Path(new[]{new FarmVertex(b.Left,b.Bottom),
            new FarmVertex(b.Right,b.Bottom),new FarmVertex(b.Right,b.Top),new FarmVertex(b.Left,b.Top)})};

        public static Paths64 Yard(MapPoint point)=>
            Box(new FarmBounds(point.X,point.Z,point.X,point.Z).Expanded(FarmSimulation.YardHalf));

        public static Paths64 Homestead(MapPoint home,Vector2 along,Vector2 towardRoad,double wideSide=27)
        {
            var left=Move(home,along,-27);
            var right=Move(home,along,wideSide);
            return new Paths64{Path(new[]{
                new FarmVertex(Move(left,towardRoad,-26)),new FarmVertex(Move(right,towardRoad,-26)),
                new FarmVertex(Move(right,towardRoad,66)),new FarmVertex(Move(left,towardRoad,66))})};
        }

        public static Paths64 Road(RoadNetwork.Path path)
        {
            if(path.ParcelCorridor!=null)return path.ParcelCorridor;
            // Buried pavement only reserves land at its approaches.
            if(path.Road.structure==RoadStructure.Tunnel)
            {
                var ends=new Paths64{new Path64(),new Path64()};
                foreach(var station in path.Stations)
                {
                    if(station.Distance<=path.SpanStart+.01f)ends[0].Add(Point(station.Point.X,station.Point.Z));
                    if(station.Distance>=path.SpanEnd-.01f)ends[1].Add(Point(station.Point.X,station.Point.Z));
                }
                return path.ParcelCorridor=Clipper.InflatePaths(ends,(path.Profile.HalfWidth+2.5)*Units,
                    JoinType.Round,EndType.Butt,2,Units*.15);
            }
            var points=new Path64(path.Stations.Length);
            foreach(var station in path.Stations)points.Add(Point(station.Point.X,station.Point.Z));
            var corridor=Clipper.InflatePaths(new Paths64{points},(path.LandHalfWidth+(path.Profile.Ditches?2.5:1))*Units,
                JoinType.Round,EndType.Butt,2,Units*.15);
            if(path.Road.turnaround)
            {
                // Circumscribe the sidewalk plus the normal one-metre verge.
                var center=path.Stations[^1].Point;
                const int count=48;
                double radius=(RoadNetwork.TurnaroundRadius+1.01)/Math.Cos(Math.PI/count);
                var circle=new Path64(count);
                for(int i=0;i<count;i++)
                {
                    double a=i*2*Math.PI/count;
                    circle.Add(Point(center.X+radius*Math.Cos(a),center.Z+radius*Math.Sin(a)));
                }
                corridor.Add(circle);
                corridor=Clipper.Union(corridor,FillRule.NonZero);
            }
            return path.ParcelCorridor=corridor;
        }

        public static bool Contains(Paths64 paths,MapPoint point)
        {
            Point64 p=Point(point.X,point.Z);
            foreach(var ring in paths)
            {
                var hit=Clipper.PointInPolygon(p,ring);
                if(hit==PointInPolygonResult.IsOn)return true;
                if(hit==PointInPolygonResult.IsInside)return ContainsInterior(paths,p);
            }
            return false;
        }

        static bool ContainsInterior(Paths64 paths,Point64 point)
        {
            bool inside=false;
            foreach(var ring in paths)
                if(Clipper.PointInPolygon(point,ring)==PointInPolygonResult.IsInside)inside=!inside;
            return inside;
        }

        public static MapPoint Interior(Paths64 paths)
        {
            FarmBounds b=Bounds(paths);
            if(Contains(paths,b.Center))return b.Center;
            for(int z=1;z<=9;z++)
            for(int x=1;x<=9;x++)
            {
                var p=new MapPoint(b.Left+b.Width*x/10,b.Bottom+b.Height*z/10);
                if(Contains(paths,p))return p;
            }
            var vertex=paths[0][0];
            return new MapPoint(vertex.X/Units,vertex.Y/Units);
        }

        public static List<Paths64> Parts(ClipType operation,Paths64 subject,Paths64 clip=null)
        {
            var tree=new PolyTree64();
            Clipper.BooleanOp(operation,subject,clip,tree,FillRule.NonZero);
            var parts=new List<Paths64>();
            for(int i=0;i<tree.Count;i++)Visit(tree[i]);
            parts.Sort((a,b)=>Acres(b).CompareTo(Acres(a)));
            return parts;

            void Visit(PolyPath64 outer)
            {
                var piece=new Paths64{outer.Polygon};
                for(int i=0;i<outer.Count;i++)
                {
                    PolyPath64 hole=outer[i];
                    piece.Add(hole.Polygon);
                    for(int j=0;j<hole.Count;j++)Visit(hole[j]);
                }
                parts.Add(piece);
            }
        }

        public static bool HasWorkingWidth(Paths64 paths,double inset=6)=>
            Math.Abs(Clipper.Area(Clipper.InflatePaths(paths,-inset*Units,JoinType.Miter,EndType.Polygon)))>Units*Units;

        public static bool Overlaps(Paths64 first,Paths64 second)=>
            Math.Abs(Clipper.Area(Clipper.Intersect(first,second,FillRule.NonZero)))>25;

        public static bool MostlyRectangular(Paths64 paths,Vector2 axis)
        {
            if(paths.Count!=1)return false;
            double left=double.PositiveInfinity,right=double.NegativeInfinity;
            double bottom=double.PositiveInfinity,top=double.NegativeInfinity;
            var origin=paths[0][0];
            foreach(var point in paths[0])
            {
                double x=point.X-origin.X,z=point.Y-origin.Y;
                double along=x*axis.x+z*axis.y,across=-x*axis.y+z*axis.x;
                left=Math.Min(left,along);right=Math.Max(right,along);
                bottom=Math.Min(bottom,across);top=Math.Max(top,across);
            }
            return Math.Abs(Clipper.Area(paths))>=(right-left)*(top-bottom)*.87&&HasCleanOutline(paths);
        }

        public static bool HasCleanOutline(Paths64 paths)
        {
            if(paths.Count!=1)return false;
            var points=new Path64(paths[0]);
            points.Sort((a,b)=>a.X==b.X?a.Y.CompareTo(b.Y):a.X.CompareTo(b.X));
            var hull=new Path64(points.Count*2);
            foreach(var point in points)AddPoint(point,0);
            int lowerHull=hull.Count;
            for(int i=points.Count-2;i>=0;i--)AddPoint(points[i],lowerHull-1);
            hull.RemoveAt(hull.Count-1);

            // Small cuts along curved land edges are fine. A deep reflex corner
            // means a blocker carved a step or tongue into the proposed field.
            const double tolerance=3*Units;
            foreach(var point in points)
            {
                bool nearHull=false;
                for(int i=0,j=hull.Count-1;i<hull.Count;j=i++)
                {
                    Point64 a=hull[j],b=hull[i];
                    double dx=b.X-a.X,dz=b.Y-a.Y,px=point.X-a.X,pz=point.Y-a.Y;
                    double t=Math.Clamp((px*dx+pz*dz)/(dx*dx+dz*dz),0,1);
                    px-=t*dx;pz-=t*dz;
                    if(px*px+pz*pz<=tolerance*tolerance){nearHull=true;break;}
                }
                if(!nearHull)return false;
            }
            return true;

            void AddPoint(Point64 point,int keep)
            {
                while(hull.Count>=keep+2&&Cross(hull[^2],hull[^1],point)<=0)hull.RemoveAt(hull.Count-1);
                hull.Add(point);
            }

            static double Cross(Point64 a,Point64 b,Point64 p)=>
                (double)(b.X-a.X)*(p.Y-a.Y)-(double)(b.Y-a.Y)*(p.X-a.X);
        }

        public static float Roll(uint seed)
        {
            seed^=seed>>16;seed*=0x7feb352d;seed^=seed>>15;seed*=0x846ca68b;seed^=seed>>16;
            return (seed>>8)/16777216f;
        }

        public static Vector2 AlignedAxis(Vector2 direction,Vector2 axis)
        {
            Vector2 across=new(-axis.y,axis.x);
            float along=Vector2.Dot(direction,axis),side=Vector2.Dot(direction,across);
            if(Mathf.Abs(side)>Mathf.Abs(along))return side<0?-across:across;
            return along<0?-axis:axis;
        }

        public static Paths64 RectangleBeyond(MapPoint start,MapPoint end,Vector2 farmAxis,double depth)
        {
            var direction=new Vector2((float)(end.X-start.X),(float)(end.Z-start.Z));
            Vector2 axis=AlignedAxis(direction,farmAxis),away=new(axis.y,-axis.x);
            double front=Project(start,end,away),length=Project(start,end,axis);
            MapPoint near=Move(start,away,Math.Min(0,front)-.15),far=Move(start,away,Math.Max(0,front)+depth);
            return new Paths64{Path(new[]{new FarmVertex(near),new FarmVertex(Move(near,axis,length)),
                new FarmVertex(Move(far,axis,length)),new FarmVertex(far)})};
        }

        public static double Project(MapPoint origin,MapPoint point,Vector2 axis)=>
            (point.X-origin.X)*axis.x+(point.Z-origin.Z)*axis.y;

        public static double NextBoundary(Paths64 paths,MapPoint origin,Vector2 across,Vector2 forward,double nearest)
        {
            foreach(var ring in paths)
            {
                var previous=new MapPoint(ring[^1].X/Units,ring[^1].Y/Units);
                double before=Project(origin,previous,across);
                foreach(var vertex in ring)
                {
                    var next=new MapPoint(vertex.X/Units,vertex.Y/Units);
                    double after=Project(origin,next,across);
                    if((before>0)!=(after>0))
                    {
                        double a=Project(origin,previous,forward),b=Project(origin,next,forward);
                        double distance=a+(b-a)*before/(before-after);
                        if(distance>1&&distance<nearest)nearest=distance;
                    }
                    previous=next;before=after;
                }
            }
            return nearest;
        }

        public static MapPoint Move(MapPoint point,Vector2 axis,double meters)=>new(point.X+axis.x*meters,point.Z+axis.y*meters);

        internal sealed class WorkableGround
        {
            const double Step=TerrainMap.Spacing;
            const double SteepPatchRadius=4,SteepSetback=5,CropReach=11;
            readonly Func<MapPoint,bool> isWorkable;
            readonly Func<MapPoint,bool> isGentle;
            readonly Func<FarmBounds,bool> clear;
            readonly Dictionary<(int x,int z),bool> sampled=new();
            readonly Dictionary<(int x,int z),bool> sampledGrade=new();

            public WorkableGround(Func<MapPoint,bool> isWorkable,Func<MapPoint,bool> isGentle=null,
                Func<FarmBounds,bool> clear=null)
            {
                this.isWorkable=isWorkable;
                this.isGentle=isGentle;
                this.clear=clear;
            }

            public IEnumerable<Paths64> Clip(Paths64 footprint)
            {
                var bounds=Bounds(footprint);
                if(clear?.Invoke(bounds)==true){yield return footprint;yield break;}
                var hardLimits=CollectBlocked(bounds,isWorkable,sampled);
                var workable=hardLimits.Count==0?new List<Paths64>{footprint}:Parts(ClipType.Difference,footprint,hardLimits);
                if(workable.Count==0)yield break;

                var bank=new Paths64();
                if(isGentle!=null)
                {
                    var rough=CollectBlocked(bounds.Expanded(SteepPatchRadius+SteepSetback+Step),isGentle,sampledGrade);
                    if(rough.Count>0)
                    {
                        var sustained=Clipper.InflatePaths(Clipper.Union(rough,FillRule.NonZero),-SteepPatchRadius*Units,
                            JoinType.Round,EndType.Polygon,2,.4*Units);
                        bank=Clipper.InflatePaths(sustained,(SteepPatchRadius+SteepSetback)*Units,
                            JoinType.Round,EndType.Polygon,2,.4*Units);
                    }
                }
                foreach(var region in workable)
                {
                    if(bank.Count==0||!Overlaps(region,bank)){yield return region;continue;}
                    foreach(var piece in Parts(ClipType.Difference,region,bank))
                    {
                        // Open the clipped shape to drop narrow peninsulas, then
                        // intersect it with the original so the bank stays clear.
                        var core=Clipper.InflatePaths(piece,-CropReach*Units,JoinType.Miter,EndType.Polygon);
                        var crop=Clipper.InflatePaths(core,CropReach*Units,JoinType.Miter,EndType.Polygon);
                        if(crop.Count==0)continue;
                        foreach(var part in Parts(ClipType.Intersection,piece,crop))yield return part;
                    }
                }
            }

            // Sample only the proposed footprint's vicinity. The final boundary is
            // a polygon through the land transitions, independent of the sample grid.
            static Paths64 CollectBlocked(FarmBounds b,Func<MapPoint,bool> allowed,Dictionary<(int x,int z),bool> cache)
            {
                int left=(int)Math.Floor(b.Left/Step),right=(int)Math.Ceiling(b.Right/Step);
                int bottom=(int)Math.Floor(b.Bottom/Step),top=(int)Math.Ceiling(b.Top/Step);
                var blocked=new Paths64();
                for(int z=bottom;z<top;z++)
                {
                    int run=right;
                    for(int x=left;x<right;x++)
                    {
                        bool a=Workable(x,z),b1=Workable(x+1,z),c=Workable(x+1,z+1),d=Workable(x,z+1);
                        if(!a&&!b1&&!c&&!d)
                        {
                            run=Math.Min(run,x);
                            continue;
                        }
                        CloseRun(x);
                        if(a&&b1&&c&&d)continue;

                        MapPoint sw=new(x*Step,z*Step),ne=new((x+1)*Step,(z+1)*Step);
                        AddTriangle(sw,a,new MapPoint(ne.X,sw.Z),b1,ne,c);
                        AddTriangle(sw,a,ne,c,new MapPoint(sw.X,ne.Z),d);
                    }
                    CloseRun(right);

                    void CloseRun(int end)
                    {
                        if(run==right)return;
                        blocked.AddRange(Box(new FarmBounds(run*Step,z*Step,end*Step,(z+1)*Step)));
                        run=right;
                    }
                }
                return blocked;

                bool Workable(int x,int z)
                {
                    if(cache.TryGetValue((x,z),out bool value))return value;
                    value=allowed(new MapPoint(x*Step,z*Step));
                    cache.Add((x,z),value);
                    return value;
                }

                void AddTriangle(MapPoint a,bool allowedA,MapPoint b1,bool allowedB,MapPoint c,bool allowedC)
                {
                    if(allowedA&&allowedB&&allowedC)return;
                    var ring=new Path64(4);
                    AddEdge(a,allowedA,b1,allowedB);
                    AddEdge(b1,allowedB,c,allowedC);
                    AddEdge(c,allowedC,a,allowedA);
                    if(ring.Count>=3)blocked.Add(ring);

                    void AddEdge(MapPoint from,bool fromAllowed,MapPoint to,bool toAllowed)
                    {
                        if(!fromAllowed)ring.Add(Point(from.X,from.Z));
                        if(fromAllowed==toAllowed)return;
                        MapPoint inside=fromAllowed?from:to,outside=fromAllowed?to:from;
                        for(int i=0;i<4;i++)
                        {
                            var midpoint=new MapPoint((inside.X+outside.X)*.5,(inside.Z+outside.Z)*.5);
                            if(allowed(midpoint))inside=midpoint;
                            else outside=midpoint;
                        }
                        ring.Add(Point(inside.X,inside.Z));
                    }
                }
            }
        }
    }
}
