using System;
using System.Linq;
using System.Collections.Generic;
using Clipper2Lib;
using Lab=RoadLab.Tuning;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    sealed class Bank
    {
        internal Road Road;
        internal int Side,Attempt;
        internal double Next,Last;
        internal readonly Queue<double> Requests=new();
    }
    double Request(Bank bank,CountryRoad meta)
    {
        if(bank.Requests.Count>0)return bank.Requests.Dequeue();
        var road=bank.Road;
        double lo=Lab.D("ruralMin"),hi=Lab.D("ruralMax");
        double chance=Lab.Fraction("estateShare");
        int mode=Lab.I("sizeMix");
        if(mode==2&&chance>0&&chance<1)
        {
            double distance=Math.Clamp(SpanLength(road.Road.Start,countyTown.Center)/12000,0,1);
            double terrain=Math.Min(1,Math.Abs(map.GroundHeight(road.Road.Start)-map.GroundHeight(road.Road.End))/18);
            double regional=DistrictFor(meta.Site).Mix;
            double access=meta.Kind=="Shared lane"?-.5:meta.Kind=="County road"?.12:0;
            chance=Math.Clamp(chance*(1+Lab.Fraction("localMix")*(2*(regional-.5)+distance-.36+terrain*.35+access)),.01,.95);
        }
        // Lay out the most space-sensitive requests first on fresh frontage.
        var batch=new double[4];
        for(int i=0;i<batch.Length;i++)
        {
            double Roll(int n)=>grid.Noise(road.Road.id,bank.Attempt*bank.Side,1110+i*13+n);
            double size=mode==0?lo+(hi-lo)*Roll(1):Roll(1)<chance?
                10+40*Roll(2):Roll(3)<.68?1+2*Roll(2):3+7*Roll(2);
            if(mode==2&&bank.Last>0&&Roll(4)<Lab.Fraction("similarLots"))size=bank.Last*(.75+.5*Roll(5));
            batch[i]=Math.Clamp(size,lo,hi);
        }
        foreach(var n in batch.OrderByDescending(x=>x))bank.Requests.Enqueue(n);
        return bank.Requests.Dequeue();
    }
    void OfferBanks(Road path)
    {
        foreach(var side in new[]{-1,1})banks.Enqueue(new(){Road=path,Side=side,Next=30});
    }

    // A failed frontage advances along the bank. Houses are ordinary town
    // claims with live garage, slope, road access and occupancy checks.
    bool RuralSale(Bank bank,Func<MapPoint,bool> wet)
    {
        var road=bank.Road;
        int id=road.Road.id,side=bank.Side;
        var meta=countryRoads[id];
        if(platted.ContainsKey(meta.Site)){bank.Next=road.Length;return false;}
        int attempt=++bank.Attempt;
        double Draw(int n)=>grid.Noise(id,attempt*side,n+911);
        double min=Lab.D("ruralMin"),max=Lab.D("ruralMax");
        if(meta.Kind=="Shared lane"&&laneSales.GetValueOrDefault(id)>=Lab.I("laneHomes"))
        {bank.Next=road.Length;return false;}
        double target=Request(bank,meta);
        bool flag=target>2&&Draw(7)<Lab.Fraction("flags");
        double frontMin=Lab.D(flag?"flagFront":"ruralFront")*.3048;
        double width=Math.Max(frontMin+1,Math.Sqrt(target*4046.8564)*(.57+.38*Draw(4)));
        double start=bank.Next;
        bank.Next+=Math.Max(18,frontMin*.55);
        if(road.Length-start<frontMin+21){bank.Next=road.Length;return false;}
        width=Math.Min(width,road.Length-start-20);
        double travel=start+width*.5;
        if(road.Junctions.Any(j=>Math.Abs(j.Roads[road]-travel)<frontMin*.5+14))return false;
        var at=road.At((float)travel);
        double shoulder=meta.Kind=="Shared lane"?Math.Max(0,Lab.D("laneWidth")*.1524-road.LandHalfWidth):0;
        float offset=FrontOffset(road)+(float)shoulder;
        var entry=at.Offset(side*(offset+.45f));
        double neck=flag?Math.Min(width*.48,35):0;
        double reach=target*4046.8564224/width+neck*(1-(frontMin+1)/width);
        double maxDepth=Math.Min(width*Lab.D("lotAspect"),reach*1.65+8);
        if(maxDepth<reach*.8)return false;
        Paths64 Footprint(double depth)
        {
            if(!flag)return FrontStrip(road,side,start,start+width,depth,shoulder+.12);
            double half=(frontMin+1)*.5;
            var result=FrontStrip(road,side,travel-half,travel+half,Math.Min(depth,neck+.5),shoulder+.12);
            if(depth>neck)result.AddRange(FrontStrip(road,side,start,start+width,depth-neck,neck+shoulder+.12));
            return Clipper.Union(result,FillRule.NonZero);
        }
        var envelope=Footprint(maxDepth);
        var box=Land.Bounds(envelope);
        var candidates=InBox(box).Where(h=>!h.Released&&h.Available.Count>0).ToArray();
        var owner=candidates.FirstOrDefault(h=>h.Box.Contains(entry)&&Land.Contains(h.Available,entry));
        if(owner==null)return false;
        bool Agrees(Holding h)=>!h.Claimed(countyTurn)||h.WillSell(Pressure(h),countyTurn);
        if(!Agrees(owner))
        {
            RecordOffer(owner,Pressure(owner),"Rural lot","Declined");return false;
        }
        // Combine consenting titles first, then select only the connected
        // component at this entrance. No grants change until all tests pass.
        var owners=new HashSet<int>{owner.Holder};
        var sources=new List<Holding>{owner};
        var room=new Paths64(owner.Available);
        foreach(var h in candidates.Where(h=>h!=owner).OrderBy(h=>SpanLength(entry,h.Box.Center)))
        {
            if(!owners.Contains(h.Holder)&&owners.Count>=Lab.I("assembly")||!Intersects(envelope,h.Available)||!Agrees(h))continue;
            owners.Add(h.Holder);sources.Add(h);
            room.AddRange(h.Available);
        }
        if(sources.Count>1)room=Clipper.Union(room,FillRule.NonZero);
        var cut=new Paths64();
        foreach(var r in map.Roads.PathsNear(entry,width+maxDepth+45))
            if(r!=road)cut.AddRange(Land.Road(r));
        foreach(var corridor in reserves)if(corridor.Box.Overlaps(box))cut.AddRange(corridor.Strip);
        foreach(var link in plannedLinks.Values)if(link.Box.Overlaps(box))cut.AddRange(link.Strip);
        foreach(var q in tracts)
            if(q.District.Bounds.Overlaps(box))cut.AddRange(q.District.Shape);
        if(cut.Count>0)room=Clipper.Difference(room,Clipper.InflatePaths(cut,80,JoinType.Miter,EndType.Polygon),FillRule.NonZero);
        if(!Land.Contains(room,entry))return false;
        Paths64 Piece(double d)=>Land.Parts(ClipType.Intersection,Footprint(d),room).Find(p=>Land.Contains(p,entry));
        double tolerance=target*Lab.Fraction("sizeFlex")+.0009;
        var shape=Piece(Math.Min(reach,maxDepth));
        if(shape==null)return false;
        double size=Land.Acres(shape);
        if(size<min||size>max||Math.Abs(size-target)>tolerance||min==max)
        {
            if(size<target-tolerance)
            {
                var possible=Piece(maxDepth);
                if(possible==null||Land.Acres(possible)<target-tolerance)return false;
            }
            double lo=0,hi=maxDepth;
            for(int pass=0;pass<22;pass++)
            {
                double mid=(lo+hi)*.5;
                var probe=Piece(mid);
                if(probe==null||Land.Acres(probe)<target)lo=mid;
                else hi=mid;
            }
            shape=Piece(target==max?lo:hi);
            if(shape==null)return false;
            size=Land.Acres(shape);
        }
        if(size<min-.0009||size>max+.0009||Math.Abs(size-target)>tolerance||!Land.HasWorkingWidth(shape,12))return false;
        // Test continuous public or shared-lane frontage, including both
        // boundaries, independently from the total area.
        double frontage=frontMin;
        int probes=(int)Math.Ceiling(frontMin);
        for(int i=-probes;i<=probes;i++)
        {
            var p=road.At((float)(travel+frontMin*i/(2*probes))).Offset(side*(offset+.75f));
            if(!Land.Contains(shape,p))return false;
        }
        // Measure the contiguous frontage on each side of the driveway.
        for(int sign=-1;sign<=1;sign+=2)
        {
            double distance=frontMin*.5;
            for(double stop=(flag?frontMin+1:width)*.5;distance<stop;)
            {
                var test=Math.Min(stop,distance+1);
                if(!Land.Contains(shape,road.At((float)(travel+sign*test)).Offset(side*(offset+.75f))))break;
                frontage+=test-distance;distance=test;
            }
        }
        var site=new LotSite(road,(float)travel,side,at.Offset(side*offset),0);
        double depth=Land.NextBoundary(shape,entry,at.Direction,LeftOf(at.Direction)*side,maxDepth);
        double limit=Math.Min(depth-15,Lab.D("driveMax")*.3048-offset-6);
        if(limit<neck+5)return false;
        double setback=Math.Min(limit,neck+10+Draw(6)*Math.Min(depth*.65,limit));
        var home=Detached(site,shape,frontage,setback+shoulder,"rural_home");
        if(!PadFits(home,site,shape)||!ValidatePrepared(site,home,wet)||
           !DriveClear())return false;
        bool DriveClear()
        {
            if(shoulder<=0)return ClearLabApproach(site,home,shape,wet);
            if(!LandAccess.ClearDriveway(map,home.Point,at.Point,road.Profile.HalfWidth,wet))return false;
            for(double d=offset+.51;d<SpanLength(home.Point,at.Point);d+=2)
                if(!Land.Contains(shape,at.Offset((float)(side*d))))return false;
            return true;
        }
        if(tracts.Any(q=>q.District.Bounds.Overlaps(box)&&Intersects(q.District.Shape,shape)))return false;
        if(crossings.Any(c=>c.Box.Overlaps(box)&&Intersects(shape,c.Strip)))return false;
        if(CrossesSurvey(shape))return false;
        home.parcel.LabBuilt=countyTurn;
        var town=countyTown;
        var pattern=flag?"Flag lot":meta.Kind switch{"Shared lane"=>"Shared lane","Rural road"=>"Rural subdivision",
            _=>size>=10?"Homestead":owner.Trades>=2?"Ribbon":"Roadside"};
        int index=town.homes.Count;
        var purchases=sources.Select(h=>(h,ac:Land.Acres(Clipper.Intersect(h.Available,shape,FillRule.NonZero))))
            .Where(v=>v.ac>0).ToArray();
        if(Math.Abs(purchases.Sum(v=>v.ac)-size)>.002)return false;
        addresses.Add(home.parcel,new(owner.Id,size,countyTurn,pattern,index,target,frontage/.3048,purchases.Select(v=>v.h.Id).ToArray()));
        town.Add(home);
        IndexHome(town,home);
        town.LabSales[-id]=town.LabSales.GetValueOrDefault(-id)+1;
        if(!town.LabAttempted.Contains(-id))town.LabAttempted.Add(-id);
        var sold=Clipper.InflatePaths(shape,5,JoinType.Miter,EndType.Polygon);
        foreach(var (h,ac) in purchases)
        {
            RecordOffer(h,Pressure(h),pattern,h.Claimed(countyTurn)?
                (Land.Acres(h.Available)-ac<.01?"Full sale":"Partial sale"):"First claim",ac,road:id);
            h.Trades++;
            h.Since=Math.Min(h.Since,countyTurn);
            h.Available=Clipper.Difference(h.Available,sold,FillRule.NonZero);
        }
        if(meta.Kind=="Shared lane")laneSales[id]=laneSales.GetValueOrDefault(id)+1;
        bank.Last=size;
        bank.Next=start+width+1;
        return true;
    }

    // Spread the rural share across the same demand and housing crews.
    // Expansion is bounded per review even when a whole farm refuses sale.
    void GrowCountry(GrowthReview work,Func<MapPoint,bool> wet,int turn,List<int> built)
    {
        int rural=Math.Min(RuralGoal-LabRuralHomes,Unmet(countyTown)-(tracts.Any(q=>!q.Ready)?1:0));
        if(rural<=0||ruralStalls>=80)return;
        int share=Lab.I("ruralShare");
        int due=Math.Min(rural,(int)Math.Ceiling((countyTown.HouseholdCount+countyTown.LabBudget)*share*.01)-LabRuralHomes);
        if(due<=0&&(frontier.Count==0||tracts.Count>0)&&tracts.All(q=>q.Vacant==0))due=1;
        if(due<=0)return;
        int first=map.Roads.NextId,before=LabRuralHomes;
        int crews=Math.Min(countyTown.LabBudget,Math.Max(1,due));
        int budget=Math.Min(32,8+crews*5),expanded=0;
        int fronts=Math.Min(countyTown.LabBudget,(int)Math.Ceiling(Math.Sqrt(rural/50d)));
        if(banks.Count>0&&rural>fronts*3)
        {
            double available=banks.Sum(b=>Math.Max(0,b.Road.Length-b.Next));
            double capacity=banks.Sum(b=>b.Road.Length);
            if(banks.Count<fronts*2||available<=capacity*(1-Lab.Fraction("districtOverlap")))
            {ExtendCounty(work);expanded++;}
        }
        for(int i=0;i<budget&&due>0&&countyTown.LabSales.Count<crews;i++)
        {
            if(banks.Count==0)
            {
                if(expanded++>=2)break;
                ExtendCounty(work);continue;
            }
            var bank=banks.Dequeue();
            int id=bank.Road.Road.id;
            if(!map.Roads.Roads.ContainsKey(id)||!countryRoads.TryGetValue(id,out var source))continue;
            if(source.Review>=turn||!map.Roads.SameNetwork(grid.Access,bank.Road)||
                countyTown.LabSales.GetValueOrDefault(-id)>=Lab.I("homesPerFront"))
            {banks.Enqueue(bank);continue;}
            if(RuralSale(bank,wet))due--;
            else ruralSkips++;
            if(bank.Next<bank.Road.Length-35)banks.Enqueue(bank);
        }
        for(int id=first;id<map.Roads.NextId;id++)built.Add(id);
        ruralStalls=LabRuralHomes>before?0:ruralStalls+1;
    }

    // A willing owner can offer the rear portion after a neighborhood
    // reaches the property. Keep the original house, pad and driveway.
    void ReleaseSurplus(Tract q)
    {
        foreach(var item in addresses.ToArray())
        {
            var lot=item.Key;var info=item.Value;
            if(!countryRoads.TryGetValue(lot.roadId,out var source)||source.Site!=q.Site||
                !map.Roads.Roads.TryGetValue(lot.roadId,out var path)||countyTurn-info.Since<Lab.I("offerDelay"))continue;
            var h=deeds[info.Parent];
            if(info.Pattern=="Flag lot"||info.Titles.Length>1)continue;
            var pressure=Pressure(h);
            if(!h.WillSell(pressure,countyTurn)||info.Original<2*h.Retain)continue;
            var at=path.Nearest(lot.Access);
            var old=countyTown.Claims[info.Index];
            var home=old.Home;
            int side=DistanceSquared(at.Offset(1),home.Point)<DistanceSquared(at.Offset(-1),home.Point)?1:-1;
            double keep=Math.Max(h.Retain*4046.86/lot.frontage,SpanLength(at.Point,home.Point)+18);
            double start=Math.Max(0,at.Distance-lot.frontage*.51);
            double end=Math.Min(path.Length,at.Distance+lot.frontage*.51);
            var sub=FrontStrip(path,side,start,end,keep);
            var retained=Land.Parts(ClipType.Intersection,old.Shape,sub).Find(p=>Land.Contains(p,home.Point));
            if(retained==null||Land.Acres(retained)<h.Retain||Land.Acres(retained)>info.Original*.9)continue;
            var site=new LotSite(path,at.Distance,side,at.Offset(side*FrontOffset(path)),0);
            home.parcel=lot.WithBoundary(Land.Rings(retained),lot.frontage);
            home.parcel.LabBuilt=info.Since;
            if(!PadFits(home,site,retained)||!ClearLabApproach(site,home,retained,null))continue;
            var claim=new Claim(home);
            UnindexClaim(old);
            countyTown.homes[info.Index]=home;
            countyTown.Claims[info.Index]=claim;
            IndexClaim(claim,true);
            addresses.Remove(lot);addresses[home.parcel]=info;
            RecordOffer(h,pressure,"Retained homesite","Surplus sale",info.Original-Land.Acres(retained),road:lot.roadId);
        }
    }
}
