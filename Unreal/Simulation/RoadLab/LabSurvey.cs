using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    public sealed partial class Town
    {
        // Rechecking on load is harmless. Already incorporated ground adds
        // no area and does not advance the municipal revision.
        internal int IncorporatedPlans;
        internal readonly HashSet<int> IncorporatedStreets=new();
    }

    // Incorporation follows approved neighborhoods and the town's own streets.
    // A county road, farm lane or distant player's road never annexes the
    // surrounding countryside. Crossing the old line requires no council vote.
    internal void FollowNetwork(Town town)
    {
        var additions=new Paths64();
        for(int i=town.IncorporatedPlans;i<tracts.Count;i++)
            additions.AddRange(Clipper.InflatePaths(tracts[i].District.Shape,
                36*Land.Units,JoinType.Miter,EndType.Polygon));
        town.IncorporatedPlans=tracts.Count;
        foreach(int id in town.roads)
        {
            if(!town.IncorporatedStreets.Add(id)||countryRoads.ContainsKey(id)||
                !map.Roads.Roads.TryGetValue(id,out var road)||road.Road.generated||road.Road.farmConnector||
                road.Road.type is not (RoadType.LocalStreet or RoadType.Collector or RoadType.Arterial))continue;
            var spine=new Path64();
            foreach(var station in road.Stations)
            {
                var p=station.Point;
                spine.Add(new Point64(Math.Round(p.X*Land.Units),Math.Round(p.Z*Land.Units)));
            }
            additions.AddRange(Clipper.InflatePaths(new Paths64{spine},32*Land.Units,JoinType.Square,EndType.Square));
        }
        if(additions.Count==0)return;
        var city=MunicipalShape(town.Limits);
        var world=Land.Box(new FarmBounds(0,0,map.ExtentMetres,map.ExtentMetres));
        var projects=Clipper.Intersect(additions,world,FillRule.NonZero);
        if(projects.Count==0||Land.Acres(Clipper.Difference(projects,city,FillRule.NonZero))<.002)return;

        // A collector can cross unplatted land between two projects. Attach
        // any separate piece by a short strip to the nearest city edge.
        foreach(var part in Land.Parts(ClipType.Union,projects,city))
        {
            if(Land.Contains(part,town.Limits.Label))continue;
            double best=double.PositiveInfinity;
            Point64 start=default,end=default;
            foreach(var point in part[0])
            for(int i=0;i<city[0].Count;i++)
            {
                var a=city[0][i];var b=city[0][(i+1)%city[0].Count];
                double dx=b.X-a.X,dz=b.Y-a.Y;
                double along=Math.Clamp(((point.X-a.X)*dx+(point.Y-a.Y)*dz)/Math.Max(1,dx*dx+dz*dz),0,1);
                var near=new Point64(a.X+along*dx,a.Y+along*dz);
                double distance=(double)(point.X-near.X)*(point.X-near.X)+(double)(point.Y-near.Y)*(point.Y-near.Y);
                if(distance<best){best=distance;start=point;end=near;}
            }
            if(best>0)projects.AddRange(Clipper.InflatePaths(new Paths64{new Path64{start,end}},
                24*Land.Units,JoinType.Square,EndType.Square));
        }
        projects=Clipper.Intersect(projects,world,FillRule.NonZero);
        var competing=CompetingCities(town,Land.Bounds(projects));
        if(competing.Count>0)
            projects=Clipper.Difference(projects,Clipper.InflatePaths(competing,10,JoinType.Square,EndType.Polygon),
                FillRule.NonZero);
        // The save format stores a single outer perimeter. Fill small pockets
        // only when they do not enclose another municipality.
        var connected=Land.Parts(ClipType.Union,city,projects).FirstOrDefault(p=>Land.Contains(p,town.Limits.Label));
        if(connected==null)return;
        var outer=new Paths64{connected[0]};
        // A final connection could close a ring around a neighboring town
        // outside the new street's own bounding box.
        var neighbors=CompetingCities(town,Land.Bounds(outer));
        if(neighbors.Count>0&&Land.Overlaps(outer,neighbors))return;
        var outline=Land.Rings(outer)[0].points;
        if(!ValidMunicipalPolygon(outline,4096,map.ExtentMetres)||!ContainsPrevious(town.Limits,outline))return;
        var policy=town.policy;
        policy.parcels=null;policy.access=null;policy.deferred=false;policy.pressure=policy.capacity=0;
        Expand(town,outline,duringReview:true);
        policy.awaitingDevelopment=false;
        PublishPolicy(town);
    }
}
