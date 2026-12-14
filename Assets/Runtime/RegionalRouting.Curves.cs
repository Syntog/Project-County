using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation
{
    internal sealed partial class RegionalRouting
    {
        // Fit both horizontal and vertical alignment before publishing any
        // road. A turn shortens the climb, so fixing every cut point to the
        // raw ground separately would restore the sharpest corners on hills.
        internal List<RoadRecord> RoundCorners(List<RoadRecord> route,out MapPoint? blocked)
        {
            blocked=null;
            var result=new List<RoadRecord>(route.Count*2);
            for(int first=0;first<route.Count;)
            {
                int end=first;
                while(end<route.Count&&route[end].structure==RoadStructure.Surface)end++;
                if(end-first<2)
                {
                    result.Add(route[first++]);
                    continue;
                }
                int start=result.Count;
                for(int attempt=0;attempt<4;attempt++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var a=route[first].Start;
                    var type=route[first].type;
                    bool fit=true;
                    for(int j=first+1;j<end;j++)
                    {
                        var apex=route[j].Start;
                        var b=route[j].End;
                        if(Turn(a,apex,b,type,attempt,result))
                            a=result[^1].End;
                        else
                        {
                            double cosine=((apex.X-a.X)*(b.X-apex.X)+(apex.Z-a.Z)*(b.Z-apex.Z))/
                                (Distance(a,apex)*Distance(apex,b));
                            if(cosine<.989)
                            {
                                blocked=apex;
                                fit=false;
                                break;
                            }
                            result.Add(Road(a,apex,type));
                            a=apex;
                        }
                    }
                    result.Add(Road(a,route[end-1].End,type));
                    if(fit&&FitGrade(result,start,route[first].y0,route[end-1].y1,type))break;
                    result.RemoveRange(start,result.Count-start);
                    if(attempt==3)
                    {
                        blocked??=route[(first+end)/2].Start;
                        return null;
                    }
                }
                first=end;
            }
            return result;
        }

        static double MinimumRadius(RoadType type)=>type switch
        {
            RoadType.RegionalHighway=>44,
            RoadType.PavedCounty=>28,
            _=>18
        };

        bool Turn(MapPoint a,MapPoint apex,MapPoint b,RoadType type,int attempt,List<RoadRecord> result)
        {
            double first=Distance(a,apex),last=Distance(apex,b);
            double ux=(apex.X-a.X)/first,uz=(apex.Z-a.Z)/first;
            double vx=(b.X-apex.X)/last,vz=(b.Z-apex.Z)/last;
            double cross=ux*vz-uz*vx;
            double turn=Math.Atan2(Math.Abs(cross),ux*vx+uz*vz);
            if(turn<.10||Math.PI-turn<.001)return false;
            double half=turn*.5,tangent=Math.Tan(half);
            double minimum=MinimumRadius(type);
            double room=Math.Min(first-16,Math.Min(last-16,last*.46));
            if(room<8)return false;
            double preferred=Math.Min(440,Math.Min(first,last)*.40);
            double target=Math.Max(minimum*tangent,Math.Max(11,preferred*Math.Pow(.53,attempt)));
            double side=Math.Sign(cross);
            for(double trim=Math.Min(room,target);trim>=8;)
            {
                double radius=trim/tangent;
                bool bulb=radius<minimum-.001;
                if(bulb)
                {
                    // A very tight reversal cannot fit an inside circle. Flare
                    // out on each side to leave space for the returning lane.
                    if(turn<2.15)return false;
                    radius=Math.Max(minimum,Math.Min(48,trim*.46));
                }
                var p=Mix(apex,a,trim/first);
                var q=Mix(apex,b,trim/last);
                double direction=Math.Atan2(uz,ux);
                int mark=result.Count;
                result.Add(Road(a,p,type));
                bool ok;
                if(bulb)
                {
                    double spread=(trim*Math.Cos(half)/radius+Math.Sin(half))*.5;
                    double outward=Math.PI-half-Math.Asin(Math.Clamp(spread,0,1));
                    ok=Arc(-side*outward)&&Arc(side*(turn+2*outward))&&Arc(-side*outward);
                }
                else ok=Arc(side*turn);
                if(ok&&Distance(p,q)<.01)return true;
                result.RemoveRange(mark,result.Count-mark);
                if(bulb||radius<=minimum+.001)break;
                trim=Math.Max(minimum*tangent,trim*.59);

                // One cubic per quarter circle or less, with the exact tangent
                // on both ends. Mesh, route graph, terrain and overlays use it.
                bool Arc(double sweep)=>AppendArc(result,type,ref p,ref direction,radius,sweep);
            }
            return false;
        }

        bool AppendArc(List<RoadRecord> result,RoadType type,ref MapPoint p,ref double direction,double radius,double sweep)
        {
            int parts=(int)Math.Ceiling(Math.Abs(sweep)/(Math.PI*.5+.000001));
            double delta=sweep/parts;
            double r=radius*Math.Sign(delta);
            double handle=4*radius*Math.Tan(Math.Abs(delta)*.25)/3;
            for(int k=0;k<parts;k++)
            {
                double after=direction+delta;
                double x=Math.Cos(direction),z=Math.Sin(direction);
                double ex=Math.Cos(after),ez=Math.Sin(after);
                var point=new MapPoint(p.X+(ez-z)*r,p.Z+(x-ex)*r);
                if(Distance(p,point)<Math.Max(12.1,RoadProfile.For(type).HalfWidth*2.56))return false;
                var bend=Road(p,point,type);
                bend.curved=bend.cubic=true;
                bend.bendX=p.X+x*handle;bend.bendZ=p.Z+z*handle;
                bend.controlX=point.X-ex*handle;bend.controlZ=point.Z-ez*handle;
                var path=new RoadNetwork.Path(bend);
                foreach(var s in path.Stations)
                {
                    if(!Inside(s.Point,path.Profile.HalfWidth)||DryDistance(s.Point)<path.Profile.HalfWidth+3||
                        DryDistance(s.Offset(path.Profile.HalfWidth))<3||DryDistance(s.Offset(-path.Profile.HalfWidth))<3)return false;
                }
                result.Add(bend);
                direction=after;p=point;
            }
            return true;
        }

        // The street end is fixed. A single corner fillet here would cut
        // into the last block. Turn out tangent to the street, then ease
        // back onto the original surveyed line before the next bend or span.
        internal void AlignStreet(List<RoadRecord> route,bool start,MapPoint center)
        {
            int index=start?0:route.Count-1;
            var road=route[index];
            if(road.curved||road.structure!=RoadStructure.Surface)return;
            var gate=start?road.Start:road.End;
            var far=start?road.End:road.Start;
            double length=Distance(gate,far);
            double x=gate.X-center.X,z=gate.Z-center.Z;
            double dx=far.X-gate.X,dz=far.Z-gate.Z;
            double turn=Math.Atan2(x*dz-z*dx,x*dx+z*dz);
            if(Math.Abs(turn)<.008)return;
            var type=road.type;
            double room=(length-18)/(route.Count==1?2:1);
            double target=type==RoadType.RegionalHighway?440:type==RoadType.PavedCounty?340:270;
            var fitted=new List<RoadRecord>(5);
            for(double run=Math.Min(room,target);run>=32;run*=.64)
            {
                // Solve the two arc radii from the common tangent angle and
                // the available straight. A shorter entrance can use more
                // reverse curvature without making the main bend too tight.
                for(double ratio=.25;ratio<.65;ratio+=.15)
                {
                    double reverse=turn*ratio;
                    double rise=1-Math.Cos(turn);
                    double r1=run/(Math.Abs(Math.Sin(turn))+rise/Math.Tan(Math.Abs(reverse)*.5));
                    double r2=r1*(rise/(1-Math.Cos(reverse))-1);
                    if(Math.Min(r1,r2)<MinimumRadius(type)+.5)continue;
                    var cut=Mix(gate,far,run/length);
                    var p=start?gate:cut;
                    double direction=start?Math.Atan2(z,x):Math.Atan2(-dz,-dx);
                    fitted.Clear();
                    if(!start)fitted.Add(Road(far,cut,type));
                    if(start)
                    {
                        if(!AppendArc(fitted,type,ref p,ref direction,r1,turn+reverse)||
                            !AppendArc(fitted,type,ref p,ref direction,r2,-reverse))continue;
                        fitted.Add(Road(cut,far,type));
                    }
                    else if(!AppendArc(fitted,type,ref p,ref direction,r2,reverse)||
                        !AppendArc(fitted,type,ref p,ref direction,r1,-turn-reverse))continue;
                    if(Distance(p,start?cut:gate)>.01||!FitGrade(fitted,0,road.y0,road.y1,type))continue;
                    route.RemoveAt(index);
                    route.InsertRange(index,fitted);
                    return;
                }
            }
        }

        struct Elevation
        {
            internal double Ground,Low,High,Step;
        }

        // Find the reachable height interval at each station. Then work
        // backwards from the next fixed bridge or town, staying near natural
        // ground while preserving a continuous, grade-limited profile.
        bool FitGrade(List<RoadRecord> route,int first,float from,float to,RoadType type)
        {
            double grade=type==RoadType.RuralGravel?.1235:(RoadProfile.For(type).RecommendedGrade+2)*.01;
            double limit=type==RoadType.RuralGravel?27:12;
            var samples=new List<Elevation>{new(){Ground=from,Low=from,High=from}};
            for(int i=first;i<route.Count;i++)
            {
                var road=route[i];
                var path=road.cubic?new RoadNetwork.Path(road):null;
                double length=path?.Length??Distance(road.Start,road.End);
                int count=Math.Clamp((int)Math.Ceiling(length/(road.cubic?10:96)),2,255);
                double step=length*grade/count;
                road.groundProfile=new float[count+1];
                route[i]=road;
                for(int j=1;j<=count;j++)
                {
                    bool last=i==route.Count-1&&j==count;
                    double t=j/(double)count;
                    var p=path==null?Mix(road.Start,road.End,t):path.At((float)(length*t)).Point;
                    double ground=last?to:terrain.GroundHeight(p)+.45f;
                    double allowance=last?0:limit;
                    var prior=samples[^1];
                    double low=Math.Max(ground-allowance,prior.Low-step);
                    double high=Math.Min(ground+allowance,prior.High+step);
                    if(high<low-.001)return false;
                    samples.Add(new Elevation{Ground=ground,Low=low,High=high,Step=step});
                }
            }
            int at=samples.Count-1;
            double height=to;
            for(int i=route.Count-1;i>=first;i--)
            {
                var road=route[i];
                var profile=road.groundProfile;
                road.y1=profile[^1]=(float)height;
                for(int j=profile.Length-2;j>=0;j--)
                {
                    double step=samples[at--].Step;
                    var s=samples[at];
                    double low=Math.Max(s.Low,height-step),high=Math.Min(s.High,height+step);
                    height=Math.Max(low,Math.Min(high,s.Ground));
                    profile[j]=(float)height;
                }
                road.y0=profile[0];
                route[i]=road;
            }
            return true;
        }
    }
}
