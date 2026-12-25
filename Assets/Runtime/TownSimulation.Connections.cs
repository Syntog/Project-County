using System;
using System.Collections.Generic;
using UnityEngine;
using Street=ProjectCounty.Foundation.RoadNetwork.Path;
using Node=ProjectCounty.Foundation.RoadNetwork.Junction;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // Test the final snapped path and all intermediate crossings. A continued
        // street may reuse an intersection, but should not create a second one
        // a few metres away, leave a short tail or cut off a triangular remnant.
        static bool FitsJunctions(Street proposal)
        {
            if(proposal.Road.turnaround&&proposal.Length<70)return false;
            foreach(var node in proposal.Junctions)
            {
                // Seek another tie-in instead of adding a fifth approach to
                // a busy crossing. Existing regional and player roads stand.
                if(node.Arms.Length>4)return false;
                float at=node.Roads[proposal];
                if(at>2&&at<32||proposal.Length-at>2&&proposal.Length-at<(proposal.Road.turnaround?62:32))return false;
                foreach(var previous in proposal.Junctions)
                    if(previous!=node&&Math.Abs(previous.Roads[proposal]-at)<38)return false;
                foreach(var arm in node.Arms)
                    if(arm.Road==proposal)
                        foreach(var other in node.Arms)
                            if(other.Road!=proposal&&Vector2.Dot(arm.Direction,other.Direction)>.76f)return false;
                foreach(var (street,travel) in node.Roads)
                {
                    if(street==proposal)continue;
                    if(street.Road.turnaround&&street.Length-travel<42)return false;
                    float spacing=Role(street)==RoadType.Arterial?57:Major(Role(street))?45:36;
                    if(travel>2&&travel<28||street.Length-travel>2&&street.Length-travel<28)return false;
                    foreach(var j in street.Junctions)
                    {
                        float d=Math.Abs(travel-j.Roads[street]);
                        if(d>2&&d<spacing)return false;
                    }
                }
            }
            return true;
        }

        bool LeavesGap(Street proposal)
        {
            var road=proposal.Road;
            if(road.endRoadId!=0)return false;
            var direction=proposal.Stations[^1].Direction;
            float clearance=road.turnaround?54:39;
            foreach(var other in map.Roads.PathsNear(road.End,clearance))
            {
                if(!HasFrontage(other)||other.Road.id==road.startRoadId)continue;
                var nearest=other.Nearest(road.End);
                if(DistanceSquared(nearest.Point,road.End)>=clearance*clearance)continue;
                if(road.turnaround||Vector2.Dot(direction,Axis(road.End,nearest.Point))>.2f)return true;
            }
            return false;
        }

        static bool OpenTip(Street path,float at)
        {
            if(path.Road.turnaround&&at>path.Length-42)return false;
            foreach(var node in path.Junctions)if(Math.Abs(node.Roads[path]-at)<2)return false;
            return true;
        }

        // Query the current, registered road graph. Stops at the trip length
        // that would justify construction. Never count a bridge crossing as a
        // shortcut, or treat reaching the search budget as proof of a detour.
        static bool WorthLink(Street from,float start,Street to,float end,float metres,float phase,bool major)
        {
            float limit=metres*(major?1.55f:1.9f)+Mathf.Lerp(major?72:105,major?120:205,phase);
            var reached=new Dictionary<Node,float>();
            var queue=new Queue<Node>();
            int budget=256;
            if(!Walk(from,start,0))return false;
            while(queue.Count!=0)
            {
                var node=queue.Dequeue();
                if(--budget<0)return false;
                foreach(var (path,travel) in node.Roads)
                    if(!path.Road.farmConnector&&!Walk(path,travel,reached[node]))return false;
            }
            return true;

            bool Walk(Street path,float at,float distance)
            {
                if(path==to&&distance+Math.Abs(end-at)<=limit)return false;
                foreach(var node in path.Junctions)
                {
                    float cost=distance+Math.Abs(node.Roads[path]-at);
                    if(cost>limit||reached.TryGetValue(node,out float best)&&best<=cost+.01f)continue;
                    reached[node]=cost;
                    queue.Enqueue(node);
                }
                return true;
            }
        }

        static int Neighbors(Town town,MapPoint point,float radius)
        {
            int count=0;
            foreach(var home in town.Homes)
                if(DistanceSquared(home.Point,point)<radius*radius&&++count>=16)break;
            return count;
        }

        // Project along the existing heading to a cross street. For converging
        // tips, also consider snapping to the other end instead of passing it.
        static MapPoint? TieIn(Street other,MapPoint origin,Vector2 direction,float minimum,float maximum,float dot)
        {
            var target=other.Nearest(origin);
            float cross=direction.x*target.Direction.y-direction.y*target.Direction.x;
            if(Math.Abs(cross)>.4f)
            {
                double along=((target.Point.X-origin.X)*target.Direction.y-(target.Point.Z-origin.Z)*target.Direction.x)/cross;
                if(along>0&&along<=maximum+12)target=other.Nearest(Move(origin,direction,(float)along));
            }
            if(other.Road.turnaround&&target.Distance>other.Length-44)return null;
            var pt=target.Distance<20?other.Road.Start:target.Distance>other.Length-20?other.Road.End:target.Point;
            double d=DistanceSquared(pt,origin);
            if(d<minimum*minimum||d>maximum*maximum||Vector2.Dot(direction,Axis(origin,pt))<dot)return null;
            return pt;
        }

        // Check short missing links independent of the parcel market. These
        // are complete projects, so they need no speculative land reservation.
        IEnumerable<byte> ConnectStreets(GrowthReview work,List<Street> streets,Func<MapPoint,bool> wet,bool exhausted)
        {
            var town=work.Town;
            if(town.Homes.Count<10||streets.Count<2)yield break;
            var links=new List<(Street path,MapPoint start,MapPoint end,RoadType type,double cost)>();
            var owned=new HashSet<int>(town.roads);
            int cursor=town.LastDecision.review%streets.Count;
            for(int i=0;i<streets.Count;i++)
            {
                var path=streets[(cursor+i)%streets.Count];
                if(!owned.Contains(path.Road.id))continue;
                bool major=Major(Role(path));
                foreach(float at in new[]{0f,path.Length})
                {
                    if(!OpenTip(path,at))continue;
                    var tip=path.At(at);
                    if(!town.Limits.Contains(tip.Point)||!Dry(tip.Point,wet))continue;
                    work.Report.openTips++;
                    var direction=at==0?-tip.Direction:tip.Direction;
                    float phase=town.Limits.SettlementPhase(tip.Point);
                    int neighbors=Neighbors(town,tip.Point,155);
                    if(!major&&neighbors<(phase>.5f?4:2))continue;
                    float range=major?185:Mathf.Lerp(112,78,phase);
                    foreach(var other in NearbyStreets(tip.Point,range))
                    {
                        if(other==path||!HasFrontage(other))continue;
                        var join=TieIn(other,tip.Point,direction,29,range,major?.988f:.82f);
                        if(!join.HasValue||!town.Limits.ContainsSegment(tip.Point,join.Value))continue;
                        double gap=Math.Sqrt(DistanceSquared(tip.Point,join.Value));
                        links.Add((path,tip.Point,join.Value,major?Role(path):RoadType.LocalStreet,
                            gap+(major?-65:0)+40*phase-2*neighbors));
                    }
                }
                yield return 0;
            }
            links.Sort((a,b)=>a.cost.CompareTo(b.cost));
            work.Report.nearbyLinks=links.Count;
            int tested=0;
            foreach(var link in links)
            {
                if(++tested>(exhausted?20:8))break;
                yield return 0;
                foreach(var step in Assess(link.start,link.end,link.type,false))yield return step;
                if(work.Grew)yield break;
            }

            // Revisit oversized closed blocks after the phase map intensifies.
            // Work in the old street's coordinate system, keeping rotated grids
            // and irregular edges. Leave smaller blocks and surveyed lots alone.
            if(!exhausted||!CurrentBlocks||town.Homes.Count<24)yield break;
            tested=0;
            for(int i=0;i<Blocks.Count&&tested<12;i++)
            {
                var block=Blocks[(i+town.LastDecision.review)%Blocks.Count];
                var face=block.Face;
                if(!block.Ready||block.Lots.Count>0||face.Area<4)continue;
                var bounds=face.Box;
                var middle=new MapPoint((bounds.Left+bounds.Right)*.5,(bounds.Bottom+bounds.Top)*.5);
                if(!town.Limits.Contains(middle))continue;
                var size=new DistrictSize(town,middle,RoadType.LocalStreet);
                if(size.Phase>.46f||face.Area*4046.86f<size.Length*size.Depth*1.75f||
                    Neighbors(town,middle,245)<6)continue;
                foreach(var edge in face.Edges)
                {
                    if(!HasFrontage(edge.Street)||Math.Abs(edge.To-edge.From)<Math.Max(140,size.Length*1.6f))continue;
                    var at=edge.Street.At((edge.To+edge.From)*.5f);
                    var dir=new Vector2(-at.Direction.y,at.Direction.x)*edge.Side;
                    MapPoint? target=null;
                    float length=295;
                    foreach(var opposite in face.Edges)
                    {
                        if(opposite.Street==edge.Street||!HasFrontage(opposite.Street))continue;
                        var pt=TieIn(opposite.Street,at.Point,dir,72,length,.97f);
                        if(!pt.HasValue)continue;
                        var foot=opposite.Street.Nearest(pt.Value);
                        if(Math.Min(foot.Distance-Math.Min(opposite.From,opposite.To),Math.Max(opposite.From,opposite.To)-foot.Distance)<52||
                            Math.Abs(Vector2.Dot(foot.Direction,at.Direction))<.84f)continue;
                        length=(float)Math.Sqrt(DistanceSquared(pt.Value,at.Point));
                        target=pt;
                    }
                    if(!target.HasValue||!face.Contains(Move(at.Point,dir,length*.5f)))continue;
                    tested++;
                    yield return 0;
                    foreach(var step in Assess(at.Point,target.Value,RoadType.LocalStreet,true))yield return step;
                    if(work.Grew||tested>=12)yield break;
                }
            }

            IEnumerable<byte> Assess(MapPoint start,MapPoint end,RoadType type,bool divide)
            {
                bool major=Major(type);
                bool demolish=exhausted&&major;
                var request=PlannedStreet.Surveyed(start,end,null,type);
                bool viable=SurveyAcquisition(town,request,wet,demolish,out var p,out var land,work.Report);
                if(!viable){work.Report.blockedLinks++;yield break;}
                string rejected=p.Road.startRoadId==0||p.Road.endRoadId==0||p.Road.startRoadId==p.Road.endRoadId?
                    "Connection did not reach two streets":!FitsJunctions(p)?"Connection too close to a junction":
                    !map.Roads.HasStreetRoom(p,divide?52:35)?"No room beside adjacent roads":
                    p.GradePercent>p.Profile.RecommendedGrade+1?"Link above design grade":
                    !exhausted&&land.Changed?"Open frontage available before acquisition":null;
                if(rejected!=null){work.Report.blockedLinks++;work.Report.Reject(request,rejected,p);yield break;}
                var from=map.Roads.Roads[p.Road.startRoadId];
                var to=map.Roads.Roads[p.Road.endRoadId];
                if(!WorthLink(from,from.Nearest(p.Road.Start).Distance,to,to.Nearest(p.Road.End).Distance,
                    p.Length+land.Demolished*100+land.Trimmed*8,town.Limits.SettlementPhase(start),major))
                {work.Report.shortDetours++;work.Report.Reject(request,"No sufficient detour proven",p);yield break;}
                if(town.EconomicGrowth&&Appeal(town.Employers,start,from.Road.id)<1)yield break;
                var line=PlannedStreet.From(p,"",0);
                if(DisplacesCorridor(town,line)&&!major)yield break;
                if(divide)
                {
                    if(p.Junctions.Count!=2)yield break;
                    var sites=new List<TownHome>();
                    foreach(byte step in PreviewStreetLots(work,p,wet,4,sites,land))yield return step;
                    if(sites.Count<3){work.Report.insufficientLots++;work.Report.Reject(request,"Fewer than three subdivision lots",p);yield break;}
                }
                FinishConnection(work,p,line,wet,demolish,divide?"Split a large block for new homes":
                    major?"Completed a through route":"Closed a gap to shorten local trips");
            }
        }

        // When all ordinary approaches are blocked, try carrying a principal
        // street through an occupied edge. Require actual replacement capacity
        // before displacing a building, even on a planned arterial.
        IEnumerable<byte> ExtendApproach(GrowthReview work,List<Street> streets,Func<MapPoint,bool> wet)
        {
            var town=work.Town;
            if(town.Homes.Count<18)yield break;
            int attempts=0;
            for(int i=0;i<streets.Count;i++)
            {
                var path=streets[(town.LastDecision.review+i)%streets.Count];
                if(!Major(Role(path))||!town.roads.Contains(path.Road.id))continue;
                foreach(float at in new[]{path.Length,0f})
                {
                    if(!OpenTip(path,at))continue;
                    var tip=path.At(at);
                    if(!town.Limits.Contains(tip.Point)||!Dry(tip.Point,wet))continue;
                    var size=new DistrictSize(town,tip.Point,Role(path));
                    var dir=at==0?-tip.Direction:tip.Direction;
                    foreach(float length in new[]{Mathf.Clamp(size.Length*1.35f,150,290),110})
                    {
                        var target=Move(tip.Point,dir,length);
                        if(!town.Limits.ContainsSegment(tip.Point,target))continue;
                        if(++attempts>10)yield break;
                        work.Report.alignments++;
                        yield return 0;
                        var request=PlannedStreet.Surveyed(tip.Point,target,null,Role(path));
                        if(!SurveyAcquisition(town,request,wet,true,out var p,out var land)||!land.Changed||
                            p.Road.startRoadId!=path.Road.id||p.Road.endRoadId!=0||p.Junctions.Count!=1||
                            !FitsJunctions(p)||LeavesGap(p)||!map.Roads.HasStreetRoom(p,48)||
                            p.GradePercent>p.Profile.RecommendedGrade)continue;
                        int needed=3+land.Demolished;
                        var sites=new List<TownHome>();
                        foreach(byte step in PreviewStreetLots(work,p,wet,needed,sites,land))yield return step;
                        if(sites.Count<needed||town.EconomicGrowth&&
                            !sites.Exists(h=>Appeal(town.Employers,h.Point,path.Road.id)>=1))
                        {work.Report.insufficientLots++;continue;}
                        FinishConnection(work,p,PlannedStreet.From(p,"",0),wet,true,"Extended a main road to new lots");
                        if(work.Grew)yield break;
                    }
                }
            }
        }

        void FinishConnection(GrowthReview work,Street p,PlannedStreet line,Func<MapPoint,bool> wet,bool demolish,string reason)
        {
            var town=work.Town;
            if(work.Invalidated||!BuildAcquired(town,Construction(town,line),wet,demolish,out int id,out var land))return;
            town.roads.Add(id);
            Decide(town,"Opened street",reason,id);
            NoteAcquisition(town,land);
            var keep=new List<PlannedStreet>();
            foreach(var other in town.plans)
                if(other.width>0&&!Compete(p,other))keep.Add(other);
            SetPlan(work,keep.ToArray());
            town.PlanDirty=true;
            work.Grew=true;
        }

        static bool Compete(Street path,PlannedStreet line)=>
            Alongside(path.Road.Start,path.Road.End,line.Start,line.End,36)||
            DistanceSquared(path.Road.End,line.End)<16*16;

        static RoadRequest Construction(Town town,PlannedStreet line)
        {
            var request=line.Request;
            if(line.type==RoadType.Arterial)
            {
                request.type=RoadType.Collector;
                request.stagedArterial=true;
            }
            return request;
        }
    }
}
