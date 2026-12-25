using System;
using System.Collections.Generic;
using UnityEngine;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;
using Street=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // A direction in the long range plan influences the bearing of a
        // survey. Only an approved, fully surveyed strip can exclude a lot.
        static float CorridorFit(CityDevelopment city,MapPoint a,MapPoint b,RoadType role)
        {
            float best=0;
            foreach(var c in city.corridors)
            {
                if(c.stage==CorridorStage.Established||c.line.type!=role)continue;
                var line=c.line;
                if(Alongside(a,b,line.Start,line.End,role==RoadType.Arterial?90:45))
                    best=Math.Max(best,c.stage==CorridorStage.Reserved?14:9);
            }
            return best;
        }

        static float ArterialSpacing(float phase)
        {
            // Indicative miles between routes, progressively wider toward
            // undeveloped land. A nearby destination can justify a shorter link.
            return 1609.34f*Mathf.Lerp(.32f,1.7f,Mathf.Pow(Mathf.Clamp01(phase),1.45f));
        }

        // Register only the new segments while publication is in progress.
        // Promote through routes and compare alternatives on the next survey
        // where the work can be spread across multiple simulation frames.
        void TrackOpenRoute(CityDevelopment city,int id)
        {
            if(!map.Roads.Roads.TryGetValue(id,out var path))return;
            city.corridors.RemoveAll(c=>c.stage==CorridorStage.Reserved&&Compete(path,c.line));
            if(Array.Exists(city.approaches,line=>Compete(path,line)))
                city.approaches=Array.FindAll(city.approaches,line=>!Compete(path,line));
            var role=Role(path);
            if(!Major(role)||city.corridors.Exists(c=>c.line.builtId==id))return;
            city.corridors.Add(OpenRoute(city,path,role));
        }

        CityCorridor OpenRoute(CityDevelopment city,Street path,RoadType role)
        {
            var r=path.Road;
            var line=LineBetween(r.Start,r.End,role,"Open route",r.id);
            line.curved=r.curved;line.bendX=r.bendX;line.bendZ=r.bendZ;
            line.width=2*path.LandHalfWidth;
            return new CityCorridor{line=line,stage=CorridorStage.Established,
                district=DistrictAt(city,Middle(r.Start,r.End),true)?.id??0,cost=RouteCost(line),
                purpose=r.type==RoadType.LocalStreet?"Local street serving as collector":
                    r.stagedArterial?"Two lanes open · six-lane setback":"Established route"};
        }

        // Relative construction effort, without a withdrawal from funds.
        double RouteCost(PlannedStreet line)=>Math.Sqrt(DistanceSquared(line.Start,line.End))*
            (line.type==RoadType.Arterial?1.4:1)+Math.Abs(map.GroundHeight(line.End)-map.GroundHeight(line.Start))*4;

        IEnumerable<byte> PlanCorridors(Town t,CityDevelopment city,List<Street> roads)
        {
            var intent=new List<CityCorridor>();
            var promoted=new HashSet<int>(city.promoted);
            var center=t.Center;
            var land=MunicipalShape(t.Limits);
            if(!map.Roads.Roads.TryGetValue(t.roads[0],out var origin))origin=LocalAxis(roads,center);
            var axis=origin?.Nearest(center).Direction??Vector2.right;
            var owned=new HashSet<int>(t.roads);
            // When a local street has acquired a through function, recognize
            // it as a collector without moving a curb or deleting an entrance.
            foreach(var s in roads)
            {
                if(!HasFrontage(s))continue;
                int id=s.Road.id;
                var role=Role(s);
                var mid=s.At(s.Length*.5f).Point;
                if(!t.Limits.Contains(mid)&&!t.Limits.Contains(s.Nearest(center).Point)&&!owned.Contains(id))continue;
                if(role==RoadType.LocalStreet&&owned.Contains(id)&&!s.Road.turnaround&&s.Length>125&&
                    s.Junctions.Count>=3&&t.homes.Count>=46&&Neighbors(t,mid,175)>=9&&
                    !OpenTip(s,0)&&!OpenTip(s,s.Length))
                {
                    int connections=0;bool connectsMajor=false;
                    foreach(var node in s.Junctions)
                        foreach(var other in node.Roads.Keys)
                            if(other!=s&&HasFrontage(other))
                            {connections++;connectsMajor|=Major(Role(other));}
                    if(connections>=3&&connectsMajor&&!intent.Exists(p=>p.stage==CorridorStage.Established&&
                        Alongside(s.Road.Start,s.Road.End,p.line.Start,p.line.End,150)))
                    {promoted.Add(id);role=RoadType.Collector;}
                }
                if(!Major(role))continue;
                intent.Add(OpenRoute(city,s,role));
                if(role==RoadType.Arterial)
                {
                    foreach(float travel in new[]{0,s.Length})
                    {
                        if(!OpenTip(s,travel))continue;
                        var at=s.At(travel);
                        if(!t.Limits.Contains(at.Point))continue;
                        var heading=travel==0?-at.Direction:at.Direction;
                        var far=Move(at.Point,heading,470);
                        if(ValidPoint(far))Suggest(at.Point,far,"Continue main route");
                    }
                }
                yield return 0;
            }
            city.promoted=new int[promoted.Count];promoted.CopyTo(city.promoted);Array.Sort(city.promoted);
            foreach(var line in t.plans)
                if(line.width>0)Add(line,CorridorStage.Reserved,"Protected alignment");
            foreach(var line in city.approaches)
                if(!intent.Exists(c=>c.stage==CorridorStage.Reserved&&Alongside(line.Start,line.End,c.line.Start,c.line.End,28)))
                    Add(line,CorridorStage.Reserved,"Protected district approach");

            // Follow the town's actual approach rather than compass axes.
            // Extensions past the municipal line are unreserved directions.
            foreach(var heading in new[]{axis,LeftOf(axis)})
            {
                var cross=LeftOf(heading);
                var span=SpanAlong(land,center,cross);
                for(int sign=-1;sign<=1;sign+=2)
                {
                    float shift=0;
                    while(shift>=span.min&&shift<=span.max)
                    {
                        var through=Move(center,cross,shift);
                        if(shift!=0||sign<0)
                        foreach(var (a,b) in CutLine(land,through,heading))
                        {
                            if(DistanceSquared(a,b)<220*220)continue;
                            // A future alignment unlocks land. It cannot be
                            // treated as a surveyed straight route over a river.
                            Suggest(a,b,shift==0?"Main approach":"Cross-city route");
                            foreach(var end in new[]{a,b})
                            {
                                var far=Move(end,heading,end.Equals(a)?-300:300);
                                if(ValidPoint(far)&&!t.Limits.Contains(far)&&!CrossesBank(end,far,ReservedWidth(RoadType.Arterial)))
                                    Add(LineBetween(end,far,RoadType.Arterial,"Future direction"),
                                        CorridorStage.Direction,"Beyond city limits");
                            }
                            yield return 0;
                        }
                        float phase=t.Limits.SettlementPhase(through);
                        shift+=sign*ArterialSpacing(phase);
                    }
                }
            }
            // Radial job links and tangential routes between active markets.
            var centers=new List<MapPoint>();
            foreach(var d in city.districts)
            {
                if(d.jobs>=12||d.households>=42)centers.Add(d.focus.Point);
                if(d.jobs>=12&&DistanceSquared(d.focus.Point,center)>240*240)
                    Suggest(center,d.focus.Point,"Connect employment center");
                foreach(var line in d.streets)
                    if(line.type==RoadType.Collector)
                        Add(line,CorridorStage.Planned,"Neighborhood collector",d.id);
            }
            if(t.HouseholdCount>=140)
            {
                centers.Sort((a,b)=>Math.Atan2(a.Z-center.Z,a.X-center.X).CompareTo(Math.Atan2(b.Z-center.Z,b.X-center.X)));
                for(int i=1;i<centers.Count;i++)
                {
                    var a=centers[i-1];var b=centers[i];
                    if(DistanceSquared(a,b)>360*360&&DistanceSquared(Middle(a,b),center)>250*250)
                        Suggest(a,b,"Connect districts around the center");
                }
            }
            city.corridors=intent;

            void Suggest(MapPoint a,MapPoint b,string purpose)
            {
                if(DistanceSquared(a,b)<60*60||!ValidPoint(a)||!ValidPoint(b))return;
                if(CrossesBank(a,b,ReservedWidth(RoadType.Arterial)))return;
                foreach(var candidate in intent)
                {
                    if(candidate.line.type!=RoadType.Arterial||candidate.stage==CorridorStage.Established)continue;
                    if(Alongside(a,b,candidate.line.Start,candidate.line.End,170))return;
                }
                var stage=t.Limits.Contains(Middle(a,b))?CorridorStage.Planned:CorridorStage.Direction;
                Add(LineBetween(a,b,RoadType.Arterial,purpose),stage,purpose);
            }
            void Add(PlannedStreet line,CorridorStage stage,string purpose,int district=0)
            {
                intent.Add(new CityCorridor{line=line,stage=stage,purpose=purpose,cost=RouteCost(line),
                    district=district!=0?district:DistrictAt(city,Middle(line.Start,line.End),true)?.id??0});
            }
        }

        // Independent of a lot sale. Prefer extending the approach in stages.
        // Compare earthwork and length, then demand, continuity and access.
        IEnumerable<byte> AuthorizeArterial(GrowthReview work,CityDevelopment city,Func<MapPoint,bool> wet,
            List<PlannedStreet> approved)
        {
            var t=work.Town;
            if(city.review<city.nextArterial)yield break;
            city.nextArterial=city.review+6;
            if(t.homes.Count<14&&city.marketDemand<24||t.policy.awaitingDevelopment||Unmet(t)==0)
            {city.arterialDecision="Fill the starter area first";yield break;}
            if(city.lastArterial>0&&city.review-city.lastArterial<(city.marketDemand>20?9:26))
            {city.arterialDecision="Allow development along the new main road";yield break;}
            double best=double.PositiveInfinity;
            PlannedStreet selected=null;
            city.arterialDecision="No connected corridor ready";
            var candidates=new List<PlannedStreet>(t.plans);
            candidates.AddRange(city.approaches);
            bool first=!city.corridors.Exists(c=>c.stage==CorridorStage.Established&&c.line.type==RoadType.Arterial);
            foreach(var line in candidates)
            {
                if(line.type!=RoadType.Arterial||line.leg!=0)continue;
                yield return 0;
                var d=DistrictAt(city,Middle(line.Start,line.End),true);
                bool market=d?.jobs>=12&&d.pressure>=4;
                int served=Neighbors(t,line.Start,195);
                if(!market&&!first&&(served<3||t.roads.Count*3>t.homes.Count))
                {Reject("Insufficient development beside the approach");continue;}
                if(!TryStreet(Construction(t,line),t.Limits,wet,out var street,diagnostic:work.Report))
                {city.arterialDecision="Route no longer fits";continue;}
                if(street.Road.startRoadId<=0||street.Road.startRoadId==street.Road.endRoadId||
                    !FitsJunctions(street)||LeavesGap(street)||!map.Roads.HasStreetRoom(street,48))
                {Reject("Route or intersection no longer fits",street);continue;}
                bool extension=map.Roads.Roads.TryGetValue(street.Road.startRoadId,out var from)&&
                    Role(from)==RoadType.Arterial&&Math.Abs(Vector2.Dot(from.Nearest(line.Start).Direction,Axis(line.Start,line.End)))>.94f;
                var mid=Middle(line.Start,line.End);
                bool crowded=false;
                float spacing=ArterialSpacing(t.Limits.SettlementPhase(mid));
                foreach(var c in city.corridors)
                    if(c.stage==CorridorStage.Established&&c.line.type==RoadType.Arterial&&
                        Alongside(line.Start,line.End,c.line.Start,c.line.End,spacing*.62f)){crowded=true;break;}
                if(crowded&&!market&&!extension)
                {Reject("Nearby main road already covers the area",street);continue;}
                // A through link needs no new lots. A dead end must actually
                // serve future homes, a destination, or an existing route.
                if(street.Road.endRoadId==0&&!market)
                {
                    var lots=new List<TownHome>();
                    foreach(var step in PreviewStreetLots(work,street,wet,2,lots))yield return step;
                    if(lots.Count<2)
                    {Reject("No usable frontage beside this route",street);continue;}
                }
                double cost=street.Length+street.GradePercent*12-(street.Road.endRoadId!=0?80:0)-
                    (market?75:0)-(extension?95:0)-served*3-CorridorFit(city,line.Start,line.End,line.type);
                if(cost<best){selected=line;best=cost;}

                void Reject(string reason,Street path=null)
                {
                    city.arterialDecision=reason;
                    work.Report.Reject(line.Request,reason,path);
                }
            }
            if(selected==null)yield break;
            approved.Add(selected);
            city.arterialDecision="Extend protected two-lane approach";
        }
    }
}
