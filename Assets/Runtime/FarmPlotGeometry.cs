using System;
using System.Collections.Generic;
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

    internal static class FarmPlotGeometry
    {
        const double Epsilon=.0001;
        readonly struct Crossing
        {
            public readonly int Edge,Span;
            public readonly double Progress;
            public readonly FarmVertex Point;
            public Crossing(int edge,int span,double progress,FarmVertex point)
            {Edge=edge;Span=span;Progress=progress;Point=point;}
        }

        internal static FarmVertex[] Base(FarmCell cell)
        {
            return new[]{Corner(cell.x,cell.z),Corner(cell.x+1,cell.z),
                Corner(cell.x+1,cell.z+1),Corner(cell.x,cell.z+1)};

            static FarmVertex Corner(int x,int z)
            {
                const double span=FarmSimulation.FieldSize;
                double dx=x==0||x==FarmSimulation.FieldCount?0:(Roll(x,z,17)-.5)*span*.32;
                double dz=z==0||z==FarmSimulation.FieldCount?0:(Roll(x,z,71)-.5)*span*.32;
                return new FarmVertex(x*span+dx,z*span+dz);
            }
        }

        internal static float Roll(int x,int z,int salt)
        {
            uint n=unchecked((uint)(x*73856093^z*19349663^salt*83492791));
            n^=n>>16;n*=0x7feb352d;n^=n>>15;n*=0x846ca68b;
            return (n>>8)/16777216f;
        }

        internal static FarmVertex[] LegacyInterior(FarmCell cell)
        {
            var polygon=new List<FarmVertex>(Base(cell));
            double left=cell.x*FarmSimulation.FieldSize,bottom=cell.z*FarmSimulation.FieldSize;
            Clip(true,left,true);Clip(true,left+FarmSimulation.FieldSize,false);
            Clip(false,bottom,true);Clip(false,bottom+FarmSimulation.FieldSize,false);
            return polygon.ToArray();

            void Clip(bool x,double edge,bool keepAbove)
            {
                var clipped=new List<FarmVertex>();
                if(polygon.Count==0)return;
                var tail=polygon[^1];
                foreach(var tip in polygon)
                {
                    double a=(x?tail.x:tail.z)-edge,b=(x?tip.x:tip.z)-edge;
                    bool insideA=keepAbove?a>=0:a<=0,insideB=keepAbove?b>=0:b<=0;
                    if(insideA!=insideB)
                    {
                        double t=a/(a-b);
                        clipped.Add(new FarmVertex(tail.x+(tip.x-tail.x)*t,tail.z+(tip.z-tail.z)*t));
                    }
                    if(insideB)clipped.Add(tip);
                    tail=tip;
                }
                polygon=clipped;
            }
        }

        internal static bool Contains(FarmVertex[] outline,MapPoint point)
        {
            bool inside=false;
            for(int i=0,j=outline.Length-1;i<outline.Length;j=i++)
            {
                var a=outline[j];var b=outline[i];
                if((a.z>point.Z)!=(b.z>point.Z)&&point.X<(b.x-a.x)*(point.Z-a.z)/(b.z-a.z)+a.x)inside=!inside;
            }
            return inside;
        }

        internal static double Area(FarmVertex[] outline)
        {
            double x=outline[0].x,z=outline[0].z,sum=0;
            for(int i=1;i<outline.Length-1;i++)
                sum+=(outline[i].x-x)*(outline[i+1].z-z)-(outline[i+1].x-x)*(outline[i].z-z);
            return Math.Abs(sum)*.5;
        }

        internal static MapPoint Center(FarmVertex[] outline)
        {
            if(outline.Length==0)return default;
            double x=outline[0].x,z=outline[0].z,sum=0,weightedX=0,weightedZ=0;
            for(int i=1;i<outline.Length-1;i++)
            {
                double ax=outline[i].x-x,az=outline[i].z-z,bx=outline[i+1].x-x,bz=outline[i+1].z-z;
                double cross=ax*bz-bx*az;
                sum+=cross;weightedX+=(ax+bx)*cross;weightedZ+=(az+bz)*cross;
            }
            return Math.Abs(sum)>Epsilon?new MapPoint(x+weightedX/(3*sum),z+weightedZ/(3*sum)):new MapPoint(x,z);
        }

        internal static double EdgeDistance(FarmVertex[] outline,MapPoint point)
        {
            double nearest=double.PositiveInfinity;
            for(int i=0,j=outline.Length-1;i<outline.Length;j=i++)
            {
                var a=outline[j];var b=outline[i];
                double dx=b.x-a.x,dz=b.z-a.z,length=dx*dx+dz*dz;
                if(length<Epsilon)continue;
                double t=Math.Clamp(((point.X-a.x)*dx+(point.Z-a.z)*dz)/length,0,1);
                double x=point.X-a.x-t*dx,z=point.Z-a.z-t*dz;
                nearest=Math.Min(nearest,x*x+z*z);
            }
            return Math.Sqrt(nearest);
        }

        internal static FarmVertex[] FollowRoad(FarmVertex[] outline,RoadNetwork.Path road,MapPoint preference)
        {
            var anchor=road.Nearest(preference);
            const float reach=(float)FarmSimulation.FieldSize*1.05f;
            float from=Math.Max(0,anchor.Distance-reach),to=Math.Min(road.Length,anchor.Distance+reach);
            if(!TouchesRoad(outline,road,from,to))return outline;
            double side=(preference.Z-anchor.Point.Z)*anchor.Direction.x-(preference.X-anchor.Point.X)*anchor.Direction.y;
            float offset=(road.Profile.HalfWidth+6)*(side>=0?1:-1);
            int count=Math.Max(2,(int)Math.Ceiling((to-from)/17));
            var edge=new FarmVertex[count+1];
            for(int i=0;i<=count;i++)
            {
                var station=road.At(Mathf.Lerp(from,to,i/(float)count));
                edge[i]=new FarmVertex(station.Offset(offset));
            }
            var clipped=Split(outline,edge,preference);
            if(clipped==null||!TouchesRoad(clipped,road,from,to))return clipped;
            return null;
        }

        static bool TouchesRoad(FarmVertex[] outline,RoadNetwork.Path road,float from,float to)
        {
            int count=Math.Max(2,(int)Math.Ceiling((to-from)/8));
            double width=road.Profile.HalfWidth+1.5;
            for(int i=0;i<=count;i++)
            {
                var sample=road.At(Mathf.Lerp(from,to,i/(float)count)).Point;
                if(Contains(outline,sample)||EdgeDistance(outline,sample)<width)return true;
            }
            return false;
        }

        internal static FarmVertex[] ClearYard(FarmVertex[] outline,MapPoint home)
        {
            if(!Contains(outline,home)&&EdgeDistance(outline,home)>FarmSimulation.YardHalf*1.42)return outline;
            var center=Center(outline);
            double dx=center.X-home.X,dz=center.Z-home.Z,length=Math.Sqrt(dx*dx+dz*dz);
            if(length<Epsilon)return null;
            dx/=length;dz/=length;
            double margin=FarmSimulation.YardHalf*1.50;
            double x=home.X+dx*margin,z=home.Z+dz*margin;
            const double span=FarmSimulation.FieldSize*2;
            return Split(outline,new[]{new FarmVertex(x-dz*span,z+dx*span),
                new FarmVertex(x+dz*span,z-dx*span)},center);
        }

        static FarmVertex[] Split(FarmVertex[] polygon,FarmVertex[] edge,MapPoint preference)
        {
            var hits=new List<Crossing>(2);
            for(int j=1;j<edge.Length;j++)
            for(int i=0;i<polygon.Length;i++)
            {
                var a=polygon[i];var b=polygon[(i+1)%polygon.Length];
                if(!Intersect(edge[j-1],edge[j],a,b,out double t,out var point))continue;
                bool duplicate=false;
                foreach(var hit in hits)
                    if(Math.Abs(hit.Point.x-point.x)<Epsilon&&Math.Abs(hit.Point.z-point.z)<Epsilon){duplicate=true;break;}
                if(!duplicate)hits.Add(new Crossing(i,j-1,t,point));
            }
            if(hits.Count!=2)return null;
            hits.Sort((a,b)=>(a.Span+a.Progress).CompareTo(b.Span+b.Progress));
            var first=hits[0];var last=hits[1];
            var curve=new List<FarmVertex>{first.Point};
            for(int i=first.Span+1;i<=last.Span;i++)curve.Add(edge[i]);
            curve.Add(last.Point);
            var one=Complete(last,first,curve);
            curve.Reverse();
            var two=Complete(first,last,curve);
            if(one.Length<3)return two.Length<3?null:two;
            if(two.Length<3)return one;
            if(Contains(one,preference))return one;
            if(Contains(two,preference))return two;
            return Area(one)>=Area(two)?one:two;

            FarmVertex[] Complete(Crossing begin,Crossing end,List<FarmVertex> middle)
            {
                var points=new List<FarmVertex>(middle);
                int i=begin.Edge;
                if(i==end.Edge)
                {
                    var start=polygon[i];
                    double a=(begin.Point.x-start.x)*(begin.Point.x-start.x)+(begin.Point.z-start.z)*(begin.Point.z-start.z);
                    double b=(end.Point.x-start.x)*(end.Point.x-start.x)+(end.Point.z-start.z)*(end.Point.z-start.z);
                    if(a<=b)return points.ToArray();
                }
                do
                {
                    i=(i+1)%polygon.Length;
                    points.Add(polygon[i]);
                }while(i!=end.Edge);
                return points.ToArray();
            }
        }

        static bool Intersect(FarmVertex a,FarmVertex b,FarmVertex c,FarmVertex d,out double t,out FarmVertex point)
        {
            double x=b.x-a.x,z=b.z-a.z,u=d.x-c.x,v=d.z-c.z;
            double denominator=x*v-z*u;
            t=0;point=default;
            if(Math.Abs(denominator)<Epsilon)return false;
            double ox=c.x-a.x,oz=c.z-a.z;
            t=(ox*v-oz*u)/denominator;
            double s=(ox*z-oz*x)/denominator;
            if(t<0||t>1||s<0||s>1)return false;
            point=new FarmVertex(a.x+x*t,a.z+z*t);
            return true;
        }
    }
}
