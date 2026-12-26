using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Clipper2Lib;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // Council reads never advance the clock or move the camera. The native UI
    // can select triangles by parcel number without sending a new order per click.
    Snapshot CouncilQuery(Order order)
    {
        var result=new Snapshot{grid=3,span=1,extent=Map.ExtentMetres,heights=new float[9],
            water=new float[9],colors=new int[9],name=((int)order.value).ToString(CultureInfo.InvariantCulture)};
        try
        {
            var town=Map.Towns.At(Point(order.x,order.y));
            Require(town!=null&&(order.townId==0||order.townId==town.Id),"Choose a point inside a developed city.");
            bool changed=order.townId!=0&&order.municipalRevision!=town.MunicipalRevision;
            bool manage=Session.CanManageCity(town);
            var original=TownSimulation.MunicipalShape(town.Limits);
            var bounds=Land.Bounds(original);
            var proposal=town.Proposal??Array.Empty<AnnexParcel>();
            double left=bounds.Left,right=bounds.Right,bottom=bounds.Bottom,top=bounds.Top;
            foreach(var ring in original)
            for(int i=0;i<ring.Count;i++)
            {
                var a=ring[i];
                var b=ring[(i+1)%ring.Count];
                result.shapes.Add(new Shape{type="limit",x=a.X/Land.Units,y=a.Y/Land.Units,
                    x2=b.X/Land.Units,y2=b.Y/Land.Units});
            }
            for(int i=0;i<proposal.Length;i++)
            {
                var plot=new Paths64{Land.Path(proposal[i].points)};
                var box=Land.Bounds(plot);
                left=Math.Min(left,box.Left);right=Math.Max(right,box.Right);
                bottom=Math.Min(bottom,box.Bottom);top=Math.Max(top,box.Top);
                DrawLand(plot,i+1,result.shapes,"parcel");
            }
            result.cx=(left+right)/2;result.cy=(bottom+top)/2;
            result.span=Math.Clamp(1.75*Math.Max(right-left,top-bottom),300,Map.ExtentMetres);
            string error="";
            double added=0;
            if(!string.IsNullOrEmpty(order.name)&&!changed&&manage)
            {
                var points=ExpansionBoundary(order.name);
                if(Map.Towns.TryManualExpansion(town,points,out var outline,out error))
                {
                    var extra=Clipper.Difference(new Paths64{Land.Path(outline)},original,FillRule.NonZero);
                    added=Land.Acres(extra);
                    DrawLand(extra,0,result.shapes,"addition");
                }
            }
            string progress=town.LastDecision.action??"Growing within city limits";
            string guidance=town.LastDecision.reason??"";
            if(town.EconomicGrowth)
            {
                int goal=town.HouseholdTarget;
                progress=$"{town.HouseholdCount:N0} households   /   Target {goal:N0}";
                guidance=goal==0?"Restore road access or add nearby jobs.":
                    town.HouseholdCount>=goal?"Add nearby jobs to attract more households.":
                    town.Stalled&&town.PlannedStreets.Count>0?"Check city street plans in Road overlays.":
                    town.Stalled?"Check for dry land with access to jobs.":
                    order.speed==0?"Resume to let more households move in.":"Local jobs are attracting households.";
            }
            result.detail=JsonSerializer.Serialize(new{
                townId=town.Id,revision=town.MunicipalRevision,name=town.Name,stage=town.Stage,
                progress,guidance,
                residents=town.Residents,capacity=town.RemainingCapacity,acres=town.Limits.SquareMiles*640,
                claimed=town.Claimed,restricted=town.Restricted,deferred=town.Deferred,manage,changed,
                added,error=error??"",
                parcels=proposal.Select(p=>new{p.name,p.properties,p.farms,p.homes,acres=p.Acres})
            });
        }
        catch(Exception e) when(e is not OutOfMemoryException)
        {
            result.ok=false;
            result.status=e.GetBaseException().Message;
        }
        return result;
    }
}
