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
            if(Session.IsHost)
            {
                // Polling the network is not a request to pause the host.
                Session.Clock.Restore(game.Seconds,Session.SimulationSpeed);
                Session.Pump();
                Session.PublishSimulationTime(game.Seconds);
                if(UnityEngine.Application.CheckBuild!=null)
                    Require(Session.Status==lastNetworkStatus,Session.Status);
            }
            return true;
        }

        var previous=Map.BaseJurisdictions;
        Session.Pump();
        if(!Session.IsGuest)
        {
            result.status=Session.Status;
            result.ok=false;
            ReturnOffline();
            return true;
        }
        if(!ReferenceEquals(previous,Map.BaseJurisdictions)||!Session.Ready)
        {
            positioned=false;
            inspection=null;
            lastDetail="";
            ClearPlan();
            game.Focus=Map.StartingPoint;
        }
        if(!positioned&&Session.Ready)
        {
            if(IsCrossing())NarrowsCamera(game);
            else game.Focus=Map.Towns.Towns.TryGetValue(1,out var town)?town.Center:Map.StartingPoint;
            positioned=true;
        }
        game.Seconds=Session.Clock.Seconds;
        if(Session.Status!=lastNetworkStatus)result.status=lastNetworkStatus=Session.Status;
        if(!string.IsNullOrEmpty(game.Message))result.status=game.Message;
        if(action is "tick" or "view" or "sync")return true;
        Require(Session.Ready,"Waiting for the host's world.");
        // Guests may inspect the replica or forward a supported order to the host.
        // A new command stays host-only until its multiplayer behavior is defined.
        if(action is "inspect" or "measure" or "area" or "block" or "clearblock" or "preview" or "finishbrush")
            return false;
        Require(action is "town" or "road" or "demolish" or "factory" or "plaza" or "grocery" or "tower" or
            "municipal" or "raise" or "lower" or "flatten" or "smooth" or "water",
            "Only the host can perform this action.");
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
