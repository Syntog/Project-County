using System.Text.Json;
using ProjectCounty.Foundation;
using static AlpineChecks;

// dotnet run -c Release --project Simulation/NativeLandscape -- --test-partition
// Both exports and all edits belong to a disposable player, independent of cook inputs.
internal static class PartitionChecks
{
    const int Grid=129,Zoom=1150,Standard=169;
    static void Check(bool ok,string reason)
    {
        if(!ok)throw new InvalidDataException("Partition: "+reason);
    }

    public static void Run(string root)
    {
        UnityEngine.Application.UseLoopbackProfile(Path.Combine(root,"Profile"));
        Alpine(root);
        Generated(root);
        Multiplayer(root);
    }

    static void Moving(Snapshot s,double x,double y,double span,int grid=Standard)
    {
        Check(s.cameraX==x&&s.cameraY==y&&s.cameraSpan==span,"camera inherited the display window");
        Check(s.naturalView&&s.grid==grid&&s.heights.Length==grid*grid&&s.colors.Length==grid*grid&&
            s.water.Length==grid*grid&&s.heights.All(float.IsFinite)&&s.water.All(float.IsFinite),
            $"invalid moving grid {s.grid} for {s.seed}");
        Check(s.span>=Math.Min(s.extent,1.5*span)&&s.span<=Math.Min(s.extent,1.875*span),
            $"window {s.span} too large or small for {span}");
        double half=s.span*.5;
        foreach(var (display,camera) in new[]{(s.cx,x),(s.cy,y)})
        {
            Check(display>=half&&display<=s.extent-half,"frame crosses map edge");
            Check(Math.Abs(display-camera)+span*.5<=half,"camera outside sampled frame");
            Check(display==half||display==s.extent-half||display%(s.span*.25)==0,"unsnapped window");
        }
    }

    static void Alpine(string root)
    {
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
        Moving(View(East+4500,North,Zoom),East+4500,North,Zoom);
        Moving(View(East,North,640),East,North,640);
        Anchored(View(East,North,Width));
        var slope=View(East,North,Width,"slope");
        Live(slope,East,North,Width);
        Check(!slope.naturalView&&slope.horizonGroves.Length==0,"overlay still uses native shading");
        var restored=View(East,North,Width);
        Anchored(restored);
        Check(restored.heights.SequenceEqual(first.heights),"overlay changed the model");

        var raised=Send(new(){action="raise",partition=true,x=East,y=North,radius=80,x2=1});
        Anchored(raised);
        Check(raised.heights[Side*Side/2]>first.heights[Side*Side/2]+.01,"unchanged center after raise");
        var next=View(East,North,Width);
        Anchored(next);
        Check(next.heights.SequenceEqual(raised.heights),"view hid the edit");
        Anchored(View(x,y,Zoom));
        Console.WriteLine("Alpine tile verified, including export focus, both corners, close zoom, overlays and live edits.");
    }

    static Snapshot Send(CountyController player,string root,Order o)
    {
        o.saveRoot=root;
        o.partition=true;
        if(o.grid==0)o.grid=Grid;
        var s=player.Handle(o);
        Check(s.ok,o.action+" "+s.status);
        return s;
    }

