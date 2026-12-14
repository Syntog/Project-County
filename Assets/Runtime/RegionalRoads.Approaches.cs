using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation
{
    public sealed partial class RegionalRoads
    {
        // Installed links are ordered by travel. Index only the arms which actually
        // reach a town gate, so another branch cannot invent a shortcut to town.
        readonly Dictionary<Center,List<(int first,int stop,int step)>> approaches=new();
        readonly Dictionary<Center,Dictionary<Center,double>> journeys=new();
        int sharedApproachCount;

        // If A and C can already travel via B without a large detour, a relief
        // road would simply peel off one approach and rejoin it a few miles on.
        bool RedundantLink(Link link)
        {
            if(!journeys.TryGetValue(link.A,out var a)||!journeys.TryGetValue(link.B,out var b))return false;
            if(a.ContainsKey(link.B))return true;
            foreach(var (via,length) in a)
                if(b.TryGetValue(via,out var rest)&&length+rest<=link.Length*1.25)return true;
            return false;
        }

        void RememberApproach(Link link,int initial)
        {
            if(link.A==null||link.B==null)return;
            double length=0;
            for(int id=initial;id<roads.NextId;id++)length+=roads.Roads[id].Length;
            length=Math.Max(length,Separation(link.A.Point,link.B.Point));
            Remember(link.A,link.From,initial,roads.NextId,1);
            Remember(link.B,link.To,roads.NextId-1,initial-1,-1);

            void Remember(Center city,int gate,int first,int stop,int step)
            {
                if(!journeys.TryGetValue(city,out var destinations))journeys.Add(city,destinations=new());
                destinations[city==link.A?link.B:link.A]=length;
                if(gate==0||gate!=city.Main&&gate!=city.Across)return;
                if(!approaches.TryGetValue(city,out var list))approaches.Add(city,list=new());
                list.Add((first,stop,step));
            }
        }

        readonly struct Fork
        {
            internal readonly int Road,Stop,Step;
            internal readonly MapPoint Point;
            internal readonly double Run,X,Z;
            internal Fork(Center center,Center other)
            {
                (Point,Road)=center.Gate(other.Point);
                Stop=Step=0;
                Run=X=Z=0;
            }
            internal Fork(int id,int stop,int step,RoadNetwork.Station at,double run)
            {
                Road=id;Stop=stop;Step=step;Point=at.Point;Run=run;
                X=at.Direction.x*step;Z=at.Direction.y*step;
            }
        }

        static double Separation(MapPoint a,MapPoint b)
        {
            double dx=a.X-b.X,dz=a.Z-b.Z;
            return Math.Sqrt(dx*dx+dz*dz);
        }

        // A common approach saves construction, but a driver should not have
        // to double back. Compare real travel on the trunk with distance saved.
        List<Fork> FindForks(Center city,Center other,double length)
        {
            var forks=new List<Fork>{new(city,other)};
            if(!approaches.TryGetValue(city,out var arms))return forks;
            var possible=new List<(Fork fork,double score)>();
            double dx=other.Point.X-city.Point.X,dz=other.Point.Z-city.Point.Z;
            foreach(var (first,stop,step) in arms)
            {
                double run=0;
                for(int id=first;id!=stop&&run<length*.85;id+=step)
                {
                    var path=roads.Roads[id];
                    double begin=run;
                    run+=path.Length;
                    if(path.Structured||path.Length<300||path.Road.type is not (RoadType.RegionalHighway or RoadType.PavedCounty))continue;
                    int samples=1+(int)(path.Length/1400);
                    for(int i=0;i<samples;i++)
                    {
                        float offset=path.Length*(i+.5f)/samples;
                        double travel=begin+offset;
                        if(travel<Math.Clamp(.08*length,1200,4800)||travel>.85*length)continue;
                        var s=path.At(step==1?offset:path.Length-offset);
                        if(path.Junctions.Exists(j=>Math.Abs(j.Roads[path]-s.Distance)<125))continue;
                        double radial=Separation(city.Point,s.Point);
                        double forward=dx*(s.Point.X-city.Point.X)+dz*(s.Point.Z-city.Point.Z);
                        // Approaches more than about 50 degrees apart stay independent.
                        if(forward<.64*radial*length)continue;
                        double saved=length-Separation(s.Point,other.Point);
                        double benefit=saved-1.3*Math.Max(0,travel-saved);
                        if(benefit<.025*length)continue;
                        possible.Add((new Fork(id,stop,step,s,travel),benefit));
                    }
                }
            }
            possible.Sort((a,b)=>a.score!=b.score?b.score.CompareTo(a.score):
                a.fork.Road!=b.fork.Road?a.fork.Road.CompareTo(b.fork.Road):a.fork.Run.CompareTo(b.fork.Run));
            foreach(var option in possible)
            {
                if(forks.Exists(f=>f.Step!=0&&Separation(f.Point,option.fork.Point)<Math.Min(6000,length*.07)))continue;
                forks.Add(option.fork);
                if(forks.Count==4)break;
            }
            return forks;
        }

        bool TrySharedApproach(Link link)
        {
            if(!approaches.ContainsKey(link.A)&&!approaches.ContainsKey(link.B))return false;
            var starts=FindForks(link.A,link.B,link.Length);
            var ends=FindForks(link.B,link.A,link.Length);
            var options=new List<(Fork a,Fork b,double cost)>();
            foreach(var a in starts)
            foreach(var b in ends)
            {
                if(a.Step==0&&b.Step==0||a.Road==b.Road)continue;
                double length=Separation(a.Point,b.Point),travel=length+a.Run+b.Run;
                if(length<.12*link.Length||travel>1.22*link.Length)continue;
                options.Add((a,b,length+1.3*Math.Max(0,travel-link.Length)));
            }
            if(options.Count==0)return false;
            options.Sort((p,q)=>p.cost.CompareTo(q.cost));
            var type=link.Length>48000||link.A.Rank+link.B.Rank>=5?RoadType.RegionalHighway:RoadType.PavedCounty;
            for(int i=0;i<Math.Min(5,options.Count);i++)
            {
                var (a,b,_)=options[i];
                var route=survey.Route(a.Point,b.Point,type);
                if(route is not {Count:>0})continue;
                // If the terrain solver heads straight along existing pavement,
                // make a short angled turnout before surveying the rest.
                if(!ClearTurn(a,route[0],true)||!ClearTurn(b,route[^1],false))
                {
                    var from=ClearTurn(a,route[0],true)?a.Point:Turnout(a,b.Point);
                    var to=ClearTurn(b,route[^1],false)?b.Point:Turnout(b,a.Point);
                    var branch=survey.Route(from,to,type,turnout:true);
                    if(branch is not {Count:>0})continue;
                    if(Separation(a.Point,from)>0)
                    {
                        if(!survey.TrySurface(a.Point,from,type,out var entry))continue;
                        branch.Insert(0,entry);
                    }
                    if(Separation(b.Point,to)>0)
                    {
                        if(!survey.TrySurface(to,b.Point,type,out var exit))continue;
                        branch.Add(exit);
                    }
                    route=survey.RoundCorners(branch,out _);
                    if(route==null)continue;
                }
                if(Recrosses(a,route)||Recrosses(b,route))continue;
                if(!Install(new Link{A=link.A,B=link.B,From=a.Road,To=b.Road,Route=route}))continue;
                sharedApproachCount++;
                return true;
            }
            return false;
        }

        static bool ClearTurn(Fork fork,RoadRecord branch,bool outgoing)
        {
            if(fork.Step==0)return true;
            var p=branch.curved?branch.Bend:outgoing?branch.End:branch.Start;
            double cross=fork.X*(p.Z-fork.Point.Z)-fork.Z*(p.X-fork.Point.X);
            return Math.Abs(cross)>.32*Separation(p,fork.Point);
        }

        static MapPoint Turnout(Fork fork,MapPoint target)
        {
            double x=target.X-fork.Point.X,z=target.Z-fork.Point.Z;
            double ahead=Math.Sign(x*fork.X+z*fork.Z)*.8;
            double side=fork.X*z-fork.Z*x<0?-.6:.6;
            double run=Math.Min(1000,Separation(target,fork.Point)*.10);
            return new MapPoint(fork.Point.X+run*(fork.X*ahead-fork.Z*side),
                fork.Point.Z+run*(fork.Z*ahead+fork.X*side));
        }

        // Avoid weaving back across the approach after leaving it. A different
        // dry fork farther along the road may clear the same valley cleanly.
        bool Recrosses(Fork fork,List<RoadRecord> route)
        {
            if(fork.Step==0)return false;
            for(int id=fork.Road;id!=fork.Stop;id+=fork.Step)
            {
                var trunk=roads.Roads[id].Road;
                foreach(var branch in route)
                {
                    double u=Side(trunk,branch.Start),v=Side(trunk,branch.End);
                    if(u*v<0&&Side(branch,trunk.Start)*Side(branch,trunk.End)<0)return true;
                }
            }
            return false;

            static double Side(RoadRecord line,MapPoint p)
            {
                double d=(line.x1-line.x0)*(p.Z-line.z0)-(line.z1-line.z0)*(p.X-line.x0);
                return Math.Abs(d)<1?0:d;
            }
        }
    }
}
