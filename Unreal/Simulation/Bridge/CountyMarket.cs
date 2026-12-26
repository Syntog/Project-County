using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // Read the model once per request. Road components, rather than distance
    // circles around employers, determine who can actually trade.
    Snapshot MarketReport(Order o)
    {
        var report=new Snapshot{grid=3,heights=new float[9],water=new float[9],colors=new int[9],
            span=1,extent=Map.ExtentMetres,name=game.Name,seconds=game.Seconds};
        int? Network(int road)=>Map.Roads.Roads.TryGetValue(road,out var path)?Map.Roads.ComponentId(path):null;
        double Distance(MapPoint p)=>Math.Pow(p.X-o.cx,2)+Math.Pow(p.Z-o.cy,2);
        var sites=Map.Towns.Workplaces.Where(w=>w.kind!=IndustryKind.OneWorldTradeCenter)
            .OrderBy(w=>Distance(w.site.Point)).Select(w=>new{
                w.kind,network=Network(w.site.parcel.roadId),business=Map.Towns.WorkplaceEconomy(w),w.site
            }).ToArray();
        var towns=Map.Towns.Towns.Values;
        var homes=towns.Where(t=>t.Roads.Count!=0).GroupBy(t=>Network(t.Roads[0]))
            .Where(g=>g.Key.HasValue).ToDictionary(g=>g.Key.Value,g=>g.Sum(t=>(long)t.HouseholdCount));
        var rows=new List<object>();
        int markets=0;
        double local=0,imports=0,exports=0,payroll=0,profit=0,retail=0;
        foreach(var group in sites.GroupBy(s=>s.network))
        {
            int number=group.Key.HasValue?++markets:0;
            long customers=number==0?0:homes.GetValueOrDefault(group.Key.Value);
            foreach(var work in group)
            {
                var b=work.business;
                bool store=work.kind==IndustryKind.Grocery;
                report.jobs+=b.Jobs;
                if(store){local+=b.LocalGoods;retail+=b.Sales;}
                imports+=b.ImportedGoods;exports+=b.ExportedGoods;payroll+=b.Payroll;profit+=b.Profit;
                rows.Add(new{
                    name=store?"Grocery":work.kind==IndustryKind.Plaza?"Processor campus":"Food processor",
                    store,network=number,customers,jobs=b.Jobs,sales=b.Sales,payroll=b.Payroll,
                    cost=b.Inputs+b.Overhead,profit=b.Profit,goods=b.Goods,local=b.LocalGoods,
                    trade=store?b.ImportedGoods:b.ExportedGoods,
                    x=work.site.x,y=work.site.z,yaw=-work.site.heading,
                    span=work.kind==IndustryKind.Plaza?235:147
                });
            }
        }
        var places=new List<object>();
        // Jump to actual occupied lots, even when they lie outside the camera window.
        var neighborhood=towns.Where(t=>t.Homes.Count>0).OrderBy(t=>Distance(t.Center)).FirstOrDefault();
        if(neighborhood!=null)
        {
            var h=neighborhood.Homes[neighborhood.Homes.Count/2];
            places.Add(new{name="Neighborhood",x=h.x,y=h.z,yaw=-h.heading,span=190});
        }
        var rural=Map.Towns.RuralProperties.SelectMany(p=>p.homes).OrderBy(h=>Distance(h.Point)).Take(1);
        foreach(var h in rural)places.Add(new{name="Rural home",x=h.x,y=h.z,yaw=-h.heading,span=176});
        var farm=Map.Farms.Farms.Values.OrderBy(f=>Distance(f.Home)).FirstOrDefault();
        if(farm!=null)places.Add(new{name="Farmstead",x=farm.Home.X,y=farm.Home.Z,yaw=-farm.Heading,span=305});
        report.detail=JsonSerializer.Serialize(new{rows,places,markets,local,imports,exports,payroll,profit,retail});
        return report;
    }
}
