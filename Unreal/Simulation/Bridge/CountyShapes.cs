using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation;
public sealed partial class CountyController
{
    // A changed boundary replaces the ring array. Let the cache follow its lifetime.
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<object,List<Shape>> yards=new();

    void Buildings(List<Shape> shapes,Window view,bool showLots)
    {
        foreach(var work in Map.Towns.Workplaces)
        {
            if(!view.Contains(work.site.Point,50))continue;
            var home=work.site;
            var (name,color,h)=work.kind switch
            {
                IndustryKind.OneWorldTradeCenter=>("tower",0x82adc5,541.3),
                IndustryKind.Factory=>("factory",0xb57552,10.5),
                IndustryKind.Plaza=>("plaza",0x8d897d,12),
                _=>("grocery",0xd2b58a,6.8)
            };
            bool tower=work.kind==IndustryKind.OneWorldTradeCenter;
            Add(home,name,tower?60.96:home.parcel.buildingWidth,tower?60.96:home.parcel.buildingDepth,h,color);
        }
        foreach(var town in Map.Towns.Towns.Values)
            foreach(var home in town.Homes)Residence(home);
        foreach(var plot in Map.Towns.RuralProperties)
        {
            foreach(var home in plot.homes)Residence(home);
            if(plot.lanes==null)continue;
            foreach(var lane in plot.lanes)
            for(int i=1;i<lane.points.Length;i++)
            {
                var a=lane.points[i-1].Point;
                var b=lane.points[i].Point;
                if(!view.Crosses(a,b))continue;
                shapes.Add(new Shape{type="road",x=a.X,y=a.Z,z=Map.Height(a),x2=b.X,y2=b.Z,z2=Map.Height(b),
                    width=lane.width,depth=4,color=0xa5987d});
            }
        }
        foreach(var farm in Map.Farms.Farms.Values)
        {
            if(!view.Contains(farm.Home,20))continue;
            shapes.Add(new Shape{type="farm",x=farm.Home.X,y=farm.Home.Z,z=Map.Height(farm.Home),width=24,
                depth=18,height=9,yaw=-farm.Heading,color=0xa04a38});
        }

        void Residence(TownHome h)
        {
            if(!view.Contains(h.Point,25))return;
            double width=h.parcel?.buildingWidth??10;
            double depth=h.parcel?.buildingDepth??13;
            int floors=h.parcel?.stories??(h.type switch{HousingType.Skyscraper=>16,HousingType.Apartment=>4,_=>1});
            int color=(Hash((int)h.x,(int)h.z)%5) switch
            {
                0=>0xc98e64,1=>0xd2b990,2=>0x92aeb2,3=>0xb3b198,_=>0xe6d8b9
            };
            Add(h,floors<=2?"house":"building",width,depth,Math.Max(3,floors*2.85),color);
        }
        void Add(TownHome h,string type,double width,double depth,double height,int color)
        {
            if(showLots&&h.parcel?.boundary is {Length:>0}&&shapes.Count<65000)
            {
                if(!yards.TryGetValue(h.parcel.boundary,out var triangles))
                {
                    triangles=new();
                    int ground=type is "house" or "building"
                        ?Blend(0x62844d,0xabb55a,(Hash((int)h.x,(int)h.z)%17)/16.0):0x938e79;
                    DrawLand(FarmPlotGeometry.Paths(h.parcel.boundary),ground,triangles,"yard");
                    yards.Add(h.parcel.boundary,triangles);
                }
                shapes.AddRange(triangles);
            }
            shapes.Add(new Shape{type=type,x=h.x,y=h.z,z=Map.Height(h.Point),width=width,
                depth=depth,height=height,yaw=-h.heading,color=color});
        }
    }

