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
                !old.regionalRoads&&!WorldRecipe.TryParse(new WorldRecipe{version=5}.Code+"-R",out _)&&
                !WorldRecipe.TryParse(recipe.Code+"-R",out _),"incompatible road layer in a legacy or malformed code");
            var unrestricted=recipe.Copy();
            unrestricted.conversion=LandConversion.Unrestricted;
            Require(WorldRecipe.TryParse(unrestricted.Code,out var edited)&&edited.regionalRoads&&
                edited.conversion==LandConversion.Unrestricted&&edited.Code==unrestricted.Code,
                "the farmland setting displaced the road layer");
            AccessAndOverpass();
            SeparateTownNetworks();
            Check(recipe,save:true,liveCities:true,surfaceStep:0);
            Debug.Log("System 04 passed. Regional travel, road types, water crossings, farm access, grade separation and saved street edits.");
        }

        const string MountainCapture="PCW6-MT-255011-50-50-73-50-08-R";
        const string SwitchbackCapture="PCW6-MT-180129-50-50-100-50-08-R";
        const string EntranceCapture="PCW6-MT-994664-50-50-100-50-08-R";

        [MenuItem("Project County/Verify City Road Entrances")]
        public static void VerifyEntrances()
        {
            Require(WorldRecipe.TryParse(EntranceCapture,out var recipe),"invalid city entrance code");
            Check(recipe);
        }

        [MenuItem("Project County/Verify Mountain Switchbacks")]
        public static void VerifySwitchbacks()
        {
            Require(WorldRecipe.TryParse(SwitchbackCapture,out var recipe),"invalid mountain switchback code");
            Check(recipe);
        }

        [MenuItem("Project County/Verify Mountain Road Capture")]
        public static void VerifyMountainCapture()
        {
            Require(WorldRecipe.TryParse(MountainCapture,out var recipe),"invalid mountain capture code");
            Check(recipe);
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
            // The original maximum and wet settings make short shoreline
            // clips more likely. Sample both edges every five meters as well.
            Check(new WorldRecipe{type="GL",seed=742196,counties=16,rivers=80,lakes=100,regionalRoads=true},surfaceStep:5);
            Check(new WorldRecipe{type="MX",seed=192356,counties=16,rivers=90,hills=96,ocean=78,regionalRoads=true},surfaceStep:5);
            Check(new WorldRecipe{type="CO",seed=913672,counties=16,lakes=80,ocean=85,regionalRoads=true},surfaceStep:5);
            Check(new WorldRecipe{type="RH",seed=508398,counties=16,rivers=100,lakes=65,hills=100,regionalRoads=true},surfaceStep:5);
            Debug.Log("System 04 water clearance sweep passed. Great Lakes, mixed, coastal and rolling hills.");
        }

        [MenuItem("Project County/Verify Regional Roads in 300 Counties")]
        public static void VerifyDense()
        {
            var recipe=new WorldRecipe{version=9,type="PL",seed=360183,counties=300,states=4,regionalRoads=true};
            Check(recipe,save:true,liveCities:true,surfaceStep:0);
            // A narrow tributary near a site on this seed passed the original
            // 25 m frontage samples but left no room for a starting road.
            var valley=GeneratedWorld.Generate(new WorldRecipe{version=9,type="RV",seed=360183,
                counties=300,hills=100,regionalRoads=true});
            var survey=new RegionalRouting(new TerrainMap(world:valley,manualRoadsOnly:true),default);
            foreach(var site in valley.Counties.Areas.Where(a=>a.IsCity))
            {
                Require(RegionalRoads.HasStarterStreet(survey,site.Label),"no starter street at "+site.Name);
            }
            Debug.Log("System 04 passed. All 300 county seats served, road edits restored and network replicated.");
        }

        static ulong Check(WorldRecipe recipe,bool save=false,bool liveCities=false,int surfaceStep=15)
        {
            Require(WorldRecipe.TryParse(recipe.Code,out var parsed)&&parsed.regionalRoads&&parsed.Code==recipe.Code,
                "the regional recipe did not round trip");
            var world=GeneratedWorld.Generate(parsed);
            var map=new TerrainMap(world:world,manualRoadsOnly:true);
            if(world.Recipe.counties>16)
            {
                Require(world.Counties.Areas.Where(a=>a.IsCountySeat).Select(a=>a.CountyId).Distinct().Count()==world.Recipe.counties,
                    "the road survey is missing seats");
                // Cancel after constructing the town streets. A retry must
                // start clean, without installing any partial network.
                using var stop=new System.Threading.CancellationTokenSource();
                try
                {
                    RegionalRoads.Build(world,stop.Token,(fraction,_)=>{if(fraction>0)stop.Cancel();});
                    throw new InvalidOperationException("The cancelled road survey returned a partial network.");
                }
                catch(OperationCanceledException error)when(error.CancellationToken==stop.Token){}
                Require(!map.StarterRoadsInitialized&&map.Roads.Roads.Count==0,"cancellation modified the map");
            }
            var clock=Stopwatch.StartNew();
            map.InstallRegionalRoads(RegionalRoads.Build(world));
            clock.Stop();
            var roads=map.Roads;
            Require(roads.ExtentMetres==recipe.ExtentMetres,"road network uses a different scale from the map");
            if(recipe.version>=7)
            {
                var crossing=new RoadRecord{id=roads.NextId,type=RoadType.RuralGravel,
                    x0=map.ExtentMetres-50,x1=map.ExtentMetres+50,z0=500,z1=500,y0=100,y1=100};
                var older=new WorldRecipe{version=6};
                Require(RoadNetwork.ValidRecord(crossing,older.ExtentMetres)&&!roads.Add(crossing,false),
                    "a road crossing the 500-mile edge must only fit the older, larger map");
            }
            if(recipe.Code==SwitchbackCapture)CheckSwitchbacks(roads);
            if(recipe.Code==EntranceCapture)CheckEntrances(map);
            Require(map.StarterRoadsInitialized&&roads.Roads.Count>0,"the completed map opened without roads");
            var kinds=new HashSet<RoadType>();
            var wetBridges=new List<RoadNetwork.Path>();
            int grids=0,bends=0,divided=0,lanes=0;
            double distance=0;
            float steepest=0;
            foreach(var road in roads.Roads.Values)
            {
                var r=road.Road;
                Require(r.generated&&r.type!=RoadType.Interstate&&RoadNetwork.ValidRecord(r,map.ExtentMetres),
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
            var places=new List<(int component,JurisdictionMap.Area city)>();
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
                places.Add((key,area));
                served.TryGetValue(key,out int previous);
                served[key]=previous+1;
            }
            var largest=served.Values.DefaultIfEmpty().Max();
            var regional=roads.Roads.Values.Where(p=>p.Road.type is RoadType.RegionalHighway or RoadType.PavedCounty or RoadType.RuralGravel)
                .Select(p=>component[p.Road.id]).ToHashSet();
            foreach(var place in places)
                Require(regional.Contains(place.component),$"{place.city.Name} has no route beyond its streets in {recipe.Code}");
            if(largest<sites)
            {
                int main=served.OrderByDescending(k=>k.Value).First().Key;
                var samples=places.Where(p=>p.component!=main).OrderBy(p=>served[p.component]).ThenBy(p=>p.component)
                    .GroupBy(p=>p.component).Take(20).Select(group=>group.First())
                    .Select(p=>$"{p.component}/{served[p.component]} {p.city.SettlementType} {p.city.Name} ({p.city.Label.X:F0},{p.city.Label.Z:F0})");
                Debug.Log($"{recipe.Code} has {sites} centers, {served.Count} networks, main {main}/{largest}. Other networks (root/size) "+string.Join(" | ",samples));
            }
            var laneNetworks=new HashSet<int>();
            foreach(var lane in CheckedLanes(roads))
            {
                int key=component[lane.Road.id];
                Require(served.ContainsKey(key),$"lane {lane.Road.id} cannot reach any town center in {recipe.Code}");
                laneNetworks.Add(key);
            }
            var bridge=wetBridges.FirstOrDefault(b=>served.TryGetValue(component[b.Road.id],out int n)&&n>=2);
            var signature=Signature(roads);
            Debug.Log($"System 04 {recipe.Code} built {roads.Roads.Count} roads ({distance/1609.344:N0} mi) in {clock.Elapsed.TotalSeconds:F2}s. "+
                $"Served {sites} centers. Networks {served.Count}, largest {largest}. {wetBridges.Count} crossings, "+
                $"{lanes} dead-end lanes, farm networks {laneNetworks.Count}, {grids} grid roads, {bends} bends, peak grade {steepest:F1}%. "+
                $"Signature {signature:X16}. "+string.Join(", ",kinds));
            Require(largest>=2&&bends>0,"no two centers share a travel network with turns");
            if(recipe.Code==MountainCapture)CheckBranches(roads);
            if(!recipe.HasOcean)
                Require(largest==sites,$"only {largest}/{sites} centers reach the main road network in {recipe.Code}");
            Require(divided<roads.Roads.Count/10.0,"divided highways dominate the initial network");
            Require(kinds.Contains(RoadType.PavedCounty)&&kinds.Contains(RoadType.RuralGravel)&&
                (kinds.Contains(RoadType.LocalStreet)||kinds.Contains(RoadType.Collector))&&lanes>0,
                "starting roads lack the rural-to-town hierarchy");
            if(recipe.type=="PL")Require(grids>0,"the plains lack straight survey roads");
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

        static void CheckEntrances(TerrainMap map)
        {
            var focus=new MapPoint(282512.46,824706.80);
            var turns=new List<float>();
            int local=0;
            foreach(var path in map.Roads.Roads.Values)
            {
                if(path.Road.type is not (RoadType.LocalStreet or RoadType.Collector or RoadType.Arterial))continue;
                foreach(var node in path.Junctions)
                {
                    if(node.Arms.Length!=2)continue;
                    var a=node.Arms[0];var b=node.Arms[1];
                    var approach=(a.Road==path?b:a).Road;
                    if(approach.Road.type is not (RoadType.RegionalHighway or RoadType.RuralGravel or RoadType.PavedCounty))continue;
                    float angle=Vector2.Angle(a.Direction,-b.Direction);
                    turns.Add(angle);
                    if(Distance(focus,node.Point)>350)continue;
                    local++;
                    Require(angle<1&&approach.Road.cubic&&approach.CurveAngle>5,
                        $"abrupt or missing curve at street {path.Road.id} and approach {approach.Road.id}");
                }
            }
            Debug.Log($"City entrances {turns.Count}, {turns.Count(t=>t>1)} above 1 degree, {local} local, worst {turns.DefaultIfEmpty().Max():F2}");
            Require(local==4,"the four Coal Hollow entrances are no longer present");
            Require(turns.All(t=>t<=1),"a two-arm street entrance has an abrupt change of direction");
            int samples=0;
            float minGap=float.PositiveInfinity,minBurial=float.PositiveInfinity;
            foreach(var path in map.Roads.Roads.Values)
            {
                if(path.Structured||path.Road.type!=RoadType.RuralGravel)continue;
                float w=path.Profile.HalfWidth;
                // Sample the same shoulder and outer edge used by RoadView,
                // skipping the separately meshed intersections and bridges.
                for(float t=0;t<path.Length;t+=path.Road.curved?2:25)
                {
                    bool junction=false;
                    foreach(var j in path.Junctions)
                        if(j.Paved&&Math.Abs(j.Roads[path]-t)<25){junction=true;break;}
                    if(junction)continue;
                    var s=path.At(t);
                    float y=path.Profile.Elevation(s.Height,w);
                    for(int side=-1;side<=1;side+=2)
                    {
                        minGap=Math.Min(minGap,y-Land(s.Offset(w*side)));
                        float terrain=Land(s.Offset((w+RoadView.BankRun)*side));
                        minBurial=Math.Min(minBurial,terrain-(y-RoadView.BankDrop));
                        samples++;
                    }
                }
            }
            Debug.Log($"Gravel roadbed {samples} samples, minimum shoulder clearance {minGap:F2} m, minimum bank burial {minBurial:F2} m");
            Require(samples>0&&minGap>0&&minBurial>0,"gravel surface intersects terrain or the roadbed ends above it");

            // The visible land mesh divides each cell along the NW-SE diagonal.
            float Land(MapPoint p)
            {
                double sx=p.X/TerrainMap.Spacing,sz=p.Z/TerrainMap.Spacing;
                int x=(int)sx,z=(int)sz;
                float u=(float)(sx-x),v=(float)(sz-z);
                float east=map.Sample(x+1,z),north=map.Sample(x,z+1);
                return u+v<=1?map.Sample(x,z)*(1-u-v)+east*u+north*v:
                    map.Sample(x+1,z+1)*(u+v-1)+east*(1-v)+north*(1-u);
            }
        }

        static void CheckSwitchbacks(RoadNetwork roads)
        {
            var focus=new MapPoint(1364639.53,939061.64);
            var turns=new List<(int id,MapPoint point,double angle)>();
            var radii=new Dictionary<RoadType,double>();
            int curves=0,localCurves=0;
            double tightest=double.PositiveInfinity,localRadius=double.PositiveInfinity,maxStep=0;
            int tightId=0;
            // Only a through route has both ends anchored. Follow each link
            // from its final record back to its first. An isolated farm spur
            // can also make a two-arm junction but has no end-road anchor.
            foreach(var last in roads.Roads.Values)
            {
                if(!Through(last)||last.Road.endRoadId==0)continue;
                var path=last;
                while(true)
                {
                    if(path.Road.curved)
                    {
                        curves++;
                        var stations=path.Stations;
                        if(Distance(stations[0].Point,focus)<12000)localCurves++;
                        for(int i=1;i<stations.Length;i++)
                        {
                            var a=stations[i-1];var b=stations[i];
                            double radians=Vector2.Angle(a.Direction,b.Direction)*Math.PI/180;
                            if(radians<.0001)continue;
                            double radius=Distance(a.Point,b.Point)/(2*Math.Sin(radians*.5));
                            if(!radii.TryGetValue(path.Road.type,out double previousRadius)||radius<previousRadius)
                                radii[path.Road.type]=radius;
                            if(radius<tightest){tightest=radius;tightId=path.Road.id;}
                            if(Distance(a.Point,focus)<12000)localRadius=Math.Min(localRadius,radius);
                            maxStep=Math.Max(maxStep,radians*180/Math.PI);
                        }
                    }
                    if(path.Road.startRoadId!=path.Road.id-1||
                        !roads.Roads.TryGetValue(path.Road.startRoadId,out var previous)||
                        !Through(previous)||previous.Road.endRoadId!=0)break;
                    var join=path.Junctions.Find(j=>j.Roads.ContainsKey(previous)&&j.Roads[path]<1);
                    if(join?.Arms.Length==2&&join.Roads[previous]>previous.Length-1)
                        turns.Add((path.Road.id,join.Point,Vector2.Angle(-join.Arms[0].Direction,join.Arms[1].Direction)));
                    path=previous;
                }
            }
            var local=turns.Where(t=>Distance(t.point,focus)<12000).ToList();
            Debug.Log($"Switchbacks {curves} curves, tightest radius {tightest:F1}m on {tightId}, max step {maxStep:F1} deg. "+
                string.Join(", ",radii.Select(p=>$"{p.Key} {p.Value:F1}m"))+
                $". Within 12 km of capture, {localCurves} curves, minimum {localRadius:F1}m, "+
                $"max join {local.Select(t=>t.angle).DefaultIfEmpty().Max():F1} deg.");
            foreach(bool bridge in new[]{false,true})
            {
                var joins=turns.Where(t=>(roads.Roads[t.id].Structured||roads.Roads[t.id-1].Structured)==bridge).ToList();
                if(joins.Count==0)continue;
                var worst=joins.OrderByDescending(t=>t.angle).First();
                var a=roads.Roads[worst.id-1];var b=roads.Roads[worst.id];
                Debug.Log($"Switchbacks {(bridge?"bridge":"surface")} {joins.Count} joins, {joins.Count(t=>t.angle>10)} over 10 deg, "+
                    $"worst #{worst.id} {b.Road.type} {a.Length:F0}m to {b.Length:F0}m, "+
                    $"{worst.angle:F1} deg at ({worst.point.X:F0},{worst.point.Z:F0})");
            }
            Require(turns.Count>0,"missing through-road junctions");
            Require(localCurves>0,"no curves remain near the captured climb");
            Require(maxStep<6,$"bad curve sampling, worst step {maxStep:F1} deg");
            Require(turns.All(t=>t.angle<=10),"a through-road join exceeds 10 degrees");
            foreach(var (type,radius) in radii)
            {
                double minimum=type switch{RoadType.RegionalHighway=>42,RoadType.PavedCounty=>26,_=>17};
                Require(radius>=minimum,$"{type} radius {radius:F2}m below {minimum}m");
            }

            static bool Through(RoadNetwork.Path road)=>road.Road.generated&&
                road.Road.type is RoadType.RuralGravel or RoadType.RegionalHighway or RoadType.PavedCounty;
        }

        static void CheckBranches(RoadNetwork roads)
        {
            // Count real side joins where an approach terminates on a through
            // road. End-to-end segments, bypasses and crossing lines do not count.
            static bool Through(RoadNetwork.Path path)=>!path.Structured&&
                path.Road.type is RoadType.PavedCounty or RoadType.RegionalHighway;
            int forks=0;
            foreach(var path in roads.Roads.Values.Where(Through))
            foreach(var junction in path.Junctions)
            {
                float station=junction.Roads[path];
                int other=station<2?path.Road.startRoadId:station>path.Length-2?path.Road.endRoadId:0;
                if(other==0||!roads.Roads.TryGetValue(other,out var trunk)||!Through(trunk))continue;
                if(junction.Roads.TryGetValue(trunk,out float at)&&at>100&&at<trunk.Length-100)forks++;
            }

            // Explore each rural branch up to its paved road. Rotation and
            // scaling alone must not turn one repeated layout into many.
            var seen=new HashSet<RoadNetwork.Path>();
            var shapes=new HashSet<(int gravel,int lanes,int branches)>();
            var lengths=new HashSet<int>();
            var pending=new Stack<RoadNetwork.Path>();
            foreach(var lane in roads.Roads.Values.Where(p=>p.Road.type==RoadType.NarrowLane))
            {
                if(!seen.Add(lane))continue;
                int gravel=0,lanes=0;
                var branches=new HashSet<RoadNetwork.Junction>();
                pending.Push(lane);
                while(pending.Count>0)
                {
                    var path=pending.Pop();
                    if(path.Road.type==RoadType.NarrowLane){lanes++;lengths.Add(Mathf.RoundToInt(path.Length/10));}
                    else gravel++;
                    foreach(var j in path.Junctions)
                    {
                        if(j.Arms.Length>=3)branches.Add(j);
                        foreach(var next in j.Roads.Keys)
                            if(next.Road.type is (RoadType.RuralGravel or RoadType.NarrowLane)&&seen.Add(next))pending.Push(next);
                    }
                }
                shapes.Add((gravel,lanes,branches.Count));
            }
            Debug.Log($"Mountain capture found {forks} shared approaches, {shapes.Count} rural branch shapes, {lengths.Count} lane lengths rounded to 10 m.");
            Require(forks>0,"no intercity routes share a junction before town");
            Require(shapes.Count>=4&&lengths.Count>=8,"rural branches repeat one layout or length");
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
            // Stabilize exact half-millimetre ties after JSON round trips at
            // million-metre world coordinates. The signature still uses mm.
            static long Millimeters(double n)=>(long)Math.Round(Math.Round(n,7)*1000);
            void Point(MapPoint p){Mix(Millimeters(p.X));Mix(Millimeters(p.Z));}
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

        // Exercise the actual river crossing and save slot already used by
        // the regional road test. Keep the brush off the deck and channel.
        static Action EditRiverBank(TerrainMap map)
        {
            var shore=map.World.Shores;
            foreach(var bridge in map.Roads.Roads.Values)
            {
                if(bridge.Road.structure!=RoadStructure.Bridge)continue;
                foreach(var station in bridge.Stations)
                {
                    var p=station.Point;
                    if(!bridge.OnSpan(station.Distance)||station.Distance<75||
                        shore.MainBank(p.X,p.Z)*map.World.CellSize<2*TerrainMap.Spacing||
                        map.WaterAt(p.X,p.Z,out float level)!=3)continue;
                    var bank=bridge.At(station.Distance-75).Offset(65);
                    float margin=shore.Signed(bank.X,bank.Z);
                    if(margin*map.World.CellSize>=-35||shore.Valleys.Sample(bank.X,bank.Z,margin).Width<=0||
                        map.Height(bank)!=map.GroundHeight(bank))continue;

                    float before=map.Height(bank),bed=map.Height(p),grade=bridge.GradePercent;
                    int id=bridge.Road.id;
                    map.BeginStroke();
                    map.Dab(bank,32,.5f,.05f,BrushMode.Raise,0);
                    map.EndStroke();
                    float raised=map.Height(bank);
                    Require(raised>before&&bed<level,"riverbank brush or submerged bed missing");
                    Verify();
                    return Verify;

                    void Verify()
                    {
                        var road=map.Roads.Roads[id];
                        var deck=road.At(station.Distance);
                        Require(road.Road.structure==RoadStructure.Bridge&&road.OnSpan(station.Distance)&&
                            Math.Abs(road.GradePercent-grade)<.001f&&Math.Abs(deck.Height-station.Height)<.001f&&
                            deck.Height>=level+2.49f,"riverbank edit changed bridge grade or clearance");
                        Require(map.WaterAt(p.X,p.Z,out float head)==3&&head==level&&map.Height(p)==bed&&
                            map.WaterKind(bank.X,bank.Z)==0&&map.Height(bank)==raised,
                            "riverbank edit, riverbed or original water level changed");
                    }
                }
            }
            throw new InvalidOperationException("No PCW16 river bridge with an editable bank on "+map.World.Recipe.Code);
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
                var verifyBank=map.World.Recipe.version>=16?EditRiverBank(map):null;
                slots.Write(map,null,game,"Regional routes");
                if(verifyBank!=null)Require(map.Undo(),"could not undo the saved bank edit before loading");
                var saved=slots.Read(slots.List().Single(),map);
                map.LoadSave(saved);
                if(verifyBank!=null)
                {
                    verifyBank();
                    Debug.Log($"System 04 {map.World.Recipe.Code} restored the edited riverbank, riverbed, water level and bridge clearance.");
                }
                CheckedLanes(map.Roads);
                Require(saved.game.focusX==middle.X&&saved.game.focusZ==middle.Z&&map.StarterRoadsInitialized&&
                    !map.Roads.Roads.ContainsKey(removed)&&!map.Roads.Roads[added].Road.generated&&
                    Signature(map.Roads)==expected,"a reload changed the camera, road geometry, junctions or player edits");
            }
            finally {if(Directory.Exists(root))Directory.Delete(root,true);}
            Debug.Log($"System 04 saved and reloaded {map.Roads.Roads.Count} roads at {focus.Road.structure} {focus.Road.id}.");
            if(seats!=null)CheckLateJoin(map,session,expected,seats);
        }

        // Procedural cities now need a reachable workplace for actual
        // growth. Use the real purchase path even in the older survey tests.
        public static bool AddJobs(TerrainMap map,TerrainSession session,TownSimulation.Town town)
        {
            var approach=map.Roads.Roads[town.Roads[0]];
            foreach(var road in map.Roads.PathsNear(town.Center,480).Where(TownSimulation.HasFrontage)
                .OrderBy(p=>p==approach?0:p.Road.id))
            {
                if(!map.Roads.SameNetwork(approach,road))continue;
                for(float m=50;m<road.Length-40;m+=30)
                foreach(float offset in new[]{25f,-25f})
                {
                    var point=road.At(m).Offset(offset);
                    if(town.Limits.Contains(point)&&session.PlaceIndustry(point,IndustryKind.Factory))return true;
                }
            }
            return false;
        }

        static TownRecord[] FoundSeats(TerrainMap map,TerrainSession session,Dictionary<int,int> components)
        {
            int labels=0;
            // Serve every settlement, but limit the number of simulated player
            // cities in the growth and multiplayer portion of a dense survey.
            var sites=map.BaseJurisdictions.Areas.Where(a=>a.IsCountySeat);
            if(map.World.Recipe.counties>16)
                sites=sites.OrderByDescending(a=>a.CountyId is "county-255" or "county-256").Take(16);
            foreach(var area in sites)
            {
                labels++;
                session.PlaceTown(area.Label);
            }
            var seats=map.Towns.Towns.Values.Where(t=>t.Limits.IsCountySeat&&components.ContainsKey(t.Roads[0])).ToArray();
            Require(seats.Length>=4,$"only {seats.Length} of {labels} county seats accepted a player city on existing roads");
            var linked=seats.GroupBy(t=>components[t.Roads[0]]).OrderByDescending(g=>g.Count()).First().ToArray();
            Require(linked.Length>=2,"player cities founded on the survey are disconnected");
            Require(linked.Any(t=>AddJobs(map,session,t)),"no clear frontage for jobs in connected towns");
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

        // A particular island seed might have navigable bridges. Use two
        // independent local networks to test access without requiring a gap.
        static void SeparateTownNetworks()
        {
            var roads=new RoadNetwork{RegionalAccess=true};
            RoadRecord Road(int id,RoadType type,double x,double z,double dx,double dz)=>new()
            {
                id=id,type=type,generated=true,x0=x,z0=z,x1=x+dx,z1=z+dz,y0=100,y1=100
            };
            roads.Replace(new[]{
                Road(1,RoadType.Collector,1000,1000,500,0),
                Road(2,RoadType.NarrowLane,1200,1000,0,175),
                Road(3,RoadType.NarrowLane,1400,1000,0,140),
                Road(4,RoadType.LocalStreet,4000,1000,500,0),
                Road(5,RoadType.NarrowLane,4200,1000,0,190)
            });
            Require(CheckedLanes(roads).Count==3&&!RoadNetwork.ConnectedTo(roads.Roads[1]).Contains(5),
                "two separate towns could not serve their own farms");
            roads.Remove(4);
            Require(!roads.HasNetworkAccess(roads.Roads[5])&&roads.HasNetworkAccess(roads.Roads[2]),
                "cutting one island's access affected another island");
        }

        static void AccessAndOverpass()
        {
            var map=new TerrainMap();
            using var session=new TerrainSession(map);
            double middle=map.ExtentMetres*.5;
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
