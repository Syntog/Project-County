using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using Stopwatch=System.Diagnostics.Stopwatch;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainSession : IDisposable
    {
        [Serializable] public struct Dab
        {
            public double x,z;
            public float radius,strength,seconds,target;
            public BrushMode mode;
        }

        [Serializable] public sealed class DebugSnapshot
        {
            public string role;
            public bool ready;
            public int playerCount,incomingQueueDepth,protocolVersion;
            public long lastSentTerrainEditId,lastAppliedTerrainEditId;
            public DebugConnection[] connections;
            public DebugAction[] actions;
        }

        [Serializable] public struct DebugConnection
        {
            public int peerNumber,outgoingQueueDepth;
            public double roundTripMilliseconds;
        }

        [Serializable] public struct DebugAction
        {
            public string action,stage;
            public long terrainEditId,utcUnixMilliseconds;
            public int frame,objectId;
            public double applicationMilliseconds,confirmationMilliseconds,x,z;
            public bool hasPosition;
            public Dab brush;
            internal long recordedAt;
        }

        [Serializable] sealed class Message
        {
            public int version,worldRevision;
#if COUNTY_UNREAL
            [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
            public string checkBuild;
#endif
            public string kind;
            public Dab dab;
            public TerrainMap.SavedSample[] samples;
            public WaterFrame[] water;
            public double x,z,simulationSeconds;
            public float volume;
            public int speed;
            public RoadRecord[] roads;
            public RoadRequest road;
            public int roadId;
            public int requestId;
            public int revision,parcelMask;
            public MunicipalAction municipalAction;
            public MunicipalRecord municipality;
            public FarmVertex[] expansionPoints;
            public string playerKey;
            public string roadStatus;
            public JurisdictionMap.Definition jurisdictions;
            public string worldCode;
#if COUNTY_UNREAL
            public bool legacyUnrealSurvey,graniteNarrows;
#endif
            public TownRecord town;
            public TownRecord[] towns;
            public IndustryKind industry;
            public Workplace[] workplaces;
            public int foundingCursor;
            public double foundingWait;
            public int ruralCursor;
            public double ruralWait;
            public bool ruralEnabled;
            public RuralProperty[] rural;
#if COUNTY_ROAD_PLANNER
            [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
            public OwnershipRecord ownership;
#endif
            public int townHomeCount,townHomeOffset;
            public TownHome[] townHomes;
            public TownHome townHome;
            public TownGrowthDecision townDecision;
            public PlannedStreet[] streetPlan;
            public string cityPlan;
            public int cityOffset,cityLength;
            public int[] cityRoads;
            public bool townStalled;
            public FarmRecord farm;
            public FarmRecord[] farms;
            public FarmParcelChange[] parcelChanges;
            public int farmId,parcelId,childId,operatorId;
            public bool automaticFarmsOff,starterRoadsInitialized;
            public string townStatus;
            public long terrainEditId,probeId;
        }

        TownRecord incomingTown;
        StringBuilder incomingPlan;
        int incomingPlanId,incomingPlanLength;
        int expectedTownHomes;
        readonly List<TownHome> incomingTownHomes=new();

        const int MaxPacket=2*1024*1024;
        const int RuralBatchSize=64;
        // Small holdings used to consume a packet per eight farms, exhausting
        // the incoming queue before a guest could install the regional roads.
        // Keep the per-record parcel and total vertex budgets independent.
        const int FarmBatchSize=64;
        const int BatchSize=4096;
        const int DebugHistorySeconds=30;
        const int TerrainEditSequenceBits=22;
        const long TerrainEditSequenceMask=(1L<<TerrainEditSequenceBits)-1;
        const long MaximumTerrainEditId=(1L<<53)-1;
        sealed class Peer : IDisposable
        {
            readonly TcpClient client;
            readonly BlockingCollection<byte[]> outgoing=new(128);
            public readonly int Number;
            public string MunicipalOwner;
            public long PendingProbe,LastProbeReply;
            public double RoundTripMilliseconds=-1;
            public int OutgoingDepth=>outgoing.Count;
            public Peer(TcpClient client,int number) { this.client=client;Number=number;client.NoDelay=true; }
            public void Start(Action<byte[]> received,Action disconnected)
            {
                NetworkStream stream=client.GetStream();
                _=Task.Run(()=>{
                    try
                    {
                        using var reader=new BinaryReader(stream,Encoding.UTF8,true);
                        while(true)
                        {
                            int size=reader.ReadInt32();
                            if(size<1||size>MaxPacket)break;
                            byte[] bytes=reader.ReadBytes(size);
                            if(bytes.Length!=size)break;
                            received(bytes);
                        }
                    }
                    catch(IOException){} catch(ObjectDisposedException){}
                    finally { Dispose();disconnected(); }
                });
                _=Task.Run(()=>{
                    try
                    {
                        using var writer=new BinaryWriter(stream,Encoding.UTF8,true);
                        foreach(byte[] bytes in outgoing.GetConsumingEnumerable())
                        { writer.Write(bytes.Length);writer.Write(bytes);writer.Flush(); }
                    }
                    catch(IOException){Dispose();} catch(ObjectDisposedException){}
                });
            }
            public void Send(byte[] packet)
            {
                try { if(packet.Length>MaxPacket||!outgoing.TryAdd(packet))Dispose(); }
                catch(InvalidOperationException){}
            }
            public void Dispose() { outgoing.CompleteAdding();client.Close(); }
        }

        readonly TerrainMap map;
        readonly WaterWorld water;
        readonly GeneratedRoads generatedRoads;
        readonly Queue<byte[]> deferredRoadMessages=new();
        List<RoadRecord> receivedNetwork;
        int expectedRoadCount;
#if COUNTY_UNREAL
        const int ProtocolVersion=50; // Regional land titles and Road Lab city growth.
#else
        const int ProtocolVersion=48; // Surveyed subdivision lots and permanent parcel assignments.
#endif
        readonly DebugAction[] debugHistory=new DebugAction[4096];
        readonly (long id,long queuedAt)[] pendingTerrainEdits=new (long,long)[512];
        // Keep IDs exact in JSON readers which represent numbers as doubles.
        long nextTerrainEdit=NewTerrainEditPrefix();
        long lastSentTerrainEdit,lastAppliedTerrainEdit,nextDebugProbe;
        int debugWrite,debugCount,nextPeerNumber;
        readonly Dictionary<int,Action<RoadNetwork.Path>> roadRequests=new();
        int nextRoadRequest;
        readonly Dictionary<WaterFlow.TileKey,WaterFrame> waterUpdates=new();
        readonly Queue<WaterFlow.TileKey> waterOrder=new();
        long nextWater;
        readonly ConcurrentQueue<Action> incoming=new();
        readonly List<Peer> peers=new();
        readonly HashSet<Peer> ready=new();
        TcpListener listener;
        TcpClient pending;
        Peer host;
        Peer remoteStroke;
        bool localStroke,loadingSave;
        int generation,worldRevision;
        int localSpeed=1;
        public bool IsHost => listener!=null;
        public bool IsGuest => host!=null||pending!=null;
        public bool Ready { get; private set; }
        public string Status { get; private set; }="Offline";
        public int Players => IsHost?ready.Count+1:0;
        public int Port => listener?.LocalEndpoint is IPEndPoint endpoint?endpoint.Port:0;
        public SimulationClock Clock {get;}
        public int SimulationSpeed=>Clock.Speed;
        internal double LastCityGrowthMilliseconds {get;private set;}
        internal double LastFarmGrowthMilliseconds {get;private set;}
        public bool AutomaticFarmsEnabled=>map.AutomaticFarmsEnabled;
        public bool GeneratingRoads=>generatedRoads.Busy;
        public string GeneratedRoadStatus=>generatedRoads.Status;
        public event Action<string> RoadStatus;
        public event Action<string,int> TownStatus;

        public TerrainSession(TerrainMap map,WaterWorld water=null)
        {
            this.map=map;this.water=water;
            map.Roads.WaterSurface=WaterSurfaceAt;
            if(water!=null)map.Suitability.SurfaceWater=Flooded;
            generatedRoads=new GeneratedRoads(map);
            generatedRoads.Completed+=PublishGeneratedRoads;
            Clock=water?.Clock??new SimulationClock();
            map.Committed+=Publish;
            map.Reloaded+=PublishSnapshot;
            map.Roads.Changed+=PublishRoad;
            map.Roads.Built+=PublishBuiltRoad;
            map.Roads.FarmAccessBuilt+=PublishFarmAccess;
            map.Towns.Changed+=PublishTown;
            map.Towns.StreetPlanChanged+=PublishStreetPlan;
            map.Towns.DevelopmentChanged+=PublishDevelopment;
            map.Towns.RuralAdded+=PublishRural;
            map.Towns.MunicipalityChanged+=PublishMunicipality;
            map.Farms.Changed+=PublishFarm;
            if(water!=null)water.Published+=QueueWater;
        }

        public DebugSnapshot GetDebugSnapshot()
        {
            long now=Stopwatch.GetTimestamp();
            long earliest=now-DebugHistorySeconds*Stopwatch.Frequency;
            var actions=new List<DebugAction>();
            int oldest=(debugWrite-debugCount+debugHistory.Length)%debugHistory.Length;
            for(int i=0;i<debugCount;i++)
            {
                var action=debugHistory[(oldest+i)%debugHistory.Length];
                if(action.recordedAt>=earliest)actions.Add(action);
            }
            var connections=new List<DebugConnection>();
            if(host!=null)connections.Add(Describe(host));
            foreach(Peer peer in ready)connections.Add(Describe(peer));
            return new DebugSnapshot{
                role=IsHost?"host":IsGuest?"guest":"offline",ready=IsHost||Ready,playerCount=IsGuest?0:Math.Max(1,Players),
                protocolVersion=ProtocolVersion,incomingQueueDepth=incoming.Count,lastSentTerrainEditId=lastSentTerrainEdit,
                lastAppliedTerrainEditId=lastAppliedTerrainEdit,connections=connections.ToArray(),actions=actions.ToArray()
            };

            DebugConnection Describe(Peer peer)=>new(){peerNumber=peer.Number,outgoingQueueDepth=peer.OutgoingDepth,
                roundTripMilliseconds=now-peer.LastProbeReply<=15*Stopwatch.Frequency?peer.RoundTripMilliseconds:-1};
        }

        public void RecordDebugAction(string action)=>RecordAction(action,"local");

        void RecordAction(string action,string stage,MapPoint? position=null,int objectId=0,
            long editId=0,double milliseconds=0,double confirmation=-1,Dab brush=default)
        {
            bool located=position.HasValue&&double.IsFinite(position.Value.X)&&double.IsFinite(position.Value.Z);
            debugHistory[debugWrite]=new DebugAction{action=action,stage=stage,objectId=objectId,
                terrainEditId=editId,applicationMilliseconds=milliseconds,confirmationMilliseconds=confirmation,hasPosition=located,
                x=located?position.Value.X:0,z=located?position.Value.Z:0,brush=brush,
                frame=Time.frameCount,utcUnixMilliseconds=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                recordedAt=Stopwatch.GetTimestamp()};
            debugWrite=(debugWrite+1)%debugHistory.Length;
            if(debugCount<debugHistory.Length)debugCount++;
        }

        static double ElapsedMilliseconds(long start,long end)=>(end-start)*1000.0/Stopwatch.Frequency;

        public void Host(int port)
        {
            Stop();
            try
            {
#if COUNTY_UNREAL
                var address=UnityEngine.Application.CheckAddress??
                    (UnityEngine.Application.LoopbackProfile==null?IPAddress.Any:IPAddress.Loopback);
                listener=new TcpListener(address,port);
#else
                listener=new TcpListener(IPAddress.Any,port);
#endif
                listener.Start(8);
                var socket=listener;
                int run=generation;
                Status="Hosting on port "+Port;
                RecordAction("multiplayer.host", "started");
                _=Task.Run(async()=>{
                    try
                    {
                        while(true)
                        {
                            TcpClient client=await socket.AcceptTcpClientAsync();
#if COUNTY_UNREAL
                            if(UnityEngine.Application.CheckAddress!=null&&
                                (client.Client.RemoteEndPoint is not IPEndPoint remote||
                                !(IPAddress.IsLoopback(remote.Address)||UnityEngine.Application.PrivateAddress(remote.Address))))
                            {client.Close();continue;}
#endif
                            incoming.Enqueue(()=>{
                                if(run!=generation||peers.Count>=7){client.Close();return;}
#if COUNTY_UNREAL
                                if(UnityEngine.Application.CheckAddress!=null&&peers.Count>0){client.Close();return;}
#endif
                                var peer=new Peer(client,++nextPeerNumber);
                                peers.Add(peer);
                                Start(peer,run);
                            });
                        }
                    }
                    catch(SocketException){} catch(ObjectDisposedException){}
                });
            }
            catch(SocketException error){ Stop();Status=error.Message;RecordAction("multiplayer.host","failed"); }
        }

        public void Join(string address,int port)
        {
#if COUNTY_UNREAL
            if(UnityEngine.Application.LoopbackProfile!=null&&
                address!=(UnityEngine.Application.CheckAddress??IPAddress.Loopback).ToString())
                throw new ArgumentException("The session address does not match this check.");
#endif
            Stop();
            generatedRoads.Cancel();
            int run=generation;
            var client=new TcpClient();
            pending=client;
            Status="Connecting…";
            RecordAction("multiplayer.join","started");
            _=Task.Run(async()=>{
                try
                {
                    Task connecting=client.ConnectAsync(address,port);
                    if(await Task.WhenAny(connecting,Task.Delay(6500))!=connecting)throw new IOException("Connection timed out");
                    await connecting;
                    incoming.Enqueue(()=>{
                        if(run!=generation){client.Close();return;}
                        pending=null;
                        host=new Peer(client,++nextPeerNumber);
                        Start(host,run);
                        host.Send(Encode(new Message{kind="hello",playerKey=LocalPlayerKey}));
                        Status="Receiving host terrain…";
                    });
                }
                catch(Exception error) when (error is SocketException || error is IOException || error is ObjectDisposedException || error is ArgumentException)
                {
                    client.Close();
                    incoming.Enqueue(()=>{if(run==generation){pending=null;water?.SetAuthority(true);Status=error.Message;
                        RecordAction("multiplayer.join","failed");}});
                }
            });
        }

        void Start(Peer peer,int run)
        {
            peer.Start(bytes=>{
                if(incoming.Count>=256){peer.Dispose();return;}
                incoming.Enqueue(()=>{if(run==generation) Receive(peer,bytes);});
            },()=>incoming.Enqueue(()=>{
                if(run!=generation)return;
                if(peer==remoteStroke)CloseStroke();
                peers.Remove(peer);ready.Remove(peer);
                RecordAction("multiplayer.connection","closed",objectId:peer.Number);
                if(IsHost&&water!=null)water.PublishFrames=ready.Count>0;
                if(peer==host)
                {
                    generatedRoads.Cancel();deferredRoadMessages.Clear();receivedNetwork=null;incomingTown=null;incomingPlan=null;
                    host=null;Ready=false;
                    FailRoadRequests();
                    ApplySimulationSpeed(localSpeed);
                    water?.SetAuthority(true);
                    if(Status!="Both players need the same game version.")Status="Disconnected from host";
                }
            }));
        }

        static byte[] Encode(Message message)
        {
            message.version=ProtocolVersion;
#if COUNTY_UNREAL
            if(UnityEngine.Application.CheckBuild!=null)
            {
                // Reject test peers in the live game before any game action.
                message.version=-ProtocolVersion;
                if(message.kind is "hello" or "reset")message.checkBuild=UnityEngine.Application.CheckBuild;
            }
#endif
            return Encoding.UTF8.GetBytes(JsonUtility.ToJson(message));
        }

        static RuralState ReadRuralProgress(Message message)
        {
            // The properties follow their roads in bounded packets.
            var state=new RuralState{properties=Array.Empty<RuralProperty>(),cursor=message.ruralCursor,
                wait=message.ruralWait,enabled=message.ruralEnabled};
            if(!TownSimulation.ValidRural(state))throw new ArgumentException("Invalid rural progress.");
            return state;
        }

        void Receive(Peer peer,byte[] packet)
        {
            try
            {
                var message=JsonUtility.FromJson<Message>(Encoding.UTF8.GetString(packet));
#if COUNTY_UNREAL
                string checkBuild=UnityEngine.Application.CheckBuild;
                if(message==null||message.version!=(checkBuild==null?ProtocolVersion:-ProtocolVersion)||
                    (message.kind is "hello" or "reset")&&message.checkBuild!=checkBuild)
#else
                if(message==null||message.version!=ProtocolVersion)
#endif
                {
                    if(peer==host)Status="Both players need the same game version.";
#if COUNTY_UNREAL
                    else if(checkBuild!=null)Status="Use the multiplayer check from the same game build on both PCs.";
#endif
                    peer.Dispose();return;
                }
                if(message.kind is "debug-ping" or "debug-pong")
                {
                    if(ready.Contains(peer)||(peer==host&&Ready))ReceiveDebugProbe(peer,message);
                    return;
                }
                if(IsHost)
                {
                    // A guest may still be editing the previous map while the reset travels to them.
                    if(message.kind!="hello"&&message.worldRevision!=worldRevision)return;
                    if(message.kind=="hello"&&ready.Add(peer))
                    {
                        if(!Guid.TryParseExact(message.playerKey,"N",out _)){peer.Dispose();return;}
                        peer.MunicipalOwner=OwnerId(message.playerKey);
                        RecordAction("multiplayer.connection","joined",objectId:peer.Number);
                        if(water!=null)water.PublishFrames=true;
                        Snapshot(peer);
                        nextDebugProbe=0;
                    }
                    else if(message.kind=="pour"&&SimulationSpeed>0&&ready.Contains(peer))
                    {
                        water?.Pour(message.x,message.z,message.volume);
                        RecordAction("water.pour","host-queued",new MapPoint(message.x,message.z));
                    }
                    else if(message.kind=="city-review"&&ready.Contains(peer))
                    {
                        ApplyCityReview(message,peer.MunicipalOwner,out string result);
                        peer.Send(Encode(new Message{kind="town-status",townStatus=result}));
                    }
                    else if(message.kind=="town-place"&&ready.Contains(peer))
                    {
#if COUNTY_ROAD_PLANNER
                        peer.Send(Encode(new Message{kind="town-status",townStatus="Only the host can place cities."}));
#else
                        bool built=PlaceTownHere(new MapPoint(message.x,message.z),out var town,out string error);
                        RecordAction("town.place",built?"host-applied":"rejected",new MapPoint(message.x,message.z),built?town.Id:0);
                        peer.Send(Encode(new Message{kind="town-status",townStatus=built?town.Name+" founded":error,
                            requestId=built?town.Id:0}));
#endif
                    }
                    else if(message.kind=="industry-place"&&ready.Contains(peer))
                    {
                        PlaceIndustryHere(new MapPoint(message.x,message.z),message.industry,out string status);
                        peer.Send(Encode(new Message{kind="town-status",townStatus=status}));
                    }
                    else if(message.kind=="road-build"&&ready.Contains(peer))
                    {
                        bool built=map.Roads.Build(map,message.road,WaterCover,out string error,out int id);
                        RecordAction("road.build",built?"host-applied":"rejected",new MapPoint(message.road.x1,message.road.z1),id);
                        peer.Send(Encode(new Message{kind="road-status",roadStatus=built?"Road built":error,
                            roadId=id,requestId=message.requestId}));
                    }
                    else if(message.kind=="road-remove"&&ready.Contains(peer))
                    {
                        bool protectedAccess=map.Towns.RequiresRoad(message.roadId);
                        bool removed=!protectedAccess&&map.Roads.Remove(message.roadId);
                        RecordAction("road.remove",removed?"host-applied":"rejected",objectId:message.roadId);
                        peer.Send(Encode(new Message{kind="road-status",roadStatus=removed?"Segment removed":protectedAccess?"Properties need this road for access.":"Segment already removed"}));
                    }
                    else if(message.kind=="end"&&remoteStroke==peer)CloseStroke();
                    else if(message.kind=="dab"&&ready.Contains(peer)&&Valid(message.dab))
                    {
                        if(remoteStroke!=peer)
                        {
                            CloseStroke();map.BeginStroke();remoteStroke=peer;
                        }
                        long editId=message.terrainEditId is >0 and <=MaximumTerrainEditId
                            ? message.terrainEditId:NextTerrainEditId();
                        ApplyDab(message.dab,editId);
                    }
                    return;
                }
                if(peer!=host)return;
                if(generatedRoads.Busy&&message.kind is ("road-add" or "road-built" or "road-remove" or
                    "farm-founded" or "farm-divided" or "farm-operator" or "road-status" or "road-network-begin" or "road-network-chunk" or "road-network-end"
                    or "ready" or "farms" or "farm-parcels" or "workplaces" or "rural" or "rural-progress"
                    or "town" or "town-batch" or "town-start" or "town-homes" or "town-growth" or "street-plan" or "city-policy" or "city-design"))
                {
                    if(deferredRoadMessages.Count>=1024)throw new ArgumentException("Too many queued road updates.");
                    deferredRoadMessages.Enqueue(packet);
                    return;
                }
                if(message.kind=="reset")
                {
                    if(!ValidSpeed(message.speed))throw new ArgumentException("Invalid simulation speed.");
                    if(!TerrainMap.ValidFounding(message.foundingCursor,message.foundingWait))
                        throw new ArgumentException("Invalid settlement progress.");
                    var rural=ReadRuralProgress(message);
#if COUNTY_UNREAL
                    var world=map.ResolveWorld(message.worldCode,message.legacyUnrealSurvey);
#else
                    var world=map.ResolveWorld(message.worldCode);
#endif
                    var jurisdictions=world?.Counties??new JurisdictionMap(message.jurisdictions);
                    worldRevision=message.worldRevision;
                    Clock.Restore(message.simulationSeconds,message.speed);
                    Ready=false;FailRoadRequests();water?.SetAuthority(false);
                    generatedRoads.Cancel();deferredRoadMessages.Clear();receivedNetwork=null;incomingTown=null;incomingPlan=null;
                    map.ReplaceRemote(jurisdictions,message.automaticFarmsOff,message.starterRoadsInitialized,world,
                        message.simulationSeconds,message.foundingCursor,message.foundingWait,rural);
#if COUNTY_UNREAL
                    map.GraniteNarrows=world==null&&message.graniteNarrows;
#endif
                    water?.Replace(null);
                    RecordAction("map.snapshot","received");
                }
                else if(message.kind=="patch"&&message.samples!=null)map.ApplyRemote(message.samples);
#if COUNTY_ROAD_PLANNER
                else if(message.kind=="land-titles")map.Towns.ReceiveTitles(message.ownership);
#endif
                else if(message.kind=="water-reset")water?.Replace(null);
#if COUNTY_UNREAL
                // Unreal advances the model by explicit game-time deltas. Speed
                // alone does not account for a stalled renderer or a long tick.
                else if(message.kind=="county-clock"&&ValidSpeed(message.speed)&&
                    double.IsFinite(message.simulationSeconds)&&message.simulationSeconds>=0)
                    Clock.Restore(message.simulationSeconds,message.speed);
#endif
                else if(message.kind=="speed"&&ValidSpeed(message.speed))
                {
                    ApplySimulationSpeed(message.speed);
                    RecordAction("simulation.speed","guest-applied",objectId:message.speed);
                }
                else if(message.kind=="automatic-farms")
                    map.AutomaticFarmsEnabled=!message.automaticFarmsOff;
                else if(message.kind=="rural-progress")map.Towns.ReceiveRuralProgress(ReadRuralProgress(message));
                else if(message.kind=="road-network-begin")
                {
                    if(receivedNetwork!=null||message.roadId is <0 or >50000)
                        throw new ArgumentException("Invalid road network transfer.");
                    receivedNetwork=new List<RoadRecord>(message.roadId);
                    expectedRoadCount=message.roadId;
                }
                else if(message.kind=="road-network-chunk")
                {
                    if(receivedNetwork==null||message.roads is not {Length:>=1 and <=256}||
                        receivedNetwork.Count+message.roads.Length>expectedRoadCount)
                        throw new ArgumentException("Invalid road network chunk.");
                    receivedNetwork.AddRange(message.roads);
                }
                else if(message.kind=="road-network-end")
                {
                    if(receivedNetwork==null||receivedNetwork.Count!=expectedRoadCount)
                        throw new ArgumentException("Incomplete road network.");
                    generatedRoads.ApplyRemote(receivedNetwork.ToArray());
                    receivedNetwork=null;
                }
                else if(message.kind=="road-add"&&message.roads!=null&&message.roads.Length<=128)
                {
                    foreach(RoadRecord road in message.roads)
                        if(!map.Roads.Add(road))throw new ArgumentException("Invalid road update.");
                }
                else if(message.kind=="road-built"&&message.roads is {Length:1})
                {
                    if(!map.Farms.CanReceiveCuts(message.parcelChanges)||!map.Roads.Add(message.roads[0]))
                        throw new ArgumentException("Invalid road and farm change.");
                    map.Farms.ApplyCuts(message.parcelChanges);
                }
                else if(message.kind=="road-remove")map.Roads.Remove(message.roadId);
                else if(message.kind=="farm-founded")
                {
                    if(message.roads is not {Length:>=1 and <=RoadNetwork.MaxFarmAccessLegs}||
                        !map.Roads.ReceiveFarmAccess(map,message.roads,message.farm))
                        throw new ArgumentException("Invalid farm access update.");
                }
                else if(message.kind=="workplaces")
                {
                    if(message.workplaces is not {Length:>0 and <=16})throw new ArgumentException("Invalid workplace update.");
                    foreach(var item in message.workplaces)map.Towns.AddWorkplace(item);
                }
                else if(message.kind=="rural")
                {
                    if(message.rural is not {Length:>0 and <=RuralBatchSize})throw new ArgumentException("Invalid rural update.");
                    foreach(var property in message.rural)
                        if(!map.Towns.ReceiveRural(property))throw new ArgumentException("Invalid rural property.");
                }
                else if(message.kind=="town")map.Towns.Receive(message.town);
                else if(message.kind=="city-policy")map.Towns.ReceiveMunicipality(message.requestId,message.municipality);
                else if(message.kind=="town-growth")
                    map.Towns.ReceiveGrowth(message.townDecision,message.townHome,message.townStalled);
                else if(message.kind=="street-plan")map.Towns.ReceiveStreetPlan(message.requestId,message.streetPlan);
                else if(message.kind=="city-design")ReceiveDevelopment(message);
                else if(message.kind=="town-start")
                {
                    if(incomingTown!=null||message.town==null||
                        message.townHomeCount<(message.town.municipality?.manualDemand==true?0:message.town.automatic?1:3))
                        throw new ArgumentException("Invalid city snapshot.");
                    incomingTown=message.town;
                    // Allocate only for received properties, never for a peer-supplied total.
                    expectedTownHomes=message.townHomeCount;
                    incomingTownHomes.Clear();
                }
                else if(message.kind=="town-homes")
                {
                    if(incomingTown==null||message.townHomeOffset!=incomingTownHomes.Count||
                        message.townHomes is not {Length:>0}||
                        message.townHomes.Length>expectedTownHomes-incomingTownHomes.Count)
                        throw new ArgumentException("Invalid property snapshot.");
                    incomingTownHomes.AddRange(message.townHomes);
                    if(incomingTownHomes.Count==expectedTownHomes)
                    {
                        incomingTown.homes=incomingTownHomes.ToArray();
                        incomingTownHomes.Clear();
                        map.Towns.Receive(incomingTown);
                        incomingTown=null;
                    }
                }
                else if(message.kind=="town-batch"&&message.towns!=null&&message.towns.Length<=8)
                {
                    foreach(var town in message.towns)map.Towns.Receive(town);
                }
                else if(message.kind=="farms"&&message.farms!=null&&message.farms.Length<=FarmBatchSize)
                {
                    foreach(var farm in message.farms)
                    {
                        if(farm?.parcels is not {Length:<=8}||!map.Farms.CanReceiveFarm(farm))
                            throw new ArgumentException("Invalid farm record or operator.");
                        map.Farms.Receive(farm);
                    }
                }
                else if(message.kind=="farm-divided")
                {
                    if(!map.Farms.ReceiveDivision(message.farmId,message.parcelId,message.childId,message.roadId,
                        new MapPoint(message.x,message.z)))throw new ArgumentException("Invalid farm division.");
                    RecordAction(message.kind,"guest-applied",objectId:message.farmId);
                }
                else if(message.kind=="farm-operator")
                {
                    if(!map.Farms.SetOperator(message.farmId,message.operatorId,out _,true))
                        throw new ArgumentException("Invalid farm operator.");
                    RecordAction(message.kind,"guest-applied",objectId:message.farmId);
                }
                else if(message.kind=="farm-parcels")
                {
                    if(!map.Farms.CanReceiveCuts(message.parcelChanges))throw new ArgumentException("Invalid farm change.");
                    map.Farms.ApplyCuts(message.parcelChanges);
                }
                else if(message.kind=="town-status"&&message.townStatus?.Length<=160)
                    TownStatus?.Invoke(message.townStatus,message.requestId);
                else if(message.kind=="road-status")
                {
                    if(message.roadStatus?.Length<=160)RoadStatus?.Invoke(message.roadStatus);
                    if(roadRequests.Remove(message.requestId,out var completed))
                    {
                        map.Roads.Roads.TryGetValue(message.roadId,out var path);
                        completed(path);
                    }
                }
                else if(message.kind=="water"&&message.water!=null&&message.water.Length<=24)
                {
                    foreach(WaterFrame frame in message.water)water?.Receive(frame);
                }
                else if(message.kind=="dab"&&Ready&&Valid(message.dab))
                {
                    Dab d=message.dab;
                    var point=new MapPoint(d.x,d.z);
                    long began=Stopwatch.GetTimestamp();
                    map.ReplayDab(point,d.radius,d.strength,d.seconds,d.mode,d.target);
                    long ended=Stopwatch.GetTimestamp();
                    lastAppliedTerrainEdit=message.terrainEditId;
                    int slot=(int)(message.terrainEditId&(pendingTerrainEdits.Length-1));
                    var pendingEdit=pendingTerrainEdits[slot];
                    double confirmation=-1;
                    if(pendingEdit.id>0&&pendingEdit.id==message.terrainEditId)
                    {
                        confirmation=ElapsedMilliseconds(pendingEdit.queuedAt,ended);
                        pendingTerrainEdits[slot]=default;
                    }
                    RecordAction("terrain.dab","guest-applied",point,editId:message.terrainEditId,
                        milliseconds:ElapsedMilliseconds(began,ended),confirmation:confirmation,brush:d);
                }
                else if(message.kind=="ready")
                {
                    map.Towns.RefreshEconomy();
                    Ready=true;Status="Connected to host";nextDebugProbe=0;
                    RecordAction("multiplayer.connection","ready",objectId:peer.Number);
                }
            }
            catch(ArgumentException){peer.Dispose();}
        }

        void ReceiveDebugProbe(Peer peer,Message message)
        {
            if(message.kind=="debug-ping")
            {
                peer.Send(Encode(new Message{kind="debug-pong",probeId=message.probeId}));
                return;
            }
            if(peer.PendingProbe==0||message.probeId!=peer.PendingProbe)return;
            peer.LastProbeReply=Stopwatch.GetTimestamp();
            peer.RoundTripMilliseconds=ElapsedMilliseconds(peer.PendingProbe,peer.LastProbeReply);
            peer.PendingProbe=0;
        }

        void SendDebugProbes(long now)
        {
            if(now<nextDebugProbe||(ready.Count==0&&(!Ready||host==null)))return;
            now=Stopwatch.GetTimestamp();
            nextDebugProbe=now+5*Stopwatch.Frequency;
            byte[] packet=Encode(new Message{kind="debug-ping",probeId=now});
            if(host!=null&&Ready)Probe(host);
            foreach(Peer peer in ready)Probe(peer);

            void Probe(Peer peer){peer.PendingProbe=now;peer.Send(packet);}
        }

        long NextTerrainEditId()
        {
            nextTerrainEdit++;
            if((nextTerrainEdit&TerrainEditSequenceMask)==0)nextTerrainEdit=NewTerrainEditPrefix()+1;
            return nextTerrainEdit;
        }

        static long NewTerrainEditPrefix()=>(long)(BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(),0)&0x7fffffff)
            <<TerrainEditSequenceBits;

        bool Valid(Dab dab) =>
            double.IsFinite(dab.x)&&double.IsFinite(dab.z)&&dab.x>=0&&dab.z>=0&&
            dab.x<=map.ExtentMetres&&dab.z<=map.ExtentMetres&&
            float.IsFinite(dab.radius)&&dab.radius>=24&&dab.radius<=1600&&
            float.IsFinite(dab.strength)&&dab.strength>=0&&dab.strength<=1&&
            float.IsFinite(dab.seconds)&&dab.seconds>0&&dab.seconds<=.16f&&
            float.IsFinite(dab.target)&&dab.target>=TerrainMap.MinHeight&&dab.target<=TerrainMap.MaxHeight&&
            (int)dab.mode>=0&&(int)dab.mode<=3;

        void SendEdit(Message edit)
        {
            edit.worldRevision=worldRevision;
            host?.Send(Encode(edit));
        }

        public void Sculpt(Dab dab)
        {
            if(IsGuest)
            {
                if(Ready&&host!=null)
                {
                    long editId=NextTerrainEditId();
                    pendingTerrainEdits[(int)(editId&(pendingTerrainEdits.Length-1))]=(editId,Stopwatch.GetTimestamp());
                    SendEdit(new Message{kind="dab",dab=dab,terrainEditId=editId});
                    lastSentTerrainEdit=editId;
                    RecordAction("terrain.dab","queued-to-host",new MapPoint(dab.x,dab.z),editId:editId,brush:dab);
                }
                return;
            }
            if(!localStroke)
            {
                CloseStroke();map.BeginStroke();localStroke=true;
            }
            ApplyDab(dab,NextTerrainEditId());
        }

        void ApplyDab(Dab dab,long editId)
        {
            var point=new MapPoint(dab.x,dab.z);
            long began=Stopwatch.GetTimestamp();
            map.Dab(point,dab.radius,dab.strength,dab.seconds,dab.mode,dab.target);
            long ended=Stopwatch.GetTimestamp();
            lastAppliedTerrainEdit=editId;
            RecordAction("terrain.dab",IsHost?"host-applied":"local-applied",point,editId:editId,
                milliseconds:ElapsedMilliseconds(began,ended),brush:dab);
            if(ready.Count==0)return;
            byte[] packet=Encode(new Message{kind="dab",dab=dab,terrainEditId=editId});
            foreach(Peer peer in ready)peer.Send(packet);
            lastSentTerrainEdit=editId;
            RecordAction("terrain.dab","queued-to-guests",point,editId:editId);
        }

        public void FinishSculpt()
        {
            if(IsGuest)
            {
                if(Ready)SendEdit(new Message{kind="end"});
            }
            else if(localStroke)CloseStroke();
        }

        public void Pour(MapPoint point,float cubicMeters)
        {
            if(SimulationSpeed==0)return;
            if(IsGuest)
            {
                if(Ready&&host!=null)
                {
                    SendEdit(new Message{kind="pour",x=point.X,z=point.Z,volume=cubicMeters});
                    RecordAction("water.pour","queued-to-host",point);
                }
            }
            else
            {
                water?.Pour(point.X,point.Z,cubicMeters);
                RecordAction("water.pour",IsHost?"host-queued":"local-queued",point);
            }
        }

        public RoadNetwork.Blueprint PreviewRoad(RoadRequest request)
        {
            var blueprint=map.Roads.Plan(map,request,WaterCover);
            if(!blueprint.CanBuild)return blueprint;
            if(map.Towns.BlocksRoad(blueprint.Path))
                return new RoadNetwork.Blueprint(blueprint.Path,"This road would cross an occupied property.");
            if(map.Farms.BlocksRoad(blueprint.Path))
                return new RoadNetwork.Blueprint(blueprint.Path,"This road would cross a farmhouse.");
            return blueprint;
        }

        public bool PlaceTown(MapPoint point)
        {
            if(IsGuest)
            {
                if(!Ready||host==null)return false;
#if COUNTY_ROAD_PLANNER
                return false;
#else
                SendEdit(new Message{kind="town-place",x=point.X,z=point.Z});
                RecordAction("town.place","queued-to-host",point);
                return true;
#endif
            }
            bool built=PlaceTownHere(point,out var town,out string error);
            RecordAction("town.place",built?(IsHost?"host-applied":"local-applied"):"rejected",point,built?town.Id:0);
            TownStatus?.Invoke(built?town.Name+" founded":error,built?town.Id:0);
            return built;
        }

        bool PlaceTownHere(MapPoint point,out TownSimulation.Town town,out string error)
        {
            CloseStroke();
#if COUNTY_ROAD_PLANNER
            try
            {
                map.Towns.PlacePlannedCity(point,0,Clock.Seconds,WaterCover);
                town=map.Towns.At(point);
                error=null;
                return true;
            }
            catch(InvalidOperationException e){town=null;error=e.Message;return false;}
#else
            return map.Towns.TryPlace(point,Clock.Seconds,WaterCover,out town,out error);
#endif
        }

        public bool CanPlaceTownOn(MapPoint point)=>!WaterCover(point)&&map.GroundHeight(point)>WaterFlow.SeaLevel+.12f;

        public bool PreviewIndustry(MapPoint point,IndustryKind kind,out TownHome site,out string error)=>
            map.Towns.PreviewIndustry(point,kind,WaterCover,out site,out error);

        public bool PlaceIndustry(MapPoint point,IndustryKind kind)
        {
            if(IsGuest)
            {
                if(!Ready||host==null)return false;
                SendEdit(new Message{kind="industry-place",x=point.X,z=point.Z,industry=kind});
                RecordAction("industry.place","queued-to-host",point);
                return true;
            }
            bool built=PlaceIndustryHere(point,kind,out string status);
            TownStatus?.Invoke(status,0);
            return built;
        }

        bool PlaceIndustryHere(MapPoint point,IndustryKind kind,out string status)
        {
            CloseStroke();
            if(!PreviewIndustry(point,kind,out var site,out status))return false;
            var workplace=new Workplace{kind=kind,site=site};
            map.Towns.AddWorkplace(workplace);
            RecordAction("industry.place",IsHost?"host-applied":"local-applied",site.Point);
            if(IsHost&&ready.Count>0)
            {
                var update=Encode(new Message{kind="workplaces",workplaces=new[]{workplace}});
                foreach(var peer in ready)peer.Send(update);
            }
            status=kind switch
            {
                IndustryKind.OneWorldTradeCenter=>"One World Trade Center placed",
                IndustryKind.Grocery=>"Grocery store opened",
                IndustryKind.Plaza=>"Food processing campus opened",
                _=>"Food processor opened"
            };
            return true;
        }

        // A survey can finish before its housing review. Replicate it even if
        // the player pauses or edits the terrain before the next house goes up.
        void PublishStreetPlan(TownSimulation.Town town)
        {
            if(loadingSave||!IsHost||ready.Count==0)return;
            byte[] packet=Encode(new Message{kind="street-plan",requestId=town.Id,streetPlan=town.plans});
            foreach(Peer peer in ready)peer.Send(packet);
        }

        // Road records precede this message. Keep large master plans separate
        // from the ordinary growth event, including when a guest joins midway.
        static IEnumerable<byte[]> DevelopmentPackets(int id,CityDevelopment plan,int[] roads)
        {
            string json=JsonUtility.ToJson(plan);
            const int part=256*1024;
            for(int offset=0;offset<json.Length;offset+=part)
            {
                int size=Math.Min(part,json.Length-offset);
                var chunk=new Message{kind="city-design",requestId=id,cityOffset=offset,cityLength=json.Length,
                    cityPlan=json.Substring(offset,size),cityRoads=offset+size==json.Length?roads:null};
                yield return Encode(chunk);
            }
        }

        void PublishDevelopment(TownSimulation.Town town,int[] roads)
        {
            if(loadingSave||!IsHost||ready.Count==0)return;
            foreach(var packet in DevelopmentPackets(town.Id,town.Development,roads))
                foreach(Peer peer in ready)peer.Send(packet);
        }

        void ReceiveDevelopment(Message message)
        {
            if(message.requestId<=0||message.cityLength is <1 or >134217728||string.IsNullOrEmpty(message.cityPlan)||
                message.cityOffset!=(incomingPlan?.Length??0)||message.cityPlan.Length>message.cityLength-message.cityOffset||
                incomingPlan!=null&&(incomingPlanId!=message.requestId||incomingPlanLength!=message.cityLength))
                throw new ArgumentException("Invalid city plan chunk.");
            incomingPlanId=message.requestId;
            incomingPlanLength=message.cityLength;
            incomingPlan??=new StringBuilder();
            incomingPlan.Append(message.cityPlan);
            if(incomingPlan.Length<message.cityLength)return;
            var plan=JsonUtility.FromJson<CityDevelopment>(incomingPlan.ToString());
            incomingPlan=null;
            map.Towns.ReceiveDevelopment(message.requestId,plan,message.cityRoads);
        }

        void PublishTown(TownSimulation.Town town)
        {
            if(!IsHost||ready.Count==0)return;
            if(town.Development.roadsFirst)
            {
                // A single review can open several streets and sell more than
                // one title. The ordinary one-house message cannot represent it.
                var snapshot=map.Towns.Export(town,includePlanner:false);
                foreach(Peer peer in ready)SendTownSnapshot(peer,snapshot);
                return;
            }
            var decision=town.LastDecision;
            var message=new Message{kind="town-growth",townDecision=decision,townStalled=town.Stalled};
            if(decision.review==0)
                message=new Message{kind="town",town=map.Towns.Export(town)};
            else if(decision.action=="Built home")message.townHome=town.Homes[decision.homeIndex];
            else if(decision.action=="Added density")message.townHome=new TownHome{type=town.Homes[decision.homeIndex].type};
            byte[] update=Encode(message);
            foreach(Peer peer in ready)peer.Send(update);
        }

        void PublishRural(RuralProperty property)
        {
            if(loadingSave||!IsHost||ready.Count==0)return;
            byte[] packet=Encode(new Message{kind="rural",rural=new[]{property}});
            foreach(Peer peer in ready)peer.Send(packet);
        }

        void PublishFarm(FarmSimulation.Farm farm,FarmParcel[] added)
        {
            // Restored farms are sent in batches with the complete map snapshot.
            if(loadingSave||map.Farms.Dividing||added==null||added.Length==0)return;
            RecordAction(added.Length==2?"farm.founded":"farm.expanded",
                IsHost?"host-applied":IsGuest?"guest-applied":"local-applied",farm.Home,farm.Id);
            if(!IsHost||ready.Count==0||map.Roads.PublishingFarmAccess)return;
            byte[] update=Encode(new Message{kind="farms",farms=new[]{map.Farms.Export(farm,added)}});
            foreach(Peer peer in ready)peer.Send(update);
        }

        internal bool WaterCover(MapPoint point)=>float.IsFinite(WaterSurfaceAt(point));
        float WaterSurfaceAt(MapPoint point)=>WaterSurfaceAt(point,true);
        // Site surveys already check natural rivers. Only sample simulated water here.
        bool Flooded(MapPoint point)=>float.IsFinite(WaterSurfaceAt(point,false));
        float WaterSurfaceAt(MapPoint point,bool includeNatural)=>SurfaceAt(map,water?.Surfaces,point,includeNatural);
        internal static float SurfaceAt(TerrainMap map,IReadOnlyDictionary<WaterFlow.TileKey,WaterWorld.Surface> surfaces,
            MapPoint point,bool includeNatural)
        {
            var key=WaterWorld.TileAt(point.X,point.Z,map.SampleCount/WaterFlow.Side);
            if(surfaces!=null&&surfaces.TryGetValue(key,out var surface)&&surface.Depth!=null)
            {
                int x=(int)(point.X/TerrainMap.Spacing)-key.X*WaterFlow.Side;
                int z=(int)(point.Z/TerrainMap.Spacing)-key.Z*WaterFlow.Side;
                if(x>=0&&z>=0&&x<WaterFlow.Side&&z<WaterFlow.Side)
                {
                    int i=z*WaterFlow.Side+x;
                    float top=surface.Bed[i]+surface.Depth[i];
                    return surface.Depth[i]>.10f&&top>map.GroundHeight(point)+.05f?top:float.NaN;
                }
            }
            if(!includeNatural)return float.NaN;
            int source=map.WaterAt(point.X,point.Z,out float level);
            // At a curved shore the four surrounding height samples can
            // straddle the waterline. Use the same signed edge as the shader
            // until a fill or simulation page takes over this patch.
            if((source==1||source==2)&&map.World?.Coasts!=null&&!map.EditedAt(point))return level;
            return source!=0&&map.GroundHeight(point)<level-.05f?level:float.NaN;
        }

        public bool BuildRoad(RoadRequest request,Action<RoadNetwork.Path> completed=null)
        {
            if(IsGuest)
            {
                if(!Ready||host==null)return false;
                int requestId=0;
                if(completed!=null)roadRequests.Add(requestId=++nextRoadRequest,completed);
                SendEdit(new Message{kind="road-build",road=request,requestId=requestId});
                RecordAction("road.build","queued-to-host",new MapPoint(request.x1,request.z1));
                return true;
            }
            CloseStroke();
            bool built=map.Roads.Build(map,request,WaterCover,out string error,out int id);
            RecordAction("road.build",built?(IsHost?"host-applied":"local-applied"):"rejected",new MapPoint(request.x1,request.z1),id);
            RoadStatus?.Invoke(built?"Road built":error);
            map.Roads.Roads.TryGetValue(id,out var path);
            completed?.Invoke(path);
            return built;
        }

        public void RemoveRoad(int id)
        {
            if(IsGuest)
            {
                if(Ready&&host!=null)
                {
                    SendEdit(new Message{kind="road-remove",roadId=id});
                    RecordAction("road.remove","queued-to-host",objectId:id);
                }
                return;
            }
            if(map.Towns.RequiresRoad(id)){RoadStatus?.Invoke("Properties need this road for access.");return;}
            CloseStroke();
            if(map.Roads.Remove(id))
            {
                RecordAction("road.remove",IsHost?"host-applied":"local-applied",objectId:id);
                RoadStatus?.Invoke("Segment removed");
            }
        }

        void PublishRoad(RoadNetwork.Path path,bool added)
        {
            if(!IsHost||ready.Count==0||map.Roads.PublishingFarmAccess)return;
            if(added&&map.Roads.BuildingRoadId==path.Road.id)return;
            var message=added?new Message{kind="road-add",roads=new[]{path.Road}}:
                new Message{kind="road-remove",roadId=path.Road.id};
            byte[] packet=Encode(message);
            foreach(Peer peer in ready)peer.Send(packet);
        }

        void PublishBuiltRoad(RoadNetwork.Path path,FarmParcelChange[] changes)
        {
            if(!IsHost||ready.Count==0)return;
            var packet=Encode(new Message{kind="road-built",roads=new[]{path.Road},parcelChanges=changes});
            foreach(Peer peer in ready)peer.Send(packet);
        }

        void PublishFarmAccess(RoadRecord[] roads,FarmRecord farm)
        {
            if(!IsHost||ready.Count==0)return;
            byte[] packet=Encode(new Message{kind="farm-founded",roads=roads,farm=farm});
            foreach(Peer peer in ready)peer.Send(packet);
        }

        public bool SetRuralEnabled(bool enabled)
        {
            if(IsGuest||enabled==map.Towns.RuralEnabled)return false;
            map.Towns.RuralEnabled=enabled;
            RecordAction("rural.automation",IsHost?"host-applied":"local-applied",objectId:enabled?1:0);
            PublishRuralProgress();
            return true;
        }

        void PublishRuralProgress()
        {
            if(!IsHost||ready.Count==0)return;
            byte[] packet=Encode(new Message{kind="rural-progress",ruralCursor=map.Towns.RuralCursor,
                ruralWait=map.Towns.RuralWait,ruralEnabled=map.Towns.RuralEnabled});
            foreach(Peer peer in ready)peer.Send(packet);
        }

        public bool SetAutomaticFarms(bool enabled)
        {
            if(IsGuest||enabled==map.AutomaticFarmsEnabled)return false;
            map.AutomaticFarmsEnabled=enabled;
            RecordAction("farm.automation",IsHost?"host-applied":"local-applied",objectId:enabled?1:0);
            if(IsHost)
            {
                byte[] packet=Encode(new Message{kind="automatic-farms",automaticFarmsOff=!enabled});
                foreach(Peer peer in ready)peer.Send(packet);
            }
            return true;
        }

        public bool StartGeneratedRoads(bool reset=false)
        {
            if(map.ManualRoadsOnly||IsGuest||generatedRoads.Busy||(!reset&&map.StarterRoadsInitialized))return false;
            CloseStroke();
            return generatedRoads.Start(WaterCover);
        }

        void PublishGeneratedRoads()
        {
            map.StarterRoadsInitialized=true;
            RecordAction("roads.generated",IsGuest?"guest-applied":IsHost?"host-applied":"local-applied");
            if(!IsHost||ready.Count==0)return;
            foreach(byte[] packet in PackRoadNetwork(map.Roads.Export()))
                foreach(Peer peer in ready)peer.Send(packet);
        }

        static IEnumerable<byte[]> PackRoadNetwork(RoadRecord[] roads)
        {
            yield return Encode(new Message{kind="road-network-begin",roadId=roads.Length});
            for(int i=0;i<roads.Length;i+=256)
            {
                var batch=new RoadRecord[Math.Min(256,roads.Length-i)];
                Array.Copy(roads,i,batch,0,batch.Length);
                yield return Encode(new Message{kind="road-network-chunk",roads=batch});
            }
            yield return Encode(new Message{kind="road-network-end"});
        }

        static bool ValidSpeed(int speed)=>speed is 0 or 1 or 3 or 5 or 10;

#if COUNTY_UNREAL
        // Send at most one correction for each client tick, even for large
        // catch-up steps. A paused session does not need repeated updates.
        double lastClockSync=-1;
        int lastClockRate=-1;
        internal void PublishSimulationTime(double seconds)
        {
            if(!IsHost||ready.Count==0||lastClockSync==seconds&&lastClockRate==SimulationSpeed)return;
            lastClockSync=seconds;
            lastClockRate=SimulationSpeed;
            byte[] packet=Encode(new Message{kind="county-clock",simulationSeconds=seconds,speed=SimulationSpeed});
            foreach(var peer in ready)peer.Send(packet);
        }
#endif

        void ApplySimulationSpeed(int speed)=>Clock.SetSpeed(speed);

        public void SetSimulationSpeed(int speed)
        {
            if(IsGuest||!ValidSpeed(speed)||speed==SimulationSpeed)return;
            localSpeed=speed;
            ApplySimulationSpeed(speed);
            RecordAction("simulation.speed",IsHost?"host-applied":"local-applied",objectId:speed);
            if(!IsHost)return;
            byte[] update=Encode(new Message{kind="speed",speed=speed});
            foreach(Peer peer in ready)peer.Send(update);
        }

        void QueueWater(WaterFrame frame)
        {
            if(ready.Count==0)return;
            if(!waterUpdates.ContainsKey(frame.Key))waterOrder.Enqueue(frame.Key);
            waterUpdates[frame.Key]=frame;
        }

        void SendWaterSnapshot(Peer peer)
        {
            if(water==null)return;
            WaterFrame[] frames=water.Export();
            for(int i=0;i<frames.Length;i+=16)
            {
                var group=new WaterFrame[Math.Min(16,frames.Length-i)];
                Array.Copy(frames,i,group,0,group.Length);
                peer.Send(Encode(new Message{kind="water",water=group}));
            }
        }

        internal void LoadSave(TerrainMap.SaveFile file)
        {
            if(IsGuest)throw new InvalidOperationException("Only the host can load a shared game.");
            CloseStroke();
            loadingSave=true;
            try
            {
                // PublishSnapshot runs on Reloaded. Replace the clock and water first
                // so guests receive one consistent world, including a cleared map.
                map.LoadSave(file,()=>
                {
                    localSpeed=file.game?.speed??1;
                    Clock.Restore(file.game?.seconds??0,localSpeed);
                    waterUpdates.Clear();
                    waterOrder.Clear();
                    water?.Replace(file.water);
                });
            }
            finally {loadingSave=false;}
        }

        public void CloseStroke()
        {
            if(localStroke||remoteStroke!=null)
            {
                map.EndStroke(false);
                RecordAction("terrain.stroke","ended",editId:lastAppliedTerrainEdit);
            }
            localStroke=false;remoteStroke=null;
        }

        void Publish(TerrainMap.SavedSample[] cells)
        {
            if(!IsHost||ready.Count==0)return;
            foreach(byte[] packet in Pack(cells))
                foreach(Peer peer in ready)peer.Send(packet);
        }

        static IEnumerable<byte[]> Pack(TerrainMap.SavedSample[] cells)
        {
            for(int offset=0;offset<cells.Length;offset+=BatchSize)
            {
                var batch=new TerrainMap.SavedSample[Math.Min(BatchSize,cells.Length-offset)];
                Array.Copy(cells,offset,batch,0,batch.Length);
                yield return Encode(new Message{kind="patch",samples=batch});
            }
        }

        void PublishSnapshot()
        {
            worldRevision++;
            generatedRoads.Cancel();deferredRoadMessages.Clear();
            RecordAction("map.load",IsHost?"host-applied":"local-applied");
            if(IsHost)foreach(Peer peer in ready)Snapshot(peer);
        }

        void Snapshot(Peer peer)
        {
            var rural=map.Towns.ExportRural();
            peer.Send(Encode(new Message{kind="reset",worldRevision=worldRevision,worldCode=map.World?.Recipe.Code,
#if COUNTY_UNREAL
                legacyUnrealSurvey=map.World?.Recipe.LegacyUnrealSurvey==true,
                graniteNarrows=map.GraniteNarrows,
#endif
                jurisdictions=map.IsProcedural?null:map.BaseJurisdictions.Export(),
                simulationSeconds=Clock.Seconds,speed=SimulationSpeed,
                foundingCursor=map.Towns.FoundingCursor,foundingWait=map.Towns.FoundingWait,
                ruralCursor=rural.cursor,ruralWait=rural.wait,ruralEnabled=rural.enabled,
                automaticFarmsOff=!map.AutomaticFarmsEnabled,starterRoadsInitialized=map.StarterRoadsInitialized}));
            foreach(byte[] packet in Pack(map.Export()))peer.Send(packet);
            RoadRecord[] roads=map.Roads.Export();
            if(map.StarterRoadsInitialized&&roads.Length!=0)
                foreach(byte[] packet in PackRoadNetwork(roads))peer.Send(packet);
            else for(int i=0;i<roads.Length;i+=32)
            {
                var batch=new RoadRecord[Math.Min(32,roads.Length-i)];
                Array.Copy(roads,i,batch,0,batch.Length);
                peer.Send(Encode(new Message{kind="road-add",roads=batch}));
            }
            var workplaces=map.Towns.ExportWorkplaces();
            for(int i=0;i<workplaces.Length;i+=16)
            {
                var batch=new Workplace[Math.Min(16,workplaces.Length-i)];
                Array.Copy(workplaces,i,batch,0,batch.Length);
                peer.Send(Encode(new Message{kind="workplaces",workplaces=batch}));
            }
            var towns=map.Towns.Export(includePlanner:false);
            for(int i=0;i<towns.Length;i+=8)
            {
                var batch=new TownRecord[Math.Min(8,towns.Length-i)];
                Array.Copy(towns,i,batch,0,batch.Length);
                byte[] packet=Encode(new Message{kind="town-batch",towns=batch});
                if(packet.Length<=MaxPacket)peer.Send(packet);
                else foreach(var town in batch)SendTownSnapshot(peer,town);
            }
            var farmBatch=new List<FarmRecord>(FarmBatchSize);
            int farmVertices=0;
            // A managed holding can reference an operator founded much later.
            // Send all operators first so every reference is valid on arrival.
            for(int pass=0;pass<2;pass++)
            foreach(var farm in map.Farms.Farms.Values)
            {
                if((farm.Id==farm.OperatorId)!=(pass==0))continue;
                if(farm.Fields.Count==0)QueueFarm(map.Farms.Export(farm));
                for(int start=0;start<farm.Fields.Count;start+=8)
                {
                    var parcels=new FarmParcel[Math.Min(farm.Fields.Count-start,8)];
                    for(int j=0;j<parcels.Length;j++)parcels[j]=farm.Fields[start+j].Record;
                    QueueFarm(map.Farms.Export(farm,parcels));
                }
            }
            FlushFarms();
            for(int i=0;i<rural.properties.Length;)
            {
                int count=Math.Min(RuralBatchSize,rural.properties.Length-i);
                while(count>0)
                {
                    var batch=new RuralProperty[count];
                    Array.Copy(rural.properties,i,batch,0,count);
                    byte[] packet=Encode(new Message{kind="rural",rural=batch});
                    if(packet.Length<=MaxPacket){peer.Send(packet);break;}
                    count/=2;
                }
                if(count==0)throw new InvalidOperationException("A rural property exceeds the multiplayer packet size.");
                i+=count;
            }
#if COUNTY_ROAD_PLANNER
            SendTitleSnapshot(peer);
#endif
            SendWaterSnapshot(peer);
            peer.Send(Encode(new Message{kind="ready"}));

            void QueueFarm(FarmRecord record)
            {
                int vertices=0;
                foreach(var parcel in record.parcels)
                    foreach(var ring in parcel.rings)vertices+=ring.points.Length;
                if(farmBatch.Count==FarmBatchSize||farmVertices+vertices>12000)FlushFarms();
                farmBatch.Add(record);
                farmVertices+=vertices;
            }

            void FlushFarms()
            {
                if(farmBatch.Count==0)return;
                peer.Send(Encode(new Message{kind="farms",farms=farmBatch.ToArray()}));
                farmBatch.Clear();
                farmVertices=0;
            }
        }

        void SendTownSnapshot(Peer peer,TownRecord town)
        {
            var packet=Encode(new Message{kind="town",town=town});
            if(packet.Length<=MaxPacket){peer.Send(packet);return;}
            var homes=town.homes;
            town.homes=Array.Empty<TownHome>();
            var design=town.development;
            if(design?.revision>0)town.development=new CityDevelopment();
            peer.Send(Encode(new Message{kind="town-start",town=town,townHomeCount=homes.Length}));
            for(int i=0;i<homes.Length;)
            {
                int count=Math.Min(64,homes.Length-i);
                byte[] chunk;
                do
                {
                    var part=new TownHome[count];
                    Array.Copy(homes,i,part,0,count);
                    chunk=Encode(new Message{kind="town-homes",townHomes=part,townHomeOffset=i});
                    if(chunk.Length<=MaxPacket)break;
                    count/=2;
                }while(count>0);
                if(count==0)throw new InvalidOperationException("A city property exceeds the multiplayer packet size.");
                peer.Send(chunk);
                i+=count;
            }
            if(design?.revision>0)
                foreach(var piece in DevelopmentPackets(town.id,design,Array.Empty<int>()))peer.Send(piece);
            town.homes=homes;
            town.development=design;
        }

        public void Pump()
        {
            long start=Stopwatch.GetTimestamp();
            long budget=Stopwatch.Frequency/250;
            for(int i=0;i<8;i++)
            {
                if(host!=null&&!generatedRoads.Busy&&deferredRoadMessages.TryDequeue(out var packet))Receive(host,packet);
                else if(incoming.TryDequeue(out Action action))action();
                else break;
                if(Stopwatch.GetTimestamp()-start>=budget)break;
            }
            SendDebugProbes(start);
            bool generating=generatedRoads.Busy;
            if(!localStroke&&remoteStroke==null)generatedRoads.Pump();
            if(generating&&!generatedRoads.Busy)RoadStatus?.Invoke(generatedRoads.Status);
            bool advance=SimulationSpeed>0&&!IsGuest&&!localStroke&&remoteStroke==null;
            double time=Clock.Seconds;
            long simulationStart=Stopwatch.GetTimestamp();
            bool grow=advance&&!generating&&!generatedRoads.Busy;
            map.Towns.AdvanceFrame(time,WaterCover,grow);
#if COUNTY_ROAD_PLANNER
            PublishTitleUpdates();
#else
            int ruralCursor=map.Towns.RuralCursor;
            map.Towns.AdvanceRural(time,WaterCover,grow);
            if(ruralCursor!=map.Towns.RuralCursor)PublishRuralProgress();
#endif
            long citiesEnd=Stopwatch.GetTimestamp();
            map.Farms.AdvanceFrame(time,WaterCover,grow&&map.AutomaticFarmsEnabled,water);
            LastCityGrowthMilliseconds=ElapsedMilliseconds(simulationStart,citiesEnd);
            LastFarmGrowthMilliseconds=ElapsedMilliseconds(citiesEnd,Stopwatch.GetTimestamp());
            if(waterUpdates.Count==0||start<nextWater||ready.Count==0)return;
            nextWater=start+Stopwatch.Frequency/10;
            var frames=new WaterFrame[Math.Min(waterUpdates.Count,4)];
            for(int i=0;i<frames.Length;i++)
            {
                var key=waterOrder.Dequeue();
                waterUpdates.Remove(key,out frames[i]);
            }
            byte[] update=Encode(new Message{kind="water",water=frames});
            foreach(Peer peer in ready)peer.Send(update);
        }

        public void Stop()
        {
            incomingTown=null;
            incomingPlan=null;
            if(IsGuest)generatedRoads.Cancel();
            deferredRoadMessages.Clear();
            receivedNetwork=null;
            if(IsHost||IsGuest)RecordAction("multiplayer.session","closed");
            CloseStroke();
            generation++;
            listener?.Stop();listener=null;
            pending?.Close();pending=null;
            host?.Dispose();host=null;
            foreach(Peer peer in peers)peer.Dispose();
            peers.Clear();ready.Clear();
            FailRoadRequests();
            waterUpdates.Clear();
            waterOrder.Clear();
            Array.Clear(pendingTerrainEdits,0,pendingTerrainEdits.Length);
            lastSentTerrainEdit=lastAppliedTerrainEdit=nextDebugProbe=0;
#if COUNTY_UNREAL
            lastClockSync=lastClockRate=-1;
#endif
            ApplySimulationSpeed(localSpeed);
            if(water!=null)water.PublishFrames=false;
            water?.SetAuthority(true);
            Ready=false;Status="Offline";
        }

        void FailRoadRequests()
        {
            foreach(var completed in roadRequests.Values)completed(null);
            roadRequests.Clear();nextRoadRequest=0;
        }

        public void Dispose()
        {
            if(map.Roads.WaterSurface==WaterSurfaceAt)map.Roads.WaterSurface=null;
            if(map.Suitability.SurfaceWater==Flooded)map.Suitability.SurfaceWater=null;
            Stop();map.Committed-=Publish;map.Reloaded-=PublishSnapshot;
            generatedRoads.Cancel();
            generatedRoads.Completed-=PublishGeneratedRoads;
            map.Roads.Changed-=PublishRoad;
            map.Roads.Built-=PublishBuiltRoad;
            map.Roads.FarmAccessBuilt-=PublishFarmAccess;
            map.Towns.Changed-=PublishTown;
            map.Towns.StreetPlanChanged-=PublishStreetPlan;
            map.Towns.DevelopmentChanged-=PublishDevelopment;
            map.Towns.RuralAdded-=PublishRural;
            map.Towns.MunicipalityChanged-=PublishMunicipality;
            map.Farms.Changed-=PublishFarm;
            if(water!=null)water.Published-=QueueWater;
        }
    }
}
