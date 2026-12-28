using System;
using System.Collections.Generic;
using System.Linq;
using Lab=RoadLab.Tuning;
using Street=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    public sealed partial class Town
    {
        // Limit only the number of households admitted in the crossing
        // review. Road planning, demand and the rural split use all jobs.
        internal int LabStartTarget;
        internal int LabStartRoom=>LabStartTarget>0?Math.Max(0,LabStartTarget-HouseholdCount):int.MaxValue;
        internal int LabBudget,LabFirstHome;
        internal readonly Dictionary<int,int> LabSales=new();
        internal readonly List<int> LabAttempted=new();
        internal int LabAdded=>homes.Count-LabFirstHome;
    }

    static int LabFrontBudget(Town t)=>Lab.FrontBudget(Unmet(t),Lab.I("frontScale"),Lab.I("frontLimit"));
    static void LabBegin(Town t)
    {
        t.LabBudget=LabFrontBudget(t);
        t.LabFirstHome=t.homes.Count;
        t.LabSales.Clear();
        t.LabAttempted.Clear();
    }

}
