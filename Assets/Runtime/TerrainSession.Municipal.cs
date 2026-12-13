using System;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainSession
    {
        // Claims are attached to the save. The host retains offline access, and
        // returning LAN guests can resume their reviews after a reconnect.
        const string PlayerPreference="MilCaminos.MunicipalPlayer";
        string playerKey,guestId;
        string LocalPlayerKey
        {
            get
            {
                if(playerKey!=null)return playerKey;
                playerKey=PlayerPrefs.GetString(PlayerPreference,"");
                if(Guid.TryParseExact(playerKey,"N",out _))return playerKey;
                playerKey=Guid.NewGuid().ToString("N");
                PlayerPrefs.SetString(PlayerPreference,playerKey);
                PlayerPrefs.Save();
                return playerKey;
            }
        }

        static string OwnerId(string key)
        {
            using var hash=SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(Encoding.ASCII.GetBytes(key)));
        }

        string LocalOwner=>IsGuest?(guestId??=OwnerId(LocalPlayerKey)):"host";
        public bool CanManageCity(TownSimulation.Town town)=>town!=null&&(!IsGuest||Ready)&&
            (!town.Claimed||!IsHost&&!IsGuest||town.policy.owner==LocalOwner);

        public bool ManageCity(int townId,MunicipalAction action,int revision,int mask=0)
        {
            if(!map.Towns.Towns.TryGetValue(townId,out var town)||!CanManageCity(town))
            {TownStatus?.Invoke("This city is unavailable or claimed by another player.",0);return false;}
            var message=new Message{kind="city-review",requestId=townId,municipalAction=action,
                revision=revision,parcelMask=mask};
            if(IsGuest)
            {
                if(town.MunicipalRevision!=revision||host==null)return false;
                SendEdit(message);
                return true;
            }
            bool ok=ApplyCityReview(message,LocalOwner,out string status);
            TownStatus?.Invoke(status,0);
            return ok;
        }

        bool ApplyCityReview(Message message,string player,out string status)
        {
            bool result=map.Towns.ManageCity(message.requestId,message.municipalAction,message.revision,
                message.parcelMask,player,!IsHost&&!IsGuest,WaterCover,out status);
            RecordAction("city."+message.municipalAction,result?"applied":"rejected",objectId:message.requestId);
            return result;
        }

        void PublishMunicipality(TownSimulation.Town town)
        {
            if(!IsHost||ready.Count==0)return;
            byte[] packet=Encode(new Message{kind="city-policy",requestId=town.Id,municipality=town.policy});
            foreach(var peer in ready)peer.Send(packet);
        }
    }
}
