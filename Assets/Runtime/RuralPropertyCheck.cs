#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public static class RuralPropertyCheck
    {
        public static void Verify()
        {
            var map=new TerrainMap(manualRoadsOnly:true);
            using var session=new TerrainSession(map);
            double middle=TerrainMap.Extent*.5;
            var center=new MapPoint(TerrainMap.ShoreX(middle)+21500,middle+8000);
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            map.BeginStroke();map.Dab(center,1900,1,7,BrushMode.Flatten,100);map.EndStroke();
            Check(session.BuildRoad(RoadRequest.Between(At(-990,0),At(990,0),null,type:RoadType.RuralGravel)),
                "Cannot build the rural road.");
            var towns=map.Towns;
            RuralProperty Place(RuralLayout layout,double x,int side)
            {
                var point=At(x,20*side);
                Check(towns.PlanRural(point,layout,session.WaterCover,out var preview,out var error),
                    $"Cannot preview {layout} at {x}. {error}");
                Check(towns.PlanRural(point,layout,session.WaterCover,out var site,out error,true)&&
                    JsonUtility.ToJson(preview)==JsonUtility.ToJson(site),"The committed property differs from its preview.");
                return site;
            }

            var pair=Place(RuralLayout.Pair,-245,1);
            var deep=Place(RuralLayout.Deep,210,1);
            var rear=Place(RuralLayout.Rear,-160,-1);
            var original=JsonUtility.ToJson(rear);
            Place(RuralLayout.Roadside,185,-1);
            Place(RuralLayout.Roadside,-215,-1);
            Place(RuralLayout.Roadside,-105,-1);
            Check(towns.RuralProperties.Count==6&&towns.RuralHomes==7&&towns.Towns.Count==0&&
                map.Farms.Farms.Count==0&&map.Roads.Roads.Count==1&&towns.RequiresRoad(1),
                "A private lane created public frontage or a rural property was counted incorrectly.");
            Check(original==JsonUtility.ToJson(rear)&&towns.RuralAt(At(-160,-42))==rear&&
                !towns.PlanRural(At(-160,-20),RuralLayout.Roadside,_=>false,out _,out _,true),
                "Frontage development took the rear property's access.");
            Check(!towns.PlanRural(At(660,20),RuralLayout.Deep,_=>true,out _,out _,true),
                "A submerged site accepted a house.");
            Check(towns.ClearsTrees(deep.homes[0].Point)&&!towns.ClearsTrees(At(-245,60))&&
                towns.RuralAt(At(-245,60))==pair,"The entire property was cleared or the lawn was omitted.");
            var county=new Dictionary<string,int>();
            foreach(var site in towns.RuralProperties)
                foreach(var home in site.homes)
                {
                    Check(towns.RuralAt(home.Point)==site,"One house selected the wrong property.");
                    string key=map.BaseJurisdictions.CountyAt(home.Point)?.Id??"";
                    county.TryGetValue(key,out int count);
                    county[key]=count+3;
                }
            foreach(var item in county)
                Check(towns.CountyResidents(item.Key)==item.Value,"The county census missed or duplicated residents.");

            session.SetRuralEnabled(false);
            towns.AdvanceRural(28,_=>false,true);
            Check(towns.RuralCursor==0,"Disabled rural growth surveyed a road.");
            var saved=TerrainMap.ParseSave(map.CreateSave(null,new GameState{speed=0,resumeSpeed=1,
                focusX=center.X,focusZ=center.Z,range=400,heading=0,pitch=60}));
            var expected=JsonUtility.ToJson(towns.ExportRural());
            string Replay()
            {
                session.LoadSave(saved);
                Check(JsonUtility.ToJson(towns.ExportRural())==expected&&towns.RuralAt(At(-160,-42))?.id==rear.id,
                    "Reloading changed the properties or lost the rear access strip.");
                session.SetRuralEnabled(true);
                for(int i=1;i<=30;i++)towns.AdvanceRural(14*i,_=>false,true);
                Check(towns.RuralProperties.Count>6&&TownSimulation.ValidRural(towns.ExportRural()),
                    "Rural growth failed to create a valid additional property.");
                return JsonUtility.ToJson(towns.ExportRural());
            }
            Check(Replay()==Replay(),"Rural survey results changed across identical replays.");
            var damaged=JsonUtility.FromJson<RuralState>(expected);
            damaged.properties[0].lanes[0].points[2]=new FarmVertex(At(890,520));
            Check(!TownSimulation.ValidRural(damaged),"A lane outside its property passed validation.");

            // A late join, a new site on a bend, then a host reload exercise
            // both incremental and complete transfers of the property index.
            session.LoadSave(saved);
            session.Host(0);
            var replica=new TerrainMap(manualRoadsOnly:true);
            using var guest=new TerrainSession(replica);
            guest.Join("127.0.0.1",session.Port);
            void WaitForProperties(int count)
            {
                var timer=System.Diagnostics.Stopwatch.StartNew();
                while((!guest.Ready||replica.Towns.RuralProperties.Count!=count)&&timer.ElapsedMilliseconds<10000)
                {
                    session.Pump();guest.Pump();System.Threading.Thread.Sleep(5);
                }
                Check(guest.Ready&&replica.Towns.RuralProperties.Count==count&&
                    JsonUtility.ToJson(replica.Towns.ExportRural())==JsonUtility.ToJson(towns.ExportRural()),
                    $"The guest's {count} properties disagree with the host. {session.Status} / {guest.Status}");
            }
            WaitForProperties(6);
            Check(session.BuildRoad(RoadRequest.Between(At(-630,750),At(630,750),At(0,370),type:RoadType.RuralGravel)),
                "Cannot build a curved road beside the existing properties.");
            var curve=map.Roads.Roads[2];
            var click=curve.At(curve.Length*.5f).Offset(20);
            Check(towns.PlanRural(click,RuralLayout.Deep,_=>false,out var direct,out var issue),
                "Cannot fit a deep property along a road bend. "+issue);
            var drive=direct.lanes[0].points;
            var pond=drive[drive.Length/2].Point;
            bool Wet(MapPoint p)=>(p.X-pond.X)*(p.X-pond.X)+(p.Z-pond.Z)*(p.Z-pond.Z)<8*8;
            Check(towns.PlanRural(click,RuralLayout.Deep,Wet,out var dry,out issue,true)&&
                !Array.Exists(dry.lanes[0].points,v=>Wet(v.Point))&&towns.RuralAt(pond)==dry,
                "The new drive failed to avoid an interior wet spot. "+issue);
            WaitForProperties(7);
            session.LoadSave(saved);
            WaitForProperties(6);
            Debug.Log("Rural properties passed. Mixed frontage, dry drives, population, saves, growth replay and multiplayer verified.");
        }

        static void Check(bool condition,string reason)
        {
            if(!condition)throw new InvalidOperationException(reason);
        }
    }
}
#endif
