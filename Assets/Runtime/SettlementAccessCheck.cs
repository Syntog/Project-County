#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public static class SettlementAccessCheck
    {
        static void Require(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException("Settlement access: "+message);
        }

        public static void VerifyLimits(GeneratedWorld world)
        {
            var map=world.Counties;
            var sites=new List<JurisdictionMap.Area>();
            foreach(var area in map.Areas)
            {
                if(!area.IsCity)continue;
                // Reject thin projections on a single ray, including the
                // closing edge where the first and last bearings meet.
                double Radius(MapPoint p)=>Math.Sqrt(Math.Pow(p.X-area.Label.X,2)+Math.Pow(p.Z-area.Label.Z,2));
                for(int k=1;k<area.Perimeter.Count;k++)
                {
                    double a=Radius(area.Perimeter[k-1]),b=Radius(area.Perimeter[k]);
                    Require(Math.Max(a,b)<=1.25*Math.Min(a,b),"narrow spike in "+area.Name);
                }
                foreach(var other in sites)
                    if(area.Overlaps(other))throw new InvalidOperationException(
                        $"{world.Recipe.Code} has overlapping limits at {area.Name} and {other.Name}.");
                sites.Add(area);
            }

            // Water inside a county cannot stand in for rural land. Check for
            // a buildable dry site outside all limits as well as the area budget.
            const int n=WorldAtlas.Size;
            var dry=new long[world.Recipe.counties];
            var rural=new bool[dry.Length];
            for(int z=0,i=0;z<n;z++)
            for(int x=0;x<n;x++,i++)
            {
                int id=world.CountyAt(x,z);
                int wet=world.Shores.Coverage(i);
                dry[id]+=255-wet;
                if(rural[id]||wet!=0||!world.Survey.CellAt(x,z).Buildable)continue;
                var point=new MapPoint((x+.5)*world.CellSize,(z+.5)*world.CellSize);
                if(map.CityAt(point)==null&&world.Shores.Signed(point.X,point.Z)<0)rural[id]=true;
            }
            double unit=Math.Pow((double)world.Recipe.ExtentMiles/n,2)/255,largest=0;
            for(int i=0;i<dry.Length;i++)
            {
                var county=map.Find("county-"+i);
                Require(rural[i],"no buildable unincorporated land in "+county.Name);
                double area=0;
                foreach(var site in map.RelatedAreas(county))area+=site.SquareMiles;
                double fraction=area/(dry[i]*unit);
                Require(fraction<=.10000001,$"{county.Name} started with {fraction:P2} inside municipal limits");
                largest=Math.Max(largest,fraction);
            }
            Debug.Log($"{world.Recipe.Code} has {sites.Count} separate sites and {dry.Length} counties with rural land. "+
                $"Largest municipal share of county dry land {largest:P2}.");
        }

        // Exercise the same road and farm build used when accepting the preview.
        // Independent island networks are fine. A bridge overhead never counts as frontage.
        public static TerrainMap Verify(GeneratedWorld world)
        {
            var map=FarmSimulation.BuildRegion(world,CancellationToken.None,null);
            var roads=map.Roads;
            var approaches=new HashSet<int>();
            foreach(var path in roads.Roads.Values)
                if(!path.Road.farmConnector&&path.Road.type is RoadType.RegionalHighway or RoadType.PavedCounty or RoadType.RuralGravel)
                    approaches.Add(roads.ComponentId(path));
            int served=0;
            var networks=new HashSet<int>();
            foreach(var site in world.Counties.Areas)
            {
                if(!site.IsCity)continue;
                int component=0;
                foreach(var path in roads.PathsNear(site.Label,500))
                {
                    if(path.Structured||path.Road.type is not (RoadType.LocalStreet or RoadType.Arterial or RoadType.Collector))
                        continue;
                    if(!site.Contains(path.Nearest(site.Label).Point))continue;
                    component=roads.ComponentId(path);
                    if(approaches.Contains(component))break;
                }
                Require(component!=0&&approaches.Contains(component),"no regional street approach at "+site.Name);
                networks.Add(component);
                served++;
            }
            int farms=0;
            foreach(var farm in map.Farms.Farms.Values)
            {
                Require(map.Jurisdictions.CityAt(farm.Home)==null&&map.Jurisdictions.CountyAt(farm.Home)!=null&&
                    map.WaterKind(farm.Home.X,farm.Home.Z)==0,"farm in a town or water at "+farm.Id);
                Require(map.Farms.AccessFor(farm).Complete&&networks.Contains(roads.ComponentId(roads.Roads[farm.AccessRoad])),
                    "farm without field or settlement access at "+farm.Id);
                farms++;
            }
            Require(farms>0&&map.Towns.Towns.Count==0&&!map.AutomaticFarmsEnabled,
                "expected initial holdings, no founded towns and automatic farm growth off");
            Debug.Log($"{world.Recipe.Code} verified {served} road approaches and {farms} unincorporated farms "+
                $"across {networks.Count} settlement network{(networks.Count==1?"":"s")}.");
            return map;
        }
    }
}
#endif
