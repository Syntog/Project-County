using System;
using System.Collections.Generic;
using Path=ProjectCounty.Foundation.RoadNetwork.Path;
using Junction=ProjectCounty.Foundation.RoadNetwork.Junction;

namespace ProjectCounty.Foundation
{
    public readonly struct SiteAccess
    {
        public readonly float Road,Jobs,Customers,Traffic,Freight,Center,Materials;
        public SiteAccess(float road,float jobs,float customers,float traffic,float freight,float center,float materials)
        {
            Road=road;Jobs=jobs;Customers=customers;Traffic=traffic;Freight=freight;Center=center;Materials=materials;
        }
    }

    public sealed partial class RoadNetwork
    {
        internal static bool ProvidesFrontage(Path path)=>!path.Structured&&!path.Road.farmConnector&&
            path.Road.type is not (RoadType.Interstate or RoadType.RegionalHighway or RoadType.DividedHighway);

        // Use the existing span index and keep the actual projected station. A
        // bridge, tunnel or controlled highway can carry a trip without
        // granting access to land immediately above or below it.
        internal Path Frontage(MapPoint point,out float travel,out MapPoint onRoad,out float access)
        {
            travel=access=0;
            onRoad=default;
            if(!buckets.TryGetValue(Key(Bucket(point.X),Bucket(point.Z)),out var spans))return null;
            double best=MaximumFootprint*MaximumFootprint;
            Path chosen=null;
            foreach(var span in spans)
            {
                Path path=span.Path;
                if(!ProvidesFrontage(path))continue;
                double d=Project(span,point,out float t);
                if(d>best||d==best&&chosen!=null&&chosen.Road.id<=path.Road.id)continue;
                chosen=path;
                best=d;
                var a=path.Stations[span.Index];
                var b=path.Stations[span.Index+1];
                travel=a.Distance+(b.Distance-a.Distance)*t;
                onRoad=Mix(a.Point,b.Point,t);
            }
            if(chosen!=null)access=1-Math.Max(0,(float)Math.Sqrt(best)-chosen.Profile.HalfWidth)/MaximumFootprint;
            return chosen;
        }
    }

    // A reverse route survey. A junction keeps the best reachable opportunity
    // for each use. Distances run along the curve, never across open space.
    internal sealed class LandAccess
    {
        // Attenuation ranges in equivalent local-road metres. Each field can
        // come from a different destination. An unreachable field stays zero.
        struct Reach
        {
            public float Jobs,Customers,Center,Freight,Materials;
            public bool Improve(Reach other,float distance)
            {
                float jobs=Math.Max(Jobs,other.Jobs-distance/9000);
                float customers=Math.Max(Customers,other.Customers-distance/4000);
                float center=Math.Max(Center,other.Center-distance/6000);
                float freight=Math.Max(Freight,other.Freight-distance/12000);
                float materials=Math.Max(Materials,other.Materials-distance/15000);
                if(jobs==Jobs&&customers==Customers&&center==Center&&freight==Freight&&materials==Materials)return false;
                Jobs=jobs;Customers=customers;Center=center;Freight=freight;Materials=materials;
                return true;
            }
        }

        sealed class Source
        {
            public Path Road;
            public MapPoint Point;
            public float Travel;
            public Reach Value;
        }

        readonly TerrainMap map;
        readonly Dictionary<Junction,Reach> routes=new();
        readonly Dictionary<Path,Junction[]> alongRoad=new();
        readonly Dictionary<Path,List<Source>> local=new();
        readonly Dictionary<int,Source> sources=new();
        readonly Queue<Junction> queue=new();
        readonly HashSet<Junction> queued=new();
        int revision=-1;

        public LandAccess(TerrainMap map)
        {
            this.map=map;
            map.Roads.Reset+=Invalidate;
            map.Roads.FarmNetworkExtended+=ExtendRoutes;
            map.Towns.Reset+=Invalidate;
            map.Farms.Reset+=Invalidate;
            map.Towns.Changed+=TownChanged;
            map.Towns.WorkplaceAdded+=WorkplaceAdded;
            map.Towns.WorkplaceJobsChanged+=Invalidate;
            map.Farms.Changed+=(farm,_)=>FarmChanged(farm);
        }

        void Invalidate()
        {
            revision=-1;
            routes.Clear();alongRoad.Clear();local.Clear();sources.Clear();queued.Clear();queue.Clear();
        }

