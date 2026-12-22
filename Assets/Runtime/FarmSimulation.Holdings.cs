using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class FarmSimulation
    {
        internal bool Dividing {get;private set;}

        static bool Productive(Plot plot)=>plot.Record.land is FarmLand.Wheat or FarmLand.Pasture or FarmLand.Orchard;

        static bool Eligible(Plot plot,out string status)
        {
            if(!Productive(plot)||plot.Acres<5)
            {status="Select at least 5 acres of wheat, pasture or orchard.";return false;}
            foreach(var other in plot.Owner.Fields)
                if(other!=plot&&Productive(other))
                {status=null;return true;}
            status="Keep at least one working field with the original yard.";
            return false;
        }

        internal bool TryDivide(int farmId,int parcelId,Func<MapPoint,bool> wet,out FarmRecord created,out string status)
        {
            created=null;
            if(!farms.TryGetValue(farmId,out var farm)||!farm.byId.TryGetValue(parcelId,out var plot))
            {status="Select a field to divide.";return false;}
            if(!Eligible(plot,out status))return false;
            var retained=new List<FarmParcel>(farm.Fields.Count-1);
            foreach(var other in farm.Fields)
                if(other!=plot)retained.Add(other.Record);
            if(!CanWork(Export(farm,retained.ToArray()),plot))
            {status="Provide access to the original farm's remaining fields first.";return false;}

            // Search outwards along the frontage from the middle of the field.
            // Existing yards stay in place and the new parcel pays for its own yard.
            var bounds=plot.Bounds;
            double reach=Math.Max(bounds.Width,bounds.Height)*.5+42;
            foreach(var road in map.Roads.PathsNear(bounds.Center,reach))
            {
                if(!PublicAccess(road)||!CanReachNetwork(road))continue;
                float center=road.Nearest(bounds.Center).Distance;
                double limit=Math.Min(road.Length,reach*2);
                for(int step=0;step*16<=limit;step++)
                for(int sign=1;sign>=-1;sign-=2)
                {
                    if(step==0&&sign<0)continue;
                    float travel=center+sign*step*16;
                    if(travel<0||travel>road.Length)continue;
                    var entry=road.At(travel);
                    for(int side=1;side>=-1;side-=2)
                    {
                        var point=entry.Offset(side*35);
                        var yard=new MapPoint(Math.Round(point.X,2),Math.Round(point.Z,2));
                        if(!bounds.Contains(yard)||PlotAt(yard)!=plot||YardAt(yard,2*YardHalf)!=null||
                            !SuitableYard(yard,wet,plot)||map.Towns.DriveCrossesReservation(yard,entry.Point,3.3f)||
                            !LandAccess.ClearDriveway(map,yard,entry.Point,road.Profile.HalfWidth,wet))continue;
                        created=Division(plot,nextId,road,yard);
                        if(created==null)continue;
                        CommitDivision(plot,created);
                        status=$"Farm {created.id} now has its own yard and field.";
                        return true;
                    }
                }
            }
            status="This field needs space for a dry, level yard with independent road access.";
            return false;
        }

        FarmRecord Division(Plot plot,int id,RoadNetwork.Path road,MapPoint home)
        {
            var yard=FarmPlotGeometry.Yard(home);
            if(Clipper.Difference(yard,plot.Paths,FillRule.NonZero).Count!=0||
                FarmPlotGeometry.Overlaps(plot.Paths,FarmPlotGeometry.Yard(plot.Owner.Home)))return null;
            var pieces=FarmPlotGeometry.Parts(ClipType.Difference,plot.Paths,yard);
            if(pieces.Count!=1||!FarmPlotGeometry.HasWorkingWidth(pieces[0]))return null;
            var facing=Direction(home,road.Nearest(home).Point);
            var child=new FarmRecord{id=id,accessRoad=road.Road.id,operatorId=id,
                x=home.X,z=home.Z,heading=Mathf.Atan2(facing.x,facing.y)*Mathf.Rad2Deg,wait=GrowthInterval,
                parcels=new[]{new FarmParcel{id=1,land=plot.Record.land,rowAngle=plot.Record.rowAngle,
                    rings=FarmPlotGeometry.Rings(pieces[0])}}};
            return CanWork(child,plot)?child:null;
        }

        // The same centimetre-scale cut runs on each peer. Only the yard,
        // road and IDs travel over the wire, even for a very detailed parcel.
        internal bool ReceiveDivision(int farmId,int parcelId,int childId,int roadId,MapPoint home)
        {
            if(!farms.TryGetValue(farmId,out var farm)||!farm.byId.TryGetValue(parcelId,out var plot)||
                !Eligible(plot,out _)||childId!=nextId||!InMap(home.X,home.Z)||!plot.Bounds.Contains(home)||
                !map.Roads.Roads.TryGetValue(roadId,out var road)||!PublicAccess(road)||
                Distance(road.Nearest(home).Point,home)>42||YardAt(home,2*YardHalf)!=null)return false;
            var created=Division(plot,childId,road,home);
            if(created==null)return false;
            CommitDivision(plot,created);
            return true;
        }

        void CommitDivision(Plot plot,FarmRecord created)
        {
            Dividing=true;
            try
            {
                ApplyCuts(new[]{new FarmParcelChange{farmId=plot.Owner.Id,removedParcel=plot.Record.id,
                    parcels=Array.Empty<FarmParcel>()}});
                Receive(created);
            }
            finally {Dividing=false;}
        }

        internal bool CanReceiveFarm(FarmRecord record)
        {
            if(!Valid(record,map.ExtentMetres))return false;
            int manager=record.operatorId==0?record.id:record.operatorId;
            if(farms.TryGetValue(record.id,out var current)&&current.OperatorId!=manager)return false;
            return manager==record.id||farms.TryGetValue(manager,out var leader)&&leader.OperatorId==manager;
        }

        internal bool SetOperator(int farmId,int targetId,out string status,bool replicated=false)
        {
            if(!farms.TryGetValue(farmId,out var farm)||!farms.TryGetValue(targetId,out var target)||
                !farms.TryGetValue(target.OperatorId,out var leader)||leader.OperatorId!=leader.Id)
            {status="This farm is unavailable.";return false;}
            bool separate=target==farm;
            if(!separate)
            {
                if(leader.Id==farm.OperatorId)
                {status="These farms already share management.";return false;}
                if(!replicated&&(!Connected(farm,target)||target!=leader&&!Connected(target,leader)))
                {status="Both farms need working fields and access to the same road network.";return false;}
            }

            // An operator leaving a group takes only the selected holding.
            // Pick the same successor on every peer, regardless of load order.
            if(farm.OperatorId==farm.Id)
            {
                int successor=int.MaxValue;
                foreach(var other in farms.Values)
                    if(other!=farm&&other.OperatorId==farm.Id)successor=Math.Min(successor,other.Id);
                if(successor==int.MaxValue&&separate)
                {status="This farm is already independent.";return false;}
                if(successor!=int.MaxValue)
                    foreach(var other in farms.Values)
                        if(other!=farm&&other.OperatorId==farm.Id)other.OperatorId=successor;
            }
            farm.OperatorId=separate?farm.Id:leader.Id;
            status=separate?$"Farm {farmId} is now independent.":$"Farm {farmId} is now managed by Farm {leader.Id}.";
            return true;

            bool Connected(Farm a,Farm b)
            {
                var first=AccessFor(a);
                var second=AccessFor(b);
                return first.Complete&&second.Complete&&SameNetwork(map.Roads.Roads[first.RoadId],map.Roads.Roads[second.RoadId]);
            }
        }
    }
}
