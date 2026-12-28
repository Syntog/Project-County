using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using ProjectCounty.Foundation;

if(args.Length>0 && args[0] is "--lan-check" or "--lan-test" or "--lan-loopback-guest")
    return LanCheck.Run(args);

bool loopback=args.Length==4&&args[3]=="--loopback-test";
if ((!loopback&&args.Length!=3) || !int.TryParse(args[1],out int parentId)) return 2;
var session=Path.GetFullPath(args[0]);
var root=Path.GetFullPath(args[2]);
Directory.CreateDirectory(session);
Directory.CreateDirectory(root);
if (loopback) UnityEngine.Application.UseLoopbackProfile(Path.Combine(root,"TestProfile"));
using var parent=Process.GetProcessById(parentId);
using var controller=new CountyController();
var json=new JsonSerializerOptions { IncludeFields=true, MaxDepth=4 };
string request=Path.Combine(session,"order.json");
string answer=Path.Combine(session,"frame.bin");
string next=answer+".tmp";
bool Alive()=>!parent.HasExited && !File.Exists(Path.Combine(session,"stop"));

// A Windows rename can make the file visible shortly before the writer's
// handle closes. Retry only file operations, never the gameplay action.
void Transfer(Action operation)
{
    for(int attempt=0;;attempt++)
    {
        try {operation();return;}
        catch(IOException e) when((e.HResult&0xffff)==32&&attempt<40){Thread.Sleep(5);}
    }
}

void Text(BinaryWriter w,string? s)
{
    s??="";
    // Shape types repeat thousands of times. Encode small strings directly
    // into a bounded buffer without allocating an array for every tree.
    if(s.Length<=64)
    {
        Span<byte> bytes=stackalloc byte[192];
        int count=Encoding.UTF8.GetBytes(s.AsSpan(),bytes);
        w.Write(count);
        w.Write(bytes[..count]);
        return;
    }
    var utf8=Encoding.UTF8.GetBytes(s);
    w.Write(utf8.Length);
    w.Write(utf8);
}
static void Plane<T>(BinaryWriter w,T[] values) where T:unmanaged
{
    // The frame protocol and the Windows renderer use little-endian planes.
    if(!BitConverter.IsLittleEndian)throw new PlatformNotSupportedException();
    w.Write(MemoryMarshal.AsBytes(values.AsSpan()));
}
void Send(Snapshot s)
{
    using(var w=new BinaryWriter(new FileStream(next,FileMode.Create,FileAccess.Write,FileShare.None,65536)))
    {
        // Keep the original full-frame wire format for other clients.
        bool incremental=s.layerBase!=0||s.moreLayers;
        w.Write(incremental?0x4D435508:0x4D435507);
        w.Write(s.ok); w.Write(s.autofarms); w.Write(s.rural);
        Text(w,s.status); Text(w,s.detail); Text(w,s.seed); Text(w,s.name); Text(w,s.region);
        w.Write(s.cx); w.Write(s.cy); w.Write(s.span); w.Write(s.extent); w.Write(s.seconds);
        w.Write(s.yaw); w.Write(s.pitch);
        w.Write(s.cameraX); w.Write(s.cameraY); w.Write(s.cameraSpan);
        Text(w,s.network);
        w.Write(s.population); w.Write(s.jobs); w.Write(s.towns); w.Write(s.farms); w.Write(s.roads);
        w.Write(s.saves.Length);
        foreach(string name in s.saves) Text(w,name);
        Text(w,s.location);Text(w,s.layers);
        w.Write(s.speed);w.Write(s.resumeSpeed);
        Text(w,s.mapTitle);w.Write(s.undo);w.Write(s.redo);
        w.Write(s.roadId);w.Write(s.roadX);w.Write(s.roadY);
        w.Write(s.saveDetails.Length);
        foreach(string line in s.saveDetails)Text(w,line);
        int n=s.grid;
        if(n<0 || n>513 || s.heights.Length!=n*n || s.RenderWater.Length!=n*n || s.colors.Length!=n*n)
            throw new InvalidDataException("Invalid map dimensions");
        if(incremental)
        {
            w.Write(s.layerBase);w.Write(s.layerStart);
            w.Write(s.layerOnly);w.Write(s.moreLayers);
        }
        w.Write(n);
        if(!s.layerOnly)
        {
            Plane(w,s.heights);
            Plane(w,s.RenderWater);
            Plane(w,s.colors);
        }
        w.Write(s.shapes.Count);
        foreach(var a in s.shapes)
        {
            Text(w,a.type);
            w.Write(a.x); w.Write(a.y); w.Write(a.z); w.Write(a.x2); w.Write(a.y2); w.Write(a.z2);
            w.Write(a.width); w.Write(a.depth); w.Write(a.height); w.Write(a.yaw); w.Write(a.color);
        }
        int count=s.horizonHeights.Length;
        if(count is not (0 or 6144 or 24576)||s.horizonWater.Length!=count||s.horizonColors.Length!=count)
            throw new InvalidDataException("Invalid horizon dimensions");
        w.Write(s.naturalView); w.Write(s.horizonScale); w.Write(count);
        Plane(w,s.horizonHeights);
        Plane(w,s.horizonWater);
        Plane(w,s.horizonColors);
        int groves=s.horizonGroves.Length;
        if(groves>12000||groves%2!=0)throw new InvalidDataException("Invalid distant canopy");
        w.Write(groves);
        Plane(w,s.horizonGroves);
        int side=(int)Math.Sqrt(s.analysis.Length);
        if(side>1025||side*side!=s.analysis.Length)throw new InvalidDataException("Invalid analysis tile");
        w.Write(side);
        Plane(w,s.analysis);
        bool layers=s.labSurface.Length!=0;
        if(s.labSurface.Length!=(layers?4*n*n:0)||s.labHorizon.Length!=(layers?4*count:0))
            throw new InvalidDataException("Invalid terrain material planes");
        w.Write(layers);
        Plane(w,s.labSurface);
        Plane(w,s.labHorizon);
    }
    Transfer(()=>File.Move(next,answer));
}

