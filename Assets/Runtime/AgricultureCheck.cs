#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEditor;
using UnityEngine;
using Stopwatch=System.Diagnostics.Stopwatch;

namespace ProjectCounty.Foundation
{
    public static class AgricultureCheck
    {
        static void Require(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException("System 05: "+message);
        }

        [MenuItem("Project County/Verify Regional Farms")]
        public static void Verify()=>Check(new WorldRecipe{type="PL",regionalRoads=true},true);

        [MenuItem("Project County/Verify Mountain Farms")]
        public static void VerifyHills()=>Check(new WorldRecipe{type="MT",seed=180129,hills=100,regionalRoads=true},false);

        static void Check(WorldRecipe recipe,bool edit)
        {
            Debug.Log($"System 05 surveying {recipe.Code}");
            var world=GeneratedWorld.Generate(recipe);
            var timer=Stopwatch.StartNew();
            var map=FarmSimulation.BuildRegion(world,CancellationToken.None,null);
            var farms=map.Farms.Farms;
            Debug.Log($"System 05 {recipe.Code} built {farms.Count} farms and {map.Roads.Roads.Count} road segments in {timer.Elapsed.TotalSeconds:F2}s");
            Require(!map.AutomaticFarmsEnabled,"regional generation enabled automatic farm growth");
            Require(farms.Count>=(edit?40:5),"missing regional holdings");
            var uses=new HashSet<FarmLand>();
            var counties=new HashSet<string>();
            var bins=new int[7];
            int remote=0,plots=0;
            double total=0;
            foreach(var farm in farms.Values)
            {
                Require(farm.Fields.Count>=2&&map.Farms.AccessFor(farm).Complete,$"farm {farm.Id} lacks a working route");
                var entry=map.Roads.Roads[farm.AccessRoad];
                Require(map.Roads.HasNetworkAccess(entry)&&!entry.Structured&&
                    entry.Road.type is RoadType.RuralGravel or RoadType.NarrowLane or RoadType.PavedCounty,
                    $"farm {farm.Id} has no accessible entrance");
                if(entry.Road.farmConnector)remote++;
                var county=map.Jurisdictions.CountyAt(farm.Home);
                if(county!=null)counties.Add(county.Id);
                Require(map.Jurisdictions.CityAt(farm.Home)==null&&map.WaterKind(farm.Home.X,farm.Home.Z)==0,
                    $"farm {farm.Id} sits in a city or water");
                double acres=farm.Acres;
                bins[acres<20?0:acres<60?1:acres<160?2:acres<320?3:acres<640?4:acres<1280?5:6]++;
                total+=farm.HoldingAcres;
                Require(farm.YardAcres>0&&Math.Abs(farm.HoldingAcres-farm.YardAcres-acres)<.00001,
                    $"incorrect home area on farm {farm.Id}");
                foreach(FarmLand use in Enum.GetValues(typeof(FarmLand)))
                {
                    double area=farm.Fields.Where(p=>p.Record.land==use).Sum(p=>p.Acres);
                    Require(Math.Abs(farm.Area(use)-area)<.00001,$"incorrect {use} area on farm {farm.Id}");
                    if(area>0)uses.Add(use);
                }
                Require(Math.Abs(farm.Fields.Sum(p=>p.Acres)-acres)<.00001,$"incorrect total on farm {farm.Id}");
                foreach(var field in farm.Fields)
                {
                    plots++;
                    var b=field.Bounds;
                    foreach(var other in map.Farms.PlotsIn(b.Left,b.Bottom,b.Right,b.Top))
                    {
                        if(other.Owner.Id<farm.Id||other.Owner==farm&&other.Record.id<=field.Record.id)continue;
                        Require(!FarmPlotGeometry.Overlaps(field.Paths,other.Paths),
                            $"fields overlap at {farm.Id}/{field.Record.id} and {other.Owner.Id}/{other.Record.id}");
                    }
                    Require(map.WaterKind(field.Center.X,field.Center.Z)==0,$"wet field {farm.Id}/{field.Record.id}");
                    foreach(var vertex in field.Outline)
                        Require(map.WaterKind(vertex.x,vertex.z)==0,$"field {farm.Id}/{field.Record.id} extends into water");
                }
            }
            Debug.Log($"System 05 {plots} parcels, {total:F0} acres, {counties.Count} counties, {remote} remote holdings, size bins {string.Join("/",bins)}");
            Require(remote>0&&farms.Count>remote,"expected roadside farms and farms reached by new gravel roads");
            Require(counties.Count>=2,"farms confined to one county");
            if(edit)Require(uses.IsSupersetOf(new[]{FarmLand.Wheat,FarmLand.Woodland,FarmLand.Orchard,FarmLand.Pasture})&&
                bins.Count(n=>n>0)>=4,"missing farm sizes or land uses");
            var entrances=CheckRoutes(map);
            if(edit)Require(entrances.Values.Distinct().Count()<entrances.Count,
                "the plains seed built a separate public entrance for every remote farm");
            if(edit)CheckManagement(map);
            RoundTrip(map);
            CheckSharedRegion(map);
            if(edit)CheckLiveFarms(map);
            Debug.Log($"System 05 passed {recipe.Code} in {timer.Elapsed.TotalSeconds:F2}s");
        }

