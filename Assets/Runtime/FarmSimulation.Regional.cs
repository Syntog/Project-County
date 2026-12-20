using System;
using System.Collections.Generic;
using System.Threading;
using Clipper2Lib;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class FarmSimulation
    {
        // The regional builder runs on a fresh map with the full public road
        // graph installed. A site never changes that graph or creates a town.
        internal void SeedRegional(CancellationToken token,Action<float,string> progress,int budget=1800)
        {
            token.ThrowIfCancellationRequested();
            progress?.Invoke(0,"Surveying farmland along county roads");
            var sites=new List<(RoadNetwork.Path road,RoadNetwork.Station entry,uint seed,float score)>();
            foreach(var road in map.Roads.Roads.Values)
            {
                token.ThrowIfCancellationRequested();
                if(!road.Road.generated||road.Structured||road.Road.curved||road.Length<215||
                    road.Road.type is not (RoadType.PavedCounty or RoadType.RuralGravel or RoadType.NarrowLane)||
                    !CanReachNetwork(road))continue;

                // Use a shared district preference and separate lot variation.
                // This makes clusters along good roads, with breaks between them.
                uint district=unchecked((uint)map.World.Recipe.seed^(uint)road.Road.id*2654435761u);
                float preference=40*FarmPlotGeometry.Roll(district)+(road.Profile.Gravel?14:0);
                int count=Math.Max(1,(int)Math.Round(road.Length/(660+420*FarmPlotGeometry.Roll(district+1))));
                for(int i=0;i<count;i++)
                {
                    uint seed=unchecked(district+((uint)i+1)*2246822519u);
                    float t=(i+.24f+.52f*FarmPlotGeometry.Roll(seed))/count;
                    var entry=road.At(106+(road.Length-212)*t);
                    if(!OpenFarmEntrance(road,entry))continue;
                    float soil=map.Fertility(entry.Point);
                    if(soil<18)continue;
                    float score=soil+preference+12*FarmPlotGeometry.Roll(seed+1)
                        -18*map.Woodland(entry.Point.X,entry.Point.Z);
                    sites.Add((road,entry,seed,score));
                }
            }
            sites.Sort((a,b)=>
            {
                int rank=b.score.CompareTo(a.score);
                if(rank!=0)return rank;
                int id=a.road.Road.id.CompareTo(b.road.Road.id);
                return id!=0?id:a.entry.Distance.CompareTo(b.entry.Distance);
            });

            // Give each district its best site before filling in its neighbors.
            // Bound the cost of initial generation only, never live growth.
            var districts=new HashSet<(int x,int z)>();
            var remaining=new List<int>();
            int placed=0;
            for(int i=0;i<sites.Count&&placed<budget;i++)
            {
                var p=sites[i].entry.Point;
                var district=((int)(p.X/32000),(int)(p.Z/32000));
                if(districts.Contains(district))remaining.Add(i);
                else if(Place(i))districts.Add(district);
            }
            for(int j=0;j<remaining.Count&&placed<budget;j++)Place(remaining[j]);
            progress?.Invoke(1,"Roadside farms established");

            bool Place(int index)
            {
                token.ThrowIfCancellationRequested();
                var site=sites[index];
                if(!OpenFarmEntrance(site.road,site.entry))return false;
                int side=FarmPlotGeometry.Roll(site.seed+2)<.5f?1:-1;
                if(map.Fertility(site.entry.Offset(-35*side))>map.Fertility(site.entry.Offset(35*side)))side=-side;
                if(!SeedFrontage(site.road,site.entry,side,site.seed)&&
                    !SeedFrontage(site.road,site.entry,-side,site.seed))return false;
                if((++placed&31)==0)progress?.Invoke((float)placed/Math.Min(budget,sites.Count),"Laying out roadside farms");
                return true;
            }
        }

        static double RegionalAcres(uint seed)
        {
            float size=FarmPlotGeometry.Roll(seed+3),t=FarmPlotGeometry.Roll(seed+4);
            return size switch
            {
                <.10f=>6+14*t,
                <.30f=>22+38*t,
                <.65f=>65+95*t,
                <.85f=>168+152*t,
                <.95f=>330+310*t,
                <.99f=>670+610*t,
                _=>1360+520*t
            };
        }

        bool SeedFrontage(RoadNetwork.Path road,RoadNetwork.Station entry,int side,uint seed)
        {
            bool Wet(MapPoint p)=>map.WaterKind(p.X,p.Z)!=0;
            var home=entry.Offset(side*35);
            if(!CanFoundAt(home,Wet)||!LandAccess.ClearDriveway(map,home,entry.Point,road.Profile.HalfWidth)||
                map.Suitability.AgricultureAt(home.X,home.Z)<35)return false;

            var facing=Direction(home,entry.Point);
            Vector2 along=entry.Direction;
            float angle=Mathf.Atan2(along.y,along.x);
            var clear=FarmPlotGeometry.Homestead(home,along,facing);
            var parcels=new List<FarmParcel>();
            var claimed=new Paths64();
            var land=new FarmPlotGeometry.WorkableGround(RegionalDry,
                p=>map.GroundGradient(p,TerrainMap.Spacing*2).sqrMagnitude<=.29f*.29f,RegionalClear);
            double acres=RegionalAcres(seed);
            double opposite=acres>=640||acres>=50&&FarmPlotGeometry.Roll(seed+5)<.32f
                ?.32+.18*FarmPlotGeometry.Roll(seed+6):0;
            double area=acres*4046.8564224;
            Plant(side,area*(1-opposite)+2900,seed+7);
            if(opposite>0)Plant(-side,area*opposite,seed+23);
            if(parcels.Count<2||FarmPlotGeometry.Acres(claimed)<5)return false;
            if(parcels.TrueForAll(p=>p.land==FarmLand.Woodland))parcels[0].land=FarmLand.Pasture;
            var record=new FarmRecord{id=nextId,accessRoad=road.Road.id,x=home.X,z=home.Z,
                heading=Mathf.Atan2(facing.x,facing.y)*Mathf.Rad2Deg,
                wait=GrowthInterval*FarmPlotGeometry.Roll(seed+8),parcels=parcels.ToArray()};
            if(!CanWork(record))return false;
            Receive(record);
            return true;

            void Plant(int bank,double target,uint key)
            {
                Vector2 away=new(-along.y*bank,along.x*bank);
                double frontage=road.Length-16d;
                double width=Math.Min(frontage,Math.Sqrt(target)*(.92+.44*FarmPlotGeometry.Roll(key)));
                double depth=Math.Min(Math.Min(1620,width*2.2),target/width);
                double start=8d+Math.Clamp(entry.Distance-8d-width*.5,0,frontage-width)-entry.Distance;
                int columns=Math.Clamp((int)Math.Ceiling(width/(360+160*FarmPlotGeometry.Roll(key+1))),
                    bank==side?2:1,6);
                int rows=Math.Clamp((int)Math.Ceiling(depth/640),1,3);
                double front=road.Profile.HalfWidth+(road.Profile.Ditches?2.5:1)+.08;
                MapPoint Point(double x,double y)=>FarmPlotGeometry.Move(
                    FarmPlotGeometry.Move(entry.Point,along,x),away,front+y);
                double left=start;
                for(int col=0;col<columns;col++)
                {
                    double split=col+1==columns?columns:col+.82+.36*FarmPlotGeometry.Roll(key+(uint)col+2);
                    double right=start+width*split/columns;
                    double rear=depth*(.94+.12*FarmPlotGeometry.Roll(key+(uint)col+9));
                    for(int row=0;row<rows;row++)
                    {
                        // Preserve a shared working edge without centimeter
                        // rounding making adjoining strips overlap.
                        double near=row*depth/rows+(row==0?0:.04),far=row+1==rows?rear:(row+1)*depth/rows;
                        var shape=new Paths64{FarmPlotGeometry.Path(new[]{
                            new FarmVertex(Point(left,near)),new FarmVertex(Point(right,near)),
                            new FarmVertex(Point(right,far)),new FarmVertex(Point(left,far))})};
                        shape=OutsideTowns(shape,bank==side?clear:null);
                        double minimum=Math.Max(1.8,(right-left)*(far-near)*.32/4046.8564224);
                        bool planted=false;
                        foreach(var piece in Available(shape,home,land,minimum,protectHomesteads:true))
                        {
                            if(!CanClaim(piece)||FarmPlotGeometry.Overlaps(claimed,piece))continue;
                            parcels.Add(NewParcel(nextId,parcels.Count+1,piece,angle));
                            claimed.AddRange(piece);
                            planted=true;
                            break;
                        }
                        if(!planted)break;
                    }
                    left=right+.04;
                }
            }
        }

        // Use exact city outlines, even for a parcel straddling a thin arm
        // of a boundary. Existing roads, plots and yards are clipped by Available.
        Paths64 OutsideTowns(Paths64 shape,Paths64 yard)
        {
            var bounds=FarmPlotGeometry.Bounds(shape);
            var excluded=yard==null?new Paths64():new Paths64(yard);
            foreach(var area in map.Jurisdictions.Areas)
            {
                if(!area.IsCity||bounds.Right<area.minX||bounds.Left>area.maxX||
                    bounds.Top<area.minZ||bounds.Bottom>area.maxZ)continue;
                var points=new List<FarmVertex>(area.Perimeter.Count);
                foreach(var point in area.Perimeter)points.Add(new FarmVertex(point));
                excluded.Add(FarmPlotGeometry.Path(points));
            }
            return excluded.Count==0?shape:Clipper.Difference(shape,excluded,FillRule.NonZero);
        }

        // Leave more than a sampling diagonal between the field and the
        // bank, including headwaters that fit between terrain samples.
        bool NearBank(MapPoint p)=>map.World?.Shores is { } shores&&
            shores.Signed(p.X,p.Z)*shores.CellSize>=-1.5*TerrainMap.Spacing;

        bool RegionalDry(MapPoint p)
        {
            if(!InMap(p.X,p.Z))return false;
            return !NearBank(p)&&map.GroundHeight(p)>1.8f&&(map.World.Shores!=null||map.WaterKind(p.X,p.Z)==0);
        }

        // Large open plains need no clipping. Use a conservative buffer wider
        // than a sample diagonal, then fall back to the normal terrain lattice
        // at shorelines, on slopes, near sea level or at the edge of the map.
        bool RegionalClear(FarmBounds bounds)
        {
            const double step=6*TerrainMap.Spacing;
            var world=map.World;
            if(world.Shores==null||!InMap(bounds.Left,bounds.Bottom)||!InMap(bounds.Right,bounds.Top))return false;
            int nx=Math.Max(1,(int)Math.Ceiling(bounds.Width/step));
            int nz=Math.Max(1,(int)Math.Ceiling(bounds.Height/step));
            double dx=bounds.Width/nx,dz=bounds.Height/nz;
            var previous=new float[nx+1];
            for(int j=0;j<=nz;j++)
            for(int i=0;i<=nx;i++)
            {
                double x=bounds.Left+i*dx,z=bounds.Bottom+j*dz;
                if(world.Shores.Signed(x,z)*world.CellSize>=-1.6*step)return false;
                float height=world.Height(x,z);
                if(height<9||i>0&&Math.Abs(previous[i-1]-height)>.16*dx||
                    j>0&&Math.Abs(previous[i]-height)>.16*dz)return false;
                previous[i]=height;
            }
            return true;
        }
    }
}
