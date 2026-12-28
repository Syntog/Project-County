using System;
using System.Collections.Generic;
using Clipper2Lib;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    const double OwnershipSpan=32000;

    string OwnershipReport(MapPoint p,double span)
    {
        string zoom=span>OwnershipSpan?"Zoom in for title colors | ":"";
        if(Session.WaterCover(p)||Map.GroundHeight(p)<=WaterFlow.SeaLevel)return zoom+"Water";
        if(Map.Roads.CoversPavement(p))return zoom+"Road right of way";
        if(Map.Farms.At(p) is {} farm)return zoom+$"Farm {farm.Id} | {farm.HoldingAcres:N1} ac | Operator {farm.OperatorId}";
        var box=new FarmBounds(p.X,p.Z,p.X,p.Z);
        foreach(var claim in Map.Towns.ClaimsIn(box))
        {
            if(!Land.Contains(claim.Shape,p))continue;
            var use=claim.Home.parcel?.template switch
            {
                "factory" or "factory_plaza" or "grocery" or "one_world_trade_center"=>"Business",
                "rural_home"=>"Rural home",
                _=>claim.Rural==null?"Residential":"Rural home"
            };
            return zoom+$"{use} title {DeedKey(claim):X8} | {Land.Acres(claim.Shape):N2} ac";
        }
        foreach(var h in Map.Towns.VisibleHoldings(box))
        {
            if(h.Released||!Land.Contains(h.Available,p))continue;
            string area=$"{Land.Acres(h.Available):N1} ac";
            if(!h.Claimed(Map.Towns.countyTurn))return zoom+$"Unclaimed land | {area} | Survey {h.Id:X8}";
            string joint=h.Joint>1?$" | {h.Joint} co-owners":"";
            return zoom+$"Owner {h.Holder:X8} | {h.Use} | {area} | Generation {h.Generation+1}{joint} | {h.Owner}";
        }
        foreach(var town in Map.Towns.Towns.Values)
            foreach(var d in town.Development.districts)
                if(d.Contains(p))return zoom+$"{town.Name} | Neighborhood {d.id} | Acquired for development";
        return zoom+"Reserved land";
    }

    static uint DeedKey(TownSimulation.Claim claim)=>Hash((int)Math.Round(claim.Home.x*100),(int)Math.Round(claim.Home.z*100));

    // Rasterize the same centimeter title rings that authorize sales. Work
    // scales with the visible land, without shipping every vertex to Unreal.
    // Later layers replace underlying claims at farmyards and developed lots.
    void OwnershipTile(Window view,int[] pixels,int side,double pitch,int[] samples,int grid)
    {
        var box=new FarmBounds(view.West,view.South,view.East,view.North);
        var cuts=new List<double>();
        foreach(var town in Map.Towns.Towns.Values)
            foreach(var d in town.Development.districts)
                if(d.Bounds.Overlaps(box))Draw(d.Shape,d.Bounds,Hash(town.Id,d.id));
        foreach(var h in Map.Towns.VisibleHoldings(box))
            if(!h.Released&&h.Available.Count>0)Draw(h.Available,h.Box,Hash(h.Holder,7),h.Claimed(Map.Towns.countyTurn));
        foreach(var plot in Map.Farms.PlotsIn(view.West,view.South,view.East,view.North))
            Draw(plot.Paths,plot.Bounds,Hash(plot.Owner.Id,113));
        foreach(var farm in Map.Farms.AnnexationYards(box))
        {
            var yard=Land.Yard(farm.Home);
            Draw(yard,Land.Bounds(yard),Hash(farm.Id,113));
        }
        foreach(var claim in Map.Towns.ClaimsIn(box))Draw(claim.Shape,claim.Bounds,DeedKey(claim));

        void Draw(Paths64 rings,FarmBounds bounds,uint owner,bool claimed=true)
        {
            int first=Math.Max(0,(int)Math.Ceiling((bounds.Bottom-view.South)/pitch));
            int last=Math.Min(side-1,(int)Math.Floor((bounds.Top-view.South)/pitch));
            int color=claimed?Blend((int)(owner&0xffffff),0xfff3d8,.23):0x9ba19f;
            int value=((claimed?164:54)<<24)|color;
            for(int j=first;j<=last;j++)
            {
                cuts.Clear();
                double z=(view.South+j*pitch)*Land.Units;
                foreach(var ring in rings)
                {
                    var a=ring[^1];
                    foreach(var b in ring)
                    {
                        if((a.Y>z)!=(b.Y>z))
                        {
                            double x=a.X+(b.X-a.X)*(z-a.Y)/(b.Y-a.Y);
                            cuts.Add((x/Land.Units-view.West)/pitch);
                        }
                        a=b;
                    }
                }
                if(cuts.Count<2)continue;
                if(cuts.Count>2||cuts[0]>cuts[1])cuts.Sort();
                int row=samples[j]*grid;
                for(int k=1;k<cuts.Count;k+=2)
                {
                    int left=Math.Max(0,(int)Math.Ceiling(cuts[k-1]));
                    int right=Math.Min(side,(int)Math.Ceiling(cuts[k]));
                    for(int i=left;i<right;i++)
                    {
                        int at=row+samples[i];
                        if(water[at]<=heights[at])pixels[j*side+i]=value;
                    }
                }
            }
        }
    }
}
