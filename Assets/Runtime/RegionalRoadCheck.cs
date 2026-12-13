#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Stopwatch=System.Diagnostics.Stopwatch;

namespace ProjectCounty.Foundation
{
    public static class RegionalRoadCheck
    {
        static void Require(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException("Regional roads: "+message);
        }

        // Keep the Windows release gate to one complete procedural network.
        // Run the additional seed sweep independently for route planner changes.
        [MenuItem("Project County/Verify Regional Roads")]
        public static void Verify()
        {
            var recipe=new WorldRecipe{regionalRoads=true};
            var legacy=recipe.Copy();
            legacy.regionalRoads=false;
            Require(recipe.Code==legacy.Code+"-R"&&WorldRecipe.TryParse(legacy.Code,out var old)&&
                !old.regionalRoads&&!WorldRecipe.TryParse(legacy.Code.Replace("PCW6","PCW5")+"-R",out _)&&
                !WorldRecipe.TryParse(recipe.Code+"-R",out _),"incompatible road layer in a legacy or malformed code");
            var unrestricted=recipe.Copy();
            unrestricted.conversion=LandConversion.Unrestricted;
            Require(WorldRecipe.TryParse(unrestricted.Code,out var edited)&&edited.regionalRoads&&
                edited.conversion==LandConversion.Unrestricted&&edited.Code==unrestricted.Code,
                "the farmland setting displaced the road layer");
            AccessAndOverpass();
            Check(recipe,save:true,liveCities:true,surfaceStep:0);
            Debug.Log("System 04 passed. Regional travel, road types, water crossings, farm access, grade separation and saved street edits.");
        }

        [MenuItem("Project County/Verify Regional Road Landscapes")]
        public static void VerifyLandscapes()
        {
            Check(new WorldRecipe{type="PL",counties=4,regionalRoads=true});
            Check(new WorldRecipe{type="RV",seed=4812,rivers=84,lakes=36,hills=67,counties=11,regionalRoads=true},save:true);
            var mountains=new WorldRecipe{type="MT",hills=100,regionalRoads=true};
            Require(Check(mountains)==Check(mountains.Copy()),"the same mountain seed produced two different road networks");
            Check(new WorldRecipe{type="AR",counties=16,regionalRoads=true});
            Debug.Log("System 04 terrain sweep passed. Plains, river valley, mountains, islands and repeat generation.");
        }

        [MenuItem("Project County/Verify Regional Road Water Clearance")]
        public static void VerifyWaterClearance()
        {
            // The largest county count and wet settings make short shoreline
            // clips more likely. Sample both edges every five meters as well.
            Check(new WorldRecipe{type="GL",seed=742196,counties=16,rivers=80,lakes=100,regionalRoads=true},surfaceStep:5);
            Check(new WorldRecipe{type="MX",seed=192356,counties=16,rivers=90,hills=96,ocean=78,regionalRoads=true},surfaceStep:5);
            Check(new WorldRecipe{type="CO",seed=913672,counties=16,lakes=80,ocean=85,regionalRoads=true},surfaceStep:5);
            Check(new WorldRecipe{type="RH",seed=508398,counties=16,rivers=100,lakes=65,hills=100,regionalRoads=true},surfaceStep:5);
            Debug.Log("System 04 water clearance sweep passed. Great Lakes, mixed, coastal and rolling hills.");
        }

