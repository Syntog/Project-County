using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using Lab=RoadLab.Tuning;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    Paths64 labSaleShape;

    // In this mode the city grows by recording a whole plat first. There
    // is no free-frontage, developer-title or upgrade pass beside this one.
    IEnumerable<byte> GrowPlanned(GrowthReview work,Func<MapPoint,bool> wet)
    {
        var t=work.Town;
        var report=work.Report;
        var city=t.Development;
        int turn=city.review=t.LastDecision.review+1;
        LabPlanStop=null;
        report.households=t.HouseholdCount;report.streetHouseholds=t.StreetHouseholds;
        int waiting=report.unmetHouseholds=Unmet(t);
        report.sustainedDemand=waiting>=Lab.I("surge");
        if(waiting<=0)
        {
            Decide(t,"Waited","Local housing demand met");
            yield break;
        }
        var built=new List<int>();
        var released=new List<int>();
        foreach(var q in tracts)
        {
            if(q.Ready||q.Hold!=null)continue;
            for(int i=0;i<Lab.I("planCrews")&&q.RoadsLeft>0;i++)
                if(!BuildPlanned(work,q,built,wet))break;
            if(q.RoadsLeft!=0)continue;
            if(!Connected(q))
            {
                q.Hold="The neighborhood does not reach the city access road.";
                continue;
            }
            q.Released=turn;
            if(Lab.County)IntegrateAccess(q);
            q.District.status="Open for housing";
            released.Add(q.Id);
            report.subdivisionsOpened++;
        }
        if(Lab.County&&RuralEnabled)
        {
            if(ruralVisited.Count==0)BeginCountyAccess(work,built);
            else GrowCountry(work,wet,turn,built);
        }
        report.independentRoadIds=city.openedRoads=built.ToArray();
        report.independentStreets=built.Count;
        report.streetConsidered=true;
        report.streetAttempted=built.Count>0;
        if(built.Count>0)city.lastRoad=turn;
        SurveyReleased(wet,t.LabBudget*Lab.I("homesPerFront"));
        int unfilled=0,active=0,committed=0;
        foreach(var q in tracts)
        {
            if(q.Hold!=null)continue;
            var d=q.District;
            int estimate=q.Ready&&q.Pending==0?q.Vacant:Math.Max(q.Vacant,q.Yield-d.homes);
            d.available=q.Vacant;
            d.committed=Math.Max(0,estimate-q.Vacant);
            d.pressure=Math.Min(waiting,estimate);
            committed+=d.committed;
            unfilled+=estimate;
            if(!q.Ready||q.Pending>0||q.Vacant>0)active++;
        }
        // Reserve only enough supply to serve demand. The growth controls
        // set the number of simultaneous areas, never a city-wide perimeter.
        Tract fresh=null;
        if(Lab.County)ReconsiderSites(turn);
        if(Lab.County&&ruralStalls>=80&&Lab.I("ruralShare")==100&&Unmet(t)>0)
            LabPlanStop="No rural site met the ownership, acreage and driveway rules in 80 attempts. Try a smaller lot or different access settings.";
        int suburbanNeed=Lab.County?Unmet(t)-(ruralStalls>=80?0:RuralGoal-LabRuralHomes):waiting;
        if(LabPlanStop==null&&active<t.LabBudget&&unfilled<suburbanNeed&&frontier.Count!=0)
        {
            report.districtSurveys++;
            fresh=ChooseTract(work,turn,wet);
            if(fresh!=null)
            {
                // A retired road can merge two faces. Drop stale lot offers
                // before allowing sales in adjoining released neighborhoods.
                if(fresh.Retired.Count>0)SurveyReleased(wet,t.LabBudget*Lab.I("homesPerFront"));
                report.permitsIssued++;
                committed+=fresh.Yield;
                fresh.District.pressure=fresh.District.committed=fresh.Yield;
            }
        }
        city.forecast=waiting;
        city.committed=committed;
        SellReleased(work,turn,wet);
        // If a live validation or a sale changed any remaining outline,
        // reflect all affected titles in this review's supply and export.
        CountReleasedLots();
        city.available=tracts.Sum(q=>q.Vacant);
        city.remaining=Unmet(t);
        if(t.LabAdded>0)city.lastHome=turn;
        var blocked=tracts.FirstOrDefault(q=>q.Hold!=null);
        if(LabPlanStop==null&&city.remaining>0&&fresh==null&&city.available==0&&
            tracts.All(q=>q.Ready?q.Pending==0:q.Hold!=null)&&
            !frontier.Any(site=>Lab.FlowPlans?FlowReady(site):
                site.Sides.All(s=>!planEdges.TryGetValue(s,out var owner)||owner.Opened>=owner.Framework))&&
            (!Lab.County||((suburbanNeed<=0||!FindAlternative())&&(ruralStalls>=80||LabRuralHomes>=RuralGoal))))
            LabPlanStop="No site can complete a road plan. "+(blocked?.Hold??lastSiteFailure??"No connected approach").TrimEnd('.')+
                ". Try different spacing, grade or neighborhood settings.";
        report.development=report.streetDecision=string.Join("  ·  ",new[]{
            fresh!=null?$"Reserved {fresh.District.acres:N0} ac for neighborhood {fresh.Id}":null,
            fresh?.Retired.Count>0?"Removed unused rural roads "+string.Join(", ",fresh.Retired.Select(id=>"#"+id)):null,
            built.Count==1?"1 road opened":built.Count>1?$"{built.Count} roads opened":null,
            released.Count>0?"Released "+string.Join(", ",released.Select(n=>"#"+n)):null,
            blocked!=null?$"#{blocked.Id} held · {blocked.Hold}":null
        }.Where(v=>v!=null));
        work.Grew=t.LabAdded>0||built.Count>0||fresh!=null||released.Count>0;
        string action=LabPlanStop!=null?"No feasible neighborhood":t.LabAdded>0?"Built home":released.Count>0?"Released for homes":
            fresh!=null?"Reserved land":built.Count>0?"Opened street":tracts.Count==0?"Checking other sites":"Surveying blocks";
        string reason=LabPlanStop??(t.LabAdded>0?t.LabSales.Keys.Any(id=>id<0)?
                $"{t.LabSales.Where(p=>p.Key<0).Sum(p=>p.Value)} rural and {t.LabSales.Where(p=>p.Key>0).Sum(p=>p.Value)} suburban homes":
                $"Building in {t.LabSales.Count} released neighborhood"+(t.LabSales.Count==1?"":"s"):
            released.Count>0?"Every planned road is connected. Homebuilding can start next review.":
            fresh!=null||built.Count>0?"Housing is on hold inside unfinished neighborhoods.":
            blocked?.Hold??lastSiteFailure??"Checking lot dimensions and driveway access.");
        // Record just one review even when several street crews and housing
        // crews finish together. Sales were indexed at their actual addresses.
        t.LastDecision=new TownGrowthDecision{townId=t.Id,review=turn,action=action,reason=reason,
            homeIndex=t.LabAdded>0?t.homes.Count-1:-1,roadId=built.FirstOrDefault(),blockRoads=built.ToArray()};
    }

    bool BuildPlanned(GrowthReview work,Tract q,List<int> built,Func<MapPoint,bool> wet)
    {
        var line=q.Lines[q.Opened];
        // The next neighborhood may still be paving the receiving street.
        // Only later plans can depend on earlier ones, so no circular waits.
        if(q.Passages.TryGetValue(line,out var passage)&&passage.Landing.builtId==0)return false;
        var request=line.Request;
        var t=work.Town;
        var report=work.Report;
        string stage=$"Neighborhood {q.Id} construction";
        // Rebind actual road IDs after crews in other areas have opened
        // their streets. A different snap must never count as completion.
        if(!TryStreet(request,t.Limits,wet,out var p,map.Roads,diagnostic:report,labStage:stage))
        {
            q.Hold=report.lastRouteFailure??"Road permit failed";
            return false;
        }
        var r=p.Road;
        if(r.startRoadId<=0||DistanceSquared(line.Start,r.Start)>.25||
            DistanceSquared(line.End,r.End)>.25||!FitsJunctions(p))
        {
            q.Hold="The approved junction changed";
            report.Reject(request,q.Hold,p);
            return false;
        }
        r.id=map.Roads.NextId;
        if(!map.Roads.Add(r))throw new InvalidOperationException("Could not register an approved neighborhood road.");
        t.roads.Add(r.id);
        if(r.type==RoadType.Arterial)report.arterialsOpened++;
        line.builtId=r.id;
        if(q.Grants.Remove(line,out var grants))foreach(var g in grants)PayStrip(g,r.id);
        q.SurveyRecords.Remove(line);
        q.SurveyStrips.Remove(line);
        if(passage!=null)crossings.Remove(passage);

        built.Add(r.id);
        q.Opened++;
        q.District.status="Road construction";
        return true;
    }

    bool Connected(Tract q)
    {
        var net=map.Roads;
        int group=net.ComponentId(grid.Access);
        bool Has(int id)=>id>0&&net.Roads.TryGetValue(id,out var p)&&net.ComponentId(p)==group;
        return group>0&&q.Opened==q.Lines.Count&&q.Shared.All(Has)&&q.Lines.All(l=>Has(l.builtId));
    }

    // A partially enclosed block inside a reservation is visible, but
    // cannot generate a single sellable title. A finished neighbor may
    // continue to subdivide and build independently.
    void SurveyReleased(Func<MapPoint,bool> wet,int demand)
    {
        LabTraceBlocks();
        if(ownerRevision!=map.Roads.Revision||ownerPlans!=tracts.Count||ownerReleases!=tracts.Count(q=>q.Ready))
        {
            ownerRevision=map.Roads.Revision;
            int released=tracts.Count(q=>q.Ready);
            var reusable=ownerPlans==tracts.Count&&ownerReleases==released?sharedOwners:null;
            ownerPlans=tracts.Count;ownerReleases=released;
            sharedOwners=new();
            var earlier=blockOwners;
            var unchanged=enclosedLand;
            blockOwners=new();
            enclosedLand=new();
            foreach(var q in tracts)q.Blocks.Clear();
            foreach(var b in Blocks)
            {
                // Unchanged faces retain the same polygon reference. A face
                // already proved wholly inside one plat can keep its owner.
                // Recheck shared land when a plat is added or released.
                var land=b.Face.Land;
                if(!unchanged.TryGetValue(land,out var q)&&reusable?.ContainsKey(land)!=true)
                {
                    var center=b.Face.Box.Center;
                    q=tracts.Find(x=>x.District.Contains(center));
                    if(q!=null&&Land.Acres(Clipper.Difference(land,q.District.Shape,FillRule.NonZero))>.001)q=null;
                }
                earlier.TryGetValue(b,out var prior);
                Tract[] owners;
                if(q!=null)
                {
                    enclosedLand[land]=q;
                    if(!q.Ready)continue;
                    owners=prior is {Length:1}&&prior[0]==q?prior:[q];
                }
                else if(Lab.FlowPlans)
                {
                    // Two streets can enclose a block spanning a reservation
                    // line. Only its released pieces can create lots. Refit
                    // vacant ground when another part of that block opens.
                    if(reusable==null||!reusable.TryGetValue(land,out owners))
                        owners=tracts.Where(x=>x.Ready&&x.District.Bounds.Overlaps(b.Face.Box)&&
                            Land.Overlaps(land,x.District.Shape)).ToArray();
                    sharedOwners[land]=owners;
                    if(owners.Length==0)continue;
                }
                else continue;
                if(prior==null||prior!=owners&&!prior.SequenceEqual(owners))
                    b.Invalidate("Additional neighborhood released");
                foreach(var owner in owners)owner.Blocks.Add(b);
                blockOwners[b]=owners;
            }
        }
        int budget=Lab.FlowPlans?Math.Clamp(demand*15,75,100):100,passed=0;
        if(Lab.BetterBlocks&&tracts.Count>0&&tracts.All(x=>x.Vacant==0))budget*=3;
        while(budget>0&&passed<Blocks.Count)
        {
            if(surveyCursor>=Blocks.Count)surveyCursor=0;
            var block=Blocks[surveyCursor++];
            if(block.Ready||!blockOwners.ContainsKey(block)){passed++;continue;}
            passed=0;
            int slice=Math.Min(40,budget);
            while(slice-->0)
            {
                budget--;
                if(!StepReleasedPlan(block,wet))continue;
                LabCompletedLayouts++;
                break;
            }
        }
        CountReleasedLots();
    }

    void CountReleasedLots()
    {
        foreach(var q in tracts){q.Vacant=0;q.Pending=0;}
        foreach(var (b,owners) in blockOwners)
        {
            if(!b.Ready){foreach(var owner in owners)owner.Pending++;continue;}
            if(owners.Length==1)owners[0].Vacant+=b.Lots.Count;
            else foreach(var (_,home) in b.Lots)tracts[home.parcel.LabTract-1].Vacant++;
        }
        foreach(var q in tracts)q.District.available=q.Vacant;
    }

    IEnumerable<byte> PlanReleasedBlock(Block block,Func<MapPoint,bool> wet)
    {
        if(!blockOwners.TryGetValue(block,out var owners))yield break;
        var prepared=new List<(LotSite site,TownHome home)>();
        foreach(var owner in owners)
        {
            var face=block.Face;
            if(Lab.FlowPlans&&!enclosedLand.ContainsKey(face.Land))
            {
                // Keep centimeter rounding of a diagonal property line from
                // sliding a shared title into the next neighborhood.
                var inset=Clipper.InflatePaths(owner.District.Shape,-.05*Land.Units,JoinType.Miter,EndType.Polygon);
                var within=Clipper.Intersect(face.Land,inset,FillRule.NonZero);
                double acres=Land.Acres(within);
                if(acres<.2)continue;
                if(acres<face.Area-.00001)
                    face=new RoadBlocks.Face{Key=face.Key,Land=within,Box=Land.Bounds(within),Area=acres,Edges=face.Edges};
            }
            if(owner.Excluded.Count!=0)
            {
                var allowed=Clipper.Difference(face.Land,owner.Excluded,FillRule.NonZero);
                double acres=Land.Acres(allowed);
                if(acres<.2)continue;
                face=new RoadBlocks.Face{Key=face.Key,Land=allowed,Box=Land.Bounds(allowed),Area=acres,Edges=face.Edges};
            }
            foreach(var step in LayoutReleasedLand(owner,face,wet,prepared))yield return step;
        }
        // Publish the entire survey together. A cancelled refit never
        // exposes half a shared block to the housing crews.
        block.Lots.AddRange(prepared);
    }

    IEnumerable<byte> LayoutReleasedLand(Tract owner,RoadBlocks.Face face,Func<MapPoint,bool> wet,
        List<(LotSite site,TownHome home)> prepared)
    {
        if(face.Area<.2)yield break;
        if(Lab.BetterBlocks&&face.Edges.Count>24)
        {
            // Shared faces can extend across many miles of countryside.
            // Only frontage close enough to serve this released slice counts.
            var box=face.Box.Expanded(45);
            var edges=face.Edges.FindAll(e=>box.Overlaps(e.Street.LabCorridorBounds));
            if(edges.Count==0)yield break;
            if(edges.Count!=face.Edges.Count)
                face=new RoadBlocks.Face{Key=face.Key,Land=face.Land,Box=face.Box,Area=face.Area,Edges=edges};
        }
        var open=VacantLand(face);
        var settings=new BlockLabSettings{autoAcres=false,acres=owner.District.lotAcres,
            seed=RoadSeed,variation=.28f,setback=28,setbackVariation=.32f,rearChance=Lab.BetterBlocks?Lab.Fraction("rearChance"):.15f,
            excludedRoads=face.Edges.Where(e=>e.Street.Road.type==RoadType.Arterial)
                .Select(e=>e.Street.Road.id).Distinct().ToArray()};
        var trial=new LabTrial(settings,new BlockLabDiagnostics(),face.Key);
        var layout=new BlockLayout(face,trial);
        // First choice of frontage goes to the quieter streets. Never
        // introduce a private driveway on an arterial to fill a corner.
        var order=layout.Spans.OrderBy(e=>Major(Role(e.Street))).ToArray();
        layout.Spans.Clear();layout.Spans.AddRange(order);
        foreach(byte step in CoordinatedRows(layout,open,wet))yield return step;
        if(Lab.BetterBlocks&&Land.Acres(open)>layout.Area/Lab.Fraction("fillGoal"))
        {
            var alt=new BlockLayout(face,trial);
            alt.Spans.Reverse();
            foreach(byte step in RecoverRows(alt,open,wet))yield return step;
            foreach(byte step in RecoverRows(layout,open,wet))yield return step;
            // Require buildable addresses as well as acreage. Giant yards
            // alone should never win a trial over a useful row of houses.
            double Score(BlockLayout row)=>.65*row.Lots.Count+.35*row.Area/settings.acres;
            if(Score(alt)>Score(layout))layout=alt;
        }
        if(Lab.BetterBlocks)settings.variation=Lab.Fraction("yardLimit");
        foreach(byte step in Redistribute(layout,wet))yield return step;
        foreach(byte step in CheckTitleEdges(layout,wet))yield return step;
        foreach(var (site,home) in layout.Lots)
        {
            if(!InsideTract(owner,home)||OnCrossing(home))continue;
            home.parcel.LabTract=owner.Id;
            prepared.Add((site,home));
        }
    }

    static bool InsideTract(Tract q,TownHome h)
    {
        if(!q.Ready||!q.District.Contains(h.Point))return false;
        if(Lab.FlowPlans)
        {
            var a=q.Corners[^1];
            foreach(var b in q.Corners)
            {
                foreach(var ring in h.parcel.boundary)
                foreach(var p in ring.points)
                    if((b.X-a.X)*(p.z-a.Z)-(b.Z-a.Z)*(p.x-a.X)<0)return false;
                a=b;
            }
        }
        var shape=Land.Paths(h.parcel.boundary);
        return Math.Abs(Clipper.Area(Clipper.Difference(shape,q.District.Shape,FillRule.NonZero)))<.5;
    }

    void SellReleased(GrowthReview work,int turn,Func<MapPoint,bool> wet)
    {
        var t=work.Town;
        int reserve=tracts.Any(q=>!q.Ready&&q.Hold==null)?1:0;
        if(Lab.County&&ruralStalls<80)reserve=Math.Max(reserve,RuralGoal-LabRuralHomes);
        var active=tracts.Where(q=>q.Ready&&q.Released<turn&&q.Vacant>0)
            .OrderBy(q=>q.LastSale).ThenBy(q=>q.Id).Take(t.LabBudget-t.LabSales.Count).ToArray();
        foreach(var q in active)t.LabAttempted.Add(q.Id);
        for(int row=0;row<Lab.I("homesPerFront");row++)
        foreach(var q in active)
        {
            if(Unmet(t)<=reserve)return;
            if(!SellOne(q))continue;
            t.LabSales[q.Id]=t.LabSales.GetValueOrDefault(q.Id)+1;
            if(q.FirstHome==0)q.FirstHome=turn;
            q.LastSale=turn;
        }

        bool SellOne(Tract q)
        {
            int tries=8;
            foreach(var b in q.Blocks)
            {
                if(!b.Ready)continue;
                while(b.Lots.Count>0&&tries-->0)
                {
                    int index=b.Lots.FindIndex(x=>x.home.parcel.LabTract==q.Id);
                    if(index<0){tries++;break;}
                    var (site,h)=b.Lots[index];
                    var parcel=h.parcel;
                    // A newly opened street from an adjoining neighborhood
                    // can create frontage on already released land. Wait a
                    // full review before using that new driveway as well.
                    if(Array.IndexOf(t.Development.openedRoads,parcel.roadId)>=0)break;
                    int units=Town.Units(h.type);
                    if(units>Unmet(t)-reserve)break;
                    if(!InsideTract(q,h)||parcel.LabTract!=q.Id||q.RoadsLeft!=0||q.Released>=turn)
                        throw new InvalidOperationException("Attempted to occupy a restricted neighborhood.");
                    // A player may have removed a connection since release.
                    // No new household may move onto a disconnected street.
                    if(!map.Roads.SameNetwork(grid.Access,site.Road)||OnCrossing(h))
                    {
                        b.Lots.RemoveAt(index);b.Revision++;q.Vacant--;
                        continue;
                    }
                    if(!ValidatePrepared(site,h,wet,out var reason))
                    {
                        work.Report.RejectLot(site,"Neighborhood title",reason,final:true);
                        b.Lots.RemoveAt(index);b.Revision++;q.Vacant--;
                        continue;
                    }
                    parcel.LabBlock=b.Face.Key;
                    parcel.LabBuilt=turn;
                    t.Add(h);
                    labSaleShape=Land.Paths(parcel.boundary);
                    int previous=b.Revision;
                    try
                    {
                        IndexHome(t,h);
                        if(b.Ready&&b.Revision==previous+1)
                        {
                            b.LabSales++;
                            b.LabSoldArea+=Land.Acres(labSaleShape);
                        }
                    }
                    finally{labSaleShape=null;}
                    LabBlockSale(h);
                    q.District.homes++;
                    q.District.households+=units;
                    q.Vacant--;
                    q.District.available=q.Vacant;
                    return true;
                }
            }
            return false;
        }
    }
}
