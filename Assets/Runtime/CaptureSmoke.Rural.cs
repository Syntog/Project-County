#if COUNTY_CAPTURE_SMOKE
using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class CaptureSmoke
    {
        static IEnumerator RuralSmoke(TerrainWorkshop workshop,RenderTexture target,Action<string,bool,Vector2?> shot)
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var type=typeof(TerrainWorkshop);
            T Read<T>(string name)=>(T)type.GetField(name,flags).GetValue(workshop);
            void Write(string name,object value)=>type.GetField(name,flags).SetValue(workshop,value);
            static void Check(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);}

            // Open an empty Cedar Coast workshop in memory. Do not load, save
            // or quicksave anything on the player's computer.
            Write("openWorkshop",true);
            while(Read<TerrainMap>("map")==null)yield return null;
            var map=Read<TerrainMap>("map");
            var session=Read<TerrainSession>("session");
            session.SetSimulationSpeed(0);
            session.SetAutomaticFarms(false);
            map.Towns.RuralEnabled=false;
            double middle=TerrainMap.Extent*.5;
            var center=new MapPoint(TerrainMap.ShoreX(middle)+21500,middle+8000);
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            Check(map.Jurisdictions.CityAt(center)==null,"The rural fixture is in a city.");
            map.BeginStroke();map.Dab(center,1900,1,7,BrushMode.Flatten,100);map.EndStroke();
            Check(session.BuildRoad(RoadRequest.Between(At(-990,0),At(990,0),null,type:RoadType.RuralGravel)),
                "Could not build the gravel road for the acreage test.");

            RuralProperty Place(RuralLayout layout,double x,int side)
            {
                string problem=null;
                for(int i=0;i<7;i++)
                {
                    var point=At(x+(i%2==0?1:-1)*((i+1)/2)*18,side*20);
                    if(!map.Towns.PlanRural(point,layout,session.WaterCover,out var site,out problem,place:true))continue;
                    Check(site.layout==layout&&site.homes.Length==(layout==RuralLayout.Pair?2:1),
                        "Unexpected house count for "+layout);
                    var shape=FarmPlotGeometry.Paths(site.homes[0].parcel.boundary);
                    for(int j=0;j<site.homes.Length;j++)
                    {
                        var home=site.homes[j];
                        Check(map.Towns.RuralAt(home.Point)==site,"Dwelling did not select its property.");
                        Check(TownSimulation.ContainsRuralLane(shape,site.lanes[j]),"Driveway left its property.");
                    }
                    Debug.Log($"Rural {layout}: {site.Acres:F2} acres, {site.homes.Length} home(s), property {site.id}.");
                    return site;
                }
                throw new InvalidOperationException($"Could not place {layout}: {problem}");
            }

            var pair=Place(RuralLayout.Pair,-245,1);
            var deep=Place(RuralLayout.Deep,210,1);
            var rear=Place(RuralLayout.Rear,-160,-1);
            var roadside=Place(RuralLayout.Roadside,185,-1);
            Place(RuralLayout.Roadside,-215,-1);
            Place(RuralLayout.Roadside,-105,-1);
            Check(map.Towns.RuralProperties.Count==6&&map.Towns.RuralHomes==7&&
                map.Towns.Towns.Count==0&&map.Farms.Farms.Count==0&&map.Roads.Roads.Count==1,
                "Unexpected property, dwelling, settlement, farm or public road count.");

            void Aim(MapPoint target,float range,float pitch,float heading,int property=0)
            {
                type.GetMethod("SetFocus",flags).Invoke(workshop,new object[]{target.X,target.Z});
                Write("range",range);Write("pitch",pitch);Write("heading",heading);
                Write("selectedTown",-property);
            }

            Aim(center,860,86,0);
            for(int frame=0;frame<115;frame++)yield return null;
            shot("rural-overview",true,null);
            foreach(var property in new[]{pair,deep,rear,roadside})
            {
                var bounds=FarmPlotGeometry.Bounds(FarmPlotGeometry.Paths(property.homes[0].parcel.boundary));
                float range=(float)Math.Max(bounds.Height+55,(bounds.Width+65)/Read<Camera>("cameraView").aspect)*1.22f;
                Aim(bounds.Center,range,90,0,property.id);
                for(int frame=0;frame<42;frame++)yield return null;
                var item=GameObject.Find("Rural property "+property.id);
                Check(item&&item.GetComponentsInChildren<LODGroup>().Length==property.homes.Length,
                    "Each rural home must render exactly one ranch with its detail levels.");
                var yard=item.transform.Find("Homes 1");
                Check(yard&&yard.GetComponent<MeshFilter>().sharedMesh.vertexCount>0,
                    "Rural yard mesh is missing on "+property.layout);
                shot("rural-"+property.layout.ToString().ToLowerInvariant(),true,null);
            }
            var hero=deep.homes[0];
            Aim(TownSimulation.RuralPoint(hero,0,6),64,34,hero.heading+195);
            for(int frame=0;frame<80;frame++)yield return null;
            shot("rural-close",true,null);
            Aim(center,890,83,0);
            for(int frame=0;frame<55;frame++)yield return null;
            void Click(string name,float offset)
            {
                type.GetMethod("Layout",flags).Invoke(workshop,null);
                var r=Read<Rect>(name);
                Check(r.height>0,name+" did not open.");
                PaintHud(workshop,target,new Vector2(r.x+offset,r.center.y)*Read<float>("uiScale"));
            }
            type.GetMethod("ChooseTab",flags).Invoke(workshop,new object[]{3});
            Click("contextRow",562);
            Check(Read<object>("cityTool").ToString()=="Rural","The rural tool did not open.");
            foreach(RuralLayout layout in Enum.GetValues(typeof(RuralLayout)))
            {
                Click("contextSettings",114*(int)layout+57);
                Check(Read<RuralLayout>("ruralLayout")==layout,"Cannot select "+layout);
            }
            Click("contextSettings",530);
            Check(map.Towns.RuralEnabled,"Automatic homes did not toggle on.");
            shot("rural-tools",false,null);
        }
    }
}
#endif