        static void CheckSharedRegion(TerrainMap map)
        {
            bool Wet(MapPoint p)=>map.WaterKind(p.X,p.Z)!=0;
            var lane=map.Roads.Roads.Values.First(path=>path.Road.farmConnector&&!path.Structured&&
                path.Length>600&&!map.Roads.PathsNear(path.At(path.Length*.5f).Point,185).Any(p=>!p.Road.farmConnector));
            var near=lane.At(lane.Length*.5f).Offset(25);
            Require(!map.Towns.PlanRural(near,RuralLayout.Roadside,Wet,out _,out _),
                "a farm connection became public frontage for a rural home");
            int roads=map.Roads.Roads.Count;
            foreach(var street in map.Roads.Roads.Values)
            {
                if(street.Road.farmConnector||street.Structured||street.Length<500)continue;
                var site=street.At(street.Length*.5f).Offset(24);
                if(map.Towns.PlanRural(site,RuralLayout.Deep,Wet,out _,out _,true))break;
            }
            Require(map.Towns.RuralHomes==1&&map.Roads.Roads.Count==roads,
                "rural home did not retain its own private driveway");
            using var host=new TerrainSession(map);
            var copy=new TerrainMap(world:map.World,manualRoadsOnly:true);
            using var guest=new TerrainSession(copy);
            host.SetSimulationSpeed(0);
            host.Host(0);
            guest.Join("127.0.0.1",host.Port);
            var clock=Stopwatch.StartNew();
            while(!guest.Ready&&clock.Elapsed.TotalSeconds<30)
            {
                host.Pump();guest.Pump();Thread.Sleep(5);
                if(guest.Status=="Disconnected from host")break;
            }
            Require(guest.Ready&&copy.Towns.RuralHomes==1&&copy.Roads.Roads.Count==roads&&
                copy.Farms.Farms.Count==map.Farms.Farms.Count,
                $"late join received {copy.Roads.Roads.Count} roads, {copy.Farms.Farms.Count} farms, {copy.Towns.RuralHomes} rural homes. {guest.Status}");
            foreach(var farm in map.Farms.Farms.Values)
            {
                var replica=copy.Farms.Farms[farm.Id];
                Require(replica.AccessRoad==farm.AccessRoad&&replica.Fields.Count==farm.Fields.Count&&
                    copy.Farms.AccessFor(replica).Complete,"guest has an incomplete holding "+farm.Id);
            }
            Debug.Log($"System 05 guest received {roads} roads, {copy.Farms.Farms.Count} farms and a private rural driveway");
        }

