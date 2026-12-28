using System;
using System.Linq;
using System.Collections.Generic;
using Clipper2Lib;
using RoadLab;
using Lab=RoadLab.Tuning;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    sealed class Service
    {
        internal int Surface,Side,Since=-1,Retry;
        internal readonly List<Claim> Obstacles=new();
        internal readonly List<(Holding h,int holder)> Refusals=new();
        internal bool Changed=>Obstacles.Any(c=>!c.LabIndexed)||Refusals.Any(x=>x.h.Holder!=x.holder);
        internal string Decision="";
        internal bool Blocked;
    }
    static readonly string[] Pavement={"Dirt","Gravel","Chip seal","Asphalt","Heavy duty"};

    // Both jobs connect to the same access road. Route whole frontage
    // groups over a shortest-path tree, then accumulate once from the leaves.
    // Junctions are exact. Travel within a road is priced as half its length
    // at each end, so the result is an estimate, not a vehicle simulation.
    internal void AssignTraffic()
    {
        if(countyTown==null)return;
        bool settled=countyTown.HouseholdCount>=countyTown.HouseholdTarget;
        if(countyTurn>0&&countyTurn%5!=0&&!settled)return;
        var roads=new Dictionary<int,Road>();
        foreach(int id in countyTown.roads)
            if(map.Roads.Roads.TryGetValue(id,out var route))roads[id]=route;
        if(!pendingWork&&lastCount==countyTown.HouseholdCount&&lastGraph==map.Roads.Revision)return;
        lastCount=countyTown.HouseholdCount;lastGraph=map.Roads.Revision;
        pendingWork=false;
        int count=map.Roads.NextId;
        var trips=new int[count];
        var planned=new int[count];
        var parent=new int[count];
        var distance=new double[count];
        var weights=new double[count];
        int perHome=Lab.I("trips");
        foreach(var h in countyTown.homes)
            if(h.parcel is {roadId:>0} lot&&lot.roadId<count)trips[lot.roadId]+=Town.Units(h.type)*perHome;
        int waiting=Unmet(countyTown);
        foreach(var q in tracts)
        {
            if(waiting<=0||q.Hold!=null)continue;
            int id=q.Shared.FirstOrDefault();
            if(id==0)id=q.Lines.FirstOrDefault(l=>l.builtId>0)?.builtId??0;
            if(id==0)continue;
            int n=Math.Min(waiting,q.Ready&&q.Pending==0?q.Vacant:Math.Max(q.Vacant,q.Yield-q.District.homes));
            planned[id]+=n*perHome;waiting-=n;
        }
        int rural=Math.Min(waiting,RuralGoal-LabRuralHomes);
        if(rural>0&&banks.Count>0)
        {
            int slots=banks.Count;
            foreach(var bank in banks)
            {
                int n=Math.Min((rural+slots-1)/slots,(int)Math.Max(0,(bank.Road.Length-bank.Next)/(Lab.D("ruralFront")*.3048)));
                planned[bank.Road.Road.id]+=n*perHome;rural-=n;slots--;
            }
        }
        Array.Fill(distance,double.PositiveInfinity);
        foreach(var (id,r) in roads)
        {
            if(!services.TryGetValue(id,out var s))
                services[id]=s=new Service{Surface=countryRoads.TryGetValue(id,out var info)?
                    info.Kind=="County road"?1:0:r.Road.type==RoadType.Arterial?4:3};
            double speed=r.CollectorRoute||r.Road.type==RoadType.Collector?40:r.Road.type==RoadType.Arterial?55:
                countryRoads.ContainsKey(id)?18+s.Surface*5:25;
            // A blocked project increases route cost. Traffic can move to
            // a connected bypass, but never jumps between nearby roads.
            weights[id]=r.Length/speed*(s.Blocked?1.75:1);
        }
        var order=new List<int>(roads.Count);
        var open=new PriorityQueue<int,(double cost,int id)>();
        int source=grid.Access.Road.id;
        distance[source]=0;open.Enqueue(source,(0,source));
        while(open.TryDequeue(out int id,out var priority))
        {
            if(priority.cost>distance[id])continue;
            order.Add(id);
            foreach(var j in roads[id].Junctions)
            foreach(var next in j.Roads.Keys)
            {
                int k=next.Road.id;
                if(!roads.ContainsKey(k))continue;
                double cost=distance[id]+weights[id]+weights[k];
                if(cost>=distance[k])continue;
                distance[k]=cost;parent[k]=id;
                open.Enqueue(k,(cost,k));
            }
        }
        for(int i=order.Count-1;i>=0;i--)
        {
            int k=order[i];
            trips[parent[k]]+=trips[k];planned[parent[k]]+=planned[k];
        }
        var snapshot=new List<TrafficView>(roads.Count);
        foreach(var (id,road) in roads)
        {
            var s=services[id];
            bool county=countryRoads.TryGetValue(id,out var meta);
            bool shared=meta?.Kind=="Shared lane";
            int nominal=Lab.I("countyCapacity");
            int Capacity()=>!county?road.Road.type==RoadType.Arterial?32000:road.CollectorRoute||road.Road.type==RoadType.Collector?16000:3000:
                shared?Math.Max(60,Lab.I("laneHomes")*perHome):
                (int)(nominal*(s.Surface switch {0=>.5,1=>1,2=>1.6,3=>2.5,_=>4})*(s.Side!=0?2:1));
            int now=trips[id],extra=planned[id],cap=Capacity();
            bool review=now+Lab.Fraction("forecastLoad")*extra>=cap*Lab.Fraction("reviewLoad");
            string decision=review?"Under review":"Within capacity";
            void Record(string action)
            {
                s.Decision=action;
                upgrades.Add(new(countyTurn,id,now,cap,action));
                pendingWork=true;
            }
            if(county&&!shared)
            {
                if(now>=cap&&s.Since<0)s.Since=countyTurn;
                if(now<cap)s.Since=-1;
                bool urgent=now>=cap*Lab.Fraction("criticalLoad");
                bool due=urgent||s.Since>=0&&countyTurn-s.Since>=Lab.I("overloadTime");
                // Surface work does not widen the right-of-way.
                if(s.Surface<4&&now>=nominal*Lab.Fraction("paveLoad")*(s.Surface switch{0=>.45,1=>1,2=>2,_=>3.2}))
                {
                    s.Surface++;Record("Surfaced with "+Pavement[s.Surface]);
                    decision=s.Decision;
                    s.Since=-1;
                }
                else if(due&&s.Side==0&&(!s.Blocked||countyTurn>=s.Retry&&s.Changed))
                {
                    s.Obstacles.Clear();s.Refusals.Clear();
                    s.Side=PurchaseShoulder(road,-1,s)?-1:PurchaseShoulder(road,1,s)?1:0;
                    s.Blocked=s.Side==0;
                    s.Retry=countyTurn+Lab.I("offerDelay");

                    if(!s.Blocked||!s.Decision.StartsWith("Deferred"))Record(s.Blocked?"Deferred · check alternate routes":s.Side<0?"Widened left":"Widened right");
                    decision=s.Decision;
                }
                else if(s.Blocked)decision="Land conflict · alternate routes preferred";
                else if(now>=cap&&s.Side!=0)decision="Widened · still overloaded";
                else if(s.Since>=0){decision="Monitoring overload";pendingWork=true;}
            }
            else if(now>=cap)decision=shared?"Private lane at capacity":"Urban congestion";
            snapshot.Add(new(id,now,now+extra,Capacity(),Pavement[s.Surface],decision,s.Side==0?0:4,s.Side));
        }
        traffic=snapshot.ToArray();
    }

    // No future widening reservation. Purchase only the chosen side and
    // require agreement for every strip, including on promoted county roads.
    bool PurchaseShoulder(Road road,int side,Service project)
    {
        if(road.Length<45)return false;
        var strip=FrontStrip(road,side,8,road.Length-8,4);
        var box=Land.Bounds(strip);
        var blocker=ClaimsIn(box).FirstOrDefault(c=>Intersects(c.Shape,strip));
        if(blocker!=null){project.Obstacles.Add(blocker);return false;}
        if(tracts.Any(q=>q.District.Bounds.Overlaps(box)&&Intersects(q.District.Shape,strip))||
            crossings.Any(c=>c.Box.Overlaps(box)&&Intersects(c.Strip,strip)))return false;
        var grants=new List<Grant>();
        foreach(var h in InBox(box))
        {
            var piece=Clipper.Intersect(h.Available,strip,FillRule.NonZero);
            double acres=Land.Acres(piece);
            if(acres<.0001)continue;
            double pressure=Pressure(h);
            if(h.Claimed(countyTurn)&&!h.RoadConsent(pressure,countyTurn)&&!h.WillSell(pressure,countyTurn))
            {project.Refusals.Add((h,h.Holder));return false;}
            grants.Add(new(h,piece,acres,false,pressure,"Widening"));
        }
        foreach(var grant in grants)
        {
            ReserveStrip(grant);
            if(grant.Owner.Claimed(countyTurn))PayStrip(grant,road.Road.id);
            else RecordOffer(grant.Owner,grant.Pressure,"Widening","Public strip",grant.Acres,road:road.Road.id);
        }
        var full=new Paths64(Land.Road(road));
        full.AddRange(FrontStrip(road,side,8,road.Length-8,4.15,-.15));
        road.ParcelCorridor=Clipper.Union(full,FillRule.NonZero);
        return true;
    }
}
