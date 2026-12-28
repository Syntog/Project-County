using System;
using System.Linq;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;
using Lab=RoadLab.Tuning;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    // Use a fan of short chords along the actual frontage. A rectangular
    // envelope would leave gaps and corner overlaps on curving streets.
    internal static Paths64 FrontStrip(Road road,int side,double from,double to,double depth,double gap=0)
    {
        var ring=new List<FarmVertex>();
        double front=FrontOffset(road)+gap;
        int steps=road.Road.curved?Math.Max(2,(int)Math.Ceiling((to-from)/12)):1;
        for(int i=0;i<=steps;i++)
        {
            var at=road.At((float)(from+(to-from)*i/steps));
            ring.Add(new FarmVertex(at.Offset((float)(side*front))));
            ring.Insert(0,new FarmVertex(at.Offset((float)(side*(front+depth)))));
        }
        return new Paths64{Land.Path(ring)};
    }

    sealed partial class PlanSurvey
    {
        // Trace only the private preview. Count accessible rows and measure
        // the space left behind them before the crew commits to the plan.
        void TestBlocks(int first)
        {
            var preview=new RoadBlocks();
            foreach(var _ in preview.Trace(trial)){}
            double target=Lab.D("planLots"),depth=Math.Sqrt(target*4046.8564*1.65);
            double examined=0,served=0;
            var options=new List<(RoadBlocks.Face face,int gain,MapPoint a,MapPoint b)>();
            foreach(var f in preview.Faces)
            {
                if(f.Area<target||!f.Edges.Any(e=>e.Street.Road.id>=first)||!f.Box.Overlaps(plan.District.Bounds))continue;
                var land=Clipper.Intersect(f.Land,plan.District.Shape,FillRule.NonZero);
                if(Land.Acres(land)<target)continue;
                if(plan.Excluded.Count>0)land=Clipper.Difference(land,plan.Excluded,FillRule.NonZero);
                double acres=Land.Acres(land);
                if(acres<target)continue;
                var strips=new Paths64();
                var sides=new List<(RoadBlocks.Edge edge,double start,double length)>();
                foreach(var edge in f.Edges)
                {
                    if(edge.Street.Road.type==RoadType.Arterial)continue;
                    double lo=Math.Min(edge.From,edge.To),hi=Math.Max(edge.From,edge.To);
                    if(hi-lo<30)continue;
                    strips.AddRange(FrontStrip(edge.Street,edge.Side,lo+6,hi-6,depth));
                    sides.Add((edge,lo,hi-lo));
                }
                var core=Clipper.Difference(land,strips,FillRule.NonZero);
                double left=Land.Acres(core);
                plan.TestBlocks++;examined+=acres;served+=acres-left;
                plan.TestLots+=(int)Math.Floor((acres-left)/target);
                if(left<target*Lab.I("infillYield")||1-left/acres>=Lab.Fraction("fillGoal")||
                   Lab.I("infillRoads")==0||sides.Count>32)continue;
                // Join two opposite banks across the inaccessible interior.
                // Rank by additional lots after paying for the pavement.
                int best=Lab.I("infillYield")-1;
                MapPoint a=default,b=default;
                foreach(var x in sides)
                foreach(var y in sides)
                {
                    if(x.edge.Street.Road.id>=y.edge.Street.Road.id||Math.Min(x.length,y.length)<depth*2.5)continue;
                    foreach(double t in new[]{.5,.38,.62})
                    {
                        var sa=x.edge.Street.At((float)(x.start+t*x.length));
                        var sb=y.edge.Street.At((float)(y.start+(x.edge.Side==y.edge.Side?1-t:t)*y.length));
                        var p=sa.Point;var q=sb.Point;
                        if(!InLand(p,18)||!InLand(q,18))continue;
                        var dir=Axis(p,q);
                        if(Cross(sa.Direction,dir)*x.edge.Side<.83||Cross(sb.Direction,dir)*y.edge.Side>-.83)continue;
                        double span=SpanLength(p,q);
                        if(span<100||span>1100)continue;
                        int cells=0;
                        bool inside=true;
                        for(double d=20;d<span-18;d+=15)
                        {
                            var mid=Offset(p,dir,d);
                            if(!Land.Contains(land,mid)){inside=false;break;}
                            foreach(double lateral in new[]{-.75,-.25,.25,.75})
                                if(Land.Contains(core,Offset(mid,LeftOf(dir),depth*lateral)))cells++;
                        }
                        int gain=(int)Math.Floor((cells*15*depth*.5-span*16)/(target*4046.8564));
                        if(inside&&gain>best){best=gain;a=p;b=q;}
                    }
                }
                if(best>=Lab.I("infillYield"))options.Add((f,best,a,b));
            }
            plan.TestCoverage=examined<=0?0:served/examined;
            foreach(var (_,gain,a,b) in options.OrderByDescending(x=>x.gain))
            {
                if(plan.InfillStreets>=Lab.I("infillRoads"))break;
                if(Try(a,b,RoadType.LocalStreet,"Open deep block for about "+gain+" additional lots")==null)continue;
                plan.InfillStreets++;
                plan.TestLots+=gain;
            }
        }
    }

    static TownHome Detached(LotSite site,Paths64 shape,double frontage,double setback,string kind)
    {
        var entry=site.Road.At(site.Travel);
        var at=entry.Offset(site.Side*(FrontOffset(site.Road)+(float)setback+6));
        var look=new Vector2(entry.Direction.y*site.Side,-entry.Direction.x*site.Side);
        return new TownHome{x=at.X,z=at.Z,heading=Mathf.Atan2(look.x,look.y)*Mathf.Rad2Deg,
            type=HousingType.House,parcel=new TownParcel{roadId=site.Road.Road.id,boundary=Land.Rings(shape),template=kind,
                accessX=entry.Point.X,accessZ=entry.Point.Z,frontage=(float)frontage,stories=1,
                buildingWidth=12,buildingDepth=12}};
    }
    static bool PadFits(TownHome home,LotSite site,Paths64 shape)
    {
        var at=site.Road.At(site.Travel);
        var pad=new Paths64{Land.Path(BuildingCorners(home.Point,at.Direction,home.parcel.buildingWidth+1,home.parcel.buildingDepth+1))};
        return Clipper.Difference(pad,shape,FillRule.NonZero).Count==0;
    }

    // Fit remaining runs of continuous frontage, then try the cross streets.
    // Recompute depth against the remaining land at every proposed entrance.
    IEnumerable<byte> RecoverRows(BlockLayout layout,Paths64 source,Func<MapPoint,bool> wet)
    {
        var setting=layout.Trial.Settings;
        double target=setting.acres;
        double area=target*4046.8564;
        double natural=Math.Sqrt(area*1.6),cap=1+Lab.Fraction("yardLimit");
        double minArea=Math.Max(.185,target*.58);
        var open=source;
        int current=-1;
        foreach(var e in layout.Spans)
        {
            var road=e.Street;
            float offset=FrontOffset(road);
            double start=Math.Min(e.From,e.To)+offset+1,end=Math.Max(e.From,e.To)-offset-1;
            if(end-start<19)continue;
            if(current!=layout.Shapes.Count)
            {
                current=layout.Shapes.Count;
                var all=new Paths64();
                foreach(var shape in layout.Shapes)all.AddRange(shape);
                open=all.Count==0?source:Clipper.Difference(source,Clipper.InflatePaths(all,3,JoinType.Miter,EndType.Polygon),FillRule.NonZero);
                if(Land.Acres(open)<minArea)yield break;
            }
            int probes=0;
            double pos=start;
            while(pos+18<end)
            {
                if(++probes%5==0)yield return 0;
                var station=road.At((float)(pos+1));
                if(!Land.Contains(open,station.Offset(e.Side*(offset+.65f)))){pos+=4;continue;}
                double limit=Math.Min(end,pos+Math.Max(80,natural*2.5)),tail=pos+4;
                while(tail<limit&&Land.Contains(open,road.At((float)tail).Offset(e.Side*(offset+.65f))))tail+=4;
                tail=Math.Min(limit,tail);
                if(tail-pos<19){pos=tail+1;continue;}
                double count=Math.Max(1,Math.Round((tail-pos)/(area/natural)));
                double width=Math.Clamp((tail-pos)/count,19,Math.Max(30,natural*1.6));
                double center=pos+width*.5;
                var at=road.At((float)center);
                var edge=at.Offset(e.Side*offset);
                var door=at.Offset(e.Side*(offset+.35f));
                double reach=Land.NextBoundary(open,door,at.Direction,LeftOf(at.Direction)*e.Side,3*natural);
                double ideal=area/width;
                double depth=reach>ideal*1.48&&reach>58?reach*.5:reach;
                depth=Math.Min(ideal*cap,depth+.65);
                var site=new LotSite(road,(float)center,e.Side,edge,0);
                if(depth<23||width*depth<minArea*4046||
                   road.Junctions.Any(j=>Math.Abs(j.Roads[road]-center)<Math.Max(12,Lab.D("localJunction")*.4)))
                {pos+=6;continue;}
                var band=FrontStrip(road,e.Side,pos+.04,pos+width-.04,depth);
                var piece=Land.Parts(ClipType.Intersection,band,open).Find(p=>Land.Contains(p,door));
                if(piece==null||Land.Acres(piece)<minArea||Land.Acres(piece)>target*cap+.005)
                {pos+=6;continue;}
                var home=Detached(site,piece,width,Math.Min(8,depth-16),"block_infill");
                if(PadFits(home,site,piece)&&AcceptLot(layout,site,home,wet))pos+=width;
                else pos+=6;
            }
        }
    }
}
