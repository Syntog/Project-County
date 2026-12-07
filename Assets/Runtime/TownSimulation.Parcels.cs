using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    [Serializable]
    public sealed class TownParcel
    {
        public string template;
        public FarmRing[] boundary;
        public int roadId,stories;
        public double accessX,accessZ;
        public float frontage,buildingWidth,buildingDepth;

        public MapPoint Access=>new(accessX,accessZ);
    }

    public sealed partial class TownSimulation
    {
        const double ClaimBucket=96;
        const float ParcelClearance=.09f;
        readonly Dictionary<long,List<Claim>> parcelIndex=new();
        internal event Action<FarmBounds> ParcelSurfaceChanged;

        internal sealed class Claim
        {
            internal readonly Paths64 Shape;
            internal readonly FarmBounds Bounds;
            internal readonly FarmRing[] Boundary;
            internal readonly byte SurfaceVariant;
            internal Claim(TownHome home)
            {
                Boundary=home.parcel?.boundary;
                Shape=Boundary is {Length:>0}?
                    FarmPlotGeometry.Paths(Boundary):
                    FarmPlotGeometry.Box(new FarmBounds(home.x-5,home.z-5,home.x+5,home.z+5));
                Bounds=FarmPlotGeometry.Bounds(Shape);
                uint seed=unchecked((uint)Math.Round(home.x*100)*73856093u^(uint)Math.Round(home.z*100)*19349663u);
                SurfaceVariant=(byte)(FarmPlotGeometry.Roll(seed)*6);
            }
        }

        readonly struct LotSite
        {
            public readonly RoadNetwork.Path Road;
            public readonly float Travel;
            public readonly int Side;
            public readonly MapPoint Edge;
            public readonly double Score;
            public LotSite(RoadNetwork.Path road,float travel,int side,MapPoint edge,double score)
            {Road=road;Travel=travel;Side=side;Edge=edge;Score=score;}
        }

        sealed class FrontageChoice
        {
            internal LotSite? Site;
            internal TownHome Home;
        }

        IEnumerable<byte> FindFrontage(Town town,List<RoadNetwork.Path> streets,Func<MapPoint,bool> wet,FrontageChoice choice)
        {
            var candidates=new List<LotSite>();
            foreach(var path in streets)
            {
                candidates.AddRange(LotSites(path,town.Limits,town.Center,town.LayoutSeed));
                yield return 0;
            }
            candidates.Sort((a,b)=>
            {
                int order=a.Score.CompareTo(b.Score);
                if(order==0)order=a.Road.Road.id.CompareTo(b.Road.Road.id);
                if(order==0)order=a.Travel.CompareTo(b.Travel);
                if(order==0)order=a.Side.CompareTo(b.Side);
                return order;
            });
            foreach(var site in candidates)
            {
                if(!FitHome(site,town.Limits,town.Center,town.LayoutSeed,wet,null,out var home))
                {
                    yield return 0;
                    continue;
                }
                choice.Site=site;
                choice.Home=home;
                yield break;
            }
        }

        IEnumerable<byte> PreviewStreetLots(Town town,RoadNetwork.Path street,Func<MapPoint,bool> wet,int limit,List<TownHome> lots)
        {
            foreach(var site in LotSites(street,town.Limits,town.Center,town.LayoutSeed))
            {
                if(FitHome(site,town.Limits,town.Center,town.LayoutSeed,wet,lots,out var home))lots.Add(home);
                if(lots.Count>=limit)yield break;
                yield return 0;
            }
        }

        static bool HasFrontage(RoadNetwork.Path path)=>!path.Road.farmConnector&&
            path.Road.type is not (RoadType.Interstate or RoadType.RegionalHighway);

        IEnumerable<LotSite> LotSites(RoadNetwork.Path path,JurisdictionMap.Area limits,MapPoint center,uint seed)
        {
            if(!HasFrontage(path))yield break;
            float step=TownGrowthRules.Current.tuning.version_one.frontage_search_step_m;
            float first=8+step*FarmPlotGeometry.Roll(seed^(uint)path.Road.id)*.6f;
            for(float travel=first;travel<path.Length-7;travel+=step)
            {
                var at=path.At(travel);
                if(!limits.Contains(at.Point))continue;
                foreach(int side in LotSides)
                {
                    var edge=at.Offset(side*FrontOffset(path));
                    if(OccupiedFrontage(edge))continue;
                    double score=DistanceSquared(center,edge)+FarmPlotGeometry.Roll(seed^(uint)(travel*233+side))*3;
                    yield return new LotSite(path,travel,side,edge,score);
                }
            }
        }

        static readonly int[] LotSides={-1,1};
        static float FrontOffset(RoadNetwork.Path path)=>path.Profile.HalfWidth+(path.Profile.Ditches?2.5f:1)+ParcelClearance;

        bool OccupiedFrontage(MapPoint edge)
        {
            long key=ClaimKey((int)(edge.X/ClaimBucket),(int)(edge.Z/ClaimBucket));
            if(!parcelIndex.TryGetValue(key,out var claims))return false;
            foreach(var claim in claims)
                if(claim.Bounds.Contains(edge)&&FarmPlotGeometry.Contains(claim.Shape,edge))return true;
            return false;
        }

        bool FitHome(LotSite site,JurisdictionMap.Area limits,MapPoint center,uint seed,
            Func<MapPoint,bool> wet,List<TownHome> pending,out TownHome home)
        {
            var rules=TownGrowthRules.Current;
            var templates=rules.parcel_templates;
            var tuning=rules.tuning.version_one;
            uint rollSeed=unchecked(seed+(uint)(site.Travel*381)+(uint)site.Road.Road.id*105943u+(uint)site.Side);
            float variation=FarmPlotGeometry.Roll(rollSeed);
            double distance=Math.Sqrt(DistanceSquared(center,site.Edge));
            string primary=distance<tuning.compact_radius_m?
                (variation<.65f?"compact_detached":"standard_detached"):
                distance<tuning.outskirts_radius_m?
                (variation<.58f?"suburban_yard":"detached_deep_yard"):
                distance<tuning.rural_radius_m?
                (variation<.64f?"edge_of_town":"outskirts_house"):
                (variation<.41f?"country_home":"outskirts_house");
            return Try(primary,out home)||
                (primary!="standard_detached"&&Try("standard_detached",out home))||
                (primary!="compact_detached"&&Try("compact_detached",out home))||Try("urban_infill",out home);

            bool Try(string name,out TownHome result)
            {
                result=default;
                var lot=name switch
                {
                    "urban_infill"=>templates.urban_infill,
                    "compact_detached"=>templates.compact_detached,
                    "standard_detached"=>templates.standard_detached,
                    "detached_deep_yard"=>templates.detached_deep_yard,
                    "suburban_yard"=>templates.suburban_yard,
                    "edge_of_town"=>templates.edge_of_town,
                    "outskirts_house"=>templates.outskirts_house,
                    _=>templates.country_home
                };
                float width=lot.frontage_m,depth=lot.depth_m;
                if(name=="country_home")
                {
                    var sizes=lot.reference_acres;
                    float acreage=sizes[Mathf.Min(sizes.Length-1,(int)(variation/.41f*sizes.Length))];
                    depth=Mathf.Sqrt(acreage*4046.8564f*1.6f);width=depth/1.6f;
                }
                float foot=lot.footprint_m2>0?lot.footprint_m2:templates.standard_detached.footprint_m2;
                int stories=lot.stories>0?lot.stories:templates.standard_detached.stories;
                return FitParcel(site,limits,name,width,depth,foot,stories,tuning.minimum_template_fit_fraction,wet,pending,out result);
            }
        }

        bool FitParcel(LotSite site,JurisdictionMap.Area limits,string template,float frontage,float depth,float footprint,
            int stories,float minFit,Func<MapPoint,bool> wet,List<TownHome> pending,out TownHome home)
        {
            home=default;
            var road=site.Road;
            float start=site.Travel-frontage*.5f,end=site.Travel+frontage*.5f;
            if(start<5||end>road.Length-5)return false;
            foreach(var junction in road.Junctions)
                if(junction.Roads.TryGetValue(road,out float junctionTravel)&&
                    junctionTravel>start-6&&junctionTravel<end+6)return false;
            var at=road.At(site.Travel);
            float outward=site.Side*FrontOffset(road);
            var look=new Vector2(at.Direction.y*site.Side,-at.Direction.x*site.Side);
            float buildingWidth=Mathf.Min(frontage-1.5f,Mathf.Sqrt(footprint*1.10f));
            float buildingDepth=footprint/buildingWidth;
            float setback=Mathf.Min(5,depth*.14f);
            var place=at.Offset(outward+site.Side*(setback+buildingDepth*.5f));
            if(!limits.Contains(place)||!Dry(place,wet))return false;
            var building=BuildingCorners(place,at.Direction,buildingWidth,buildingDepth);
            float ground=map.GroundHeight(place);
            foreach(var p in building)
                if(!Dry(p.Point,wet)||Mathf.Abs(map.GroundHeight(p.Point)-ground)>3)return false;

            int sections=Math.Max(1,(int)Math.Ceiling(frontage/7));
            var ring=new FarmVertex[(sections+1)*2];
            for(int i=0;i<=sections;i++)
            {
                var station=road.At(Mathf.Lerp(start,end,i/(float)sections));
                ring[i]=new FarmVertex(station.Offset(outward));
                ring[^(i+1)]=new FarmVertex(station.Offset(outward+site.Side*depth));
            }
            var shape=new Paths64{FarmPlotGeometry.Path(ring)};
            var plan=new Paths64{FarmPlotGeometry.Path(building)};
            var bounds=FarmPlotGeometry.Bounds(shape);
            var blockers=new Paths64();
            CollectPropertyBlockers(bounds,blockers);
            if(pending!=null)
                foreach(var item in pending)blockers.AddRange(FarmPlotGeometry.Paths(item.parcel.boundary));
            map.Farms.CollectTownBlockers(bounds,blockers);
            foreach(var street in map.Roads.PathsNear(bounds.Center,Math.Max(bounds.Width,bounds.Height)*.5+35))
                blockers.AddRange(FarmPlotGeometry.Road(street));
            if(road.Road.id==0)blockers.AddRange(FarmPlotGeometry.Road(road));

            bool within=true;
            for(int i=0,j=ring.Length-1;i<ring.Length;j=i++)
                if(!limits.ContainsSegment(ring[j].Point,ring[i].Point)){within=false;break;}
            if(!within)
            {
                var perimeter=new Path64(limits.Perimeter.Count-1);
                for(int i=0;i<limits.Perimeter.Count-1;i++)
                {
                    var p=limits.Perimeter[i];
                    perimeter.Add(new Point64(Math.Round(p.X*FarmPlotGeometry.Units),Math.Round(p.Z*FarmPlotGeometry.Units)));
                }
                shape=Clipper.Intersect(shape,new Paths64{perimeter},FillRule.NonZero);
            }
            if(shape.Count==0)return false;
            var pieces=FarmPlotGeometry.Parts(blockers.Count==0?ClipType.Union:ClipType.Difference,shape,
                blockers.Count==0?null:blockers);
            if(blockers.Count>0&&pieces.Exists(OverlapsBlocker))
            {
                // Clipper rounds crossings to centimeters. Retry ambiguous boundaries with a two-centimeter clearance.
                var clearance=Clipper.InflatePaths(Clipper.Union(blockers,FillRule.NonZero),2,JoinType.Miter,EndType.Polygon);
                pieces=FarmPlotGeometry.Parts(ClipType.Difference,shape,clearance);
            }
            MapPoint door=at.Offset(outward+site.Side*.32f);
            MapPoint left=road.At(site.Travel-frontage*.22f).Offset(outward+site.Side*.32f);
            MapPoint right=road.At(site.Travel+frontage*.22f).Offset(outward+site.Side*.32f);
            double minArea=frontage*depth*minFit*FarmPlotGeometry.Units*FarmPlotGeometry.Units;
            foreach(var piece in pieces)
            {
                if(Math.Abs(Clipper.Area(piece))<minArea||OverlapsBlocker(piece)||!FarmPlotGeometry.Contains(piece,door)||
                    !FarmPlotGeometry.Contains(piece,left)||!FarmPlotGeometry.Contains(piece,right)||
                    Math.Abs(Clipper.Area(Clipper.Difference(plan,piece,FillRule.NonZero)))>.5||
                    !DryParcel(piece,ground,wet))continue;
                home=new TownHome{x=place.X,z=place.Z,heading=Mathf.Atan2(look.x,look.y)*Mathf.Rad2Deg,
                    parcel=new TownParcel{roadId=road.Road.id,boundary=FarmPlotGeometry.Rings(piece),template=template,
                        accessX=at.Point.X,accessZ=at.Point.Z,frontage=frontage,stories=stories,
                        buildingWidth=buildingWidth,buildingDepth=buildingDepth}};
                return true;
            }
            return false;

            bool OverlapsBlocker(Paths64 piece)=>blockers.Count>0&&
                Math.Abs(Clipper.Area(Clipper.Intersect(piece,blockers,FillRule.NonZero)))>.5;
        }

        bool DryParcel(Paths64 piece,float ground,Func<MapPoint,bool> wet)
        {
            var bounds=FarmPlotGeometry.Bounds(piece);
            foreach(var ring in piece)
                foreach(var vertex in ring)
                    if(!Dry(new MapPoint(vertex.X/FarmPlotGeometry.Units,vertex.Y/FarmPlotGeometry.Units),wet))return false;
            for(double z=bounds.Bottom+4;z<bounds.Top;z+=14)
            for(double x=bounds.Left+4;x<bounds.Right;x+=14)
            {
                var p=new MapPoint(x,z);
                if(FarmPlotGeometry.Contains(piece,p)&&(!Dry(p,wet)||Mathf.Abs(map.GroundHeight(p)-ground)>20))return false;
            }
            return true;
        }

        static FarmVertex[] BuildingCorners(MapPoint center,Vector2 axis,float width,float depth)
        {
            var normal=new Vector2(-axis.y,axis.x);
            var left=Move(center,axis,-width*.5f);
            var right=Move(center,axis,width*.5f);
            return new[]{new FarmVertex(Move(left,normal,-depth*.5f)),new FarmVertex(Move(right,normal,-depth*.5f)),
                new FarmVertex(Move(right,normal,depth*.5f)),new FarmVertex(Move(left,normal,depth*.5f))};
        }

        // Claims are stored at centimeter precision, so touching edges are allowed and any shared interior is rejected.
        internal bool OverlapsProperty(Paths64 shape)
        {
            var bounds=FarmPlotGeometry.Bounds(shape);
            var blockers=new Paths64();
            CollectPropertyBlockers(bounds,blockers);
            return blockers.Count>0&&Math.Abs(Clipper.Area(Clipper.Intersect(shape,blockers,FillRule.NonZero)))>.5;
        }

        internal void CollectPropertyBlockers(FarmBounds area,Paths64 result)
        {
            foreach(var claim in ClaimsIn(area))result.AddRange(claim.Shape);
        }

        internal IEnumerable<Claim> ClaimsIn(FarmBounds area)
        {
            if(parcelIndex.Count==0)yield break;
            HashSet<Claim> seen=null;
            foreach(long key in ClaimKeys(area))
                if(parcelIndex.TryGetValue(key,out var entries))
                    foreach(var claim in entries)
                        if(claim.Bounds.Overlaps(area)&&(seen??=new()).Add(claim))yield return claim;
        }

        void IndexHome(Town town,TownHome home,bool notify=true)
        {
            var claim=new Claim(home);
            town.Claims.Add(claim);
            foreach(long key in ClaimKeys(claim.Bounds))
            {
                if(!parcelIndex.TryGetValue(key,out var entries))parcelIndex[key]=entries=new();
                entries.Add(claim);
            }
            if(notify&&claim.Boundary is {Length:>0})ParcelSurfaceChanged?.Invoke(claim.Bounds);
        }

        void RemoveClaims(Town town)
        {
            foreach(var claim in town.Claims)
            {
                if(claim.Boundary is {Length:>0})ParcelSurfaceChanged?.Invoke(claim.Bounds);
                foreach(long key in ClaimKeys(claim.Bounds))
                {
                    var entries=parcelIndex[key];
                    entries.Remove(claim);
                    if(entries.Count==0)parcelIndex.Remove(key);
                }
            }
        }

        static long ClaimKey(int x,int z)=>((long)x<<32)|(uint)z;
        static IEnumerable<long> ClaimKeys(FarmBounds bounds)
        {
            for(int z=(int)(bounds.Bottom/ClaimBucket);z<=(int)(bounds.Top/ClaimBucket);z++)
            for(int x=(int)(bounds.Left/ClaimBucket);x<=(int)(bounds.Right/ClaimBucket);x++)yield return ClaimKey(x,z);
        }

        static bool ValidParcel(TownParcel parcel)
        {
            if(parcel?.boundary==null||parcel.boundary.Length==0)return parcel==null||
                parcel.roadId==0&&string.IsNullOrEmpty(parcel.template);
            if(parcel.template==null||parcel.template.Length>32||parcel.roadId<=0||parcel.stories is <1 or >4||
                !ValidPoint(parcel.Access)||!(parcel.frontage>=5&&parcel.frontage<=400)||
                !(parcel.buildingWidth>=1&&parcel.buildingWidth<=200)||!(parcel.buildingDepth>=1&&parcel.buildingDepth<=200)||
                parcel.boundary.Length>12)return false;
            foreach(var ring in parcel.boundary)
            {
                if(ring?.points==null||ring.points.Length is <3 or >260)return false;
                foreach(var p in ring.points)if(!ValidPoint(p.Point))return false;
            }
            return true;
        }
    }
}