        static ulong Check(WorldRecipe recipe,bool save=false,bool liveCities=false,int surfaceStep=15)
        {
            Require(WorldRecipe.TryParse(recipe.Code,out var parsed)&&parsed.regionalRoads&&parsed.Code==recipe.Code,
                "the regional recipe did not round trip");
            var world=GeneratedWorld.Generate(parsed);
            var map=new TerrainMap(world:world,manualRoadsOnly:true);
            var clock=Stopwatch.StartNew();
            map.InstallRegionalRoads(RegionalRoads.Build(world));
            clock.Stop();
            var roads=map.Roads;
            Require(map.StarterRoadsInitialized&&roads.Roads.Count>0,"the completed map opened without roads");
            var kinds=new HashSet<RoadType>();
            var wetBridges=new List<RoadNetwork.Path>();
            int grids=0,bends=0,divided=0,lanes=0;
            double distance=0;
            float steepest=0;
            foreach(var road in roads.Roads.Values)
            {
                var r=road.Road;
                Require(r.generated&&r.type!=RoadType.Interstate&&RoadNetwork.ValidRecord(r),
                    $"unexpected starting road {r.id} ({r.type})");
                kinds.Add(r.type);
                distance+=road.Length;
                if(r.type==RoadType.DividedHighway)divided++;
                if(r.type==RoadType.NarrowLane&&road.Junctions.Count==1)lanes++;
                if(!r.curved&&r.type is (RoadType.RuralGravel or RoadType.PavedCounty)&&
                    (Math.Abs(r.x0-r.x1)<.01||Math.Abs(r.z0-r.z1)<.01))grids++;
                if(r.curved||road.Junctions.Any(j=>j.Arms.Length==2&&
                    Math.Abs(Vector2.Dot(j.Arms[0].Direction,j.Arms[1].Direction))<.995f))bends++;
                // A harmless end-to-end slope can disguise a steep central climb.
                float grade=road.GradePercent;
                if(r.groundProfile is {Length:>1} heights)
                    for(int i=1;i<heights.Length;i++)
                        grade=Math.Max(grade,100*(heights.Length-1)*Math.Abs(heights[i]-heights[i-1])/road.Length);
                if(grade>12.51f)
                    throw new InvalidOperationException($"Regional road {r.id} ({r.type}) grade {grade:F1}% in {recipe.Code}");
                steepest=Math.Max(steepest,grade);
                bool wet=false;
                foreach(var station in road.Stations)
                    wet|=CheckWater(road,station);
                // Small channels can fit between sampled stations. Walk bridge
                // decks at five meters and surface routes in the terrain sweep.
                if(road.Structured||surfaceStep>0)
                {
                    int steps=(int)Math.Ceiling(road.Length/(road.Structured?5:surfaceStep));
                    for(int step=1;step<steps;step++)
                        wet|=CheckWater(road,road.At(road.Length*step/steps));
                }
                if(wet)
                {
                    Require(road.Junctions.Any(j=>j.Roads[road]<2)&&road.Junctions.Any(j=>j.Roads[road]>road.Length-2),
                        $"bridge {r.id} lacks an approach");
                    wetBridges.Add(road);
                }
            }
            var component=new Dictionary<int,int>();
            foreach(var road in roads.Roads.Values)
            {
                int id=road.Road.id;
                if(component.ContainsKey(id))continue;
                foreach(int member in RoadNetwork.ConnectedTo(road))component.Add(member,id);
            }
            // Count actual streets at the town labels, excluding highways and
            // structures that pass overhead. Only live junctions carry a trip.
            var served=new Dictionary<int,int>();
            int sites=0;
            foreach(var area in world.Counties.Areas)
            {
                if(!area.IsCity)continue;
                sites++;
                var nearest=roads.PathsNear(area.Label,500).Where(p=>!p.Structured&&
                    p.Road.type is not (RoadType.RegionalHighway or RoadType.DividedHighway))
                    .Select(p=>(id:p.Road.id,point:p.Nearest(area.Label).Point))
                    .Where(p=>area.Contains(p.point)&&Distance(area.Label,p.point)<=500)
                    .OrderBy(p=>Distance(area.Label,p.point)).FirstOrDefault();
                Require(nearest.id!=0,$"{area.Name} has no usable street at its center on {recipe.Code}");
                int key=component[nearest.id];
                served.TryGetValue(key,out int previous);
                served[key]=previous+1;
            }
            var largest=served.Values.DefaultIfEmpty().Max();
            var laneNetworks=new HashSet<int>();
            foreach(var lane in CheckedLanes(roads))
            {
                int key=component[lane.Road.id];
                Require(served.ContainsKey(key),$"lane {lane.Road.id} cannot reach any town center in {recipe.Code}");
                laneNetworks.Add(key);
            }
            if(liveCities||recipe.type=="AR")
                Require(laneNetworks.Count>1,"the farm access check did not exercise smaller road networks");
            var bridge=wetBridges.FirstOrDefault(b=>served.TryGetValue(component[b.Road.id],out int n)&&n>=2);
            var signature=Signature(roads);
            Debug.Log($"System 04 {recipe.Code} built {roads.Roads.Count} roads ({distance/1609.344:N0} mi) in {clock.Elapsed.TotalSeconds:F2}s. "+
                $"Served {sites} centers in {served.Count} networks, largest {largest}. {wetBridges.Count} crossings, "+
                $"{lanes} dead-end lanes across {laneNetworks.Count} networks, {grids} grid roads, {bends} bends, peak grade {steepest:F1}%. "+
                $"Signature {signature:X16}. "+string.Join(", ",kinds));
            Require(largest>=2&&bends>0,"no two centers share a travel network with turns");
            Require(divided<roads.Roads.Count/10.0,"divided highways dominate the initial network");
            Require(kinds.Contains(RoadType.PavedCounty)&&kinds.Contains(RoadType.RuralGravel)&&
                (kinds.Contains(RoadType.LocalStreet)||kinds.Contains(RoadType.Collector))&&lanes>0,
                "starting roads lack the rural-to-town hierarchy");
            if(recipe.type=="PL")Require(grids>0,"the plains lack straight survey roads");
            if(recipe.type=="AR")Require(served.Count>1,"islands unexpectedly share one road network");
            if(recipe.type=="RV")Require(bridge!=null,"no usable crossing joins river valley towns");
            if(save)RoundTrip(map,bridge??roads.Roads.Values.First(),liveCities?component:null);
            return signature;

            bool CheckWater(RoadNetwork.Path road,RoadNetwork.Station station)
            {
                bool wet=false;
                for(int side=-1;side<=1;side++)
                {
                    var p=station.Offset(side*road.Profile.HalfWidth);
                    if(map.WaterAt(p.X,p.Z,out float level)==0)continue;
                    if(road.Road.structure!=RoadStructure.Bridge||!road.OnSpan(station.Distance)||station.Height<level+2.49f)
                        throw new InvalidOperationException($"System 04 {recipe.Code} road {road.Road.id} ({road.Road.type}, "+
                            $"{road.Road.structure}) wet at {p.X:F1}, {p.Z:F1}, clearance {station.Height-level:F1} m.");
                    wet=true;
                }
                return wet;
            }
        }

