using System;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // Zero is the legacy surface value. Auto is resolved before saving or replicating.
    public enum RoadStructure { Surface, Bridge, Tunnel, Auto }

    public sealed partial class RoadNetwork
    {
        internal const float CrossingClearance=7.5f;
        internal const float MaxLift=60;
        internal Func<MapPoint,float> WaterSurface;

        static bool ValidStructure(RoadRecord r)
        {
            if(r.structure==RoadStructure.Surface)return r.lift==0&&r.spanStart==0&&r.spanEnd==0;
            if(r.farmConnector&&!r.generated||r.structure is not (RoadStructure.Bridge or RoadStructure.Tunnel))return false;
            if(r.generated&&(r.structure!=RoadStructure.Bridge||r.curved||r.groundProfile is {Length:>0}))return false;
            return r.lift>=0&&r.lift<=MaxLift&&r.spanStart>0&&r.spanStart<r.spanEnd&&r.spanEnd<1;
        }

        static float Rise(float length,float travel,float lift,bool regional=false)
        {
            float ramp=Math.Min(length*.39f,Math.Max(55,lift*(regional?25:12)));
            return Mathf.SmoothStep(0,lift,Math.Min(travel,length-travel)/ramp);
        }

        // Keep the abutments or portals fixed when reloading and when a neighbor
        // is built. Only the approaches excavate or fill the height field.
        Blueprint Design(TerrainMap map,RoadRecord road,RoadRequest request,Func<MapPoint,bool> wet)
        {
            road.structure=RoadStructure.Surface;
            road.lift=road.spanStart=road.spanEnd=0;
            var basePath=new Path(road);
#if COUNTY_ROAD_PLANNER
            if(request.surveyed&&request.structure==RoadStructure.Surface&&!road.turnaround&&basePath.Length>80)
                basePath=FitLabProfile(map,basePath);
#endif
            var mode=request.structure;
            if(mode==RoadStructure.Surface)return Check(map,basePath,wet);
            if(mode is not (RoadStructure.Auto or RoadStructure.Bridge or RoadStructure.Tunnel)||
               !float.IsFinite(request.lift)||request.lift<0||request.lift>MaxLift)
                return new Blueprint(basePath,"Invalid road elevation.");
            bool water=false;
            float cut=0,fill=0;
            if(mode==RoadStructure.Auto)
            {
                foreach(var s in basePath.Stations)
                {
                    if(wet!=null&&(wet(s.Point)||wet(s.Offset(basePath.Profile.HalfWidth))||wet(s.Offset(-basePath.Profile.HalfWidth))))
                    {water=true;break;}
                    float delta=map.GroundHeight(s.Point)-s.Height;
                    cut=Math.Max(cut,delta);fill=Math.Max(fill,-delta);
                }
                if(water)mode=RoadStructure.Bridge;
                else if(basePath.Length>=140&&cut>16&&fill<4)mode=RoadStructure.Tunnel;
                else if(basePath.Length>=140&&fill>14&&cut<4)mode=RoadStructure.Bridge;
                else return Check(map,basePath,wet);
            }
            bool bridge=mode==RoadStructure.Bridge;
            float length=basePath.Length;
            if(length<(bridge?60:110))return new Blueprint(basePath,bridge?
                "Allow at least 60 m for a bridge and its approaches.":"Allow at least 110 m for tunnel approaches.");
            road.structure=mode;
            road.lift=request.lift>0?request.lift:bridge?9:11;
            float start=0,end=length;
            // Locate the continuous clear section. A shallow spot in the middle
            // must not create an invisible at-grade crossing or an exposed tunnel.
            bool inSpan=false,finished=false;
            foreach(var s in basePath.Stations)
            {
                float h=s.Height+(bridge?1:-1)*Rise(length,s.Distance,road.lift);
                if(h<TerrainMap.MinHeight||h>TerrainMap.MaxHeight)
                    return new Blueprint(basePath,"Elevation exceeds the map height range.");
                float clearance=float.PositiveInfinity;
                for(int side=-1;side<=1;side++)
                {
                    var p=s.Offset(side*basePath.Profile.HalfWidth);
                    if(!ValidPoint(p,ExtentMetres))return new Blueprint(basePath,"Keep the pavement inside the map.");
                    float ground=map.GroundHeight(p);
                    clearance=Math.Min(clearance,bridge?h-ground:ground-h);
                }
                bool clear=clearance>=(bridge?1.6f:7.2f)&&s.Distance>=12&&length-s.Distance>=12;
                if(clear)
                {
                    if(finished)return new Blueprint(basePath,bridge?
                        "Raise the deck or split the bridge at the ridge.":"Lower the tunnel or split it at the valley.");
                    if(!inSpan){start=s.Distance;inSpan=true;}
                    end=s.Distance;
                }
                else if(inSpan)finished=true;
            }
            if(!inSpan||end-start<18)return new Blueprint(basePath,bridge?
                "Raise the bridge or choose lower ground.":"Increase depth or choose higher ground.");
            road.spanStart=start/length;road.spanEnd=end/length;
            var path=new Path(road);
            if(path.GradePercent>48)return new Blueprint(path,"Approach too steep. Extend the road or reduce elevation.");
            return Check(map,path,wet);
        }

        static bool OffGround(Span span,float t)
        {
            var path=span.Path;
            if(!path.Structured)return false;
            var a=path.Stations[span.Index];var b=path.Stations[span.Index+1];
            return path.OnSpan(Mathf.Lerp(a.Distance,b.Distance,t));
        }

        bool CrossesWater(TerrainMap map,Path path,Station s,MapPoint point,Func<MapPoint,bool> wet)
        {
            if(wet==null||!wet(point))return false;
            if(path.Road.structure!=RoadStructure.Bridge||!path.OnSpan(s.Distance))return true;
            float level=WaterSurface?.Invoke(point)??map.WaterLevel(point.X,point.Z);
            return s.Height<level+2.5f;
        }

        internal bool PierClear(MapPoint point,Path owner,float radius)
        {
            if(!buckets.TryGetValue(Key(Bucket(point.X),Bucket(point.Z)),out var spans))return true;
            foreach(var span in spans)
            {
                if(span.Path==owner)continue;
                float dist=span.Path.Profile.HalfWidth+radius;
                if(Project(span,point,out float t)<dist*dist&&
                    !(span.Path.Road.structure==RoadStructure.Tunnel&&OffGround(span,t)))return false;
            }
            return true;
        }
    }
}
