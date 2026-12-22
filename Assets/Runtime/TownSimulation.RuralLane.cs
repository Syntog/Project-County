using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // Keep the road crossing separate from the private part of the lane.
        // The latter must fit at its full width, even between sample points
        // on a curve or beside a narrow notch in the property.
        internal static bool ContainsRuralLane(Paths64 shape,RuralLane lane,double extent=TerrainMap.Extent)
        {
            if(lane?.points==null||lane.points.Length is <4 or >192||!(lane.width>=3&&lane.width<=6))return false;
            var path=new Path64(lane.points.Length-1);
            const double units=FarmPlotGeometry.Units;
            for(int i=0;i<lane.points.Length;i++)
            {
                var point=lane.points[i].Point;
                if(!ValidPoint(point,extent))return false;
                if(i==0)continue;
                if(DistanceSquared(point,lane.points[i-1].Point)<.01)return false;
                path.Add(new Point64((long)Math.Round(point.X*units),(long)Math.Round(point.Z*units)));
            }
            var footprint=Clipper.InflatePaths(new Paths64{path},units*(lane.width*.5+.05),JoinType.Miter,EndType.Butt);
            return footprint.Count>0&&Clipper.Difference(footprint,shape,FillRule.NonZero).Count==0;
        }

        bool TryRuralLane(RoadNetwork.Path road,float station,int side,TownHome home,Paths64 shape,
            uint seed,Func<MapPoint,bool> wet,out RuralLane lane)
        {
            lane=null;
            var entry=road.At(station);
            var edge=entry.Offset(side*(FrontOffset(road)+.6f));
            const float laneWidth=3.7f;
            if(DriveCrossesReservation(entry.Point,edge,laneWidth))return false;
            var inward=new Vector2(-entry.Direction.y,entry.Direction.x)*side;
            var front=Rotate(Vector2.up,-home.heading);
            var ranch=RanchCatalog.Get(home.parcel.ranchId);
            var garage=Move(home.Point,new Vector2(front.y,-front.x),ranch.DriveWidth>0?ranch.DriveX:0);
            var approach=Move(garage,front,22);
            var apron=Move(garage,front,ranch.Depth*.5f+6);
            // Work in metres relative to the entrance. World coordinates can
            // exceed a million metres and must remain doubles in the save.
            Vector2 end=new((float)(approach.X-edge.X),(float)(approach.Z-edge.Z));
            float depth=Vector2.Dot(end,inward);
            if(depth<6||depth>1500)return false;
            bool flag=(seed&0x80000000u)!=0;
            float style=FarmPlotGeometry.Roll(seed);
            float swing=Math.Min(46,depth*.22f)*(FarmPlotGeometry.Roll(seed^0x31dcf27u)<.5f?1:-1);
            var heights=new Dictionary<long,float>();
            // Keep a flag lot's narrow strip straight. On open lots try an
            // edge run, a broad sweep or a direct approach. The alternatives
            // let a drive skirt water or a steep bank on either side.
            if(flag)
                return Fit(.60f,0,out lane)||Fit(.74f,0,out lane)||Fit(.46f,0,out lane)||
                    Fit(.53f,swing*.34f,out lane)||Fit(.53f,-swing*.34f,out lane);
            if(depth>42&&style<.33f&&Fit(.56f,0,out lane))return true;
            if(depth>42&&style>.65f&&Fit(0,swing,out lane))return true;
            return Fit(0,0,out lane)||Fit(0,-swing,out lane)||
                ((depth<=42||style<=.65f)&&Fit(0,swing,out lane))||
                (depth>42&&style>=.33f&&Fit(.56f,0,out lane));

            bool Fit(float straight,float bow,out RuralLane result)
            {
                result=null;
                var start=inward*(straight*depth);
                float span=depth*(1-straight);
                float handle=Math.Min(span*.47f,(end-start).magnitude*.35f);
                var a=start+inward*handle;
                var b=end+front*handle;
                int steps=Math.Clamp(Mathf.CeilToInt(((end-start).magnitude+2*Math.Abs(bow))/5),6,180);
                var points=new FarmVertex[steps+(straight>0?4:3)];
                int at=0;
                points[at++]=new FarmVertex(entry.Point);
                points[at++]=new FarmVertex(edge);
                if(straight>0)points[at++]=new FarmVertex(edge.X+start.x,edge.Z+start.y);
                for(int i=1;i<steps;i++)
                {
                    float t=(float)i/steps,u=1-t;
                    // A quartic lateral offset leaves both end tangents intact.
                    var p=start*(u*u*u)+a*(3*u*u*t)+b*(3*u*t*t)+end*(t*t*t)+
                        entry.Direction*(16*bow*t*t*u*u);
                    points[at++]=new FarmVertex(edge.X+p.x,edge.Z+p.y);
                }
                points[at++]=new FarmVertex(approach);
                points[at]=new FarmVertex(apron);
                var candidate=new RuralLane{points=points,width=laneWidth};
                if(!ContainsRuralLane(shape,candidate,map.ExtentMetres)||!Passable(candidate))return false;
                result=candidate;
                return true;
            }

            bool Passable(RuralLane candidate)
            {
                var previous=inward;
                for(int i=1;i<candidate.points.Length;i++)
                {
                    var from=i==1?entry.Offset(side*road.Profile.HalfWidth):candidate.points[i-1].Point;
                    var to=candidate.points[i].Point;
                    Vector2 delta=new((float)(to.X-from.X),(float)(to.Z-from.Z));
                    float length=delta.magnitude;
                    var direction=delta/length;
                    if(Vector2.Dot(previous,direction)<.72f)return false;
                    previous=direction;
                    var normal=new Vector2(-direction.y,direction.x);
                    int steps=Mathf.CeilToInt(length/3);
                    float last=0;
                    for(int j=0;j<=steps;j++)
                    {
                        var center=Move(from,direction,j*length/steps);
                        if(!Sample(center,out float y)||j>0&&Math.Abs(y-last)>.18f*length/steps)return false;
                        last=y;
                        for(int sign=-1;sign<=1;sign+=2)
                            if(!Sample(Move(center,normal,sign*candidate.width*.5f),out float shoulder)||
                                Math.Abs(shoulder-y)>.15f*candidate.width*.5f)return false;
                    }
                }
                return true;
            }

            bool Sample(MapPoint point,out float height)
            {
                height=map.Height(point,heights);
                return height>WaterFlow.SeaLevel+.12f&&map.WaterKind(point.X,point.Z)==0&&
                    (wet==null||!wet(point));
            }
        }
    }
}