        static double Distance(MapPoint a,MapPoint b)
        {
            double dx=a.X-b.X,dz=a.Z-b.Z;
            return Math.Sqrt(dx*dx+dz*dz);
        }

        // Small islands can have local markets of their own. The farm simulation
        // must recognize those connections on a new map, reload and late join.
        static List<RoadNetwork.Path> CheckedLanes(RoadNetwork roads)
        {
            var lanes=new List<RoadNetwork.Path>();
            foreach(var path in roads.Roads.Values)
            {
                if(!path.Road.generated||path.Road.type!=RoadType.NarrowLane)continue;
                Require(roads.HasNetworkAccess(path),$"farm access was denied on generated lane {path.Road.id}");
                lanes.Add(path);
            }
            return lanes;
        }

        // The check deliberately examines the reconstructed graph, not just
        // the serialized records. A changed ramp, curve, or junction fails it.
        static ulong Signature(RoadNetwork roads)
        {
            ulong hash=14695981039346656037UL;
            void Mix(long n)=>hash=unchecked((hash^(ulong)n)*1099511628211UL);
            void Point(MapPoint p){Mix((long)Math.Round(p.X*1000));Mix((long)Math.Round(p.Z*1000));}
            foreach(var road in roads.Roads.Values.OrderBy(r=>r.Road.id))
            {
                var r=road.Road;
                Mix(r.id);Mix((int)r.type);Mix(r.generated?1:0);Mix((int)r.structure);
                Mix((long)Math.Round(road.SpanStart*100));Mix((long)Math.Round(road.SpanEnd*100));
                Mix(road.Stations.Length);
                foreach(var s in road.Stations)
                {
                    Point(s.Point);Mix((long)Math.Round(s.Height*100));
                }
                Mix(road.Junctions.Count);
                foreach(var j in road.Junctions.OrderBy(j=>j.Roads[road]))
                {
                    Point(j.Point);Mix(j.Roads.Count);
                    foreach(var id in j.Roads.Keys.Select(p=>p.Road.id).OrderBy(id=>id))Mix(id);
                }
            }
            return hash;
        }

