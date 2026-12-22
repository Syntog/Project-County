using System;
using Clipper2Lib;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class RoadNetwork
    {
        int turnarounds;

        // Traffic and lot frontage still use the centreline. Only surface
        // operations (grading, picking and ground cover) see the wider head.
        static double SurfaceDistance(Span span,MapPoint p,out float t,out float extended)
        {
            double d=Project(span,p,out t,out extended);
            if(!span.Path.Road.turnaround||span.Index!=span.Path.Stations.Length-2)return d;
            double offset=Math.Max(0,Distance(p,span.Path.Stations[^1].Point)-TurnaroundRadius+span.Path.Profile.HalfWidth);
            if(offset*offset>=d)return d;
            t=extended=1;
            return offset*offset;
        }

        bool FitsTurnaround(TerrainMap map,Path path,Func<MapPoint,bool> wet)
        {
            var end=path.Stations[^1];
            var center=end.Point;
            if(path.GradePercent>8||Vector2.Dot(path.At(path.Length-TurnaroundRadius).Direction,end.Direction)<.96f)
                return false;
            foreach(var node in path.Junctions)
                if(node.Cut(path).to>path.Length-TurnaroundRadius-3)return false;
            if(buckets.TryGetValue(Key(Bucket(center.X),Bucket(center.Z)),out var spans))
                foreach(var span in spans)
                {
                    double gap=TurnaroundRadius+span.Path.LandHalfWidth+3;
                    if(Project(span,center,out _)<gap*gap)return false;
                    if(!span.Path.Road.turnaround||span.Index!=span.Path.Stations.Length-2)continue;
                    if(Distance(span.Path.Stations[^1].Point,center)<2*TurnaroundRadius+3)return false;
                }
            // Reserve the same footprint the parcel cutter and house fitter see.
            var corridor=FarmPlotGeometry.Road(path);
            var occupied=new Paths64();
            var bounds=FarmPlotGeometry.Bounds(corridor);
            map.Towns.CollectPropertyBlockers(bounds,occupied);
            map.Farms.CollectTownBlockers(bounds,occupied);
            if(occupied.Count!=0&&FarmPlotGeometry.Overlaps(corridor,occupied))return false;

            // Check dry land and earthwork across the head, including points
            // outside the regular cross sections and beyond the end station.
            for(int ring=0;ring<=4;ring++)
            {
                double radius=ring*TurnaroundRadius*.25;
                int count=Math.Max(1,8*ring);
                for(int i=0;i<count;i++)
                {
                    double a=2*Math.PI*i/count;
                    var p=new MapPoint(center.X+radius*Math.Cos(a),center.Z+radius*Math.Sin(a));
                    float ground=map.GroundHeight(p);
                    if(ground<=WaterFlow.SeaLevel+.12f||Math.Abs(end.Height-.45f-ground)>1.35f||
                        map.WaterKind(p.X,p.Z)!=0||wet!=null&&wet(p))return false;
                }
            }
            return true;
        }

        // A later road must not cut through the bulb between its samples.
        bool HitsTurnaround(Span candidate)
        {
            var p=candidate.Path.Stations[candidate.Index].Point;
            if(!buckets.TryGetValue(Key(Bucket(p.X),Bucket(p.Z)),out var spans))return false;
            foreach(var span in spans)
            {
                if(!span.Path.Road.turnaround||span.Index!=span.Path.Stations.Length-2)continue;
                double gap=TurnaroundRadius+candidate.Path.Profile.HalfWidth+1;
                if(Project(candidate,span.Path.Stations[^1].Point,out float t)>=gap*gap)continue;
                if(!OffGround(candidate,t))return true;
            }
            return false;
        }

#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
        public static void VerifyTurnarounds()
        {
            var map=new TerrainMap(manualRoadsOnly:true);
            var center=BlockPlanningCheck.SetUp(map,0);
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            var roads=map.Roads;
            var request=RoadRequest.Between(At(0,-91),center,null,type:RoadType.LocalStreet);
            request.surveyed=true;
            request.turnaround=true;
            Check(!roads.Plan(map,request,p=>p.X>center.X+10).CanBuild,"Turnaround extended into water.");
            var joined=request;joined.z1+=91;
            Check(!roads.Plan(map,joined,null).CanBuild,"A through street gained a turnaround.");
            var near=request;near.z1+=75;
            Check(!roads.Plan(map,near,null).CanBuild,"Turnaround overlapped a nearby road.");
            Check(roads.Build(map,request,null,out var error,out int id),"Turnaround failed on dry ground. "+error);
            var path=roads.Roads[id];
            var edge=At(12,0);
            Check(path.Road.turnaround&&roads.CoversPavement(edge)&&roads.ClearsTrees(edge)&&
                roads.Pick(edge,4,out _)==path&&FarmPlotGeometry.Contains(FarmPlotGeometry.Road(path),At(14.5,0)),
                "Turnaround is missing pavement, clearance or its parcel setback.");
            Check(roads.Grade(edge.X,edge.Z,180)<path.Road.y1&&
                Math.Abs(path.At(path.Length-TurnaroundRadius).Height-path.Road.y1)<.01,
                "Turnaround grading did not reach the curb.");
            var cross=RoadRequest.Between(At(-45,15),At(45,15),null,type:RoadType.LocalStreet);
            Check(!roads.Plan(map,cross,null).CanBuild,"Another street crossed the turning area.");
            var restored=new RoadNetwork();
            restored.Replace(roads.Export());
            Check(restored.CoversPavement(edge)&&!restored.Plan(map,cross,null).CanBuild,
                "Restored streets lost their turnaround.");
            Check(roads.Remove(id)&&!roads.CoversPavement(edge)&&roads.Plan(map,cross,null).CanBuild,
                "A removed turnaround still blocked a street.");
            var yard=At(23,0);
            map.Farms.Receive(new FarmRecord{id=1,accessRoad=1,x=yard.X,z=yard.Z,parcels=Array.Empty<FarmParcel>()});
            Check(!roads.Plan(map,request,null).CanBuild,"A turnaround crossed private land.");
            static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        }
#endif
    }
}
