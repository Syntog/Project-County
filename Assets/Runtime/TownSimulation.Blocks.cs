using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using static ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // Planning policy. Phase is continuous, including at each research anchor.
        const float LotVariation=.09f;
        internal static Vector2 AcreRange(float phase)
        {
            var dense=new Vector2(.2f,1);var suburban=new Vector2(1,2);
            var edge=new Vector2(4,6);var rural=new Vector2(8,12);
            float t=3*Mathf.Clamp01(phase);
            return t<1?Vector2.Lerp(dense,suburban,t):
                t<2?Vector2.Lerp(suburban,edge,t-1):Vector2.Lerp(edge,rural,t-2);
        }

        internal sealed class Block
        {
            internal RoadBlocks.Face Face;
            internal readonly List<(LotSite site,TownHome home)> Lots=new();
            internal readonly List<(double time,string reason)> History=new();
            internal IEnumerator<byte> Survey;
            internal bool Ready;
#if COUNTY_ROAD_PLANNER
            internal float LabDensity;
            internal int LabSales;
            internal double LabSoldArea;
#endif
            internal string Reason="Initial plan";
            internal int Revision;

            internal void Invalidate(string reason)
            {
                Survey?.Dispose();Survey=null;Ready=false;Lots.Clear();Reason=reason;Revision++;
            }
        }

        internal readonly List<Block> Blocks=new();
        internal RoadBlocks Network {get;private set;}=new();
        int tracedRevision=-1;
        IEnumerator<byte> tracing;
        internal bool CurrentBlocks=>tracedRevision==map.Roads.Revision&&tracing==null;
        internal double PlanTime=>currentTime;

        internal void WatchBlocks()
        {
            map.Roads.Reset+=()=>{
                tracing?.Dispose();tracing=null;tracedRevision=-1;Blocks.Clear();Network=new();
            };
            map.Farms.LandChanged+=area=>LandEdit(area,"Farm boundary");
#if COUNTY_ROAD_PLANNER
            map.Changed+=area=>{if(tracedRevision==map.Roads.Revision)LandEdit(area,"Land edited");};
            map.Roads.Changed+=LabRoadChange;
#else
            map.Changed+=area=>LandEdit(area,"Land edited");
#endif
            // The area's first survey may have run before a settlement was
            // founded. The catalog is rebuilt by TerrainMap after this handler.
            Changed+=town=>{
                var city=town.Limits;
                if(map.Jurisdictions.Find(city.Id)!=null)return;
                var box=new FarmBounds(city.minX,city.minZ,city.maxX,city.maxZ);
                foreach(var b in Blocks)if(b.Face.Box.Overlaps(box))b.Invalidate("City founded");
            };
            ParcelSurfaceChanged+=bounds=>{
                foreach(var b in Blocks)
                    if(b.Face.Box.Overlaps(bounds))
                    {
                        // A household occupying its own reserved lot does not move
                        // anyone else's fences. External placement requires a refit.
                        int i=b.Lots.FindIndex(l=>bounds.Contains(l.home.Point)&&Bounds(Paths(l.home.parcel.boundary)).Equals(bounds));
                        if(i>=0&&b.Ready){b.Lots.RemoveAt(i);b.Revision++;}
#if COUNTY_ROAD_PLANNER
                        else if((b.Survey!=null||b.Ready)&&Intersects(b.Face.Land,labSaleShape??Box(bounds)))b.Invalidate("Property changed");
#else
                        else b.Invalidate("Property changed");
#endif
                    }
            };
            void LandEdit(TerrainMap.SampleArea a,string reason)
            {
                var box=new FarmBounds(a.MinX*TerrainMap.Spacing,a.MinZ*TerrainMap.Spacing,
                    a.MaxX*TerrainMap.Spacing,a.MaxZ*TerrainMap.Spacing);
                foreach(var b in Blocks)if(b.Face.Box.Overlaps(box))
                    b.Invalidate(tracedRevision==map.Roads.Revision?reason:"Road edited");
            }
        }

        // The HUD and growth scheduler advance the same incremental survey.
        // A toggle never owns a reservation or changes a placement decision.
        internal bool StepNetwork()
        {
            if(tracedRevision!=map.Roads.Revision)
            {
                tracing?.Dispose();
                tracedRevision=map.Roads.Revision;
                Network=new RoadBlocks();
#if COUNTY_ROAD_PLANNER
                if(Blocks.Count>0)Network.Prepare(Blocks,roadEdits);
                roadEdits.Clear();
#endif
                tracing=Network.Trace(map.Roads).GetEnumerator();
            }
            if(tracing==null)return true;
            if(tracing.MoveNext())return false;
            tracing.Dispose();tracing=null;
            var previous=new Dictionary<uint,Block>();
            foreach(var b in Blocks)previous[b.Face.Key]=b;
            var fresh=new List<Block>();
            var retained=new HashSet<Clipper2Lib.Paths64>();
            foreach(var face in Network.Faces)retained.Add(face.Land);
            foreach(var f in Network.Faces)
            {
                if(!previous.TryGetValue(f.Key,out var b))
                {
                    b=new Block();
                    foreach(var parent in Blocks)
                    {
                        if(retained.Contains(parent.Face.Land)||!parent.Face.Box.Overlaps(f.Box)||!FarmPlotGeometry.Overlaps(parent.Face.Land,f.Land))continue;
                        b.History.AddRange(parent.History);b.Reason="Road split or merge";break;
                    }
                }
                b.Face=f;
                fresh.Add(b);
            }
            foreach(var b in Blocks)
                if(b.Survey!=null&&!fresh.Contains(b))b.Survey.Dispose();
            Blocks.Clear();Blocks.AddRange(fresh);
            return true;
        }

        internal bool StepPlan(Block b,Func<MapPoint,bool> wet)
        {
            if(b.Ready)return true;
#if COUNTY_ROAD_PLANNER
            b.Survey??=(planningReleasedLots?PlanReleasedBlock(b,wet):PlanLots(b,wet)).GetEnumerator();
#else
            b.Survey??=PlanLots(b,wet).GetEnumerator();
#endif
            if(b.Survey.MoveNext())return false;
            b.Survey.Dispose();b.Survey=null;
            b.Ready=true;b.Revision++;
#if COUNTY_ROAD_PLANNER
            b.LabDensity=map.Jurisdictions.CityAt(b.Face.Box.Center)?.SettlementPhase(b.Face.Box.Center)??0;
#endif
            b.History.Insert(0,(currentTime,b.Reason));
            if(b.History.Count>12)b.History.RemoveAt(12);
            return true;
        }

        // Keep the original street-by-street fit as a candidate. It works
        // especially well on small blocks with short opposing rows.
        IEnumerable<byte> FrontageLayout(RoadBlocks.Face face,BlockLayout layout,Func<MapPoint,bool> wet)
        {
            foreach(var span in layout.Spans)
            {
                var path=span.Street;
                float margin=FrontOffset(path)+.1f;
                float start=Math.Min(span.From,span.To)+margin;
                float end=Math.Max(span.From,span.To)-margin;
                for(float pos=start;pos+15<end;)
                {
                    yield return 0;
                    var probe=path.At(pos+Math.Min(13,(end-pos)*.5f)).Offset(span.Side*margin);
                    var city=map.Jurisdictions.CityAt(probe);
                    if(city==null){pos+=20;continue;}
                    float phase=city.SettlementPhase(probe);
                    var sizes=AcreRange(phase);
                    float target=Mathf.Lerp(sizes.x,sizes.y,.12f+.38f*Mathf.Clamp01(phase*3));
                    float variation=1+LotVariation*(2*Roll(face.Key^SiteSeed(probe))-1);
                    float area=target*SquareMetresPerAcre*variation;
                    float width=Mathf.Sqrt(area/1.55f);
                    float remaining=end-pos;
                    if(remaining<width*.76f)break;
                    if(remaining<width*1.55f)width=remaining;
                    else if(remaining<width*2.5f)width=remaining*.5f;
                    float travel=pos+width*.5f;
                    var at=path.At(travel);
                    var edge=at.Offset(span.Side*FrontOffset(path));
                    if(!city.Contains(edge)||!face.Contains(edge)){pos+=width*.5f;continue;}
                    var inward=new Vector2(-at.Direction.y,at.Direction.x)*span.Side;
                    float reach=(float)NextBoundary(face.Land,edge,at.Direction,inward,10000);
                    float depth=area/width;
                    // Split modest blocks at the common rear line, including shallow
                    // two-row blocks. Absorb spare depth only within the local size band.
                    float half=reach*.5f;
                    if(half>=depth*.56f&&half<=depth*1.85f&&half*width<=sizes.y*SquareMetresPerAcre&&
                        half*width>=sizes.x*SquareMetresPerAcre*.80f)depth=half;
                    else if(reach<depth*1.3f)depth=reach;
                    var site=new LotSite(path,travel,span.Side,edge,DistanceSquared(city.Label,edge));
                    var template=TownGrowthRules.Current.parcel_templates.standard_detached;
                    if(depth>=14&&depth*width>=sizes.x*SquareMetresPerAcre*.8f&&
                        FitParcel(site,city,"standard_detached",width,depth,template.footprint_m2,template.stories,
                            .75f,.75f,wet,layout.Near(site,width,depth),out var home,null)&&AcceptLot(layout,site,home,wet))
                    {
                        pos+=width;continue;
                    }
                    pos+=Math.Max(7,width*.32f);
                }
            }
        }

        IEnumerable<byte> PlannedFrontage(GrowthReview work,Func<MapPoint,bool> wet,FrontageChoice choice)
        {
            var town=work.Town;
            while(!StepNetwork())yield return 0;
            var revision=tracedRevision;
            var nearby=map.IsProcedural?new List<(LotSite site,TownHome home)>(HousingShortlist):null;
            // Other cities can finish rebuilding the graph while this review yields.
            foreach(var b in Blocks.ToArray())
            {
                if(revision!=map.Roads.Revision){choice.Site=null;yield break;}
                var box=b.Face.Box;
                if(box.Right<town.Limits.minX||box.Left>town.Limits.maxX||
                    box.Top<town.Limits.minZ||box.Bottom>town.Limits.maxZ)continue;
                while(!StepPlan(b,wet))
                {
                    yield return 0;
                    if(revision!=map.Roads.Revision){choice.Site=null;yield break;}
                }
                int plan=b.Revision;
                for(int i=0;i<b.Lots.Count;i++)
                {
                    // Yield even when a large block has no attractive sites.
                    if(i>0&&i%8==0)
                    {
                        yield return 0;
                        if(revision!=map.Roads.Revision){choice.Site=null;yield break;}
                        if(plan!=b.Revision)break;
                    }
                    var lot=b.Lots[i];
                    if(work.Skipped(lot.site)||!town.Limits.Contains(lot.home.Point)||town.InConstruction(lot.home.Point))continue;
                    // A planned block can lie inside the limits yet have no route
                    // to the employer. Rank a local copy, leaving the plan reusable.
                    if(town.EconomicGrowth)
                    {
                        var site=lot.site;
                        double pull=Appeal(town.Employers,site.Edge,site.Road.Road.id);
                        if(pull<1)continue;
                        lot.site=new LotSite(site.Road,site.Travel,site.Side,site.Edge,
                            DistanceSquared(town.Center,site.Edge)*.001-pull*1000,(float)pull);
                    }
                    if(choice.Site.HasValue&&choice.Cost<=lot.site.Score-NeighborBonus)continue;
                    if(nearby!=null)
                    {
                        // Retain the highest-ranked viable lots. Keep the expensive
                        // checks within the same frame budget as road frontage.
                        if(nearby.Count==HousingShortlist&&CompareSites(lot.site,nearby[^1].site)>=0)continue;
                        yield return 0;
                        if(revision!=map.Roads.Revision)yield break;
                        if(plan!=b.Revision)break;
                        if(!ValidatePrepared(lot.site,lot.home,wet,out string problem))
                        {work.Report.RejectLot(lot.site,"block",problem);continue;}
                        int rank=0;
                        while(rank<nearby.Count&&CompareSites(nearby[rank].site,lot.site)<=0)rank++;
                        if(nearby.Count==HousingShortlist)nearby.RemoveAt(HousingShortlist-1);
                        nearby.Insert(rank,lot);
                        continue;
                    }
                    if(!ValidatePrepared(lot.site,lot.home,wet,out string issue))
                    {work.Report.RejectLot(lot.site,"block",issue);continue;}
                    ConsiderHousing(choice,lot.site,lot.home,town.Homes.Count,work.Report);
                }
            }
            if(nearby==null)yield break;
            foreach(var lot in nearby)
            {
                yield return 0;
                if(revision!=map.Roads.Revision){choice.Site=null;yield break;}
                ConsiderHousing(choice,lot.site,lot.home,town.Homes.Count,work.Report);
            }
        }
    }
}
