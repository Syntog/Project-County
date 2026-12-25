using System;
using System.Collections.Generic;
using UnityEngine;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        static int Employment(Town t)
        {
            int count=0;
            foreach(var source in t.Employers)count+=source.Households;
            return count;
        }

        static int EmploymentLayout(Town t)
        {
            // A replacement employer can have the same number of jobs in
            // another part of town. The location must trigger a new forecast.
            int key=0;
            foreach(var source in t.Employers)
                key=unchecked(key*31+(int)SiteSeed(source.Point)*17+source.Households);
            return key;
        }

        // Count every home and job once. Area planners share one forecast,
        // including a modest supply allowance, instead of each asking for
        // enough land to house the entire city's next wave of households.
        void AllocateDemand(Town t,CityDevelopment city)
        {
            var byId=new Dictionary<int,NeighborhoodPlan>();
            var byRoad=new Dictionary<int,SubdivisionPlan>();
            var latest=new Dictionary<int,int>();
            foreach(var d in city.districts)
            {
                d.ruralHomes=d.homes=d.households=d.jobs=d.available=d.committed=d.forecast=d.pressure=0;
                byId.Add(d.id,d);
            }
            foreach(var s in city.subdivisions)
            {
                if(!s.Built)continue;
                s.occupied=0;
                foreach(var street in s.streets)byRoad[street.builtId]=s;
            }
            for(int i=0;i<t.homes.Count;i++)
            {
                var h=t.homes[i];
                var d=DistrictAt(city,h.Point,true);
                if(d==null)continue;
                d.homes++;
                d.households+=Town.Units(h.type);
                if(i>=t.homes.Count-14)latest[d.id]=latest.GetValueOrDefault(d.id)+1;
                Occupy(h);
            }
            // A pair of rural houses can share a title. Count the households
            // where they live, and the lot only once where it takes access.
            if(t.RuralHouseholds!=0)
            {
                var limits=t.Limits;
                foreach(var claim in ClaimsIn(new FarmBounds(limits.minX,limits.minZ,limits.maxX,limits.maxZ)))
                {
                    if(claim.Rural==null)continue;
                    bool used=false;
                    foreach(var h in claim.Rural.homes)
                    {
                        if(!limits.Contains(h.Point)||map.Jurisdictions.CityAt(h.Point)?.Id!=limits.Id)continue;
                        var d=DistrictAt(city,h.Point,true);
                        d.ruralHomes++;d.households++;
                        if(!used)used=Occupy(h);
                    }
                }
            }
            bool Occupy(TownHome h)
            {
                if(byRoad.TryGetValue(h.parcel?.roadId??0,out var supplied)){supplied.occupied++;return true;}
                foreach(var s in city.subdivisions)
                    if(s.Built&&s.Contains(h.Point)){s.occupied++;return true;}
                return false;
            }
            foreach(var job in t.Employers)
            {
                var d=DistrictAt(city,job.Point,true);
                if(d==null)continue;
                d.jobs+=job.Households;
                if(d.origin=="Expansion")d.origin="Employment center";
            }
            city.available=city.committed=city.marketDemand=0;
            foreach(var s in city.subdivisions)
            {
                var d=byId[s.district];
                if(s.Built)
                {
                    // Forecasts expire. A plot that never met the live
                    // setbacks is not an inexhaustible source of vacancies.
                    int vacant=Math.Max(0,s.capacity-s.occupied);
                    if(s.Expired(city.review))vacant=0;
                    s.stage=s.occupied>=s.capacity?SubdivisionStage.Filled:SubdivisionStage.Open;
                    city.available+=vacant;d.available+=vacant;
                }
                if(s.Committed){city.committed+=s.capacity;d.committed+=s.capacity;}
            }
            foreach(var d in city.districts)city.marketDemand+=Math.Max(0,d.jobs-d.households);

            int elapsed=city.review-city.baselineReview;
            int delta=Math.Max(0,t.HouseholdCount-city.baselineHouseholds);
            // A short window smooths single apartment upgrades. Household
            // targets are authoritative for job-founded settlements.
            int recent=elapsed>0?Math.Min(32,(int)Math.Ceiling(delta*16d/elapsed)):0;
            if(elapsed>=16||city.baselineReview==0)
            {
                city.volume=recent;
                city.baselineReview=city.review;city.baselineHouseholds=t.HouseholdCount;
            }
            else recent=(recent+city.volume)/2;
            int trend=Math.Clamp(recent,6,28);
            int expected=t.EconomicGrowth?Unmet(t):Math.Max(trend,city.marketDemand);
            city.forecast=expected+(int)Math.Ceiling(expected*.20);
            city.remaining=Math.Max(0,city.forecast-city.available-city.committed);
            if(city.districts.Count==0)return;
            // A secondary job center gets its own share even when another
            // district still has vacancies. Nearby homes absorb its demand.
            var weights=new List<(NeighborhoodPlan district,double weight)>();
            foreach(var d in city.districts)
            {
                double weight=latest.GetValueOrDefault(d.id)+Math.Sqrt(d.homes)*.62;
                if(d.origin=="Founding area")weight+=1;
                if(d.homes==0&&d.jobs==0)
                {
                    // Award perimeter opportunities only within reach of an
                    // active front. Remote unserved tracts can wait for jobs.
                    double distance=double.MaxValue;
                    for(int i=Math.Max(0,t.homes.Count-20);i<t.homes.Count;i++)
                        distance=Math.Min(distance,DistanceSquared(d.focus.Point,t.homes[i].Point));
                    double reach=230+Math.Sqrt(d.acres*4046.86)*.6;
                    if(distance<reach*reach)weight+=2.5;
                }
                // Repeatedly blocked rows shift a share of the next wave
                // toward other reachable neighborhoods. The local jobs stay
                // put. The sum of all forecasts is still the city forecast.
                if(d.stalls>=4)weight*=Math.Max(.20,3d/d.stalls);
                weight+=Math.Max(0,d.jobs-d.households)*3;
                weights.Add((d,weight));
            }
            weights.Sort((a,b)=>a.district.id.CompareTo(b.district.id));
            double total=0;
            foreach(var pair in weights)total+=pair.weight;
            double fraction=0;
            int allocated=0;
            foreach(var (d,weight) in weights)
            {
                fraction+=weight;
                int cumulative=total>0?(int)Math.Round(city.forecast*fraction/total):0;
                d.forecast=cumulative-allocated;allocated=cumulative;
                d.pressure=Math.Max(0,d.forecast-d.available-d.committed);
                d.status=d.committed>0?"Construction queued":d.pressure>=3?"Seeking new lots":
                    d.homes>0?"Infill":d.jobs>0?"Job access":"Potential";
            }
        }

        // Publishing a project moves its lots from the queue to open supply
        // without sampling the same household growth a second time. Failed
        // work must also release its capacity in this very review.
        static void SettlePermit(CityDevelopment city,SubdivisionPlan project,bool opened)
        {
            var d=city.districts.Find(area=>area.id==project.district);
            d.committed-=project.capacity;
            city.committed-=project.capacity;
            if(opened)
            {
                d.available+=project.capacity;
                city.available+=project.capacity;
            }
            d.pressure=Math.Max(0,d.forecast-d.committed-d.available);
            city.remaining=Math.Max(0,city.forecast-city.committed-city.available);
            d.status=d.committed>0?"Construction queued":opened?"New frontage open":"Street package deferred";
        }

        // Spend a single finite allowance in priority order. A demand peak in
        // a second market can justify land even if more distant lots sit empty.
        static void IssuePermits(Town t,CityDevelopment city,StreetReview report)
        {
            if(t.EconomicGrowth&&Unmet(t)<4)return;
            var ordered=new List<NeighborhoodPlan>(city.districts);
            ordered.Sort((a,b)=>{
                int rank=b.pressure.CompareTo(a.pressure);
                return rank!=0?rank:a.id.CompareTo(b.id);
            });
            int room=city.remaining;
            int queued=0;
            foreach(var s in city.subdivisions)if(s.Committed)queued+=s.streets.Length;
            foreach(var d in ordered)
            {
                if(d.pressure<3||d.committed>0)continue;
                bool opportunity=d.jobs-d.households>=8;
                // Do not let one far-off unsold subdivision prevent construction
                // at a factory. Its local demand is still allocated only once.
                int allowed=opportunity?Math.Max(room,d.pressure):room;
                if(allowed<3)continue;
                foreach(var s in city.subdivisions)
                {
                    if(s.district!=d.id||s.stage!=SubdivisionStage.Planned||s.created>=city.review)continue;
                    int needed=Math.Min(allowed,d.pressure);
                    if(s.capacity>Math.Max(6,needed*2))continue;
                    int service=t.homes.Count+Math.Min(city.forecast,Math.Max(12,t.homes.Count/2));
                    if(!opportunity&&3*(t.roads.Count+queued+s.streets.Length)>service)continue;
                    s.stage=SubdivisionStage.Approved;
                    s.changed=city.review;
                    s.reason=opportunity?"Employment center needs housing":"Forecast exceeds nearby lot supply";
                    queued+=s.streets.Length;
                    city.permits++;
                    report.permitsIssued++;
                    d.status="Approved";
                    d.committed+=s.capacity;
                    city.committed+=s.capacity;
                    d.pressure=Math.Max(0,d.pressure-s.capacity);
                    room=Math.Max(0,room-s.capacity);
                    break;
                }
            }
            city.remaining=room;
        }
    }
}
