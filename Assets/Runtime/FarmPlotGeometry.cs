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

    public enum FarmLand { Wheat, Woodland, Verge }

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

        public static Paths64 Yard(MapPoint point)=>Box(new FarmBounds(point.X,point.Z,point.X,point.Z).Expanded(FarmSimulation.YardHalf));

        public static Paths64 Road(RoadNetwork.Path path)
        {
            if(path.ParcelCorridor!=null)return path.ParcelCorridor;
            var points=new Path64(path.Stations.Length);
            foreach(var station in path.Stations)points.Add(Point(station.Point.X,station.Point.Z));
            return path.ParcelCorridor=Clipper.InflatePaths(new Paths64{points},(path.Profile.HalfWidth+(path.Profile.Ditches?2.5:1))*Units,
                JoinType.Round,EndType.Butt,2,Units*.15);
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

        public static bool HasWorkingWidth(Paths64 paths)=>
            Math.Abs(Clipper.Area(Clipper.InflatePaths(paths,-6*Units,JoinType.Miter,EndType.Polygon)))>Units*Units;

        public static bool Overlaps(Paths64 first,Paths64 second)=>
            Math.Abs(Clipper.Area(Clipper.Intersect(first,second,FillRule.NonZero)))>25;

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

        public static MapPoint Move(MapPoint point,Vector2 axis,double meters)=>new(point.X+axis.x*meters,point.Z+axis.y*meters);
    }
}
