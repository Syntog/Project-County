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
        // Local streets fill the gaps between the actual main roads. The gaps
        // on opposite sides can have different lengths, depths and directions.
        bool ResidentialStreets()
        {
            aim=(2*Math.Sqrt(Lab.D("planLots")*4046.8564*1.6)+17)*Math.Pow(Lab.D("localLength")*.01,.56);
            aim=Math.Max(aim,Math.Max(Lab.D("localJunction")+15,Lab.D("collectorJunction")+14));
            int built=0;
            foreach(int side in new[]{1,-1})
            {
                double first=0;
                Road left=null;
                int salt=side==1?2000:9000;
                foreach(var b in branches.Where(b=>b.side==side).OrderBy(b=>b.at))
                {
                    if(FillGap(first,b.at,left,b.road,side,salt))built++;
                    first=b.at;left=b.road;salt+=1200;
                }
                if(FillGap(first,trunk.Length,left,null,side,salt))built++;
            }
            if(built==0){Problem??="No space for a connected residential block";return false;}
            plan.Pattern=avenues==0?"Branching streets":pockets==0?"Curving avenues":
                branches.Count==2?"Cross-town neighborhoods":branches.Count==1?"Collector and crescents":"Staggered loops";
            return true;
        }

        bool FillGap(double start,double end,Road first,Road second,int side,int salt)
        {
            if(Pocket(start,end,first,second,side,salt))return true;
            // A narrow wedge beside a skew junction may not take a full
            // return loop. Close it with an arc between its two main streets.
            var arm=first??second;
            if(arm!=null&&end-start>=136)
            {
                var link=new Alignment();link.Add(arm);
                var root=first==null?end:start;
                int direction=first==null?-1:1;
                foreach(double t in new[]{.77,.67,.57,.85,.47})
                {
                    double station=root+direction*(end-start)*t;
                    double along=Math.Min((end-start)*t,arm.Length*t);
                    if(!Clear(trunk,station)||!Clear(link,along)||along<83)continue;
                    var a=trunk.At(station);var b=link.At(along);
                    var corner=trunk.At(root);
                    var tip=new MapPoint(a.X+b.X-corner.X,a.Z+b.Z-corner.Z);
                    var bend=BetweenPoints(Middle(a,b),tip,.82);
                    if(!InLand(a,30)||!InLand(b,30)||!InLand(bend,25)||SpanLength(a,b)<95)continue;
                    var street=Fit(a,b,RoadType.LocalStreet,"Corner crescent",
                        curve>0&&Lab.I("planBends")>0?bend:null);
                    if(street==null)continue;
                    pockets++;
                    return true;
                }
            }
            if(end-start<260)return false;
            // A short U can fit a bank with restricted ends (such as both
            // jobs on a small initial plat). Use interior entrances instead.
            for(int i=0;i<6;i++)
            {
                double lo=start+(end-start)*(.15+.055*(i%3));
                double hi=lo+(end-start)*(i<3?.49:.61);
                if(!Clear(trunk,lo)||!Clear(trunk,hi))continue;
                var a=trunk.At(lo);var b=trunk.At(hi);
                var normal=LeftOf(Axis(a,b))*side;
                double reach=Math.Min(ReachToEdge(a,normal),ReachToEdge(b,normal));
                double depth=Math.Min(reach-45,aim*1.55);
                if(depth<87)continue;
                var c=Offset(a,normal,depth);var d=Offset(b,normal,depth);
                if(!InLand(c)||!InLand(d))continue;
                int mark=plan.Lines.Count;
                if(Fit(a,c,RoadType.LocalStreet,"Court entrance",allowTip:true)!=null&&
                    Fit(b,d,RoadType.LocalStreet,"Court entrance",allowTip:true)!=null&&
                    Fit(c,d,RoadType.LocalStreet,"Court return",Bow(c,d,salt+93))!=null)
                {pockets++;return true;}
                Undo(mark);
            }
            return false;
        }

        // Distance to the first edge of the convex reservation in a given
        // direction. Streets may turn before reaching it. Never push a local
        // through a neighbor's future building sites to finish a block.
        double ReachToEdge(MapPoint origin,Vector2 ray)
        {
            double limit=double.MaxValue;
            var previous=plan.Corners[^1];
            foreach(var p in plan.Corners)
            {
                var inside=LeftOf(Axis(previous,p));
                double d=Projection(previous,origin,inside);
                if(d<-.01)return 0;
                double speed=-Vector2.Dot(ray,inside);
                if(speed>1e-5)limit=Math.Min(limit,d/speed);
                previous=p;
            }
            return limit;
        }

        bool InLand(MapPoint p,double margin=25)
        {
            var previous=plan.Corners[^1];
            foreach(var v in plan.Corners)
            {
                if(Projection(previous,p,LeftOf(Axis(previous,v)))<margin)return false;
                previous=v;
            }
            return true;
        }

        void Undo(int mark)
        {
            while(plan.Lines.Count>mark)
            {
                if(!trial.Remove(--next))throw new InvalidOperationException("Missing trial street.");
                plan.Grants.Remove(plan.Lines[^1]);
                plan.Lines.RemoveAt(plan.Lines.Count-1);
            }
        }

        readonly record struct Leg(double At,Alignment Path)
        {
            internal MapPoint Tip=>Path.At(Path.Length);
        }

        Leg Entrance(double edge,double other,Road arm,Road acrossArm,int side,int salt,bool loop)
        {
            int sign=Math.Sign(other-edge);
            double width=Math.Abs(other-edge);
            if(arm!=null)
            {
                double reserve=Math.Min(arm.Length*.25,42+34*RollAt(salt));
                var path=new Alignment();path.Add(arm);
                // The other side may already meet this road. Reuse that T
                // exactly or choose a genuinely separate landing farther in.
                for(double d=arm.Length-reserve;d>=95;d-=18)
                {
                    double at=d;
                    foreach(var node in arm.Junctions)
                        if(Math.Abs(node.Roads[arm]-d)<38&&node.Arms.Length==3)at=node.Roads[arm];
                    if(!Clear(path,at,true)||!InLand(path.At(at),30))continue;
                    var lane=new Alignment();
                    lane.Add(arm,0,at);
                    return new(edge,lane);
                }
                return default;
            }

            double inset=Math.Min(width*.24,Math.Max(54,aim*(.46+.45*RollAt(salt))));
            for(int i=0;i<11;i++)
            {
                double change=i==0?0:(i%2==1?1:-1)*((i+1)/2)*25;
                double at=edge+sign*(inset+change);
                if(inset+change<43||inset+change>width*.44||!Clear(trunk,at))continue;
                var start=trunk.At(at);
                if(!InLand(start,36))continue;
                var normal=LeftOf(trunk.Heading(at))*side;
                double offset=Signed(salt+1)*.21;
                if(acrossArm!=null)
                    offset+=.62*Vector2.Dot(Axis(acrossArm.Road.Start,acrossArm.Road.End),trunk.Heading(at));
                double depth=0;
                Vector2 direction=default;
                double best=0;
                foreach(double turn in new[]{offset,offset+.29,offset-.29,sign*.48,-sign*.48,0})
                {
                    if(Math.Abs(turn)>.61)continue;
                    var ray=(normal+trunk.Heading(at)*(float)turn).normalized;
                    double reach=ReachToEdge(start,ray);
                    double score=Math.Min(reach,scale*.56)-Math.Abs(turn-offset)*scale*.29;
                    if(acrossArm!=null)
                    {
                        var probe=Offset(start,ray,Math.Min(reach-48,scale*.5));
                        var adjacent=acrossArm.Nearest(probe).Point;
                        double gap=sign*Projection(probe,adjacent,trunk.Heading(at));
                        score-=Math.Max(0,Math.Min(205,width*.52)-gap)*1.4;
                    }
                    if(score<=best)continue;
                    best=score;depth=reach;direction=ray;
                }
                if(depth<142)continue;
                double length=Math.Min(depth-(39+RollAt(salt+2)*34),scale*(.49+.16*RollAt(salt+3)));
                var end=Offset(start,direction,length);
                while(length>100&&(!InLand(end,34)||acrossArm!=null&&
                    sign*Projection(end,acrossArm.Nearest(end).Point,trunk.Heading(at))<105))
                {length-=17;end=Offset(start,direction,length);}
                if(length<98||!InLand(end,30))continue;
                var via=Bow(start,end,salt+4);
                if(via.HasValue&&!InLand(via.Value))via=null;
                var road=Fit(start,end,RoadType.LocalStreet,loop?"Crescent entrance":"Feeder street",via,allowTip:true);
                if(road==null)continue;
                var path=new Alignment();path.Add(road);
                return new(at,path);
            }
            return default;
        }

        bool Pocket(double start,double end,Road first,Road second,int side,int salt)
        {
            if(end-start<173)return false;
            int mark=plan.Lines.Count;
            bool loop=RollAt(salt)<Lab.Fraction("planLoops");
            var left=Entrance(start,end,first,second,side,salt+10,loop);
            if(left.Path==null)return false;
            var right=Entrance(end,start,second,first,side,salt+20,loop);
            if(right.Path==null||right.At-left.At<90||SpanLength(left.Tip,right.Tip)<86)
            {Undo(mark);return false;}
            var outer=ReturnStreet(left,right,side,salt+30,loop);
            if(outer==null){Undo(mark);return false;}

            double width=(right.At-left.At+outer.Length)*.5;
            double depth=(left.Path.Length+right.Path.Length)*.5;
            var banks=new List<(Alignment path,double lo,double hi)>
                {(trunk,left.At,right.At),(outer,0,outer.Length)};
            var arms=new List<(Alignment path,double lo,double hi)>
                {(left.Path,0,left.Path.Length),(right.Path,0,right.Path.Length)};
            // Some streets follow the main road, others fan out from it.
            // Partition once in that direction, then independently place
            // staggered T junctions in each remaining strip of land.
            bool along=RollAt(salt+40)<(loop?.68:.35)+Math.Clamp((width-depth)/1200,-.23,.23);
            if(along){avenues++;Divide(arms,banks,depth,width,loop,salt+60);}
            else {pockets++;Divide(banks,arms,width,depth,loop,salt+60);}
            return true;
        }

        Alignment ReturnStreet(Leg left,Leg right,int side,int salt,bool loop)
        {
            var a=left.Tip;var b=right.Tip;
            var mid=Middle(a,b);
            var axis=Axis(a,b);
            var normal=LeftOf(axis)*side;
            double width=SpanLength(a,b);
            double room=ReachToEdge(mid,normal);
            double bow=Math.Min(room-50,width*(.16+.22*RollAt(salt)));
            bool swept=curve>0&&RollAt(salt+1)<Lab.Fraction("planBends");
            var path=new Alignment();
            if(room>145&&width>285&&(loop||room>210))
            {
                // A dogleg can follow a deep taper that a straight chord
                // would leave empty. Each arm has its own bearing.
                double gain=Math.Min(room-(56+35*RollAt(salt+2)),width*.33);
                var shoulder=Offset(Offset(mid,normal,gain),axis,Signed(salt+3)*width*.115);
                int mark=plan.Lines.Count;
                if(InLand(shoulder,36))
                {
                    var l=Fit(a,shoulder,RoadType.LocalStreet,"Bending return",swept?Bow(a,shoulder,salt+4):null,allowTip:true);
                    var r=l==null?null:Fit(shoulder,b,RoadType.LocalStreet,"Bending return",swept?Bow(shoulder,b,salt+5):null);
                    if(r!=null){path.Add(l);path.Add(r);return path;}
                    Undo(mark);
                }
            }
            MapPoint? control=null;
            if(swept&&bow>0)
            {
                var p=Offset(mid,normal,bow*Math.Min(curve,1.2));
                if(InLand(p))control=p;
            }
            var road=Fit(a,b,RoadType.LocalStreet,loop?"Crescent return":"Neighborhood avenue",control);
            if(road==null)return null;
            path.Add(road);
            return path;
        }

        void Divide(List<(Alignment path,double lo,double hi)> edges,
            List<(Alignment path,double lo,double hi)> bounds,double across,double along,bool loop,int salt)
        {
            int sections=Math.Clamp((int)Math.Round(across/aim*(.88+.24*RollAt(salt))),1,11);
            if(loop&&sections>2&&RollAt(salt+1)<.55)sections--;
            var splits=new List<(Alignment path,double lo,double hi)>{bounds[0]};
            for(int i=1;i<sections;i++)
            {
                var path=Cut(edges[0],edges[1],i/(double)sections,sections,salt+20*i,false);
                if(path!=null)splits.Add((path,0,path.Length));
            }
            splits.Add(bounds[^1]);
            for(int i=1;i<splits.Count;i++)
            {
                var a=splits[i-1];var b=splits[i];
                double length=((a.hi-a.lo)+(b.hi-b.lo))*.5;
                double target=aim*(1.26+.55*RollAt(salt+400+i));
                int count=Math.Clamp((int)Math.Round((length*.8+along*.2)/target),1,10);
                if(loop&&count>2&&RollAt(salt+430+i)<.52)count--;
                for(int k=1;k<count;k++)
                    Cut(a,b,k/(double)count,count,salt+500+36*i+3*k,loop);
            }
        }

        Alignment Cut((Alignment path,double lo,double hi) a,(Alignment path,double lo,double hi) b,
            double fraction,int divisions,int salt,bool court)
        {
            double shift=Signed(salt)*.22/divisions;
            double drift=Signed(salt+1)*.18/divisions;
            foreach(double nudge in new[]{0,.24,-.24,.42,-.42})
            {
                double u=fraction+shift+nudge/divisions;
                double start=a.lo+u*(a.hi-a.lo);
                double end=b.lo+(u+drift)*(b.hi-b.lo);
                if(start-a.lo<39||a.hi-start<39||end-b.lo<39||b.hi-end<39||
                   !Clear(a.path,start)||!Clear(b.path,end))continue;
                var p=a.path.At(start);var q=b.path.At(end);
                var dir=Axis(p,q);
                if(SpanLength(p,q)<72||Math.Abs(Vector2.Dot(dir,a.path.Heading(start)))>.65||
                    Math.Abs(Vector2.Dot(dir,b.path.Heading(end)))>.65)continue;
                if(court&&SpanLength(p,q)>158&&RollAt(salt+3)<Lab.Fraction("turnaround"))
                {
                    if(Court(p,BetweenPoints(p,q,.61)))return null;
                }
                var control=Bow(p,q,salt+2);
                if(control.HasValue&&!InLand(control.Value))control=null;
                var road=Fit(p,q,RoadType.LocalStreet,"Residential cross street",control);
                if(road==null)return null;
                var path=new Alignment();path.Add(road);
                return path;
            }
            return null;
        }
    }
}
