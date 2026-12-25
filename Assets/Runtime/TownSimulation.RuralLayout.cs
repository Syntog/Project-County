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
            error="Choose a local or county road in the countryside or on the outskirts of town.";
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
            var entrance=road.At(station);
            int side=offset<0?-1:1;
            var city=map.Jurisdictions.CityAt(entrance.Point);
            if(city!=null&&!OnOutskirts(city,InArea(city.Id)?.Center??city.Label,
                entrance.Offset(side*FrontOffset(road))))return false;
            error="Needs clear frontage, dry building sites and room for a driveway. Try farther along the road.";
            if(!PlanRuralSite(road,station,side,layout,wet,out property,city))return false;
            if(place)AddRural(property,true);
            error=null;
            return true;
        }

        // A newly founded town can have a very small boundary. Keep its first
        // streets compact even where the settlement phase reaches the edge.
        static bool OnOutskirts(JurisdictionMap.Area limits,MapPoint center,MapPoint entry)
        {
            double distance=DistanceSquared(center,entry);
            if(distance<250*250||!limits.Contains(entry))return false;
            float phase=limits.SettlementPhase(entry);
            return phase>=.52f||distance>=550*550&&phase>=.38f;
        }

        IEnumerable<byte> ReviewOutskirts(GrowthReview work,List<RoadNetwork.Path> streets,Func<MapPoint,bool> wet)
        {
            var town=work.Town;
            BlockFrontages blocks=null;
            int budget=12;
            foreach(var road in streets)
            {
                if(road.Length<400||road.Road.type==RoadType.Arterial||road.Road.stagedArterial)continue;
                int shift=town.LastDecision.review/12;
                for(int i=0;i<12;i++)
                {
                    var travel=road.Length*(.07f+((shift+i*5)%12)*.078f);
                    int side=((i+shift)&1)==0?1:-1;
                    var edge=road.At(travel).Offset(side*FrontOffset(road));
                    if(!OnOutskirts(town.Limits,town.Center,edge)||!Dry(edge,wet))continue;
                    float pull=(float)Appeal(town.Employers,edge,road.Road.id);
                    if(town.EconomicGrowth&&pull<1)continue;
                    if(map.ManualRoadsOnly)blocks??=new BlockFrontages(this,town);
                    var site=new LotSite(road,travel,side,edge,DistanceSquared(town.Center,edge),pull);
                    if(GrowOutskirts(town,site,wet,blocks)){work.Grew=true;yield break;}
                    if(--budget==0)yield break;
                    yield return 0;
                }
            }
        }

        // The winner of the town's normal frontage review establishes demand
        // and road access. Fit the whole property on the live map, after any
        // worker surveys and street proposals have finished.
        bool GrowOutskirts(Town town,LotSite site,Func<MapPoint,bool> wet,BlockFrontages plan)
        {
            if(!RuralEnabled||town.Homes.Count<3||site.Road.Length<90||site.Demand>55||
                !OnOutskirts(town.Limits,town.Center,site.Edge))return false;
            var road=site.Road;
            uint seed=SiteSeed(site.Edge)^town.LayoutSeed;
            float style=Land.Roll(seed);
            bool pair=!town.EconomicGrowth||town.HouseholdTarget-town.HouseholdCount>=2;
            var first=style<.13f&&pair?RuralLayout.Pair:style<.35f?RuralLayout.Rear:
                style<.90f?RuralLayout.Deep:RuralLayout.Roadside;
            // Offset entrances independently on the two sides. Leave room
            // for a yard beside the last claim and avoid mirrored driveways.
            var at=road.At(site.Travel);
            float sign=(at.Point.X-town.Center.X)*at.Direction.x+(at.Point.Z-town.Center.Z)*at.Direction.y<0?-1:1;
            float offset=first==RuralLayout.Pair?105:24+Land.Roll(seed^0xb53fa123u)*54;
            float next=site.Travel+sign*offset;
            if(next>32&&next<road.Length-32&&Fit(next,first))return true;
            if(Fit(site.Travel,first))return true;
            if(first!=RuralLayout.Deep&&Fit(site.Travel,RuralLayout.Deep))return true;
            // Narrow strips added during annexation can still hold an inset
            // house. Keep a compact street lot if even that cannot fit.
            return Fit(site.Travel,RuralLayout.Deep,true)||
                first!=RuralLayout.Roadside&&Fit(site.Travel,RuralLayout.Roadside);

            bool Fit(float station,RuralLayout style,bool narrow=false)
            {
                var edge=road.At(station).Offset(site.Side*FrontOffset(road));
                if(plan?.Covers(road,site.Side,station)==true)return false;
                if(station!=site.Travel&&!OnOutskirts(town.Limits,town.Center,edge))return false;
                if(!PlanRuralSite(road,station,site.Side,style,wet,out var property,town.Limits,narrow))return false;
                if(plan?.Overlaps(property.homes[0].parcel)==true)return false;
                foreach(var home in property.homes)
                {
                    if(town.InConstruction(home.Point))return false;
                    if(town.EconomicGrowth&&Appeal(town.Employers,home.Point,road.Road.id)<1)return false;
                    if(map.IsProcedural&&!map.Suitability.HousingAt(home.x,home.z).Buildable)return false;
                }
                AddRural(property,true);
                Decide(town,"Built rural property",style==RuralLayout.Pair?
                    "Two homes share one property":"Settled on the outskirts",road.Road.id);
                return true;
            }
        }

        bool PlanRuralSite(RoadNetwork.Path road,float station,int side,RuralLayout layout,
            Func<MapPoint,bool> wet,out RuralProperty property,JurisdictionMap.Area limits=null,bool narrow=false)
        {
            property=null;
            var at=road.At(station);
            float front=FrontOffset(road);
            if(OwnsPoint(at.Offset(side*(front+1)))||map.Farms.At(at.Offset(side*(front+1)))!=null)return false;
            // Hold the pattern steady while the entrance moves along a stretch.
            uint seed=SiteSeed(road.At(Mathf.Floor(station/80)*80).Point)^(uint)(side+2);
            float Roll(uint salt)=>Land.Roll(unchecked(seed+salt*0x9e3779b9u));
            bool pair=layout==RuralLayout.Pair,flag=layout==RuralLayout.Rear,small=layout==RuralLayout.Roadside;
            float fullWidth=narrow?62+Roll(1)*28:small?61+Roll(1)*16:flag?206+Roll(1)*32:pair?295+Roll(1)*80:96+Roll(1)*176;
            float depth=narrow?104+Roll(2)*46:small?70+Roll(2)*12:flag?246+Roll(2)*40:pair?268+Roll(2)*110:180+Roll(2)*165;
            float available=2*(Mathf.Min(station,road.Length-station)-2);
            float width=Mathf.Min(fullWidth,available);
            if(width<(small||narrow?54:flag?148:pair?200:72))return false;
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
            double minimumArea=Land.Acres(subject)*.52;
            if(limits!=null)
            {
                subject=Clipper.Intersect(subject,MunicipalShape(limits),FillRule.NonZero);
                if(subject.Count==0||Land.Acres(subject)<minimumArea)return false;
            }
            var blockers=new Paths64();
            CollectSiteBlockers(bounds,blockers);
            // Keep the connected dry side of a country property. A narrow
            // creek can pass between every sampled building and drive point.
            RiverBanks(bounds,blockers);
            map.Farms.CollectTownBlockers(bounds,blockers);
            foreach(var street in map.Roads.PathsNear(bounds.Center,Math.Max(bounds.Width,bounds.Height)*.5+40))
                blockers.AddRange(Land.Road(street));
            foreach(var city in map.Jurisdictions.Areas)
                if(city.IsCity&&city.Id!=limits?.Id&&bounds.Left<city.maxX&&bounds.Right>city.minX&&bounds.Bottom<city.maxZ&&bounds.Top>city.minZ)
                    blockers.AddRange(MunicipalShape(city));

            // Retain notches beside earlier homes but never claim disconnected remnants.
            foreach(var shape in Land.Parts(ClipType.Difference,subject,blockers))
            {
                if(shape.Count>12||shape.Exists(r=>r.Count>260)||Land.Acres(shape)<minimumArea||
                    !Land.Contains(shape,at.Offset(side*(front+1)))||
                    Intersects(shape,blockers)||OverlapWithClaim(shape,Land.Bounds(shape))||
                    CutsChannel(shape,Land.Bounds(shape)))continue;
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
                    if(!Land.Contains(shape,entry)||!Dry(entry,wet)||limits!=null&&!limits.Contains(entrance.Point))return false;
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
                        if(!YardInside(shape,home)||!RuralGround(home,ranch,wet)||
                            map.IsProcedural&&!map.Suitability.CanBuild(center,new Vector2(facing.y,-facing.x),
                                ranch.Width,ranch.Depth,wet))continue;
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
