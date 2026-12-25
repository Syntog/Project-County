using System;
using System.Collections.Generic;
using UnityEngine;
using Path=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        const int RegionalInterval=24;
        const int RegionalMinimumHomes=14;

        // The newer city initiates the joint review. The review number is part
        // of each save, so rotating through neighbors requires no extra timer.
        IEnumerable<byte> ReviewRegionalLink(GrowthReview work,Func<MapPoint,bool> wet)
        {
            var town=work.Town;
            if(!map.Roads.RegionalAccess||schedule.Count<2||town.homes.Count<RegionalMinimumHomes||
                town.LastDecision.review%RegionalInterval!=RegionalInterval-1)yield break;
            var neighbors=new List<(double distance,int id)>();
            foreach(var other in schedule)
            {
                if(other.Id>=town.Id||other.homes.Count<RegionalMinimumHomes)continue;
                double d=DistanceSquared(town.Center,other.Center);
                if(d<=5000*5000)neighbors.Add((d,other.Id));
            }
            if(neighbors.Count==0)yield break;
            neighbors.Sort();
            int round=town.LastDecision.review/RegionalInterval;
            var (squared,id)=neighbors[round%neighbors.Count];
            var partner=towns[id];
            if(!map.Roads.Roads.TryGetValue(town.roads[0],out var origin)||
                !map.Roads.Roads.TryGetValue(partner.roads[0],out var destination)||origin==destination)yield break;

            // Trace only actual public junctions in the area between the two
            // towns. A distant way around a mountain or a private farm drive
            // is not a direct connection. Never infer a gap from a partial walk.
            double distance=Math.Sqrt(squared);
            var mid=new MapPoint((town.Center.X+partner.Center.X)*.5,(town.Center.Z+partner.Center.Z)*.5);
            double radius=distance*.86+220;
            int revision=map.Roads.TopologyRevision;
            var limits=map.Jurisdictions;
            bool Stale()=>work.Invalidated||revision!=map.Roads.TopologyRevision||limits!=map.Jurisdictions;
            var reached=new HashSet<Path>();
            var first=new List<RegionalGate>();
            var second=new List<RegionalGate>();
            bool stop=false;
            foreach(byte step in Trace(origin,town,partner,first))yield return step;
            if(stop||reached.Contains(destination)||Stale())yield break;
            foreach(byte step in Trace(destination,partner,town,second))yield return step;
            if(stop||Stale()||first.Count==0||second.Count==0)yield break;

            // Pay for a longer gap only after both networks have grown. Favor
            // following an arterial or collector over joining two side streets.
            double reach=Math.Min(1800,340+100*Math.Sqrt(Math.Min(town.homes.Count,partner.homes.Count)));
            var pairs=new List<(double score,int i,int j)>();
            for(int i=0;i<Math.Min(18,first.Count);i++)
            for(int j=0;j<Math.Min(18,second.Count);j++)
            {
                var a=first[i];var b=second[j];
                double gap=Math.Sqrt(DistanceSquared(a.Point,b.Point));
                if(gap<55||gap>reach)continue;
                var chord=Axis(a.Point,b.Point);
                float alignment=a.Alignment(chord),arrival=b.Alignment(-chord);
                if(Math.Min(alignment,arrival)<(gap<170?.88f:.65f))continue;
                pairs.Add((gap+(2-alignment-arrival)*240+a.Penalty+b.Penalty,i,j));
            }
            if(pairs.Count==0)yield break;
            pairs.Sort();
            var county=map.BaseJurisdictions.CountyAt(town.Center);
            bool sameCounty=county!=null&&county==map.BaseJurisdictions.CountyAt(partner.Center);
            int pass=round/neighbors.Count;
            // Always test the best alignment. Broaden the search on retries.
            for(int k=0;k<Math.Min(6,pairs.Count);k++)
            {
                yield return 0;
                if(Stale())yield break;
                int index=k==0?0:1+(pass*5+k-1)%(pairs.Count-1);
                var pair=pairs[index];
                var a=first[pair.i];var b=second[pair.j];
                bool local=sameCounty&&county.ContainsSegment(a.Point,b.Point);
                var type=local?RoadType.PavedCounty:RoadType.RegionalHighway;
                var request=RoadRequest.Between(a.Point,b.Point,null,type:type);
                var plan=map.Roads.Plan(map,request,wet);
                if(!plan.CanBuild||plan.Warning!=null||!RegionalFit(plan.Path,a,b)||
                    !StreetGround(plan.Path,wet,out _)||IntersectsSurvey(FarmPlotGeometry.Road(plan.Path)))continue;
                // The ordinary road event is authoritative for both towns and
                // all peers. Neither city annexes the corridor or owns the road.
                if(!map.Roads.Build(map,request,wet,out _,out int road))continue;
                Decide(town,"Regional link",local?"County road connected neighboring cities":
                    "State highway connected cities across county lines",road);
                work.Grew=true;
                yield break;
            }

            IEnumerable<byte> Trace(Path root,Town owner,Town target,List<RegionalGate> gates)
            {
                var queue=new Queue<Path>();
                var visited=new HashSet<Path>{root};
                queue.Enqueue(root);
                int walked=0;
                while(queue.TryDequeue(out var path))
                {
                    if(Stale()||visited.Count>384||!reached.Add(path)){stop=true;yield break;}
                    foreach(var junction in path.Junctions)
                    {
                        if(DistanceSquared(mid,junction.Point)>radius*radius)continue;
                        foreach(var next in junction.Roads.Keys)
                            if(!next.Road.farmConnector&&visited.Add(next))queue.Enqueue(next);
                    }
                    if(HasFrontage(path)&&!path.Road.turnaround&&path.Road.type!=RoadType.NarrowLane&&path.Length>=45)
                    {
                        Consider(path,0,true);
                        Consider(path,path.Length,true);
                        if(path.Length>=110)
                        {
                            float along=Math.Clamp(path.Nearest(target.Center).Distance,55,path.Length-55);
                            Consider(path,along,false);
                            if(Math.Abs(along-path.Length*.5f)>75)Consider(path,path.Length*.5f,false);
                        }
                    }
                    if((++walked&7)==0)yield return 0;
                }
                gates.Sort((a,b)=>{
                    int order=a.Rank.CompareTo(b.Rank);
                    if(order==0)order=a.Road.Road.id.CompareTo(b.Road.Road.id);
                    return order==0?a.Station.Distance.CompareTo(b.Station.Distance):order;
                });

                void Consider(Path path,float travel,bool end)
                {
                    var at=path.At(travel);
                    if(!owner.Limits.Contains(at.Point)||DistanceSquared(at.Point,owner.Center)>squared*.65||
                        DistanceSquared(at.Point,target.Center)>squared*1.15)return;
                    foreach(var node in path.Junctions)
                        if(Math.Abs(node.Roads[path]-travel)<44)return;
                    var gate=new RegionalGate(path,at,end,target.Center);
                    if(gate.Alignment(Axis(at.Point,target.Center))>=.36f)gates.Add(gate);
                }
            }
        }

        readonly struct RegionalGate
        {
            internal readonly Path Road;
            internal readonly RoadNetwork.Station Station;
            internal readonly double Rank;
            readonly bool extension;
            internal MapPoint Point=>Station.Point;
            internal int Penalty=>(Major(Role(Road))||Road.Road.type==RoadType.PavedCounty?0:85)+(extension?0:60);

            internal RegionalGate(Path path,RoadNetwork.Station at,bool end,MapPoint target)
            {
                Road=path;Station=at;extension=end;Rank=0;
                Rank=Math.Sqrt(DistanceSquared(at.Point,target))+Penalty+150*(1-Alignment(Axis(at.Point,target)));
            }

            internal float Alignment(Vector2 heading)
            {
                float dot=Vector2.Dot(Station.Direction,heading);
                // Enter the side of a through road close to a right angle.
                return extension?(Station.Distance==0?-dot:dot):Mathf.Sqrt(Mathf.Max(0,1-dot*dot));
            }
        }

        bool RegionalFit(Path path,RegionalGate a,RegionalGate b)
        {
            // Avoid a third junction or an unsurveyed snap. This also rules
            // out cutting through the middle of an established urban block.
            if(path.Road.startRoadId!=a.Road.Road.id||path.Road.endRoadId!=b.Road.Road.id||
                path.Junctions.Count!=2||DistanceSquared(path.Road.Start,a.Point)>1||
                DistanceSquared(path.Road.End,b.Point)>1||!FitsJunctions(path)||!map.Roads.HasStreetRoom(path,42))return false;
            foreach(var station in path.Stations)
                if(Math.Abs(map.GroundHeight(station.Point)-station.Height)>6)return false;
            return !FarmLaneReserved(path)&&!BlocksRoad(path)&&!map.Farms.BlocksRoad(path)&&
                map.Farms.PlanCuts(path).Length==0;
        }
    }
}
