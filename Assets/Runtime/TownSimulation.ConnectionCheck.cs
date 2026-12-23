#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
using System;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        public static void VerifyStreetConnections()
        {
            var map=new TerrainMap(manualRoadsOnly:true);
            var center=BlockPlanningCheck.SetUp(map,0);
            var sim=map.Towns;
            var roads=map.Roads;
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            var spine=new RoadRecord{id=5,type=RoadType.Collector,stagedArterial=true,
                x0=center.X,x1=center.X,z0=center.Z-91,z1=center.Z+49,y0=160,y1=160,startRoadId=1};
            Check(roads.Add(spine),"Missing arterial fixture.");
            var homes=new TownHome[12];
            for(int i=0;i<homes.Length;i++)homes[i]=new TownHome{x=center.X+(i<6?-68:68),z=center.Z-60+i%6*24};
            sim.Receive(new TownRecord{id=1,x=center.X,z=center.Z,homes=homes,roads=new[]{1,2,3,4,5}});
            var town=sim.towns[1];
            var start=roads.Roads[5];
            var end=roads.Roads[3];
            Check(WorthLink(start,start.Length,end,200,42,.25f,true),"A long detour was not recognized.");
            Check(!WorthLink(roads.Roads[1],397,roads.Roads[2],4,5,.25f,false),
                "A shortcut across an adjacent corner was requested.");
            var near=roads.Plan(map,PlannedStreet.Surveyed(At(25,-91),At(25,91),null,RoadType.LocalStreet),null);
            Check(near.CanBuild&&!FitsJunctions(near.Path),"A new junction crowded the arterial.");
            bool Review(Func<MapPoint,bool> wet)
            {
                var work=new GrowthReview{Town=town};
                foreach(var step in sim.ConnectStreets(work,sim.GrowthStreets(town),wet,true)){}
                return work.Grew;
            }
            Check(!Review(p=>p.Z>center.Z+55),"A connector crossed a flooded gap.");
            Check(Review(null)&&town.roads.Count==6,"An arterial still needed new frontage to reach an existing street.");
            var join=roads.Roads[town.LastDecision.roadId];
            Check(join.Road.stagedArterial&&join.Junctions.Count==2&&join.Road.endRoadId==3&&
                Math.Abs(join.Length-42)<.1f&&!WorthLink(start,start.Length,end,200,42,.25f,true),
                "The two-lane connection lost its alignment, access or widening corridor.");
            Check(!Review(null),"An existing connection was duplicated.");
            var report=new StreetReview();
            report.Reject(PlannedStreet.Surveyed(At(25,-91),At(25,91),null,
                RoadType.LocalStreet),"Junction spacing or angle",near.Path);
            report.alignments=1;
            town.RecordReview(report,125);
            var json=sim.RoadReportJson();
            Check(json.Contains("Junction spacing or angle")&&json.Contains("\"stagedArterial\": true")&&
                json.Contains("\"simulatedSeconds\": 125")&&town.roads.Count==6,
                "A diagnostic snapshot lost the site or altered the network.");
            var loop=new RoadNetwork.Path(new RoadRecord{id=7,type=RoadType.LocalStreet,turnaround=true,
                x0=center.X,x1=center.X,z0=center.Z,z1=center.Z+60,y0=160,y1=160});
            Check(!OpenTip(loop,loop.Length)&&!FitsJunctions(loop),"A short turning circle was treated as a through street.");
            Debug.Log("Street connections passed. Verified staged through road, detours, water, junction spacing and turnarounds.");

            static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        }
    }
}
#endif
