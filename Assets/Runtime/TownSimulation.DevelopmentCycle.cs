using System;
using System.Collections.Generic;
using System.Diagnostics;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;
using Street=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // Work on a private copy across simulation frames. CPU time excludes
        // frames spent waiting for another town or a background parcel survey.
        IEnumerable<byte> ReviewDevelopment(GrowthReview work,Func<MapPoint,bool> wet)
        {
            var t=work.Town;
            int turn=t.LastDecision.review+1;
            if(t.roads.Count==0||t.Development.review>=turn)yield break;
            using var steps=AdvanceDevelopment(work,wet,turn).GetEnumerator();
            while(true)
            {
                long start=Stopwatch.GetTimestamp();
                bool more=steps.MoveNext();
                work.Activity=work.Report.planningPhase;
                double ms=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency;
                work.Report.planningMilliseconds+=ms;
                if(ms>work.Report.peakPlanningStepMs)
                {work.Report.peakPlanningStepMs=ms;work.Report.peakPlanningPhase=work.Report.planningPhase;}
                switch(work.Report.planningPhase)
                {
                    case "Districts":work.Report.districtMilliseconds+=ms;break;
                    case "Corridors":work.Report.corridorMilliseconds+=ms;break;
                    case "Subdivisions":work.Report.subdivisionMilliseconds+=ms;break;
                    case "Expansion access":work.Report.accessMilliseconds+=ms;break;
                    case "Construction":work.Report.constructionMilliseconds+=ms;break;
                }
                if(!more)yield break;
                work.Report.planningSteps++;
                yield return 0;
            }
        }

        IEnumerable<byte> AdvanceDevelopment(GrowthReview work,Func<MapPoint,bool> wet,int turn)
        {
            var t=work.Town;
            var report=work.Report;
            report.planningPhase="Districts";
            var previous=t.Development;
            double acres=t.Limits.SquareMiles*640;
            bool annexed=Math.Abs(acres-previous.municipalAcres)>.001;
            int layout=EmploymentLayout(t);
            bool jobs=layout!=previous.employmentLayout;
            bool due=previous.subdivisions.Exists(s=>s.Committed);
            // The first few streets define the local grid. In a mature town
            // it takes a substantial change in the network to revisit it.
            bool realign=(t.roads.Count-previous.designedRoads)*12>=Math.Max(1,previous.designedRoads);
            bool redraw=(t.Redesign||realign)&&turn>=previous.nextDesign;
            var extension=t.policy.awaitingDevelopment&&Unmet(t)>0?t.FringeStreet:null;
            if(turn<previous.nextSurvey&&!annexed&&!jobs&&!redraw&&!due&&extension==null)yield break;

            var city=previous.Draft();
            city.review=turn;
            city.nextSurvey=turn+(Unmet(t)==0?12:3);
            city.employment=Employment(t);
            city.employmentLayout=layout;
            city.municipalAcres=acres;
            city.municipalVersion=t.MunicipalRevision;
            var box=Land.Bounds(MunicipalShape(t.Limits));
            var access=NearbyStreets(box.Center,Math.Max(box.Width,box.Height)*.5+50);
            bool first=city.districts.Count==0;
            bool growth=turn-city.splitReview>=48&&t.homes.Count>0;
            bool rebuild=first||annexed||redraw||growth||jobs||
                previous.districts.Exists(d=>d.pendingSince>0&&turn-d.pendingSince>=12);
            if(rebuild)
            {
                city.designReason=first?"First survey":annexed?"Municipal boundary changed":
                    redraw?(t.Redesign?"Road or terrain edit":"New streets define the neighborhood"):
                    "Reassessed density and city phases";
                foreach(byte step in PartitionCity(work,city,access,wet))yield return step;
                city.nextDesign=turn+12;
                city.designedRoads=t.roads.Count;
            }
            if(city.districts.Count==0)yield break;

            city.subdivisions.RemoveAll(s=>s.stage==SubdivisionStage.Deferred&&turn-s.changed>=18);
            foreach(var s in city.subdivisions)
            {
                if(Unmet(t)==0&&(s.Committed||s.stage==SubdivisionStage.Planned))
                {
                    // No pavement exists until the package opens. A factory
                    // closure or the last sale can release an unneeded permit.
                    s.stage=SubdivisionStage.Deferred;s.changed=turn;
                    s.reason="Local housing demand met before construction";
                }
                else if(s.stage==SubdivisionStage.Approved)
                {
                    s.stage=SubdivisionStage.Building;s.changed=turn;
                    s.reason="Last checks before opening all streets";
                }
                else if(s.stage==SubdivisionStage.Planned&&(turn-s.created>=24||redraw))
                {
                    s.stage=SubdivisionStage.Deferred;s.changed=turn;
                    s.reason=redraw?"Resurvey after a layout change":"Forecast or available land changed";
                }
            }

            if(redraw||turn>=city.nextGroundCheck)
                foreach(byte step in CheckVacantLand(city,wet))yield return step;
            AllocateDemand(t,city,access);
            if(rebuild||jobs)
            {
                if(!rebuild)city.designReason="Jobs changed near a planning area";
                foreach(var d in city.districts)
                {
                    if(!redraw&&(!jobs||d.jobs==0)&&d.designed>0&&turn-d.designed<96)continue;
                    foreach(byte step in DesignNeighborhood(t,d,access,city))yield return step;
                }
            }
            report.planningPhase="Corridors";
            foreach(byte step in PlanCorridors(t,city,access))yield return step;
            if(!t.policy.awaitingDevelopment&&Unmet(t)>0&&turn>=city.nextArterial)
            {
                foreach(byte step in DistrictApproaches(work,city,access,wet))yield return step;
                if(city.approaches.Length>0||previous.approaches.Length>0)
                    foreach(byte step in PlanCorridors(t,city,access))yield return step;
            }

            // Preserve the small-town starter sequence. A major employment
            // center can call for a second construction front much earlier.
            bool active=(t.homes.Count>=14||city.marketDemand>=24&&t.homes.Count>=3)&&
                !t.policy.awaitingDevelopment&&Unmet(t)>0;
            if(active)
            {
                report.planningPhase="Subdivisions";
                IssuePermits(t,city,report);
                foreach(var d in city.districts)
                {
                    if(d.pressure<3||d.nextSurvey>turn||d.committed>0||
                        city.subdivisions.Exists(s=>s.district==d.id&&s.stage==SubdivisionStage.Planned))continue;
                    city.attempts++;
                    int count=city.subdivisions.Count;
                    foreach(byte step in PlanSubdivision(work,city,d,access,wet))yield return step;
                    if(count==city.subdivisions.Count)city.rejected++;
                }
            }

            report.planningPhase="Corridors";
            var arterial=new List<PlannedStreet>();
            foreach(byte step in AuthorizeArterial(work,city,wet,arterial))yield return step;

            // Annexation can expose a single lot on an older road. Selling
            // that lot must not discard the surveyed connection that made
            // the expansion viable. Check it before choosing a home.
            bool extend=false;
            if(extension!=null)
            {
                report.planningPhase="Expansion access";
                report.accessDecision="Access no longer fits";
                if(!DisplacesCorridor(t,extension,true)&&SurveyProject(t,new[]{extension},wet,
                    new List<RoadRecord>(),report,out var preview,out _))
                {
                    var link=new Street(preview[0]);
                    int minimum=TownGrowthRules.Current.tuning.version_one.minimum_street_sites;
                    var sites=new List<TownHome>();
                    foreach(var step in PreviewStreetLots(work,link,wet,minimum+1,sites))yield return step;
                    extend=sites.Count>=minimum&&(!t.EconomicGrowth||sites.Exists(h=>
                        Appeal(t.Employers,h.Point,link.Road.startRoadId)>=1));
                    report.accessDecision=extend?"Surveyed access ready":"Insufficient buildable frontage";
                }
            }

            // A competing project is tested against every prior acceptance
            // before any of their geometry becomes visible in the live map.
            report.planningPhase="Construction";
            var ready=new List<RoadRecord>();
            int firstId=map.Roads.NextId;
            if(extend)
            {
                if(SurveyProject(t,new[]{extension},wet,ready,report,out var batch,out var error))
                {
                    ready.AddRange(batch);
                    city.accessBuilt++;city.lastAccess=turn;
                    report.accessDecision="Opened access to annexed land";
                    if(extension.type==RoadType.Arterial)
                    {city.majorBuilt++;report.arterialsOpened++;city.lastArterial=turn;city.arterialDecision=report.accessDecision;}
                }
                else report.accessDecision=error;
            }
            foreach(var s in city.subdivisions)
            {
                if(s.stage!=SubdivisionStage.Building||s.changed>=turn)continue;
                yield return 0;
                if(map.Roads.NextId!=firstId||work.Invalidated){work.Invalidated=true;yield break;}
                if(!SurveyProject(t,s.streets,wet,ready,report,out var batch,out var error)||
                    !RecheckSurvey(s,batch,ready,wet,out error))
                {
                    SettlePermit(city,s,false);
                    s.stage=SubdivisionStage.Deferred;s.reason=error;s.changed=turn;
                    city.rejected++;
                    continue;
                }
                SettlePermit(city,s,true);
                s.stage=SubdivisionStage.Open;s.opened=s.changed=turn;
                s.reason="All streets connected and open";
                var lines=new PlannedStreet[batch.Count];
                for(int i=0;i<lines.Length;i++)
                {
                    lines[i]=PlannedStreet.From(new Street(batch[i]),s.streets[i].reason,s.id,i);
                    lines[i].builtId=batch[i].id;
                }
                s.streets=lines;
                ready.AddRange(batch);
                report.subdivisionsOpened++;city.opened++;
            }
            if(arterial.Count>0)
            {
                if(SurveyProject(t,arterial.ToArray(),wet,ready,report,out var batch,out var error))
                {
                    ready.AddRange(batch);city.majorBuilt++;report.arterialsOpened++;city.lastArterial=turn;
                }
                else city.arterialDecision=error;
            }
            if(work.Invalidated||map.Roads.NextId!=firstId){work.Invalidated=true;yield break;}

            // No yields from here to publication. The trial graph performed
            // the same terrain and title checks and disallowed farm cuts.
            var ids=ready.Count>0?OpenSurveyed(t,ready):Array.Empty<int>();
            city.openedRoads=ids;
            if(ready.Count>0)
            {
                // These synchronous notifications invalidated other towns and
                // our old frontage cache. Our own housing search starts below.
                work.Invalidated=false;
                Served(t);
                var keep=new List<PlannedStreet>();
                foreach(var line in t.plans)
                    if(line.width>0&&!Array.Exists(ids,id=>Compete(map.Roads.Roads[id],line)))keep.Add(line);
                SetPlan(work,keep.ToArray());
                city.newStreets+=ready.Count;city.lastRoad=turn;
                report.independentStreets=ready.Count;
                report.independentRoadIds=ids;
                report.streetAttempted=true;
                report.development=city.accessBuilt>previous.accessBuilt?report.accessDecision:
                    report.subdivisionsOpened+" subdivisions opened, "+report.arterialsOpened+" arterial segments";
                foreach(int id in ids)TrackOpenRoute(city,id);
            }
            else if(report.permitsIssued>0)report.development="Approved subdivision streets";
            else if(due)report.development="Reviewing construction";
            else if(report.districtSurveys>0)report.development="Surveyed opportunities";
            else report.development=active?"Reviewing supply":"Monitoring growth";
            if(rebuild)t.Redesign=false;
            city.revision++;
            ApplyDevelopment(t,city);
            if(due||report.permitsIssued>0||report.districtSurveys>0||city.approaches!=previous.approaches||
                previous.subdivisions.Exists(s=>s.stage==SubdivisionStage.Planned))RefreshReservations(t);
            DevelopmentChanged?.Invoke(t,ids);
        }
    }
}
