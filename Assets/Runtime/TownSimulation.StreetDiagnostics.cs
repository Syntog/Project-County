using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // Diagnostic history is local to this simulation session. Never feed
        // capture data back into planning, the save state or network messages.
        [Serializable] internal sealed class RejectedStreet
        {
            public string reason,role;
            public int count,fromRoad,toRoad;
            public double x0,z0,x1,z1;
        }

        [Serializable] internal sealed class StreetReview
        {
            public int review,alignments,rejectedGeometry,insufficientLots,openTips,nearbyLinks,blockedLinks,shortDetours;
            public int roadId,homeIndex,trimmedLots,demolishedLots,buildings,steps;
            public double simulatedSeconds,reviewMilliseconds;
            public bool checkedFrontage,foundFrontage,widerSearch;
            public string action,reason,annexation;
            public List<RejectedStreet> rejections;
            internal long Started=System.Diagnostics.Stopwatch.GetTimestamp();

            // Keep one location per distinct reason and a count of occurrences.
            // A deep search may visit hundreds of similar property conflicts.
            internal void Reject(RoadRequest request,string why,RoadNetwork.Path path=null)
            {
                rejections??=new List<RejectedStreet>();
                foreach(var sample in rejections)
                    if(sample.reason==why){sample.count++;return;}
                if(rejections.Count>=20)return;
                rejections.Add(new RejectedStreet{reason=why,count=1,role=request.type.ToString(),
                    x0=request.x0,z0=request.z0,x1=request.x1,z1=request.z1,
                    fromRoad=path?.Road.startRoadId??0,toRoad=path?.Road.endRoadId??0});
            }
        }

        public sealed partial class Town
        {
            internal StreetReview LastSurvey,LastExpansion;
            internal int LastStreetReview,LastHomeReview;
            internal void RecordReview(StreetReview report,double now)
            {
                report.review=LastDecision.review;
                report.action=LastDecision.action;
                report.reason=LastDecision.reason;
                report.roadId=LastDecision.roadId;
                report.homeIndex=LastDecision.homeIndex;
                report.trimmedLots=LastDecision.trimmedLots?.Length??0;
                report.demolishedLots=LastDecision.demolishedLots?.Length??0;
                report.buildings=homes.Count;
                report.simulatedSeconds=now;
                report.reviewMilliseconds=(System.Diagnostics.Stopwatch.GetTimestamp()-report.Started)*1000.0/
                    System.Diagnostics.Stopwatch.Frequency;
                if(Recent.Count>=12)Recent.Dequeue();
                Recent.Enqueue(report);
                if(report.alignments>0||report.openTips>0||report.widerSearch)LastSurvey=report;
                if(report.action=="Opened street")LastStreetReview=report.review;
                if(report.action=="Built home")LastHomeReview=report.review;
                if(report.annexation!=null)LastExpansion=report;
            }
        }

        [Serializable] sealed class CityRoadReport
        {
            public int schemaVersion=1;
            public bool currentBlocks;
            public string worldCode;
            public List<CityRoadState> cities=new();
        }

        [Serializable] sealed class CityRoadState
        {
            public int townId,review,households,target,streetBuildings,towers,duplexes,apartments,turnarounds,openEnds;
            public int lastStreetReviewThisSession,lastHomeReviewThisSession,municipalRevision,expansionPressure;
            public double x,z,acres;
            public bool automatic,restricted,pendingApproval,waitingForDevelopment,planDirty;
            public string name;
            public PlannedStreet pendingExtension;
            public StreetReview lastStreetSurvey,lastBoundaryReview,inProgress;
            public List<StreetState> streets=new();
        }

        [Serializable] sealed class StreetState
        {
            public int id,buildings,junctions;
            public string role;
            public float lengthMetres,gradePercent;
            public double x0,z0,x1,z1,bendX,bendZ;
            public bool stagedArterial,turnaround,curved;
            public OpenEnd startGap,endGap;
        }

        [Serializable] sealed class OpenEnd
        {
            public int nearestRoad;
            public double gapMetres,x,z;
            public float phase;
            public bool nearbyTurnaround;
        }

        internal string RoadReportJson()
        {
            var report=new CityRoadReport{worldCode=map.World?.Recipe.Code,currentBlocks=CurrentBlocks};
            foreach(var town in schedule)
            {
                var city=new CityRoadState{townId=town.Id,name=town.Name,x=town.Center.X,z=town.Center.Z,
                    review=town.LastDecision.review,streetBuildings=town.Homes.Count,households=town.HouseholdCount,
                    automatic=town.Automatic,target=town.HouseholdTarget,acres=town.Limits.SquareMiles*640,
                    municipalRevision=town.MunicipalRevision,expansionPressure=town.policy.pressure,restricted=town.Restricted,
                    pendingApproval=town.Proposal!=null,waitingForDevelopment=town.policy.awaitingDevelopment,
                    planDirty=town.PlanDirty,pendingExtension=town.FringeStreet,lastStreetSurvey=town.LastSurvey,
                    lastBoundaryReview=town.LastExpansion,lastStreetReviewThisSession=town.LastStreetReview,
                    lastHomeReviewThisSession=town.LastHomeReview,inProgress=town.Review?.Report};
                report.cities.Add(city);
                var counts=new Dictionary<int,int>();
                foreach(var home in town.Homes)
                {
                    if(home.type==HousingType.Skyscraper)city.towers++;
                    if(home.type==HousingType.Apartment)city.apartments++;
                    if(home.type==HousingType.Duplex)city.duplexes++;
                    int id=home.parcel?.roadId??0;
                    counts[id]=counts.GetValueOrDefault(id)+1;
                }
                foreach(int id in town.Roads)
                {
                    if(!map.Roads.Roads.TryGetValue(id,out var path))continue;
                    var r=path.Road;
                    if(r.turnaround)city.turnarounds++;
                    city.streets.Add(new StreetState{id=id,role=Role(path).ToString(),junctions=path.Junctions.Count,
                        x0=r.Start.X,z0=r.Start.Z,x1=r.End.X,z1=r.End.Z,curved=r.curved,bendX=r.bendX,bendZ=r.bendZ,
                        lengthMetres=path.Length,gradePercent=path.GradePercent,buildings=counts.GetValueOrDefault(id),
                        stagedArterial=r.stagedArterial,turnaround=r.turnaround,startGap=Gap(0),endGap=Gap(path.Length)});

                    OpenEnd Gap(float travel)
                    {
                        if(!OpenTip(path,travel))return null;
                        var tip=path.At(travel);
                        if(!town.Limits.Contains(tip.Point))return null;
                        city.openEnds++;
                        var gap=new OpenEnd{phase=town.Limits.SettlementPhase(tip.Point),gapMetres=-1};
                        foreach(var other in map.Roads.PathsNear(tip.Point,200))
                        {
                            if(path==other||!HasFrontage(other))continue;
                            var hit=other.Nearest(tip.Point);
                            double distance=Math.Sqrt(DistanceSquared(tip.Point,hit.Point));
                            if(distance>200||gap.gapMetres>=0&&distance>=gap.gapMetres)continue;
                            gap.gapMetres=distance;gap.x=hit.Point.X;gap.z=hit.Point.Z;
                            gap.nearestRoad=other.Road.id;
                            gap.nearbyTurnaround=other.Road.turnaround&&other.Length-hit.Distance<44;
                        }
                        return gap;
                    }
                }
            }
            return JsonUtility.ToJson(report,true);
        }
    }
}
