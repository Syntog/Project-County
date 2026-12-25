using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // Straight reservations use the full curb and sidewalk width. A zero-width line
    // is a suggestion only. Follow-on legs share a project and are rechecked together.
    [Serializable]
    public sealed class PlannedStreet
    {
        public double x0,z0,x1,z1,bendX,bendZ;
        public bool curved,next,turnaround;
        public int project,leg,builtId;
        public RoadType type;
        public float width;
        public string reason;
        public MapPoint Start=>new(x0,z0);
        public MapPoint End=>new(x1,z1);
        public MapPoint Control=>new(bendX,bendZ);
        internal RoadRequest Request
        {
            get
            {
                var request=Surveyed(Start,End,curved?Control:(MapPoint?)null,type);
                request.turnaround=turnaround;
                return request;
            }
        }
        internal static RoadRequest Surveyed(MapPoint a,MapPoint b,MapPoint? via,RoadType type)
        {
            var request=RoadRequest.Between(a,b,via,type:type);
            request.surveyed=true;
            return request;
        }

        internal static PlannedStreet From(RoadNetwork.Path path,string why,int project,int leg=0)
        {
            var r=path.Road;
            return new PlannedStreet{x0=r.Start.X,z0=r.Start.Z,x1=r.End.X,z1=r.End.Z,
                curved=r.curved,turnaround=r.turnaround,bendX=r.bendX,bendZ=r.bendZ,type=r.type,reason=why,project=project,leg=leg,
                width=r.type is RoadType.Collector or RoadType.Arterial?TownSimulation.ReservedWidth(r.type):0};
        }
    }

    public sealed partial class TownSimulation
    {
        const int MaxPlanLines=24;
        static bool ValidPlan(PlannedStreet[] plan,double extent)
        {
            if(plan==null)return true;
            if(plan.Length>MaxPlanLines)return false;
            int selected=0;
            foreach(var line in plan)
            {
                if(line==null||line.type is not (RoadType.LocalStreet or RoadType.Collector or RoadType.Arterial)||
                    !ValidPoint(line.Start,extent)||!ValidPoint(line.End,extent)||line.reason?.Length>128||
                    line.leg is <0 or >2||line.project is <1 or >MaxPlanLines||line.builtId!=0||
                    DistanceSquared(line.Start,line.End) is <100 or >1000000||
                    line.curved&&(!ValidPoint(line.Control,extent)||DistanceSquared(line.Start,line.Control)>1000000)||
                    !float.IsFinite(line.width)||Math.Abs(line.width-(Major(line.type)?ReservedWidth(line.type):0))>.001f||
                    Major(line.type)&&(line.curved||line.turnaround||line.leg!=0)||
                    line.turnaround&&(line.leg!=0||DistanceSquared(line.Start,line.End)<42*42)||
                    line.next&&++selected>1)return false;
            }
            return true;
        }

        static int Unmet(Town t)=>t.EconomicGrowth?Math.Max(0,t.HouseholdTarget-t.HouseholdCount):int.MaxValue;

        // Job-driven settlements have a waiting list. In free-growing cities
        // measure demand absorbed by duplexes and apartments on city streets.
        static bool StrongDemand(Town t)=>t.EconomicGrowth?Unmet(t)>=18:
            t.StreetHouseholds-t.homes.Count>=Math.Max(6,t.homes.Count/4);

        static int ReserveTarget(Town t,bool strong)
        {
            if(t.policy.awaitingDevelopment||t.LastDecision.action=="Opened street"||
                t.homes.Count<14||t.homes.Count<t.roads.Count*3||Unmet(t)<4)return 0;
            // Review numbers advance even through redevelopment and survive
            // reloads. Let the first few streets fill in before looking ahead.
            if(t.LastDecision.review%(strong?3:6)!=2)return 0;
            return strong?3:2;
        }

        // Prefer infill, but do not wait for a strip of development to stretch far
        // out of town before opening a second row. A bounded lead prevents sprawl.
        bool NeedsStreetReview(Town t,LotSite vacant)
        {
            if(t.policy.awaitingDevelopment)return false;
            int count=t.homes.Count;
            if(count<6||t.LastDecision.action=="Opened street"||Unmet(t)<4)return false;
            bool surge=t.EconomicGrowth&&Unmet(t)>=18;
            int interval=surge?5:7;
            if(count<t.roads.Count*(surge?3:4)||count%interval!=0)return false;
            // Fill the core of a compact street network. On a long through
            // route, open the second row earlier to avoid ribbon development.
            float infill=map.Roads.Roads.TryGetValue(t.roads[0],out var first)&&first.Length>400?52:90;
            return surge||t.roads.Count==1||DistanceSquared(vacant.Edge,t.Center)>infill*infill;
        }

        // Estimate two rows of lots from the same phase used by the parcel fitter.
        // A plaza is employment land, not a simulated shop. On a busy approach
        // leave room for deeper frontage under the commercial reference templates.
        readonly struct DistrictSize
        {
            internal readonly float Depth,Length,Phase;
            internal readonly bool Industry,Shops,Sweep;
            internal DistrictSize(Town t,MapPoint point,RoadType via,NeighborhoodPlan district=null)
            {
                Phase=t.Limits.SettlementPhase(point);
                var range=AcreRange(Phase);
                uint seed=SiteSeed(new MapPoint(Math.Floor(point.X/260),Math.Floor(point.Z/260)));
                float variation=FarmPlotGeometry.Roll(seed);
                float area=Mathf.Lerp(range.x,range.y,.15f+.3f*variation)*4046.86f;
                bool surveyed=district?.lotAcres>0&&t.homes.Count>=6;
                float depth=surveyed?Mathf.Sqrt(district.lotAcres*4046.8564f*BlockRatio(district,point,t.LayoutSeed)):
                    Mathf.Clamp(Mathf.Sqrt(area*1.46f),32,124);
                Industry=false;
                foreach(var employer in t.Employers)
                    if(employer.Kind.HasValue&&DistanceSquared(point,employer.Point)<
                        (employer.Kind==IndustryKind.Plaza?22500:10000)){Industry=true;break;}
                Shops=!Industry&&Phase<.45f&&via is RoadType.Arterial or RoadType.Collector;
                if(Industry)depth=Mathf.Max(depth,76);
                else if(Shops)depth=Mathf.Max(depth,44);
                Depth=2*depth+12;
                float phaseLength=Mathf.Lerp(94,355,Phase);
                float nominal=surveyed?Mathf.Lerp(Depth,phaseLength,.57f):Depth;
                Length=Mathf.Clamp(nominal*(.84f+FarmPlotGeometry.Roll(seed^32591u)*.73f),74,surveyed?485:296);
                Sweep=!Industry&&Phase>.21f&&variation<Mathf.Lerp(.1f,.62f,Phase);
            }
        }

        sealed class Option
        {
            internal RoadNetwork.Path Path,Base;
            internal double Score;
            internal bool Side,Committed;
            internal string Reason;
            internal int Priority;
        }

        static Vector2 Axis(MapPoint a,MapPoint b)=>new Vector2((float)(b.X-a.X),(float)(b.Z-a.Z)).normalized;
        static bool Major(RoadType type)=>type is RoadType.Arterial or RoadType.Collector;
        static RoadType Role(RoadNetwork.Path p)=>p.Road.stagedArterial?RoadType.Arterial:
            p.CollectorRoute?RoadType.Collector:p.Road.type;

        // With a side street, the back and the return to the same frontage close
        // a block. At low demand these are simply future options, not land claims.
        IEnumerable<PlannedStreet> BlockSides(Town t,Option choice,int project,Func<MapPoint,bool> wet,NeighborhoodPlan district=null)
        {
            var branch=choice.Path;
            if(!choice.Side||branch.Road.turnaround||branch.Road.endRoadId!=0||branch.CurveAngle>30||choice.Base==null)yield break;
            var basis=choice.Base;
            var at=basis.Nearest(branch.Road.Start);
            var size=new DistrictSize(t,at.Point,basis.Road.type,district);
            int preferred=at.Distance>basis.Length*.5f?-1:1;
            // Try both sides before shortening the block. Align a nearby
            // crossing with an existing junction instead of leaving a sliver.
            for(int i=0;i<4;i++)
            {
                int sign=i%2==0?preferred:-preferred;
                float available=sign<0?at.Distance:basis.Length-at.Distance;
                float distance=Math.Min(available,size.Length*(i<2?1:.72f));
                if(distance<Math.Max(54,size.Length*.50f))continue;
                if(available-distance<32)distance=available;
                foreach(var node in basis.Junctions)
                    if(node.Roads.TryGetValue(basis,out float position)&&
                        Math.Abs(position-at.Distance-sign*distance)<26&&Math.Abs(position-at.Distance)>55)
                        distance=Math.Abs(position-at.Distance);
                var foot=basis.At(at.Distance+sign*distance);
                if(Vector2.Dot(foot.Direction,at.Direction)<.94f)continue;
                var far=new MapPoint(foot.Point.X+branch.Road.End.X-at.Point.X,foot.Point.Z+branch.Road.End.Z-at.Point.Z);
                var back=PlannedStreet.Surveyed(branch.Road.End,far,null,RoadType.LocalStreet);
                var close=PlannedStreet.Surveyed(far,foot.Point,null,RoadType.LocalStreet);
                if(!TryStreet(back,t.Limits,wet,out var b)||!TryStreet(close,t.Limits,wet,out var c)||
                    !map.Roads.HasStreetRoom(b,38)||!map.Roads.HasStreetRoom(c,38)||
                    DistanceSquared(b.Road.End,c.Road.Start)>1||c.Road.endRoadId==0)continue;
                yield return PlannedStreet.From(b,"Provide a parallel street behind this frontage",project,1);
                yield return PlannedStreet.From(c,"Return to the existing street to complete the block",project,2);
                yield break;
            }
        }

        IEnumerable<byte> SurveyStreets(GrowthReview work,List<RoadNetwork.Path> streets,Func<MapPoint,bool> wet,bool wider=false,
            NeighborhoodPlan district=null,List<PlannedStreet> localPlan=null)
        {
            // Establish closed blocks before reserving land. The outcome must
            // not depend on whether the planning overlay has traced them yet.
            if(map.ManualRoadsOnly)while(!StepNetwork())yield return 0;
            var t=work.Town;
            var focus=district?.focus.Point??t.Center;
            var options=new List<Option>();
            var eligible=new List<RoadNetwork.Path>();
            foreach(var p in streets)
                if(HasFrontage(p)&&DistanceSquared(p.Nearest(focus).Point,focus)<=
                    (district==null?t.SearchRadius*t.SearchRadius:Math.Pow(Math.Sqrt(district.acres*4046.86)+230,2)))
                    eligible.Add(p);
            if(district!=null)eligible.Sort((a,b)=>{
                int rank=DistanceSquared(a.Nearest(focus).Point,focus).CompareTo(DistanceSquared(b.Nearest(focus).Point,focus));
                return rank!=0?rank:a.Road.id.CompareTo(b.Road.id);
            });
            var ids=new HashSet<int>();
            foreach(var p in eligible)ids.Add(p.Road.id);
            int backbone=t.roads[0];
            bool hasArterial=eligible.Exists(p=>Role(p)==RoadType.Arterial);
            bool hasCollector=eligible.Exists(p=>Role(p)==RoadType.Collector);
            // Retain commitments across economic changes. A new connection, an
            // altered bank or a removed parent may invalidate their actual geometry.
            foreach(var line in t.plans)
            {
                if(district!=null)break;
                if(line.width<=0)continue;
                if(TryStreet(line.Request,t.Limits,wet,out var p)&&FitsJunctions(p)&&ids.Contains(p.Road.startRoadId)&&
                    DistanceSquared(line.Start,p.Road.Start)<1&&DistanceSquared(line.End,p.Road.End)<1&&
                    ReservationFree(p.Road.Start,p.Road.End,line.width))
                {
                    var basis=map.Roads.Roads[p.Road.startRoadId];
                    bool side=Math.Abs(Vector2.Dot(Axis(line.Start,line.End),basis.Nearest(line.Start).Direction))<.35f;
                    Score(p,basis,side,true,line.reason);
                }
                yield return 0;
            }

            // Consider the original approach, the newest street (including one
            // drawn by the player) and a rotating selection of other street ends.
            int attempts=0;
            int limit=district!=null?36:wider?112:44;
            int cursor=!wider&&eligible.Count<8?t.LastDecision.review*3:
                (int)((uint)(t.LastDecision.review*2654435761u)*(double)eligible.Count/4294967296.0);
            // After repeated misses, move across the whole area rather than
            // advancing one crowded downtown street at a time.
            int localCursor=district?.turn??0;
            if(district?.stalls>=3)
                localCursor=(int)((uint)(district.turn*2654435761u)*(double)eligible.Count/4294967296.0);
            if(district==null&&!wider&&map.Roads.Roads.TryGetValue(backbone,out var main)&&ids.Contains(backbone))
                foreach(var step in Inspect(main))yield return step;
            for(int i=0;i<eligible.Count&&attempts<limit;i++)
            {
                var path=eligible[district!=null?(localCursor+i)%eligible.Count:wider?(cursor+eligible.Count/2+i)%eligible.Count:
                    i==0?eligible.Count-1:(cursor+i-1)%Math.Max(1,eligible.Count-1)];
                if(district==null&&!wider&&path.Road.id==backbone)continue;
                yield return 0;
                foreach(var step in Inspect(path))yield return step;
            }

            options.Sort((a,b)=>{
                int order=b.Committed.CompareTo(a.Committed);
                return order!=0?order:Compare(a,b);
            });
            var chosen=new List<Option>();
            int arterials=0,collectors=0,local=0;
            foreach(var o in options)
            {
                var road=o.Path.Road;
                if(road.type==RoadType.Arterial?arterials>=2:road.type==RoadType.Collector?collectors>=3:local>=3)continue;
                if(chosen.Exists(other=>Compete(other.Path,o.Path)))continue;
                chosen.Add(o);
                if(road.type==RoadType.Arterial)arterials++;
                else if(road.type==RoadType.Collector)collectors++;
                else local++;
            }
            chosen.Sort(Compare);
            var result=new List<PlannedStreet>();
            int project=0;
            foreach(var o in chosen)
            {
                var lead=PlannedStreet.From(o.Path,o.Reason,++project);
                lead.next=project==1;
                result.Add(lead);
                if(project<=3)
                {
                    var sides=new List<PlannedStreet>(BlockSides(t,o,project,wet));
                    if(!sides.Exists(side=>chosen.Exists(other=>other!=o&&Major(other.Path.Road.type)&&
                        Alongside(side.Start,side.End,other.Path.Road.Start,other.Path.Road.End,36))))
                        result.AddRange(sides);
                    yield return 0;
                }
            }
            if(localPlan!=null){localPlan.AddRange(result);yield break;}
            t.PlanDirty=false;
            SetPlan(work,result.ToArray());

            int Compare(Option a,Option b)
            {
                int rank=a.Score.CompareTo(b.Score);
                return rank!=0?rank:a.Priority.CompareTo(b.Priority);
            }

            IEnumerable<byte> Inspect(RoadNetwork.Path path)
            {
                var center=path.Nearest(focus);
                var baseSize=new DistrictSize(t,center.Point,path.Road.type,district);
                bool trunk=path.Road.id==backbone;
                // A long through street can have both ends beyond the city.
                float gap=Mathf.Clamp(baseSize.Length*.62f,46,140);
                var positions=new List<float>{path.Length,0};
                if(path.Length>110)
                {
                    if(wider||district?.stalls>=3&&district.stalls%2!=0)
                    {
                        // Sample long streets away from the center and the two
                        // endpoints, including the portions opened by annexation.
                        float offset=(t.LastDecision.review%5+1)*.15f*gap;
                        for(int k=1;k<=4;k++)
                        {
                            positions.Add(center.Distance+gap*k+offset);
                            positions.Add(center.Distance-gap*k-offset);
                        }
                    }
                    positions.Add(center.Distance+gap);
                    positions.Add(center.Distance-gap);
                    positions.Add(center.Distance);
                }
                foreach(float travel in positions)
                {
                    if(attempts>=limit)yield break;
                    if(travel<0||travel>path.Length||path.Road.turnaround&&travel>path.Length-2*RoadNetwork.TurnaroundRadius)continue;
                    var at=path.At(travel);
                    if(!t.Limits.Contains(at.Point)||!Dry(at.Point,wet))continue;
                    bool end=travel==0||travel==path.Length;
                    if(!end&&(travel<34||travel>path.Length-34||
                        path.Junctions.Exists(j=>DistanceSquared(at.Point,j.Point)<42*42)))continue;
                    var size=new DistrictSize(t,at.Point,path.Road.type,district);
                    if(end)
                    {
                        var direction=travel==0?-at.Direction:at.Direction;
                        var type=Major(path.Road.type)?Role(path):
                            trunk&&!hasArterial?RoadType.Arterial:RoadType.LocalStreet;
                        foreach(var step in Trace(at.Point,direction,type,size.Length,false,size))yield return step;
                    }
                    int hand=((SiteSeed(at.Point)^t.LayoutSeed)&1)==0?1:-1;
                    for(int i=0;i<2;i++)
                    {
                        var direction=new Vector2(-at.Direction.y,at.Direction.x)*(i==0?hand:-hand);
                        var type=RoadType.LocalStreet;
                        // If lots already crowd the approach, use the open end
                        // of a side street to carry a parallel through route.
                        bool alternate=!trunk&&travel==path.Length&&path.Road.endRoadId==0&&
                            t.roads.Contains(path.Road.id)&&path.Length>=55;
                        if(!hasArterial&&!Major(path.Road.type)&&
                            (alternate||trunk&&(path.Length>220?!end&&travel>=center.Distance:travel==path.Length)))
                            type=RoadType.Arterial;
                        else if((trunk||Role(path)==RoadType.Arterial||size.Industry||alternate&&!hasCollector)&&
                            (!hasCollector||!ParallelNearby(at.Point,direction,RoadType.Collector,Mathf.Lerp(195,415,size.Phase))))
                            type=RoadType.Collector;
                        if(type==RoadType.LocalStreet&&Role(path)==RoadType.Arterial&&size.Phase>.34f)continue;
                        foreach(var step in Trace(at.Point,direction,type,size.Depth,true,size))yield return step;
                    }
                }

                IEnumerable<byte> Trace(MapPoint start,Vector2 heading,RoadType type,float distance,bool side,DistrictSize size)
                {
                    if(attempts>=limit)yield break;
                    if(type==RoadType.Arterial)distance=Mathf.Max(170,distance*1.65f);
                    else if(type==RoadType.Collector)distance*=1.16f;
                    // Fit the district to small municipal limits, with full-length
                    // corridors on open ground. Only local proposals can sweep.
                    for(int trial=0;trial<3&&attempts<limit;trial++)
                    {
                        float reach=distance*(trial==0?1:trial==1?.72f:.47f);
                        if(reach<41)break;
                        var kind=trial==2&&type!=RoadType.LocalStreet?RoadType.LocalStreet:type;
                        float sweep=kind==RoadType.LocalStreet&&size.Sweep&&trial==0?
                            ((SiteSeed(start)&2)==0?13:-13):0;
                        MapPoint end=Move(start,Rotate(heading,sweep),reach);
                        if(!t.Limits.ContainsSegment(start,end))continue;
                        if(district!=null&&!district.Contains(Middle(start,end)))continue;
                        // Prefer tying to a nearby street over leaving a short gap.
                        bool tied=false;
                        if(sweep==0)
                        {
                            float best=reach+Mathf.Min(68,reach*.5f);
                            foreach(var neighbor in NearbyStreets(end,Math.Min(80,reach)))
                            {
                                if(neighbor==path||!ids.Contains(neighbor.Road.id))continue;
                                var join=TieIn(neighbor,start,heading,Math.Max(34,reach*.58f),best,Major(kind)?.995f:.973f);
                                if(!join.HasValue||!t.Limits.ContainsSegment(start,join.Value))continue;
                                end=join.Value;tied=true;
                                best=(float)Math.Sqrt(DistanceSquared(start,end));
                            }
                        }
                        MapPoint? via=sweep==0?null:Move(start,heading,reach*.52f);
                        attempts++;
                        var request=PlannedStreet.Surveyed(start,end,via,kind);
                        request.turnaround=!tied&&kind==RoadType.LocalStreet&&side&&!size.Industry&&trial==0&&
                            size.Phase>.24f&&reach>=72&&FarmPlotGeometry.Roll(SiteSeed(end)^t.LayoutSeed)<.14f;
                        bool valid=TryStreet(request,t.Limits,wet,out var p,diagnostic:work.Report);
                        work.Report.alignments++;
                        yield return 0;
                        if(!valid){work.Report.rejectedGeometry++;continue;}
                        string rejected=!ids.Contains(p.Road.startRoadId)||p.Road.endRoadId==p.Road.startRoadId?"Invalid road attachment":
                            !FitsJunctions(p)?"Junction spacing or angle":LeavesGap(p)?"Would leave a short gap":
                            p.GradePercent>p.Profile.RecommendedGrade+1?"Above design grade":
                            !map.Roads.HasStreetRoom(p,Mathf.Lerp(36,64,size.Phase))?"Parallel streets too close":
                            Major(kind)&&!ReservationFree(p.Road.Start,p.Road.End,ReservedWidth(kind),newRoute:true)?
                            "Reserved width conflicts with a block or property":null;
                        if(rejected!=null)
                        {work.Report.rejectedGeometry++;work.Report.Reject(request,rejected,p);continue;}
                        string reason=kind==RoadType.Arterial?"Continue a main approach and reserve its full width":
                            kind==RoadType.Collector?"Connect neighborhood streets to the main route":
                            p.Road.turnaround?"Serve outer lots with a cul-de-sac and turning circle":
                            p.Road.endRoadId!=0?"Link existing streets to shorten local trips":
                            sweep!=0?"Fit a curved street to the outer neighborhood":
                            size.Industry?"Leave deep lots beside employment land":
                            size.Shops?"Provide access behind commercial frontage":
                            side?"Open a second row of residential lots":"Extend the existing neighborhood alignment";
                        Score(p,path,side,false,reason);
                        yield break;
                    }
                }
            }

            bool ParallelNearby(MapPoint at,Vector2 heading,RoadType type,float radius)
            {
                foreach(var path in eligible)
                {
                    if(Role(path)!=type)continue;
                    var station=path.Nearest(at);
                    if(DistanceSquared(station.Point,at)<radius*radius&&Math.Abs(Vector2.Dot(heading,station.Direction))>.86f)
                        return true;
                }
                return false;
            }

            void Score(RoadNetwork.Path path,RoadNetwork.Path basis,bool side,bool committed,string reason)
            {
                var start=path.Road.Start;
                double grade=path.GradePercent*3;
                double cut=0;
                foreach(var station in path.Stations)cut+=Math.Abs(station.Height-map.GroundHeight(station.Point));
                var mid=path.At(path.Length*.5f).Point;
                double score=path.Length*.14+grade+cut/path.Stations.Length*5+
                    Math.Sqrt(DistanceSquared(mid,focus))*.10-Appeal(t.Employers,mid,basis.Road.id)*.32;
                if(district!=null)
                {
                    if(path.Road.type==RoadType.Arterial)return;
                    foreach(var line in district.streets)
                        if(Alongside(line.Start,line.End,path.Road.Start,path.Road.End,24))
                        {score-=line.type==path.Road.type?19:10;break;}
                }
                if(Major(path.Road.type))score-=CorridorFit(t.Development,path.Road.Start,path.Road.End,path.Road.type);
                if(path.Road.endRoadId!=0)score-=21;
                if(t.roads.Count>=6)
                {
                    int served=Neighbors(t,start,145);
                    score-=Math.Min(10,served)*2.2;
                    if(served<2&&path.Road.endRoadId==0)score+=28;
                    if(!side&&Major(Role(basis))&&Role(path)==Role(basis))score-=18;
                }
                if(committed)score-=5;
                if(path.Road.type==RoadType.Arterial)
                    score+=(hasArterial?6:t.homes.Count>=18||t.HouseholdTarget>=60?-54:29);
                if(path.Road.type==RoadType.Collector&&!hasCollector)score-=12;
                if(side&&basis.Length>=72)score-=7;
                options.Add(new Option{Path=path,Base=basis,Side=side,Reason=reason,
                    Score=score,Priority=options.Count,Committed=committed});
            }
        }

        static bool Compete(RoadNetwork.Path a,RoadNetwork.Path b)
        {
            var x=a.Road;var y=b.Road;
            if(DistanceSquared(x.Start,y.Start)<4&&Vector2.Dot(Axis(x.Start,x.End),Axis(y.Start,y.End))>.7f)return true;
            if(DistanceSquared(x.End,y.End)<16*16)return true;
            float separation=Major(x.type)&&Major(y.type)?
                x.type==RoadType.Arterial&&y.type==RoadType.Arterial?400:155:36;
            return Alongside(x.Start,x.End,y.Start,y.End,separation);
        }

        // Only compare overlapping stretches. Collinear continuations and
        // streets crossing a reservation at a junction remain possible.
        static bool Alongside(MapPoint a,MapPoint b,MapPoint c,MapPoint d,float spacing)
        {
            var dir=Axis(a,b);
            if(Mathf.Abs(Vector2.Dot(dir,Axis(c,d)))<.85f)return false;
            double alongC=(c.X-a.X)*dir.x+(c.Z-a.Z)*dir.y;
            double alongD=(d.X-a.X)*dir.x+(d.Z-a.Z)*dir.y;
            double start=Math.Max(0,Math.Min(alongC,alongD));
            double end=Math.Min(Math.Sqrt(DistanceSquared(a,b)),Math.Max(alongC,alongD));
            if(end-start<6)return false;
            double t=((start+end)*.5-alongC)/(alongD-alongC);
            return Math.Abs((c.X-a.X+(d.X-c.X)*t)*dir.y-(c.Z-a.Z+(d.Z-c.Z)*t)*dir.x)<spacing;
        }

        static bool DisplacesCorridor(Town town,PlannedStreet proposal,bool independent=false)
        {
            foreach(var line in town.plans)
                if(line.width>0&&(independent||line.project!=proposal.project)&&
                    Alongside(line.Start,line.End,proposal.Start,proposal.End,36))return true;
            return false;
        }

        internal event Action<Town> StreetPlanChanged;

        internal void ReceiveStreetPlan(int id,PlannedStreet[] lines)
        {
            if(!towns.TryGetValue(id,out var town)||lines==null||!ValidPlan(lines,map.ExtentMetres))
                throw new ArgumentException("Invalid street plan update.");
            town.plans=lines;
            RefreshReservations(town);
        }

        void SetPlan(GrowthReview work,PlannedStreet[] lines)
        {
            var town=work.Town;
            if(town.plans.Length==0&&lines.Length==0)return;
            town.plans=lines;
            RefreshReservations(town);
            StreetPlanChanged?.Invoke(town);
        }

        // The order of publication is the same as manual construction: all road
        // records (including junctions), then one growth event linking their IDs.
        IEnumerable<byte> OpenStreet(GrowthReview work,List<RoadNetwork.Path> streets,LotSite? vacant,
            Func<MapPoint,bool> wet,bool linksOnly=false)
        {
            var town=work.Town;
            int min=TownGrowthRules.Current.tuning.version_one.minimum_street_sites;
            int opened=0;
            foreach(var step in ConnectStreets(work,streets,wet,!vacant.HasValue))yield return step;
            if(work.Grew)yield break;
            foreach(var line in town.plans)
            {
                if(line.leg!=0)continue;
                foreach(byte step in Attempt(line))yield return step;
                if(opened!=0)yield break;
            }
            if(vacant.HasValue)yield break;
            if(streets.Count>1)
            {
                work.Report.widerSearch=true;
                foreach(byte step in SurveyStreets(work,streets,wet,true))yield return step;
                foreach(var line in town.plans)
                {
                    if(line.leg!=0)continue;
                    foreach(byte step in Attempt(line))yield return step;
                    if(opened!=0)yield break;
                }
            }

            foreach(byte step in ExtendApproach(work,streets,wet))yield return step;
            if(work.Grew)yield break;

            // Steep ground and awkward property corners may leave no full-sized
            // block. Try shorter, contour-following branches before redeveloping.
            int budget=20;
            for(int i=0;i<streets.Count&&budget>0;i++)
            {
                var path=streets[(i+town.LastDecision.review)%streets.Count];
                foreach(var at in new[]{path.Stations[^1],path.Stations[0],path.Nearest(town.Center)})
                {
                    if(!town.Limits.Contains(at.Point)||!Dry(at.Point,wet)||
                        path.Road.turnaround&&at.Distance>path.Length-2*RoadNetwork.TurnaroundRadius)continue;
                    bool interior=at.Distance>1&&at.Distance<path.Length-1;
                    if(interior&&Role(path)==RoadType.Arterial&&town.Limits.SettlementPhase(at.Point)>.34f)continue;
                    var axis=interior?new Vector2(-at.Direction.y,at.Direction.x):
                        at.Distance<1?-at.Direction:at.Direction;
                    foreach(float turn in interior?new[]{0f,180f}:new[]{0f,26f,-26f,90f,-90f})
                    {
                        if(--budget<0)yield break;
                        var end=Move(at.Point,Rotate(axis,turn),turn==0?60:48);
                        if(!town.Limits.Contains(end))continue;
                        MapPoint? bend=Math.Abs(turn)==26?Move(at.Point,axis,28):null;
                        var request=PlannedStreet.Surveyed(at.Point,end,bend,RoadType.LocalStreet);
                        yield return 0;
                        if(!TryStreet(request,town.Limits,wet,out var road)||!map.Roads.HasStreetRoom(road,36))continue;
                        var line=PlannedStreet.From(road,"Fit a short residential branch to available land",0);
                        foreach(byte step in Attempt(line))yield return step;
                        if(opened!=0)yield break;
                    }
                }
            }

            IEnumerable<byte> Attempt(PlannedStreet line)
            {
                if(DisplacesCorridor(town,line)||!TryStreet(line.Request,town.Limits,wet,out var p,diagnostic:work.Report)||
                    p.Road.startRoadId==0||p.Road.startRoadId==p.Road.endRoadId||
                    !FitsJunctions(p)||LeavesGap(p)||!map.Roads.HasStreetRoom(p,35))
                {work.Report.rejectedGeometry++;yield break;}
                if(linksOnly&&p.Road.endRoadId==0)yield break;
                if(town.EconomicGrowth&&Appeal(town.Employers,p.Road.Start,p.Road.startRoadId)<1)yield break;
                var sites=new List<TownHome>(min+1);
                foreach(byte step in PreviewStreetLots(work,p,wet,min+1,sites))yield return step;
                bool link=p.Road.endRoadId!=0;
                if(sites.Count<min&&(!link||sites.Count==0)||p.Road.turnaround&&sites.Count<3)
                {work.Report.insufficientLots++;work.Report.Reject(line.Request,"Too few usable street lots",p);yield break;}
                if(town.EconomicGrowth&&!sites.Exists(h=>Appeal(town.Employers,h.Point,p.Road.startRoadId)>=1))yield break;
                if(!TryStreet(line.Request,town.Limits,wet,out p)||
                    sites.FindAll(h=>DryParcel(FarmPlotGeometry.Paths(h.parcel.boundary),map.GroundHeight(h.Point),wet))
                        .Count<(link?1:min))yield break;
                // Complete a block in one review only when enough households are
                // waiting, or a growing town is already using its street network.
                var sides=new List<PlannedStreet>();
                if(line.project>0&&(town.EconomicGrowth?Unmet(town)>=12:town.homes.Count>=14)&&
                    town.homes.Count>=town.roads.Count*3)
                    foreach(var other in town.plans)
                        if(other.project==line.project&&other.leg>0)sides.Add(other);
                if(sides.Count==2&&!sides.Exists(side=>DisplacesCorridor(town,side))&&
                    SurveyProject(town,new[]{line,sides[0],sides[1]},wet,new List<RoadRecord>(),work.Report,out var batch,out _))
                {
                    var ids=OpenSurveyed(town,batch);
                    opened=ids[0];
                    Decide(town,"Opened street","Completed a block with a parallel street and return",opened,
                        blockRoads:new[]{ids[1],ids[2]});
                }
                else
                {
                    if(!map.Roads.Build(map,Construction(town,line),wet,out _,out opened))yield break;
                    town.roads.Add(opened);
                    Decide(town,"Opened street",line.reason,opened);
                }
                var pending=new List<PlannedStreet>();
                foreach(var other in town.plans)
                    if(other.project!=line.project&&other.width>0)pending.Add(other);
                SetPlan(work,pending.ToArray());
                town.PlanDirty=true;
                work.Grew=true;
            }
        }

    }
}
