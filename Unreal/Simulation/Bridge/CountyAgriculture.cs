using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Clipper2Lib;

namespace ProjectCounty.Foundation;
public sealed partial class CountyController
{
    string InspectAgriculture(FarmSimulation.Farm farm,MapPoint p)
    {
        var plot=Map.Farms.PlotAt(p);
        var access=Map.Farms.AccessFor(farm);
        string road=access.YardConnected?$"Access road {access.RoadId}":"No road access";
        string selected=$"Farmyard {farm.YardAcres:N2} ac";
        if(plot!=null && plot.Owner==farm)
        {
            selected=$"Field {plot.Record.id} · {plot.Record.land} · {plot.Acres:N1} ac";
            if(plot.Record.land!=FarmLand.Verge)
                selected+=access.CanReach(plot.Record.id)?" · Reachable":" · Cut off";
        }
        return $"Farm {farm.Id} | Operator {farm.OperatorId} | {selected} | {road} | "+
            $"{access.Reachable}/{access.Working} fields accessible | {farm.HoldingAcres:N1} ac total";
    }

    // Plots are replaced on division, growth and road cuts. Cache only immutable
    // plan geometry. The renderer samples the live landscape after each edit.
    readonly ConditionalWeakTable<FarmSimulation.Plot,Cultivation> crops=new();

    // Field triangles get their elevations from the current terrain in Unreal.
    // Reserve an impossible elevation in the unused second height for corner
    // sharing. Yaw remains available for the stacked survey's layer offsets.
    const double CropSurface=-1_000_000;

    void HoldingOutline(List<Shape> shapes,Window view,double span,FarmSimulation.Farm farm,MapPoint pin)
    {
        if(span>6500 || farm==null)return;
        var selected=Map.Farms.PlotAt(pin);
        double width=Math.Clamp(span*.0024,.28,5);
        foreach(var plot in farm.Fields)
        foreach(var ring in plot.Rings)
            Outline(ring.points,plot==selected);
        const double half=FarmSimulation.YardHalf;
        double x=farm.Home.X,y=farm.Home.Z;
        Outline([new(x-half,y-half),new(x+half,y-half),new(x+half,y+half),new(x-half,y+half)],selected==null);

        void Outline(FarmVertex[] ring,bool active)
        {
            var a=ring[^1];
            foreach(var b in ring)
            {
                if(view.Crosses(a.Point,b.Point,width))
                    shapes.Add(new Shape{type="ag-holding",x=a.x,y=a.z,x2=b.x,y2=b.z,
                        width=active?width*1.45:width,height=active?.31:.21,color=active?0xffb531:0xffeea9});
                a=b;
            }
        }
    }

    void AgricultureParcels(Snapshot s,Window view,MapPoint point)
    {
        if(s.span>45000 || s.farms==0)return;
        var farm=Map.Farms.At(point);
        HoldingOutline(s.shapes,view,s.span,farm,point);
        foreach(var plot in Map.Farms.PlotsIn(view.West,view.South,view.East,view.North))
            Fill(plot.Paths,plot.Owner);
        if(s.span<=6500)
            foreach(var owner in Map.Farms.Farms.Values)
                if(view.Contains(owner.Home,FarmSimulation.YardHalf))Fill(FarmPlotGeometry.Yard(owner.Home),owner);

        void Fill(Paths64 paths,FarmSimulation.Farm owner)
        {
            // Operators change without changing crop geometry, so overlay
            // colours are derived at survey time and never cached in a plot.
            int color=Blend((int)(Hash(owner.OperatorId,113)&0xffffff),0xd3d78c,.36);
            int first=s.shapes.Count;
            DrawLand(paths,color,s.shapes);
            for(int i=first;i<s.shapes.Count;i++)s.shapes[i].z2=CropSurface;
        }
    }

