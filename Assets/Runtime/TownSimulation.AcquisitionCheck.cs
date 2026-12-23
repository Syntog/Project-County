#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
using System;
using UnityEngine;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        public static void VerifyStreetAcquisition()
        {
            var map=new TerrainMap(manualRoadsOnly:true);
            var center=BlockPlanningCheck.SetUp(map,0);
            var sim=map.Towns;
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            TownHome Home(double x,double left,double right,bool north=false)
            {
                var box=new FarmBounds(center.X+left,center.Z+(north?18:-85.6),
                    center.X+right,center.Z+(north?85.6:-43));
                return new TownHome{x=center.X+x,z=center.Z+(north?65:-65),heading=north?0:180,
                    parcel=new TownParcel{roadId=north?3:1,stories=1,template="standard_detached",
                        accessX=center.X+x,accessZ=center.Z+(north?91:-91),buildingWidth=8,buildingDepth=10,
                        frontage=(float)(right-left),boundary=Land.Rings(Land.Box(box))}};
            }

            // The western edge of the first lot lies outside the collector
            // pavement but inside the staged arterial's future reservation.
            var homes=new[]{Home(20,6.2,44),Home(0,-92,92,true),Home(-142,-160,-125),
                Home(-94,-120,-70),Home(-37,-60,-15),Home(82,56,100),Home(134,113,155)};
            var record=new TownRecord{id=1,x=center.X,z=center.Z,roads=new[]{1,2,3,4},homes=homes};
            sim.Receive(record);
            var town=sim.towns[1];
            var snapshot=sim.Export(town);
            var request=PlannedStreet.Surveyed(At(0,-91),At(0,91),null,RoadType.Collector);
            request.stagedArterial=true;
            Check(!map.Roads.Build(map,request,null,out _,out _),"Ordinary road construction acquired property.");
            Check(!sim.SurveyAcquisition(town,request,null,false,out _,out _),"A routine route displaced a home.");
            var tooCostly=PlannedStreet.Surveyed(At(9,-91),At(9,91),null,RoadType.Arterial);
            Check(!sim.SurveyAcquisition(town,tooCostly,null,true,out _,out _),"A single connection removed multiple homes.");
            Check(sim.SurveyAcquisition(town,request,null,true,out var plan,out var survey)&&
                survey.Trimmed==1&&survey.Demolished==1,"A staged corridor did not recognize both property conflicts.");
            var released=Land.Paths(homes[1].parcel.boundary);
            var review=new GrowthReview{Town=town};
            var sites=new System.Collections.Generic.List<TownHome>();
            foreach(var step in sim.PreviewStreetLots(review,plan,null,24,sites,survey)){}
            Check(sites.Exists(h=>Land.Contains(released,h.Point)),"The preview did not see released land.");
            sites.Clear();
            foreach(var step in sim.PreviewStreetLots(review,plan,null,24,sites,survey))
                if(sites.Count!=0)review.Invalidated=true;
            Check(review.Invalidated&&sites.Count==0,"Cancelled subdivision retained a stale lot.");
            Check(sim.BlocksRoad(plan)&&town.Homes.Count==7&&town.Homes[0].parcel==homes[0].parcel,
                "A survey changed live ownership.");
            Check(sim.BuildAcquired(town,request,null,true,out int id,out var approved),"Acquisition failed at construction.");
            town.roads.Add(id);
            sim.Decide(town,"Opened street","Complete a through connection",id);
            NoteAcquisition(town,approved);
            var path=map.Roads.Roads[id];
            var trimmed=new BlockDisplay.Lot(map,town.Claims[0]);
            Check(!sim.BlocksRoad(path)&&trimmed.Access&&!trimmed.Invalid&&
                town.Claims[0].Bounds.Left>center.X+path.LandHalfWidth&&town.Homes[0].parcel.frontage<homes[0].parcel.frontage&&
                town.Homes[0].parcel!=snapshot.homes[0].parcel&&snapshot.homes[0].parcel.frontage>37,
                "A trimmed lot lost access, overlapped the future road, or mutated an earlier save.");
            Check(town.Homes.Count==6&&town.Claims.Count==6&&town.StreetHouseholds==6&&
                !sim.OwnsPoint(At(48,65))&&sim.OwnsPoint(homes[6].Point),"Demolition left a ghost claim or household.");
            while(!sim.StepNetwork()){}
            Check(sim.Blocks.Count==2,"The new through street did not divide the block.");
            bool infill=false;
            foreach(var block in sim.Blocks)
            {
                while(!sim.StepPlan(block,null)){}
                foreach(var lot in block.Lots)
                    if(Land.Contains(released,lot.home.Point))infill=true;
            }
            Check(infill,"The former property never returned to the block survey.");

            var guest=new TerrainMap(manualRoadsOnly:true);
            BlockPlanningCheck.SetUp(guest,0);
            guest.Towns.Receive(snapshot);
            Check(guest.Roads.Add(path.Road),"Guest could not add the new street.");
            var update=JsonUtility.FromJson<TownGrowthDecision>(JsonUtility.ToJson(town.LastDecision));
            var invalid=update;
            invalid.trimmedLots=new[]{2};
            bool rejected=false;
            try {guest.Towns.ReceiveGrowth(invalid,default,false);}
            catch(ArgumentException){rejected=true;}
            Check(rejected&&guest.Towns.towns[1].Homes.Count==7&&guest.Towns.BlocksRoad(guest.Roads.Roads[id]),
                "Guest applied inconsistent ownership changes.");
            guest.Towns.ReceiveGrowth(update,default,false);
            var actual=guest.Towns.towns[1];
            Check(!guest.Towns.BlocksRoad(guest.Roads.Roads[id])&&actual.HouseholdCount==town.HouseholdCount,
                "Guest retained a stale property.");
            for(int i=0;i<town.Homes.Count;i++)
                Check(JsonUtility.ToJson(town.Homes[i])==JsonUtility.ToJson(actual.Homes[i]),"Guest property mismatch.");
            var saved=JsonUtility.FromJson<TownRecord>(JsonUtility.ToJson(sim.Export(town)));
            Check(Valid(saved,map.ExtentMetres),"Invalid town snapshot after acquisition.");
            sim.Replace(new[]{saved});
            Check(sim.towns[1].StreetHouseholds==6&&!sim.BlocksRoad(path)&&!sim.OwnsPoint(At(48,65)),
                "Reload resurrected acquired property.");
            Debug.Log("Street acquisition passed. Staged width, parcel trimming, demolition, infill, replication and reload verified.");

            static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        }
    }
}
#endif
