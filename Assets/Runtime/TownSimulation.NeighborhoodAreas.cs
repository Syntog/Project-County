using System;
using System.Collections.Generic;
using Clipper2Lib;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // The search district includes land for future opportunities.
        // Membership follows a surveyed project first, then actual titles.
        // Use the same assignment for jobs, household demand and both maps.
        static Dictionary<int,NeighborhoodPlan> ProjectDistricts(CityDevelopment city)
        {
            var result=new Dictionary<int,NeighborhoodPlan>();
            foreach(var s in city.subdivisions)
                if(s.stage!=SubdivisionStage.Deferred)
                    result[s.id]=city.districts.Find(d=>d.id==s.district);
            return result;
        }

        static NeighborhoodPlan HomeDistrict(CityDevelopment city,Dictionary<int,NeighborhoodPlan> projects,TownHome home)
        {
            if(home.parcel!=null&&projects.TryGetValue(home.parcel.subdivisionId,out var owner))return owner;
            return DistrictAt(city,home.Point,true);
        }

        [Serializable] internal sealed class NeighborhoodArea
        {
            public int neighborhood,projects,occupied,vacant,queued,planned,blocked;
            public double developedAcres;
            public FarmVertex label;
            public FarmRing[] boundary;
            [NonSerialized] internal Paths64 Shape=new();
            [NonSerialized] internal FarmBounds Bounds;
            [NonSerialized] internal readonly List<MapPoint> Centers=new();
            internal bool Contains(MapPoint point)=>Bounds.Contains(point)&&Land.Contains(Shape,point);
        }

        public sealed partial class Town
        {
            internal NeighborhoodArea[] Areas;
            internal (CityDevelopment plan,int homes,int rural,int workplaces) AreaStamp;
        }

        // Derived lazily for the map or F9. Exclude the rest of the city,
        // farmland, abandoned proposals and holes between occupied blocks.
        internal NeighborhoodArea[] NeighborhoodAreas(Town t)
        {
            var city=t.Development;
            var stamp=(city,t.homes.Count,t.RuralHouseholds,workplaces.Count);
            if(t.Areas!=null&&stamp==t.AreaStamp)return t.Areas;
            var areas=new Dictionary<int,NeighborhoodArea>();
            var owners=ProjectDistricts(city);
            foreach(var d in city.districts)areas.Add(d.id,new NeighborhoodArea{neighborhood=d.id});
            foreach(var s in city.subdivisions)
            {
                if(s.stage==SubdivisionStage.Deferred)continue;
                var area=areas[s.district];
                area.projects++;
                area.occupied+=s.occupied;
                if(s.Built){area.vacant+=s.Vacant;area.blocked+=s.blocked;}
                else if(s.Committed)area.queued+=s.capacity;
                else area.planned+=s.capacity;
                area.Shape.AddRange(s.Shape);
                foreach(var lot in s.lots)area.Centers.Add(lot.site.Point);
            }
            if(areas.Count!=0)
            {
                foreach(var claim in t.Claims)
                {
                    var h=claim.Home;
                    if(h.parcel!=null&&owners.ContainsKey(h.parcel.subdivisionId))continue;
                    var area=areas[HomeDistrict(city,owners,h).id];
                    area.Shape.AddRange(claim.Shape);
                    area.Centers.Add(h.Point);
                }
                foreach(var source in workplaces)
                {
                    var h=source.site;
                    if(!t.Limits.Contains(h.Point))continue;
                    var area=areas[DistrictAt(city,h.Point,true).id];
                    area.Shape.AddRange(Land.Paths(h.parcel.boundary));
                    area.Centers.Add(h.Point);
                }
                if(t.RuralHouseholds>0)
                {
                    var b=t.Limits;
                    foreach(var claim in ClaimsIn(new FarmBounds(b.minX,b.minZ,b.maxX,b.maxZ)))
                    {
                        if(claim.Rural==null||!b.Contains(claim.Home.Point))continue;
                        var area=areas[DistrictAt(city,claim.Home.Point,true).id];
                        area.Shape.AddRange(claim.Shape);area.Centers.Add(claim.Home.Point);
                    }
                }
            }
            var result=new List<NeighborhoodArea>();
            foreach(var d in city.districts)
            {
                var a=areas[d.id];
                if(a.Shape.Count==0)continue;
                a.Shape=Clipper.Union(a.Shape,FillRule.NonZero);
                if(a.Shape.Count==0)continue;
                // Clipper rounds new vertices to centimeters. Two separately
                // merged outlines can then share a thin wedge at a slanted
                // property line. Assign each wedge once, leaving titles intact.
                var bounds=Land.Bounds(a.Shape);
                foreach(var neighbor in result)
                {
                    if(!bounds.Overlaps(neighbor.Bounds))continue;
                    if(!Intersects(a.Shape,neighbor.Shape)&&!Intersects(neighbor.Shape,a.Shape))continue;
                    var clearance=Clipper.InflatePaths(neighbor.Shape,2,JoinType.Square,EndType.Polygon);
                    a.Shape=Clipper.Difference(a.Shape,clearance,FillRule.NonZero);
                }
                if(a.Shape.Count==0)continue;
                a.developedAcres=Land.Acres(a.Shape);
                a.boundary=Land.Rings(a.Shape);
                a.Bounds=Land.Bounds(a.Shape);
                double x=0,z=0;
                foreach(var p in a.Centers){x+=p.X;z+=p.Z;}
                var mean=new MapPoint(x/a.Centers.Count,z/a.Centers.Count);
                double best=double.MaxValue;
                foreach(var p in a.Centers)
                {
                    double distance=DistanceSquared(mean,p);
                    if(distance<best){best=distance;a.label=new FarmVertex(p);}
                }
                result.Add(a);
            }
            t.AreaStamp=stamp;
            return t.Areas=result.ToArray();
        }
    }
}
