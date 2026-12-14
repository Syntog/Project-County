using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // The click chooses the entrance and the side of a public road. Both
        // preview and commit fit from scratch against the live parcel index.
        internal bool PlanRural(MapPoint nearRoad,RuralLayout layout,Func<MapPoint,bool> wet,
            out RuralProperty property,out string error,bool place=false)
        {
            property=null;
            error="Choose a site beside a local or county road outside city limits.";
            if(!ValidPoint(nearRoad))return false;
            RoadNetwork.Path road=null;
            double best=140*140;
            float station=0,offset=0;
            foreach(var path in map.Roads.PathsNear(nearRoad,140))
            {
                if(!HasFrontage(path))continue;
                var at=path.Nearest(nearRoad);
                double d=DistanceSquared(nearRoad,at.Point);
                if(d>best||d==best&&road!=null&&path.Road.id>road.Road.id)continue;
                offset=(float)((nearRoad.Z-at.Point.Z)*at.Direction.x-(nearRoad.X-at.Point.X)*at.Direction.y);
                road=path;best=d;station=at.Distance;
            }
            if(road==null||Mathf.Abs(offset)<road.Profile.HalfWidth)return false;
            if(map.Jurisdictions.CityAt(road.At(station).Point)!=null)return false;
            error="Needs clear frontage, dry building sites and room for a driveway. Try farther along the road.";
            if(!PlanRuralSite(road,station,offset<0?-1:1,layout,wet,out property))return false;
            if(place)AddRural(property,true);
            error=null;
            return true;
        }

        bool PlanRuralSite(RoadNetwork.Path road,float station,int side,RuralLayout layout,
            Func<MapPoint,bool> wet,out RuralProperty property)
        {
            property=null;
            var at=road.At(station);
            float front=FrontOffset(road);
            if(OwnsPoint(at.Offset(side*(front+1)))||map.Farms.At(at.Offset(side*(front+1)))!=null)return false;
            // Hold the pattern steady while the entrance moves along a stretch.
            uint seed=SiteSeed(road.At(Mathf.Floor(station/80)*80).Point)^(uint)(side+2);
            float Roll(uint salt)=>Land.Roll(unchecked(seed+salt*0x9e3779b9u));
            bool pair=layout==RuralLayout.Pair,flag=layout==RuralLayout.Rear,small=layout==RuralLayout.Roadside;
            float fullWidth=small?61+Roll(1)*16:flag?206+Roll(1)*32:pair?295+Roll(1)*80:96+Roll(1)*176;
            float depth=small?70+Roll(2)*12:flag?246+Roll(2)*40:pair?268+Roll(2)*110:180+Roll(2)*165;
            float available=2*(Mathf.Min(station,road.Length-station)-2);
            float width=Mathf.Min(fullWidth,available);
            if(width<(small?54:flag?148:pair?200:72))return false;
            float half=width*.5f,neck=flag?8:half;
            float throat=flag?depth*.37f:0;
            // Some long properties keep the entrance near a side line, leaving
            // one continuous meadow between the public road and the house.
            float shift=0;
            if(layout==RuralLayout.Deep&&width<depth*.72f&&Roll(11)<.58f)
            {
                float offset=(Roll(6)<.5f?-1:1)*(half-12);
                if(station+offset-half>=2&&station+offset+half<=road.Length-2)shift=offset;
            }
            Vector2 normal=new(-at.Direction.y*side,at.Direction.x*side);
            MapPoint Local(float x,float z)=>Move(Move(at.Offset(side*front),at.Direction,x+shift),normal,z);
            // Follow the actual right of way at the front. Use a common survey
            // direction at the back so bends do not make the side lines cross.
            var outline=new List<FarmVertex>();
            int count=Mathf.CeilToInt(2*neck/7);
            for(int i=0;i<=count;i++)
            {
                var step=road.At(station+shift+Mathf.Lerp(-neck,neck,(float)i/count));
                if(Vector2.Dot(at.Direction,step.Direction)<.71f)return false;
                outline.Add(new FarmVertex(step.Offset(side*front)));
            }
            if(flag)
            {
                outline.Add(new FarmVertex(Local(neck,throat)));
                outline.Add(new FarmVertex(Local(half,throat)));
            }
            float lean=small?0:(Roll(3)-.5f)*width*.25f;
            outline.Add(new FarmVertex(Local(half+lean,depth)));
            outline.Add(new FarmVertex(Local(-half+lean,depth*(small?1:.93f+.14f*Roll(4)))));
            if(flag)
            {
                outline.Add(new FarmVertex(Local(-half,throat)));
                outline.Add(new FarmVertex(Local(-neck,throat)));
            }
            foreach(var point in outline)if(!ValidPoint(point.Point))return false;
            var subject=new Paths64{Land.Path(outline)};
            var bounds=Land.Bounds(subject);
            var blockers=new Paths64();
            CollectPropertyBlockers(bounds,blockers);
            map.Farms.CollectTownBlockers(bounds,blockers);
            foreach(var street in map.Roads.PathsNear(bounds.Center,Math.Max(bounds.Width,bounds.Height)*.5+40))
                blockers.AddRange(Land.Road(street));
            foreach(var city in map.Jurisdictions.Areas)
                if(city.IsCity&&bounds.Left<city.maxX&&bounds.Right>city.minX&&bounds.Bottom<city.maxZ&&bounds.Top>city.minZ)
                    blockers.AddRange(MunicipalShape(city));

            // Retain notches beside earlier homes but never claim disconnected remnants.
            foreach(var shape in Land.Parts(ClipType.Difference,subject,blockers))
            {
                if(shape.Count>12||shape.Exists(r=>r.Count>260)||Land.Acres(shape)<Land.Acres(subject)*.52||
                    !Land.Contains(shape,at.Offset(side*(front+1)))||
                    Math.Abs(Clipper.Area(Clipper.Intersect(shape,blockers,FillRule.NonZero)))>.5)continue;
                var rings=Land.Rings(shape);
                var candidate=new RuralProperty{id=ruralProperties.Count+1,layout=layout,
                    homes=new TownHome[pair?2:1],lanes=new RuralLane[pair?2:1]};
                if(!Seat(0)||pair&&(!Seat(1)||!IndependentSites(candidate)))continue;
                property=candidate;
                return true;

                bool Seat(int index)
                {
                    float sign=index==0?-1:1;
                    float tap=pair?station+sign*.225f*width:station;
                    var entrance=road.At(tap);
                    foreach(var junction in road.Junctions)
                        if(junction.Roads.TryGetValue(road,out float crossing)&&Mathf.Abs(tap-crossing)<14)return false;
                    var entry=entrance.Offset(side*(front+1));
                    if(!Land.Contains(shape,entry)||!Dry(entry,wet))return false;
                    int ranchId=RanchCatalog.Select(entry.X,entry.Z,48,40);
                    var ranch=RanchCatalog.Get(ranchId);
                    if(ranch==null)return false;
                    var parcel=new TownParcel{roadId=road.Road.id,boundary=rings,template="country_home",ranchId=ranchId,
                        accessX=entrance.Point.X,accessZ=entrance.Point.Z,frontage=2*neck,stories=ranch.Stories,
                        buildingWidth=ranch.Width,buildingDepth=ranch.Depth};
                    uint salt=(uint)(index*25);
                    float fx=Roll(8+salt)>.5f?-1:1;
                    float target=pair?(index==0?.36f:.78f):flag?.76f:Roll(10) switch {<.34f=>.66f,<.67f=>.77f,_=>.86f};
                    float along=pair?sign*width*.265f:small?0:fx*width*(.07f+Roll(9)*.105f);
                    if(shift!=0)along=-Mathf.Sign(shift)*width*.16f;
                    for(int attempt=0;attempt<4;attempt++)
                    {
                        float x=attempt switch {0=>along,1=>pair?along*.76f:-along,2=>pair?along:0,_=>pair?along*.80f:along*.5f};
                        float z=small?Math.Min(depth-23,38+Roll(5+salt)*9):
                            depth*(attempt switch {0 or 1=>target,2=>flag?.83f:pair?.62f:.57f,_=>flag?.64f:.43f});
                        var center=Local(x,z);
                        float angle=attempt==0&&!small?(Roll(17+salt)-.5f)*33:0;
                        var facing=Rotate(-normal,angle);
                        var home=new TownHome{x=center.X,z=center.Z,type=HousingType.House,parcel=parcel,
                            heading=Mathf.Atan2(facing.x,facing.y)*Mathf.Rad2Deg};
                        if(!YardInside(shape,home)||!RuralGround(home,ranch,wet))continue;
                        uint laneSeed=SiteSeed(center)&0x7fffffffu;
                        if(flag||shift!=0)laneSeed|=0x80000000u;
                        if(!TryRuralLane(road,tap,side,home,shape,laneSeed,wet,out var lane))continue;
                        lane.shop=!small&&Roll(12+salt)<.55f;
                        candidate.homes[index]=home;candidate.lanes[index]=lane;
                        return true;
                    }
                    return false;
                }
            }
            return false;
        }

        bool RuralGround(TownHome home,RanchSpec spec,Func<MapPoint,bool> wet)
        {
            float low=float.PositiveInfinity,high=float.NegativeInfinity;
            for(int i=-1;i<=1;i++)
            for(int j=-1;j<=1;j++)
            {
                var point=RuralPoint(home,i*spec.Width*.5f,j*spec.Depth*.5f);
                if(!Dry(point,wet)||map.WaterKind(point.X,point.Z)!=0)return false;
                float y=map.GroundHeight(point);
                low=Math.Min(low,y);high=Math.Max(high,y);
            }
            if(high-low>1.65f)return false;
            for(int i=-2;i<=2;i++)
            for(int j=-2;j<=2;j++)
            {
                var point=RuralPoint(home,i*11,j*9+2);
                if(!Dry(point,wet)||map.WaterKind(point.X,point.Z)!=0||
                    Mathf.Abs(map.GroundHeight(point)-(high+low)*.5f)>3.4f)return false;
            }
            return true;
        }
    }
}
