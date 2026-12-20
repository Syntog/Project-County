using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class FarmSimulation
    {
        // Survey the farm layer on the same worker as the public network. Only the
        // completed map is handed off, so cancellation cannot modify the active game.
        internal static TerrainMap BuildRegion(GeneratedWorld world,CancellationToken token,Action<float,string> progress)
        {
            var result=new TerrainMap(manualRoadsOnly:true,world:world);
            if(!world.Recipe.regionalRoads)return result;
            var roads=RegionalRoads.Build(world,token,(fraction,label)=>progress?.Invoke(.62f*fraction,label));
            result.InstallRegionalRoads(roads);
            result.Farms.SeedRegional(token,(fraction,label)=>progress?.Invoke(.62f+.22f*fraction,label));
            result.Farms.SeedOutlying(token,(fraction,label)=>progress?.Invoke(.84f+.16f*fraction,label));
            return result;
        }

        static bool LaneTarget(RoadNetwork.Path road)=>!road.Structured&&
            (road.Road.farmConnector?road.Road.type==RoadType.RuralGravel:
                PublicAccess(road)||road.Road.type==RoadType.RegionalHighway);

        void SeedOutlying(CancellationToken token,Action<float,string> progress)
        {
            // Rank land independently of the road survey. Adjacent districts and
            // isolated sites compete on soil and slope before any route is costed.
            const int attempts=320,desired=100;
            var terrain=new TerrainMap(world:map.World);
            bool Wet(MapPoint p)=>map.WaterKind(p.X,p.Z)!=0;
            int built=0,neighbors=0;
            for(int i=0;i<attempts&&built<desired;i++)
            {
                token.ThrowIfCancellationRequested();
                progress?.Invoke(Math.Max((float)i/attempts,(float)built/desired),"Connecting outlying farms to public roads");
                uint key=unchecked((uint)map.World.Recipe.seed*73856093u+(uint)(i*4+1)*2654435761u);
                var route=SurveySite(key,null);
                if(route==null)continue;
                built++;
                // Keep at least three quarters of successful sites from the
                // region-wide survey. Extra neighbors never consume its attempts.
                if(built>=desired||neighbors>=desired/4||FarmPlotGeometry.Roll(key+71)>.54f)continue;
                var lane=ClusterLane(farms[nextId-1].AccessRoad,route.Target.Road.id,key+73);
                if(lane==null||SurveySite(key^0xa031627bu,lane)==null)continue;
                neighbors++;built++;
            }
            progress?.Invoke(1,"Checking farm access");

            RemoteAccess SurveySite(uint key,RoadNetwork.Path trunk)
            {
                MapPoint home=default;
                int best=-1;
                for(int sample=0;sample<4;sample++)
                {
                    token.ThrowIfCancellationRequested();
                    uint seed=unchecked(key+(uint)sample*2654435761u);
                    double spacing=920;
                    int limit=1;
                    var site=trunk==null?SampleFarmSite(seed,out spacing,out limit,map.ExtentMetres):OutlyingNeighbor(trunk,seed);
                    if(!InMap(site.X,site.Z)||Wet(site)||!RoomForFarmGroup(site,spacing,limit)||!CanFoundAt(site,Wet))continue;
                    int score=map.Suitability.AgricultureAt(site.X,site.Z);
                    if(score<=best)continue;
                    best=score;home=site;
                }
                if(best<0)return null;
                var targets=AccessTargets(home);
                if(trunk!=null)targets.RemoveAll(candidate=>!candidate.road.Road.farmConnector);
                if(targets.Count==0)return null;
                var plan=PlanFarmLanes(terrain,home,targets,token);
                return plan!=null&&TryFoundWithAccess(home,plan.Target,plan.Entry,Wet,surveyed:plan.Surveyed)?plan:null;
            }
        }

        // The public road can be higher than the surrounding ground. Use its
        // surveyed deck height at the junction, and keep the final approach clear
        // of the two fields behind the yard. No live spatial indices on workers.
        static RemoteAccess PlanFarmLanes(TerrainMap terrain,MapPoint home,
            List<(RoadNetwork.Path road,MapPoint entry,double distance)> targets,CancellationToken token)
        {
            var routing=new RegionalRouting(terrain,token);
            double best=double.PositiveInfinity;
            RemoteAccess plan=null;
            foreach(var target in targets)
            {
                token.ThrowIfCancellationRequested();
                double distance=Distance(target.entry,home);
                if(target.distance-22>=best)continue;
                var from=target.road.Nearest(target.entry);
                var facing=Direction(home,target.entry);
                var driveway=FarmPlotGeometry.Move(home,facing,22);
                var direct=routing.Gravel(target.entry,driveway,0);
                Consider(direct);

                // A short steep section can fit entirely inside a regional
                // routing cell. Survey both contours and round the better bend.
                if(distance<230||distance>12000||best<distance*1.12)continue;
                for(int side=-1;side<=1;side+=2)
                {
                    // A site beyond the end of an occupied lane needs room to
                    // turn off before the existing yard and pass by its fields.
                    double run=Math.Min(distance*.5,1450);
                    var mid=FarmPlotGeometry.Move(target.entry,-facing,run);
                    var bend=FarmPlotGeometry.Move(mid,new Vector2(-facing.y,facing.x),side*run*.66);
                    if(!routing.TrySurface(target.entry,bend,RoadType.RuralGravel,out var first)||
                        !routing.TrySurface(bend,driveway,RoadType.RuralGravel,out var last))continue;
                    Consider(routing.RoundCorners(new List<RoadRecord>{first,last},out _));
                }

                void Consider(List<RoadRecord> legs)
                {
                    if(legs==null||legs.Count==0||legs.Count>RoadNetwork.MaxFarmAccessLegs)return;
                    var entry=legs[0];
                    entry.y0=from.Height;
                    if(entry.groundProfile!=null)entry.groundProfile[0]=from.Height;
                    legs[0]=entry;
                    double cost=target.distance-distance;
                    for(int i=0;i<legs.Count;i++)
                    {
                        var leg=legs[i];
                        var path=new RoadNetwork.Path(leg);
                        float maximum=path.GradePercent;
                        if(leg.groundProfile is {Length:>1} heights)
                            for(int j=1;j<heights.Length;j++)
                                maximum=Math.Max(maximum,100*(heights.Length-1)*Math.Abs(heights[j]-heights[j-1])/path.Length);
                        if(maximum>12.4f)return;
                        // No glancing merges into a through road, or a driveway
                        // heading back across the farmstead at the last bend.
                        if(i==0&&Math.Abs(Vector2.Dot(path.Stations[0].Direction,from.Direction))>.86f)return;
                        if(i==legs.Count-1&&Vector2.Dot(path.Stations[^1].Direction,facing)>-.70f)return;
                        if(path.Structured)
                        {
                            double span=path.SpanEnd-path.SpanStart;
                            if(span>650)return;
                            cost+=1600+span*5;
                        }
                        double grade=maximum*.1;
                        cost+=path.Length*(1+.6*grade*grade)+(leg.curved?35:0);
                        if(cost>=best)return;
                        foreach(var point in path.Stations)
                        {
                            if(path.OnSpan(point.Distance))continue;
                            double fill=Math.Abs(point.Height-terrain.GroundHeight(point.Point)-.45);
                            if(fill>14)return;
                            cost+=fill*2;
                        }
                    }
                    if(cost>=best)return;
                    best=cost;
                    plan=new RemoteAccess{Target=target.road,Home=home,Entry=target.entry,Surveyed=legs};
                }
            }
            return plan;
        }
    }
}