        static float Cost(Path road)=>road.Road.type switch
        {
            RoadType.Interstate=>.48f,RoadType.DividedHighway=>.54f,RoadType.RegionalHighway=>.60f,RoadType.PavedCounty=>.88f,
            RoadType.Arterial=>.75f,RoadType.Collector=>.9f,
            RoadType.RuralGravel=>1.3f,RoadType.NarrowLane=>1.5f,_=>1
        };

        static float Freight(Path road)=>road.Road.type switch
        {
            RoadType.Interstate or RoadType.DividedHighway or RoadType.RegionalHighway=>1,
            RoadType.Arterial=>.65f,RoadType.Collector=>.35f,_=>0
        };

        // Anchor each destination at its actual access road, never at a
        // nearby unconnected street or grade-separated crossing.
        void TownChanged(TownSimulation.Town town)
        {
            if(revision!=map.Roads.TopologyRevision||town.Roads.Count==0)return;
            int residents=town.HouseholdCount*3;
            float activity=residents/(residents+60f);
            SetSource(town.Id,town.Roads[0],town.Center,
                new Reach{Jobs=.60f+.40f*activity,Customers=.20f+.80f*activity,Center=1});
        }

        void FarmChanged(FarmSimulation.Farm farm)
        {
            if(revision!=map.Roads.TopologyRevision)return;
            float production=(float)(farm.Acres/(farm.Acres+80));
            SetSource(-farm.Id,farm.AccessRoad,farm.Home,
                new Reach{Jobs=.10f+.2f*production,Customers=.04f,Materials=production});
        }

        void WorkplaceAdded(Workplace workplace)
        {
            if(revision!=map.Roads.TopologyRevision)return;
            var parcel=workplace.site.parcel;
            var economy=TownGrowthRules.Current?.tuning.version_one.economy;
            if(economy==null||!map.Roads.Roads.TryGetValue(parcel.roadId,out var road))return;
            float strength=map.Towns.WorkplaceJobStrength(workplace);
            if(strength<=0)return;
            // A workplace is fixed until the next map reset. Seed the same
            // routing queue immediately, even before its first home grows.
            var source=AddSource(road,parcel.Access,new Reach{Jobs=strength});
            Spread(road,source.Travel,source.Value);
        }

        Source AddSource(Path road,MapPoint point,Reach value)
        {
            var source=new Source{Road=road,Point=point,Travel=road.Nearest(point).Distance,Value=value};
            if(!local.TryGetValue(road,out var list))local.Add(road,list=new());
            list.Add(source);
            return source;
        }

        void SetSource(int id,int roadId,MapPoint point,Reach value)
        {
            if(sources.TryGetValue(id,out var source))
            {
                // Decreases or moves can expose a previously weaker destination.
                // Reseed once on the next query, just as for a closed road.
                if(source.Road.Road.id!=roadId||source.Point.X!=point.X||source.Point.Z!=point.Z||
                    source.Value.Jobs>value.Jobs||source.Value.Customers>value.Customers||source.Value.Materials>value.Materials)
                {Invalidate();return;}
                if(!source.Value.Improve(value,0))return;
            }
            else
            {
                if(!map.Roads.Roads.TryGetValue(roadId,out var road))return;
                source=AddSource(road,point,value);
                sources.Add(id,source);
            }
            Spread(source.Road,source.Travel,value);
        }

        void Offer(Junction node,Reach value,float distance)
        {
            routes.TryGetValue(node,out var old);
            if(!old.Improve(value,distance))return;
            routes[node]=old;
            if(queued.Add(node))queue.Enqueue(node);
        }

        // On long roads avoid forming a complete graph between every pair
        // of junctions. Every through trip passes the next junction anyway.
        // Use only registered contacts, including the ends of structures.
        IReadOnlyList<Junction> Neighbors(Path road,float travel,out int start,out int end)
        {
            if(road.Junctions.Count<=3)
            {
                start=0;
                end=road.Junctions.Count;
                return road.Junctions;
            }
            if(!alongRoad.TryGetValue(road,out var ordered))
            {
                ordered=road.Junctions.ToArray();
                SortByDistance(road,ordered);
                alongRoad.Add(road,ordered);
            }
            int lo=0,hi=ordered.Length;
            while(lo<hi)
            {
                int mid=(lo+hi)/2;
                if(ordered[mid].Roads[road]<travel)lo=mid+1;
                else hi=mid;
            }
            start=Math.Max(lo-1,0);
            if(lo<ordered.Length&&ordered[lo].Roads[road]==travel)lo++;
            end=Math.Min(lo+1,ordered.Length);
            return ordered;

            static void SortByDistance(Path path,Junction[] nodes)=>
                Array.Sort(nodes,(a,b)=>a.Roads[path].CompareTo(b.Roads[path]));
        }

