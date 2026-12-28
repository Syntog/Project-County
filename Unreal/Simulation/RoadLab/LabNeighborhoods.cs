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