    static void Generated(string root)
    {
        using var player=new CountyController();
        Snapshot Frame(Order o)=>Send(player,root,o);
        Snapshot View(double x,double y,double span,int grid=Grid)=>
            Frame(new(){action="view",cx=x,cy=y,span=span,grid=grid,yaw=31,pitch=49});
        var plains=Frame(new(){action="new",kind="PL",seed="171842",span=800});
        Check(plains.grid==Grid&&plains.span==800&&plains.extent==402336&&plains.seed.StartsWith("PCW21-PL-171842"),"new camera reset");
        const double x=100128.75,y=348210.25,zoom=432;
        var first=View(x,y,zoom);
        Moving(first,x,y,zoom);
        var adjacent=View(x+1,y+1,zoom+1);
        Check(ReferenceEquals(first.heights,adjacent.heights),"small motion resampled the frame");
        var shifted=View(x+first.span*.25,y,zoom);
        Check(shifted.cx==first.cx+first.span*.25&&shifted.cy==first.cy,"incorrect lattice step");
        for(int row=0;row<Standard;row++)
        for(int col=0;col<Standard-42;col++)
            Check(first.heights[row*Standard+col+42]==shifted.heights[row*Standard+col],"overlap mismatch");
        Moving(View(x,y,zoom,257),x,y,zoom,Side);
        Moving(View(x,y,zoom,200),x,y,zoom);
        var overlay=Frame(new(){action="view",kind="elevation"});
        Check(!overlay.naturalView&&overlay.grid==Grid&&overlay.cx==x&&overlay.cy==y&&overlay.span==zoom,
            "view-kind overlay was snapped");

        var raised=Frame(new(){action="raise",x=x,y=y,radius=80,x2=1});
        Moving(raised,x,y,zoom);
        Check(!raised.heights.SequenceEqual(first.heights),"brush retained stale samples");
        Check(Frame(new(){action="undo"}).heights.SequenceEqual(first.heights),"undo lost original heights");
        Check(Frame(new(){action="redo"}).heights.SequenceEqual(raised.heights),"redo lost brush change");
        Frame(new(){action="save",name="Moving"});
        View(x+3000,y-4000,1200);
        var loaded=Frame(new(){action="load",name="Moving"});
        Check(loaded.grid==Grid&&loaded.cx==x&&loaded.cy==y&&loaded.span==zoom&&loaded.yaw==31&&
            loaded.pitch==49&&loaded.seed==plains.seed,"save moved camera to display lattice");
        Check(Frame(new(){action="view"}).heights.SequenceEqual(raised.heights),"reload lost edit");

        var river=Frame(new(){action="new",kind="RV",seed="762045",span=1000});
        Check(river.seed.StartsWith("PCW21-RV-762045")&&river.grid==Grid&&river.extent==plains.extent,"second recipe");
        double edge=river.extent;
        Moving(View(14,14,28),14,14,28);
        Moving(View(edge-2000,edge-2000,4000),edge-2000,edge-2000,4000);
        Moving(View(edge*.5,edge*.5,edge),edge*.5,edge*.5,edge);
        Console.WriteLine("Plains and river windows verified, including frame reuse, resolution, edges, full extent, undo, redo and reload.");
    }

    static void Multiplayer(string root)
    {
        using var host=new CountyController();
        using var guest=new CountyController();
        Snapshot Host(Order o)=>Send(host,root,o);
        Snapshot Guest(Order o)=>Send(guest,Path.Combine(root,"Guest"),o);
        const int zoom=1000;
        var starter=Host(new(){action="new",kind="starter",span=zoom});
        double x=starter.cx,y=starter.cy;
        var world=Host(new(){action="host"});
        Moving(world,x,y,zoom);
        Check(world.roads>0&&world.shapes.Any(s=>s.type=="road"),"missing road network");
        int port=int.Parse(world.network.Split('|')[1]);
        Guest(new(){action="join",name="127.0.0.1",value=port,span=zoom});
        long deadline=Environment.TickCount64+30000;
        while(true)
        {
            var source=Host(new(){action="sync"});
            var remote=Guest(new(){action="sync"});
            if(remote.network.Contains("Connected to host")&&source.network.Contains("2/8")&&
               remote.roads==source.roads)break;
            Check(Environment.TickCount64<deadline,"loopback session timeout");
            Thread.Sleep(20);
        }
        var replica=Guest(new(){action="view",cx=x,cy=y,span=zoom});
        Moving(replica,x,y,zoom);
        Check(replica.heights.SequenceEqual(world.heights),"guest display disagrees with host");
        var added=Host(new(){action="road",kind="5",x=x-390,y=y+220,x2=x+450,y2=y+220});
        Moving(added,x,y,zoom);
        Check(added.roads==world.roads+1&&!ReferenceEquals(added.heights,world.heights),"road did not invalidate terrain");
        Check(Guest(new(){action="disconnect"}).grid==Grid,"offline camera reset");
        Host(new(){action="disconnect"});
        Console.WriteLine("Starter roads and local host/guest frames verified.");
    }
}
