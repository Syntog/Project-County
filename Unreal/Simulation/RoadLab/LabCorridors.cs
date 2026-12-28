using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Lab=RoadLab.Tuning;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    sealed partial class PlanSurvey
    {
        // A street can span several records (especially the first two jobs).
        // All future intersections are measured on actual pavement, including
        // curves and the portion of a long street inside the current survey.
        readonly record struct Reach(Road Road,double From,double To)
        {
            internal double Length=>Math.Abs(To-From);
            internal double Travel(double d)=>From+Math.CopySign(d,To-From);
            internal MapPoint At(double d)=>Road.At((float)Travel(d)).Point;
            internal Vector2 Heading(double d)=>Road.At((float)Travel(d)).Direction*Math.Sign(To-From);
        }
        sealed class Alignment
        {
            readonly List<Reach> parts=new();
            internal double Length {get;private set;}
            internal void Add(Road road,double from=0,double? to=null)
            {
                var part=new Reach(road,from,to??road.Length);
                if(part.Length<.01)return;
                parts.Add(part);
                Length+=part.Length;
            }
            internal (Reach part,double d) Find(double d)
            {
                d=Math.Clamp(d,0,Length);
                foreach(var p in parts)
                {
                    if(d<=p.Length)return(p,d);
                    d-=p.Length;
                }
                return(parts[^1],parts[^1].Length);
            }
            internal MapPoint At(double d){var (p,x)=Find(d);return p.At(x);}
            internal Vector2 Heading(double d){var (p,x)=Find(d);return p.Heading(x);}
            internal double Nearest(MapPoint point)
            {
                double sum=0,best=double.MaxValue,station=0;
                foreach(var p in parts)
                {
                    double raw=p.Road.Nearest(point).Distance;
                    double d=Math.Clamp((raw-p.From)*Math.Sign(p.To-p.From),0,p.Length);
                    double gap=DistanceSquared(p.At(d),point);
                    if(gap<best){best=gap;station=sum+d;}
                    sum+=p.Length;
                }
                return station;
            }
        }

        readonly Alignment trunk=new();
        readonly List<(int side,double at,Road road,int route)> branches=new();
        readonly HashSet<PlanSite> used=new();
        FlowSite cell;
        int nextRoute;
        double scale;
        RoadType trunkType;
        bool Vacant(Border b)=>!used.Contains(b.Other)&&b.Other.X>=0&&b.Length>125&&
            !sim.platted.ContainsKey(b.Other)&&!sim.deferredSites.Contains(b.Other);
        static double Projection(MapPoint a,MapPoint b,Vector2 axis)=>(b.X-a.X)*axis.x+(b.Z-a.Z)*axis.y;
        static double Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
        static MapPoint Offset(MapPoint a,Vector2 v,double m)=>new(a.X+v.x*m,a.Z+v.y*m);

        bool DrawFlow()
        {
            cell=sim.FlowLand(site);
            CopyAdjoiningPlans();
            int firstId=next;
            scale=Math.Sqrt(plan.District.acres*4046.8564224);
            nextRoute=plan.Id*10;
            var entries=sim.arrivals.GetValueOrDefault(site)?.OrderByDescending(a=>
                (a.Type==RoadType.Arterial?Lab.D("firstArterial"):Lab.D("firstCollector"))+
                24*Vector2.Dot(a.Heading,Axis(a.Point,cell.Center))).ToList()??new();
            foreach(var a in entries)
                if(!plan.Shared.Contains(a.Line.builtId))plan.Shared.Add(a.Line.builtId);

            if(site.X==0||entries.Exists(a=>a.Line.builtId==grid.Access.Road.id&&DistanceSquared(a.Point,
                grid.Access.Nearest(a.Point).Point)<.25&&SpanLength(a.Point,grid.Access.Road.Start)>1&&
                SpanLength(a.Point,grid.Access.Road.End)>1))
            {
                if(!EmploymentSpine())return false;
                entries.RemoveAll(a=>a.Line.builtId==grid.Access.Road.id);
            }
            else if(!ContinueSpine(entries))return false;

            foreach(var input in entries)
                if(!JoinSpine(input))return false;
            Branches();
            plan.Framework=plan.Lines.Count;
            if(!ResidentialStreets())return false;
            if(Lab.BetterBlocks)TestBlocks(firstId);
            LinkNeighbors(firstId);
            for(int i=0;i<plan.Lines.Count;i++)plan.SurveyRecords[plan.Lines[i]]=trial.Roads[firstId+i].Road;
            plan.Yield=(int)Math.Max(1,Math.Round(plan.District.acres*.47/Lab.D("planLots")));
            return true;
        }

        void Exit(Border side,Road road,int route)
        {
            var line=plan.Lines[^1];
            plan.Routes[line]=route;
            plan.Exits.Add(new(side.Other,road.Road.End,road.Stations[^1].Direction,line.type,route,line));
            used.Add(side.Other);
        }

        bool EmploymentSpine()
        {
            trunkType=RoadType.Collector;
            var access=trial.Roads[grid.Access.Road.id];
            if(!plan.Shared.Contains(access.Road.id))plan.Shared.Add(access.Road.id);
            var direction=access.Stations[0].Direction;
            var cuts=new List<(double x,MapPoint point,Border side)>();
            var origin=grid.FromStation(0,0);
            foreach(var s in cell.Sides)
            {
                double a=Projection(origin,s.A,LeftOf(direction)),b=Projection(origin,s.B,LeftOf(direction));
                if((a>0)==(b>0))continue;
                var p=s.At(a/(a-b));
                cuts.Add((grid.Station(p),p,s));
            }
            if(cuts.Count!=2){Problem="Employment street misses the land survey";return false;}
            cuts.Sort((a,b)=>a.x.CompareTo(b.x));
            double half=grid.HalfAccess;
            if(cuts[0].x>half+1||cuts[1].x< -half-1)return false;
            Road[] ends=new Road[2];
            for(int k=0;k<2;k++)
            {
                int sign=k==0?-1:1;
                var (x,p,side)=cuts[k];
                used.Add(side.Other);
                if(sim.platted.ContainsKey(side.Other))continue;
                var cap=k==0?access.Road.Start:access.Road.End;
                if(sim.starterEnds.TryGetValue(sign,out int id)&&sim.countryRoads[id].Site==site&&trial.Roads.TryGetValue(id,out var seeded)&&
                    SpanLength(seeded.Road.End,p)<=side.Length*.55&&
                    SpanLength(seeded.Road.Start,cell.Center)<scale)
                {
                    ends[k]=seeded;
                    CarryCounty(seeded,side,1);
                    continue;
                }
                double more=sign*x-half;
                if(more<48)
                {
                    var existing=LineBetween(access.Road.Start,access.Road.End,RoadType.Collector,
                        "Employment street",access.Road.id);
                    plan.Exits.Add(new(side.Other,more<=-3?p:cap,direction*sign,RoadType.Collector,1,existing));
                    continue;
                }
                // Favor an extension crossing away from a polygon corner.
                var end=BetweenPoints(p,side.At(.5),Math.Min(.4,more*.28/Math.Max(1,side.Length*.5)));
                ends[k]=Fit(cap,end,RoadType.Collector,"Continue employment collector",
                    Steering(cap,end,direction*sign,null,210+k),allowTip:true);
                if(ends[k]==null)return false;
                Exit(side,ends[k],1);
            }
            if(ends[0]!=null)trunk.Add(ends[0],ends[0].Length,0);
            trunk.Add(access,Math.Max(0,cuts[0].x+half),Math.Min(access.Length,cuts[1].x+half));
            if(ends[1]!=null)trunk.Add(ends[1]);
            return trunk.Length>120;
        }

        void CarryCounty(Road road,Border side,int route)
        {
            road.CollectorRoute=true;
            plan.Shared.Add(road.Road.id);
            plan.Reused[road.Road.id]=route;
            var existing=LineBetween(road.Road.Start,road.Road.End,RoadType.Collector,"County road",road.Road.id);
            plan.Exits.Add(new(side.Other,road.Road.End,road.Stations[^1].Direction,RoadType.Collector,route,existing));
            used.Add(side.Other);
        }

        // Choose an opposite open side using the incoming tangent, the land
        // available on the two banks, and the approach into the NEXT tract.
        // A curve inherits the tangent instead of restarting at every border.
        bool ContinueSpine(List<Approach> entries)
        {
            if(sim.countySpines.TryGetValue(site,out var spine)&&trial.Roads.TryGetValue(spine.Id,out var reuse))
            {
                var inbound=entries.Find(t=>t.Type==RoadType.Collector&&SpanLength(t.Point,reuse.Road.Start)<.51);
                if(inbound!=null)
                {
                    CarryCounty(reuse,spine.Exit,inbound.Route);
                    trunkType=RoadType.Collector;
                    trunk.Add(reuse);
                    entries.Remove(inbound);
                    return true;
                }
            }
            var start=entries[0];
            var a=start.Point;
            trunkType=start.Type;
            var choices=new List<(Lab.Candidate score,MapPoint end,Border side,Approach pair)>();
            var batch=new Lab.Batch(plan.District.formed,$"Neighborhood {plan.Id} through route");
            double credit=Lab.D(trunkType==RoadType.Arterial?"arterialFlow":"collectorFlow");
            // The tradeoff against site geometry depends on road class.
            // A perfectly aligned extension gets the full continuity credit.
            double points=(trunkType==RoadType.Arterial?65d:32d)/1.55;
            foreach(var s in cell.Sides.Where(Vacant))
            {
                foreach(double u in new[]{.5,.29,.71})
                {
                    var p=s.At(u);
                    var dir=Axis(a,p);
                    double dot=Vector2.Dot(start.Heading,dir);
                    if(dot<.48||SpanLength(a,p)<scale*.57)continue;
                    double ahead=Vector2.Dot(dir,Axis(p,sim.FlowLand(s.Other).Center));
                    double error=Math.Abs(Projection(a,cell.Center,LeftOf(dir)))/scale;
                    var trace=new Lab.Breakdown(batch);
                    double cost=sim.OwnershipCost(site,a,p,trunkType,trace)+trace.Term("continuity",-credit*dot)+
                        trace.Term("next approach",.65*(1-ahead)*points)+
                        trace.Term("off center",error*points)+
                        trace.Term("landing",.12*Math.Abs(u-.5)*points)+
                        trace.Term("tie break",.075*RollAt(231+s.Other.X)*points);
                    choices.Add((trace.Record(a,p,trunkType,cost),p,s,null));
                }
            }
            foreach(var other in entries.Skip(1))
            {
                var dir=Axis(a,other.Point);
                double x=Vector2.Dot(dir,start.Heading),y=Vector2.Dot(-dir,other.Heading);
                if(x<.36||y<.36||SpanLength(a,other.Point)<scale*.54)continue;
                var trace=new Lab.Breakdown(batch);
                double align=(x+y)*.5;
                double cost=sim.OwnershipCost(site,a,other.Point,trunkType,trace)+trace.Term("continuity",-credit*align)+
                    trace.Term("opposite approach",.85*(1-align)*points)+
                    trace.Term("matching road class",(other.Type==trunkType?-.6:.08)*points);
                choices.Add((trace.Record(a,other.Point,trunkType,cost),other.Point,default,other));
            }
            foreach(var (score,end,side,pair) in choices.OrderBy(v=>v.score.Score).Take(4))
            {
                if(pair!=null&&JoinCurves(start,pair))
                {
                    // The survey scored the complete connecting curve.
                    entries.Remove(start);entries.Remove(pair);
                    return true;
                }
                var via=Steering(a,end,start.Heading,pair?.Heading,222);
                var street=Fit(a,end,trunkType,pair==null?"Continue across neighborhood":"Join through routes",
                    via,allowTip:pair==null);
                if(street==null)continue;
                trunk.Add(street);
                entries.Remove(start);
                if(pair==null)Exit(side,street,start.Route);
                else {plan.Routes[plan.Lines[^1]]=start.Route;entries.Remove(pair);}
                return true;
            }
            // A last infill site may have occupied neighbors in every forward
            // direction. End the route inside it, clear of all existing lots.
            var tip=BetweenPoints(a,cell.Center,1.56);
            if(!plan.District.Contains(tip))tip=BetweenPoints(a,cell.Center,1.15);
            var last=Fit(a,tip,start.Type,"Neighborhood approach",
                Steering(a,tip,start.Heading,null,232),allowTip:true);
            if(last==null)return false;
            trunk.Add(last);
            plan.Routes[plan.Lines[^1]]=start.Route;
            entries.Remove(start);
            return true;
        }

        // Two opposite approaches may require an S bend. The two quadratic
        // spans have the same tangent at their shared junction and preserve
        // both inbound bearings. Publish neither if the second span fails.
        bool JoinCurves(Approach start,Approach end)
        {
            if(curve==0||Lab.I("planBends")==0)return false;
            var a=start.Point;var b=end.Point;
            double length=SpanLength(a,b);
            var dir=Axis(a,b);
            if(length<310||Math.Abs(Cross(dir,start.Heading)-Cross(dir,end.Heading))<.19)return false;
            double reach=length*Math.Clamp(.27*curve,.16,.31);
            var ca=Offset(a,start.Heading,reach);
            var cb=Offset(b,end.Heading,reach);
            if(!InLand(ca,12)||!InLand(cb,12))return false;
            var mid=Middle(ca,cb);
            int mark=plan.Lines.Count;
            var left=Try(a,mid,start.Type,"Through curve",ca,allowTip:true);
            if(left==null)return false;
            var right=Try(mid,b,start.Type,"Join through routes",cb);
            if(right==null){Undo(mark);return false;}
            plan.Routes[plan.Lines[mark]]=plan.Routes[plan.Lines[mark+1]]=start.Route;
            trunk.Add(left);trunk.Add(right);
            return true;
        }

        MapPoint? Steering(MapPoint a,MapPoint b,Vector2? from,Vector2? to,int salt)
        {
            if(curve<=0||Lab.I("planBends")==0)return null;
            var dir=Axis(a,b);
            var normal=LeftOf(dir);
            double length=SpanLength(a,b);
            double Steer(Vector2 forward)=>.5*Vector2.Dot(normal,forward)/Math.Max(.2,Math.Abs(Vector2.Dot(dir,forward)));
            double skew=from.HasValue?Steer(from.Value):0;
            if(to.HasValue)skew=(skew+Steer(to.Value))*(from.HasValue?.5:1);
            if(!from.HasValue&&!to.HasValue)
            {
                if(RollAt(salt)>Lab.Fraction("planBends"))return null;
                skew=Signed(salt+99)*.2;
            }
            double limit=Math.Min(.28,.21*curve);
            // A tight arrival needs a shorter handle, not a clipped tangent.
            // Move the control toward the inherited end to keep that bearing.
            double station=.5;
            if(Math.Abs(skew)>limit&&from.HasValue!=to.HasValue)
            {
                double handle=Math.Max(.19,.5*limit/Math.Abs(skew));
                station=from.HasValue?handle:1-handle;
            }
            skew=Math.Clamp(skew,-limit,limit);
            return Math.Abs(skew)<.006?null:Offset(BetweenPoints(a,b,station),normal,length*skew);
        }

        bool Clear(Alignment path,double at,bool reuse=false)
        {
            if(at<34||at>path.Length-34)return false;
            var (p,d)=path.Find(at);
            double travel=p.Travel(d);
            double spacing=Role(p.Road) switch{
                RoadType.Arterial=>Lab.D("arterialJunction"),RoadType.Collector=>Lab.D("collectorJunction"),
                _=>Lab.D("localJunction")};
            // Leave room for the next tract to join a major road at its
            // current dead end, even while that neighbor is still empty.
            double endMargin=Major(Role(p.Road))?Math.Max(spacing+1,31):31;
            if(travel<endMargin||travel>p.Road.Length-endMargin)return false;
            foreach(var j in p.Road.Junctions)
            {
                double gap=Math.Abs(j.Roads[p.Road]-travel);
                if(gap<spacing+1&&(!reuse||gap>1||j.Arms.Length>=4))return false;
            }
            var point=path.At(at);
            return sim.workplaces.All(w=>DistanceSquared(point,w.site.Point)>55*55);
        }

        bool JoinSpine(Approach input)
        {
            double near=trunk.Nearest(input.Point);
            // Slide toward the projected approach before trying a square T.
            double offset=Projection(input.Point,trunk.At(near),input.Heading);
            double forward=trunk.Nearest(Offset(input.Point,input.Heading,Math.Max(0,offset)));
            double drift=Math.Clamp((forward-near)/trunk.Length*.65,-.25,.25);
            var choices=new List<(double score,double at,MapPoint? via)>();
            foreach(double change in new[]{drift,0,.1,-.1,.21,-.21,.32,-.32,.42,-.42})
            {
                double at=Math.Clamp(near+change*trunk.Length,.16*trunk.Length,.84*trunk.Length);
                if(!Clear(trunk,at))continue;
                var a=trunk.At(at);
                var via=Steering(a,input.Point,null,input.Heading,246);
                double turn=Vector2.Angle(input.Heading,Axis(input.Point,via??a));
                double skew=Math.Abs(Vector2.Dot(Axis(a,via??input.Point),trunk.Heading(at)));
                if(skew>.69)continue;
                choices.Add((turn+skew*11+Math.Abs(change-drift)*13,at,via));
            }
            foreach(var (_,at,via) in choices.DistinctBy(c=>c.at).OrderBy(c=>c.score).Take(3))
            {
                var a=trunk.At(at);
                int side=Cross(trunk.Heading(at),Axis(a,input.Point))>0?1:-1;
                var road=Fit(a,input.Point,input.Type,"Join neighboring approach",via);
                if(road==null)continue;
                plan.Routes[plan.Lines[^1]]=input.Route;
                branches.Add((side,at,road,input.Route));
                return true;
            }
            Problem??="No safe junction for the neighboring approach";
            return false;
        }

        void Branches()
        {
            // Give a cross-town route first choice of a junction. A second
            // arm can carry it on through that same junction or begin at an
            // offset T. On smaller sites a single branch may suffice.
            var options=new List<(double score,Border edge,MapPoint point,int side,double at)>();
            foreach(var s in cell.Sides.Where(Vacant))
            {
                var p=s.At(.5+.16*Signed(s.Other.X+441));
                double at=Math.Clamp(trunk.Nearest(p),trunk.Length*.25,trunk.Length*.75);
                var dir=Axis(trunk.At(at),p);
                double normal=Cross(trunk.Heading(at),dir);
                if(Math.Abs(normal)<.70||SpanLength(trunk.At(at),p)<185)continue;
                double ahead=Vector2.Dot(dir,Axis(p,sim.FlowLand(s.Other).Center));
                double score=Math.Abs(normal)+.55*ahead+.3*RollAt(514+s.Other.X)-
                    .32*Math.Abs(.5-at/trunk.Length);
                options.Add((score,s,p,Math.Sign(normal),at));
            }
            bool needArterial=trunkType!=RoadType.Arterial&&branches.All(b=>b.road.Road.type!=RoadType.Arterial);
            if(needArterial)
            {
                double radius=1609.344*(.42*Lab.D("arterialCore")+.58*Lab.D("arterialEdge"));
                needArterial=!sim.map.Roads.PathsNear(cell.Center,radius).Any(p=>
                    p.Road.type==RoadType.Arterial&&SpanLength(cell.Center,p.Nearest(cell.Center).Point)<radius);
            }
            foreach(var (_,edge,p,side,near) in options.OrderByDescending(v=>v.score))
            {
                if(branches.Exists(b=>b.side==side))continue;
                var cross=branches.FirstOrDefault(b=>b.side==-side);
                bool opposite=cross.road!=null;
                if(opposite&&site.X!=0&&SpanLength(trunk.At(near),p)<Lab.D("collectorEdge")*(.62+.94*RollAt(590+side)))continue;
                bool aligned=opposite&&Math.Abs(cross.at-near)<trunk.Length*.32&&
                    (site.X==0||cross.road.Road.type==RoadType.Arterial||RollAt(367)<.58);
                foreach(double tweak in new[]{0,.11,-.11,.21,-.21})
                {
                    double at=aligned&&tweak==0?cross.at:Math.Clamp(near+tweak*trunk.Length,trunk.Length*.2,trunk.Length*.8);
                    bool carry=aligned&&Math.Abs(at-cross.at)<1;
                    if(!Clear(trunk,at,carry))continue;
                    var a=trunk.At(at);
                    var dir=Axis(a,p);
                    if(Math.Abs(Vector2.Dot(trunk.Heading(at),dir))>.66)continue;
                    Vector2? incoming=carry?-cross.road.Stations[0].Direction:null;
                    if(carry&&Vector2.Dot(incoming.Value,dir)<.7)continue;
                    var role=carry?cross.road.Road.type:needArterial?RoadType.Arterial:RoadType.Collector;
                    var via=Steering(a,p,incoming,null,350+side);
                    var link=Fit(a,p,role,carry?"Carry cross-town route":"Cross-town branch",via,allowTip:true);
                    if(link==null)continue;
                    int route=carry?cross.route:++nextRoute;
                    branches.Add((side,at,link,route));
                    Exit(edge,link,route);
                    needArterial=false;
                    break;
                }
            }
        }
    }
}