        static void RoundTrip(TerrainMap map,RoadNetwork.Path focus,Dictionary<int,int> components)
        {
            var middle=focus.At(focus.Length*.5f).Point;
            var game=new GameState{focusX=middle.X,focusZ=middle.Z,pitch=70,range=1000,roadOverlay=true,structureOverlay=true};
            var root=Path.Combine(Path.GetTempPath(),"County-Regional-"+Guid.NewGuid().ToString("N"));
            var slots=new GameSaves(root);
            using var session=new TerrainSession(map);
            var seats=components==null?null:FoundSeats(map,session,components);
            var tail=map.Roads.Roads.Values.First(p=>p.Road.type==RoadType.NarrowLane&&p.Junctions.Count==1);
            int removed=tail.Road.id;
            session.RemoveRoad(removed);
            Require(!map.Roads.Roads.ContainsKey(removed),"the player could not erase a generated lane");
            int added=0;
            // Use one ordinary construction command on existing town frontage.
            foreach(var area in map.Jurisdictions.Areas)
            {
                if(!area.IsCity)continue;
                var p=area.Label;
                var request=RoadRequest.Between(new MapPoint(p.X-65,p.Z+75),new MapPoint(p.X+65,p.Z+75),
                    null,type:RoadType.LocalStreet);
                if(session.BuildRoad(request,path=>added=path?.Road.id??0))break;
            }
            Require(added>0&&added!=removed,"could not build a player street after generation");
            ulong expected=Signature(map.Roads);
            try
            {
                slots.Write(map,null,game,"Regional routes");
                var saved=slots.Read(slots.List().Single(),map);
                map.LoadSave(saved);
                CheckedLanes(map.Roads);
                Require(saved.game.focusX==middle.X&&saved.game.focusZ==middle.Z&&map.StarterRoadsInitialized&&
                    !map.Roads.Roads.ContainsKey(removed)&&!map.Roads.Roads[added].Road.generated&&
                    Signature(map.Roads)==expected,"a reload changed the camera, road geometry, junctions or player edits");
            }
            finally {if(Directory.Exists(root))Directory.Delete(root,true);}
            Debug.Log($"System 04 saved and reloaded {map.Roads.Roads.Count} roads at {focus.Road.structure} {focus.Road.id}.");
            if(seats!=null)CheckLateJoin(map,session,expected,seats);
        }

        static TownRecord[] FoundSeats(TerrainMap map,TerrainSession session,Dictionary<int,int> components)
        {
            int labels=0;
            foreach(var area in map.BaseJurisdictions.Areas)
            {
                if(!area.IsCountySeat)continue;
                labels++;
                session.PlaceTown(area.Label);
            }
            var seats=map.Towns.Towns.Values.Where(t=>t.Limits.IsCountySeat&&components.ContainsKey(t.Roads[0])).ToArray();
            Require(seats.Length>=4,$"only {seats.Length} of {labels} county seats accepted a player city on existing roads");
            var linked=seats.GroupBy(t=>components[t.Roads[0]]).OrderByDescending(g=>g.Count()).First().ToArray();
            Require(linked.Length>=2,"player cities founded on the survey are disconnected");
            double interval=TownGrowthRules.Current.tuning.version_one.growth_interval_seconds;
            double start=session.Clock.Seconds;
            for(int i=1;i<=3&&!linked.Any(t=>t.Homes.Count>3);i++)
                map.Towns.Advance(start+i*(interval+.1),session.WaterCover);
            Require(linked.Any(t=>t.Homes.Count>3),"the connected player cities could not grow on surveyed streets");
            Debug.Log($"System 04 founded {seats.Length}/{labels} county seats on existing roads. "+
                $"{linked.Length} share a network with {linked.Sum(t=>t.Homes.Count)} homes after growth.");
            return linked.Select(t=>map.Towns.Export(t)).ToArray();
        }

