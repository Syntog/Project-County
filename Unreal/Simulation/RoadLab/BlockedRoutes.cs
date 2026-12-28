using System;
using System.Collections.Generic;
using Clipper2Lib;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    // Exact surveyed requests only. The rounded, unordered keys in the debug
    // report would incorrectly merge short shifts, curves and reverse trips.
    readonly record struct LabRoute(RoadType Type,double X,double Z,double U,double V,
        double BendX,double BendZ,bool Curved,bool Staged,bool Turnaround)
    {
        internal LabRoute(RoadRequest r):this(r.type,r.x0,r.z0,r.x1,r.z1,r.bendX,r.bendZ,
            r.curved,r.stagedArterial,r.turnaround){}
    }

    const string OccupiedConflict="Occupied property";
}