    void Roads(List<Shape> shapes,Window view,double span)
    {
        // Keep curves and both banks of engineered spans. At county scale consecutive
        // stations closer than a fraction of a pixel can share a single segment.
        const double u=TerrainMap.Spacing;
        foreach(var path in Map.Roads.Roads.Values)
        {
            var b=path.Area;
            if(b.MaxX*u<view.West||b.MaxZ*u<view.South||b.MinX*u>view.East||b.MinZ*u>view.North)continue;
            int id=(int)path.Road.type;
            var a=path.Stations[0];
            for(int i=1;i<path.Stations.Length;i++)
            {
                var end=path.Stations[i];
                if(i<path.Stations.Length-1&&end.Distance-a.Distance<span/1100&&path.OnSpan(a.Distance)==path.OnSpan(end.Distance))continue;
                if(view.Crosses(a.Point,end.Point))
                {
                    string type=path.OnSpan((a.Distance+end.Distance)*.5f)
                        ?path.Road.structure==RoadStructure.Bridge?"bridge":"tunnel":"road";
                    shapes.Add(new Shape{type=type,x=a.Point.X,y=a.Point.Z,z=a.Height,
                        x2=end.Point.X,y2=end.Point.Z,z2=end.Height,width=path.Profile.HalfWidth*2,
                        depth=id,color=path.Profile.Gravel?0xb3a185:0x505357});
                }
                a=end;
            }
        }
    }

    void Farmland(List<Shape> shapes,Window view,double span)
    {
        if(span>45000||Map.Farms.Farms.Count==0)return;
        foreach(var plot in Map.Farms.PlotsIn(view.West,view.South,view.East,view.North))
        {
            int color=plot.Record.land switch
            {
                FarmLand.Woodland=>0x527246,FarmLand.Orchard=>0x748a3e,FarmLand.Pasture=>0x9baf68,
                FarmLand.Verge=>0x9c9b60,_=>0xc7a852
            };
            DrawLand(plot.Paths,color,shapes);
        }
    }

    static readonly MapPoint MarketCenter=new(TerrainMap.ShoreX(TerrainMap.Extent*.5)+21500,TerrainMap.Extent*.5+8000);
    // The starter settlement sits on a graded pad. Give that patch a planted edge instead of
    // treating its original earthworks as ongoing player excavation. The two anchor parcels
    // identify the base scene even after a save is renamed or replicated to a LAN guest.
    bool MarketGroves(MapPoint p,float height,out float density)
    {
        density=0;
        var sites=Map.Towns.Workplaces;
        double x=p.X-MarketCenter.X,y=p.Z-MarketCenter.Z;
        if(Map.IsProcedural||x*x+y*y>775*775||Math.Abs(height-100)>1.3||sites.Count<2||
            sites[0].kind!=IndustryKind.Grocery||sites[1].kind!=IndustryKind.Factory||
            Math.Abs(sites[0].site.x-MarketCenter.X+100)>5||Math.Abs(sites[1].site.x-MarketCenter.X-100)>5)
            return false;
        double canopy=Math.Sin(x/65+Math.Cos(y/41))*Math.Cos(y/74)+.5*Math.Cos((x+y)/81)+.42*Math.Sin((2*x-y)/40);
        density=(float)Math.Clamp(.37+.50*canopy,.055,.98);
        return true;
    }

    void Forest(List<Shape> shapes,Window view,double span)
    {
        // Tree identity depends on the world grid, not frame count or the camera position.
        double pitch=14;
        while(span/pitch>115)pitch*=2;
        int endX=(int)(view.East/pitch),endY=(int)(view.North/pitch);
        for(int j=(int)(view.South/pitch);j<=endY;j++)
        for(int i=(int)(view.West/pitch);i<=endX;i++)
        {
            uint hash=Hash(i,j);
            var p=new MapPoint((i+((hash>>8)&255)/256d)*pitch,(j+((hash>>16)&255)/256d)*pitch);
            if(!view.Contains(p))continue;
            float density;
            if(Map.IsProcedural||!MarketGroves(p,Map.Height(p),out density))
            {
                if(Map.ForestCleared(p))continue;
                density=Map.Woodland(p.X,p.Z);
            }
            if(density*155<=(hash&255)||Map.Roads.ClearsTrees(p)||Map.Towns.ClearsTrees(p)||Session.WaterCover(p))continue;
            var farm=Map.Farms.At(p);
            if(farm!=null&&Map.Farms.PlotAt(p)?.Wooded!=true)continue;
            double height=7+(hash>>24)/24d;
            shapes.Add(new Shape{type="tree",x=p.X,y=p.Z,z=Map.Height(p),height=height,width=height*.43,
                depth=height*.43,yaw=hash%360,color=Blend(0x264e38,0x638444,(hash>>24)/255d)});
        }
    }
}
