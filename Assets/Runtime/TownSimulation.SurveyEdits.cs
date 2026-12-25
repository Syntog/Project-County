using System;
using System.Collections.Generic;
using Clipper2Lib;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;
using Street=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // Street and acquisition events are replicated. Apply the identical
        // title change on both peers, without running another growth review.
        static void ReviseSurvey(CityDevelopment city,SubdivisionPlan project,List<SurveyedLot> keep,string reason)
        {
            int vacant=project.Vacant;
            city.retiredLots+=project.capacity-keep.Count;
            if(keep.Count==0)
            {
                city.subdivisions.Remove(project);
                RefreshSupply(city,project,-vacant);
            }
            else
            {
                project.SetLots(keep.ToArray());
                project.stage=project.occupied==project.capacity?SubdivisionStage.Filled:SubdivisionStage.Open;
                project.reason=reason;
                project.changed=city.review;
                RefreshSupply(city,project,project.Vacant-vacant);
            }
            city.nextDesign=city.nextSurvey=0;
        }

        static void RetireLeg(CityDevelopment city,SubdivisionPlan s,int roadId)
        {
            int removed=Array.FindIndex(s.streets,l=>l.builtId==roadId);
            var titles=new List<SurveyedLot>();
            foreach(var lot in s.lots)
            {
                if(lot.leg==removed)continue; // RequiresRoad protects occupied lots.
                if(lot.leg<removed){titles.Add(lot);continue;}
                var shifted=lot.With(lot.site,lot.occupied);
                shifted.leg--;
                titles.Add(shifted);
            }
            s.streets=Array.FindAll(s.streets,l=>l.builtId!=roadId);
            ReviseSurvey(city,s,titles,"Street removed, retained the lots that still have access");
            city.retiredByEdit++;
        }

        void UpdateAcquiredTitles(Town t,Acquisition changes)
        {
            t.Areas=null;
            CityDevelopment next=null;
            foreach(var (_,claim,replacement) in changes.Changes)
            {
                var p=claim.Home.parcel;
                if(p==null||p.subdivisionId==0)continue;
                next??=t.Development.Draft();
                var s=next.subdivisions.Find(q=>q.id==p.subdivisionId);
                if(s==null)continue;
                var titles=new List<SurveyedLot>(s.lots);
                int i=titles.FindIndex(l=>l.site.parcel.lotId==p.lotId);
                if(i<0)continue;
                if(replacement==null)titles.RemoveAt(i);
                else
                {
                    var adjusted=titles[i].With(replacement.Home,true);
                    adjusted.exception="Street acquisition";
                    titles[i]=adjusted;
                }
                ReviseSurvey(next,s,titles,"Updated titles after property acquisition");
            }
            if(next!=null)ApplyDevelopment(t,next);
        }

        // A flood can recede. Keep the surveyed title but do not use
        // its capacity to suppress housing demand until it passes again.
        IEnumerable<byte> CheckVacantLand(CityDevelopment city,Func<MapPoint,bool> wet)
        {
            city.nextGroundCheck=city.review+12;
            foreach(var s in city.subdivisions)
            {
                if(!s.Built||s.occupied==s.capacity)continue;
                bool changed=false;
                for(int i=0;i<s.lots.Length;i++)
                {
                    var lot=s.lots[i];
                    if(lot.occupied)continue;
                    yield return 0;
                    var home=lot.site;
                    string problem="Street removed";
                    if(map.Roads.Roads.TryGetValue(home.parcel.roadId,out var path))
                    {
                        if(ValidatePrepared(SurveySite(lot,path),home,wet,out problem)&&
                            map.IsProcedural&&!map.Suitability.HousingAt(home.x,home.z).Buildable)
                            problem="Unsuitable building ground";
                    }
                    if(string.IsNullOrEmpty(problem)&&string.IsNullOrEmpty(lot.unavailable)||problem==lot.unavailable)continue;
                    if(!changed){s.lots=(SurveyedLot[])s.lots.Clone();changed=true;}
                    if(!string.IsNullOrEmpty(lot.unavailable))s.blocked--;
                    var replacement=lot.With(home,false);
                    replacement.unavailable=problem;
                    if(!string.IsNullOrEmpty(problem))s.blocked++;
                    s.lots[i]=replacement;
                }
            }
        }

        // Player roads may claim vacant land. Do not remove the rest of
        // a neighborhood just because one vacant site lost its frontage.
        void CutVacantTitles(Street road)
        {
            if(road.Structured||road.Road.generated||schedule.Count==0)return;
            Paths64 corridor=null;
            foreach(var town in schedule)
            {
                if(!Overlaps(road.Area,town.Limits.SampleBounds))continue;
                CityDevelopment next=null;
                foreach(var project in town.Development.subdivisions)
                {
                    if(!project.Built||project.occupied>=project.capacity)continue;
                    corridor??=Land.Road(road);
                    if(!project.Bounds.Overlaps(Land.Bounds(corridor))||!Intersects(project.Shape,corridor))continue;
                    var titles=Array.FindAll(project.lots,l=>l.occupied||!Intersects(l.Shape,corridor));
                    if(titles.Length==project.capacity)continue;
                    next??=town.Development.Draft();
                    var s=next.subdivisions.Find(q=>q.id==project.id);
                    ReviseSurvey(next,s,new List<SurveyedLot>(titles),"Released vacant land for a new road");
                }
                if(next!=null)ApplyDevelopment(town,next);
            }
        }
    }
}
