using System;
using System.Collections.Generic;
using Clipper2Lib;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    internal int LabBlockSales { get; private set; }
    internal int LabCompletedLayouts { get; private set; }
    readonly List<FarmBounds> roadEdits=new();

    // One graph drives both the overlay and the housing crews. Work is measured
    // in survey steps so the same reviews run at every playback speed.
    internal void LabTraceBlocks()
    {
        if(CurrentBlocks)return;
        while(!StepNetwork()){}
    }

    void LabReplan(FarmBounds bounds,string reason,Paths64 shape=null)
    {
        foreach(var b in Blocks)
            if((b.Ready||b.Survey!=null)&&b.Face.Box.Overlaps(bounds)&&
                Intersects(b.Face.Land,shape??=Land.Box(bounds)))
                b.Invalidate(reason);
    }

    void LabRoadChange(RoadNetwork.Path path,bool built)
    {
        var shape=Land.Road(path);
        var bounds=Land.Bounds(shape);
        UpdateAccess(path,built,bounds);
        if(Blocks.Count>0)roadEdits.Add(bounds);
        LabReplan(bounds,"Road edited",shape);
        if(!built)foreach(var b in Blocks)
            if(b.Face.Edges.Exists(e=>e.Street==path))b.Invalidate("Road removed");
    }

    void LabBlockSale(TownHome home)
    {
        if(home.parcel.LabBlock.HasValue)LabBlockSales++;
    }
}
