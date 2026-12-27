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
                    width=lane.width,depth=4,yaw=64,color=0xa5987d});
            }
        }
        foreach(var farm in Map.Farms.Farms.Values)
        {
            if(!view.Contains(farm.Home,20))continue;
            shapes.Add(new Shape{type="farm",x=farm.Home.X,y=farm.Home.Z,z=Map.Height(farm.Home),width=24,
                depth=18,height=9,yaw=-farm.Heading,z2=farm.Acres,color=0xa04a38});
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
                        ?Blend(0x62844d,0xabb55a,(Hash((int)h.x,(int)h.z)%17)/16.0):type=="tower"?0x938e79:0x758447;
                    DrawLand(FarmPlotGeometry.Paths(h.parcel.boundary),ground,triangles,"yard");
                    yards.Add(h.parcel.boundary,triangles);
                }
                shapes.AddRange(triangles);
            }
            shapes.Add(new Shape{type=type,x=h.x,y=h.z,z=Map.Height(h.Point),width=width,
                depth=depth,height=height,yaw=-h.heading,color=color,
                x2=h.parcel?.accessX??0,y2=h.parcel?.accessZ??0,z2=(int)h.type|((h.parcel?.ranchId??0)<<2)});
        }
    }

    void Roads(List<Shape> shapes,Window view,double span)
    {
        // Keep curves and both banks of engineered spans. At county scale consecutive
        // stations closer than a fraction of a pixel can share a single segment.
        const double u=TerrainMap.Spacing;
        // Road shapes use height for metres along the alignment and yaw for the
        // piece flags in CountyRoads.inl. Keep curb and paint out of real junctions.
        const int junction=1,entry=2,exit=4,bulb=8,spanIn=16,spanOut=32,approach=128;
        bool detail=span<5200;
        var cuts=new List<(float from,float to,bool crossing)>();
        var piers=new List<Shape>();
        foreach(var path in Map.Roads.Roads.Values)
        {
            var b=path.Area;
            if(b.MaxX*u<view.West||b.MaxZ*u<view.South||b.MinX*u>view.East||b.MinZ*u>view.North)continue;
            int id=(int)path.Road.type;
            if(detail&&path.Road.structure==RoadStructure.Bridge)BridgePiers(path,view,piers);
            cuts.Clear();
            if(detail)
            {
                foreach(var node in path.Junctions)
                {
                    if(!node.Paved)continue;
                    var (from,to)=node.Cut(path);
                    cuts.Add((from,to,node.Arms.Length>2));
                }
                if(path.Road.turnaround)
                    cuts.Add((path.Length-RoadNetwork.TurnaroundRadius,path.Length,false));
                cuts.Sort(static (x,y)=>x.from.CompareTo(y.from));
            }
            int cut=0;
            var a=path.Stations[0];
            for(int i=1;i<path.Stations.Length;i++)
            {
                var end=path.Stations[i];
                // Station thinning must not erase a short span during a regional zoom.
                bool CrossesLimit(float travel)=>a.Distance<travel-.001f&&end.Distance>=travel-.001f;
                if(i<path.Stations.Length-1&&end.Distance-a.Distance<span/1100&&
                   !(path.Structured&&(CrossesLimit(path.SpanStart)||CrossesLimit(path.SpanEnd))))continue;
                var margin=path.Structured?path.Profile.HalfWidth+26:path.Profile.HalfWidth;
                if(view.Crosses(a.Point,end.Point,margin))
                {
                    var left=a;
                    while(left.Distance<end.Distance)
                    {
                        // A generated station can be 96 metres long. Trim the
                        // markings at the exact portal, even within a station.
                        while(cut<cuts.Count&&cuts[cut].to<=left.Distance)cut++;
                        int flags=0;
                        var right=end;
                        if(cut<cuts.Count)
                        {
                            var (from,to,crossing)=cuts[cut];
                            if(left.Distance<from)
                            {
                                if(from<end.Distance)right=path.At(from);
                            }
                            else
                            {
                                flags=junction;
                                if(to<end.Distance)right=path.At(to);
                                if(crossing&&left.Distance==from&&from>3)flags|=entry;
                                if(crossing&&right.Distance==to&&to<path.Length-3)flags|=exit;
                                if(path.Road.turnaround&&right.Distance==path.Length)flags|=bulb;
                            }
                        }
                        string type="road";
                        if(path.Structured)
                        {
                            // Generated spans are fractions of the path length. Either
                            // boundary can fall between two sampled stations. Keep
                            // flags on the structure, never on a clipped viewport edge.
                            // Recover exact stations after the normalized fraction
                            // was serialized as a float. Sub-millimetre fragments
                            // would otherwise absorb the only portal flag.
                            float Snap(float value)=>Math.Abs(value-left.Distance)<.001f?left.Distance:
                                Math.Abs(value-right.Distance)<.001f?right.Distance:value;
                            float start=Snap(path.SpanStart),finish=Snap(path.SpanEnd);
                            if(left.Distance<start&&right.Distance>start)right=path.At(start);
                            else if(left.Distance<finish&&right.Distance>finish)right=path.At(finish);
                            if(left.Distance>=start&&right.Distance<=finish)
                            {
                                type=path.Road.structure==RoadStructure.Bridge?"bridge":"tunnel";
                                if(left.Distance==start)flags|=spanIn;
                                if(right.Distance==finish)flags|=spanOut;
                            }
                            else flags|=approach;
                        }
                        shapes.Add(new Shape{type=type,x=left.Point.X,y=left.Point.Z,z=left.Height,
                            x2=right.Point.X,y2=right.Point.Z,z2=right.Height,width=path.Profile.HalfWidth*2,
                            // Structured road paint comes from the class in depth.
                            // Carry the owning ID to follow a span through streaming.
                            height=left.Distance,yaw=flags,depth=id,
                            color=path.Structured?path.Road.id:path.Profile.Gravel?0xb3a185:0x505357});
                        left=right;
                    }
                }
                a=end;
            }
        }
        // Keep neighboring deck shapes contiguous for shared edge tangents.
        shapes.AddRange(piers);
    }

    void BridgePiers(RoadNetwork.Path path,Window view,List<Shape> piers)
    {
        double length=path.SpanEnd-path.SpanStart;
        int count=Math.Max(1,(int)Math.Ceiling(length/42));
        float w=path.Profile.HalfWidth;
        for(int i=1;i<count;i++)
        {
            var station=path.At((float)(path.SpanStart+length*i/count));
            if(!view.Contains(station.Point,w+4))continue;
            if(w>8){Support(-.53f*w);Support(.53f*w);}
            else Support(0);

            void Support(float offset)
            {
                var site=station.Offset(offset);
                if(!Map.Roads.PierClear(site,path,3))return;
                float floor=Map.Height(site);
                if(station.Height-floor<2) return;
                piers.Add(new Shape{type="pier",x=station.Point.X,y=station.Point.Z,z=station.Height,
                    x2=station.Direction.x,y2=station.Direction.y,width=w*2,depth=floor,height=offset,yaw=w>8?1:0});
            }
        }
    }

    void Farmland(List<Shape> shapes,Window view,double span)
    {
        Agriculture(shapes,view,span);
    }

    static readonly MapPoint MarketCenter=new(TerrainMap.ShoreX(TerrainMap.Extent*.5)+21500,TerrainMap.Extent*.5+8000);
    bool HasMarketAnchors()
    {
        var sites=Map.Towns.Workplaces;
        return sites.Count>=2&&sites[0].kind==IndustryKind.Grocery&&sites[1].kind==IndustryKind.Factory&&
            Math.Abs(sites[0].site.x-MarketCenter.X+100)<=5&&Math.Abs(sites[1].site.x-MarketCenter.X-100)<=5;
    }

    // The starter settlement sits on a graded pad. Give that patch a planted edge instead of
    // treating its original earthworks as ongoing player excavation. The two anchor parcels
    // identify the base scene even after a save is renamed or replicated to a LAN guest.
    bool MarketGroves(MapPoint p,float height,out float density)
    {
        density=0;
        if(IsCrossing())return NarrowsGroves(p,height,out density);
        double x=p.X-MarketCenter.X,y=p.Z-MarketCenter.Z;
        if(Map.IsProcedural||x*x+y*y>950*950||Math.Abs(height-100)>1.3||!HasMarketAnchors())
            return false;
        // Break up the graded clearing with fingers of woodland and a lighter
        // verge alongside the main street. The original terrain stays editable.
        double edge=Math.Clamp((Math.Abs(y)-34)/116,0,1);
        double canopy=Math.Sin(x/82+Math.Cos(y/67))*Math.Cos(y/106)+
            .54*Math.Cos((x+y)/69)+.27*Math.Sin((2*x-y)/37)+.19*Math.Sin((x+3*y)/45);
        density=(float)Math.Clamp(.28+edge*.21+(.34+.21*edge)*canopy,.045,.98);
        return true;
    }

    void Forest(List<Shape> shapes,Window view,double span)
    {
        // Reuse the deterministic planting lattice, without freezing live
        // parcels. A new house, cleared plot or flood can still remove a tree.
        treeSites??=PlantingSites(view,span);
        if(dryTrees==null)
        {
            var visible=new List<Shape>(treeSites.Count);
            foreach(var tree in treeSites)
            {
                var p=new MapPoint(tree.x,tree.y);
                // TL8 planting already excludes the natural water footprint.
                if(tileLab==null||HasWaterPage(p))
                {
                    if(Session.WaterCover(p))continue;
                }
                else if(InRenderedChannel(p))continue;
                visible.Add(tree);
            }
            dryTrees=visible;
        }
        foreach(var tree in dryTrees)
        {
            var p=new MapPoint(tree.x,tree.y);
            if(Map.Towns.ClearsTrees(p))continue;
            if(Map.Farms.At(p)!=null && Map.Farms.PlotAt(p)?.Wooded!=true)continue;
            shapes.Add(tree);
        }
    }

    // A coarse display can widen a channel across dry planting sites.
    // Use the rendered terrain diagonal and dry bank extension to avoid
    // growing trees in the displayed river. No planting data is changed.
    bool InRenderedChannel(MapPoint p)
    {
        int n=tile.n;
        double step=tile.size/(n-1);
        if(step<=18)return false;
        double x=Math.Clamp((p.X-tile.x+tile.size*.5)/step,0,n-1);
        double z=Math.Clamp((p.Z-tile.z+tile.size*.5)/step,0,n-1);
        int i=Math.Min((int)x,n-2),j=Math.Min((int)z,n-2),k=j*n+i;
        double u=x-i,v=z-j;
        int a=u+v<=1?k:k+1+n,b=k+1,c=k+n;
        if(water[a]<=DryHorizon && water[b]<=DryHorizon && water[c]<=DryHorizon)return false;
        float Depth(int at)
        {
            if(water[at]>DryHorizon)return water[at]-heights[at];
            int row=at/n,col=at%n;
            float stage=DryHorizon;
            for(int r=Math.Max(0,row-1);r<=Math.Min(n-1,row+1);r++)
            for(int kx=Math.Max(0,col-1);kx<=Math.Min(n-1,col+1);kx++)
                stage=Math.Max(stage,water[r*n+kx]);
            return Math.Min(-.09f,stage-heights[at]);
        }
        return u+v<=1 ? (1-u-v)*Depth(a)+u*Depth(b)+v*Depth(c)>0 :
            (u+v-1)*Depth(a)+(1-v)*Depth(b)+(1-u)*Depth(c)>0;
    }

    List<Shape> PlantingSites(Window view,double span)
    {
        var shapes=new List<Shape>();
        // Use the same tree from each group of four when zooming out. Thin
        // the other three gradually instead of reseeding an entire forest.
        const double spacing=8.5;
        int stride=1;
        while(span/(spacing*stride)>204)stride*=2;
        int Parent(int x,int y,int scale)=>(int)(Hash(x/scale,y/scale)&3);
        double keep=Math.Clamp((204-span/(spacing*stride))/57,0,1);
        double spread=Math.Clamp(Math.Pow(span/1480,.66),1,2.35);
        var lab=Map.Atlas?.Lab;
        int endX=(int)(view.East/(spacing*stride)),endY=(int)(view.North/(spacing*stride));
        for(int row=(int)(view.South/(spacing*stride));row<=endY;row++)
        for(int col=(int)(view.West/(spacing*stride));col<=endX;col++)
        {
            if(keep<1&&Parent(col,row,2)!=((col&1)|((row&1)<<1))&&(Hash(col+803,row-391)&65535)>=keep*65536)continue;
            int i=col*stride,j=row*stride;
            for(int size=stride;size>1;size/=2)
            {
                int choice=Parent(i,j,size);
                i+=(choice&1)*(size/2);
                j+=(choice>>1)*(size/2);
            }
            uint hash=Hash(i+397,j-587);
            var p=new MapPoint((i+.09+((hash>>8)&255)*(.82/256))*spacing,
                (j+.09+((hash>>16)&255)*(.82/256))*spacing);
            if(!view.Contains(p))continue;
            float density;
            float ground=Map.IsProcedural?0:Map.Height(p);
            LabTerrainPoint sample=default;
            if(lab!=null)
            {
                if(Map.ForestCleared(p))continue;
                sample=lab.Sample(p.X,p.Z);
                if(sample.Water!=0)continue;
                density=sample.Cover;
            }
            else if(Map.IsProcedural||!MarketGroves(p,ground,out density))
            {
                if(Map.ForestCleared(p))continue;
                density=Map.World?.ForestCover(p.X,p.Z)??Map.Woodland(p.X,p.Z);
            }
            if(density<=0)continue;
            // TL8 already includes glades, species and stand density.
            double stand=lab!=null ? .6*sample.Moisture+.4*sample.Fertility :
                .50+.26*Math.Sin(p.X/38+Math.Sin(p.Z/53))+.24*Math.Cos((p.Z-p.X)/29);
            double cover=lab!=null?density:Math.Clamp(density*(.56+.77*stand)-.045,0,.95);
            if(cover*256<=(hash&255)||Map.Roads.ClearsTrees(p))continue;
            uint traits=Hash(i-233,j+71);
            double height=7+(hash>>24)/22d+stand*4;
            double width=height*(.51+.26*(traits&255)/255)*spread;
            double tint=.63*((traits>>8)&255)/255+.37*stand;
            if(Map.IsProcedural)ground=lab!=null?Map.LabHeight(p,sample.Ground):Map.Height(p);
            int color=lab!=null&&sample.Biome==2?Blend(0x1f483e,0x537c56,tint):Blend(0x30583b,0x849845,tint);
            // Trees are single points. Their unused second endpoint carries
            // the native biome for the renderer without a wire format change.
            shapes.Add(new Shape{type="tree",x=p.X,y=p.Z,z=ground,x2=sample.Biome,
                height=height,width=width,depth=width,yaw=(traits>>16)%360,color=color});
        }
        return shapes;
    }
}
