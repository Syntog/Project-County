#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
using System;
using Clipper2Lib;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public static class FringeGrowthCheck
    {
        // The Coastal capture included the seed and camera, but no map save.
        // Approximate the player's road and expanded boundary on original terrain.
        internal static readonly MapPoint Focus=new(1071320.98,467268.73);
        internal static GeneratedWorld World()
        {
            Check(WorldRecipe.TryParse("PCW6-CO-360183-50-50-50-50-08-R",out var recipe),"Invalid Coastal seed.");
            return GeneratedWorld.Generate(recipe);
        }

        internal static void SetUp(TerrainMap map,TerrainSession session)
        {
            session.SetSimulationSpeed(0);
            session.SetAutomaticFarms(false);
            // Historic Coastal layout fixture has no workplaces.
            map.Towns.ReplayHistoricDemand=true;
            MapPoint At(double along,double side=0)=>new(Focus.X+.7071*(along+side),Focus.Z+.7071*(side-along));
            Check(session.BuildRoad(RoadRequest.Between(At(-600),At(830),null,type:RoadType.LocalStreet)),
                "The Coastal road failed to build.");
            Check(session.PlaceTown(At(700)),"The Coastal town failed to start.");
            var records=map.Towns.Export();
            var record=records[0];
            record.municipality.outline=new[]{new FarmVertex(At(-695,-420)),new FarmVertex(At(1040,-420)),
                new FarmVertex(At(1040,420)),new FarmVertex(At(-695,420))};
            // Follow the boundary of the existing municipality beside the dead end.
            var limits=map.Towns.Towns[1].Limits.WithOutline(record.municipality.outline);
            var area=new Paths64{FarmPlotGeometry.Path(record.municipality.outline)};
            foreach(var neighbor in map.BaseJurisdictions.Areas)
                if(neighbor.IsCity&&neighbor.Overlaps(limits))
                {
                    var edge=new FarmVertex[neighbor.Perimeter.Count-1];
                    for(int i=0;i<edge.Length;i++)edge[i]=new FarmVertex(neighbor.Perimeter[i]);
                    var other=new Paths64{FarmPlotGeometry.Path(edge)};
                    area=Clipper.Difference(area,Clipper.InflatePaths(other,5,JoinType.Miter,EndType.Polygon),FillRule.NonZero);
                }
            record.municipality.outline=FarmPlotGeometry.Rings(area)[0].points;
            Check(TownSimulation.ValidBoundaries(map.BaseJurisdictions,records),"Invalid Coastal boundary.");
            map.Towns.Replace(records);
            Check(!map.Towns.PlanRural(At(700,20),RuralLayout.Deep,session.WaterCover,out _,out _),
                "The town centre accepted a rural property.");
            for(int i=-400;i<=400;i+=40)
                for(int side=-1;side<=1;side+=2)
                    if(map.Towns.PlanRural(At(i,20*side),RuralLayout.Deep,session.WaterCover,out _,out _))return;
            throw new InvalidOperationException("Manual acreage could not use any of the surveyed outskirts.");
        }

        // Drive the same incremental survey workers as the workshop. Leave
        // the independent county-wide survey idle to isolate municipal growth.
        internal static void Grow(TerrainMap map,TerrainSession session,Action onReview=null)
        {
            var town=map.Towns.Towns[1];
            var timer=System.Diagnostics.Stopwatch.StartNew();
            for(int i=1;i<=96;i++)
            {
                while(town.LastDecision.review<i)
                {
                    map.Towns.AdvanceFrame(i*5.1,session.WaterCover,true);
                    if(town.Review?.Waiting is {IsCompleted:false})System.Threading.Thread.Sleep(1);
                    Check(timer.Elapsed.TotalSeconds<40,"Town review did not finish at "+i);
                }
                onReview?.Invoke();
            }
            int deep=0;
            double farthest=0;
            foreach(var site in map.Towns.RuralProperties)
            {
                var lot=new BlockDisplay.Lot(map,new TownSimulation.Claim(site.homes[0],site));
                Check(lot.Access,"The overlay lost access to a private drive.");
                foreach(var home in site.homes)
                {
                    Check(town.Limits.Contains(home.Point)&&map.Towns.RuralAt(home.Point)==site,
                        "A rural house is outside the town or its property.");
                    var road=map.Roads.Roads[home.parcel.roadId];
                    var nearest=road.Nearest(home.Point).Point;
                    double dx=nearest.X-home.x,dz=nearest.Z-home.z;
                    double distance=Math.Sqrt(dx*dx+dz*dz);
                    if(distance>=75)deep++;
                    farthest=Math.Max(farthest,distance);
                }
            }
            Debug.Log($"Coastal town grew {town.Homes.Count} street buildings and {map.Towns.RuralHomes} rural homes on "+
                $"{map.Towns.RuralProperties.Count} properties. {deep} rural homes at least 75 m back, farthest {farthest:F1} m.");
            Check(deep>=3&&farthest>120,"The town repeated short front setbacks along the entire road.");
            Check(town.RuralHouseholds==map.Towns.RuralHomes&&town.HouseholdCount==town.StreetHouseholds+map.Towns.RuralHomes&&
                town.Residents==town.HouseholdCount*3,"Rural dwellings counted incorrectly in the town census.");
        }

#if UNITY_EDITOR
        public static void Verify()
        {
            var world=World();
            var map=new TerrainMap(manualRoadsOnly:true,world:world);
            using var host=new TerrainSession(map);
            SetUp(map,host);
            var remote=new TerrainMap(manualRoadsOnly:true,world:world);
            remote.Towns.ReplayHistoricDemand=true;
            using var guest=new TerrainSession(remote);
            host.Host(0);
            guest.Join("127.0.0.1",host.Port);
            Wait(()=>guest.Ready&&remote.Towns.Towns.Count==1);
            Grow(map,host,()=>{host.Pump();guest.Pump();});
            var local=map.Towns.Towns[1];
            Wait(()=>remote.Towns.Towns[1].LastDecision.review==local.LastDecision.review&&
                remote.Towns.RuralProperties.Count==map.Towns.RuralProperties.Count);
            var properties=map.Towns.ExportRural();
            int residents=local.Residents;
            VerifyCopy(remote);
            var save=TerrainMap.ParseSave(map.CreateSave(null,new GameState{seconds=96*5.1,speed=0,resumeSpeed=1,
                focusX=Focus.X,focusZ=Focus.Z,range=1155,heading=57,pitch=59}),map);
            host.LoadSave(save);
            VerifyCopy(map);
            Debug.Log("Coastal fringe growth, parcel access, census, network replication and reload passed.");

            void VerifyCopy(TerrainMap copy)
            {
                var current=copy.Towns.ExportRural();
                var otherTown=copy.Towns.Towns[1];
                Check(local.Roads.Count==otherTown.Roads.Count&&local.PlannedStreets.Count==otherTown.PlannedStreets.Count,
                    "Street or proposal count changed.");
                for(int i=0;i<local.Roads.Count;i++)
                    Check(local.Roads[i]==otherTown.Roads[i]&&copy.Roads.Roads.ContainsKey(local.Roads[i]),
                        "The town lost a built street.");
                for(int i=0;i<local.PlannedStreets.Count;i++)
                {
                    var a=local.PlannedStreets[i];var b=otherTown.PlannedStreets[i];
                    Check(a.type==b.type&&a.project==b.project&&a.leg==b.leg&&a.next==b.next&&a.reason==b.reason&&
                        a.turnaround==b.turnaround&&a.width==b.width&&SamePoint(a.Start,b.Start)&&SamePoint(a.End,b.End),
                        "The town plan changed.");
                }
                Check(copy.Towns.Towns[1].Residents==residents&&TownSimulation.ValidRural(current)&&
                    current.properties.Length==properties.properties.Length,"The rural census or property count changed.");
                foreach(var site in properties.properties)
                {
                    var other=current.properties[site.id-1];
                    Check(site.layout==other.layout&&Math.Abs(site.Acres-other.Acres)<.00001,"The rural parcel changed.");
                    for(int i=0;i<site.homes.Length;i++)
                    {
                        var a=site.homes[i];var b=other.homes[i];
                        Check(SamePoint(a.Point,b.Point)&&a.heading==b.heading&&a.parcel.ranchId==b.parcel.ranchId&&
                            a.parcel.roadId==b.parcel.roadId&&a.parcel.boundary.Length==b.parcel.boundary.Length,
                            "The rural dwelling changed.");
                        for(int j=0;j<a.parcel.boundary.Length;j++)
                            Compare(a.parcel.boundary[j].points,b.parcel.boundary[j].points);
                        Check(site.lanes[i].width==other.lanes[i].width&&site.lanes[i].shop==other.lanes[i].shop,
                            "Driveway width or shop changed.");
                        Compare(site.lanes[i].points,other.lanes[i].points);
                    }
                }
            }
            // Compare coordinates to a micrometre. Unity JSON can round the
            // last digits of double precision positions on large maps.
            static bool SamePoint(MapPoint a,MapPoint b)=>Math.Abs(a.X-b.X)<1e-6&&Math.Abs(a.Z-b.Z)<1e-6;
            static void Compare(FarmVertex[] a,FarmVertex[] b)
            {
                Check(a.Length==b.Length,"A drive or boundary lost vertices.");
                for(int i=0;i<a.Length;i++)Check(SamePoint(a[i].Point,b[i].Point),"A drive or boundary moved.");
            }
            void Wait(Func<bool> ready)
            {
                var timer=System.Diagnostics.Stopwatch.StartNew();
                while(!ready()&&timer.ElapsedMilliseconds<12000)
                {
                    host.Pump();guest.Pump();System.Threading.Thread.Sleep(5);
                }
                Check(ready(),"Town growth replication timed out. "+host.Status+" / "+guest.Status);
            }
        }
#endif
        static void Check(bool ok,string reason)
        {
            if(!ok)throw new InvalidOperationException(reason);
        }
    }
}
#endif
