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
        // Surveys protect the entire title, including the rear yard. The
        // real claim index takes over at sale. An unrelated driveway on the
        // same road, or an existing house inside an old outline, sells nothing.
        void CollectSurveys(FarmBounds area,Paths64 result,TownParcel own=null,bool holdAccess=true)
        {
            foreach(var town in schedule)
            {
                var limits=town.Limits;
                if(area.Right<limits.minX||area.Left>limits.maxX||area.Bottom>limits.maxZ||area.Top<limits.minZ)continue;
                foreach(var s in town.Development.subdivisions)
                {
                    if(s.stage==SubdivisionStage.Deferred||s.capacity==s.occupied)continue;
                    if(holdAccess&&!s.Built&&area.Overlaps(Land.Bounds(s.Pavement)))result.AddRange(s.Pavement);
                    if(!area.Overlaps(s.Bounds))continue;
                    foreach(var lot in s.lots)
                        if(!lot.occupied&&lot.site.parcel!=own&&area.Overlaps(Land.Bounds(lot.Shape)))
                            result.AddRange(lot.Shape);
                }
            }
        }

        bool IntersectsSurvey(Paths64 shape)
        {
            if(schedule.Count==0||shape.Count==0)return false;
            var other=new Paths64();
            CollectSurveys(Land.Bounds(shape),other,holdAccess:false);
            return Intersects(shape,other);
        }

        static bool ValidSurvey(SubdivisionPlan s,double extent)
        {
            if(s.lots==null||s.lots.Length!=s.capacity||s.capacity>1024||s.occupied>s.capacity||
                s.blocked<0||s.blocked>s.capacity-s.occupied)return false;
            var numbers=new HashSet<int>();
            double area=0;
            int occupied=0,blocked=0;
            foreach(var lot in s.lots)
            {
                if(lot==null||(uint)lot.leg>=s.streets.Length||Math.Abs((long)lot.side)!=1||
                    !(lot.travel>=0&&lot.travel<10000)||!(lot.acres>0&&lot.acres<=20)||
                    !(lot.depthRatio>0&&lot.depthRatio<4)||lot.exception?.Length>80)return false;
                var home=lot.site;
                var p=home.parcel;
                if(p?.boundary==null||p.boundary.Length==0||p.subdivisionId!=s.id||p.lotId<=0||
                    !numbers.Add(p.lotId)||p.roadId!=s.streets[lot.leg].builtId||lot.occupied&&!s.Built)return false;
                // Before opening only the stable street leg is known.
                if(!s.Built)home.parcel=p.Assigned(1,s.id,p.lotId);
                if(!ValidHome(home,extent)||Math.Abs(Land.Acres(lot.Shape)-lot.acres)>.0001||
                    !Land.Contains(lot.Shape,home.Point)||!s.Contains(home.Point))return false;
                if(string.IsNullOrEmpty(lot.exception)&&Math.Abs(lot.acres/s.lotAcres-1)>.10001)return false;
                area+=lot.acres;
                if(lot.occupied)occupied++;
                if(!string.IsNullOrEmpty(lot.unavailable))
                {
                    if(!s.Built||lot.occupied||lot.unavailable.Length>120)return false;
                    blocked++;
                }
            }
            return occupied==s.occupied&&blocked==s.blocked&&Math.Abs(area-s.acres)<.0001&&Math.Abs(Land.Acres(s.Shape)-area)<.0003;
        }

        // A house can be upgraded in place. Its road, driveway, site and
        // property lines must still correspond to exactly one sold title.
        static bool SameTitle(TownHome a,TownHome b)
        {
            var p=a.parcel;var q=b.parcel;
            if(p==null||q==null||p.roadId!=q.roadId||p.subdivisionId!=q.subdivisionId||p.lotId!=q.lotId||
                DistanceSquared(a.Point,b.Point)>.000001||DistanceSquared(p.Access,q.Access)>.000001||
                p.boundary==null||q.boundary==null||p.boundary.Length!=q.boundary.Length)return false;
            if(p.boundary==q.boundary)return true;
            for(int i=0;i<p.boundary.Length;i++)
            {
                var first=p.boundary[i].points;var second=q.boundary[i].points;
                if(first.Length!=second.Length)return false;
                for(int j=0;j<first.Length;j++)
                    if(DistanceSquared(first[j].Point,second[j].Point)>.000001)return false;
            }
            return true;
        }

        static bool ValidSales(CityDevelopment plan,IEnumerable<TownHome> homes)
        {
            var sold=new Dictionary<(int project,int lot),TownHome>();
            if(plan!=null)foreach(var project in plan.subdivisions)
            foreach(var lot in project.lots)
                if(lot.occupied)sold.Add((project.id,lot.site.parcel.lotId),lot.site);
            foreach(var home in homes)
            {
                var p=home.parcel;
                if(p==null||p.subdivisionId==0)continue;
                if(!sold.Remove((p.subdivisionId,p.lotId),out var title)||!SameTitle(home,title))return false;
            }
            return sold.Count==0;
        }

        static LotSite SurveySite(SurveyedLot lot,Street road,double score=0,float pull=0)=>
            new(road,lot.travel,lot.side,road.At(lot.travel).Offset(lot.side*FrontOffset(road)),score,pull);

        // Match the driveway check in the block inspector, including the
        // approach beyond the public sidewalk on the inside of a bend.
        static bool ClearLotDrive(LotSite site,TownHome home,Paths64 shape)
        {
            var entry=site.Road.At(site.Travel);
            if(DistanceSquared(entry.Point,home.parcel.Access)>.04)return false;
            double length=Math.Sqrt(DistanceSquared(home.Point,entry.Point));
            for(double t=FrontOffset(site.Road)+.32;t<length;t+=1.5)
            {
                var p=new MapPoint(entry.Point.X+(home.x-entry.Point.X)*t/length,
                    entry.Point.Z+(home.z-entry.Point.Z)*t/length);
                if(!Land.Contains(shape,p))return false;
            }
            return true;
        }

        IEnumerable<byte> FindSurveyedLot(GrowthReview work,FrontageChoice choice,Func<MapPoint,bool> wet,LotReserve reserve)
        {
            var t=work.Town;
            var queue=new List<(SubdivisionPlan s,SurveyedLot lot,LotSite site,bool adjoining)>();
            foreach(var project in t.Development.subdivisions)
            {
                if(project.stage!=SubdivisionStage.Open||project.Vacant==0)continue;
                foreach(var lot in project.lots)
                {
                    if(lot.occupied||!string.IsNullOrEmpty(lot.unavailable)||
                        !map.Roads.Roads.TryGetValue(lot.site.parcel.roadId,out var road))continue;
                    var p=lot.site.Point;
                    float pull=t.EconomicGrowth?(float)Appeal(t.Employers,p,road.Road.id):0;
                    if(t.EconomicGrowth&&pull<1)continue;
                    double score=DistanceSquared(t.Center,p);
                    if(t.EconomicGrowth)score=score*.001-pull*1000;
                    var site=SurveySite(lot,road,score,pull);
                    if(work.Skipped(site))continue;
                    if(queue.Count%8==7)yield return 0;
                    bool adjoining=reserve==null&&AdjoinsHome(lot.Shape);
                    queue.Add((project,lot,site,adjoining));
                }
            }
            // Grow outward from the last house in a row. Prioritize a
            // stranded project over distant new frontage after a short wait.
            queue.Sort((a,b)=>{
                int priority=(work.Town.LastDecision.review-b.s.opened>16)
                    .CompareTo(work.Town.LastDecision.review-a.s.opened>16);
                if(priority==0)priority=b.adjoining.CompareTo(a.adjoining);
                if(priority==0)priority=a.s.opened.CompareTo(b.s.opened);
                if(priority==0)priority=a.s.id.CompareTo(b.s.id);
                return priority!=0?priority:CompareSites(a.site,b.site);
            });
            foreach(var (_,lot,site,_) in queue)
            {
                yield return 0;
                if(reserve!=null)
                {
                    if(reserve.Done)yield break;
                    reserve.Checked++;
                }
                if(!ValidatePrepared(site,lot.site,wet,out string error))
                {work.Report.RejectLot(site,"surveyed lot",error);continue;}
                if(reserve!=null)
                {
                    if(!map.IsProcedural||map.Suitability.HousingAt(lot.site.x,lot.site.z).Buildable)reserve.Include(lot.site);
                    continue;
                }
                if(!ConsiderHousing(choice,site,lot.site,t.homes.Count,work.Report))continue;
                choice.Surveyed=lot;
                choice.Reserved=true;
                yield break;
            }
        }

        bool AdjoinsHome(Paths64 shape)
        {
            Paths64 edge=null;
            foreach(var claim in ClaimsIn(Land.Bounds(shape).Expanded(.05)))
            {
                edge??=Clipper.InflatePaths(shape,5,JoinType.Miter,EndType.Polygon);
                if(Math.Abs(Clipper.Area(Clipper.Intersect(edge,claim.Shape,FillRule.NonZero)))>.2*Land.Units*Land.Units)return true;
            }
            return false;
        }

        static void RefreshSupply(CityDevelopment city,SubdivisionPlan s,int delta)
        {
            var d=city.districts.Find(q=>q.id==s.district);
            d.available+=delta;
            d.pressure=Math.Max(0,d.forecast-d.available-d.committed);
            city.available+=delta;
            city.remaining=Math.Max(0,city.forecast-city.available-city.committed);
        }

        // Executed for the identical town-growth event on host and guests.
        static void RecordLotSale(Town t,TownHome home)
        {
            var p=home.parcel;
            if(p==null||p.subdivisionId==0)return;
            var city=t.Development;
            var s=city.subdivisions.Find(q=>q.id==p.subdivisionId);
            int index=s?.Built==true?Array.FindIndex(s.lots,l=>l.site.parcel.lotId==p.lotId):-1;
            if(index<0||s.lots[index].occupied||!string.IsNullOrEmpty(s.lots[index].unavailable)||
                !SameTitle(s.lots[index].site,home))
                throw new ArgumentException("Unknown or occupied subdivision lot.");
            s.lots=(SurveyedLot[])s.lots.Clone();
            s.lots[index]=s.lots[index].With(home,true);
            s.occupied++;
            if(s.occupied==s.capacity)s.stage=SubdivisionStage.Filled;
            RefreshSupply(city,s,-1);
        }
    }
}
