using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using static ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        const float SquareMetresPerAcre=4046.8564f;

        // Each trial owns only its vacant lots. Occupied land stays in the
        // simulation's claim index and is never resized by a trial.
        sealed class BlockLayout
        {
            internal readonly RoadBlocks.Face Face;
            internal readonly LabTrial Trial;
            internal readonly List<RoadBlocks.Edge> Spans;
            internal readonly List<(LotSite site,TownHome home)> Lots=new();
            internal readonly List<Paths64> Shapes=new();
            internal readonly List<FarmBounds> Boxes=new();
            internal double Area;
            readonly List<TownHome> nearby=new();

            internal BlockLayout(RoadBlocks.Face face,LabTrial trial=null)
            {
                Face=face;
                Trial=trial;
                Spans=face.Edges.FindAll(e=>HasFrontage(e.Street));
                if(trial!=null)Spans.RemoveAll(e=>Array.IndexOf(trial.Settings.excludedRoads,e.Street.Road.id)>=0);
                Spans.Sort((a,b)=>{
                    int order=Math.Abs(b.To-b.From).CompareTo(Math.Abs(a.To-a.From));
                    if(order==0)order=a.Street.Road.id.CompareTo(b.Street.Road.id);
                    return order!=0?order:a.From.CompareTo(b.From);
                });
            }

            // FitParcel only needs proposals in the local fitting envelope.
            internal List<TownHome> Near(LotSite site,float width,float depth)
            {
                var p=site.Edge;
                var box=new FarmBounds(p.X,p.Z,p.X,p.Z).Expanded(width*.5+depth+2*MaxAdjustment+3);
                nearby.Clear();
                for(int i=0;i<Boxes.Count;i++)if(Boxes[i].Overlaps(box))nearby.Add(Lots[i].home);
                return nearby;
            }

            internal Paths64 Neighbors(FarmBounds box,int except=-1)
            {
                var result=new Paths64();
                for(int i=0;i<Boxes.Count;i++)
                    if(i!=except&&Boxes[i].Overlaps(box))result.AddRange(Shapes[i]);
                return result;
            }

            internal void Rollback(int count)
            {
                while(Lots.Count>count)
                {
                    int i=Lots.Count-1;
                    Area-=Acres(Shapes[i]);
                    Lots.RemoveAt(i);Shapes.RemoveAt(i);Boxes.RemoveAt(i);
                }
            }
        }

        Paths64 VacantLand(RoadBlocks.Face face)
        {
            var open=face.Land;
            // Keep regional queries local even when an enormous road loop
            // surrounds an entire county. Each individual fit checks ownership.
            if(face.Box.Width<=5000&&face.Box.Height<=5000)
            {
                var occupied=new Paths64();
                CollectSiteBlockers(face.Box,occupied);
                map.Farms.CollectTownBlockers(face.Box,occupied);
                if(occupied.Count>0)open=Clipper.Difference(open,occupied,FillRule.NonZero);
            }
            return open;
        }

        IEnumerable<byte> PlanLots(Block block,Func<MapPoint,bool> wet)
        {
            var face=block.Face;
            if(face.Area<.2)yield break;
            if(!HasCity())yield break;
            var best=new BlockLayout(face);
            if(best.Spans.Count==0)yield break;
            var open=VacantLand(face);
            double vacant=Acres(open);
            if(vacant<.2)yield break;
            foreach(byte step in FrontageLayout(face,best,wet))yield return step;

            // A common rear boundary often recovers an entire interior strip.
            // Keep the first trial if the second cannot use more land.
            if(best.Area<vacant*.995)
            {
                var rows=new BlockLayout(face);
                foreach(byte step in CoordinatedRows(rows,open,wet))yield return step;
                if(rows.Area>best.Area+.0001)best=rows;
            }
            if(best.Area<vacant*.999)
                foreach(byte step in Redistribute(best,wet))yield return step;

            // If the ends of the longest streets boxed in a substantial
            // remnant, try giving the cross streets first choice of the land.
            if(best.Area>0&&best.Area<vacant*.99&&vacant-best.Area>.2&&best.Spans.Count>=3)
            {
                var alternate=new BlockLayout(face);
                alternate.Spans.Reverse();
                foreach(byte step in CoordinatedRows(alternate,open,wet))yield return step;
                foreach(byte step in Redistribute(alternate,wet))yield return step;
                if(alternate.Area>best.Area+.0001)best=alternate;
            }

            // Readers only see complete layouts, including when the overlay
            // and a town review advance the same survey on successive frames.
            block.Lots.AddRange(best.Lots);

            bool HasCity()
            {
                foreach(var city in map.Jurisdictions.Areas)
                    if(city.IsCity&&city.minX<=face.Box.Right&&city.maxX>=face.Box.Left&&
                        city.minZ<=face.Box.Top&&city.maxZ>=face.Box.Bottom)return true;
                return false;
            }
        }

        bool AcceptLot(BlockLayout layout,LotSite site,TownHome home,Func<MapPoint,bool> wet)
        {
            var shape=Paths(home.parcel.boundary);
            if(!layout.Face.Contains(home.Point)||!HasWorkingWidth(shape,4)||
                Acres(Clipper.Difference(shape,layout.Face.Land,FillRule.NonZero))>.0001||
#if COUNTY_ROAD_PLANNER
                (layout.Trial==null&&!ParcelBoundaryClear(shape))||
#else
                !ParcelBoundaryClear(shape)||
#endif
                Intersects(shape,layout.Neighbors(Bounds(shape)))||
                (map.IsProcedural||layout.Trial!=null)&&!ValidatePrepared(site,home,wet)||
                layout.Trial!=null&&!ClearLabApproach(site,home,shape,wet))return false;
            layout.Lots.Add((site,home));
            layout.Shapes.Add(shape);
            layout.Boxes.Add(Bounds(shape));
            layout.Area+=Acres(shape);
            return true;
        }

        // Size a complete row from the depth of the enclosure. Recalculate
        // at every station so bends can fan out and a short tail can be shared.
        IEnumerable<byte> CoordinatedRows(BlockLayout layout,Paths64 open,Func<MapPoint,bool> wet)
        {
            var face=layout.Face;
            var trial=layout.Trial;
            float aspect=trial?.Settings.aspect??1.55f;
            var template=TownGrowthRules.Current.parcel_templates.standard_detached;
            foreach(var span in layout.Spans)
            {
                var road=span.Street;
                float offset=FrontOffset(road);
                float end=Math.Max(span.From,span.To)-offset;
                for(float pos=Math.Min(span.From,span.To)+offset;pos+16<end;)
                {
                    yield return 0;
                    float remaining=end-pos;
                    var probe=road.At(pos+Math.Min(14,remaining*.5f));
                    var point=probe.Offset(span.Side*offset);
                    var city=map.Jurisdictions.CityAt(point);
                    if(city==null&&trial==null||!Contains(open,point))
                    {trial?.Record(Proposal.Unavailable);pos+=16;continue;}
                    var range=(trial?.Range(city,point)??AcreRange(city.SettlementPhase(point)))*SquareMetresPerAcre;
                    float area=trial?.Area(city,point,range)??Mathf.Lerp(range.x,range.y,.51f);
                    float natural=Mathf.Sqrt(area*aspect);
                    var inward=new Vector2(-probe.Direction.y,probe.Direction.x)*span.Side;
                    float reach=(float)NextBoundary(open,point,probe.Direction,inward,10000);
                    // Keep opposing rows in compact urban blocks when both
                    // yards can still fit a house and the local minimum area.
                    float half=reach*.5f;
                    bool paired=half>=25&&half*half*aspect>=range.x;
                    float depth=paired?half:reach;
                    if(trial==null&&paired&&half<natural*.8f)area=Math.Clamp(half*half,range.x,area);
                    if(depth<16){trial?.Record(Proposal.TooSmall);pos+=12;continue;}

                    // A third property behind two front homes can use deep
                    // ground without stretching all three lots into thin strips.
                    const float groupMinimum=50; // Two 18 m front lots and a 14 m private approach.
                    if(depth>natural*1.7f&&remaining>=groupMinimum&&(trial==null||trial.TryRear(point)))
                    {
                        int groups=Mathf.Clamp(Mathf.RoundToInt(remaining*depth/(3*area)),
                            1,Mathf.FloorToInt(remaining/groupMinimum));
                        float module=remaining/groups;
                        float spanDepth=Math.Min(depth,range.y*3/module);
                        if(RearGroup(layout,span,city,pos,module,spanDepth,range,wet))
                        {trial?.Record(Proposal.Accepted);pos+=module;continue;}
                        trial?.Record(Proposal.FailedGroup);
                    }

                    depth=Math.Min(depth,trial==null?Mathf.Sqrt(area*5):natural);
                    float desired=trial==null?
                        Mathf.Clamp(area/depth,Math.Max(18,depth/5),Math.Min(240,depth*1.4f)):
                        Mathf.Clamp(area/depth,18,Math.Min(600,depth*2.5f));
                    float width=BalancedWidth(remaining,desired);
                    if(width<16||width*depth<range.x*.78f)
                    {trial?.Record(Proposal.TooSmall);pos+=12;continue;}
                    float travel=pos+width*.5f;
                    var edge=road.At(travel).Offset(span.Side*offset);
                    var site=new LotSite(road,travel,span.Side,edge,city==null?0:DistanceSquared(city.Label,edge));
                    if(!face.Contains(edge)||city!=null&&!city.Contains(edge))trial?.Record(Proposal.Unavailable);
                    else if(FitParcel(site,city,"standard_detached",width,depth,template.footprint_m2,template.stories,
                            .68f,.68f,wet,layout.Near(site,width,depth),out var home,null,trial?.Setback(edge))&&
                        AcceptLot(layout,site,home,wet))
                    {trial?.Record(Proposal.Accepted);pos+=width;continue;}
                    else trial?.Record(Proposal.FailedFit);
                    pos+=Math.Max(8,width*.35f);
                }
            }

            static float BalancedWidth(float length,float target)=>
                length/Math.Max(1,Mathf.RoundToInt(length/target));
        }

        // Reserve a continuous strip between the two street lots first. Fit
        // all three houses and driveways before accepting any of the cuts.
        bool RearGroup(BlockLayout layout,RoadBlocks.Edge span,JurisdictionMap.Area city,
            float start,float width,float depth,Vector2 range,Func<MapPoint,bool> wet)
        {
            float neck=Mathf.Clamp(width*.22f,14,21);
            var road=span.Street;
            var template=TownGrowthRules.Current.parcel_templates.standard_detached;
            int count=layout.Lots.Count;
            float frontWidth=(width-neck)*.5f;
            float frontDepth=Math.Min(depth-32,width*depth/(3*frontWidth));
            if(frontDepth<26||frontDepth*frontWidth<range.x*.85f)return false;
            var site=Site(start+width*.5f);
            if(!Fit(site,width,depth,out var whole))return false;
            var shape=Paths(whole.parcel.boundary);
            for(int side=0;side<2;side++)
            {
                var front=Site(start+frontWidth*.5f+side*(width-frontWidth));
                if(!Fit(front,frontWidth,frontDepth,out var home)||!AcceptLot(layout,front,home,wet))
                {layout.Rollback(count);return false;}
            }

            var cuts=layout.Neighbors(Bounds(shape).Expanded(.05));
            var clear=Clipper.InflatePaths(cuts,2,JoinType.Miter,EndType.Polygon);
            var entrance=road.At(site.Travel);
            var door=entrance.Offset(span.Side*(FrontOffset(road)+.32f));
            foreach(var piece in Parts(ClipType.Difference,shape,clear))
            {
                double size=Acres(piece)*SquareMetresPerAcre;
                if(size<range.x*.85||size>range.y*1.02||!Contains(piece,door)||piece.Count>12||
                    piece.Exists(r=>r.Count>260))continue;
                int seed=(int)(SiteSeed(site.Edge)%(uint)RanchCatalog.Count);
                for(int i=0;i<RanchCatalog.Count;i++)
                {
                    int id=(seed+i)%RanchCatalog.Count+1;
                    var ranch=RanchCatalog.Get(id);
                    if(id>=35&&size>=.4*SquareMetresPerAcre)continue; // Same mobile-home acreage cutoff as RanchCatalog.
                    if(ranch.DriveWidth<=0||ranch.Width+RanchCatalog.SideClearance>neck||
                        Math.Abs(ranch.DriveX)+ranch.DriveWidth*.5f>neck*.5f-.5f)continue;
                    float setback=frontDepth+(layout.Trial==null?RanchCatalog.Setback(depth-frontDepth):
                        Math.Min(layout.Trial.Setback(site.Edge),Math.Max(0,depth-frontDepth-ranch.Depth-.5f)));
                    var center=entrance.Offset(span.Side*(FrontOffset(road)+setback+ranch.Depth*.5f));
                    if(!ContainsHouse(piece,center,entrance.Direction,ranch))continue;
                    var rear=whole;
                    rear.x=center.X;rear.z=center.Z;
                    var parcel=rear.parcel;
                    parcel.frontage=neck;
                    parcel.buildingWidth=ranch.Width;parcel.buildingDepth=ranch.Depth;
                    parcel.ranchId=id;parcel.stories=ranch.Stories;
                    parcel.boundary=Rings(piece);
                    if(!ValidatePrepared(site,rear,wet)||!LandAccess.ClearDriveway(map,center,entrance.Point,road.Profile.HalfWidth,wet))
                        break;
                    if(AcceptLot(layout,site,rear,wet))return true;
                    break;
                }
            }
            layout.Rollback(count);
            return false;

            LotSite Site(float travel)
            {
                var edge=road.At(travel).Offset(span.Side*FrontOffset(road));
                return new LotSite(road,travel,span.Side,edge,city==null?0:DistanceSquared(city.Label,edge));
            }
            bool Fit(LotSite at,float w,float d,out TownHome home)
            {
                home=default;
                return layout.Face.Contains(at.Edge)&&(city==null||city.Contains(at.Edge))&&
                    FitParcel(at,city,"standard_detached",w,d,template.footprint_m2,template.stories,
                        .84f,.84f,wet,layout.Near(at,w,d),out home,null,layout.Trial?.Setback(at.Edge));
            }
        }

        // Land between rows and corner wedges may be given only to a
        // touching proposal. Bound each transfer by the local acreage band.
        // A detached component can never silently become part of a parcel.
        IEnumerable<byte> Redistribute(BlockLayout layout,Func<MapPoint,bool> wet)
        {
            for(int i=0;i<layout.Lots.Count;i++)
            {
                yield return 0;
                var (site,home)=layout.Lots[i];
                var city=map.Jurisdictions.CityAt(site.Edge);
                if(city==null&&layout.Trial==null)continue;
                double limit=(layout.Trial?.Range(city,site.Edge)??AcreRange(city.SettlementPhase(site.Edge))).y;
                var original=layout.Shapes[i];
                double before=Acres(original);
                if(before+.001>=limit)continue;
                double reach=Math.Min(90,Math.Sqrt(before*SquareMetresPerAcre)*.42);
                var box=layout.Boxes[i].Expanded(reach+1);
                var blockers=layout.Neighbors(box,i);
                CollectSiteBlockers(box,blockers);
                map.Farms.CollectTownBlockers(box,blockers);
                var available=Clipper.Intersect(layout.Face.Land,Box(box),FillRule.NonZero);
                if(blockers.Count>0)available=Clipper.Difference(available,blockers,FillRule.NonZero);
                if(Acres(available)<=before+.0001)continue;
                for(int attempt=0;attempt<4;attempt++,reach*=.5)
                {
                    var expanded=Clipper.InflatePaths(original,reach*Units,JoinType.Miter,EndType.Polygon);
                    var parts=Parts(ClipType.Intersection,expanded,available);
                    var shape=parts.Find(p=>Contains(p,home.Point));
                    if(shape==null)break;
                    double area=Acres(shape);
                    if(area<=before+.0001)break;
                    if(area>limit||shape.Count>12||shape.Exists(r=>r.Count>260)||
                        Math.Abs(Clipper.Area(Clipper.Difference(original,shape,FillRule.NonZero)))>.5||
                        Intersects(shape,blockers)||city!=null&&!Inside(shape[0],city)||!ParcelBoundaryClear(shape)||
                        !DryParcel(shape,map.GroundHeight(home.Point),wet))continue;
                    home.parcel.boundary=Rings(shape);
                    layout.Area+=area-before;
                    layout.Shapes[i]=shape;
                    layout.Boxes[i]=Bounds(shape);
                    break;
                }
            }

            static bool Inside(Path64 ring,JurisdictionMap.Area city)
            {
                MapPoint previous=new(ring[^1].X/Units,ring[^1].Y/Units);
                foreach(var p in ring)
                {
                    var next=new MapPoint(p.X/Units,p.Y/Units);
                    if(!city.ContainsSegment(previous,next))return false;
                    previous=next;
                }
                return true;
            }
        }
    }
}
