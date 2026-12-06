using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed class TerrainSession : IDisposable
    {
        [Serializable] public struct Dab
        {
            public double x,z;
            public float radius,strength,seconds,target;
            public BrushMode mode;
        }

        [Serializable] sealed class Message
        {
            public int version;
            public string kind;
            public Dab dab;
            public TerrainMap.SavedSample[] samples;
            public WaterFrame[] water;
            public double x,z;
            public float volume;
            public int speed;
            public RoadRecord[] roads;
            public RoadRequest road;
            public int roadId;
            public int requestId;
            public string roadStatus;
            public JurisdictionMap.Definition jurisdictions;
            public TownRecord town;
            public TownRecord[] towns;
            public string townStatus;
        }

        const int MaxPacket=2*1024*1024;
        const int BatchSize=4096;
        sealed class Peer : IDisposable
        {
            readonly TcpClient client;
            readonly BlockingCollection<byte[]> outgoing=new(128);
            public Peer(TcpClient client) { this.client=client;client.NoDelay=true; }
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
        const int ProtocolVersion=10;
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
        bool localStroke;
        int generation;
        int localSpeed=1;
        public bool IsHost => listener!=null;
        public bool IsGuest => host!=null||pending!=null;
        public bool Ready { get; private set; }
        public string Status { get; private set; }="Offline";
        public int Players => IsHost?ready.Count+1:0;
        public int Port => listener?.LocalEndpoint is IPEndPoint endpoint?endpoint.Port:0;
        public SimulationClock Clock {get;}
        public int SimulationSpeed=>Clock.Speed;
        public event Action<string> RoadStatus;
        public event Action<string,int> TownStatus;

        public TerrainSession(TerrainMap map,WaterWorld water=null)
        {
            this.map=map;this.water=water;
            Clock=water?.Clock??new SimulationClock();
            map.Committed+=Publish;
            map.Reloaded+=PublishSnapshot;
            map.Roads.Changed+=PublishRoad;
            map.Towns.Changed+=PublishTown;
            if(water!=null)water.Published+=QueueWater;
        }

        public void Host(int port)
        {
            Stop();
            try
            {
                listener=new TcpListener(IPAddress.Any,port);
                listener.Start(8);
                var socket=listener;
                int run=generation;
                Status="Hosting on port "+Port;
                _=Task.Run(async()=>{
                    try
                    {
                        while(true)
                        {
                            TcpClient client=await socket.AcceptTcpClientAsync();
                            incoming.Enqueue(()=>{
                                if(run!=generation||peers.Count>=7){client.Close();return;}
                                var peer=new Peer(client);
                                peers.Add(peer);
                                Start(peer,run);
                            });
                        }
                    }
                    catch(SocketException){} catch(ObjectDisposedException){}
                });
            }
            catch(SocketException error){ Stop();Status=error.Message; }
        }

        public void Join(string address,int port)
        {
            Stop();
            int run=generation;
            var client=new TcpClient();
            pending=client;
            Status="Connecting…";
            _=Task.Run(async()=>{
                try
                {
                    Task connecting=client.ConnectAsync(address,port);
                    if(await Task.WhenAny(connecting,Task.Delay(6500))!=connecting)throw new IOException("Connection timed out");
                    await connecting;
                    incoming.Enqueue(()=>{
                        if(run!=generation){client.Close();return;}
                        pending=null;
                        host=new Peer(client);
                        Start(host,run);
                        host.Send(Encode(new Message{kind="hello"}));
                        Status="Receiving host terrain…";
                    });
                }
                catch(Exception error) when (error is SocketException || error is IOException || error is ObjectDisposedException || error is ArgumentException)
                {
                    client.Close();
                    incoming.Enqueue(()=>{if(run==generation){pending=null;water?.SetAuthority(true);Status=error.Message;}});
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
                if(IsHost&&water!=null)water.PublishFrames=ready.Count>0;
                if(peer==host)
                {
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
            return Encoding.UTF8.GetBytes(JsonUtility.ToJson(message));
        }

        void Receive(Peer peer,byte[] packet)
        {
            try
            {
                var message=JsonUtility.FromJson<Message>(Encoding.UTF8.GetString(packet));
                if(message==null||message.version!=ProtocolVersion)
                {
                    if(peer==host)Status="Both players need the same game version.";
                    peer.Dispose();return;
                }
                if(IsHost)
                {
                    if(message.kind=="hello"&&ready.Add(peer))
                    {
                        if(water!=null)water.PublishFrames=true;
                        Snapshot(peer);
                    }
                    else if(message.kind=="pour"&&ready.Contains(peer))
                        water?.Pour(message.x,message.z,message.volume);
                    else if(message.kind=="town-place"&&ready.Contains(peer))
                    {
                        bool built=PlaceTownHere(new MapPoint(message.x,message.z),out var town,out string error);
                        peer.Send(Encode(new Message{kind="town-status",townStatus=built?town.Name+" founded":error,
                            requestId=built?town.Id:0}));
                    }
                    else if(message.kind=="road-build"&&ready.Contains(peer))
                    {
                        bool built=map.Roads.Build(map,message.road,WaterCover,out string error,out int id);
                        peer.Send(Encode(new Message{kind="road-status",roadStatus=built?"Road built":error,
                            roadId=id,requestId=message.requestId}));
                    }
                    else if(message.kind=="road-remove"&&ready.Contains(peer))
                    {
                        bool removed=map.Roads.Remove(message.roadId);
                        peer.Send(Encode(new Message{kind="road-status",roadStatus=removed?"Segment removed":"Segment already removed"}));
                    }
                    else if(message.kind=="end"&&remoteStroke==peer)CloseStroke();
                    else if(message.kind=="dab"&&ready.Contains(peer)&&Valid(message.dab))
                    {
                        if(remoteStroke!=peer)
                        {
                            CloseStroke();map.BeginStroke();remoteStroke=peer;
                        }
                        ApplyDab(message.dab);
                    }
                    return;
                }
                if(peer!=host)return;
                if(message.kind=="reset")
                {
                    var jurisdictions=new JurisdictionMap(message.jurisdictions);
                    Ready=false;FailRoadRequests();water?.SetAuthority(false);
                    map.ReplaceRemote(jurisdictions);water?.Replace(null);
                }
                else if(message.kind=="patch"&&message.samples!=null)map.ApplyRemote(message.samples);
                else if(message.kind=="water-reset")water?.Replace(null);
                else if(message.kind=="speed"&&ValidSpeed(message.speed))ApplySimulationSpeed(message.speed);
                else if(message.kind=="road-add"&&message.roads!=null&&message.roads.Length<=128)
                {
                    foreach(RoadRecord road in message.roads)
                        if(!map.Roads.Add(road))throw new ArgumentException("Invalid road update.");
                }
                else if(message.kind=="road-remove")map.Roads.Remove(message.roadId);
                else if(message.kind=="town")map.Towns.Receive(message.town);
                else if(message.kind=="town-batch"&&message.towns!=null&&message.towns.Length<=8)
                {
                    foreach(var town in message.towns)map.Towns.Receive(town);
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
                    map.ReplayDab(new MapPoint(d.x,d.z),d.radius,d.strength,d.seconds,d.mode,d.target);
                }
                else if(message.kind=="ready"){ Ready=true;Status="Connected to host"; }
            }
            catch(ArgumentException){peer.Dispose();}
        }

        static bool Valid(Dab dab) =>
            double.IsFinite(dab.x)&&double.IsFinite(dab.z)&&dab.x>=0&&dab.z>=0&&
            dab.x<=TerrainMap.Extent&&dab.z<=TerrainMap.Extent&&
            float.IsFinite(dab.radius)&&dab.radius>=24&&dab.radius<=1600&&
            float.IsFinite(dab.strength)&&dab.strength>=0&&dab.strength<=1&&
            float.IsFinite(dab.seconds)&&dab.seconds>0&&dab.seconds<=.16f&&
            float.IsFinite(dab.target)&&dab.target>=TerrainMap.MinHeight&&dab.target<=TerrainMap.MaxHeight&&
            (int)dab.mode>=0&&(int)dab.mode<=3;

        public void Sculpt(Dab dab)
        {
            if(IsGuest)
            {
                if(Ready&&host!=null)host.Send(Encode(new Message{kind="dab",dab=dab}));
                return;
            }
            if(!localStroke)
            {
                CloseStroke();map.BeginStroke();localStroke=true;
            }
            ApplyDab(dab);
        }

        void ApplyDab(Dab dab)
        {
            map.Dab(new MapPoint(dab.x,dab.z),dab.radius,dab.strength,dab.seconds,dab.mode,dab.target);
            if(ready.Count==0)return;
            byte[] packet=Encode(new Message{kind="dab",dab=dab});
            foreach(Peer peer in ready)peer.Send(packet);
        }

        public void FinishSculpt()
        {
            if(IsGuest)
            {
                if(Ready)host?.Send(Encode(new Message{kind="end"}));
            }
            else if(localStroke)CloseStroke();
        }

        public void Pour(MapPoint point,float cubicMeters)
        {
            if(IsGuest)
            {
                if(Ready)host?.Send(Encode(new Message{kind="pour",x=point.X,z=point.Z,volume=cubicMeters}));
            }
            else water?.Pour(point.X,point.Z,cubicMeters);
        }

        public RoadNetwork.Blueprint PreviewRoad(RoadRequest request)
        {
            var blueprint=map.Roads.Plan(map,request,WaterCover);
            return blueprint.CanBuild&&map.Towns.BlocksRoad(blueprint.Path)
                ? new RoadNetwork.Blueprint(blueprint.Path,"This road would cross a house.")
                : blueprint;
        }

        public bool PlaceTown(MapPoint point)
        {
            if(IsGuest)
            {
                if(!Ready||host==null)return false;
                host.Send(Encode(new Message{kind="town-place",x=point.X,z=point.Z}));
                return true;
            }
            bool built=PlaceTownHere(point,out var town,out string error);
            TownStatus?.Invoke(built?town.Name+" founded":error,built?town.Id:0);
            return built;
        }

        bool PlaceTownHere(MapPoint point,out TownSimulation.Town town,out string error)
        {
            CloseStroke();
            return map.Towns.TryPlace(point,Clock.Seconds,WaterCover,out town,out error);
        }

        public bool CanPlaceTownOn(MapPoint point)=>!WaterCover(point)&&map.GroundHeight(point)>WaterFlow.SeaLevel+.12f;

        void PublishTown(TownSimulation.Town town)
        {
            if(!IsHost||ready.Count==0)return;
            byte[] update=Encode(new Message{kind="town",town=map.Towns.Export(town)});
            foreach(Peer peer in ready)peer.Send(update);
        }

        bool WaterCover(MapPoint point)
        {
            var key=WaterWorld.TileAt(point.X,point.Z);
            if(water!=null&&water.Surfaces.TryGetValue(key,out var surface))
            {
                int x=(int)(point.X/TerrainMap.Spacing)-key.X*WaterFlow.Side;
                int z=(int)(point.Z/TerrainMap.Spacing)-key.Z*WaterFlow.Side;
                if(x>=0&&z>=0&&x<WaterFlow.Side&&z<WaterFlow.Side)
                {
                    int i=z*WaterFlow.Side+x;
                    return surface.Depth[i]>.10f&&surface.Bed[i]+surface.Depth[i]>map.GroundHeight(point)+.05f;
                }
            }
            int source=map.InitialWater(point.X,point.Z);
            return source!=0&&map.GroundHeight(point)<(source==1?TerrainMap.LakeHeight:WaterFlow.SeaLevel)-.05f;
        }

        public bool BuildRoad(RoadRequest request,Action<RoadNetwork.Path> completed=null)
        {
            if(IsGuest)
            {
                if(!Ready||host==null)return false;
                int requestId=0;
                if(completed!=null)roadRequests.Add(requestId=++nextRoadRequest,completed);
                host.Send(Encode(new Message{kind="road-build",road=request,requestId=requestId}));
                return true;
            }
            CloseStroke();
            bool built=map.Roads.Build(map,request,WaterCover,out string error,out int id);
            RoadStatus?.Invoke(built?"Road built":error);
            map.Roads.Roads.TryGetValue(id,out var path);
            completed?.Invoke(path);
            return built;
        }

        public void RemoveRoad(int id)
        {
            if(IsGuest)
            {
                if(Ready)host?.Send(Encode(new Message{kind="road-remove",roadId=id}));
                return;
            }
            CloseStroke();
            if(map.Roads.Remove(id))RoadStatus?.Invoke("Segment removed");
        }

        void PublishRoad(RoadNetwork.Path path,bool added)
        {
            if(!IsHost||ready.Count==0)return;
            var message=added?new Message{kind="road-add",roads=new[]{path.Road}}:
                new Message{kind="road-remove",roadId=path.Road.id};
            byte[] packet=Encode(message);
            foreach(Peer peer in ready)peer.Send(packet);
        }

        static bool ValidSpeed(int speed)=>speed is 1 or 3 or 5 or 10;

        void ApplySimulationSpeed(int speed)=>Clock.SetSpeed(speed);

        public void SetSimulationSpeed(int speed)
        {
            if(IsGuest||!ValidSpeed(speed)||speed==SimulationSpeed)return;
            localSpeed=speed;
            ApplySimulationSpeed(speed);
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

        public void SyncWater()
        {
            waterUpdates.Clear();
            waterOrder.Clear();
            foreach(Peer peer in ready)
            {
                peer.Send(Encode(new Message{kind="water-reset"}));
                SendWaterSnapshot(peer);
            }
        }

        public void CloseStroke()
        {
            if(localStroke||remoteStroke!=null)map.EndStroke(false);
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
            if(IsHost)foreach(Peer peer in ready)Snapshot(peer);
        }

        void Snapshot(Peer peer)
        {
            peer.Send(Encode(new Message{kind="reset",jurisdictions=map.BaseJurisdictions.Export()}));
            foreach(byte[] packet in Pack(map.Export()))peer.Send(packet);
            RoadRecord[] roads=map.Roads.Export();
            for(int i=0;i<roads.Length;i+=128)
            {
                var batch=new RoadRecord[Math.Min(128,roads.Length-i)];
                Array.Copy(roads,i,batch,0,batch.Length);
                peer.Send(Encode(new Message{kind="road-add",roads=batch}));
            }
            var towns=map.Towns.Export();
            for(int i=0;i<towns.Length;i+=8)
            {
                var batch=new TownRecord[Math.Min(8,towns.Length-i)];
                Array.Copy(towns,i,batch,0,batch.Length);
                peer.Send(Encode(new Message{kind="town-batch",towns=batch}));
            }
            SendWaterSnapshot(peer);
            peer.Send(Encode(new Message{kind="speed",speed=SimulationSpeed}));
            peer.Send(Encode(new Message{kind="ready"}));
        }

        public void Pump()
        {
            long start=System.Diagnostics.Stopwatch.GetTimestamp();
            long budget=System.Diagnostics.Stopwatch.Frequency/250;
            for(int i=0;i<8&&incoming.TryDequeue(out Action action);i++)
            {
                action();
                if(System.Diagnostics.Stopwatch.GetTimestamp()-start>=budget)break;
            }
            map.Towns.Advance(Clock.Seconds,WaterCover,!IsGuest&&!localStroke&&remoteStroke==null);
            if(waterUpdates.Count==0||start<nextWater||ready.Count==0)return;
            nextWater=start+System.Diagnostics.Stopwatch.Frequency/10;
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
            Stop();map.Committed-=Publish;map.Reloaded-=PublishSnapshot;
            map.Roads.Changed-=PublishRoad;
            map.Towns.Changed-=PublishTown;
            if(water!=null)water.Published-=QueueWater;
        }
    }
}
