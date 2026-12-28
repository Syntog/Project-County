using System;
using System.Collections.Generic;
using System.Linq;
using Road=ProjectCounty.Foundation.RoadNetwork.Path;
using Lab=RoadLab.Tuning;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    // Survey on a private graph. Failed alternatives have no map effects.
    // Only the approved, ordered program of work is published to the town.
    // A property obstruction can outlive the failed neighborhood whose
    // private street graph exposed it. Only reuse the failure while the
    // same claim is indexed and both ends still snap to the same points.
    sealed partial class PlanSurvey
    {
        readonly TownSimulation sim;
        readonly Tract plan;
        readonly PlanGrid grid;
        readonly GrowthReview work;
        readonly Func<MapPoint,bool> wet;
        readonly RoadNetwork trial;
        readonly string stage;
        readonly HashSet<(MapPoint,MapPoint,MapPoint?,bool)> attempted=new();
        readonly PlanSite site;
        readonly double curve;
        int next;
        bool across;
        Road spine;
        internal string Problem {get;private set;}

        internal readonly List<Road> Retained=new(),Retiring=new();

        // A reservation alone is not a conflict. Check the actual curved
        // rights of way from the approved drawing against the old pavement.
        internal HashSet<int> Conflicts()
        {
            var planned=plan.SurveyRecords.Values.Select(record=>FarmPlotGeometry.Road(trial.Roads[record.id])).ToArray();
            return Retiring.Where(r=>planned.Any(strip=>Intersects(strip,FarmPlotGeometry.Road(r))))
                .Select(r=>r.Road.id).ToHashSet();
        }

        internal PlanSurvey(TownSimulation sim,Tract q,GrowthReview work,Func<MapPoint,bool> wet,HashSet<int> removalScope=null)
        {
            this.sim=sim;plan=q;grid=sim.grid;site=q.Site;
            this.work=work;this.wet=wet;
            curve=Lab.D("localCurve")/13;
            stage="Neighborhood "+plan.Id+" survey";
            var network=sim.map.Roads;
            trial=new RoadNetwork{ExtentMetres=sim.map.ExtentMetres};
            var center=Lab.FlowPlans?q.District.focus.Point:q.At(.5,.5);
            double reach=q.Corners.Max(p=>SpanLength(p,center))+150;
            var nearby=network.PathsNear(center,reach).OrderBy(p=>p.Road.id).ToList();
            if(Lab.County)
            {
                // Only consider pavement belonging to this survey. A road
                // skirting a corner of the site stays with its original owner.
                foreach(var r in nearby)
                {
                    if(!sim.countryRoads.TryGetValue(r.Road.id,out var meta)||meta.Site!=site)continue;
                    var strip=FarmPlotGeometry.Road(r);
                    var inside=Clipper2Lib.Clipper.Intersect(strip,q.District.Shape,Clipper2Lib.FillRule.NonZero);
                    if(FarmPlotGeometry.Acres(inside)>=.5*FarmPlotGeometry.Acres(strip))Retained.Add(r);
                }
                if(removalScope?.Count!=0&&Retained.Count>0)
                {
                    Retiring=sim.RetireCandidates(q,Retained.Where(r=>removalScope==null||removalScope.Contains(r.Road.id)));
                    Retained.RemoveAll(Retiring.Contains);
                }
            }
            foreach(var r in nearby)
            {
                if(Retiring.Contains(r))continue;
                if(!trial.Add(r.Road,false))throw new InvalidOperationException("Could not copy road for neighborhood survey.");
                trial.Roads[r.Road.id].CollectorRoute=r.CollectorRoute||r==grid.Access;
            }
            next=network.NextId;
        }
        double RollAt(int salt)=>grid.Noise(site.X,site.Z,salt+311);
        double Signed(int salt)=>2*RollAt(salt)-1;
        MapPoint P(double u,double v)=>across?plan.At(v,u):plan.At(u,v);
        static MapPoint Point(Road road,double at)=>road.At((float)(road.Length*at)).Point;

        internal bool Draw()
        {
            if(!sim.AvailableDistrict(work.Town,plan))
            {
                Problem="Outside the region or already part of another city";
                return false;
            }
            if(plan.District.acres<100||plan.District.acres>500)
            {
                // A tightly packed cluster can leave an undersized site.
                // Pass it over once instead of expanding into a neighbor.
                Problem="The available land falls outside the 100–500 acre range";
                return false;
            }
            if(Lab.FlowPlans)return DrawFlow();
            if(!Boundary())return false;
            across=site!=new PlanSite(0,0)&&RollAt(1)<.5;
            spine=MainStreet();
            if(spine==null){across=!across;spine=MainStreet();}
            if(spine==null)return false;
            plan.Framework=plan.Lines.Count;
            bool westLoop=RollAt(3)<Lab.Fraction("planLoops");
            bool eastLoop=RollAt(4)<Lab.Fraction("planLoops");
            bool sweep=curve>0&&RollAt(5)<Lab.Fraction("planBends");
            ConfigureStreets();
            if(!DesignSide(0,westLoop,sweep)||!DesignSide(1,eastLoop,sweep))return false;
            plan.Pattern=pockets>0?"Crescent loops":avenues==2?"Staggered avenues":
                avenues==1?"Avenues and cross streets":westLoop&&eastLoop?"Paired loops":
                westLoop||eastLoop?"Loop and cross streets":sweep?"Curved avenues":"Connected blocks";
            // Every link between neighborhoods was checked before this
            // reservation. Let adjoining surveys see those links in place
            // before choosing additional intersections on the common side.
            plan.Yield=(int)Math.Max(1,Math.Round(plan.District.acres*.56/Lab.D("planLots")));
            return true;
        }

        bool Boundary()
        {
            var open=new List<(MapPoint a,MapPoint b,PlanSide side,RoadType role)>();
            foreach(var side in site.Sides)
            {
                if(sim.planEdges.TryGetValue(side,out var owner))
                {
                    var shared=owner.Edges[side];
                    plan.Edges[side]=shared;
                    foreach(var line in shared)
                    {
                        if(line.builtId<=0)throw new InvalidOperationException("Shared boundary has not opened.");
                        if(!plan.Shared.Contains(line.builtId))plan.Shared.Add(line.builtId);
                    }
                    continue;
                }
                var row=plan.Edges[side]=new();
                var (a,b)=grid.Ends(side);
                var type=grid.Role(side);
                if(side.Northbound||side.Z!=0||grid.Station(a)>=grid.HalfAccess||grid.Station(b)<=-grid.HalfAccess)
                {open.Add((a,b,side,type));continue;}
                var access=grid.Access.Road;
                // The existing employment street can cover a whole side,
                // only its center, or continue through the next tract.
                plan.Shared.Add(access.id);
                row.Add(LineBetween(access.Start,access.End,RoadType.Collector,"Employment street",access.id));
                if(grid.Station(a)<-grid.HalfAccess)open.Add((access.Start,a,side,type));
                if(grid.Station(b)>grid.HalfAccess)open.Add((access.End,b,side,type));
            }
            while(open.Count>0)
            {
                int choice=-1;
                bool reverse=false;
                double best=double.MinValue;
                for(int i=0;i<open.Count;i++)
                {
                    var (a,b,side,type)=open[i];
                    trial.Snap(a,out bool start);trial.Snap(b,out bool end);
                    if(!start&&!end)continue;
                    double value=(type==RoadType.Arterial?Lab.D("firstArterial"):Lab.D("firstCollector"))+
                        (start&&end?Lab.D("link"):0);
                    if(value<=best)continue;
                    choice=i;best=value;reverse=!start;
                }
                if(choice<0){Problem="No connected approach to this neighborhood";return false;}
                var piece=open[choice];
                open.RemoveAt(choice);
                var road=Try(reverse?piece.b:piece.a,reverse?piece.a:piece.b,piece.role,
                    piece.role==RoadType.Arterial?"District arterial":"Perimeter collector",allowTip:true);
                if(road==null)return false;
                plan.Edges[piece.side].Add(plan.Lines[^1]);
            }
            return true;
        }

        double Tie(PlanSide s)=>!s.Northbound&&s.Z==0?.5:.38+.24*grid.Noise(s.X,s.Z,s.Northbound?126:127);

        Road MainStreet()
        {
            var start=across?site.West:site.South;
            var end=across?site.East:site.North;
            double u=Tie(start),v=Tie(end);
            // Alternate landings are tested before approval. Never move an
            // endpoint during construction or turn an unbuildable link into
            // a disconnected street.
            foreach(double change in new[]{0,.12,-.12})
            {
                double x=Math.Clamp(u+change,.3,.7),z=Math.Clamp(v+change,.3,.7);
                var a=P(x,0);var b=P(z,1);
                MapPoint? control=null;
                if(curve>0&&RollAt(8)<Lab.Fraction("planBends"))
                {
                    double offset=(Signed(9)<0?-1:1)*Math.Min(.16,curve*(.074+.067*RollAt(10)));
                    control=P((x+z)*.5+offset,.5);
                }
                var road=Fit(a,b,RoadType.Collector,"Through collector",control);
                if(road!=null)return road;
            }
            return null;
        }

        // Two independent street families meet the collector. Some cross
        // the neighborhood, some turn back on a quiet parallel street.
        // Junctions are sampled on the actual curved parent, not its chord.
        bool Wing(int side,bool loop,bool sweep)
        {
            int salt=100+side*1000;
            PlanSide outer=across?(side==0?site.South:site.North):(side==0?site.West:site.East);
            bool arterial=grid.Role(outer)==RoadType.Arterial;
            double span=SpanLength(P(side,.5),Point(spine,.5));
            double first=1d/divisions,last=1-first;
            double reach=Math.Clamp(aim/span,.16,.34);
            if(loop&&divisions>=6&&span>320&&RollAt(15+side)>.46)
            {
                pockets++;
                return CrescentWing(side,salt,reach,span);
            }
            bool avenuesHere=span>aim*2.55&&RollAt(11+side)<.64;
            bool limited=arterial||loop;
            double left=limited?reach:0;
            double right=limited?Math.Clamp(reach*(.86+.3*RollAt(salt+1)),.14,.36):0;
            MapPoint SideAt(double s,double t)=>BetweenPoints(P(side,t),Point(spine,t),s);
            // A small stagger and bow distinguish the street rows while
            // retaining shared four-way junctions on the central collector.
            double warp=sweep?Math.Clamp(curve*Signed(salt+2)*.24,-.22,.2):0;
            Road Arm(double t,double setback)
            {
                var a=Point(spine,t);
                var b=SideAt(setback,t);
                var edge=Fit(a,b,RoadType.LocalStreet,loop?"Loop entrance":"Neighborhood cross street",
                    Bow(a,b,salt+(t<.5?3:4)),allowTip:setback>0);
                if(edge==null&&setback==0)
                    edge=Fit(a,SideAt(reach,t),RoadType.LocalStreet,"Inset cross street",allowTip:true);
                if(edge!=null&&edge.Road.endRoadId!=0)plan.Framework=plan.Lines.Count;
                return edge;
            }
            var firstArm=Arm(first,left);var lastArm=Arm(last,right);
            if(firstArm==null||lastArm==null)return false;
            var a=firstArm.Road.endRoadId!=0?Point(firstArm,1-reach):firstArm.Road.End;
            var b=lastArm.Road.endRoadId!=0?Point(lastArm,1-reach):lastArm.Road.End;
            MapPoint? control=warp==0?null:SideAt(Math.Clamp(reach+warp,.08,.48),.5);
            var returnRoad=Fit(a,b,RoadType.LocalStreet,loop?"Loop return":"Parallel street",control);
            if(returnRoad==null)return false;
            if(avenuesHere)
            {
                avenues++;
                Avenues(side,salt,firstArm,lastArm,returnRoad,a,b,span,first,last);
                return true;
            }
            var rows=new List<(Road road,double length)>{(firstArm,SpanLength(a,firstArm.Road.Start))};
            int skip=loop&&divisions>=6?2+(int)(RollAt(salt+6)*(divisions-4)):-1;
            for(int row=2;row<divisions-1;row++)
            {
                if(row==crossRow&&feeds[side]!=null)
                {
                    var gateway=feeds[side];
                    var join=gateway.Junctions.FirstOrDefault(j=>j.Roads.ContainsKey(returnRoad));
                    if(join!=null)rows.Add((gateway,join.Roads[gateway]));
                    continue;
                }
                if(row==skip)continue;
                double t=row/(double)divisions;
                double shift=Signed(salt+row*4+20)*(sweep?.28:.1)/(divisions-2);
                var from=Point(spine,t);
                var to=Point(returnRoad,(t-first)/(last-first)+shift);
                var bar=Fit(from,to,RoadType.LocalStreet,"Block cross street",Bow(from,to,salt+row*4+21));
                if(bar==null)continue;
                rows.Add((bar,bar.Length));
            }
            rows.Add((lastArm,SpanLength(b,lastArm.Road.Start)));
            // Alternate the lengths of the inner avenues. Short connections
            // and turning courts fill wider blocks without repeating a full grid.
            if(span>aim*2.35&&rows.Count>=3)
            {
                double offset=.39+.24*RollAt(salt+7);
                int cut=1+(int)(RollAt(salt+8)*(rows.Count-2));
                int from=loop&&cut>1&&RollAt(salt+9)<.5?cut-1:0;
                int to=loop&&from==0&&cut<rows.Count-2?cut+1:rows.Count-1;
                MapPoint On(int i,double u)=>Point(rows[i].road,u*rows[i].length/rows[i].road.Length);
                var c=On(from,offset);var d=On(to,offset);
                var avenue=Fit(c,d,RoadType.LocalStreet,"Interior avenue",Bow(c,d,salt+10));
                if(avenue!=null&&span>aim*4.05&&rows.Count>3)
                {
                    double u=offset<.5?.78:.23;
                    int begin=RollAt(salt+11)<.5?0:1;
                    int finish=rows.Count-2+begin;
                    var p=On(begin,u);var q=On(finish,u);
                    Fit(p,q,RoadType.LocalStreet,"Short connecting street",Bow(p,q,salt+12));
                }
                if(loop&&skip>=0&&RollAt(salt+13)<Lab.Fraction("turnaround"))
                {
                    int i=Math.Clamp(skip-2,0,rows.Count-2);
                    var p=On(i,.28);var q=BetweenPoints(p,On(i+1,.28),.60);
                    if(SpanLength(p,q)>74)Court(p,q);
                }
            }
            return true;
        }

        MapPoint? Bow(MapPoint a,MapPoint b,int salt)
        {
            if(curve<=0||RollAt(salt)>=Lab.Fraction("planBends"))return null;
            double scale=Signed(salt+201)<0?-1:1;
            double offset=Math.Min(44,SpanLength(a,b)*Math.Min(.155,curve*(.05+RollAt(salt+401)*.09)));
            return Move(Middle(a,b),LeftOf(Axis(a,b)),(float)(scale*offset));
        }

        Road Fit(MapPoint a,MapPoint b,RoadType role,string purpose,MapPoint? control=null,bool allowTip=false)
        {
            var road=Try(a,b,role,purpose,control,allowTip);
            // A straighter route can clear an intermediate intersection,
            // but the landing and the existing road would still be identical.
            if(road==null&&control.HasValue&&Problem is not ("Snap moved a planned junction" or
                "Junction too close to another at the landing" or "No connected start" or "Missed planned connection"))
                road=Try(a,b,role,purpose,null,allowTip);
            return road;
        }
        Road Try(MapPoint a,MapPoint b,RoadType role,string purpose,MapPoint? control=null,
            bool allowTip=false,bool turning=false,bool alternate=false)
        {
            if(!attempted.Add((a,b,control,turning)))return null;
            var r=PlannedStreet.Surveyed(a,b,control,role);
            r.turnaround=turning;
            var report=work.Report;
            var key=new LabRoute(r);
            if(sim.blockedSurveys.TryGetValue(key,out var prior))
            {
                if(prior.Blocker.LabIndexed&&prior.From.Equals(trial.Snap(a))&&prior.To.Equals(trial.Snap(b)))
                {
                    Problem=OccupiedConflict;
                    return null;
                }
                sim.blockedSurveys.Remove(key);
            }
            report.alignments++;
            if(!sim.TryStreet(r,work.Town.Limits,wet,out var p,trial,diagnostic:report,labStage:stage))
            {
                Problem=report.lastRouteFailure;
                if(Problem==OccupiedConflict&&p!=null)
                {
                    var land=FarmPlotGeometry.Road(p);
                    var blocker=sim.ClaimsIn(FarmPlotGeometry.Bounds(land)).FirstOrDefault(c=>Intersects(land,c.Shape));
                    if(blocker!=null)sim.blockedSurveys[key]=(blocker,trial.Snap(a),trial.Snap(b));
                }
                return null;
            }
            var record=p.Road;
            List<Grant> grants=null;
            string error=record.startRoadId<=0?"No connected start":
                !allowTip&&record.endRoadId<=0?"Missed planned connection":
                DistanceSquared(record.Start,a)>.25||DistanceSquared(record.End,b)>.25?"Snap moved a planned junction":
                !FitsJunctions(p)?"Junction spacing or angle":
                !trial.HasStreetRoom(p,35)?"Insufficient street spacing":
                p.GradePercent>p.Profile.RecommendedGrade+1?"Above design grade":
                Lab.County&&!sim.Rights(site,p,plan,false,out grants)?"Owner declined right of way":null;
            if(!alternate&&role==RoadType.Arterial&&error=="Owner declined right of way"&&Lab.I("arterialOnly")==1)
            {
                // Check two voluntary detours before applying the strict
                // public-use and damage tests to this alignment.
                foreach(int side in new[]{1,-1})
                {
                    var via=Move(Middle(a,b),LeftOf(Axis(a,b)),(float)(side*.18*SpanLength(a,b)));
                    var detour=Try(a,b,role,purpose,via,allowTip,turning,true);
                    if(detour!=null)return detour;
                }
                if(sim.Rights(site,p,plan,true,out grants))error=null;
            }
            if(error!=null)
            {
                report.Reject(r,error,p);
                Problem=error;return null;
            }
            record.id=next++;
            if(!trial.Add(record,false))throw new InvalidOperationException("Invalid neighborhood road survey.");
            var line=PlannedStreet.From(p,purpose,plan.Id,plan.Lines.Count);
            if(grants!=null)plan.Grants.Add(line,grants);
            plan.Lines.Add(line);
            return trial.Roads[record.id];
        }
    }
}
