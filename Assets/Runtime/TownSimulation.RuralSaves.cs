using System.Collections.Generic;
using Clipper2Lib;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        // Replicate a survey turn even when the site was unsuitable. The guest
        // keeps the host's schedule without planning its own properties.
        internal int RuralCursor=>ruralCursor;
        internal double RuralWait=>ruralWait;

        internal void ReceiveRuralProgress(RuralState state)
        {
            ruralCursor=state.cursor;
            ruralWait=state.wait;
            RuralEnabled=state.enabled;
        }

        // All records have passed their own format and geometry checks. Build a
        // temporary index so a bad save cannot change the live ownership map.
        internal static bool RuralClaimsFit(RuralState state,TownRecord[] towns,Workplace[] workplaces,FarmRecord[] farms)
        {
            if(state?.properties is not {Length:>0})return true;
            var index=new Dictionary<long,List<Claim>>();
            foreach(var property in state.properties)
            {
                // The two homes of a paired property share one land title.
                var claim=new Claim(property.homes[0],property);
                if(Occupied(claim.Shape))return false;
                IndexClaim(index,claim);
            }
            if(towns!=null)foreach(var town in towns)
                foreach(var home in town.homes)
                    if(Occupied(new Claim(home).Shape))return false;
            if(workplaces!=null)foreach(var item in workplaces)
                if(Occupied(new Claim(item.site).Shape))return false;
            if(farms!=null)foreach(var farm in farms)
            {
                if(Occupied(FarmPlotGeometry.Yard(new MapPoint(farm.x,farm.z))))return false;
                if(farm.parcels!=null)foreach(var field in farm.parcels)
                    if(Occupied(FarmPlotGeometry.Paths(field.rings)))return false;
            }
            return true;

            bool Occupied(Paths64 shape)
            {
                foreach(var claim in ClaimsIn(index,FarmPlotGeometry.Bounds(shape)))
                    if(Intersects(claim.Shape,shape))return true;
                return false;
            }
        }
    }
}
