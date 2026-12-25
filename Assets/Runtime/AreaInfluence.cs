using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation
{
    // A regional opportunity, independent of whether an individual lot has
    // legal frontage. Snapshot these values on the simulation thread.
    internal readonly struct AreaInfluence
    {
        internal readonly MapPoint Point;
        internal readonly float Radius,Strength;

        AreaInfluence(MapPoint point,float radius,float strength)
        {
            Point=point;
            Radius=radius;
            Strength=Math.Clamp(strength,0,1);
        }

        internal static IEnumerable<AreaInfluence> Sources(TerrainMap map,LandUse use)
        {
            var economy=TownGrowthRules.Current?.tuning.version_one.economy;
            if(economy==null)yield break;

            // Production supports nearby farms and processors. The pull of a
            // single farmhouse remains local even when its fields are large.
            foreach(var farm in map.Farms.Farms.Values)
            {
                if(!map.Roads.Roads.ContainsKey(farm.AccessRoad))continue;
                float production=(float)(farm.Acres/(farm.Acres+80));
                float jobs=economy.farm.desirability*.01f;
                float strength=use switch
                {
                    LandUse.Agriculture=>.55f*production,
                    LandUse.Housing=>jobs,
                    LandUse.Commerce=>.35f*jobs,
                    LandUse.Industry=>.42f*production,
                    LandUse.Settlement=>.80f*jobs,
                    LandUse.Transportation=>.30f*production,
                    _=>0
                };
                if(strength>0)yield return new AreaInfluence(farm.Home,economy.farm.reach_m*(1+.5f*production),strength);
            }
            if(use==LandUse.Agriculture)yield break;

            // The outer opportunity area extends beyond the direct hiring
            // radius. A shift of workers also brings customers and freight.
            float jobWeight=use switch
            {
                LandUse.Housing=>1,
                LandUse.Commerce=>.65f,
                LandUse.Industry=>.55f,
                LandUse.Settlement=>.80f,
                LandUse.Transportation=>.85f,
                _=>0
            };
            foreach(var workplace in map.Towns.Workplaces)
            {
                if(!map.Roads.Roads.ContainsKey(workplace.site.parcel.roadId))continue;
                var profile=workplace.kind==IndustryKind.Plaza?economy.factory_plaza:economy.factory;
                float strength=map.Towns.WorkplaceJobStrength(workplace);
                if(strength>0)yield return new AreaInfluence(workplace.site.Point,2*profile.reach_m,jobWeight*strength);
            }

            // Use the same population curve as the road survey. Occupied
            // households, including apartments, are tracked while towns grow.
            float populationWeight=use switch
            {
                LandUse.Housing=>.60f,
                LandUse.Commerce=>1,
                LandUse.Industry=>.45f,
                LandUse.Settlement=>.75f,
                LandUse.Transportation=>.85f,
                _=>0
            };
            foreach(var town in map.Towns.Towns.Values)
            {
                int households=town.HouseholdCount;
                if(households<=0)continue;
                float market=households/(households+20f);
                float radius=Math.Min(3600,180+150*MathF.Sqrt(households));
                yield return new AreaInfluence(town.Center,radius,populationWeight*market);
            }
        }
    }
}
