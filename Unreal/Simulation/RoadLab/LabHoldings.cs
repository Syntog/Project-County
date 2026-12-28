using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using Clipper2Lib;
using RoadLab;
using Lab=RoadLab.Tuning;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    [Serializable] public sealed class Holding
    {
        public int Family,Holder,Generation,Inherited,Origin,Joint=1,NextTransfer;
        public int Id,Since,Personality,LastOffer=-10000,LastBand=-1,Trades;
        public string Use,Response="No offer";
        public double Attachment,Money,Privacy,Interest,Cooperation,Retain,Acres,Taken,Compensation;
        public FarmRing[] boundary,remaining;
        internal Paths64 Shape,Available;
        internal int Access=-1;
        internal FarmBounds Box;
        internal string Owner=>OwnerKinds[Personality];
        public bool Released;
        internal bool Claimed(int turn)=>Released||Since<=turn;
        public int SaleRefused=-10000,RoadRefused=-10000;
        internal Holding Copy()=>(Holding)MemberwiseClone();
        internal bool WillSell(double pressure,int turn)=>turn>=SaleRefused+Lab.I("offerDelay")&&Personality!=0&&
            pressure+Interest*.25+Money*.16>=Attachment+Privacy*.13;
        internal bool RoadConsent(double pressure,int turn)=>turn>=RoadRefused+Lab.I("offerDelay")&&Personality!=0&&
            pressure*.84+Cooperation*.54+.12>=Attachment;
    }
    static readonly string[] OwnerKinds={"Preservationist","Traditional","Flexible","Investor","Developer"};
    static readonly string[] OwnerWeights={"ownerKeep","ownerTrad","ownerFlex","ownerInvest","ownerDev"};
    static readonly string[] Uses={"Agriculture","Pasture","Woodland","Investment land","Recreation","Vacant land"};

    internal readonly List<LandAction> actions=new();
    internal sealed record RuralAddress(int Parent,double Original,int Since,string Pattern,int Index,double Target,double Frontage,int[] Titles);
    internal sealed record CountryRoad(PlanSite Site,string Kind,int Review,int Route=0,int Area=0);
    internal int countyTurn;
    internal int LabRuralHomes=>addresses.Count;
    internal int RuralGoal=>Lab.County&&RuralEnabled?(int)Math.Round(countyTown.HouseholdTarget*Lab.D("ruralShare")/100):0;

    const double AccessRadius=650;
    int accessRevision=-1;
    void ResetAccess()
    {
        foreach(var h in deeds.Values)h.Access=-1;
        accessRevision=map.Roads.Revision;
    }

    // Cache only the count of nearby centerlines. The other pressure
    // factors still change with age, demand, ownership and sales.
    void UpdateAccess(Road road,bool built,FarmBounds bounds)
    {
        if(countyTown==null)return;
        if(map.Roads.Revision!=accessRevision+1){ResetAccess();return;}
        var reach=bounds.Expanded(AccessRadius+1);
        foreach(var h in InBox(reach,registeredOnly:true))
        {
            if(h.Access<0)continue;
            var c=h.Box.Center;
            if(reach.Contains(c)&&DistanceSquared(c,road.Nearest(c).Point)<AccessRadius*AccessRadius)
                h.Access+=built?1:-1;
        }
        accessRevision=map.Roads.Revision;
    }

    double Pressure(Holding h)
    {
        var c=h.Box.Center;
        double distance=workplaces.Count==0?SpanLength(countyTown.Center,c):
            workplaces.Min(w=>SpanLength(w.site.Point,c));
        if(accessRevision!=map.Roads.Revision)ResetAccess();
        if(h.Access<0)
            h.Access=map.Roads.PathsNear(c,AccessRadius).Count(r=>DistanceSquared(c,r.Nearest(c).Point)<AccessRadius*AccessRadius);
        int access=h.Access;
        double demand=Math.Min(1,(double)countyTown.HouseholdTarget/3000);
        double age=Math.Clamp((countyTurn-h.Since)/(double)Lab.I("claimYears"),0,1);
        double value=.2+.29/(1+distance/3500)+.22*demand+.17*age+.31*Math.Min(1,access/9d);
        return Math.Clamp(value*Lab.Fraction("ownerPressure"),0,1);
    }

    void RecordOffer(Holding h,double pressure,string why,string status,double acres=0,double paid=0,int road=0)
    {
        MarkTitle(h);
        h.Response=status;
        if(status=="Declined")
        {
            if(h.LastOffer+Lab.I("offerDelay")>countyTurn||h.LastBand==(int)(pressure*10))return;
            h.LastOffer=countyTurn;h.LastBand=(int)(pressure*10);
            if(why is "Rural lot" or "Development")h.SaleRefused=countyTurn;
            else h.RoadRefused=countyTurn;
        }
        if(actions.Count>=8192)actions.RemoveRange(0,4096);
        actions.Add(new(countyTurn,h.Id,h.Owner,why,status,pressure,acres,paid,road));
    }

    void OfferNeighborhood(Tract q)
    {
        foreach(var h in Holdings(q.Site))
        {
            if(!h.Claimed(countyTurn)||h.Released||!Intersects(h.Available,q.District.Shape))continue;
            var pressure=Pressure(h);
            if(h.WillSell(pressure,countyTurn))continue;
            q.Excluded.AddRange(h.Available);
            RecordOffer(h,pressure,"Development","Declined");
        }
        if(q.Excluded.Count>0)q.Excluded=Clipper.InflatePaths(q.Excluded,8,JoinType.Miter,EndType.Polygon);
    }
    void AcquireNeighborhood(Tract q)
    {
        foreach(var h in Holdings(q.Site))
        {
            var overlap=Clipper.Intersect(h.Available,q.District.Shape,FillRule.NonZero);
            if(q.Excluded.Count!=0)overlap=Clipper.Difference(overlap,q.Excluded,FillRule.NonZero);
            if(Land.Acres(overlap)<.001)continue;
            var status=h.Claimed(countyTurn)?"Agreed":"First claim";

            h.Since=Math.Min(h.Since,countyTurn);
            h.Available=Clipper.Difference(h.Available,overlap,FillRule.NonZero);
            h.Released=Land.Acres(h.Available)<.001;
            RecordOffer(h,Pressure(h),"Neighborhood "+q.Id,status,Land.Acres(overlap));
        }
        foreach(var line in q.Lines)
            if(q.Grants.TryGetValue(line,out var grants))
                foreach(var permit in grants)ReserveStrip(permit);
    }

    internal sealed record Grant(Holding Owner,Paths64 Land,double Acres,bool Forced,double Pressure,string Role);
    void ReserveStrip(Grant grant)
    {
        var h=grant.Owner;
        MarkTitle(h);
        h.Available=Clipper.Difference(h.Available,grant.Land,FillRule.NonZero);
        if(grant.Forced)h.Taken+=grant.Acres;
    }

    void PayStrip(Grant grant,int road)
    {
        var h=grant.Owner;
        double paid=grant.Acres*Lab.D("landPrice");
        h.Compensation+=paid;
        RecordOffer(h,grant.Pressure,grant.Role,grant.Forced?"Eminent domain":"Agreement",grant.Acres,paid,road);
    }

    double OwnershipCost(PlanSite site,MapPoint a,MapPoint b,RoadType role,Lab.Breakdown trace)
    {
        if(!Lab.County||SpanLength(a,b)<1)return 0;
        double cost=0;
        var strip=new Paths64{StripOutline(a,b,role==RoadType.Arterial?24:16,false)};
        var box=Land.Bounds(strip);
        foreach(var h in InBox(box))
        {
            if(!h.Claimed(countyTurn)||h.Released||!box.Overlaps(h.Box))continue;
            var cut=Clipper.Intersect(h.Available,strip,FillRule.NonZero);
            if(Land.Acres(cut)<.001)continue;
            double pressure=Pressure(h);
            var pieces=Land.Parts(ClipType.Difference,h.Available,strip);
            bool split=pieces.Count(p=>Land.Acres(p)>Math.Max(.5,h.Acres*.08))>=2;
            if(split)cost+=trace.Term("division",Lab.D("cutCost"));
            else if(Land.Acres(cut)>.1)cost+=trace.Term("edge",-Lab.D("edgeCredit"));
            if(h.RoadConsent(pressure,countyTurn)||h.WillSell(pressure,countyTurn))cost+=trace.Term("agreement",-Lab.D("dealCredit"));
            else cost+=trace.Term("land conflict",role==RoadType.Arterial&&Lab.I("arterialOnly")==1?Lab.D("forcedCost"):250);
        }
        return cost;
    }

    internal static bool CanTake(RoadType type,bool usedByPublic,double loss,double detour,double pressure,bool safe)
    {
        return Lab.County&&Lab.I("arterialOnly")==1&&type==RoadType.Arterial&&usedByPublic&&safe&&
            loss<=Lab.Fraction("lossLimit")&&detour>Lab.Fraction("detourLimit")&&
            pressure*500+Math.Min(150,(detour-1)*45)>=Lab.D("forcedCost");
    }

    // Negotiate the precise strip in the candidate's private graph. No money
    // or rights change hands until the full layout has succeeded.
    bool Rights(PlanSite site,Road path,Tract q,bool force,out List<Grant> grants,Paths64 footprint=null)
    {
        grants=null;
        var strip=footprint??Land.Road(path);
        var box=Land.Bounds(strip);
        foreach(var h in InBox(box))
        {
            if(!h.Box.Overlaps(box)||!h.Claimed(countyTurn)||h.Released||!Intersects(strip,h.Available))continue;
            var piece=Clipper.Intersect(h.Available,strip,FillRule.NonZero);
            double ac=Land.Acres(piece);
            if(ac<.0005)continue;
            double pressure=Pressure(h);
            bool voluntary=h.RoadConsent(pressure,countyTurn)||h.WillSell(pressure,countyTurn);
            if(!voluntary)
            {
                bool allowed=false;
                if(force&&path.Road.type==RoadType.Arterial&&q!=null)
                {
                    double width=Math.Max(1,path.LandHalfWidth*2);
                    double through=ac*4046.8564/width;
                    double detour=1+Math.Min(h.Box.Width,h.Box.Height)/Math.Max(45,through);
                    double previous=q.Lines.Where(l=>q.Grants.ContainsKey(l))
                        .Sum(l=>q.Grants[l].Where(g=>g.Owner==h&&g.Forced).Sum(g=>g.Acres));
                    double loss=(h.Taken+previous+ac)/h.Acres;
                    bool safe=Land.Parts(ClipType.Difference,h.Available,strip).All(p=>Land.Acres(p)>=1&&Land.HasWorkingWidth(p,12))&&
                        addresses.Values.All(a=>path.Nearest(countyTown.homes[a.Index].Point) is var pin&&
                            SpanLength(pin.Point,countyTown.homes[a.Index].Point)>=Lab.D("homeBuffer")*.3048+path.LandHalfWidth);
                    allowed=CanTake(path.Road.type,countyTown.HouseholdTarget>=500&&path.Length>260,loss,detour,pressure,safe);
                }
                if(!allowed)
                {
                    q?.Refusals.Add(h);
                    RecordOffer(h,pressure,path.Road.type.ToString(),"Declined");
                    return false;
                }
            }
            (grants??=new()).Add(new(h,piece,ac,!voluntary,pressure,path.Road.type.ToString()));
        }
        return true;
    }
}
