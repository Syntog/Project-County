#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;
using System.Threading;
using UnityEngine;
using Stopwatch=System.Diagnostics.Stopwatch;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        internal void CheckSurveyOwnership(Town t)
        {
            var plan=t.Development;
            var areas=NeighborhoodAreas(t);
            var lots=new List<SurveyedLot>();
            // Compare original titles separately from the dissolved map.
            foreach(var a in t.Claims)
            foreach(var b in ClaimsIn(a.Bounds))
            {
                if(a==b||!Intersects(a.Shape,b.Shape))continue;
                var overlap=Clipper.Intersect(a.Shape,b.Shape,FillRule.NonZero);
                Fail($"Claims on roads {a.Home.parcel?.roadId} ({a.Home.parcel?.template}) and "+
                    $"{b.Home.parcel?.roadId} ({b.Home.parcel?.template}, rural {b.Rural!=null}) overlap by "+
                    $"{Math.Abs(Clipper.Area(overlap))/10000:F6} m² near {a.Home.x:F2}, {a.Home.z:F2}");
            }
            foreach(var a in areas)
            {
                if(!a.Contains(a.label.Point)||a.developedAcres<=0)Fail($"N{a.neighborhood} label outside its titles");
                foreach(var b in areas)
                    if(b.neighborhood>a.neighborhood&&b.Bounds.Overlaps(a.Bounds)&&Intersects(a.Shape,b.Shape))
                    {
                        var shared=Clipper.Intersect(a.Shape,b.Shape,FillRule.NonZero);
                        var box=Land.Bounds(shared);
                        var where=box.Center;
                        string detail=string.Join(", ",ClaimsIn(box).Where(c=>c.Bounds.Overlaps(box)).Select(c=>
                            $"road {c.Home.parcel?.roadId} S{c.Home.parcel?.subdivisionId} lot {c.Home.parcel?.lotId}"));
                        Fail($"N{a.neighborhood} overlaps N{b.neighborhood} by {Math.Abs(Clipper.Area(shared))/10000:F6} m² "+
                            $"at {where.X:F2}, {where.Z:F2} ({box.Width:F2} x {box.Height:F2} m). {detail}");
                    }
            }
            foreach(var s in plan.subdivisions.Where(s=>s.stage!=SubdivisionStage.Deferred))
            {
                var area=areas.Single(a=>a.neighborhood==s.district);
                foreach(var lot in s.lots)
                {
                    var h=lot.site;
                    var shape=lot.Shape;
                    var bounds=Land.Bounds(shape);
                    if(!area.Contains(h.Point)||CutsChannel(shape,bounds))Fail($"S{s.id} misplaced or crossing water");
                    if(lots.Any(other=>bounds.Overlaps(Land.Bounds(other.Shape))&&Intersects(shape,other.Shape)))
                        Fail($"S{s.id} has overlapping titles");
                    lots.Add(lot);
                    int matched=0;
                    foreach(var claim in ClaimsIn(bounds))
                    {
                        var home=claim.Home;
                        if(!bounds.Overlaps(claim.Bounds)||!Intersects(shape,claim.Shape))continue;
                        if(home.parcel==null||home.parcel.subdivisionId!=s.id||home.parcel.lotId!=h.parcel.lotId||
                            DistanceSquared(h.Point,home.Point)>.01||Math.Abs(Land.Acres(claim.Shape)-lot.acres)>.0001)
                            Fail($"S{s.id} includes someone else's property or an outdated boundary");
                        matched++;
                    }
                    if(matched!=(lot.occupied?1:0))Fail($"S{s.id} wrong occupancy");
                    if(s.Built&&(!map.Roads.Roads.TryGetValue(h.parcel.roadId,out var road)||
                        !ClearLotDrive(SurveySite(lot,road),h,shape)))Fail($"S{s.id} has no driveway");
                }
            }
            if(areas.Sum(a=>a.vacant)!=plan.available||areas.Sum(a=>a.queued)!=plan.committed)
                Fail("Supply disagrees with neighborhood outlines");
            void Fail(string why)=>throw new InvalidOperationException($"{t.Name} review {plan.review}. {why}.");
        }

        // Exercise live construction and the actual network protocol. A dry
        // test city is served by two factories on opposite ends of the avenue.
        public static void VerifyNeighborhoodGrowth()
        {
            foreach(int length in new[]{118,160,265,415,650})
            {
                var row=FitRow(length,6,1.25f);
                if(row.count==0||row.width*row.count>length+.01||row.depth<row.width||row.depth>row.width*1.7501f||
                    Math.Abs(row.width*row.depth/(6*SquareMetresPerAcre)-1)>.10)
                    throw new InvalidOperationException("A six-acre row exceeded the normal lot tolerance.");
            }
            var map=new TerrainMap(manualRoadsOnly:true);
            var center=map.Jurisdictions.Find("rosewood").Label;
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            map.BeginStroke();map.Dab(center,1400,1,7,BrushMode.Flatten,125);map.EndStroke();
            using var host=new TerrainSession(map);
            host.SetRuralEnabled(false);
            Check(host.BuildRoad(RoadRequest.Between(At(-810,0),At(810,0),null,type:RoadType.LocalStreet))&&
                host.PlaceTown(center),"Could not start the neighborhood fixture.");
            var sim=map.Towns;
            var town=sim.Towns[1];
            // Start from the same city with space beside the existing avenue
            // and a surveyed expansion connection ready to open. A sale in
            // the old center must not make the city forget the new approach.
            var starter=map.CreateSave(null);
            foreach(bool flood in new[]{false,true})
            {
                var copy=new TerrainMap(manualRoadsOnly:true);
                copy.LoadSave(TerrainMap.ParseSave(starter,copy));
                var seed=copy.Towns.Towns[1];
                var line=LineBetween(At(280,0),At(280,230),RoadType.LocalStreet,"Serve newly annexed land");
                line.project=MaxPlanLines;
                seed.policy.access=new[]{line};
                seed.policy.awaitingDevelopment=true;
                copy.Towns.Advance(5.1,p=>flood&&DistanceSquared(p,line.End)<35*35);
                Check(seed.LastDecision.action=="Built home"&&seed.Homes[^1].parcel.roadId==seed.roads[0],
                    "The expansion test never sold a lot on the original avenue.");
                bool connected=seed.roads.Any(id=>DistanceSquared(copy.Roads.Roads[id].Road.End,line.End)<4);
                Check(connected!=flood&&seed.Development.accessBuilt==(flood?0:1)&&
                    seed.Development.lastAccess==(flood?0:seed.LastDecision.review)&&
                    !string.IsNullOrEmpty(seed.LastReview.accessDecision),
                    "Infill cancelled a usable approach or opened a flooded one.");
            }
            Check(host.PlaceIndustry(At(-460,30),IndustryKind.Factory)&&
                host.PlaceIndustry(At(460,-30),IndustryKind.Factory),"Could not place both job centers.");
            var joined=new TerrainMap(manualRoadsOnly:true);
            host.Host(0);
            host.SetSimulationSpeed(0);
            using var guest=new TerrainSession(joined);
            guest.Join("127.0.0.1",host.Port);
            Wait(()=>guest.Ready,"Guest did not receive the employment centers.");
            double time=host.Clock.Seconds;
            int permits=0,joint=0,maximum=0,simultaneous=0;
            var stages=new Dictionary<int,SubdivisionStage>();
            int flooded=0;
            string interrupted=null,unsoldStreet=null;
            int[] opening=null;
            sim.DevelopmentChanged+=(owner,ids)=>{
                if(owner!=town||ids.Length==0)return;
                // Take the removal fixture before exact, reserved titles sell.
                if(unsoldStreet==null&&owner.Development.subdivisions.Exists(s=>s.Built&&
                    s.streets.Any(l=>ids.Contains(l.builtId)&&!sim.RequiresRoad(l.builtId))))
                    unsoldStreet=map.CreateSave(null);
                if(opening!=null)return;
                // Save between street publication and housing. The next
                // frame can also restart the review after an employer update.
                opening=ids;
                interrupted=map.CreateSave(null);
                sim.InvalidateReview(map.Roads.Roads[ids[0]].Area);
                var progress=JsonUtility.FromJson<DevelopmentReport>(sim.DevelopmentReportJson(Array.Empty<string>())).cities.Single();
                Check(progress.reviewInProgress==town.LastDecision.review+1&&progress.reviewSteps>0&&
                    progress.planningSteps>0&&progress.reviewElapsedMs>=progress.planningWorkMs&&
                    !string.IsNullOrEmpty(progress.currentActivity)&&progress.restartingReview,
                    "Planning capture missed the active review or its restart.");
            };
            for(int turn=1;turn<=85;turn++)
            {
                var prior=town.Development;
                var stop=flooded==0?prior.subdivisions.Find(s=>s.stage==SubdivisionStage.Building):null;
                var flood=stop==null?default:Middle(stop.streets[^1].Start,stop.streets[^1].End);
                int before=town.homes.Count;
                sim.Advance(time+=5.1,p=>stop!=null&&DistanceSquared(p,flood)<25*25);
                var design=town.Development;
                if(interrupted!=null)
                {
                    var resume=new TerrainMap(manualRoadsOnly:true);
                    resume.LoadSave(TerrainMap.ParseSave(interrupted,resume));
                    var copy=resume.Towns.Towns[town.Id];
                    Check(copy.LastDecision.review==turn-1&&copy.Development.review==turn,
                        "Interrupted opening lost its place in the housing review.");
                    resume.Towns.Advance(.1,_=>false);
                    Check(copy.LastDecision.review==turn&&copy.roads.SequenceEqual(town.roads)&&
                        copy.LastReview.independentRoadIds.SequenceEqual(opening)&&
                        town.LastReview.independentRoadIds.SequenceEqual(opening),
                        "Housing restart duplicated or forgot a street opening.");
                    interrupted=null;
                }
                sim.CheckSurveyOwnership(town);
                Check(ValidDevelopment(design,map.ExtentMetres)&&design.revision>=prior.revision,
                    "Invalid development snapshot.");
                if(turn==1)
                {
                    Check(design.districts.Count(d=>d.jobs>0)==2&&design.districts.Sum(d=>d.jobs)==Employment(town),
                        "The employment centers were lost or counted more than once.");
                    Check(design.districts.All(d=>d.streets.Length>0)&&design.corridors.Count>0,
                        "Missing initial neighborhood or main-road plan.");
                }
                Check(design.forecast==design.districts.Sum(d=>d.forecast)&&design.committed==
                    design.subdivisions.Where(s=>s.Committed).Sum(s=>s.capacity),"The forecast counted demand twice.");
                maximum=Math.Max(maximum,design.subdivisions.Count(s=>s.Committed));
                if(stop!=null)
                {
                    var blocked=design.subdivisions.Find(s=>s.id==stop.id);
                    Check(blocked.stage==SubdivisionStage.Deferred&&blocked.streets.All(line=>line.builtId==0),
                        "A flood left a half-built project.");
                    flooded=stop.id;
                }
                if(town.LastReview.independentStreets>0&&town.homes.Count>before)joint++;
                if(town.LastReview.subdivisionsOpened>1)simultaneous++;
                foreach(var s in design.subdivisions)
                {
                    if(s.Committed&&town.homes.Count>before)Check(!s.Contains(town.homes[^1].Point),
                        "A house arrived before the street package.");
                    if(s.Built)Check(s.streets.All(l=>town.roads.Contains(l.builtId)&&
                        map.Roads.Roads[l.builtId].Road.startRoadId!=0),"Incomplete subdivision.");
                    if(stages.TryGetValue(s.id,out var last)&&last==s.stage)continue;
                    if(s.stage==SubdivisionStage.Approved){permits++;Check(last==SubdivisionStage.Planned,"Unplanned permit.");}
                    if(s.stage==SubdivisionStage.Building)Check(last==SubdivisionStage.Approved,"Unapproved construction.");
                    if(s.opened==turn)Check(last==SubdivisionStage.Building,"Streets opened without a construction review.");
                    stages[s.id]=s.stage;
                }
                Wait(()=>joined.Towns.Towns[1].Development.revision==design.revision&&
                    joined.Towns.Towns[1].Homes.Count==town.homes.Count&&
                    joined.Towns.Towns[1].Roads.Count==town.roads.Count,"Guest missed a planning or construction event.");
                var remote=joined.Towns.Towns[1];
                Check(remote.Roads.SequenceEqual(town.roads)&&remote.Development.subdivisions.Select(s=>(s.id,s.stage,s.occupied))
                    .SequenceEqual(design.subdivisions.Select(s=>(s.id,s.stage,s.occupied))),"Client disagreed on projects.");
            }
            var city=town.Development;
            Debug.Log($"Two-center city, {city.districts.Count} districts, {permits} approved, {city.opened} open, "+
                $"{maximum} queued together, {simultaneous} simultaneous openings, {joint} with housing, flooded {flooded}.");
            Check(maximum>=2&&flooded!=0&&joint>0&&city.opened>1&&city.subdivisions.Where(s=>s.Built)
                .Select(s=>s.district).Distinct().Count()>1,"The second planning area could not progress independently.");
            Check(town.homes.Any(h=>h.x<center.X-270)&&town.homes.Any(h=>h.x>center.X+270),
                "Only one job center attracted housing.");
            guest.Stop();
            guest.Join("127.0.0.1",host.Port);
            Wait(()=>guest.Ready,"Guest could not rejoin a developed city.");
            var snapshot=joined.Towns.Towns[1];
            Check(snapshot.roads.SequenceEqual(town.roads)&&snapshot.Development.revision==city.revision&&
                snapshot.Development.subdivisions.Select(s=>(s.id,s.stage,s.occupied)).SequenceEqual(
                    city.subdivisions.Select(s=>(s.id,s.stage,s.occupied)))&&
                snapshot.Development.districts.Select(d=>(d.id,d.forecast,d.pressure)).SequenceEqual(
                    city.districts.Select(d=>(d.id,d.forecast,d.pressure))),"Late join lost city projects or demand.");
            var through=city.corridors.Where(c=>c.stage==CorridorStage.Established).Select(c=>c.line.builtId).ToArray();
            var stable=city.districts.Where(d=>d.homes>0).Select(d=>d.id).ToArray();
            map.BeginStroke();map.Dab(At(-350,280),45,.6f,2,BrushMode.Raise,0);map.EndStroke();
            for(int i=0;i<15;i++)sim.Advance(time+=5.1,_=>false);
            Check(through.All(id=>map.Roads.Roads.ContainsKey(id))&&stable.All(id=>
                town.Development.districts.Exists(d=>d.id==id)),"A terrain edit erased existing connections or districts.");
            Check(town.Development.splitReview>city.review,"The terrain edit was never considered.");
            var restored=JsonUtility.FromJson<TownRecord>(JsonUtility.ToJson(sim.Export(town)));
            Check(Valid(restored,map.ExtentMetres)&&restored.development.opened==town.Development.opened,
                "City plans did not survive the save format.");
            var report=JsonUtility.FromJson<DevelopmentReport>(sim.DevelopmentReportJson(Array.Empty<string>())).cities.Single();
            Check(report.changes.Length is >0 and <=48&&report.changes.Any(m=>m.action=="Open")&&
                report.recentReviews.Length==12&&report.plan.subdivisions.Count==town.Development.subdivisions.Count&&
                report.queue.Select(r=>r.priority).Where(p=>p>0).SequenceEqual(Enumerable.Range(1,report.queue.Count(r=>r.priority>0))),
                "Planning capture lost a project, queue order or change history.");
            var claimed=restored.homes.First(h=>h.parcel?.subdivisionId>0).parcel;
            int number=claimed.lotId;
            claimed.lotId=int.MaxValue;
            Check(!Valid(restored,map.ExtentMetres),"An occupied house had no matching surveyed lot.");
            claimed.lotId=number;
            var invalid=restored.development;
            var part=invalid.subdivisions.First(s=>s.Built).streets[0];
            int segment=part.builtId;
            part.builtId=int.MaxValue;
            Check(!Valid(restored,map.ExtentMetres),"A subdivision referenced a nonexistent street.");
            part.builtId=segment;
            invalid.districts[0].id=invalid.districts[1].id;
            Check(!ValidDevelopment(invalid,map.ExtentMetres),"Duplicate districts were accepted.");
            guest.Stop();
            host.Stop();
            Check(unsoldStreet!=null,"No new street was available to test removal.");
            var editing=new TerrainMap(manualRoadsOnly:true);
            editing.LoadSave(TerrainMap.ParseSave(unsoldStreet,editing));
            var owner=editing.Towns.Towns[1];
            var open=owner.Development.subdivisions.First(s=>s.Built&&s.Vacant>0);
            var bare=open.lots.First(l=>!l.occupied);
            foreach(bool floodedLot in new[]{true,false})
            {
                var draft=owner.Development.Draft();
                var wetAt=bare.site.Point;
                foreach(var step in editing.Towns.CheckVacantLand(draft,p=>floodedLot&&DistanceSquared(wetAt,p)<1)){}
                var probe=draft.subdivisions.First(s=>s.id==open.id);
                Check(probe.Vacant==open.Vacant-(floodedLot?1:0)&&probe.occupied==open.occupied&&
                    probe.lots.All(l=>!l.occupied||string.IsNullOrEmpty(l.unavailable)),
                    "Flooded lots were counted as ready, or failed to recover.");
                editing.Towns.AllocateDemand(owner,draft,editing.Towns.GrowthStreets(owner));
                editing.Towns.ApplyDevelopment(owner,draft);
                editing.Towns.CheckSurveyOwnership(owner);
            }
            var mirror=new TerrainMap(manualRoadsOnly:true);
            using var editor=new TerrainSession(editing);
            using var viewer=new TerrainSession(mirror);
            editor.Host(0);editor.SetSimulationSpeed(0);
            viewer.Join("127.0.0.1",editor.Port);
            int unused=editing.Towns.Towns[1].Development.subdivisions.Where(s=>s.Built).SelectMany(s=>s.streets)
                .Select(p=>p.builtId).First(id=>!editing.Towns.RequiresRoad(id));
            void SyncEdit(Func<bool> done,string failure)
            {
                var timer=Stopwatch.StartNew();
                while(!done()&&timer.ElapsedMilliseconds<6000){editor.Pump();viewer.Pump();Thread.Sleep(3);}
                Check(done(),failure);
            }
            SyncEdit(()=>viewer.Ready&&mirror.Roads.Roads.ContainsKey(unused),"Guest missed the empty street.");
            editor.RemoveRoad(unused);
            SyncEdit(()=>!mirror.Roads.Roads.ContainsKey(unused),"Guest missed a street removal.");
            foreach(var world in new[]{editing,mirror})
            {
                var current=world.Towns.Towns[1];
                var forecast=current.Development;
                Check(forecast.available==forecast.subdivisions.Where(s=>s.Built)
                    .Sum(s=>s.Vacant)&&forecast.available==forecast.districts.Sum(d=>d.available)&&
                    forecast.remaining==Math.Max(0,forecast.forecast-forecast.available-forecast.committed),
                    "A retired project still supplied vacant lots.");
                Check(!current.roads.Contains(unused)&&!current.Development.subdivisions.Exists(s=>
                    s.Built&&s.streets.Any(l=>l.builtId==unused))&&current.Development.retiredByEdit>0&&
                    Valid(world.Towns.Export(current),world.ExtentMetres),"A removed street still supplied houses.");
            }
            Debug.Log("Neighborhood growth passed. Job centers, demand, staging, flood recovery, multiplayer, mid-opening reload and edits verified.");

            void Wait(Func<bool> done,string failure)
            {
                var timer=Stopwatch.StartNew();
                while(!done()&&timer.ElapsedMilliseconds<6000){host.Pump();guest.Pump();Thread.Sleep(3);}
                Check(done(),failure);
            }
            static void Check(bool pass,string why){if(!pass)throw new InvalidOperationException(why);}
        }
    }
}
#endif
