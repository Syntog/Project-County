#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public static class FarmRoadCheck
    {
        const int CountyRoad=1,TownStreet=2;
        static void Require(bool valid,string message)
        {
            if(!valid)throw new InvalidOperationException("System 05 shared roads: "+message);
        }

        [MenuItem("Project County/Verify Shared Farm Roads")]
        public static void Verify()
        {
            var map=LevelDistrict(out var origin);
            MapPoint At(int x,int z)=>new(origin.X+x,origin.Z+z);
            var site=At(30,-24);
            float Materials(TerrainMap source)=>source.Suitability.At(site.X,site.Z).Access.Materials;
            // Warm the public road survey before adding any farms. An
            // incremental update must match a fresh survey of the same graph.
            int revision=map.Roads.TopologyRevision;
            Require(Materials(map)==0,"fixture already has a source of farm materials");
            // The last home projects directly onto the private end of the
            // first lane. An eligible junction must be farther down the road.
            var homes=new[]{At(0,3500),At(-960,1450),At(950,1800),At(-1060,2580),At(1000,3410)};
            double separate=0;
            foreach(var home in homes)
            {
                int first=map.Roads.NextId;
                int count=map.Farms.Farms.Count;
                Require(map.Farms.TryFoundOffRoad(home,p=>map.WaterKind(p.X,p.Z)!=0)&&map.Farms.Farms.Count==count+1,
                    $"unable to establish holding {count+1}");
                Require(map.Roads.TopologyRevision==revision,"a simple branch invalidated the whole region");
                CheckBranch(map,map.Farms.Farms[count+1],first);
                // Even the shortest independent run needs to reach within
                // driveway range of this home from the level county road.
                separate+=home.Z-origin.Z-42;
            }
            var entries=CheckDistrict(map,homes.Length);
            float materials=Materials(map);
            Require(materials>0,"the public road survey missed new farm production");
            int trunk=entries.Values.GroupBy(id=>id).OrderByDescending(g=>g.Count()).First().Key;
            int entrances=entries.Values.Distinct().Count();
            double built=map.Roads.Roads.Values.Where(r=>r.Road.farmConnector).Sum(r=>(double)r.Length);
            Require(entrances<=2&&built<=.80*separate,
                $"{entrances} entrances, {built:F0} m gravel against {separate:F0} m for independent approaches");
            Debug.Log($"System 05 shared roads: {homes.Length} farms, public entrances {entrances}, "+
                $"{built/homes.Length:F0} m per holding vs at least {separate/homes.Length:F0} m independently");

            var save=map.CreateSave(null,new GameState{focusX=origin.X,focusZ=origin.Z,pitch=62,range=5000});
            var restored=new TerrainMap(world:map.World);
            restored.LoadSave(TerrainMap.ParseSave(save,map));
            var after=CheckDistrict(restored,homes.Length);
            Require(Math.Abs(Materials(restored)-materials)<.00001f,"incremental materials access differs from a fresh survey");
            Require(entries.All(p=>after[p.Key]==p.Value),"farm entrance changed after reloading");
            foreach(var path in map.Roads.Roads.Values)
            {
                var copy=restored.Roads.Roads[path.Road.id];
                Require(copy.Road.startRoadId==path.Road.startRoadId&&Math.Abs(copy.Length-path.Length)<.01f,
                    $"road {path.Road.id} changed after reloading");
            }

            // Removing a shared leg should affect every holding depending on
            // it, while farms on independent entrances retain their access.
            Require(restored.Roads.Remove(trunk),"could not remove the common gravel approach");
            if(entrances==1)Require(Materials(restored)==0,"disconnected farms still supply the public road");
            foreach(var farm in restored.Farms.Farms.Values)
            {
                bool dependent=after[farm.Id]==trunk;
                var access=restored.Farms.AccessFor(farm);
                Require(dependent?!access.YardConnected:access.Complete,$"stale access after cutting farm {farm.Id}'s route");
            }

            CheckPendingReview(map);
            // Isolate the whole tree on the original map. It still contains
            // real junctions but should no longer qualify as a destination.
            Require(map.Roads.Remove(CountyRoad)&&map.Roads.Remove(TownStreet),"unable to isolate the district");
            var isolated=map.Roads.Roads.Values;
            Require(isolated.Any(path=>path.Junctions.Count>0)&&isolated.All(path=>!map.Roads.HasNetworkAccess(path)),
                "a severed gravel network still provides public access");
            int remaining=map.Roads.Roads.Count;
            Require(!map.Farms.TryFoundOffRoad(At(-1200,3650),p=>map.WaterKind(p.X,p.Z)!=0)&&
                map.Roads.Roads.Count==remaining&&map.Farms.Farms.Count==homes.Length,
                "new farm attached to a disconnected gravel spur or left an orphan road");
            Debug.Log("System 05 shared farm roads passed. Physical junctions, saved routes and severed access verified.");
        }

        static void CheckPendingReview(TerrainMap map)
        {
            var farms=map.Farms;
            var records=farms.Export();
            var first=records[0];
            // Select a winning review and make just this holding due before
            // the next site survey. No worker completion timing assumptions.
            while(FarmPlotGeometry.Roll((uint)first.id*65537u+(uint)first.review+1)>.01f)first.review++;
            first.wait=1;
            farms.Replace(records);
            farms.AdvanceFrame(0,null,true,null);
            farms.AdvanceFrame(1,null,true,null);
            var live=farms.Farms[first.id];
            Require(live.Review==first.review+1,"the pending review was not started");
            farms.AdvanceFrame(10,null,false,null);
            var paused=farms.Export();
            var saved=paused.Single(f=>f.id==first.id);
            Require(saved.review==first.review&&saved.wait==0&&saved.parcels.Length==first.parcels.Length,
                "saving an unfinished field skipped a review or committed a field while paused");
            farms.Replace(paused);
            farms.AdvanceFrame(0,null,true,null);
            Require(farms.Farms[first.id].Review==live.Review,"a restored farm skipped the pending review");
            farms.Replace(records);
        }

        static Dictionary<int,int> CheckDistrict(TerrainMap map,int count)
        {
            var entries=AgricultureCheck.CheckRoutes(map);
            var connected=RoadNetwork.ConnectedTo(map.Roads.Roads[CountyRoad]);
            Require(entries.Count==count&&connected.Count==map.Roads.Roads.Count,"missing or orphaned farm access");
            foreach(var farm in map.Farms.Farms.Values)
                Require(map.Farms.AccessFor(farm).Complete&&connected.Contains(farm.AccessRoad)&&
                    map.Roads.SameNetwork(map.Roads.Roads[CountyRoad],map.Roads.Roads[farm.AccessRoad]),
                    $"farm {farm.Id} has no path to town");
            return entries;
        }

        static void CheckBranch(TerrainMap map,FarmSimulation.Farm farm,int first)
        {
            var paths=map.Roads.Roads;
            var path=paths[farm.AccessRoad];
            var end=path.Road.End;
            double length=0;
            var branch=new HashSet<int>();
            while(true)
            {
                Require(path.Road.farmConnector&&path.Road.id>=first&&branch.Add(path.Road.id)&&
                    !RoadNetwork.ProvidesFrontage(path),$"bad private approach to farm {farm.Id}");
                length+=path.Length;
                var parent=paths[path.Road.startRoadId];
                var junction=path.Junctions.FirstOrDefault(j=>j.Roads[path]<2&&j.Roads.ContainsKey(parent));
                Require(junction!=null&&Distance(junction.Point,path.Road.Start)<2&&
                    Distance(parent.At(junction.Roads[parent]).Point,path.Road.Start)<2,
                    $"road {path.Road.id} does not meet its parent at a real junction");
                var tangent=parent.At(junction.Roads[parent]).Direction;
                float dot=Vector2.Dot(tangent,path.Stations[0].Direction);
                if(parent.Road.id<first)
                {
                    Require(Math.Abs(dot)<.87f,$"farm {farm.Id} merges at a glancing angle");
                    foreach(var older in map.Farms.Farms.Values)
                        if(older!=farm)Require(Distance(junction.Point,older.Home)>=350,
                            $"farm {farm.Id} branches onto farm {older.Id}'s private driveway");
                    break;
                }
                Require(dot>.90f,$"sharp reversal on the approach to farm {farm.Id}");
                path=parent;
            }
            Require(length<=1.12*Distance(path.Road.Start,end)&&branch.Count==paths.Keys.Count(id=>id>=first),
                $"avoidable zigzag or extra road on farm {farm.Id}'s approach");
        }

        static double Distance(MapPoint a,MapPoint b)
        {
            double dx=b.X-a.X,dz=b.Z-a.Z;
            return Math.Sqrt(dx*dx+dz*dz);
        }

        static TerrainMap LevelDistrict(out MapPoint origin)
        {
            var world=GeneratedWorld.Generate(new WorldRecipe{type="PL",lakes=0,rivers=0,hills=0,regionalRoads=true});
            var map=new TerrainMap(world:world,manualRoadsOnly:true);
            // Use real procedural water, boundaries and routing. Level only
            // this test strip to isolate the road-sharing decision from grade.
            const double step=TerrainMap.Spacing;
            for(int site=0;site<81;site++)
            {
                int x0=map.SampleCount/2+(site%9-4)*1024;
                int z0=map.SampleCount/2+(site/9-4)*1024;
                var center=new MapPoint(x0*step,z0*step);
                if(world.Counties.Areas.Any(a=>a.IsCity&&a.maxX>=center.X-2400&&a.minX<=center.X+2400&&
                    a.maxZ>=center.Z-500&&a.minZ<=center.Z+4200))continue;
                bool dry=true;
                for(int z=-40;z<=340&&dry;z+=10)
                for(int x=-190;x<=190;x+=10)
                    if(world.Shores.Signed((x0+x)*step,(z0+z)*step)*world.CellSize>=-135){dry=false;break;}
                if(!dry)continue;
                origin=center;
                var edits=new List<TerrainMap.SavedSample>();
                for(int z=-40;z<=340;z++)
                for(int x=-190;x<=190;x++)edits.Add(new TerrainMap.SavedSample{x=x0+x,z=z0+z,height=120});
                map.ApplyRemote(edits.ToArray());
                var network=new RoadNetwork{ExtentMetres=map.ExtentMetres};
                var west=new MapPoint(center.X-2200,center.Z);
                bool Add(int id,RoadType type,MapPoint end)=>network.Add(new RoadRecord{id=id,type=type,generated=true,
                    x0=west.X,z0=west.Z,x1=end.X,z1=end.Z,y0=120.45f,y1=120.45f});
                Require(Add(CountyRoad,RoadType.PavedCounty,new MapPoint(center.X+2200,center.Z))&&
                    Add(TownStreet,RoadType.LocalStreet,new MapPoint(west.X,west.Z-320)),"fixture roads failed");
                map.InstallRegionalRoads(network);
                Require(map.Roads.HasNetworkAccess(map.Roads.Roads[CountyRoad]),"fixture has no public route");
                return map;
            }
            throw new InvalidOperationException("System 05 could not locate a dry strip for the road-sharing test.");
        }
    }
}
#endif
