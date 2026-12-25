using System;
using System.Collections.Generic;
using Clipper2Lib;

namespace ProjectCounty.Foundation
{
    // Append only. Saved maps and network messages use these numeric values.
    public enum IndustryKind { Factory, Plaza, Grocery, OneWorldTradeCenter }

    // Reuse the fitted site geometry and access point, keeping it out of residential counts.
    [Serializable]
    public sealed class Workplace
    {
        public IndustryKind kind;
        public TownHome site;
    }

    public sealed partial class TownSimulation
    {
        const int MaximumWorkplaces=512;
        // The 60.96 m base has projecting entrance canopies. Reserve the full
        // square plaza even when a bend or a neighboring claim clips the lot.
        internal const float TowerPad=74;
        const float TowerLot=84;
        const int TowerFloors=94;
        const string TowerTemplate="one_world_trade_center";
        static string SiteTemplate(IndustryKind kind)=>kind switch
        {
            IndustryKind.Factory=>"factory",
            IndustryKind.Plaza=>"factory_plaza",
            IndustryKind.Grocery=>"grocery",
            IndustryKind.OneWorldTradeCenter=>TowerTemplate,
            _=>null
        };

        readonly List<Workplace> workplaces=new();
        public IReadOnlyList<Workplace> Workplaces=>workplaces;
        internal event Action<Workplace> WorkplaceAdded;

        internal bool PreviewIndustry(MapPoint point,IndustryKind kind,Func<MapPoint,bool> wet,
            out TownHome site,out string error)
        {
            site=default;
            if(TownGrowthRules.Current==null){error="Growth settings could not be loaded.";return false;}
            if(workplaces.Count>=MaximumWorkplaces){error="The map has reached its workplace limit.";return false;}
            error="Choose a site beside a local road.";
            string template=SiteTemplate(kind);
            if(!ValidPoint(point)||template==null)return false;
            bool plaza=kind==IndustryKind.Plaza;
            bool tower=kind==IndustryKind.OneWorldTradeCenter;
            float frontage=tower?TowerLot:plaza?84:48,depth=tower?TowerLot:plaza?76:46;
            double nearest=depth*depth;
            RoadNetwork.Path street=null;
            RoadNetwork.Station entry=default;
            foreach(var path in NearbyStreets(point,depth))
            {
                if(!HasFrontage(path))continue;
                var at=path.Nearest(point);
                double distance=DistanceSquared(point,at.Point);
                if(distance>=nearest)continue;
                street=path;entry=at;nearest=distance;
            }
            if(street==null)return false;
            int side=(point.Z-entry.Point.Z)*entry.Direction.x-(point.X-entry.Point.X)*entry.Direction.y<0?-1:1;
            var candidate=new LotSite(street,entry.Distance,side,entry.Offset(side*FrontOffset(street)),0);
            // Industrial sites can also go on unincorporated land. Use the same setbacks,
            // grade, water, junction and parcel checks as a residential property.
            if(!FitParcel(candidate,null,template,frontage,depth,tower?TowerPad*TowerPad:plaza?3240:810,
                tower?TowerFloors:1,.92f,.95f,wet,null,out site,null,out _,
                requestedSetback:tower?(TowerLot-TowerPad)*.5f:null,fixedWidth:tower?TowerPad:null)||
                !ValidParcel(site.parcel,map.ExtentMetres,tower)||tower&&!ValidTowerPad(site))
            {
                error=tower?"Needs a clear, level 84 × 84 m site beside the road.":$"Needs {frontage} m of clear, level frontage.";
                return false;
            }
            error=null;
            return true;
        }

