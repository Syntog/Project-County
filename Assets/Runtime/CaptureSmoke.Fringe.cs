#if COUNTY_CAPTURE_SMOKE
using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class CaptureSmoke
    {
        // Exercise normal town growth on a long, open road inside city limits.
        // Fix the number of growth reviews and camera positions for comparisons.
        static IEnumerator FringeSmoke(TerrainWorkshop workshop,Action<string,bool,Vector2?> shot)
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var type=typeof(TerrainWorkshop);
            T Read<T>(string name)=>(T)type.GetField(name,flags).GetValue(workshop);
            void Write(string name,object value)=>type.GetField(name,flags).SetValue(workshop,value);
            static void Check(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);}

            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-coastal")>=0)
            {
                Write("pendingWorld",FringeGrowthCheck.World());
                while(Read<TerrainMap>("map")==null)yield return null;
                var coast=Read<TerrainMap>("map");
                var live=Read<TerrainSession>("session");
                FringeGrowthCheck.SetUp(coast,live);
                FringeGrowthCheck.Grow(coast,live);
                var focus=FringeGrowthCheck.Focus;
                type.GetMethod("SetFocus",flags).Invoke(workshop,new object[]{focus.X,focus.Z});
                Write("range",1154.53f);Write("pitch",59.31f);Write("heading",56.74f);
                Write("selectedTown",0);
                for(int frame=0;frame<185;frame++)yield return null;
                shot("fringe-coastal",true,null);
                Write("selectedTown",1);
                for(int frame=0;frame<135;frame++)yield return null;
                shot("fringe-coastal-parcels",true,null);
                yield break;
            }
            Write("openWorkshop",true);
            while(Read<TerrainMap>("map")==null)yield return null;
            var map=Read<TerrainMap>("map");
            var session=Read<TerrainSession>("session");
            session.SetSimulationSpeed(0);
            session.SetAutomaticFarms(false);
            var city=map.Jurisdictions.Find("kingsford");
            MapPoint At(double z)=>new(city.Label.X+2600,city.Label.Z+z);
            Check(city.ContainsSegment(At(-1035),At(425)),"Fringe road left Kingsford.");
            map.BeginStroke();map.Dab(At(-305),1750,1,7,BrushMode.Flatten,160);map.EndStroke();
            Check(session.BuildRoad(RoadRequest.Between(At(-1035),At(425),null,type:RoadType.LocalStreet)),
                "Could not build the street on the eastern fringe.");
            Check(session.PlaceTown(At(75)),"Could not start a town on the fringe street.");
            var town=map.Towns.Towns[1];
            double start=session.Clock.Seconds;
            for(int tick=1;tick<=34;tick++)
            {
                double time=start+tick*5.1;
                map.Towns.Advance(time,session.WaterCover);
                map.Towns.AdvanceRural(time,session.WaterCover,true);
            }
            int frontage=0,deep=0;
            double farthest=0;
            foreach(var home in town.Homes)
            {
                var lot=home.parcel;
                if(lot?.roadId!=1)continue;
                frontage++;
                double setback=Math.Abs(home.x-At(0).X);
                if(setback>=75)deep++;
                farthest=Math.Max(farthest,setback);
                Debug.Log($"Fringe lot {lot.template}, station {lot.accessZ-At(-1035).Z:F0} m, "+
                    $"phase {city.SettlementPhase(lot.Access):F2}, {FarmPlotGeometry.Acres(FarmPlotGeometry.Paths(lot.boundary)):F2} acres, setback {setback:F1} m.");
            }
            foreach(var site in map.Towns.RuralProperties)
            {
                Debug.Log($"Fringe rural {site.layout}, {site.Acres:F2} acres, {site.homes.Length} homes.");
                foreach(var home in site.homes)
                {
                    if(home.parcel.roadId!=1)continue;
                    frontage++;
                    double setback=Math.Abs(home.x-At(0).X);
                    if(setback>=75)deep++;
                    farthest=Math.Max(farthest,setback);
                }
            }
            Debug.Log($"Fringe growth. {town.Homes.Count} town homes, {frontage} on the original road, "+
                $"{deep} at least 75 m back, maximum {farthest:F1} m. {map.Towns.RuralProperties.Count} "+
                $"rural properties, {map.Towns.RuralHomes} rural homes, {map.Roads.Roads.Count} public roads.");
            Check(town.Homes.Count+map.Towns.RuralHomes>3,"No new housing appeared after founding.");

            void Aim(double z,float range,float pitch,float heading)
            {
                var p=At(z);
                type.GetMethod("SetFocus",flags).Invoke(workshop,new object[]{p.X,p.Z});
                Write("range",range);Write("pitch",pitch);Write("heading",heading);
                Write("selectedTown",0);
            }
            Aim(-305,1050,68,-80);
            for(int frame=0;frame<155;frame++)yield return null;
            shot("fringe-overview",true,null);
            Aim(-395,680,90,-90);
            for(int frame=0;frame<70;frame++)yield return null;
            shot("fringe-street",true,null);
            Write("selectedTown",town.Id);
            for(int frame=0;frame<town.Homes.Count+map.Towns.RuralProperties.Count+25;frame++)yield return null;
            shot("fringe-parcels",true,null);
            Check(deep>=3&&farthest>120,"The town repeated short setbacks along the entire road.");
            Check(Read<TownView>("townView").OutlineParcelCount==town.Homes.Count+map.Towns.RuralProperties.Count,
                "Selecting the town did not outline each property once.");
        }
    }
}
#endif