        static void CheckLiveFarms(TerrainMap map)
        {
            bool Wet(MapPoint p)=>map.WaterKind(p.X,p.Z)!=0;
            var farms=map.Farms.Farms;
            int last=farms.Keys.Max(),roads=map.Roads.Roads.Count;
            Require(map.ManualRoadsOnly,"expected the workshop's road policy");
            for(int i=0;i<=12;i++)map.Farms.AdvanceFrame(i,Wet,false,null);
            Require(farms.Keys.Max()==last&&map.Roads.Roads.Count==roads,"an inactive survey changed the region");
            var elapsed=Stopwatch.StartNew();
            for(int tick=13;tick<240&&elapsed.Elapsed.TotalSeconds<15;tick++)
            {
                map.Farms.AdvanceFrame(tick,Wet,true,null);
                if(map.Roads.Roads.Count==roads){Thread.Sleep(10);continue;}
                var farm=farms[farms.Keys.Max()];
                Require(farm.Id>last&&map.Roads.Roads[farm.AccessRoad].Road.farmConnector&&
                    map.Farms.AccessFor(farm).Complete,"live survey left a disconnected farm or orphaned lane");
                Require(map.Roads.Remove(farm.AccessRoad)&&!map.Farms.AccessFor(farm).YardConnected,
                    "deleted access still serves an outlying farm");
                Debug.Log($"System 05 live survey built and verified farm {farm.Id} on tick {tick}");
                return;
            }
            Require(false,"outlying farms never appeared after resuming the simulation");
        }

        // The first gravel leg off the public road identifies an entrance.
        // Several unrelated entrances can share a county road ID.
        internal static Dictionary<int,int> CheckRoutes(TerrainMap map)
        {
            var surveyed=new HashSet<int>();
            var entrances=new Dictionary<int,int>();
            // Follow each driveway backwards through real junctions to the
            // public road. Proximity alone cannot show a connected route.
            foreach(var farm in map.Farms.Farms.Values)
            {
                var path=map.Roads.Roads[farm.AccessRoad];
                if(!path.Road.farmConnector)continue;
                var end=path.Road.End;
                double x=end.X-farm.Home.X,z=end.Z-farm.Home.Z;
                Require(x*x+z*z<=42*42,$"last gravel segment stops short of farm {farm.Id}");
                var visited=new HashSet<int>();
                while(path.Road.farmConnector)
                {
                    Require(visited.Add(path.Road.id),$"cyclic farm road to farm {farm.Id}");
                    surveyed.Add(path.Road.id);
                    Require(map.Roads.Roads.TryGetValue(path.Road.startRoadId,out var previous)&&
                        path.Junctions.Any(j=>j.Roads[path]<=2&&j.Roads.ContainsKey(previous)&&
                            previous.Junctions.Contains(j)),$"broken junction on farm road {path.Road.id}");
                    if(!previous.Road.farmConnector)entrances.Add(farm.Id,path.Road.id);
                    path=previous;
                }
                Require(!path.Structured&&path.Road.type is not (RoadType.DividedHighway or RoadType.Interstate),
                    $"farm {farm.Id} lacks a public road connection");
            }
            int count=0;
            float steepest=0;
            double meters=0;
            foreach(var path in map.Roads.Roads.Values)
            {
                var road=path.Road;
                if(!road.farmConnector)continue;
                count++;
                meters+=path.Length;
                Require(surveyed.Contains(road.id),$"gravel road {road.id} has no farm");
                Require(road.type==RoadType.RuralGravel&&RoadNetwork.ValidRecord(road)&&map.Roads.HasNetworkAccess(path),
                    $"invalid gravel access road {road.id}");
                Require(!map.Farms.BlocksRoad(path)&&map.Farms.PlanCuts(path).Length==0,
                    $"farm road {road.id} cuts through a yard or plot");
                float grade=path.GradePercent;
                if(road.groundProfile is {Length:>1} heights)
                    for(int i=1;i<heights.Length;i++)
                        grade=Math.Max(grade,100*(heights.Length-1)*Math.Abs(heights[i]-heights[i-1])/path.Length);
                Require(float.IsFinite(grade)&&grade<=12.4f,$"farm road {road.id} grade {grade:F3}%");
                steepest=Math.Max(steepest,grade);
                int steps=(int)Math.Ceiling(path.Length/10);
                for(int i=0;i<=steps;i++)
                {
                    var station=path.At(path.Length*i/steps);
                    for(int side=-1;side<=1;side++)
                    {
                        var p=station.Offset(side*path.Profile.HalfWidth);
                        if(map.WaterAt(p.X,p.Z,out float level)==0)continue;
                        Require(road.structure==RoadStructure.Bridge&&path.OnSpan(station.Distance)&&station.Height>=level+2.49f,
                            $"farm road {road.id} floods at {p.X:F1}, {p.Z:F1}");
                    }
                }
            }
            Require(count>0,"no new gravel roads");
            var groups=entrances.Values.GroupBy(id=>id).Select(g=>g.Count()).ToArray();
            Require(groups.Length>0,"no farm connected to a public road");
            Debug.Log($"System 05 checked {count} gravel segments, maximum grade {steepest:F2}%, "+
                $"{entrances.Count} farms, public entrances {groups.Length}, {groups.Count(n=>n>1)} shared, "+
                $"largest group {groups.Max()}, {meters/entrances.Count:F0} m of new gravel per farm");
            return entrances;
        }

