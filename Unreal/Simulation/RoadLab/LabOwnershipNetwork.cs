using System;
using System.Collections.Generic;
using System.Linq;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    readonly HashSet<int> dirtyTitles=new();
    internal int OwnershipRevision {get;private set;}
    internal const int TitleBatchSize=256;
    internal bool OwnershipChanged=>dirtyTitles.Count!=0;
    internal void ClearTitleUpdates()=>dirtyTitles.Clear();

    void MarkTitle(Holding h)
    {
        dirtyTitles.Add(h.Id);
        OwnershipRevision++;
    }

    // Initial sync sends all opened tiles, ordered by the same stable IDs as
    // saves. A live review sends only new or changed titles. The region clock
    // lets guests reconstruct remote, never-opened land locally on demand.
    internal IEnumerable<OwnershipRecord> TitleUpdates(bool all)
    {
        IEnumerable<int> ids=all?deeds.Keys:dirtyTitles;
        if(!ids.Any())yield return new OwnershipRecord{turn=countyTurn,titles=[]};
        foreach(var batch in ids.Order().Chunk(TitleBatchSize))
            yield return new OwnershipRecord{turn=countyTurn,titles=batch.Select(id=>ExportTitle(deeds[id])).ToArray()};
    }

    internal void ReceiveTitles(OwnershipRecord batch)
    {
        if(batch?.titles==null||batch.titles.Length>TitleBatchSize||batch.turn<countyTurn||
            !ValidOwnership(batch,map.ExtentMetres,delta:true))
            throw new ArgumentException("Invalid regional title update.");
        countyTurn=batch.turn;
        OwnershipRevision++;
        foreach(var saved in batch.titles)
        {
            var h=ReadTitle(saved);
            var key=TileOf(h.Id);
            if(!registry.Tiles.TryGetValue(key,out var tile))registry.Tiles[key]=tile=new();
            int index=h.Id-TitleId(key.i,key.j,0);
            if(index>tile.Count)throw new ArgumentException("Missing regional title.");
            if(index==tile.Count)tile.Add(h);else tile[index]=h;
            // Guests display the host's decisions. Only the authoritative
            // register schedules inheritance on transacted land.
            deeds[h.Id]=h;
        }
    }
}

public sealed partial class TerrainSession
{
    int lastTitleTurn=-1;

    static IEnumerable<byte[]> TitlePackets(OwnershipRecord batch)
    {
        var packet=Encode(new Message{kind="land-titles",ownership=batch});
        if(packet.Length<=MaxPacket){yield return packet;yield break;}
        if(batch.titles.Length<=1)throw new InvalidOperationException("A title exceeds the multiplayer packet size.");
        foreach(var titles in batch.titles.Chunk((batch.titles.Length+1)/2))
            foreach(var part in TitlePackets(new OwnershipRecord{turn=batch.turn,titles=titles}))
                yield return part;
    }

    void SendTitleSnapshot(Peer peer)
    {
        foreach(var batch in map.Towns.TitleUpdates(all:true))
            foreach(var packet in TitlePackets(batch))peer.Send(packet);
        if(ready.Count==1)
        {
            map.Towns.ClearTitleUpdates();
            lastTitleTurn=map.Towns.countyTurn;
        }
    }

    void PublishTitleUpdates()
    {
        var towns=map.Towns;
        if(!IsHost||ready.Count==0){towns.ClearTitleUpdates();return;}
        if(lastTitleTurn==towns.countyTurn&&!towns.OwnershipChanged)return;
        foreach(var batch in towns.TitleUpdates(all:false))
            foreach(var packet in TitlePackets(batch))
                foreach(var peer in ready)peer.Send(packet);
        lastTitleTurn=towns.countyTurn;
        towns.ClearTitleUpdates();
    }
}
