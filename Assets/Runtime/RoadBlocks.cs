using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using static ProjectCounty.Foundation.FarmPlotGeometry;
using Street=ProjectCounty.Foundation.RoadNetwork.Path;
using Node=ProjectCounty.Foundation.RoadNetwork.Junction;

namespace ProjectCounty.Foundation
{
    // Walk the left face of each directed street span. Only registered junctions
    // contribute to closure. Visible asphalt and proximity never create a node.
    internal sealed partial class RoadBlocks
    {
        internal sealed class Edge
        {
            internal Street Street;
            internal Node Start,End;
            internal float From,To;
            internal Edge Reverse,Next;
            internal bool Seen;
            internal int Side=>To>From?1:-1;
            internal double Bearing
            {
                get
                {
                    var d=Street.At(From).Direction*Side;
                    return Math.Atan2(d.y,d.x);
                }
            }

            internal void Append(Path64 path)
            {
                void Add(MapPoint p)=>path.Add(new Point64(Math.Round(p.X*Units),Math.Round(p.Z*Units)));
                Add(Start.Point);
                var points=Street.Stations;
                for(int i=0;i<points.Length;i++)
                {
                    var p=points[Side>0?i:points.Length-1-i];
                    if((p.Distance-From)*Side>.05f&&(To-p.Distance)*Side>.05f)Add(p.Point);
                }
            }
        }

        internal sealed class Face
        {
            internal uint Key;
            internal int Tint;
            internal Paths64 Outline,Land;
            internal FarmBounds Box;
            internal double Area,OriginalArea;
            internal List<Edge> Edges;
            internal bool Contains(MapPoint p)=>Box.Contains(p)&&FarmPlotGeometry.Contains(Land,p);
        }

        internal readonly List<Face> Faces=new();
        internal readonly List<(MapPoint from,MapPoint to)> Gaps=new();
        internal readonly List<MapPoint> Nodes=new();

