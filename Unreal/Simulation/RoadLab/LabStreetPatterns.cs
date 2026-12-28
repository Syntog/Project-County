using System;
using System.Collections.Generic;
using System.Linq;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;
using Lab=RoadLab.Tuning;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    sealed partial class PlanSurvey
    {
        double aim;
        int divisions,crossRow,pockets,avenues;
        readonly Road[] feeds=new Road[2];

        bool DesignSide(int side,bool loop,bool sweep)
        {
            int before=plan.Lines.Count,framework=plan.Framework,previous=pockets;
            if(Wing(side,loop,sweep))return true;
            // A failed return must leave neither a dangling leg nor a claim
            // on a shared boundary. Preserve the preflighted main roads and
            // the opposite side. Try an inset loop using different landings.
            while(plan.Lines.Count>before)
            {
                if(!trial.Remove(--next))throw new InvalidOperationException("Missing trial street.");
                plan.Grants.Remove(plan.Lines[^1]);
                plan.Lines.RemoveAt(plan.Lines.Count-1);
            }
            plan.Framework=framework;
            pockets=previous;
            double first=Math.Ceiling(divisions*.18)/divisions,last=1-first;
            var a=Point(spine,first);var b=Point(spine,last);
            var c=BetweenPoints(P(side,first),a,.32);
            var d=BetweenPoints(P(side,last),b,.32);
            if(Fit(a,c,RoadType.LocalStreet,"Inset entrance",allowTip:true)==null||
               Fit(b,d,RoadType.LocalStreet,"Inset exit",allowTip:true)==null)return false;
            var outer=Fit(c,d,RoadType.LocalStreet,"Inset return");
            if(outer==null)return false;
            for(int row=1;row<divisions;row++)
            {
                double t=row/(double)divisions;
                if(t<=first||t>=last||feeds[side]!=null&&row==crossRow)continue;
                Fit(Point(spine,t),Point(outer,(t-first)/(last-first)),RoadType.LocalStreet,"Inset cross street");
            }
            return true;
        }

        // One spacing grid on the spine, even when the two banks use
        // different street patterns. Four-way crossings line up and side
        // streets can finish at a T without leaving an unusable short gap.
        void ConfigureStreets()
        {
            aim=2*Math.Sqrt(Lab.D("planLots")*4046.8564*1.6)+17;
            aim=Math.Max(aim,Math.Max(Lab.D("localJunction")+12,Lab.D("collectorJunction")+14));
            double spacing=aim*Math.Pow(Lab.D("localLength")*.01,.56);
            divisions=Math.Clamp((int)Math.Round(spine.Length/spacing),4,14);
            crossRow=(int)Math.Clamp(Math.Round(divisions*(.45+.10*RollAt(18))),2,divisions-2);
            double t=crossRow/(double)divisions;
            // The same edge address is used for the next tract's collector.
            // Give a continuation priority over an unrelated local street.
            for(int side=0;side<2;side++)
            {
                PlanSide outer=across?(side==0?site.South:site.North):(side==0?site.West:site.East);
                var p=Point(spine,t);
                var end=P(side,Tie(outer));
                var adjacent=sim.planEdges.GetValueOrDefault(outer);
                bool joining=adjacent!=null&&adjacent.Lines.Any(l=>l.type==RoadType.Collector&&
                    (DistanceSquared(end,l.Start)<1||DistanceSquared(end,l.End)<1));
                double reach=SpanLength(p,end);
                double desired=Lab.D("collectorEdge");
                if(!joining&&reach<desired*(.53+.76*RollAt(12+side)))continue;
                var link=Fit(p,end,RoadType.Collector,joining?"Connect neighboring collectors":"Cross-town approach",
                    Bow(p,end,2190+side));
                if(link==null)continue;
                feeds[side]=link;
                plan.Framework=plan.Lines.Count;
            }
        }

        // Stagger streets by giving each pair of long avenues its own
        // short crossing. A street can run through several blocks or stop
        // at the next avenue instead of mirroring the opposite bank.
        void Avenues(int side,int salt,Road start,Road finish,Road outer,MapPoint a,MapPoint b,
            double width,double first,double last)
        {
            double f0=start.Nearest(a).Distance/start.Length;
            double f1=finish.Nearest(b).Distance/finish.Length;
            int count=Math.Clamp((int)Math.Round(width*.78/aim),2,6);
            var lines=new List<Road>{spine};
            for(int i=1;i<count;i++)
            {
                double s=i/(double)count;
                double variance=Math.Min(.08,.2/count);
                var p=Point(start,f0*(s+variance*Signed(salt+i+101)));
                var q=Point(finish,f1*(s+variance*Signed(salt+i+111)));
                var line=Fit(p,q,RoadType.LocalStreet,"Residential avenue",Bow(p,q,salt+121+i));
                if(line!=null)lines.Add(line);
            }
            lines.Add(outer);
            MapPoint At(int i,double at)=>Point(lines[i],i==0?first+at*(last-first):at);
            int height=Math.Clamp((int)Math.Round((last-first)*spine.Length/aim),2,12);
            for(int j=1;j<height;j++)
            {
                double t=j/(double)height;
                if(feeds[side]!=null&&Math.Abs(first+t*(last-first)-crossRow/(double)divisions)*spine.Length<aim*.73)continue;
                // Two offset routes per row at most. Keep some runs of
                // parallel streets long, as in a quieter residential area.
                int z=salt+130+j*16;
                int from=RollAt(z)<.47?0:1;
                int to=RollAt(z+1)<.48?lines.Count-1:lines.Count-2;
                if(from>=to){from=0;to=lines.Count-1;}
                if(height>3&&RollAt(z+2)<.27)continue;
                double r=from==0?Math.Round((first+t*(last-first))*divisions)/(double)divisions:
                    first+(t+.16*Signed(z+3)/height)*(last-first);
                var p=At(from,(r-first)/(last-first));
                var q=At(to,t+.20*Signed(z+4)/height);
                if(SpanLength(p,q)<72)continue;
                Fit(p,q,RoadType.LocalStreet,"Staggered cross street",Bow(p,q,z+5));
            }
        }

        // Two independent return loops can bend around an open interior
        // or leave a strip between them for the transverse collector.
        bool CrescentWing(int side,int salt,double reach,double span)
        {
            int[] ties=[1,crossRow-1,crossRow+1,divisions-1];
            if(feeds[side]==null&&divisions>=7)ties[1]++;
            for(int half=0;half<2;half++)
            {
                int z=salt+500+half*120;
                double start=ties[2*half]/(double)divisions;
                double end=ties[2*half+1]/(double)divisions;
                double chord=(end-start)*spine.Length;
                double setback=Math.Clamp(reach*(.85+.62*RollAt(z)),.16,.43);
                MapPoint Bend(double u,double v)=>BetweenPoints(P(side,v),Point(spine,v),u);
                double swing=chord>250?.042:.015;
                var a=Point(spine,start);var b=Point(spine,end);
                var c=Bend(setback,start+swing*Signed(z+1));
                var d=Bend(Math.Clamp(setback+.14*Signed(z+2),.16,.45),end+swing*Signed(z+3));
                var outLeg=Fit(a,c,RoadType.LocalStreet,"Crescent entrance",Bow(a,c,z+4),true);
                var inLeg=Fit(b,d,RoadType.LocalStreet,"Crescent exit",Bow(b,d,z+5),true);
                if(outLeg==null||inLeg==null)return false;
                double bow=Math.Min(.20,Math.Min(Math.Max(.04,setback-.035),chord*.26/span));
                MapPoint? control=curve>0&&RollAt(z+6)<Lab.Fraction("planBends")?
                    Bend(setback-bow*Math.Min(1.15,curve),(start+end)*.5):null;
                var rim=Fit(outLeg.Road.End,inLeg.Road.End,RoadType.LocalStreet,"Crescent return",control);
                if(rim==null)return false;
                int slices=Math.Clamp((int)Math.Round((outLeg.Length+inLeg.Length)*.5/aim),1,5);
                for(int i=1;i<slices;i++)
                {
                    double u=i/(double)slices;
                    var p=Point(outLeg,u);
                    var q=Point(inLeg,u+.11*Signed(z+7+i)/slices);
                    if(SpanLength(p,q)>155&&RollAt(z+8+i)<Lab.Fraction("turnaround"))
                    {
                        if(Court(p,BetweenPoints(p,q,.62)))continue;
                    }
                    Fit(p,q,RoadType.LocalStreet,"Crescent cut-through",Bow(p,q,z+15+i));
                }
                // Join one loop to an existing collector on the far side
                // where a further entrance can clear the nearest junction.
                var outer=across?(side==0?site.South:site.North):(side==0?site.West:site.East);
                if(half==0&&grid.Role(outer)!=RoadType.Arterial&&RollAt(z+25)<.7)
                {
                    var p=Point(rim,.5);var q=P(side,(start+end)*.5);
                    if(Fit(p,q,RoadType.LocalStreet,"Secondary entrance")!=null)plan.Framework=plan.Lines.Count;
                }
            }
            return true;
        }

        bool Court(MapPoint a,MapPoint b)
        {
            if(SpanLength(a,b)<74)return false;
            if(trial.PathsNear(b,40).Any(p=>SpanLength(b,p.Nearest(b).Point)<30))return false;
            return Try(a,b,RoadType.LocalStreet,"Turning court",allowTip:true,turning:true)!=null;
        }
    }
}
