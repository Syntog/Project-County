using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public enum RuralLayout { Roadside, Deep, Rear, Pair }

    [Serializable]
    public sealed class RuralLane
    {
        public FarmVertex[] points;
        public float width;
        public bool shop;
    }

    // The property owns the land once. Each residence has its own approach
    // and garage, but shares the legal outline with the other residence.
    [Serializable]
    public sealed class RuralProperty
    {
        public int id;
        public RuralLayout layout;
        public TownHome[] homes;
        public RuralLane[] lanes;
        public double Acres=>FarmPlotGeometry.Acres(FarmPlotGeometry.Paths(homes[0].parcel.boundary));
    }

    [Serializable]
    public sealed class RuralState
    {
        public RuralProperty[] properties;
        public int cursor;
        public double wait;
        public bool enabled;
    }

    public sealed partial class TownSimulation
    {
        readonly List<RuralProperty> ruralProperties=new();
        readonly HashSet<int> ruralRoads=new();
        readonly List<int> ruralFrontage=new();
        int ruralCursor;
        double ruralClock,ruralWait=9;
        public bool RuralEnabled {get;set;}=true;
        public IReadOnlyList<RuralProperty> RuralProperties=>ruralProperties;
        public int RuralHomes {get;private set;}
        public event Action<RuralProperty> RuralAdded;

        internal RuralState ExportRural()=>new(){properties=ruralProperties.ToArray(),
            cursor=ruralCursor,wait=ruralWait,enabled=RuralEnabled};

        void ReplaceRural(RuralState state)
        {
            ruralProperties.Clear();ruralRoads.Clear();RuralHomes=0;
            ruralCursor=state?.cursor??0;ruralWait=state?.wait??9;
            RuralEnabled=state?.enabled??true;ruralClock=currentTime;
            if(state!=null)foreach(var property in state.properties)AddRural(property,false);
        }

        internal static bool ValidRural(RuralState state,HashSet<int> roadIds=null,double extent=TerrainMap.Extent)
        {
            if(state==null)return true;
            if(state.properties==null||state.cursor<0||!double.IsFinite(state.wait)||state.wait<0||state.wait>3600)return false;
            int id=1;
            foreach(var p in state.properties)
                if(!ValidRuralProperty(p,id++,roadIds,extent))return false;
            return true;
        }

        static bool ValidRuralProperty(RuralProperty p,int id,HashSet<int> roads,double extent)
        {
            if(p==null||p.id!=id||(uint)p.layout>(uint)RuralLayout.Pair||
                p.homes==null||p.homes.Length!=(p.layout==RuralLayout.Pair?2:1)||
                p.lanes==null||p.lanes.Length!=p.homes.Length)return false;
            Paths64 shape=null;
            for(int i=0;i<p.homes.Length;i++)
            {
                var home=p.homes[i];var parcel=home.parcel;var lane=p.lanes[i];
                if(!ValidHome(home,extent)||home.type!=HousingType.House||parcel==null||parcel.ranchId<=0||
                    parcel.template!="country_home"||roads!=null&&!roads.Contains(parcel.roadId)||
                    lane?.points is not {Length:>=3 and <=192}||!(lane.width>=2&&lane.width<=8))return false;
                foreach(var v in lane.points)if(!ValidPoint(v.Point,extent))return false;
                var footprint=FarmPlotGeometry.Paths(parcel.boundary);
                if(i==0)
                {
                    shape=footprint;
                    var bounds=FarmPlotGeometry.Bounds(shape);
                    if(bounds.Width>1100||bounds.Height>1100||FarmPlotGeometry.Acres(shape)<.25)return false;
                }
                else if(p.homes[0].parcel.roadId!=parcel.roadId||
                    Math.Abs(Clipper.Area(Clipper.Xor(shape,footprint,FillRule.NonZero)))>.5)return false;
                var ranch=RanchCatalog.Get(parcel.ranchId);
                var end=RuralPoint(home,ranch.DriveWidth>0?ranch.DriveX:0,ranch.Depth*.5f+6);
                if(DistanceSquared(parcel.Access,lane.points[0].Point)>.01||
                    DistanceSquared(end,lane.points[^1].Point)>.01||
                    !YardInside(shape,home)||!ContainsRuralLane(shape,lane,extent))return false;
            }
            return p.homes.Length==1||IndependentSites(p);
        }

        internal bool ReceiveRural(RuralProperty property)
        {
            if(!ValidRuralProperty(property,ruralProperties.Count+1,null,map.ExtentMetres)||
                !map.Roads.Roads.TryGetValue(property.homes[0].parcel.roadId,out var path)||!HasFrontage(path))return false;
            foreach(var h in property.homes)
                if(DistanceSquared(path.Nearest(h.parcel.Access).Point,h.parcel.Access)>.25)return false;
            var shape=FarmPlotGeometry.Paths(property.homes[0].parcel.boundary);
            if(OverlapsProperty(shape))return false;
            var blockers=new Paths64();
            map.Farms.CollectTownBlockers(FarmPlotGeometry.Bounds(shape),blockers);
            if(Intersects(shape,blockers))return false;
            AddRural(property,true);
            return true;
        }

        void AddRural(RuralProperty property,bool notify)
        {
            var claim=new Claim(property.homes[0],property);
            ruralProperties.Add(property);
            RuralHomes+=property.homes.Length;
            HouseholdMarketChanged();
            ruralRoads.Add(property.homes[0].parcel.roadId);
            populationRevision++;
            IndexClaim(claim,notify);
            if(!notify)return;
            InvalidateReview(claim.Bounds.Samples);
            RuralAdded?.Invoke(property);
        }

        public RuralProperty RuralAt(MapPoint point)
        {
            if(ruralProperties.Count!=0&&parcelIndex.TryGetValue(ClaimKey((int)(point.X/ClaimBucket),
                (int)(point.Z/ClaimBucket)),out var claims))
                foreach(var claim in claims)
                    if(claim.Rural!=null&&claim.Bounds.Contains(point)&&FarmPlotGeometry.Contains(claim.Shape,point))
                        return claim.Rural;
            return null;
        }

        internal static MapPoint RuralPoint(TownHome home,float x,float z)
        {
            float radians=home.heading*Mathf.Deg2Rad,s=Mathf.Sin(radians),c=Mathf.Cos(radians);
            return new MapPoint(home.x+x*c+z*s,home.z-x*s+z*c);
        }

        internal static FarmRing[] RuralLawn(TownHome home)
        {
            FarmVertex At(float x,float z)=>new(RuralPoint(home,x,z));
            return new[]{new FarmRing{points=new[]{At(-24,-18),At(24,-18),At(24,22),At(-24,22)}}};
        }

        static bool YardInside(Paths64 shape,TownHome home)=>
            Math.Abs(Clipper.Area(Clipper.Difference(FarmPlotGeometry.Paths(RuralLawn(home)),shape,FillRule.NonZero)))<.5;

        // The full claim blocks competing development. Only yards and gravel
        // remove woodland, so a much larger title can keep its own tree cover.
        internal bool ClearsTrees(MapPoint point)
        {
            if(!parcelIndex.TryGetValue(ClaimKey((int)(point.X/ClaimBucket),(int)(point.Z/ClaimBucket)),out var claims))return false;
            foreach(var claim in claims)
            {
                if(!claim.Bounds.Contains(point))continue;
                if(claim.Rural==null){if(FarmPlotGeometry.Contains(claim.Shape,point))return true;continue;}
                foreach(var home in claim.Rural.homes)
                {
                    double x=point.X-home.x,z=point.Z-home.z;
                    float s=Mathf.Sin(home.heading*Mathf.Deg2Rad),c=Mathf.Cos(home.heading*Mathf.Deg2Rad);
                    if(Math.Abs(x*c-z*s)<26&&Math.Abs(x*s+z*c-2)<22)return true;
                }
                foreach(var lane in claim.Rural.lanes)
                    if(NearLane(lane,point,5.5))return true;
            }
            return false;
        }

        static bool NearLane(RuralLane lane,MapPoint point,double radius)
        {
            for(int i=1;i<lane.points.Length;i++)
            {
                var a=lane.points[i-1];var b=lane.points[i];
                double dx=b.x-a.x,dz=b.z-a.z,x=point.X-a.x,z=point.Z-a.z;
                double t=Math.Clamp((x*dx+z*dz)/Math.Max(.000001,dx*dx+dz*dz),0,1);
                x-=t*dx;z-=t*dz;
                if(x*x+z*z<radius*radius)return true;
            }
            return false;
        }

        static bool IndependentSites(RuralProperty property)
        {
            if(DistanceSquared(property.homes[0].Point,property.homes[1].Point)<68*68)return false;
            for(int i=0;i<2;i++)
            {
                var other=property.lanes[1-i];
                if(NearLane(other,property.homes[i].Point,36))return false;
                foreach(var p in property.lanes[i].points)if(NearLane(other,p.Point,9))return false;
            }
            return true;
        }

        void TrackRuralRoad(RoadNetwork.Path road,bool add)
        {
            if(!HasFrontage(road)||road.Length<90||road.Road.type==RoadType.Arterial)return;
            int index=ruralFrontage.BinarySearch(road.Road.id);
            if(add&&index<0)ruralFrontage.Insert(~index,road.Road.id);
            else if(!add&&index>=0)ruralFrontage.RemoveAt(index);
        }

        void ResetRuralRoads()
        {
            ruralFrontage.Clear();
            foreach(var road in map.Roads.Roads.Values)TrackRuralRoad(road,true);
        }

        // One bounded survey per simulation interval. Sorted road IDs and a
        // persisted cursor make candidate selection independent of frame rate.
        internal void AdvanceRural(double time,Func<MapPoint,bool> wet,bool simulate)
        {
            double elapsed=Math.Max(0,time-ruralClock);ruralClock=time;
            if(!simulate||!RuralEnabled||ruralFrontage.Count==0)return;
            ruralWait-=elapsed;
            if(ruralWait>0)return;
            ruralWait=Math.Max(0,ruralWait+14);
            uint turn=(uint)ruralCursor;
            ruralCursor=ruralCursor==int.MaxValue?0:ruralCursor+1;
            uint seed=unchecked((turn+1)*0x9e3779b9u);
            int id=ruralFrontage[(int)(FarmPlotGeometry.Roll(seed)*ruralFrontage.Count)%ruralFrontage.Count];
            var road=map.Roads.Roads[id];
            float travel=Mathf.Lerp(38,road.Length-38,FarmPlotGeometry.Roll(seed+11));
            int side=FarmPlotGeometry.Roll(seed+17)<.5f?-1:1;
            var entry=road.At(travel);
            if(map.Jurisdictions.CityAt(entry.Point)!=null)return;
            // Keep long undeveloped gaps between independent groups.
            var area=new FarmBounds(entry.Point.X,entry.Point.Z,entry.Point.X,entry.Point.Z).Expanded(210);
            foreach(var claim in ClaimsIn(area))if(claim.Rural!=null)return;
            float style=FarmPlotGeometry.Roll(seed+33);
            var layout=style<.28f?RuralLayout.Roadside:style<.73f?RuralLayout.Deep:
                style<.88f?RuralLayout.Rear:RuralLayout.Pair;
            if(PlanRuralSite(road,travel,side,layout,wet,out var property))
                AddRural(property,true);
        }
    }
}