        internal IEnumerable<byte> Trace(RoadNetwork network)
        {
            var nodes=new Dictionary<Node,List<Edge>>();
            var edges=new List<Edge>();
            var streets=new List<Street>(network.Roads.Values);
            streets.Sort((a,b)=>a.Road.id.CompareTo(b.Road.id));
            // Regional maps contain thousands of very short through segments.
            // Check the frame budget in small batches, including during the
            // node sort, so the growth step limit doesn't delay local infill.
            int scanned=0;
            foreach(var road in streets)
            {
                if(++scanned%16==0)yield return 0;
                if(road.Structured||road.Road.farmConnector)continue;
                var stops=new List<Node>(road.Junctions);
                stops.Sort((a,b)=>a.Roads[road].CompareTo(b.Roads[road]));
                for(int i=1;i<stops.Count;i++)
                {
                    Node a=stops[i-1],b=stops[i];
                    if(b.Roads[road]-a.Roads[road]<.1f)continue;
                    var forward=Add(a,b);var back=Add(b,a);
                    forward.Reverse=back;back.Reverse=forward;
                }
                if(stops.Count==0||stops[0].Roads[road]>1)CheckEnd(road.At(0),-1);
                if(stops.Count==0||road.Length-stops[^1].Roads[road]>1)CheckEnd(road.At(road.Length),1);
                Edge Add(Node a,Node b)
                {
                    var e=new Edge{Street=road,Start=a,End=b,From=a.Roads[road],To=b.Roads[road]};
                    if(!nodes.TryGetValue(a,out var list))nodes.Add(a,list=new());
                    list.Add(e);edges.Add(e);
                    return e;
                }

                void CheckEnd(RoadNetwork.Station at,int sign)
                {
                    double nearest=18;
                    MapPoint target=default;
                    foreach(var other in network.PathsNear(at.Point,24))
                    {
                        if(other==road||other.Structured||other.Road.farmConnector)continue;
                        var p=other.Nearest(at.Point).Point;
                        double x=p.X-at.Point.X,z=p.Z-at.Point.Z,d=Math.Sqrt(x*x+z*z);
                        if(d>=nearest||d<.02||(x*at.Direction.x+z*at.Direction.y)*sign<d*.5)continue;
                        nearest=d;target=p;
                    }
                    if(nearest<18)Gaps.Add((at.Point,target));
                }
            }
            foreach(var pair in nodes)
            {
                if(++scanned%32==0)yield return 0;
                Nodes.Add(pair.Key.Point);
                var list=pair.Value;
                list.Sort((a,b)=>a.Bearing.CompareTo(b.Bearing));
                for(int i=0;i<list.Count;i++)list[i].Reverse.Next=list[(i+list.Count-1)%list.Count];
            }
            var used=new Dictionary<Edge,int>();
            foreach(var first in edges)
            {
                if(first.Seen)continue;
                var walk=new List<Edge>();
                Path64 shape=null;
                var taken=new HashSet<int>();
                for(var e=first;!e.Seen;e=e.Next)
                {
                    e.Seen=true;walk.Add(e);
                    if(used.TryGetValue(e.Reverse,out int tint))taken.Add(tint);
                    if(walk.Count%48==0)yield return 0;
                }
#if COUNTY_ROAD_PLANNER
                var saved=Unchanged(walk);
#else
                Face saved=null;
#endif
                uint key;
                if(saved!=null)key=saved.Key;
                else
                {
                    shape=new Path64();
                    foreach(var e in walk)e.Append(shape);
                    if(shape.Count<3||Clipper.Area(shape)<=1)continue;
                    // Hash from a canonical starting corner so dictionary iteration
                    // and save/load order cannot recolor unchanged geometry.
                    int start=0;
                    for(int i=1;i<shape.Count;i++)
                        if(shape[i].X<shape[start].X||shape[i].X==shape[start].X&&shape[i].Y<shape[start].Y)start=i;
                    key=2166136261;
                    for(int i=0;i<shape.Count;i++)
                    {
                        var p=shape[(i+start)%shape.Count];
                        key=unchecked(((key^(uint)p.X)*16777619^(uint)p.Y)*16777619);
                    }
                }
                int color=(int)(key%8);
                for(int i=0;i<8&&taken.Contains(color);i++)color=(color+1)%8;
                foreach(var e in walk)used[e]=color;
                if(saved!=null)
                {
                    Faces.Add(new Face{Key=key,Tint=color,Edges=walk,Box=saved.Box,Outline=saved.Outline,Land=saved.Land,
                        Area=saved.OriginalArea,OriginalArea=saved.OriginalArea});
                    yield return 0;continue;
                }
                var outline=Clipper.Union(new Paths64{shape},FillRule.NonZero);
                if(outline.Count==0)continue;
                Faces.Add(new Face{Outline=outline,Box=Bounds(outline),Area=Acres(outline),Key=key,Tint=color,Edges=walk});
                yield return 0;
            }
            // Keep nested closed loops separate. Clip road rights of way, including
            // unfinished streets within an otherwise closed block.
            foreach(var f in Faces)
            {
                if(f.Land!=null){f.Area=Acres(f.Land);continue;}
                f.OriginalArea=f.Area;
                var cut=new Paths64();
                foreach(var other in Faces)
                    if(other.Area<f.Area&&f.Box.Contains(other.Box.Center)&&f.Box.Overlaps(other.Box))
                        cut.AddRange(other.Outline);
                if(cut.Count>0)f.Outline=Clipper.Difference(f.Outline,cut,FillRule.NonZero);
                cut.Clear();
                var roads=new HashSet<Street>();
                foreach(var e in f.Edges)roads.Add(e.Street);
                if(Math.Max(f.Box.Width,f.Box.Height)<5000)
                    foreach(var street in network.PathsNear(f.Box.Center,Math.Max(f.Box.Width,f.Box.Height)*.5+30))roads.Add(street);
                foreach(var street in roads)
                {
#if COUNTY_ROAD_PLANNER
                    if(!Touches(street,f.Box))continue;
#endif
                    cut.AddRange(Road(street));
                }
                f.Land=Clipper.Difference(f.Outline,cut,FillRule.NonZero);
                f.Area=Acres(f.Land);
                yield return 0;
            }
            Faces.RemoveAll(f=>f.Area<=.001);
#if COUNTY_ROAD_PLANNER
            previousFaces=null;
#endif
        }
    }
}
