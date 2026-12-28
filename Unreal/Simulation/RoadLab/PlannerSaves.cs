using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Clipper2Lib;
using UnityEngine;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;
using Lab=RoadLab.Tuning;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    // The city already stores boundaries, streets, occupied titles and homes.
    // Keep only the scheduler, permissions and connections here. References to
    // roads, jobs, deeds and adjacent street plans must point at the live objects
    // after loading. Cached block fits and failed route probes are rebuilt.
    sealed partial class TownPlanner
    {
        sealed record Easement(int Leg,int Owner,FarmRing[] Strip,double Acres,bool Forced,double Pressure,string Role);
        sealed record Crossing(int Leg,int Neighbor,int Landing,FarmRing[] Strip);
        sealed record Plat(PlanSite Site,int Id,int Framework,int Opened,int Released,int FirstHome,int LastSale,
            int Yield,string Hold,int[] Shared,int[] Retired,Dictionary<int,int> Reused,FarmRing[] Excluded,
            Dictionary<int,RoadRecord> Drawings,Dictionary<int,int> Routes,Easement[] Grants,Crossing[] Crossings);
        sealed record Refusal(PlanSite Site,int Due,int[] Owners);
        sealed record Entrance(PlanSite Site,FarmVertex Point,Vector2 Bearing,RoadType Type,int Route,
            int Project,int Leg,PlannedStreet Existing);
        sealed record Front(PlanSite Site,FarmVertex At,Vector2 Bearing,int Depth,double SinceFork);
        sealed record Branch(PlanSite Site,int Road,PlanSite Next,FarmVertex A,FarmVertex B);
        sealed record Link(PlanSite Site,FarmVertex A,FarmVertex B);
        sealed record District(int Id,int Start,double Mix,double Acres,string Layout,
            PlanSite[] Cells,PlanSite[] Opened,FarmRing[] Shape);
        sealed record Frontage(int Road,int Side,int Attempt,double Next,double Last,double[] Requests);
        sealed record Maintenance(int Road,int Surface,int Side,int Since,int Retry,string Decision,bool Blocked,
            Dictionary<int,int> Refusals,FarmVertex[] Obstacles);
        sealed class Snapshot
        {
            public int Version,Access,SurveyCursor,RuralSkips,RuralStalls;
            public RoadRecord Anchor;
            public Plat[] Plats;
            public PlanSite[] Frontier,Deferred,Visited,Alternatives;
            public Refusal[] Refusals;
            public Entrance[] Entrances;
            public Dictionary<int,CountryRoad> Roads;
            public RuralAddress[] Addresses;
            public Dictionary<int,int> StarterEnds,LaneSales;
            public Front[] Tips;
            public Branch[] Branches;
            public Link[] Reserves,Links;
            public int[] FeederAttempts;
            public District[] Districts;
            public Frontage[] Banks;
            public Maintenance[] Services;
            public RoadLab.TrafficView[] Traffic;
        }

        static readonly JsonSerializerOptions Format=new()
        {
            IncludeFields=true,IgnoreReadOnlyProperties=true,IgnoreReadOnlyFields=true,
            DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingDefault
        };

        static Plat Describe(Tract q)=>new(q.Site,q.Id,q.Framework,q.Opened,q.Released,q.FirstHome,q.LastSale,
            q.Yield,q.Hold,q.Shared.ToArray(),q.Retired.ToArray(),q.Reused,Land.Rings(q.Excluded),
            q.SurveyRecords.ToDictionary(p=>p.Key.leg,p=>p.Value),
            q.Routes.ToDictionary(p=>p.Key.leg,p=>p.Value),
            // Trial streets can be rolled back and their leg numbers reused.
            // Only grants tied to approved, still-pending streets are payable.
            q.Grants.Where(p=>q.SurveyRecords.ContainsKey(p.Key)).SelectMany(p=>p.Value.Select(g=>new Easement(p.Key.leg,g.Owner.Id,
                Land.Rings(g.Land),g.Acres,g.Forced,g.Pressure,g.Role))).ToArray(),
            q.Passages.Select(p=>new Crossing(p.Key.leg,p.Value.NeighborId,
                p.Value.Landing.leg,Land.Rings(p.Value.Strip))).ToArray());

        internal string Save()
        {
            var data=new Snapshot
            {
                Version=1,Access=Grid.Access.Road.id,Anchor=Grid.Anchor,SurveyCursor=SurveyCursor,
                RuralSkips=RuralSkips,RuralStalls=RuralStalls,
                Plats=Tracts.Select(Describe).ToArray(),Frontier=Frontier.ToArray(),Deferred=DeferredSites.ToArray(),
                Refusals=RefusedSites.Select(p=>new Refusal(p.Key,p.Value.due,p.Value.owners.Select(h=>h.Id).ToArray())).ToArray(),
                Entrances=Arrivals.Values.SelectMany(links=>links.Select(a=>new Entrance(a.To,new(a.Point),a.Heading,
                    a.Type,a.Route,a.Line.project,a.Line.leg,a.Line.project==0?a.Line:null))).ToArray(),
                Roads=CountryRoads,Addresses=Addresses.Values.ToArray(),StarterEnds=StarterEnds,LaneSales=LaneSales,
                Tips=CountyTips.Select(t=>new Front(t.Site,new(t.At),t.Bearing,t.Depth,t.SinceFork)).ToArray(),
                Visited=RuralVisited.ToArray(),Alternatives=Alternatives.ToArray(),FeederAttempts=FeederAttempts.ToArray(),
                Branches=CountySpines.Select(p=>new Branch(p.Key,p.Value.Id,p.Value.Exit.Other,
                    new(p.Value.Exit.A),new(p.Value.Exit.B))).ToArray(),
                Reserves=Reserves.Select(r=>new Link(default,new(r.Start),new(r.End))).ToArray(),
                Links=PlannedLinks.Select(p=>new Link(p.Key,new(p.Value.A),new(p.Value.B))).ToArray(),
                Districts=Districts.Select(d=>new District(d.Id,d.Start,d.Mix,d.Acres,d.Layout,
                    d.Cells.ToArray(),d.Opened.ToArray(),Land.Rings(d.Shape))).ToArray(),
                Banks=Banks.Select(b=>new Frontage(b.Road.Road.id,b.Side,b.Attempt,b.Next,b.Last,b.Requests.ToArray())).ToArray(),
                // Restoring readings must not buy land or upgrade a road on a paused map.
                Traffic=Traffic,
                Services=Services.Where(p=>CountryRoads.ContainsKey(p.Key)).Select(p=>
                {
                    var s=p.Value;
                    return new Maintenance(p.Key,s.Surface,s.Side,s.Since,s.Retry,s.Decision,s.Blocked,
                        s.Refusals.DistinctBy(x=>x.h.Id).ToDictionary(x=>x.h.Id,x=>x.holder),
                        s.Obstacles.Select(c=>new FarmVertex(c.Home.Point)).ToArray());
                }).ToArray()
            };
            return JsonSerializer.Serialize(data,Format);
        }

        internal static TownPlanner Load(TownSimulation sim,Town town,string text)
        {
            Snapshot data;
            try { data=JsonSerializer.Deserialize<Snapshot>(text,Format); }
            catch(JsonException ex){throw new ArgumentException("Invalid town planner data.",ex);}
            if(data?.Version!=1||data.Plats==null||data.Plats.Length!=town.Development.districts.Count||
               !RoadNetwork.ValidRecord(data.Anchor,sim.map.ExtentMetres))
                throw new ArgumentException("Invalid town survey.");
            var roads=sim.map.Roads.Roads;
            if(!roads.TryGetValue(data.Access,out var access))
                foreach(int id in town.roads)if(roads.TryGetValue(id,out access))break;
            if(access==null)throw new ArgumentException("Missing town access road.");
            var state=new TownPlanner(town)
            {
                Grid=new PlanGrid(sim.RoadSeed,access.Road.id==data.Anchor.id?access:new Road(data.Anchor)){Access=access},
                SurveyCursor=Math.Max(0,data.SurveyCursor),RuralSkips=data.RuralSkips,RuralStalls=data.RuralStalls
            };
            state.RestorePlats(sim,data);
            state.RestoreCountry(sim,data);
            state.Traffic=(data.Traffic??[]).Where(r=>r?.Decision!=null&&roads.ContainsKey(r.Road)).ToArray();
            return state;
        }

        void RestorePlats(TownSimulation sim,Snapshot data)
        {
            Frontier.Clear();
            Frontier.UnionWith(data.Frontier);
            DeferredSites.UnionWith(data.Deferred);
            foreach(var r in data.Refusals)
            {
                var owners=r.Owners.Where(sim.deeds.ContainsKey).Select(id=>sim.deeds[id]).ToArray();
                if(owners.Length>0)RefusedSites.Add(r.Site,(r.Due,owners));
            }
            foreach(var p in data.Plats)
            {
                var d=Town.Development.districts[Tracts.Count];
                if(d.id!=p.Id||p.Id!=Tracts.Count+1||p.Opened<0||p.Opened>d.streets.Length||
                   p.Framework<0||p.Framework>d.streets.Length||p.Released>0&&p.Opened!=d.streets.Length)
                    throw new ArgumentException("Invalid neighborhood construction progress.");
                var corners=d.boundary[0].points.Select(v=>v.Point).ToArray();
                var q=new Tract(p.Site,corners,p.Id,d.formed,d.focus.Point)
                {
                    District=d,Framework=p.Framework,Opened=p.Opened,Released=p.Released,
                    FirstHome=p.FirstHome,LastSale=p.LastSale,Yield=p.Yield,Hold=p.Hold,Pattern=d.origin,
                    Excluded=Land.OrientedPaths(p.Excluded)
                };
                q.Lines.AddRange(d.streets);
                q.Shared.AddRange(p.Shared);
                q.Retired.AddRange(p.Retired);
                foreach(var (id,route) in p.Reused)q.Reused.Add(id,route);
                foreach(var (leg,record) in p.Drawings)
                {
                    if(!RoadNetwork.ValidRecord(record,sim.map.ExtentMetres))
                        throw new ArgumentException("Invalid surveyed street.");
                    q.SurveyRecords.Add(q.Lines[leg],record);
                }
                foreach(var (leg,route) in p.Routes)q.Routes.Add(q.Lines[leg],route);
                foreach(var g in p.Grants)
                {
                    if(!sim.deeds.TryGetValue(g.Owner,out var owner))continue;
                    var line=q.Lines[g.Leg];
                    if(!q.Grants.TryGetValue(line,out var grants))q.Grants.Add(line,grants=new());
                    grants.Add(new(owner,Land.OrientedPaths(g.Strip),g.Acres,g.Forced,g.Pressure,g.Role));
                }
                // The landing always belongs to an earlier plat. The pending
                // road must wait for that exact leg to open, even across saves.
                foreach(var c in p.Crossings)
                {
                    var strip=Land.OrientedPaths(c.Strip);
                    var landing=Tracts[c.Neighbor-1].Lines[c.Landing];
                    var passage=new Passage(landing,strip,Land.Bounds(strip),c.Neighbor);
                    q.Passages.Add(q.Lines[c.Leg],passage);
                    if(c.Leg>=q.Opened)Crossings.Add(passage);
                }
                Tracts.Add(q);
                Platted.Add(p.Site,q);
            }
            foreach(var a in data.Entrances)
            {
                var line=a.Project==0?a.Existing:Tracts[a.Project-1].Lines[a.Leg];
                var approach=new Approach(a.Site,a.Point.Point,a.Bearing,a.Type,a.Route,line);
                if(!Arrivals.TryGetValue(a.Site,out var list))Arrivals.Add(a.Site,list=new());
                list.Add(approach);
                if(a.Project>0)Tracts[a.Project-1].Exits.Add(approach);
            }
            if(Tracts.Count>0)Grid.Access.CollectorRoute=true;
        }

        void RestoreCountry(TownSimulation sim,Snapshot data)
        {
            var roads=sim.map.Roads.Roads;
            foreach(var (id,source) in data.Roads)
            {
                if(!roads.TryGetValue(id,out var road))continue;
                CountryRoads.Add(id,source);
                if(source.Route!=0)road.CollectorRoute=true;
                if(source.Kind=="Shared lane"&&Lab.D("laneWidth")*.1524>road.LandHalfWidth)
                    road.ParcelCorridor=Clipper.InflatePaths(Land.Road(road),
                        (Lab.D("laneWidth")*.1524-road.LandHalfWidth)*Land.Units,JoinType.Round,EndType.Polygon);
            }
            foreach(var a in data.Addresses)
            {
                if((uint)a.Index>=(uint)Town.homes.Count||!sim.deeds.ContainsKey(a.Parent))continue;
                var parcel=Town.homes[a.Index].parcel;
                if(parcel!=null&&CountryRoads.ContainsKey(parcel.roadId))Addresses.Add(parcel,a);
            }
            foreach(var (sign,id) in data.StarterEnds)StarterEnds.Add(sign,id);
            foreach(var (id,count) in data.LaneSales)LaneSales.Add(id,count);
            foreach(var t in data.Tips)CountyTips.Enqueue(new(t.Site,t.At.Point,t.Bearing,t.Depth,t.SinceFork));
            RuralVisited.UnionWith(data.Visited);
            Alternatives.UnionWith(data.Alternatives);
            FeederAttempts.UnionWith(data.FeederAttempts);
            foreach(var b in data.Branches)CountySpines.Add(b.Site,new(b.Road,new(b.Next,b.A.Point,b.B.Point)));
            foreach(var r in data.Reserves)
            {
                var strip=new Paths64{StripOutline(r.A.Point,r.B.Point,22,false)};
                Reserves.Add((r.A.Point,r.B.Point,strip,Land.Bounds(strip)));
            }
            foreach(var r in data.Links)
            {
                var strip=new Paths64{StripOutline(r.A.Point,r.B.Point,22,false)};
                PlannedLinks.Add(r.Site,(r.A.Point,r.B.Point,strip,Land.Bounds(strip)));
            }
            foreach(var d in data.Districts)
            {
                var district=new RuralDistrict{Id=d.Id,Start=d.Start,Mix=d.Mix,Acres=d.Acres,
                    Layout=d.Layout,Shape=Land.OrientedPaths(d.Shape)};
                district.Cells.UnionWith(d.Cells);
                district.Opened.UnionWith(d.Opened);
                Districts.Add(district);
                foreach(var site in d.Cells)Catchments.Add(site,district);
            }
            foreach(var b in data.Banks)
            {
                if(!CountryRoads.ContainsKey(b.Road))continue;
                var bank=new Bank{Road=roads[b.Road],Side=b.Side,Attempt=b.Attempt,Next=b.Next,Last=b.Last};
                foreach(double request in b.Requests)bank.Requests.Enqueue(request);
                Banks.Enqueue(bank);
            }
            foreach(var item in data.Services)
            {
                if(!CountryRoads.ContainsKey(item.Road))continue;
                var road=roads[item.Road];
                var s=new Service{Surface=item.Surface,Side=item.Side,Since=item.Since,Retry=item.Retry,
                    Decision=item.Decision,Blocked=item.Blocked};
                foreach(var (id,holder) in item.Refusals)
                    if(sim.deeds.TryGetValue(id,out var h))s.Refusals.Add((h,holder));
                foreach(var v in item.Obstacles)
                {
                    var claim=sim.ClaimsIn(new FarmBounds(v.x,v.z,v.x,v.z)).FirstOrDefault(c=>c.Home.Point.Equals(v.Point));
                    if(claim!=null)s.Obstacles.Add(claim);
                    else s.Blocked=false;
                }
                if(s.Side!=0)
                {
                    var full=new Paths64(Land.Road(road));
                    full.AddRange(FrontStrip(road,s.Side,8,road.Length-8,4.15,-.15));
                    road.ParcelCorridor=Clipper.Union(full,FillRule.NonZero);
                }
                Services.Add(item.Road,s);
            }
        }
    }
}