        internal void AddWorkplace(Workplace workplace)
        {
            if(workplaces.Count>=MaximumWorkplaces||!ValidWorkplace(workplace,map.ExtentMetres)||
                !map.Roads.Roads.TryGetValue(workplace.site.parcel.roadId,out var path)||!HasFrontage(path))
                throw new ArgumentException("Invalid workplace or missing access road.");
            var claim=new Claim(workplace.site);
            var blockers=new Paths64();
            CollectSiteBlockers(claim.Bounds,blockers);
            map.Farms.CollectTownBlockers(claim.Bounds,blockers);
            if(Intersects(claim.Shape,blockers))throw new ArgumentException("Occupied industrial site.");
            workplaces.Add(workplace);
            IndexClaim(claim,true);
            InvalidateReview(claim.Bounds.Samples);
            RefreshEconomy();
            WorkplaceAdded?.Invoke(workplace);
        }

        internal Workplace[] ExportWorkplaces()=>workplaces.ToArray();

        static bool ValidWorkplace(Workplace item,double extent)
        {
            if(item==null||SiteTemplate(item.kind)==null)return false;
            bool tower=item.kind==IndustryKind.OneWorldTradeCenter;
            if(!ValidHome(item.site,extent,tower)||item.site.parcel?.boundary is not {Length:>0})return false;
            var parcel=item.site.parcel;
            if(parcel.template!=SiteTemplate(item.kind)||tower&&!ValidTowerPad(item.site))return false;
            var shape=FarmPlotGeometry.Paths(parcel.boundary);
            var bounds=FarmPlotGeometry.Bounds(shape);
            return bounds.Width<=140&&bounds.Height<=140&&FarmPlotGeometry.Contains(shape,item.site.Point)&&
                DistanceSquared(parcel.Access,item.site.Point)<100*100;
        }

        static bool ValidTowerPad(TownHome site)
        {
            var parcel=site.parcel;
            if(parcel.ranchId!=0||parcel.buildingWidth!=TowerPad||parcel.buildingDepth!=TowerPad)return false;
            // Recheck the whole pad on load. Allow for cm rounding at rotated edges.
            double angle=site.heading*Math.PI/180;
            var axis=new UnityEngine.Vector2((float)Math.Cos(angle),-(float)Math.Sin(angle));
            var pad=new Paths64{FarmPlotGeometry.Path(BuildingCorners(site.Point,axis,TowerPad-.06f,TowerPad-.06f))};
            return Math.Abs(Clipper.Area(Clipper.Difference(pad,FarmPlotGeometry.Paths(parcel.boundary),FillRule.NonZero)))<=.5;
        }

        static bool Intersects(Paths64 a,Paths64 b)=>b.Count!=0&&
            Math.Abs(Clipper.Area(Clipper.Intersect(a,b,FillRule.NonZero)))>.5;

        // Validate the candidate snapshot before replacing the running simulation.
        internal static bool ValidWorkplaces(Workplace[] items,HashSet<int> roadIds,TownRecord[] towns,FarmRecord[] farms,double extent=TerrainMap.Extent)
        {
            if(items==null||items.Length==0)return true;
            if(items.Length>MaximumWorkplaces)return false;
            var industrial=new List<Claim>();
            foreach(var item in items)
            {
                if(!ValidWorkplace(item,extent)||!roadIds.Contains(item.site.parcel.roadId))return false;
                var claim=new Claim(item.site);
                if(Occupied(claim.Shape))return false;
                industrial.Add(claim);
            }
            if(towns!=null)foreach(var town in towns)
                foreach(var home in town.homes)
                    if(Occupied(new Claim(home).Shape))return false;
            if(farms!=null)foreach(var farm in farms)
            {
                if(Occupied(FarmPlotGeometry.Yard(new MapPoint(farm.x,farm.z))))return false;
                if(farm.parcels!=null)foreach(var field in farm.parcels)
                    if(Occupied(FarmPlotGeometry.Paths(field.rings)))return false;
            }
            return true;

            bool Occupied(Paths64 shape)
            {
                var bounds=FarmPlotGeometry.Bounds(shape);
                foreach(var claim in industrial)
                    if(claim.Bounds.Overlaps(bounds)&&Intersects(claim.Shape,shape))return true;
                return false;
            }
        }
    }
}