        static void CheckManagement(TerrainMap map)
        {
            using var session=new TerrainSession(map);
            var farms=map.Farms.Farms;
            int initial=farms.Count;
            double before=farms.Values.Sum(f=>f.HoldingAcres);
            string status="no candidate";
            foreach(var farm in farms.Values.ToArray())
            {
                foreach(var plot in farm.Fields.OrderByDescending(p=>p.Acres).ToArray())
                {
                    if(!session.TryDivide(farm.Id,plot.Record.id,out status))continue;
                    Require(farms.Count==initial+1&&map.Farms.AccessFor(farm).Complete,"division lost access to parent farm");
                    var child=farms[farms.Keys.Max()];
                    Require(map.Farms.AccessFor(child).Complete,"division created inaccessible holding");
                    Require(Math.Abs(farms.Values.Sum(f=>f.HoldingAcres)-before)<.00001,"unexpected land change on division");
                    Require(session.SetFarmOperator(child.Id,farm.Id,out status)&&child.OperatorId==farm.Id,
                        "unable to group farms: "+status);
                    Require(session.SetFarmOperator(child.Id,child.Id,out status)&&child.OperatorId==child.Id,
                        "unable to restore independent operation: "+status);
                    Require(session.SetFarmOperator(child.Id,farm.Id,out status),"unable to regroup after leaving: "+status);
                    Require(session.SetFarmOperator(farm.Id,farm.Id,out status)&&child.OperatorId==child.Id,
                        "a departing operator left a farm without a manager: "+status);
                    Require(session.SetFarmOperator(farm.Id,child.Id,out status)&&farm.OperatorId==child.Id,
                        "unable to assign the new operator: "+status);
                    return;
                }
            }
            Require(false,"no farm could be divided: "+status);
        }

        static void RoundTrip(TerrainMap map)
        {
            var focus=map.StartingPoint;
            var save=map.CreateSave(null,new GameState{range=1200,pitch=60,focusX=focus.X,focusZ=focus.Z});
            var restored=new TerrainMap(world:map.World);
            restored.LoadSave(TerrainMap.ParseSave(save,map));
            Require(restored.Farms.Farms.Count==map.Farms.Farms.Count&&restored.Roads.Roads.Count==map.Roads.Roads.Count,
                "farm or road count changed on load");
            foreach(var farm in map.Farms.Farms.Values)
            {
                var other=restored.Farms.Farms[farm.Id];
                Require(other.OperatorId==farm.OperatorId&&other.AccessRoad==farm.AccessRoad&&
                    other.Fields.Count==farm.Fields.Count&&Math.Abs(other.HoldingAcres-farm.HoldingAcres)<.00001&&
                    restored.Farms.AccessFor(other).Complete,$"farm {farm.Id} changed on load");
                foreach(var plot in farm.Fields)
                {
                    var copy=other.byId[plot.Record.id];
                    Require(copy.Record.land==plot.Record.land&&copy.Record.rowAngle==plot.Record.rowAngle&&
                        copy.Paths.Count==plot.Paths.Count&&Math.Abs(copy.Acres-plot.Acres)<.00001,
                        $"parcel {farm.Id}/{plot.Record.id} changed on load");
                    for(int i=0;i<plot.Paths.Count;i++)
                        Require(copy.Paths[i].SequenceEqual(plot.Paths[i]),$"field outline changed on farm {farm.Id}");
                }
            }
        }
    }
}
#endif