    void Agriculture(List<Shape> shapes,Window view,double span)
    {
        if(span>45000||Map.Farms.Farms.Count==0)return;
        if(inspection is MapPoint pin)HoldingOutline(shapes,view,span,Map.Farms.At(pin),pin);
        if(span<=5300)
        {
            foreach(var farm in Map.Farms.Farms.Values)
            {
                if(!view.Contains(farm.Home,45))continue;
                // A replacement driveway may use a different road from the one
                // recorded at founding. Use the same live route as the inspector.
                int road=Map.Farms.AccessFor(farm).RoadId;
                if(road==0||!Map.Roads.Roads.TryGetValue(road,out var path))continue;
                var entry=path.Nearest(farm.Home);
                double dx=entry.Point.X-farm.Home.X,dz=entry.Point.Z-farm.Home.Z;
                double length=Math.Sqrt(dx*dx+dz*dz);
                if(length<1)continue;
                double crossing=Math.Abs(entry.Direction.x*dz-entry.Direction.y*dx)/length;
                // A lane ending head-on at the yard has no lateral shoulder.
                double reach=crossing>.75?Math.Max(0,1-(path.Profile.HalfWidth-.25)/(length*crossing)):1;
                shapes.Add(new Shape{type="ag-drive",x=farm.Home.X,y=farm.Home.Z,x2=farm.Home.X+dx*reach,
                    y2=farm.Home.Z+dz*reach,width=3.3,color=0xaa9779});
            }
        }
        int remaining=3600;
        foreach(var plot in Map.Farms.PlotsIn(view.West,view.South,view.East,view.North))
        {
            if(!crops.TryGetValue(plot,out var field))
            {
                field=new Cultivation();
                var tint=plot.Record.land switch
                {
                    FarmLand.Woodland=>0x4c683c,FarmLand.Orchard=>0x81934c,FarmLand.Pasture=>0x93a658,
                    FarmLand.Verge=>0x999957,_=>0xb29448
                };
                DrawLand(plot.Paths,Blend(tint,0xe8be71,(Hash(plot.Owner.Id,plot.Record.id)%17)*.007),field.Ground);
                foreach(var triangle in field.Ground)triangle.z2=CropSurface;
                crops.Add(plot,field);
            }
            shapes.AddRange(field.Ground);
            if(span>3600 || remaining<=0 || plot.Record.land is FarmLand.Woodland or FarmLand.Verge)continue;
            field.Rows??=PlantRows(plot);
            int stride=span<=630?1:span<=1300?2:span<=2300?4:8;
            bool orchard=plot.Record.land==FarmLand.Orchard;
            foreach(var (row,line) in field.Rows)
            {
                if((row%(orchard?Math.Max(1,stride/2):stride))!=0)continue;
                if(!view.Crosses(new(line.x,line.y),new(line.x2,line.y2),5))continue;
                shapes.Add(line);
                if(--remaining<=0)break;
            }
            if(span>2000)continue;
            foreach(var ring in plot.Rings)
            {
                var previous=ring.points[^1];
                foreach(var next in ring.points)
                {
                    if(remaining<=0)break;
                    if(view.Crosses(previous.Point,next.Point,1))
                    {
                        bool pasture=plot.Record.land==FarmLand.Pasture;
                        shapes.Add(new Shape{type=pasture?"ag-fence":"ag-edge",x=previous.x,y=previous.z,
                            x2=next.x,y2=next.z,width=.65,color=pasture?0x785838:0x95814e});
                        remaining--;
                    }
                    previous=next;
                }
            }
        }
    }

    sealed class Cultivation
    {
        public readonly List<Shape> Ground=new();
        public List<(int row,Shape line)> Rows;
    }

    // Intersect a fixed lattice in the surveyed row direction with an inset
    // parcel. Sorted odd/even crossings leave holes, lanes and inner yards open.
    // Half-open edges count a shared polygon vertex only once.
    static List<(int,Shape)> PlantRows(FarmSimulation.Plot plot)
    {
        var (kind,spacing,width,tint)=plot.Record.land switch
        {
            FarmLand.Orchard=>("ag-orchard",8.0,4.4,0x597635),
            FarmLand.Pasture=>("ag-swath",7.0,3.4,0xa6b965),
            _=>("ag-wheat",2.2,1.85,0xdab451)
        };
        var rows=new List<(int,Shape)>();
        const double units=FarmPlotGeometry.Units;
        var interior=Clipper.InflatePaths(plot.Paths,-(.52*width+.5)*units,JoinType.Square,EndType.Polygon);
        if(interior.Count==0)return rows;
        var (s,c)=Math.SinCos(plot.Record.rowAngle);
        // Each edge contributes only to the scanlines it actually crosses.
        var crossings=new SortedDictionary<int,List<double>>();
        foreach(var ring in interior)
        {
            var prior=ring[^1];
            double u=(prior.X*c+prior.Y*s)/units,v=(prior.Y*c-prior.X*s)/units;
            foreach(var next in ring)
            {
                double x=(next.X*c+next.Y*s)/units,y=(next.Y*c-next.X*s)/units;
                int first=(int)Math.Ceiling(Math.Min(v,y)/spacing);
                int limit=(int)Math.Ceiling(Math.Max(v,y)/spacing);
                for(int k=first;k<limit;k++)
                {
                    if(!crossings.TryGetValue(k,out var cuts))crossings.Add(k,cuts=new());
                    cuts.Add(u+(x-u)*(k*spacing-v)/(y-v));
                }
                u=x;v=y;
            }
        }
        foreach(var (k,cuts) in crossings)
        {
            cuts.Sort();
            double v=k*spacing;
            int color=Blend(tint,0xf3d785,(Hash(k,plot.Record.id)%21)*.008);
            for(int i=1;i<cuts.Count;i+=2)
            {
                double a=cuts[i-1],b=cuts[i];
                if(b-a<2)continue;
                rows.Add((k,new Shape{type=kind,x=c*a-s*v,y=s*a+c*v,x2=c*b-s*v,y2=s*b+c*v,
                    width=width,color=color}));
            }
        }
        return rows;
    }
}