        void Spread(Path road,float travel,Reach value)
        {
            float cost=Cost(road);
            var nodes=Neighbors(road,travel,out int start,out int end);
            for(int i=start;i<end;i++)
            {
                var node=nodes[i];
                Offer(node,value,Math.Abs(node.Roads[road]-travel)*cost);
            }
        }

        // Adding a private lane preserves existing travel options. Replay just
        // the sources and junctions along the touched roads, including the
        // nearest old neighbors on either side of a new junction. The normal
        // improvement queue propagates any shortcuts and the new farm's jobs.
        void ExtendRoutes(HashSet<Path> affected)
        {
            if(revision!=map.Roads.TopologyRevision)return;
            foreach(var road in affected)
            {
                alongRoad.Remove(road);
                if(local.TryGetValue(road,out var list))
                    foreach(var source in list)Spread(road,source.Travel,source.Value);
                float freight=Freight(road);
                foreach(var node in road.Junctions)
                {
                    if(freight>0)Offer(node,new Reach{Freight=freight},0);
                    if(routes.ContainsKey(node)&&queued.Add(node))queue.Enqueue(node);
                }
            }
        }

        void UpdateRoutes()
        {
            if(revision!=map.Roads.TopologyRevision)
            {
                Invalidate();
                revision=map.Roads.TopologyRevision;
                foreach(var road in map.Roads.Roads.Values)
                {
                    float freight=Freight(road);
                    if(freight<=0)continue;
                    foreach(var node in road.Junctions)Offer(node,new Reach{Freight=freight},0);
                }
                foreach(var town in map.Towns.Towns.Values)TownChanged(town);
                foreach(var farm in map.Farms.Farms.Values)FarmChanged(farm);
                foreach(var workplace in map.Towns.Workplaces)WorkplaceAdded(workplace);
            }
            // Growth only propagates improvements within the travel ranges.
            // Multiple changes before a survey share this queue.
            while(queue.Count>0)
            {
                var node=queue.Dequeue();
                queued.Remove(node);
                var value=routes[node];
                foreach(var entry in node.Roads)Spread(entry.Key,entry.Value,value);
            }
        }

        // Test the whole approach to the nearer road edge. The road itself
        // may carry a crossing; a driveway cannot substitute for one.
        internal static bool ClearDriveway(TerrainMap map,MapPoint home,MapPoint onRoad,float halfWidth,
            Func<MapPoint,bool> wet=null)
        {
            double dx=onRoad.X-home.X,dz=onRoad.Z-home.Z;
            double length=Math.Sqrt(dx*dx+dz*dz);
            double approach=Math.Max(0,length-halfWidth);
            int steps=(int)Math.Ceiling(approach/3);
            for(int i=0;i<=steps;i++)
            {
                double t=steps==0?0:i*approach/(length*steps);
                var point=new MapPoint(home.X+t*dx,home.Z+t*dz);
                if(map.WaterKind(point.X,point.Z)!=0||wet!=null&&wet(point))return false;
            }
            return true;
        }

        public SiteAccess At(double x,double z)
        {
            var point=new MapPoint(x,z);
            var road=map.Roads.Frontage(point,out float travel,out var onRoad,out float access);
            if(road==null||!ClearDriveway(map,point,onRoad,road.Profile.HalfWidth,map.Suitability.SurfaceWater))return default;

            UpdateRoutes();
            float cost=Cost(road);
            var best=new Reach{Freight=Freight(road)};
            var nodes=Neighbors(road,travel,out int start,out int end);
            for(int i=start;i<end;i++)
            {
                var node=nodes[i];
                if(routes.TryGetValue(node,out var value))
                    best.Improve(value,Math.Abs(node.Roads[road]-travel)*cost);
            }
            if(local.TryGetValue(road,out var list))
                foreach(var source in list)best.Improve(source.Value,Math.Abs(source.Travel-travel)*cost);

            float traffic=.22f/cost+.36f*best.Customers+.24f*best.Freight+.10f*best.Jobs;
            return new SiteAccess(access,best.Jobs*access,best.Customers*access,Math.Min(1,traffic)*access,
                best.Freight*access,best.Center*access,best.Materials*access);
        }
    }
}
