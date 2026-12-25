using System;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // A network guest gets a private replica. Never overwrite the local world with a
    // partial snapshot, or save the host's world to one of the guest's local slots.
    County offline;
    bool positioned;
    string lastNetworkStatus;

    bool Network(Order o,string action,Snapshot result)
    {
        if(action is "host" or "join")
        {
            Require(!Session.IsHost&&offline==null,"Disconnect before opening a new session.");
            Require(o.value==0||o.value is >=1 and <=65535&&o.value==Math.Truncate(o.value),"Choose a valid port.");
            bool ephemeral=action=="host"&&UnityEngine.Application.LoopbackProfile!=null;
            int port=o.value==0&&!ephemeral?7777:(int)o.value;
            if(action=="host")
            {
                Session.Host(port);
                Require(Session.IsHost,Session.Status);
            }
            else
            {
                string address=(o.name??"").Trim();
                Require(address.Length is >0 and <=253,"Enter a host name or LAN address.");
                var remote=new County(new TerrainMap(manualRoadsOnly:true),"Shared world")
                    {Span=game.Span,Focus=game.Focus,Yaw=game.Yaw,Pitch=game.Pitch};
                try {remote.Session.Join(address,port);}
                catch {remote.Dispose();throw;}
                Session.SetSimulationSpeed(0);
                offline=game;
                game=remote;
                positioned=false;
            }
            result.status=lastNetworkStatus=Session.Status;
            return true;
        }
        if(action=="disconnect")
        {
            if(offline!=null)ReturnOffline();
            else Session.Stop();
            result.status="Disconnected";
            return true;
        }
        if(offline==null)
        {
            if(action!="sync")return false;
            if(Session.IsHost)Advance(0,0);
            return true;
        }

        Session.Pump();
        if(!Session.IsGuest)
        {
            result.status=Session.Status;
            result.ok=false;
            ReturnOffline();
            return true;
        }
        if(!positioned&&Session.Ready)
        {
            game.Focus=Map.Towns.Towns.TryGetValue(1,out var town)?town.Center:Map.StartingPoint;
            positioned=true;
        }
        game.Seconds=Session.Clock.Seconds;
        if(Session.Status!=lastNetworkStatus)result.status=lastNetworkStatus=Session.Status;
        if(!string.IsNullOrEmpty(game.Message))result.status=game.Message;
        if(action is "tick" or "view" or "sync")return true;
        Require(Session.Ready,"Waiting for the host's world.");
        Require(action is not ("farm" or "save" or "undo" or "redo" or "rural" or "autofarms" or "operator" or "divide"),
            "Only the host can perform this action.");
        if(action is "town" or "road" or "demolish" or "factory" or "plaza" or "grocery" or "tower" or "municipal")
            game.Message="Sent to host";
        return false;
    }

    void ReturnOffline()
    {
        ClearPlan();
        game.Dispose();
        game=offline;
        offline=null;
        positioned=false;
        lastNetworkStatus=lastDetail="";
        inspection=null;
    }
}
