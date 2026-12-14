#if UNITY_EDITOR
using System;
using System.Threading;
using UnityEditor;
using UnityEngine;
using Stopwatch=System.Diagnostics.Stopwatch;

namespace ProjectCounty.Foundation
{
    public static class FarmSessionCheck
    {
        [MenuItem("Project County/Verify Farm Multiplayer")]
        public static void Verify()
        {
            var map=new TerrainMap();
            var copy=new TerrainMap();
            using var host=new TerrainSession(map);
            using var guest=new TerrainSession(copy);
            double middle=TerrainMap.Extent*.5;
            MapPoint center=new(Math.Round(TerrainMap.ShoreX(middle))+21500,middle+8000);
            MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
            map.BeginStroke();map.Dab(center,1500,1,7,BrushMode.Flatten,100);map.EndStroke();
            Require(host.BuildRoad(RoadRequest.Between(At(-800,0),At(800,0),null,type:RoadType.RuralGravel)),
                "Could not build the farm test road.");
            var profile=map.Roads.Roads[1].Profile;
            double edge=profile.HalfWidth+(profile.Ditches?2.5:1)+.08;
            var yard=At(-255,35);
            // The back orchard needs parcel 1 for access. Only parcel 2
            // can be transferred without blocking the remaining fields.
            map.Farms.Receive(new FarmRecord{id=1,accessRoad=1,x=yard.X,z=yard.Z,wait=FarmSimulation.GrowthInterval,
                parcels=new[]{Parcel(1,FarmLand.Wheat,-520,edge,-280,230),
                    Parcel(2,FarmLand.Pasture,-230,edge,-20,230),Parcel(3,FarmLand.Orchard,-490,230,-320,405)}});
            var farms=map.Farms.Farms;
            var replicas=copy.Farms.Farms;
            double acres=farms[1].HoldingAcres;
            host.Host(0);
            host.SetSimulationSpeed(0);
            guest.Join("127.0.0.1",host.Port);
            Wait(()=>guest.Ready,"The guest did not receive the original holding.");
            Require(replicas.Count==1&&copy.Farms.AccessFor(replicas[1]).Complete,"The guest lost access to a rear field.");
            Require(!guest.TryDivide(1,2,out _)&&!host.TryDivide(1,1,out _)&&farms.Count==1&&
                farms[1].Fields.Count==3,"A guest or a landlocking division changed the farm.");

            Require(map.Farms.TryFoundOffRoad(At(400,425),host.WaterCover),"Could not connect a remote farm.");
            Wait(()=>replicas.ContainsKey(2),"The guest did not receive the new remote farm.");
            int entrance=farms[2].AccessRoad;
            Require(entrance!=1&&replicas[2].AccessRoad==entrance&&copy.Roads.Roads.ContainsKey(entrance)&&
                copy.Farms.AccessFor(replicas[2]).Complete,"The remote farm arrived without its gravel lane.");

            Require(host.TryDivide(1,2,out string status),"Field division was rejected. "+status);
            Wait(()=>replicas.ContainsKey(3),"The guest did not receive the new farm.");
            Require(!replicas[1].byId.ContainsKey(2)&&replicas[3].PastureCount==1&&
                Math.Abs(replicas[1].HoldingAcres+replicas[3].HoldingAcres-acres)<.00001&&
                copy.Farms.At(farms[3].Home)==replicas[3]&&copy.Farms.AccessFor(replicas[3]).Complete,
                "Division duplicated acreage or changed land use, ownership or access.");
            Require(!guest.SetFarmOperator(1,3,out _)&&host.SetFarmOperator(1,3,out status)&&
                host.SetFarmOperator(2,3,out status),"Management permissions or grouping failed. "+status);
            Wait(()=>replicas[1].OperatorId==3&&replicas[2].OperatorId==3,"The guest missed shared operation.");

            // The operator was founded last and must still be known before
            // its dependents arrive in a fresh snapshot.
            guest.Join("127.0.0.1",host.Port);
            Wait(()=>guest.Ready,"Could not rejoin a shared farm group.");
            Require(replicas.Count==3&&replicas[1].OperatorId==3&&replicas[2].OperatorId==3&&
                replicas[3].OperatorId==3&&replicas[1].Fields.Count==2,"Rejoining lost a division or operator.");
            Require(host.SetFarmOperator(3,3,out status),"Operator could not leave. "+status);
            Wait(()=>replicas[1].OperatorId==1&&replicas[2].OperatorId==1&&replicas[3].OperatorId==3,
                "Host and guest disagreed about the successor.");
            Debug.Log("Farm multiplayer passed. Remote access, field division, operator changes and rejoining agree.");

            FarmParcel Parcel(int id,FarmLand land,double left,double bottom,double right,double top)=>new()
            {
                id=id,land=land,rings=FarmPlotGeometry.Rings(FarmPlotGeometry.Box(
                    new FarmBounds(center.X+left,center.Z+bottom,center.X+right,center.Z+top)))
            };

            void Wait(Func<bool> ready,string error)
            {
                var timer=Stopwatch.StartNew();
                while(!ready()&&timer.ElapsedMilliseconds<8000){host.Pump();guest.Pump();Thread.Sleep(5);}
                Require(ready(),error+" "+host.Status+" / "+guest.Status);
            }
        }

        static void Require(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException(message);
        }
    }
}
#endif
