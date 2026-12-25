using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        [Serializable] sealed class DevelopmentReport
        {
            public int schemaVersion=2;
            public string version="City roads V1.2.1",worldCode;
            public string[] visibleLayers,subdivisionStages=Enum.GetNames(typeof(SubdivisionStage)),
                corridorStages=Enum.GetNames(typeof(CorridorStage)),roadTypes=Enum.GetNames(typeof(RoadType));
            public string lotSource="Individual surveyed lots, assigned by subdivision and lot number";
            public string jobsSource="Households supported by local workplaces";
            public float futureArterialWidthMetres=RoadProfile.ArterialSetback*2;
            public double riverBankClearanceMetres=BankClearance;
            public List<PlanningSnapshot> cities=new();
        }

        [Serializable] sealed class PlanningSnapshot
        {
            public int cityId,review,households,streetBuildings,neighborhoods,subdivisions;
            public int surveyHouseholds,ruralHomes,emptyProjects,longVacantProjects;
            public int riverConflictsThisSession,wetStreetEdgesThisSession,steepCrossSlopesThisSession,lastRiverReview;
            public int plannedLots,committedLots,availableLots,occupiedLots,exceptionLots,normalLots,unavailableLots;
            public NeighborhoodArea[] neighborhoodAreas;
            public int approved,building,open,filled,deferred,activeNeighborhoods,forecastHouseholds;
            public double recentPlanningCpuMs,peakPlanningStepMs;
            public string name,stalledReason,arterialDecision;
            public int projectedUnserved,queuedStreets,independentStreets;
            public int reviewInProgress,reviewSteps,planningSteps;
            public string currentActivity;
            public double reviewElapsedMs,planningWorkMs;
            public bool awaitingSurvey,restartingReview;
            public List<PlanningItem> queue=new();
            public List<RejectedStreet> rejectedRoutes=new();
            public CityDevelopment plan;
            public StreetReview[] recentReviews;
            public PlanningChange[] changes;
        }

        // Keep changes across several construction cycles, independently of
        // the shorter and much more detailed per-review diagnostic history.
        [Serializable] internal sealed class PlanningChange
        {
            public int review,neighborhood,subdivision,streets,lots;
            public double acres;
            public string action,reason;
        }

        public sealed partial class Town
        {
            internal readonly Queue<PlanningChange> PlanningChanges=new();
            internal void RecordChanges(CityDevelopment next)
            {
                var before=Development;
                if(before==next)return;
                if(next.splitReview!=before.splitReview)
                    foreach(var d in next.districts)
                    {
                        var previous=before.districts.Find(p=>p.id==d.id);
                        if(previous!=null&&Math.Abs(previous.acres-d.acres)<.05)continue;
                        Record(new PlanningChange{neighborhood=d.id,streets=d.streets.Length,acres=d.acres,
                            action=previous==null?"Neighborhood formed":"Neighborhood resized",reason=next.designReason});
                    }
                var stages=new Dictionary<int,SubdivisionStage>();
                foreach(var s in before.subdivisions)stages[s.id]=s.stage;
                foreach(var s in next.subdivisions)
                    if(!stages.TryGetValue(s.id,out var stage)||s.stage!=stage)
                        Record(new PlanningChange{neighborhood=s.district,subdivision=s.id,acres=s.acres,
                            streets=s.streets.Length,lots=s.capacity,action=s.stage.ToString(),
                            reason=s.stage==SubdivisionStage.Filled?"All surveyed lots occupied":s.reason});
                if(next.lastArterial>before.lastArterial)
                    Record(new PlanningChange{action="Arterial opened",streets=1,reason=next.arterialDecision});
                if(next.accessBuilt>before.accessBuilt)
                    Record(new PlanningChange{action="Access opened",streets=1,reason="Served annexed land"});
                if(next.retiredByEdit>before.retiredByEdit)
                    Record(new PlanningChange{action="Project retired",reason="Street removed after opening"});

                void Record(PlanningChange change)
                {
                    if(PlanningChanges.Count==48)PlanningChanges.Dequeue();
                    change.review=next.review;
                    PlanningChanges.Enqueue(change);
                }
            }
        }

        [Serializable] sealed class PlanningItem
        {
            public int priority,neighborhood,subdivision,streets,surveyedLots,pressure,ageInReviews;
            public string stage,reason;
        }

        internal string DevelopmentReportJson(string[] visibleLayers)
        {
            var report=new DevelopmentReport{worldCode=map.World?.Recipe.Code,visibleLayers=visibleLayers};
            foreach(var t in schedule)
            {
                var city=t.Development;
                var item=new PlanningSnapshot{cityId=t.Id,name=t.Name,plan=city,review=t.LastDecision.review,
                    households=t.HouseholdCount,streetBuildings=t.homes.Count,forecastHouseholds=city.forecast,
                    availableLots=city.available,committedLots=city.committed,projectedUnserved=city.remaining,
                    neighborhoodAreas=NeighborhoodAreas(t),
                    riverConflictsThisSession=t.RiverConflicts,lastRiverReview=t.LastRiverReview,
                    wetStreetEdgesThisSession=t.WetStreetEdges,steepCrossSlopesThisSession=t.SteepCrossSlopes,
                    neighborhoods=city.districts.Count,subdivisions=city.subdivisions.Count,
                    independentStreets=city.newStreets,arterialDecision=city.arterialDecision,
                    recentReviews=t.Recent.ToArray(),changes=t.PlanningChanges.ToArray(),stalledReason=t.Stalled?t.LastDecision.reason:
                        t.LastReview?.frontageExhausted==true?t.LastReview.annexation:null};
                report.cities.Add(item);
                // Include unfinished work even before the first district plan
                // exists. Elapsed time includes frames spent serving other cities.
                if(t.Review is { } work)
                {
                    item.reviewInProgress=t.LastDecision.review+1;
                    item.reviewSteps=work.Report.steps;
                    item.planningSteps=work.Report.planningSteps;
                    item.currentActivity=work.Activity;
                    item.awaitingSurvey=work.Waiting is {IsCompleted:false};
                    item.restartingReview=work.Invalidated;
                    item.reviewElapsedMs=(System.Diagnostics.Stopwatch.GetTimestamp()-work.Report.Started)*1000d/
                        System.Diagnostics.Stopwatch.Frequency;
                    item.planningWorkMs=work.Report.planningMilliseconds;
                }
                foreach(var r in item.recentReviews)
                {
                    item.recentPlanningCpuMs+=r.planningMilliseconds;
                    item.peakPlanningStepMs=Math.Max(item.peakPlanningStepMs,r.peakPlanningStepMs);
                    if(r.rejections!=null)item.rejectedRoutes.AddRange(r.rejections);
                }
                foreach(var d in city.districts)
                {
                    item.surveyHouseholds+=d.households;
                    item.ruralHomes+=d.ruralHomes;
                    if(d.pressure>0||d.committed>0)item.activeNeighborhoods++;
                }
                foreach(var s in city.subdivisions)
                {
                    if(s.stage!=SubdivisionStage.Deferred)foreach(var lot in s.lots)
                        if(string.IsNullOrEmpty(lot.exception))item.normalLots++;else item.exceptionLots++;
                    switch(s.stage)
                    {
                        case SubdivisionStage.Planned:item.plannedLots+=s.capacity;break;
                        case SubdivisionStage.Approved:item.approved++;break;
                        case SubdivisionStage.Building:item.building++;break;
                        case SubdivisionStage.Open:item.open++;break;
                        case SubdivisionStage.Filled:item.filled++;break;
                        case SubdivisionStage.Deferred:item.deferred++;break;
                    }
                    if(s.Built)
                    {
                        item.occupiedLots+=s.occupied;item.unavailableLots+=s.blocked;
                        if(s.occupied==0)
                        {
                            item.emptyProjects++;
                            if(s.Aged(city.review))item.longVacantProjects++;
                        }
                        continue;
                    }
                    if(s.Committed)item.queuedStreets+=s.streets.Length;
                    var district=city.districts.Find(d=>d.id==s.district);
                    item.queue.Add(new PlanningItem{neighborhood=s.district,subdivision=s.id,
                        pressure=district?.pressure??0,streets=s.streets.Length,surveyedLots=s.capacity,
                        ageInReviews=item.review-s.created,stage=s.stage.ToString(),reason=s.reason,
                        priority=s.stage==SubdivisionStage.Building?0:s.stage==SubdivisionStage.Approved?1:
                            s.stage==SubdivisionStage.Planned?2:3});
                }
                item.queue.Sort((a,b)=>{
                    int rank=a.priority.CompareTo(b.priority);
                    if(rank==0)rank=b.pressure.CompareTo(a.pressure);
                    return rank==0?a.neighborhood.CompareTo(b.neighborhood):rank;
                });
                for(int i=0;i<item.queue.Count;i++)item.queue[i].priority=item.queue[i].stage=="Deferred"?0:i+1;
            }
            return JsonUtility.ToJson(report,true);
        }
    }
}