// One outstanding order. Rename after closing each file so neither side sees
// a partial frame. The host cannot receive requests over the network.
try
{
    while(Alive())
    {
        if(!File.Exists(request)||File.Exists(answer))
        {
            // A failed preview has no outstanding command to reply to.
            // Leave recovery to the next request, exactly as for a view.
            try {if(!controller.ContinuePreview())Thread.Sleep(8);}
            catch(Exception e){File.AppendAllText(Path.Combine(session,"error.log"),e+Environment.NewLine);}
            continue;
        }
        try
        {
            if(new FileInfo(request).Length>65536) throw new InvalidDataException("Oversized command");
            string contents="";
            Transfer(()=>contents=File.ReadAllText(request));
            var order=JsonSerializer.Deserialize<Order>(contents,json) ?? throw new InvalidDataException();
            Transfer(()=>File.Delete(request));
            order.saveRoot=root;
            if(order.grid<3 || order.grid>513 || order.span<1 || order.span>4000000 || !double.IsFinite(order.span)) throw new InvalidDataException("Invalid view");
            var snapshot=controller.Handle(order);
            Send(snapshot);
        }
        catch(Exception ex)
        {
            File.AppendAllText(Path.Combine(session,"error.log"),ex+Environment.NewLine);
            Transfer(()=>File.Delete(request));
            Send(new Snapshot { ok=false, status="Action failed. "+ex.Message });
        }
    }
}
finally
{
    File.Delete(next);
    File.Delete(answer);
    File.Delete(request);
    File.Delete(Path.Combine(session,"stop"));
    if(!Directory.EnumerateFileSystemEntries(session).Any()) Directory.Delete(session);
}
return 0;
