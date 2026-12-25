using System.Text.Json;
using ProjectCounty.Foundation;
using static AlpineChecks;

// dotnet run -c Release --project Simulation/NativeLandscape -- --test-partition
// Both exports and all edits belong to a disposable player, independent of cook inputs.
internal static class PartitionChecks
{
    const int Grid=129,Zoom=1150;
    static void Check(bool ok,string reason)
    {
        if(!ok)throw new InvalidDataException("Partition: "+reason);
    }

    public static void Run(string root)
    {
        UnityEngine.Application.UseLoopbackProfile(Path.Combine(root,"Profile"));
        using var player=new CountyController();
        Snapshot Send(Order o)
        {
            o.saveRoot=root;
            o.grid=Grid;
            o.horizon=true;
            var s=player.Handle(o);
            Check(s.ok&&s.seed==Seed&&s.network==""&&s.roads==0,o.action+" "+s.status);
            Check(s.heights.Length==s.grid*s.grid&&s.horizonHeights.Length==4*48*32&&
                s.horizonHeights.All(float.IsFinite),o.action+" terrain or horizon samples");
            return s;
        }
        Snapshot View(int east,int north,int span,string overlay="")=>
            Send(new(){action="view",partition=true,cx=east,cy=north,span=span,overlay=overlay,
                kind=overlay,yaw=22,pitch=span==Width?21:52});
        static void Anchored(Snapshot s)=>Check(s.grid==Side&&s.cx==East&&s.cy==North&&
            s.span==Width&&s.naturalView,$"expected the native tile, got {s.grid} at {s.cx}, {s.cy} span {s.span}");
        static void Live(Snapshot s,int east,int north,int span)=>Check(s.grid==Grid&&s.cx==east&&
            s.cy==north&&s.span==span,"expected editable grid at the player's real focus");

        Send(new(){action="new",kind="MT",seed=Seed,span=5600});
        var first=View(East,North,Width);
        Anchored(first);
        Check(first.yaw==22&&first.pitch==21,"initial camera");
        Anchored(Send(new(){action="heightmap",partition=true}));
        string folder=Path.Combine(root,"Landscapes");
        string reference=Directory.GetDirectories(folder).Single();
        Validate(reference,first);

        const int x=East-3250,y=North+3250;
        var close=View(x,y,Zoom);
        Anchored(close);
        Check(close.pitch==52&&close.heights.SequenceEqual(first.heights)&&
            close.horizonHeights.SequenceEqual(first.horizonHeights),"northwest camera shifted the tile");
        Validate(reference,close);
        Anchored(Send(new(){action="heightmap",partition=true}));
        string panned=Directory.GetDirectories(folder).Single(dir=>dir!=reference);
        using var json=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(panned,"Terrain.json")));
        double Read(string key)=>json.RootElement.GetProperty(key).GetDouble();
        Check(Read("centerEast")==x&&Read("centerNorth")==y&&Read("spanMetres")==Zoom,
            "export used the tile origin instead of the player's camera");
        Live(Send(new(){action="view"}),x,y,Zoom);
        Anchored(View(East+3250,North-3250,Zoom));
        Live(View(East+4500,North,Zoom),East+4500,North,Zoom);
        Anchored(View(East,North,Width));
        var slope=View(East,North,Width,"slope");
        Live(slope,East,North,Width);
        Check(!slope.naturalView&&slope.horizonGroves.Length==0,"overlay still uses native shading");
        var restored=View(East,North,Width);
        Anchored(restored);
        Check(restored.heights.SequenceEqual(first.heights),"overlay changed the model");

        // The client sends a live brush command, then asks for the native tile again.
        var raised=Send(new(){action="raise",x=East,y=North,radius=80,x2=1});
        Live(raised,East,North,Width);
        Check(raised.heights[Grid*Grid/2]>first.heights[Side*Side/2]+.01,"unchanged center after raise");
        var next=View(East,North,Width);
        Live(next,East,North,Width);
        Check(next.heights.SequenceEqual(raised.heights),"view hid the edit");
        Live(View(x,y,Zoom),x,y,Zoom);
        Console.WriteLine("Alpine partition checks passed. Full and zoomed cameras, export focus, tile edge, overlay, brush and subsequent views.");
    }
}
