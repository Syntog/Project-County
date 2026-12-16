#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
using System;
using System.Linq;
using UnityEngine;
using Block=ProjectCounty.Foundation.TownSimulation.Block;

namespace ProjectCounty.Foundation
{
    public static class BlockLabCheck
    {
        public static void Verify()
        {
            foreach(int fixture in new[]{1,3})
            {
                var map=new TerrainMap(manualRoadsOnly:true);
                BlockPlanningCheck.SetUp(map,fixture);
                var sim=map.Towns;
                while(!sim.StepNetwork()){}
                var source=sim.Blocks.Single();
                while(!sim.StepPlan(source,null)){}
                int revision=source.Revision;
                var original=Snapshot(source);
                var settings=new BlockLabSettings();
                using(var steps=sim.PreviewBlock(source,new Block(),settings,new BlockLabDiagnostics(),null).GetEnumerator())
                    Check(steps.MoveNext(),"Lab trial did not yield.");

                var preview=Run();
                var homes=Snapshot(preview);
                Check(homes.SequenceEqual(Snapshot(Run())),"Repeated trial changed a lot or home.");
                settings.seed++;
                Check(!homes.SequenceEqual(Snapshot(Run())),"Changing the seed had no effect.");

                settings.autoAcres=false;
                settings.acres=2;
                settings.setback=24;
                settings.variation=settings.setbackVariation=settings.rearChance=0;
                settings.excludedRoads=new[]{2,3,4};
                var single=Run();
                foreach(var lot in single.Lots)
                {
                    Check(lot.home.parcel.roadId==1,"A disabled road gained a driveway.");
                    double setbackFeet=new MapMeasurements(lot.site.Edge,lot.home.Point).Feet-
                        lot.home.parcel.buildingDepth*.5/.3048;
                    Check(Math.Abs(setbackFeet-settings.setback)<.02,
                        "A front home ignored the fixed setback.");
                }
                if(fixture==3)
                {
                    settings.acres=8;
                    Check(Run().Lots.Count<single.Lots.Count,"A larger acreage target did not reduce the frontage count.");
                    settings.acres=2;
                    settings.aspect=3.1f;
                    Check(Run().Lots.Count>single.Lots.Count,"Increasing lot depth did not narrow the frontage.");
                    settings.aspect=1.55f;
                    settings.rearChance=1;
                    Check(Run().Lots.Exists(l=>new MapMeasurements(l.site.Edge,l.home.Point).Feet>200),
                        "No rear approach on a deep block.");
                }
                settings.excludedRoads=new[]{1,2,3,4};
                Run(false);
                Check(source.Ready&&source.Revision==revision&&original.SequenceEqual(Snapshot(source))&&
                    !sim.ClaimsIn(source.Face.Box).Any(),"A lab trial changed ownership or the live plan.");

                Block Run(bool expectLots=true)
                {
                    var result=new Block();
                    var diagnostics=new BlockLabDiagnostics();
                    foreach(byte step in sim.PreviewBlock(source,result,settings,diagnostics,null)){}
                    Check(result.Ready&&(result.Lots.Count>0)==expectLots,"Unexpected lab lot count.");
                    if(expectLots)Check(diagnostics.attempts>diagnostics.failedSite+diagnostics.failedFit+
                        diagnostics.failedSize+diagnostics.failedAccess,"Inconsistent lab diagnostics.");
                    else Check(!string.IsNullOrEmpty(diagnostics.message),"No reason for the empty result.");
                    var display=new BlockDisplay(result);
                    foreach(byte step in display.Build(map,result)){}
                    Check(display.Issues==0&&display.Missing==0,"Invalid or inaccessible lab property.");
                    return result;
                }
            }
            RuralBlock();
            Debug.Log("Block lab passed. Repeatable seeds, cancellation, setbacks, rural land, roads, access and isolation verified.");
        }

        static void RuralBlock()
        {
            var map=new TerrainMap(manualRoadsOnly:true);
            using var session=new TerrainSession(map);
            double middle=TerrainMap.Extent*.5;
            var center=new MapPoint(TerrainMap.ShoreX(middle)+21500,middle+8000);
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            Check(map.Jurisdictions.CityAt(center)==null,"Expected open countryside.");
            map.BeginStroke();map.Dab(center,720,1,7,BrushMode.Flatten,100);map.EndStroke();
            var corners=new[]{At(-280,-190),At(280,-190),At(280,190),At(-280,190)};
            for(int i=0;i<4;i++)
                Check(session.BuildRoad(RoadRequest.Between(corners[i],corners[(i+1)%4],null,type:RoadType.RuralGravel)),
                    "Could not enclose rural terrain.");
            var sim=map.Towns;
            Check(sim.PlanRural(At(-140,-170),RuralLayout.Roadside,session.WaterCover,out var home,out _,true),
                "Could not place the existing rural home.");
            string original=JsonUtility.ToJson(home);
            while(!sim.StepNetwork()){}
            var source=sim.Blocks.Single();
            var preview=new Block();
            var settings=new BlockLabSettings{excludedRoads=new[]{2}};
            foreach(byte step in sim.PreviewBlock(source,preview,settings,new BlockLabDiagnostics(),session.WaterCover)){}
            var display=new BlockDisplay(preview);
            foreach(byte step in display.Build(map,preview)){}
            Check(preview.Lots.Count>0&&display.Built==1&&display.Missing==0&&display.Issues==0&&display.Used>0&&
                JsonUtility.ToJson(home)==original,"Rural preview lost or crossed an occupied property.");
            string key=source.Face.Key.ToString("X8");
            var saved=BlockLabFiles.Parse(BlockLabFiles.PresetJson(settings,key),out string parsed);
            Check(parsed==key&&JsonUtility.ToJson(saved)==JsonUtility.ToJson(settings),"Road choices did not round trip.");
        }

        static string[] Snapshot(Block block)=>block.Lots.Select(l=>JsonUtility.ToJson(l.home)).ToArray();
        static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
    }
}
#endif
