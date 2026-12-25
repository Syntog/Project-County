#if UNITY_EDITOR || COUNTY_CAPTURE_SMOKE
using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;
using Street=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownSimulation
    {
        internal bool ClearOfChannel(Street road)
        {
            var land=Land.Road(road);
            return road.Structured||!CutsChannel(land,Land.Bounds(land));
        }

        // The river was buried under the two ends of this block in the
        // Franklinville capture. Rebuild from the world code, without roads,
        // water simulation or a save from another version of the game.
        public static void VerifyFranklinville()
        {
            const string code="PCW20-CO-186952-50-50-50-50-R";
            if(!WorldRecipe.TryParse(code,out var recipe))throw new InvalidOperationException(code);
            var map=new TerrainMap(manualRoadsOnly:true,world:GeneratedWorld.Generate(recipe));
            var sim=map.Towns;
            var (west,east,north,south)=FranklinvilleBlock();
            CheckFranklinvilleStreets(map,sim,west,east,north,south);
            using var session=new TerrainSession(map);
            foreach(int _ in sim.GrowOnFranklinvilleBank(session)){}
        }

        static (RoadRecord west,RoadRecord east,RoadRecord north,RoadRecord south) FranklinvilleBlock()
        {
            var west=new RoadRecord{id=17209,type=RoadType.Collector,
                x0=358793.0743917153,z0=441576.2511392233,x1=358850.68391015986,z1=441286.37470932986};
            var east=new RoadRecord{id=17211,type=RoadType.LocalStreet,
                x0=359080.241438345,z0=441430.9530399977,x1=359110.56131175027,z1=441278.39115621825};
            var north=new RoadRecord{id=17210,type=RoadType.LocalStreet,
                x0=358820.36403675465,z0=441438.9365931093,x1=east.x0,z1=east.z0,
                curved=true,bendX=358952.970623794,bendZ=441465.2905868601};
            var south=new RoadRecord{id=17212,type=RoadType.LocalStreet,
                x0=east.x1,z0=east.z1,x1=west.x1,z1=west.z1};
            return (west,east,north,south);
        }

        // Start with the dry, curved side of the old block. A nearby employer
        // puts actual demand beside the river, with both crossings absent.
        internal IEnumerable<int> GrowOnFranklinvilleBank(TerrainSession session)
        {
            var north=FranklinvilleBlock().north;
            var first=PlannedStreet.Surveyed(north.Start,north.End,new MapPoint(north.bendX,north.bendZ),north.type);
            Street bank=null;
            if(!session.BuildRoad(first,p=>bank=p)||!ClearOfChannel(bank))
                throw new InvalidOperationException("Could not restore the dry street along the river.");
            if(!session.PlaceIndustry(bank.At(75).Offset(40),IndustryKind.Plaza))
                throw new InvalidOperationException("No employment on the dry bank.");
            int start=map.Roads.NextId;
            double time=session.Clock.Seconds;
            // Create a shortage on the near bank. The original road's open
            // east end falls inside the city's next addition. Rejecting it
            // against the old boundary strands the regional replay at 320.
            var employers=new[]{new MapPoint(359013.42,441480.08),new MapPoint(358768.11,441522.32),
                new MapPoint(358846.91,441619.55)};
            for(int i=1;i<=160;i++)
            {
                if(i%10==0&&i<=employers.Length*10&&!session.PlaceIndustry(employers[i/10-1],IndustryKind.Plaza))
                    throw new InvalidOperationException($"Could not place riverfront employer at review {i}.");
                Advance(time+=8,session.WaterCover);
                if(i%40==0)CheckSurveyOwnership(Towns[1]);
                if(i%4==0)yield return i;
            }
            if(!Towns.TryGetValue(1,out var t)||!t.Automatic||t.HouseholdCount<400||
                t.HouseholdCount!=t.HouseholdTarget||t.Development.opened<1||!t.Limits.Contains(north.End))
                throw new InvalidOperationException("The riverfront failed to expand along the dry bank.");
            foreach(var area in NeighborhoodAreas(t))
                if(CutsChannel(area.Shape,area.Bounds))
                    throw new InvalidOperationException("Development pressure covered the river.");
            foreach(var road in map.Roads.Roads.Values)
                if(road.Road.id>=start&&!ClearOfChannel(road))
                    throw new InvalidOperationException("Riverfront grew a surface road across water.");
            foreach(var claim in t.Claims)
                if(CutsChannel(claim.Shape,claim.Bounds))
                    throw new InvalidOperationException("A riverfront property included the channel.");
            Debug.Log($"Franklinville bank passed. {t.HouseholdCount} households, {t.Roads.Count} streets, "+
                $"subdivisions opened {t.Development.opened}, no new crossings.");
        }

        static void CheckFranklinvilleStreets(TerrainMap map,TownSimulation sim,RoadRecord west,RoadRecord east,
            RoadRecord north,RoadRecord south)
        {
            foreach(var record in new[]{west,east,north,south})
            {
                var road=new Street(record);
                var surface=Land.Road(road);
                bool channel=sim.CutsChannel(surface,Land.Bounds(surface));
                bool build=sim.StreetGround(road,_=>false,out string why);
                bool across=record.id==west.id||record.id==east.id;
                Debug.Log($"Franklinville street {record.id}, river {channel}, surface allowed {build}, {why}.");
                if(channel!=across||build==across||across&&!sim.CrossesBank(record.Start,record.End,8))
                    throw new InvalidOperationException($"Unexpected bank at Franklinville street {record.id}.");
            }
            var lot=new Paths64{StripOutline(new MapPoint(358955,441305),new MapPoint(358955,441414),65,false)};
            if(!sim.CutsChannel(lot,Land.Bounds(lot))||sim.DryParcel(lot,map.GroundHeight(Land.Bounds(lot).Center),_=>false))
                throw new InvalidOperationException("A residential parcel could straddle the river.");
            east.structure=RoadStructure.Bridge;
            if(!sim.StreetGround(new Street(east),_=>true,out _))
                throw new InvalidOperationException("Surface survey was applied to a bridge.");
            Debug.Log("Franklinville passed. Two river crossings rejected, both banks usable, lot protected, bridge unaffected.");
        }
    }
}
#endif
