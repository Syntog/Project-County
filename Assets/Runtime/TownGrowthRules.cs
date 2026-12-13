using System;
using System.IO;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    internal static class TownGrowthRules
    {
        [Serializable]
        internal sealed class Template
        {
            public string use;
            public float frontage_m,depth_m,footprint_m2;
            public int stories;
            public float[] reference_acres;
        }

        [Serializable]
        internal sealed class Templates
        {
            public Template urban_infill,compact_detached,standard_detached,detached_deep_yard,
                suburban_yard,edge_of_town,outskirts_house,country_home;
        }

        [Serializable]
        internal sealed class EmployerProfile
        {
            public int households,reach_m,desirability,starter_radius_m;
        }

        [Serializable]
        internal sealed class Economy
        {
            public EmployerProfile farm,factory,factory_plaza;
        }

        [Serializable]
        internal sealed class Settings
        {
            public Economy economy;
            public double growth_interval_seconds;
            public int minimum_street_sites;
            public float frontage_search_step_m,compact_radius_m,outskirts_radius_m,rural_radius_m,minimum_template_fit_fraction;
        }

        [Serializable] internal sealed class Tuning { public Settings version_one; }
        [Serializable] internal sealed class Rules { public string schema_version; public Tuning tuning; public Templates parcel_templates; }

        internal static Rules Current=>Loaded.Value;
        static readonly Lazy<Rules> Loaded=new(Load);

        static Rules Load()
        {
            try
            {
                string path=Path.Combine(Application.streamingAssetsPath,"city-growth-ruleset.json");
                var rules=JsonUtility.FromJson<Rules>(File.ReadAllText(path));
                var settings=rules?.tuning?.version_one;
                var lots=rules?.parcel_templates;
                var economy=settings?.economy;
                if(!Valid(economy?.farm)||!Valid(economy?.factory)||!Valid(economy?.factory_plaza))
                    throw new InvalidDataException("Missing or invalid economic growth settings.");
                if(rules?.schema_version!="1.0.0"||settings==null||lots==null||
                    !(settings.growth_interval_seconds>=.25&&settings.growth_interval_seconds<=3600)||
                    settings.minimum_street_sites is <1 or >8||
                    !(settings.frontage_search_step_m>=3&&settings.frontage_search_step_m<=12)||
                    !(settings.compact_radius_m>0&&settings.outskirts_radius_m>settings.compact_radius_m&&
                        settings.rural_radius_m>settings.outskirts_radius_m&&settings.rural_radius_m<=10000)||
                    !(settings.minimum_template_fit_fraction>=.25f&&settings.minimum_template_fit_fraction<=1)||
                    !Valid(lots.urban_infill)||!Valid(lots.compact_detached)||!Valid(lots.standard_detached)||
                    !Valid(lots.detached_deep_yard)||!Valid(lots.suburban_yard)||!Valid(lots.edge_of_town)||
                    !Valid(lots.outskirts_house)||lots.country_home?.reference_acres is not {Length:>0})
                    throw new InvalidDataException("Invalid Version 1 city rules or residential parcel templates.");
                foreach(float acres in lots.country_home.reference_acres)
                    if(!(acres>0&&acres<=40))throw new InvalidDataException("Invalid country home acreage.");
                return rules;
            }
            catch(Exception error) when(error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                Debug.LogError("City growth rules could not be loaded: "+error.Message);
                return null;
            }
        }

        static bool Valid(EmployerProfile profile)=>profile!=null&&profile.households is >=1 and <=2048&&
            profile.reach_m is >=100 and <=5000&&profile.desirability is >=1 and <=100&&
            profile.starter_radius_m is >=60 and <=600;

        static bool Valid(Template template)=>template!=null&&template.use=="house"&&
            template.frontage_m>=5&&template.frontage_m<=250&&template.depth_m>=10&&template.depth_m<=400&&
            template.footprint_m2>=0&&template.footprint_m2<=template.frontage_m*template.depth_m&&
            template.stories is >=0 and <=4;
    }
}
