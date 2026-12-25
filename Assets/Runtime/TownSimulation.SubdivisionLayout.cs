using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;
using Street=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // Choose a whole number of frontages and share the remainder across
        // the entire row. The block controls the proportions, the district the
        // acreage. Never squeeze an extra small lot into the last few metres.
        internal static (int count,float width,float depth) FitRow(float available,float acres,float ratio)
        {
            float area=acres*SquareMetresPerAcre;
            float preferred=Mathf.Sqrt(area/ratio);
            float min=Mathf.Sqrt(area*.905f/1.75f);
            if(available<min)return default;
            int capacity=Mathf.FloorToInt(available/min);
            int count=Math.Clamp(Mathf.RoundToInt(available/preferred),1,capacity);
            float width=available/count;
            if(width>Mathf.Sqrt(area*1.095f)&&count<capacity)width=available/++count;
            width=Mathf.Min(width,Mathf.Sqrt(area*1.095f));
            float depth=Mathf.Clamp(area/width,width,width*1.75f);
            return (count,width,depth);
        }

        static float EndSpace(Street road,int id,List<Street> batch,RoadNetwork network)
        {
            if(id<=0)return 0;
            var cross=batch.Find(r=>r.Road.id==id);
            if(cross==null)network.Roads.TryGetValue(id,out cross);
            return cross==null?6:FrontOffset(cross)+.08f;
        }

        static bool NeatLot(Paths64 shape,LotSite site,double area)
        {
            if(shape.Count!=1||!Land.HasWorkingWidth(shape,6))return false;
            var axis=site.Road.At(site.Travel).Direction;
            var span=SpanAlong(shape,site.Edge,axis);
            var depth=SpanAlong(shape,site.Edge,LeftOf(axis));
            float width=span.max-span.min,length=depth.max-depth.min;
            return width>=12&&length>=14&&length>=width*.80f&&length<=width*2.1f&&
                area*SquareMetresPerAcre>=width*length*(site.Road.Road.curved?.72f:.83f);
        }

        // The private street graph has already snapped all intersections.
        // Survey BOTH banks against the actual pavement of every leg and all
        // existing titles. Keep only continuous runs, without a bounding box.
        IEnumerable<byte> LayOutLots(GrowthReview work,CityDevelopment city,NeighborhoodPlan d,
            List<RoadRecord> batch,Func<MapPoint,bool> wet,List<SurveyedLot> result)
        {
            var t=work.Town;
            var roads=batch.ConvertAll(record=>new Street(record));
            var outlines=new Paths64();
            foreach(var street in roads)outlines.AddRange(Land.Road(street));
            var report=work.Report;
            report.subdivisionCapacityChecks++;
            foreach(var earlier in city.subdivisions)
                if(earlier.created==city.review&&earlier.stage==SubdivisionStage.Planned&&Intersects(outlines,earlier.Shape))
                {Reject("Street overlaps another pending survey");yield break;}
            var pending=new List<TownHome>();
            int budget=Math.Max(6,d.pressure*2);
            int potential=0,linked=0;
            var template=TownGrowthRules.Current.parcel_templates.standard_detached;
            float ratio=BlockRatio(d,roads[0].Road.Start,t.LayoutSeed);
            for(int leg=0;leg<roads.Count;leg++)
            {
                var road=roads[leg];
                float first=EndSpace(road,road.Road.startRoadId,roads,map.Roads);
                float back=EndSpace(road,road.Road.endRoadId,roads,map.Roads);
                if(road.Road.turnaround)back=RoadNetwork.TurnaroundRadius+2;
                foreach(var other in roads)
                    if(other!=road&&other.Road.startRoadId==road.Road.id&&
                        DistanceSquared(other.Road.Start,road.Road.End)<1)back=Math.Max(back,FrontOffset(other)+.08f);
                float available=road.Length-first-back;
                var row=FitRow(available,d.lotAcres,ratio);
                if(row.count==0){Reject("Street too short for neighborhood lot width");yield break;}
                int slots=Math.Min(row.count,Math.Max(1,(budget-result.Count)/(roads.Count-leg)+1));
                float origin=first+Mathf.Max(0,available-row.count*row.width)*.5f;
                int before=result.Count;
                var anchor=new LotSite(road,road.Length*.5f,1,road.At(road.Length*.5f).Point,0);
                var survey=new ParcelSurvey(this,anchor,road.Length*.5f+row.depth+row.width*.5f+14){ExactRow=true};
                survey.Include(outlines);
                foreach(var project in city.subdivisions)
                    if(project.created==city.review&&project.stage!=SubdivisionStage.Deferred)
                    {survey.Include(project.Shape);survey.Include(project.Pavement);}
                yield return 0;
                foreach(int side in LotSides)
                {
                    var run=new List<SurveyedLot>();
                    var best=new List<SurveyedLot>();
                    potential+=slots;
                    for(int j=0;j<slots;j++)
                    {
                        yield return 0;
                        float travel=origin+row.width*(j+.5f);
                        var edge=road.At(travel).Offset(side*FrontOffset(road));
                        var site=new LotSite(road,travel,side,edge,0);
                        if(!TryLot(site,j==0||j==row.count-1,out var lot))
                        {
                            if(run.Count>best.Count)best=run;
                            run=new List<SurveyedLot>();
                            continue;
                        }
                        run.Add(lot);
                    }
                    if(run.Count>best.Count)best=run;
                    // Leave room to serve the other streets and the opposite
                    // bank. A later project can extend along unused frontage.
                    int remaining=budget-result.Count-(roads.Count-leg-1);
                    int take=Math.Min(best.Count,Math.Max(0,remaining));
                    if(side<0&&take==remaining&&take>1)take--;
                    if(take>1)linked+=take;
                    for(int j=0;j<take;j++)
                    {
                        var lot=best[j];
                        var home=lot.site;
                        home.parcel=home.parcel.Assigned(0,city.nextSubdivision,result.Count+1);
                        lot.site=home;
                        result.Add(lot);pending.Add(home);
                    }
                }
                if(result.Count==before){Reject("A street would serve no usable lots");yield break;}

                bool TryLot(LotSite site,bool end,out SurveyedLot lot)
                {
                    lot=null;
                    report.parcelsTested++;
                    if(!t.Limits.Contains(site.Edge)||wet?.Invoke(site.Edge)==true)return false;
                    // A coarse search seam is not a fence. Keep the entire
                    // connected block under its originating neighborhood.
                    if(batch.Count==1&&!d.Contains(site.Edge))return false;
                    bool curve=road.Road.curved;
                    float minimum=curve||end?.79f:.90f;
                    if(!FitParcel(site,t.Limits,"standard_detached",row.width,row.depth,template.footprint_m2,
                        template.stories,minimum,.83f,null,pending,out var home,survey,out var why))
                    {report.RejectLot(site,"subdivision",why);return false;}
                    var shape=Land.Paths(home.parcel.boundary);
                    double acres=Land.Acres(shape);
                    double fit=acres/d.lotAcres;
                    string exception=null;
                    if(fit<.90||fit>1.10)
                    {
                        if((!end&&!curve)||fit<.79||fit>1.20)return false;
                        exception=curve?"Curved frontage":"Constrained row end";
                    }
                    if(!NeatLot(shape,site,acres)||!ClearLotDrive(site,home,shape))return false;
                    if(t.EconomicGrowth&&Appeal(t.Employers,home.Point,batch[0].startRoadId)<1)return false;
                    if(!ValidatePrepared(site,home,wet,out why))
                    {report.RejectLot(site,"subdivision",why);return false;}
                    if(map.IsProcedural&&!map.Suitability.HousingAt(home.x,home.z).Buildable)return false;
                    lot=new SurveyedLot{leg=leg,side=site.Side,travel=site.Travel,site=home,acres=acres,
                        depthRatio=row.depth/row.width,exception=exception};
                    return true;
                }
            }
            // Reject fragmented rows even if the gross acreage looked ample.
            // Large rural lots may legitimately use one side of a short road.
            bool fragmented=d.lotAcres<3&&potential>=4&&linked*3<result.Count*2;
            if(fragmented||result.Count<Math.Max(roads.Count,roads[0].Road.turnaround?3:2)||
                result.Count<Math.Min(potential,budget)*.55f)
            {Reject("Too little continuous frontage");yield break;}
            var plots=new Paths64();
            double net=0;
            for(int i=0;i<result.Count;i++)
            {
                var lot=result[i];
                var bounds=Land.Bounds(lot.Shape);
                for(int j=0;j<i;j++)
                {
                    var other=result[j].Shape;
                    if(bounds.Overlaps(Land.Bounds(other))&&(Intersects(other,lot.Shape)||Intersects(lot.Shape,other)))
                    {Reject("Overlapping row edges");yield break;}
                }
                plots.AddRange(lot.Shape);net+=lot.acres;
            }
            if(Math.Abs(Land.Acres(Clipper.Union(plots,FillRule.NonZero))-net)>.0001)
                Reject("Overlapping row edges");

            void Reject(string why)
            {
                result.Clear();city.rejectedLayouts++;report.rejectedLayouts++;
                report.Reject(PlannedStreet.Surveyed(roads[0].Road.Start,roads[0].Road.End,null,roads[0].Road.type),why,roads[0]);
            }
        }

        bool RecheckSurvey(SubdivisionPlan project,List<RoadRecord> batch,List<RoadRecord> ready,
            Func<MapPoint,bool> wet,out string error)
        {
            var streets=batch.ConvertAll(r=>new Street(r));
            var paved=new Paths64();
            foreach(var s in streets)paved.AddRange(Land.Road(s));
            foreach(var r in ready)paved.AddRange(Land.Road(new Street(r)));
            error="Street work crosses a surveyed lot";
            if(Intersects(project.Shape,paved))return false;
            foreach(var lot in project.lots)
            {
                var site=SurveySite(lot,streets[lot.leg]);
                error="Driveway alignment changed";
                if(!ClearLotDrive(site,lot.site,lot.Shape)||!ValidatePrepared(site,lot.site,wet,out error))return false;
            }
            var published=new SurveyedLot[project.capacity];
            for(int i=0;i<published.Length;i++)
            {
                var lot=project.lots[i];
                var home=lot.site;
                home.parcel=home.parcel.Assigned(batch[lot.leg].id,project.id,home.parcel.lotId);
                published[i]=lot.With(home,false);
            }
            project.lots=published;
            error=null;
            return true;
        }
    }
}
