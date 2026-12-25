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
        // A trial graph includes earlier accepted projects in this pass. It
        // never inserts a junction in the real city before every leg succeeds.
        bool SurveyProject(Town t,PlannedStreet[] lines,Func<MapPoint,bool> wet,List<RoadRecord> accepted,
            StreetReview report,out List<RoadRecord> result,out string error)
        {
            error="Invalid street package";
            result=new List<RoadRecord>();
            if(lines.Length==0||map.Roads.NextId>int.MaxValue-accepted.Count-lines.Length-1)return false;
            var graph=new RoadNetwork{ExtentMetres=map.ExtentMetres};
            var ids=new HashSet<int>();
            foreach(var line in lines)
            {
                var mid=Middle(line.Start,line.End);
                foreach(var road in NearbyStreets(mid,Math.Sqrt(DistanceSquared(line.Start,line.End))*.5+90))
                    if(ids.Add(road.Road.id)&&!graph.Add(road.Road,false))return false;
            }
            foreach(var road in accepted)if(!graph.Add(road,false))return false;
            int next=map.Roads.NextId+accepted.Count;
            for(int i=0;i<lines.Length;i++)
            {
                var line=lines[i];
                var request=Construction(t,line);
                error="Terrain, water, occupied property or road conflict";
                if(!TryStreet(request,t.Limits,wet,out var p,graph,diagnostic:report))return false;
                var r=p.Road;
                error="Connection or intersection changed";
                if(r.startRoadId<=0||r.startRoadId==r.endRoadId||DistanceSquared(line.Start,r.Start)>4||
                    DistanceSquared(line.End,r.End)>4||!FitsJunctions(p)||!graph.HasStreetRoom(p,35)||
                    p.GradePercent>p.Profile.RecommendedGrade+1||
                    i==0&&lines.Length==1&&LeavesGap(p))return false;
                if(i==0&&t.EconomicGrowth&&Appeal(t.Employers,r.Start,r.startRoadId)<1)
                {error="No connection to local jobs";return false;}
                if(i==0&&lines.Length>1&&r.endRoadId!=0)return false;
                if(i>0)
                {
                    // Legs one and three depart from the far side of each
                    // block. Legs two and four must return to a real road.
                    int parent=i==3?1:i-1;
                    if(DistanceSquared(result[parent].End,r.Start)>1||i%2==0&&r.endRoadId<=0)return false;
                }
                r.id=next++;
                if(!graph.Add(r,false))return false;
                result.Add(r);
            }
            error=null;
            return true;
        }

        // The survey checked every parcel, road and farm cut against a
        // private graph. Publish those exact records in one simulation step.
        // No leg is re-planned against a partially opened block.
        int[] OpenSurveyed(Town town,List<RoadRecord> batch)
        {
            int first=map.Roads.NextId;
            var ids=new int[batch.Count];
            for(int i=0;i<batch.Count;i++)
                if(batch[i].id!=first+i||!RoadNetwork.ValidRecord(batch[i],map.ExtentMetres))
                    throw new InvalidOperationException("Invalid surveyed street record.");
            for(int i=0;i<batch.Count;i++)
            {
                if(!map.Roads.Add(batch[i]))throw new InvalidOperationException("Could not register surveyed street.");
                ids[i]=batch[i].id;
                town.roads.Add(ids[i]);
            }
            return ids;
        }

        // A master line becomes a construction candidate at the first real
        // public street it meets. Use the local block scale and turn toward a
        // nearby junction when it is close enough for a continuous connection.
        IEnumerable<PlannedStreet> MasterLeads(Town t,NeighborhoodPlan d,List<Street> streets)
        {
            if(d.streets.Length==0)yield break;
            int proposals=0;
            for(int j=0;j<d.streets.Length&&proposals<8;j++)
            {
                var line=d.streets[(d.turn+j)%d.streets.Length];
                var axis=Axis(line.Start,line.End);
                foreach(var s in streets)
                {
                    if(!HasFrontage(s)||Role(s)==RoadType.Arterial&&line.type==RoadType.LocalStreet&&d.phase>.34f)continue;
                    var middle=Middle(line.Start,line.End);
                    var at=s.Nearest(middle);
                    if(Math.Abs(Vector2.Dot(axis,at.Direction))>.53f)continue;
                    float length=(float)Math.Sqrt(DistanceSquared(line.Start,line.End));
                    float atU=Along(line.Start,at.Point,axis);
                    if(atU< -40||atU>length+40)continue;
                    var foot=s.Nearest(Move(line.Start,axis,atU));
                    if(Math.Abs(Along(line.Start,foot.Point,LeftOf(axis)))>16)continue;
                    var start=foot.Point;
                    foreach(var node in s.Junctions)
                        if(DistanceSquared(start,node.Point)<32*32){start=node.Point;break;}
                    var heading=atU<length*.5f?axis:-axis;
                    var size=new DistrictSize(t,start,line.type);
                    float reach=Math.Min(Math.Max(atU,length-atU),size.Depth*(line.type==RoadType.Collector?1.16f:1));
                    if(reach<58)continue;
                    var end=Move(start,heading,reach);
                    foreach(var target in streets)
                    {
                        if(target==s||!HasFrontage(target))continue;
                        var next=TieIn(target,start,heading,Math.Max(55,reach*.63f),reach+40,.98f);
                        if(!next.HasValue)continue;
                        end=next.Value;break;
                    }
                    if(!d.Contains(Middle(start,end))||!t.Limits.ContainsSegment(start,end))continue;
                    var candidate=LineBetween(start,end,line.type,"Follow neighborhood master plan");
                    if(line.curved&&line.type==RoadType.LocalStreet)
                    {
                        var bend=Move(Middle(start,end),LeftOf(axis),
                            Mathf.Clamp(Along(middle,line.Control,LeftOf(axis)),-reach*.13f,reach*.13f));
                        candidate.curved=true;candidate.bendX=bend.X;candidate.bendZ=bend.Z;
                    }
                    yield return candidate;
                    proposals++;
                    break;
                }
            }
        }

        static bool ConflictsWithPlan(Town town,PlannedStreet lead)
        {
            foreach(var approach in town.Development.approaches)
                if(Alongside(lead.Start,lead.End,approach.Start,approach.End,48))return true;
            foreach(var existing in town.plans)
            {
                if(existing.width<=0)continue;
                if(DistanceSquared(lead.Start,existing.Start)<4&&DistanceSquared(lead.End,existing.End)<4&&
                    lead.type==existing.type)continue;
                if(Alongside(lead.Start,lead.End,existing.Start,existing.End,38))return true;
            }
            return false;
        }

        // Store the actual service polygon, not a bounding rectangle. A closed
        // project owns its block. A short extension serves the two strips along
        // its centerline. Neighboring projects never claim the same ground.
        static Paths64 ServiceLand(NeighborhoodPlan d,CityDevelopment city,PlannedStreet[] streets,float depth)
        {
            var line=streets[0];
            Paths64 footprint;
            if(streets.Length>=3)
            {
                var ring=new List<FarmVertex>{new(line.Start),new(line.End),new(streets[1].End)};
                if(streets.Length>3){ring.Add(new FarmVertex(streets[3].End));ring.Add(new FarmVertex(streets[4].End));}
                ring.Add(new FarmVertex(streets[2].End));
                footprint=new Paths64{Land.Path(ring)};
            }
            else
            {
                float width=Mathf.Clamp(depth*.65f,48,150);
                if(!line.curved)footprint=new Paths64{StripOutline(line.Start,line.End,width,false)};
                else
                {
                    var mid=Middle(Middle(line.Start,line.Control),Middle(line.Control,line.End));
                    footprint=Clipper.Union(new Paths64{StripOutline(line.Start,mid,width,false),
                        StripOutline(mid,line.End,width,false)},FillRule.NonZero);
                }
            }
            var pieces=Land.Parts(ClipType.Intersection,d.Shape,footprint);
            if(pieces.Count==0)return null;
            var shape=pieces[0];
            var bounds=Land.Bounds(shape);
            double area=Land.Acres(shape);
            foreach(var other in city.subdivisions)
            {
                if(other.stage==SubdivisionStage.Deferred||!bounds.Overlaps(Land.Bounds(other.Shape)))continue;
                if(!Intersects(shape,other.Shape))continue;
                pieces=Land.Parts(ClipType.Difference,shape,other.Shape);
                if(pieces.Count==0||Land.Acres(pieces[0])<area*.60)return null;
                shape=pieces[0];
            }
            if(Land.Acres(shape)<1||!Land.HasWorkingWidth(shape,7))return null;
            return shape;
        }

        IEnumerable<byte> PlanSubdivision(GrowthReview work,CityDevelopment city,NeighborhoodPlan d,
            List<Street> access,Func<MapPoint,bool> wet)
        {
            var town=work.Town;
            work.Report.districtSurveys++;
            var choices=new List<PlannedStreet>();
            // Reuse Barneveld's near-term organic choices first. Give the
            // district a separate rotating survey if those favor another area.
            foreach(var line in town.plans)
                if(line.leg==0&&line.type!=RoadType.Arterial&&d.Contains(Middle(line.Start,line.End)))choices.Add(line);
            // Where demand warrants a block, try a surveyed return before
            // consuming its frontage with a shorter independent spur.
            bool blockDue=d.pressure>=4&&city.review>=14&&
                !city.subdivisions.Exists(s=>s.streets.Length>=3&&city.review-s.created<21);
            if(blockDue)
            {
                int ahead=0;
                for(int i=0;i<choices.Count;i++)
                {
                    var lead=choices[i];
                    if(!Array.Exists(town.plans,p=>p.project==lead.project&&p.leg==2))continue;
                    choices.RemoveAt(i);choices.Insert(ahead++,lead);
                }
            }
            if(d.turn%2==0)choices.AddRange(MasterLeads(town,d,access));
            bool surveyed=false;
            int tries=0;
            for(int k=0;;k++)
            {
                if(k==choices.Count)
                {
                    if(surveyed)break;
                    surveyed=true;
                    var local=new List<PlannedStreet>();
                    foreach(var step in SurveyStreets(work,access,wet,district:d,localPlan:local))yield return step;
                    foreach(var line in local)if(line.leg==0&&line.type!=RoadType.Arterial)choices.Add(line);
                    if(d.turn%2!=0)choices.AddRange(MasterLeads(town,d,access));
                    if(k==choices.Count)break;
                }
                var lead=choices[k];
                if(++tries>14)break;
                work.Report.subdivisionOptions++;
                yield return 0;
                if(ConflictsWithPlan(town,lead)||!TryStreet(lead.Request,town.Limits,wet,out var path,diagnostic:work.Report)||
                    path.Road.startRoadId<=0||path.Road.startRoadId==path.Road.endRoadId||
                    !map.Roads.Roads.TryGetValue(path.Road.startRoadId,out var from)||
                    !HasFrontage(from)||!FitsJunctions(path)||LeavesGap(path)||!map.Roads.HasStreetRoom(path,36))continue;
                if(town.EconomicGrowth&&Appeal(town.Employers,path.Road.Start,path.Road.startRoadId)<1)continue;
                if(lead.type==RoadType.Collector&&
                    !ReservationFree(path.Road.Start,path.Road.End,lead.width))continue;
                var lots=new List<TownHome>();
                work.Report.subdivisionCapacityChecks++;
                foreach(byte step in PreviewStreetLots(work,path,wet,5,lots))yield return step;
                if(lots.Count<(path.Road.turnaround?3:2))continue;
                var first=PlannedStreet.From(path,lead.reason,1);
                var foot=from.Nearest(first.Start);
                var size=new DistrictSize(town,first.Start,lead.type);
                var chosen=new List<PlannedStreet>{first};
                bool side=Math.Abs(Vector2.Dot(foot.Direction,Axis(first.Start,first.End)))<.35f;
                if(side&&(blockDue||d.pressure>=9))
                {
                    city.sideSurveys++;
                    var option=new Option{Base=from,Path=path,Side=true};
                    var sides=new List<PlannedStreet>(BlockSides(town,option,1,wet));
                    if(sides.Count==2)city.blockCandidates++;
                    if(sides.Count==2&&d.Contains(Middle(sides[0].Start,sides[0].End))&&
                        !sides.Exists(s=>ConflictsWithPlan(town,s)))
                    {
                        city.blockFits++;
                        chosen.AddRange(sides);
                        // Continue one more block along an unusually long base
                        // only when there is pressure to fill both rows.
                        if(d.pressure>=16&&from.Length>size.Length*1.8)
                        {
                            float at=from.Nearest(sides[1].End).Distance;
                            float next=at+Math.Sign(at-foot.Distance)*size.Length;
                            if(next>=0&&next<=from.Length)
                            {
                                var last=from.At(next).Point;
                                var corner=new MapPoint(last.X+sides[0].End.X-sides[1].End.X,last.Z+sides[0].End.Z-sides[1].End.Z);
                                if(d.Contains(corner))
                                {
                                    chosen.Add(LineBetween(sides[0].End,corner,RoadType.LocalStreet,"Extend second block"));
                                    chosen.Add(LineBetween(corner,last,RoadType.LocalStreet,"Return to collector"));
                                }
                            }
                        }
                    }
                }
                while(chosen.Count>0)
                {
                    yield return 0;
                    var lines=chosen.ToArray();
                    var region=ServiceLand(d,city,lines,size.Depth);
                    if(region!=null&&SurveyProject(town,lines,wet,new List<RoadRecord>(),work.Report,out _,out _))
                    {
                        int capacity=Math.Min(lots.Count+1,6)+(chosen.Count-1)*2;
                        if(capacity<=Math.Max(6,2*d.pressure+(blockDue?2:0)))
                        {
                            var s=new SubdivisionPlan{id=city.nextSubdivision++,district=d.id,created=city.review,
                                changed=city.review,boundary=Land.Rings(region),acres=Land.Acres(region),capacity=capacity,
                                streets=lines,stage=SubdivisionStage.Planned,reason=lead.reason};
                            city.subdivisions.Add(s);
                            city.blocksPlanned+=lines.Length/2;
                            d.status="Subdivision planned";d.turn++;d.stalls=0;d.nextSurvey=city.review+5;
                            yield break;
                        }
                    }
                    if(chosen.Count==1)break;
                    chosen.RemoveRange(chosen.Count-2,2);
                }
            }
            d.turn++;d.stalls++;
            d.nextSurvey=city.review+Math.Min(18,4+d.stalls*2);
            d.status="No feasible street package";
        }
    }
}
