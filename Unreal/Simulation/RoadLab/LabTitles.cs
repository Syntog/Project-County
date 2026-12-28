using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    internal int LabAdjustedTitles {get;private set;}

    // Rounding a new corner on a sloping common fence to centimeters can
    // leave a sliver that passes one clipping order but fails the other.
    // Check neighboring titles in sale order while both are still proposals.
    // Never change an occupied parcel or relax the live sale validation.
    IEnumerable<byte> CheckTitleEdges(BlockLayout layout,Func<MapPoint,bool> wet)
    {
        for(int i=1;i<layout.Lots.Count;i++)
        {
            if(i%8==0)yield return 0;
            var nearby=new Paths64();
            var original=layout.Shapes[i];
            bool overlap=false;
            for(int j=0;j<i;j++)
            {
                if(!layout.Boxes[i].Overlaps(layout.Boxes[j]))continue;
                var other=layout.Shapes[j];
                nearby.AddRange(other);
                overlap|=Intersects(original,other)||Intersects(other,original);
            }
            if(nearby.Count==0||!overlap&&!Intersects(original,nearby))continue;
            // Use the parcel fitter's two-centimeter tolerance. Approve a
            // correction only if it preserves a single site, the whole pad,
            // its driveway and at least 99.5 percent of the surveyed area.
            var clear=Clipper.InflatePaths(Clipper.Union(nearby,FillRule.NonZero),2,JoinType.Miter,EndType.Polygon);
            var (site,home)=layout.Lots[i];
            var shape=Land.Parts(ClipType.Difference,original,clear).Find(p=>Land.Contains(p,home.Point));
            var parcel=home.parcel;
            var entry=site.Road.At(site.Travel);
            if(shape==null||Land.Acres(shape)<Land.Acres(original)*.995||!Land.HasWorkingWidth(shape,4)||
                !Land.Contains(shape,entry.Offset(site.Side*(FrontOffset(site.Road)+.32f)))||
                BuildingCorners(home.Point,entry.Direction,parcel.buildingWidth,parcel.buildingDepth)
                    .Any(p=>!Land.Contains(shape,p.Point))||
                Intersects(shape,nearby)||Intersects(nearby,shape))continue;
            var saved=parcel.boundary;
            parcel.boundary=Land.Rings(shape);
            if(!ValidatePrepared(site,home,wet)||!ClearLabApproach(site,home,shape,wet))
            {
                parcel.boundary=saved;
                continue;
            }
            layout.Shapes[i]=shape;
            layout.Boxes[i]=Land.Bounds(shape);
            LabAdjustedTitles++;
        }
    }
}
