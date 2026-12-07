using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class FarmSimulation
    {
        internal bool TryFoundOffRoad(MapPoint home,Func<MapPoint,bool> wet)
        {
            if(nextId==int.MaxValue||YardAt(home,440)!=null||!SuitableYard(home,wet))return false;

            const int targets=3;
            var nearby=new List<(RoadNetwork.Path road,MapPoint entry,double distance)>(targets+1);
            foreach(var road in map.Roads.Roads.Values)
            {
                var a=road.Area;
                double dx=home.X-Math.Clamp(home.X,a.MinX*TerrainMap.Spacing,a.MaxX*TerrainMap.Spacing);
                double dz=home.Z-Math.Clamp(home.Z,a.MinZ*TerrainMap.Spacing,a.MaxZ*TerrainMap.Spacing);
                if(nearby.Count==targets&&dx*dx+dz*dz>=nearby[^1].distance*nearby[^1].distance)continue;
                if(!PublicAccess(road)||!map.Roads.HasNetworkAccess(road))continue;
                MapPoint entry=road.Nearest(home).Point;
                double distance=Distance(home,entry);
                if(distance<75)return false;
                int position=0;
                while(position<nearby.Count&&(nearby[position].distance<distance||
                    nearby[position].distance==distance&&nearby[position].road.Road.id<road.Road.id))position++;
                if(position==targets)continue;
                nearby.Insert(position,(road,entry,distance));
                if(nearby.Count>targets)nearby.RemoveAt(targets);
            }

            var land=WorkableLand(wet);
            foreach(var target in nearby)
            {
                Vector2 facing=Direction(home,target.entry);
                Vector2 across=new(facing.y,-facing.x);
                MapPoint approach=FarmPlotGeometry.Move(home,facing,62);
                MapPoint driveway=FarmPlotGeometry.Move(home,facing,22);
                if(!Dry(approach,wet)||!Dry(driveway,wet))continue;
                uint seed=unchecked((uint)nextId*997u+(uint)(home.X+home.Z));
                double depth=235+FarmPlotGeometry.Roll(seed)*65;
                var clear=FarmPlotGeometry.Homestead(home,across,facing);
                var left=StarterField(-215,27,depth);
                var right=StarterField(27,231,depth*.93);
                if(left==null||right==null||FarmPlotGeometry.Acres(left)+FarmPlotGeometry.Acres(right)<24||
                    FarmPlotGeometry.Overlaps(left,right))continue;

                double reach=Distance(target.entry,approach);
                for(int route=0;route<3;route++)
                {
                    double bend=route==0?0:Math.Min(reach*.27,460)*(route==1?1:-1);
                    var requests=AccessRoute(target.entry,approach,driveway,bend,wet);
                    if(requests==null)continue;
                    if(CommitFarm(home,facing,Mathf.Atan2(across.y,across.x),left,right,target.road.Road.id,requests,wet))
                        return true;
                }

                Paths64 StarterField(double min,double max,double length)
                {
                    MapPoint leftEdge=FarmPlotGeometry.Move(home,across,min),rightEdge=FarmPlotGeometry.Move(home,across,max);
                    var shape=new Paths64{FarmPlotGeometry.Path(new[]{
                        new FarmVertex(FarmPlotGeometry.Move(leftEdge,facing,-length)),
                        new FarmVertex(FarmPlotGeometry.Move(rightEdge,facing,-length)),
                        new FarmVertex(FarmPlotGeometry.Move(rightEdge,facing,34)),
                        new FarmVertex(FarmPlotGeometry.Move(leftEdge,facing,34))})};
                    foreach(var piece in Available(Clipper.Difference(shape,clear,FillRule.NonZero),home,land))
                        if(FarmPlotGeometry.Acres(piece)>=8&&CanClaim(piece))return piece;
                    return null;
                }
            }
            return false;
        }

        List<RoadRequest> AccessRoute(MapPoint entry,MapPoint approach,MapPoint driveway,double bend,Func<MapPoint,bool> wet)
        {
            // Map-wide surveys occasionally reach farther than local surveys. Use
            // longer legs for those sites to keep one proposal's road count bounded.
            const double localLegLength=1800,remoteLegLength=4500;
            const int legBudget=6;
            double length=Distance(entry,approach);
            double legLength=length<=localLegLength*legBudget?localLegLength:remoteLegLength;
            int legs=Math.Max(bend==0?1:2,(int)Math.Ceiling(length/legLength));
            if(legs>legBudget)return null;
            var tangent=Direction(entry,approach);
            Vector2 normal=new(-tangent.y,tangent.x);
            var requests=new List<RoadRequest>(legs+1);
            MapPoint previous=entry;
            float previousHeight=map.GroundHeight(previous);
            for(int i=1;i<=legs;i++)
            {
                MapPoint next=RoutePoint(i/(double)legs);
                float height=map.GroundHeight(next);
                double leg=Distance(previous,next);
                if(leg<12||Math.Abs(previousHeight-height)>.13*leg)return null;
                int samples=Math.Max(2,(int)Math.Ceiling(leg/92));
                for(int j=1;j<=samples;j++)
                {
                    double t=j/(double)samples;
                    MapPoint p=new(previous.X+(next.X-previous.X)*t,previous.Z+(next.Z-previous.Z)*t);
                    if(!Dry(p,wet)||Math.Abs(map.GroundHeight(p)-Mathf.Lerp(previousHeight,height,(float)t))>12)
                        return null;
                }
                requests.Add(RoadRequest.Between(previous,next,null,type:RoadType.RuralGravel));
                previous=next;
                previousHeight=height;
            }
            requests.Add(RoadRequest.Between(approach,driveway,null,type:RoadType.RuralGravel));
            return requests;

            MapPoint RoutePoint(double t)=>
                FarmPlotGeometry.Move(new MapPoint(entry.X+(approach.X-entry.X)*t,entry.Z+(approach.Z-entry.Z)*t),
                    normal,4*t*(1-t)*bend);
        }

        bool CommitFarm(MapPoint home,Vector2 facing,float angle,Paths64 first,Paths64 second,int road,
            IReadOnlyList<RoadRequest> requests,Func<MapPoint,bool> wet)
        {
            int id=nextId;
            float heading=Mathf.Atan2(facing.x,facing.y)*Mathf.Rad2Deg;
            var parcels=new[]{NewParcel(id,1,first,angle),NewParcel(id,2,second,angle)};
            return map.Roads.BuildFarmAccess(map,requests,road,wet,SuitableAccess,
                access=>new FarmRecord{id=id,accessRoad=access,x=home.X,z=home.Z,heading=heading,
                    wait=GrowthInterval,parcels=parcels});

            bool SuitableAccess(RoadNetwork.Path path)
            {
                double limit=requests.Count==1?4:14;
                if(path.GradePercent>(requests.Count==1?9:14))return false;
                foreach(var point in path.Stations)
                    if(!Dry(point.Point,wet)||Math.Abs(point.Height-map.GroundHeight(point.Point))>limit)
                        return false;
                Paths64 corridor=FarmPlotGeometry.Road(path);
                return FarmPlotGeometry.Acres(Clipper.Intersect(first,corridor,FillRule.NonZero))<=.002&&
                    FarmPlotGeometry.Acres(Clipper.Intersect(second,corridor,FillRule.NonZero))<=.002;
            }
        }
    }
}
