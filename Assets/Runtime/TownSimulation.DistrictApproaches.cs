using System;
using System.Collections.Generic;
using UnityEngine;
using Street=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // Each active market can bring a connected approach to the citywide
        // comparison. A route must pass a full-width survey to reserve ground.
        IEnumerable<byte> DistrictApproaches(GrowthReview work,CityDevelopment city,List<Street> roads,
            Func<MapPoint,bool> wet)
        {
            var t=work.Town;
            if(city.review<city.nextArterial||t.homes.Count<6&&city.marketDemand<12)yield break;
            var keep=new List<PlannedStreet>();
            var covered=new HashSet<int>();
            bool hasMain=city.corridors.Exists(c=>c.stage==CorridorStage.Established&&c.line.type==RoadType.Arterial);
            foreach(var line in t.plans)
                if(line.type==RoadType.Arterial)
                    covered.Add(DistrictAt(city,Middle(line.Start,line.End),true).id);
            foreach(var line in city.approaches)
            {
                yield return 0;
                int district=DistrictAt(city,Middle(line.Start,line.End),true).id;
                if(covered.Contains(district)||!Suitable(line,false,out _))continue;
                keep.Add(line);covered.Add(district);
            }
            var districts=new List<NeighborhoodPlan>(city.districts);
            districts.Sort((a,b)=>{
                int difference=(b.jobs+b.homes+b.pressure).CompareTo(a.jobs+a.homes+a.pressure);
                return difference!=0?difference:a.id.CompareTo(b.id);
            });
            foreach(var d in districts)
            {
                if(covered.Contains(d.id)||d.homes<3&&d.jobs<8&&d.pressure<5)continue;
                var focus=d.focus.Point;
                int attempts=0,examined=0;
                double best=double.PositiveInfinity;
                PlannedStreet winner=null;
                foreach(var (start,heading,continuation) in Directions(d))
                {
                    yield return 0;
                    if(attempts>=12||++examined>26)break;
                    bool urgent=d.jobs-d.households>=8;
                    if(hasMain&&!continuation&&!urgent&&t.HouseholdCount<90)continue;
                    float grade=t.Limits.SettlementPhase(start);
                    float length=Mathf.Lerp(173,310,grade);
                    foreach(float factor in new[]{1f,.69f})
                    {
                        float reach=length*factor;
                        var end=Move(start,heading,reach);
                        foreach(var other in NearbyStreets(Middle(start,end),reach*.5f+56))
                        {
                            if(!HasFrontage(other)||DistanceSquared(other.Nearest(start).Point,start)<18*18)continue;
                            var meeting=TieIn(other,start,heading,90,reach+55,.997f);
                            if(!meeting.HasValue)continue;
                            end=meeting.Value;break;
                        }
                        var mid=Middle(start,end);
                        if(!d.Contains(mid)||!t.Limits.ContainsSegment(start,end))continue;
                        if(city.corridors.Exists(c=>c.line.type==RoadType.Arterial&&
                            c.stage is CorridorStage.Established or CorridorStage.Reserved&&
                            Alongside(start,end,c.line.Start,c.line.End,ArterialSpacing(grade)*.67f)))continue;
                        if(keep.Exists(l=>Alongside(start,end,l.Start,l.End,ArterialSpacing(grade)*.67f)))continue;
                        if(!continuation&&hasMain&&CorridorFit(city,start,end,RoadType.Arterial)==0&&!urgent)continue;
                        var line=LineBetween(start,end,RoadType.Arterial,continuation?
                            "Extend arterial along its bearing":"Connect a district to the main route");
                        attempts++;
                        work.Report.arterialOptions++;
                        if(!Suitable(line,true,out var path))continue;
                        line=PlannedStreet.From(path,line.reason,1);
                        double cost=path.Length*.2+path.GradePercent*8+Math.Sqrt(DistanceSquared(mid,focus))*.05
                            -Neighbors(t,start,200)*4-(continuation?56:0)-(path.Road.endRoadId>0?45:0)
                            -CorridorFit(city,start,end,RoadType.Arterial);
                        if(cost<best){winner=line;best=cost;}
                        break;
                    }
                }
                if(winner==null)continue;
                keep.Add(winner);covered.Add(d.id);
            }
            city.approaches=keep.ToArray();

            bool Suitable(PlannedStreet line,bool initial,out Street path)
            {
                if(!TryStreet(line.Request,t.Limits,wet,out path,diagnostic:work.Report)||
                    path.Road.startRoadId==0||path.Road.startRoadId==path.Road.endRoadId||
                    !FitsJunctions(path)||LeavesGap(path)||!map.Roads.HasStreetRoom(path,48)||
                    !ReservationFree(path.Road.Start,path.Road.End,line.width,initial)||
                    path.GradePercent>path.Profile.RecommendedGrade+1)return false;
                var a=path.Road.Start;var b=path.Road.End;
                if(t.EconomicGrowth&&Appeal(t.Employers,a,path.Road.startRoadId)<1)return false;
                foreach(var proposal in t.plans)
                    if(proposal.width>0&&Alongside(a,b,proposal.Start,proposal.End,42))return false;
                foreach(var project in city.subdivisions)
                    if(project.Committed&&Array.Exists(project.streets,p=>Alongside(a,b,p.Start,p.End,45)))return false;
                return true;
            }

            IEnumerable<(MapPoint,Vector2,bool)> Directions(NeighborhoodPlan area)
            {
                var focus=area.focus.Point;
                double radius=Math.Max(240,Math.Sqrt(area.acres*4046.86)*.8);
                var nearby=roads.FindAll(p=>HasFrontage(p)&&DistanceSquared(p.Nearest(focus).Point,focus)<radius*radius);
                var priorities=nearby.ConvertAll(s=>(street:s,priority:Priority(s)));
                priorities.Sort((a,b)=>a.priority.CompareTo(b.priority));
                int skip=0;
                while(skip<priorities.Count&&priorities[skip].priority.Item1<2)skip++;
                for(int index=0;index<priorities.Count;index++)
                {
                    int slot=index<skip?index:skip+(index-skip+city.review/6)%(priorities.Count-skip);
                    var p=priorities[slot].street;
                    bool main=Role(p)==RoadType.Arterial;
                    bool approach=p.Road.id==t.roads[0];
                    foreach(float travel in new[]{p.Length,0})
                    {
                        if(!OpenTip(p,travel))continue;
                        var tip=p.At(travel);
                        if(!t.Limits.Contains(tip.Point))continue;
                        var bearing=travel==0?-tip.Direction:tip.Direction;
                        if(main||approach||Role(p)==RoadType.Collector)
                            yield return (tip.Point,bearing,main);
                        if(main||p.Length<70)continue;
                        yield return (tip.Point,LeftOf(bearing),false);
                        yield return (tip.Point,-LeftOf(bearing),false);
                    }
                    // A destination or cross-city axis can start a new, straight
                    // leg on a through route whose ends are outside the city.
                    if(p.Length<160||!main&&!approach&&!Major(Role(p)))continue;
                    var center=p.Nearest(focus);
                    foreach(float offset in new[]{0f,-130,130})
                    {
                        float at=center.Distance+offset;
                        if(at<55||at>p.Length-55)continue;
                        var v=p.At(at);
                        if(!t.Limits.Contains(v.Point)||p.Junctions.Exists(n=>DistanceSquared(n.Point,v.Point)<65*65))continue;
                        yield return (v.Point,LeftOf(v.Direction),false);
                        yield return (v.Point,-LeftOf(v.Direction),false);
                    }
                }
                (int,double,int) Priority(Street s)=>(Role(s)==RoadType.Arterial?0:s.Road.id==t.roads[0]?1:
                    Major(Role(s))?2:3,DistanceSquared(s.Nearest(focus).Point,focus),s.Road.id);
            }
        }
    }
}
