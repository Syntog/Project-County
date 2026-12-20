using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    internal sealed class GeneratedRoads
    {
        const double RouteStep=11500,SearchStep=1800;
        const float ValidationSlice=.002f;
        readonly TerrainMap map;
        Task<Result> planning;
        CancellationTokenSource cancellation;
        Func<MapPoint,bool> liveWater;
        int sourceRevision,roadCursor,stationCursor;
        Result ready;
        bool remote,changed;
        public bool Busy=>planning!=null||ready!=null;
        public string Status {get;private set;}="";
        public event Action Completed;

        sealed class Result
        {
            public RoadNetwork Network;
            public List<RoadNetwork.Path> NewPaths;
            public string Error;
        }

        public GeneratedRoads(TerrainMap map)=>this.map=map;

        public bool Start(Func<MapPoint,bool> wet)
        {
            if(Busy)return false;
            var jurisdictions=map.Jurisdictions;
            var edits=map.Export();
            var towns=map.Towns.Export();
            var rural=map.Towns.ExportRural();
            var workplaces=map.Towns.ExportWorkplaces();
            var farms=map.Farms.Export();
            var retained=RetainedRoads(farms,towns,rural,out int lastId,out int[] requiredAccess);
            sourceRevision=map.Roads.Revision;
            liveWater=wet;
            remote=false;
            changed=false;
            map.Changed+=Invalidate;
            map.Reloaded+=Invalidate;
            Status="Planning roads between cities…";
            cancellation=new CancellationTokenSource();
            var token=cancellation.Token;
            var world=map.World;
            planning=Task.Run(()=>Plan(jurisdictions,world,edits,towns,workplaces,farms,rural,retained,requiredAccess,lastId,token),token);
            return true;
        }

        public void ApplyRemote(RoadRecord[] roads)
        {
            Cancel();
            remote=true;
            Status="Receiving the road network…";
            cancellation=new CancellationTokenSource();
            var token=cancellation.Token;
            double extent=map.ExtentMetres;
            planning=Task.Run(()=>
            {
                var network=new RoadNetwork{ExtentMetres=extent};
                foreach(var road in roads)
                {
                    token.ThrowIfCancellationRequested();
                    if(!network.Add(road,false))return new Result{Error="The received road network was invalid."};
                }
                return new Result{Network=network};
            },token);
        }

        public void Cancel()
        {
            if(!Busy)return;
            StopJob();
            Status="Road generation cancelled.";
        }

        void Invalidate(TerrainMap.SampleArea _)=>changed=true;
        void Invalidate()=>changed=true;

        void StopJob()
        {
            map.Changed-=Invalidate;
            map.Reloaded-=Invalidate;
            cancellation?.Cancel();
            cancellation?.Dispose();
            cancellation=null;planning=null;ready=null;
            liveWater=null;roadCursor=stationCursor=0;changed=false;
        }

        public void Pump()
        {
            if(!Busy)return;
            if(!remote&&(changed||sourceRevision!=map.Roads.Revision))
            {
                StopJob();
                Status="The map changed. Generate roads again to use those edits.";
                return;
            }
            if(planning!=null)
            {
                if(!planning.IsCompleted)return;
                if(!planning.IsCompletedSuccessfully)
                {
                    StopJob();
                    Status="Road generation could not finish. The current roads were kept.";
                    return;
                }
                ready=planning.Result;planning=null;
                if(ready.Error!=null)
                {
                    string error=ready.Error;
                    StopJob();
                    Status=error;
                    return;
                }
                if(!remote)Status="Checking the new roads against current terrain and water…";
            }
            var clock=Stopwatch.StartNew();
            while(!remote&&roadCursor<ready.NewPaths.Count)
            {
                var path=ready.NewPaths[roadCursor];
                if(stationCursor==0&&(map.Towns.BlocksRoad(path)||map.Farms.BlocksRoad(path)))
                {
                    StopJob();
                    Status="A building now blocks a planned road. The current roads were kept.";
                    return;
                }
                while(stationCursor<path.Stations.Length)
                {
                    var station=path.Stations[stationCursor++];
                    if(liveWater!=null&&(liveWater(station.Point)||liveWater(station.Offset(-path.Profile.HalfWidth))||
                        liveWater(station.Offset(path.Profile.HalfWidth))))
                    {
                        StopJob();
                        Status="A planned road crosses water. The current roads were kept.";
                        return;
                    }
                    if(clock.Elapsed.TotalSeconds>=ValidationSlice)return;
                }
                roadCursor++;
                stationCursor=0;
            }
            var network=ready.Network;
            StopJob();
            map.Roads.Accept(network);
            Status=remote?"Road network received.":"Roads connect all cities.";
            Completed?.Invoke();
        }

        RoadRecord[] RetainedRoads(FarmRecord[] farms,TownRecord[] towns,RuralState rural,out int lastId,out int[] requiredAccess)
        {
            var keep=new HashSet<int>();
            var hasGenerated=false;
            foreach(var farm in farms)keep.Add(farm.accessRoad);
            foreach(var property in rural.properties)
                foreach(var home in property.homes)keep.Add(home.parcel.roadId);
            foreach(var workplace in map.Towns.Workplaces)keep.Add(workplace.site.parcel.roadId);
            foreach(var town in towns)
                foreach(var home in town.homes)
                    if(home.parcel?.roadId>0)keep.Add(home.parcel.roadId);
            lastId=0;
            foreach(var path in map.Roads.Roads.Values)
            {
                lastId=Math.Max(lastId,path.Road.id);
                if(path.Road.generated){hasGenerated=true;continue;}
                keep.Add(path.Road.id);
                keep.Add(path.Road.startRoadId);
                keep.Add(path.Road.endRoadId);
                foreach(var junction in path.Junctions)
                    foreach(var member in junction.Roads.Keys)keep.Add(member.Road.id);
            }
            var retained=new List<RoadRecord>();
            foreach(var road in map.Roads.Export())if(keep.Contains(road.id))retained.Add(road);
            var access=new List<int>();
            if(hasGenerated)
                foreach(var road in retained)
                    if(map.Roads.HasNetworkAccess(map.Roads.Roads[road.id]))access.Add(road.id);
            requiredAccess=access.ToArray();
            return retained.ToArray();
        }

        static Result Plan(JurisdictionMap jurisdictions,GeneratedWorld world,TerrainMap.SavedSample[] edits,
            TownRecord[] towns,Workplace[] workplaces,FarmRecord[] farms,RuralState rural,
            RoadRecord[] retained,int[] requiredAccess,int lastId,CancellationToken token)
        {
            var draft=new TerrainMap(jurisdictions,world:world);
            draft.ApplyRemote(edits);
            var network=draft.Roads;
            foreach(var road in retained)network.Add(road,false);
            draft.Towns.Replace(towns,industry:workplaces,ruralState:rural);
            draft.Farms.Replace(farms);
            var additions=new List<RoadNetwork.Path>();
            var cities=new List<(JurisdictionMap.Area area,MapPoint site)>();
            var heightCache=new Dictionary<(double x,double z),float>();
            foreach(var city in jurisdictions.Areas)
            {
                if(!city.IsCity)continue;
                if(!CitySite(city,out var site))return Error(city.Name+" has no dry starting point for a road.");
                cities.Add((city,site));
            }
            if(cities.Count==0)return new Result{Network=network,NewPaths=additions};
            cities.Sort((a,b)=>StringComparer.Ordinal.Compare(a.area.Id,b.area.Id));

            int nextId=lastId+1;
            var linked=new bool[cities.Count];
            linked[0]=true;
            int linkedCount=1;
            var blocked=new HashSet<(int a,int b)>();
            while(linkedCount<cities.Count)
            {
                token.ThrowIfCancellationRequested();
                double closest=double.PositiveInfinity;
                int source=-1,target=-1;
                for(int i=0;i<cities.Count;i++)
                for(int j=0;j<cities.Count;j++)
                {
                    if(!linked[i]||linked[j]||blocked.Contains((i,j)))continue;
                    double distance=Distance(cities[i].site,cities[j].site);
                    if(distance<closest){closest=distance;source=i;target=j;}
                }
                if(target<0)
                {
                    string city=cities[Array.IndexOf(linked,false)].area.Name;
                    return Error("Could not build a land connection to "+city+".");
                }
                var route=FindRoute(cities[source].site,cities[target].site);
                if(route==null||!Install(route))
                {
                    blocked.Add((source,target));
                    continue;
                }
                linked[target]=true;
                linkedCount++;
            }
            if(cities.Count==1&&!CityRoad(cities[0].area,network,null))
            {
                var site=cities[0].site;
                var route=new List<MapPoint>{site,new MapPoint(site.X+90,site.Z)};
                if(!DryLine(route[0],route[1])||!Install(route))
                    return Error("Could not reach "+cities[0].area.Name+".");
            }
            if(ConnectedCities(jurisdictions,network)!=cities.Count)
                return Error("The proposed roads did not give every city a usable junction.");
            foreach(int id in requiredAccess)
                if(!network.HasNetworkAccess(network.Roads[id]))
                    return Error("The reset would cut off an existing road connection.");
            return new Result{Network=network,NewPaths=additions};

            Result Error(string reason)=>new(){Error=reason+" The current roads were kept."};

            float Ground(MapPoint p)
            {
                var key=(p.X,p.Z);
                if(heightCache.TryGetValue(key,out float h))return h;
                h=draft.GroundHeight(p);
                if(heightCache.Count>=250000)heightCache.Clear();
                heightCache[key]=h;
                return h;
            }

            bool Water(MapPoint p)
            {
                if(p.X<8||p.Z<8||p.X>draft.ExtentMetres-8||p.Z>draft.ExtentMetres-8)return true;
                byte source=draft.InitialWater(p.X,p.Z);
                if(source==0)return false;
                return Ground(p)<draft.WaterLevel(p.X,p.Z)+.18f;
            }

            bool CitySite(JurisdictionMap.Area city,out MapPoint result)
            {
                result=city.Label;
                double nearest=4300;
                foreach(var road in network.PathsNear(city.Label,4300))
                {
                    if(road.Road.type is RoadType.Interstate or RoadType.RegionalHighway or RoadType.DividedHighway)continue;
                    var at=road.Nearest(city.Label).Point;
                    double distance=Distance(city.Label,at);
                    if(distance>=nearest||!city.Contains(at,false)||Water(at))continue;
                    nearest=distance;result=at;
                }
                if(nearest<4300)return true;
                if(city.Contains(result,false)&&!Water(result))return true;
                for(int ring=1;ring<=12;ring++)
                for(int ray=0;ray<16;ray++)
                {
                    double angle=ray*Math.PI/8,radius=ring*300;
                    MapPoint point=new(city.Label.X+Math.Cos(angle)*radius,city.Label.Z+Math.Sin(angle)*radius);
                    if(city.Contains(point,false)&&!Water(point)){result=point;return true;}
                }
                return false;
            }

            bool DryLine(MapPoint a,MapPoint b)
            {
                double length=Distance(a,b);
                int samples=Math.Max(1,(int)Math.Ceiling(length/75));
                double ox=length>0?(b.Z-a.Z)/length*5:0,oz=length>0?(a.X-b.X)/length*5:0;
                float previous=Ground(a);
                for(int i=0;i<=samples;i++)
                {
                    if((i&127)==0)token.ThrowIfCancellationRequested();
                    var p=Mix(a,b,i/(double)samples);
                    if(Water(p)||Water(new MapPoint(p.X+ox,p.Z+oz))||Water(new MapPoint(p.X-ox,p.Z-oz)))return false;
                    float h=Ground(p);
                    if(i>0&&Math.Abs(h-previous)>Math.Max(6,length/samples*.25))return false;
                    previous=h;
                }
                return true;
            }

            List<MapPoint> FindRoute(MapPoint a,MapPoint b)
            {
                if(DryLine(a,b))return new List<MapPoint>{a,b};
                for(int sweep=0;sweep<2;sweep++)
                {
                    var grid=Search(a,b,sweep==0?24000:90000);
                    if(grid!=null)return grid;
                }
                return null;
            }

            List<MapPoint> Search(MapPoint a,MapPoint b,double margin)
            {
                int minX=(int)Math.Max(1,Math.Floor((Math.Min(a.X,b.X)-margin)/SearchStep));
                int minZ=(int)Math.Max(1,Math.Floor((Math.Min(a.Z,b.Z)-margin)/SearchStep));
                int maxX=(int)Math.Min(draft.ExtentMetres/SearchStep-1,Math.Ceiling((Math.Max(a.X,b.X)+margin)/SearchStep));
                int maxZ=(int)Math.Min(draft.ExtentMetres/SearchStep-1,Math.Ceiling((Math.Max(a.Z,b.Z)+margin)/SearchStep));
                var pending=new SortedSet<(double score,int order,int x,int z)>();
                int order=0;
                var costs=new Dictionary<(int x,int z),double>();
                var previous=new Dictionary<(int x,int z),(int x,int z)>();
                var closed=new HashSet<(int x,int z)>();
                int ax=(int)Math.Round(a.X/SearchStep),az=(int)Math.Round(a.Z/SearchStep);
                for(int dx=-1;dx<=1;dx++)
                for(int dz=-1;dz<=1;dz++)
                {
                    var grid=(x:ax+dx,z:az+dz);
                    if(!InBounds(grid)||!DryLine(a,Point(grid)))continue;
                    double cost=Distance(a,Point(grid));
                    costs[grid]=cost;
                    pending.Add((cost+Distance(Point(grid),b),order++,grid.x,grid.z));
                }
                while(pending.Count>0&&closed.Count<12000)
                {
                    token.ThrowIfCancellationRequested();
                    var first=pending.Min;
                    pending.Remove(first);
                    var cell=(x:first.x,z:first.z);
                    if(!closed.Add(cell))continue;
                    MapPoint point=Point(cell);
                    if(Distance(point,b)<SearchStep*2.3&&DryLine(point,b))
                    {
                        var path=new List<MapPoint>{b,point};
                        while(previous.TryGetValue(cell,out var from)){cell=from;path.Add(Point(cell));}
                        path.Add(a);path.Reverse();
                        var smooth=new List<MapPoint>{a};
                        for(int i=0;i<path.Count-1;)
                        {
                            int next=Math.Min(i+12,path.Count-1);
                            while(next>i+1&&!DryLine(path[i],path[next]))next--;
                            smooth.Add(path[next]);i=next;
                        }
                        return smooth;
                    }
                    for(int dx=-1;dx<=1;dx++)
                    for(int dz=-1;dz<=1;dz++)
                    {
                        if(dx==0&&dz==0)continue;
                        var next=(x:cell.x+dx,z:cell.z+dz);
                        if(!InBounds(next)||closed.Contains(next))continue;
                        MapPoint target=Point(next);
                        double cost=costs[cell]+Distance(point,target)+Math.Abs(Ground(point)-Ground(target))*4;
                        if(costs.TryGetValue(next,out double old)&&old<=cost||!DryLine(point,target))continue;
                        costs[next]=cost;previous[next]=cell;
                        pending.Add((cost+Distance(target,b),order++,next.x,next.z));
                    }
                }
                return null;

                bool InBounds((int x,int z) p)=>p.x>=minX&&p.x<=maxX&&p.z>=minZ&&p.z<=maxZ;
                static MapPoint Point((int x,int z) p)=>new(p.x*SearchStep,p.z*SearchStep);
            }

            bool Install(List<MapPoint> route)
            {
                int from=additions.Count;
                for(int i=1;i<route.Count;i++)
                {
                    MapPoint fromPoint=route[i-1],toPoint=route[i];
                    double distance=Distance(fromPoint,toPoint);
                    int segments=Math.Max(1,(int)Math.Ceiling(distance/RouteStep));
                    for(int j=0;j<segments;j++)
                    {
                        token.ThrowIfCancellationRequested();
                        var start=Mix(fromPoint,toPoint,j/(double)segments);
                        var end=Mix(fromPoint,toPoint,(j+1)/(double)segments);
                        if(Distance(start,end)<14)continue;
                        int startRoad=0,endRoad=0;
                        float y0=Ground(start)+.45f,y1=Ground(end)+.45f;
                        bool duplicate=false;
                        foreach(var road in network.PathsNear(start,4))
                        {
                            if(Distance(road.Road.Start,start)<.25&&Distance(road.Road.End,end)<.25||
                                Distance(road.Road.End,start)<.25&&Distance(road.Road.Start,end)<.25)
                            {duplicate=true;break;}
                            var nearest=road.Nearest(start);
                            if(Distance(nearest.Point,start)<1)
                            {startRoad=road.Road.id;y0=nearest.Height;}
                        }
                        if(duplicate)continue;
                        foreach(var road in network.PathsNear(end,4))
                        {
                            var nearest=road.Nearest(end);
                            if(Distance(nearest.Point,end)<1){endRoad=road.Road.id;y1=nearest.Height;}
                        }
                        int count=Math.Max(2,(int)Math.Ceiling(Distance(start,end)/96)+1);
                        var heights=new float[count];
                        for(int k=1;k<count-1;k++)heights[k]=Ground(Mix(start,end,k/(double)(count-1)))+.45f;
                        heights[0]=y0;heights[^1]=y1;
                        if(nextId<=0||nextId==int.MaxValue||!network.AddGenerated(draft,new RoadRecord{
                            id=nextId,startRoadId=startRoad,endRoadId=endRoad,type=RoadType.Collector,generated=true,
                            x0=start.X,z0=start.Z,x1=end.X,z1=end.Z,y0=y0,y1=y1,groundProfile=heights},Water))
                        {
                            for(int k=additions.Count-1;k>=from;k--)network.Remove(additions[k].Road.id);
                            additions.RemoveRange(from,additions.Count-from);
                            return false;
                        }
                        additions.Add(network.Roads[nextId++]);
                    }
                }
                return true;
            }
        }

        internal static int ConnectedCities(JurisdictionMap jurisdictions,RoadNetwork network)
        {
            int largest=0;
            var visited=new HashSet<int>();
            foreach(var road in network.Roads.Values)
            {
                if(visited.Contains(road.Road.id))continue;
                var reached=RoadNetwork.ConnectedTo(road);
                visited.UnionWith(reached);
                int count=0;
                foreach(var city in jurisdictions.Areas)
                    if(city.IsCity&&CityRoad(city,network,reached))count++;
                largest=Math.Max(largest,count);
            }
            return largest;
        }

        static bool CityRoad(JurisdictionMap.Area city,RoadNetwork network,HashSet<int> reached)
        {
            var bounds=city.SampleBounds;
            foreach(var road in network.Roads.Values)
            {
                if((reached!=null&&!reached.Contains(road.Road.id))||!road.Area.Overlaps(
                    bounds.MinX,bounds.MinZ,Math.Max(bounds.MaxX-bounds.MinX,bounds.MaxZ-bounds.MinZ)))continue;
                foreach(var station in road.Stations)if(city.Contains(station.Point,false))return true;
            }
            return false;
        }

        static double Distance(MapPoint a,MapPoint b)
        {
            double x=a.X-b.X,z=a.Z-b.Z;
            return Math.Sqrt(x*x+z*z);
        }

        static MapPoint Mix(MapPoint a,MapPoint b,double t)=>new(a.X+(b.X-a.X)*t,a.Z+(b.Z-a.Z)*t);
    }
}
