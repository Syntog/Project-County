namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainSession
    {
        public bool TryDivide(int farmId,int parcelId,out string status)
        {
            if(!CanEditHoldings(out status)||
                !map.Farms.TryDivide(farmId,parcelId,WaterCover,out var child,out status))return false;
            PublishHolding(new Message{kind="farm-divided",farmId=farmId,parcelId=parcelId,
                childId=child.id,roadId=child.accessRoad,x=child.x,z=child.z});
            return true;
        }

        public bool SetFarmOperator(int farmId,int operatorId,out string status)
        {
            if(!CanEditHoldings(out status)||!map.Farms.SetOperator(farmId,operatorId,out status))return false;
            PublishHolding(new Message{kind="farm-operator",farmId=farmId,
                operatorId=map.Farms.Farms[farmId].OperatorId});
            return true;
        }

        bool CanEditHoldings(out string status)
        {
            if(IsGuest){status="Only the host can change farm holdings.";return false;}
            if(loadingSave||GeneratingRoads){status="Wait for the map to finish loading.";return false;}
            status=null;
            return true;
        }

        void PublishHolding(Message message)
        {
            RecordAction(message.kind,IsHost?"host-applied":"local-applied",objectId:message.farmId);
            if(!IsHost||ready.Count==0)return;
            byte[] packet=Encode(message);
            foreach(var peer in ready)peer.Send(packet);
        }
    }
}