        static void CheckLateJoin(TerrainMap map,TerrainSession host,ulong expected,TownRecord[] seats)
        {
            CheckAccess(map);
            // Start with the same terrain but no roads. The host must transmit
            // the complete edited network before releasing the guest to play.
            var copy=new TerrainMap(world:map.World,manualRoadsOnly:true);
            using var guest=new TerrainSession(copy);
            host.SetSimulationSpeed(0);
            host.Host(0);
            guest.Join("127.0.0.1",host.Port);
            var timer=Stopwatch.StartNew();
            while(!guest.Ready&&timer.ElapsedMilliseconds<15000)
            {
                host.Pump();guest.Pump();System.Threading.Thread.Sleep(8);
            }
            Require(guest.Ready&&!guest.GeneratingRoads&&guest.SimulationSpeed==0&&copy.StarterRoadsInitialized&&
                copy.World?.Recipe.Code==map.World.Recipe.Code&&Signature(copy.Roads)==expected,
                "a late join did not restore the edited regional network. "+guest.Status+" / "+guest.GeneratedRoadStatus);
            CheckedLanes(copy.Roads);
            CheckAccess(copy);
            Debug.Log($"System 04 guest restored {copy.Roads.Roads.Count} roads and travel between {seats.Length} player cities.");

            void CheckAccess(TerrainMap region)
            {
                var reached=RoadNetwork.ConnectedTo(region.Roads.Roads[seats[0].roads[0]]);
                foreach(var seat in seats)
                {
                    Require(region.Towns.Towns.TryGetValue(seat.id,out var town)&&town.Limits.IsCountySeat&&
                        town.Roads[0]==seat.roads[0]&&town.Homes.Count==seat.homes.Length&&
                        town.Homes.All(h=>reached.Contains(h.parcel.roadId)),
                        $"a home in city {seat.id} lost its route to the other player cities");
                }
            }
        }

        static void AccessAndOverpass()
        {
            var map=new TerrainMap();
            using var session=new TerrainSession(map);
            double middle=TerrainMap.Extent*.5;
            var center=new MapPoint(TerrainMap.ShoreX(middle)+21500,middle+8000);
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            map.BeginStroke();map.Dab(center,1900,1,7,BrushMode.Flatten,100);map.EndStroke();
            RoadNetwork.Path Build(MapPoint from,MapPoint to,RoadType type,RoadStructure structure=RoadStructure.Surface)
            {
                var request=RoadRequest.Between(from,to,null,type:type);
                request.structure=structure;
                RoadNetwork.Path road=null;
                Require(session.BuildRoad(request,p=>road=p)&&road!=null,"could not build "+type+" for access test");
                return road;
            }
            var county=Build(At(-350,0),At(350,0),RoadType.RuralGravel);
            Build(At(350,0),At(350,-265),RoadType.RuralGravel);
            Require(map.Farms.TryFoundOffRoad(At(0,500),_=>false),"the isolated farm could not establish access");
            var farm=map.Farms.Farms[1];
            var lane=map.Roads.Roads[farm.AccessRoad];
            Require(lane.Junctions.Count==1&&Distance(lane.Road.End,farm.Home)<30&&
                RoadNetwork.ConnectedTo(lane).Contains(county.Road.id),"a farm's dead end lost road access");
            var lower=Build(At(-300,-750),At(300,-750),RoadType.LocalStreet);
            var bridge=Build(At(0,-1100),At(0,-400),RoadType.PavedCounty,RoadStructure.Bridge);
            Require(bridge.OnSpan(350)&&!RoadNetwork.ConnectedTo(lower).Contains(bridge.Road.id),
                "a road passing under a bridge became a junction");
            Build(At(0,-1100),At(-300,-750),RoadType.Collector);
            Require(RoadNetwork.ConnectedTo(lower).Contains(bridge.Road.id),
                "a real connecting road did not permit travel between the two levels");
        }
    }
}
#endif
