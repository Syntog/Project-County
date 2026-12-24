#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public static class GameProgressCheck
    {
        public static void Verify()
        {
            const double start=7800;
            var map=new TerrainMap(manualRoadsOnly:true);
            using var session=new TerrainSession(map);
            Require(!session.AutomaticFarmsEnabled,"Automatic farms started enabled in a new world.");
            Require(session.SetAutomaticFarms(true),"Could not enable automatic farms.");
            double z=TerrainMap.Extent*.5;
            var center=new MapPoint(TerrainMap.ShoreX(z)+17000,z+9500);
            map.BeginStroke();map.Dab(center,850,1,1.5f,BrushMode.Flatten,100);map.EndStroke();
            Require(session.BuildRoad(RoadRequest.Between(new MapPoint(center.X-605,center.Z),
                new MapPoint(center.X+605,center.Z),null,type:RoadType.LocalStreet))&&
                map.Towns.TryPlace(center,start,_=>false,out _,out _),"Could not create the city fixture.");
            var removed=map.Roads.Roads[1].Road;
            removed.id=2;removed.z0+=250;removed.z1+=250;
            Require(map.Roads.Add(removed)&&map.Roads.Remove(2),"Could not retire the second road.");

            double x=center.X+480;
            var plot=FarmPlotGeometry.Box(new FarmBounds(x,center.Z+65,x+100,center.Z+165));
            map.Farms.Receive(new FarmRecord{id=1,x=x,z=center.Z+35,accessRoad=1,wait=4,review=7,nextParcel=4,
                parcels=new[]{new FarmParcel{id=1,land=FarmLand.Woodland,rings=FarmPlotGeometry.Rings(plot)}}});
            map.Farms.Advance(start,_=>true);
            map.Farms.Advance(start+2,_=>true);
            map.Towns.Advance(start+2,_=>true);
            var state=new GameState{seconds=start+2,speed=5,focusX=center.X,focusZ=center.Z,
                range=170,heading=-16,pitch=60,contours=true,cityPhases=true};
            string json=map.CreateSave(null,state);
            var saved=TerrainMap.ParseSave(json);
            var surveys=JsonUtility.ToJson(map.Farms.ExportSchedule());

            // Reload over an older clock and over a much newer one.
            foreach(double previous in new[]{0d,start+1000})
            {
                session.Clock.Restore(previous);
                session.SetSimulationSpeed(1);
                map.Farms.Advance(previous,_=>true);
                map.Towns.Advance(previous,_=>true);
                session.SetAutomaticFarms(false);
                session.LoadSave(saved);
                Require(session.AutomaticFarmsEnabled,"Loading lost the enabled automatic farms setting.");
                Require(session.Clock.Seconds>=state.seconds&&session.Clock.Seconds<state.seconds+10&&
                    session.SimulationSpeed==5,"The session clock did not resume at the saved time and speed.");
                Require(map.Roads.NextId==3&&map.ManualRoadsOnly&&map.Towns.Towns[1].Homes[0].parcel.roadId==1,
                    "Restoring lost a road ID, the road mode or city parcel access.");
                var farm=map.Farms.Farms[1];
                Require(farm.NextParcel==4&&farm.WoodlandCount==1&&JsonUtility.ToJson(map.Farms.ExportSchedule())==surveys,
                    "Restoring lost farm parcels or restarted farm surveys.");
                map.Farms.Advance(start+3.9,_=>true);
                Require(farm.Review==7,"A farm advanced before the saved wait expired.");
                map.Farms.Advance(start+4.1,_=>true);
                Require(farm.Review==8,"A farm missed its scheduled review after loading.");
                var town=map.Towns.Towns[1];
                map.Towns.Advance(start+4.9,_=>true);
                Require(town.LastDecision.review==0,"A city advanced before the saved wait expired.");
                map.Towns.Advance(start+5.1,_=>true);
                Require(town.LastDecision.review==1,"A city missed its scheduled review after loading.");
            }

            session.SetAutomaticFarms(false);
            map.Farms.Advance(start+6,_=>true,false);
            state.seconds=start+6;
            session.LoadSave(TerrainMap.ParseSave(map.CreateSave(null,state)));
            Require(!session.AutomaticFarmsEnabled,"Loading reenabled automatic farming.");
            map.Farms.Advance(start+800,_=>true,false);
            session.SetAutomaticFarms(true);
            map.Farms.Advance(start+801,_=>true);
            Require(map.Farms.Export()[0].wait==FarmSimulation.GrowthInterval,"Disabled farms aged while stopped.");

            state.speed=0;
            state.resumeSpeed=5;
            var paused=TerrainMap.ParseSave(map.CreateSave(null,state));
            session.LoadSave(paused);
            Require(session.SimulationSpeed==0&&session.Clock.Seconds==state.seconds&&paused.game.resumeSpeed==5,
                "The paused clock or the speed to resume was lost.");

            paused.rural.cursor=2;
            paused.rural.wait=.75;
            paused.rural.enabled=false;
            session.LoadSave(TerrainMap.ParseSave(JsonUtility.ToJson(paused)));
            var rural=map.Towns.ExportRural();
            Require(rural.cursor==2&&Math.Abs(rural.wait-.75)<.001&&!rural.enabled,
                "Restoring a paused game lost rural growth progress.");

            var malformed=JsonUtility.FromJson<TerrainMap.SaveFile>(json);
            malformed.game.speed=2;
            Reject(malformed,"simulation speed");
            malformed.game.speed=5;
            malformed.game.focusX=-1;
            Reject(malformed,"camera position");
            malformed.game.focusX=center.X;
            malformed.game.planningMask=128;
            Reject(malformed,"planning layer");
            malformed.game.planningMask=1;
            malformed.game.legendIndex=2;
            Reject(malformed,"inactive planning legend");
            malformed.game.legendIndex=0;
            malformed.game.growthMask=64;
            Reject(malformed,"city growth layer");
            malformed.game.growthMask=17;
            malformed.game.growthLegend=5;
            Reject(malformed,"inactive city growth legend");
            malformed.game.growthLegend=4;
            malformed.foundingCursor=-1;
            Reject(malformed,"settlement founding cursor");
            malformed.foundingCursor=0;
            malformed.foundingWait=3601;
            Reject(malformed,"settlement founding wait");
            malformed.foundingWait=0;
            malformed.rural.cursor=-1;
            Reject(malformed,"rural growth cursor");
            malformed.rural.cursor=0;
            malformed.rural.wait=-1;
            Reject(malformed,"rural growth wait");
            malformed.rural.wait=0;
            malformed.farmSchedule.roads=new[]{1,1};
            Reject(malformed,"farm survey queue");

            map.ReplaceRemote(map.BaseJurisdictions);
            Require(!session.AutomaticFarmsEnabled,"A new world inherited automatic farms from the previous session.");
        }

        static void Reject(TerrainMap.SaveFile file,string field)
        {
            try {TerrainMap.ParseSave(JsonUtility.ToJson(file));}
            catch(InvalidDataException){return;}
            throw new InvalidOperationException("Accepted invalid "+field+".");
        }

        static void Require(bool pass,string message)
        {
            if(!pass)throw new InvalidOperationException(message);
        }
    }
}
#endif
