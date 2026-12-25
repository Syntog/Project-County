#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
using System;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        public static void VerifyStreetSupply()
        {
            var map=new TerrainMap(manualRoadsOnly:true);
            var center=map.Jurisdictions.Find("rosewood").Label;
            map.BeginStroke();map.Dab(center,1350,1,7,BrushMode.Flatten,125);map.EndStroke();
            using var session=new TerrainSession(map);
            session.SetRuralEnabled(false);
            var road=RoadRequest.Between(new MapPoint(center.X-400,center.Z),new MapPoint(center.X+400,center.Z),
                null,type:RoadType.LocalStreet);
            Check(session.BuildRoad(road)&&session.PlaceTown(center),"Missing growth fixture.");
            var sim=map.Towns;
            var town=sim.Towns[1];
            double time=session.Clock.Seconds;
            int before=town.Homes.Count;

            // Simulate water reaching the selected foundation between scoring
            // and placement. The rest of the street stays available.
            MapPoint? flooded=null;
            sim.Advance(time+=5.1,p=>{
                if(town.Review?.Report.foundFrontage!=true)return false;
                flooded??=p;
                return DistanceSquared(flooded.Value,p)<4;
            });
            var first=town.LastReview;
            Check(flooded.HasValue&&town.Homes.Count==before+1&&first.failedPlacements==1&&first.lotRetries==1&&
                first.lotRejections[0].final&&first.lotRejections[0].roadId==1&&first.action=="Built home"&&
                !first.streetAttempted,"A rejected foundation did not move to a second driveway.");
            var reserve=new LotReserve(town.Homes[0],2);
            reserve.Include(town.Homes[0]);reserve.Include(town.Homes[1]);reserve.Include(town.Homes[1]);
            Check(reserve.Count==1&&!reserve.Done,"Overlapping sites inflated the lot supply.");
            reserve.Include(town.Homes[2]);
            Check(reserve.Count==2&&reserve.Done,"Independent neighbors were missed.");

            // This time every alternative disappears. A failed winning lot
            // must allow the full road search even below the normal cadence.
            sim.Advance(time+=5.1,_=>town.Review?.Report.foundFrontage==true);
            var blocked=town.LastReview;
            Check(blocked.failedPlacements==1&&blocked.frontageExhausted&&blocked.streetAttempted&&
                blocked.lotRetries==1&&town.Homes.Count==before+1,"Vanished lots blocked the street search.");
            sim.Advance(time+=5.1,_=>false);
            Check(town.Homes.Count==before+2&&town.LastFailedPlacement==blocked&&town.LastStreetAttempt==blocked,
                "Temporary flooding permanently lost a site or erased the last failed placement.");
            var json=sim.RoadReportJson();
            Check(json.Contains("Building center off dry land")&&json.Contains("\"final\": true")&&
                json.Contains("Selected lots failed final checks"),"Missing failure locations or street decisions.");

            for(int i=0;i<48&&town.LastReview.lotReserveTarget==0;i++)sim.Advance(time+=5.1,_=>false);
            Check(town.LastReview.lotReserveTarget==2&&town.LastReview.verifiedSpareLots==2&&
                !town.LastReview.streetAttempted,$"Reserve survey at review {town.LastDecision.review} checked "+
                $"{town.LastReview.verifiedSpareLots}/{town.LastReview.lotReserveTarget} spares. {town.LastReview.streetDecision}.");
            town.SetType(0,HousingType.Apartment);
            town.SetType(1,HousingType.Apartment);
            Check(StrongDemand(town)&&ReserveTarget(town,true)==0,"Unexpected demand or survey cadence.");
            for(int i=0;i<24&&town.LastReview.lotReserveTarget!=3;i++)sim.Advance(time+=5.1,_=>false);
            Check(town.LastReview.lotReserveTarget==3&&town.LastReview.sustainedDemand,
                "Existing households did not raise the lot reserve.");

            // Leave the winning parcel available but simulate a shortage on
            // the follow-up survey. The planner may consider a street without
            // waiting for a specific multiple of the number of buildings.
            for(int i=0;i<24;i++)
            {
                sim.Advance(time+=5.1,_=>town.Review?.Report is {lotReserveTarget:>0,streetAttempted:false});
                if(town.LastReview.lotReserveTarget>0)break;
            }
            var low=town.LastReview;
            Check(low.lotReserveTarget>0&&low.verifiedSpareLots==0&&low.foundFrontage&&
                low.streetAttempted&&!low.frontageExhausted&&low==town.LastReserveCheck,
                "A low reserve did not trigger a street review ahead of demand.");
            Debug.Log("Street supply passed. Verified independent lots, demand, alternate sites, flooding, recovery and diagnostics.");
            static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        }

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
