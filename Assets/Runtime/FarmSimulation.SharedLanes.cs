using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation
{
    public sealed partial class FarmSimulation
    {
        // Pavement has a fine-grained spatial index for grading. A survey can
        // span tens of kilometres, so use much larger cells for candidate roads.
        const double LaneCell=12000;
        readonly Dictionary<long,List<RoadNetwork.Path>> laneCells=new();
        int indexedRoads,indexedLanes;

        void ResetFarmLanes()
        {
            laneCells.Clear();
            indexedRoads=indexedLanes=0;
        }

        void IndexFarmLane(RoadNetwork.Path road,bool add)
        {
            indexedRoads+=add?1:-1;
            if(!LaneTarget(road))return;
            indexedLanes+=add?1:-1;
            var area=road.Area;
            const double scale=TerrainMap.Spacing/LaneCell;
            for(int z=(int)Math.Floor(area.MinZ*scale);z<=Math.Floor(area.MaxZ*scale);z++)
            for(int x=(int)Math.Floor(area.MinX*scale);x<=Math.Floor(area.MaxX*scale);x++)
            {
                long key=Key(x,z);
                if(add)
                {
                    if(!laneCells.TryGetValue(key,out var cell))laneCells[key]=cell=new();
                    cell.Add(road);
                }
                else if(laneCells.TryGetValue(key,out var cell))
                {
                    cell.Remove(road);
                    if(cell.Count==0)laneCells.Remove(key);
                }
            }
        }

        IEnumerable<RoadNetwork.Path> NearbyFarmLanes(MapPoint home,
            List<(RoadNetwork.Path road,MapPoint entry,double distance)> best,int limit)
        {
            // Some imports publish roads in a batch without individual notices.
            if(indexedRoads!=map.Roads.Roads.Count)
            {
                ResetFarmLanes();
                foreach(var road in map.Roads.Roads.Values)IndexFarmLane(road,true);
            }
            int sx=(int)(home.X/LaneCell),sz=(int)(home.Z/LaneCell);
            var seen=new HashSet<RoadNetwork.Path>();
            for(int ring=0;ring<=TerrainMap.Extent/LaneCell+1&&seen.Count<indexedLanes;ring++)
            {
                // All target penalties are non-negative. Once an unvisited
                // cell cannot beat the worst retained candidate we are done.
                if(best.Count==limit&&(ring-1)*LaneCell>best[^1].distance)yield break;
                for(int dz=-ring;dz<=ring;dz++)
                for(int dx=-ring;dx<=ring;dx+=Math.Abs(dz)==ring?1:2*ring)
                {
                    if(!laneCells.TryGetValue(Key(sx+dx,sz+dz),out var cell))continue;
                    foreach(var road in cell)
                        if(seen.Add(road))yield return road;
                }
            }
        }

        // Rank the marginal construction cost. A new public entrance costs
        // more than a gravel junction. Discourage several entrances in quick
        // succession. Bridge costs are added separately after surveying the route.
        static double BranchCost(RoadNetwork.Path road,RoadNetwork.Station entry,double length)
        {
            bool shared=road.Road.farmConnector;
            double opening=shared?0:Math.Min(length*.35,850);
            double crowding=0;
            foreach(var junction in road.Junctions)
            {
                if(!junction.Roads.TryGetValue(road,out float travel))continue;
                double gap=Math.Abs(entry.Distance-travel);
                double spacing=shared?950:2600;
                if(gap>=spacing)continue;
                foreach(var other in junction.Roads.Keys)
                    if(other!=road&&other.Road.farmConnector&&other.Road.startRoadId==road.Road.id)
                    {
                        crowding=Math.Max(crowding,(spacing-gap)*(shared?.50:.92));
                        break;
                    }
            }
            return opening+crowding;
        }

        // Pick a usable section on the route just built, not necessarily the
        // short last leg that serves the house. Stop at the original junction.
        RoadNetwork.Path ClusterLane(int entrance,int junction,uint seed)
        {
            RoadNetwork.Path selected=null;
            double best=0;
            for(int i=0;i<RoadNetwork.MaxFarmAccessLegs&&entrance!=junction;i++)
            {
                if(!map.Roads.Roads.TryGetValue(entrance,out var road)||!road.Road.farmConnector)break;
                entrance=road.Road.startRoadId;
                if(road.Structured||road.Road.curved||road.Length<1200)continue;
                double score=road.Length*(.3+FarmPlotGeometry.Roll(unchecked(seed+(uint)i*2654435761u)));
                if(score>best){selected=road;best=score;}
            }
            return selected;
        }

        static MapPoint OutlyingNeighbor(RoadNetwork.Path trunk,uint key)
        {
            float travel=520+(trunk.Length-1040)*FarmPlotGeometry.Roll(key+1);
            int side=FarmPlotGeometry.Roll(key+2)<.5f?1:-1;
            return trunk.At(travel).Offset(side*(780+FarmPlotGeometry.Roll(key+3)*2050));
        }
    }
}
