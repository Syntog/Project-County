#if COUNTY_BRIDGE_TESTS
using ProjectCounty.Foundation;

internal static class StreamingChecks
{
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Streaming | "+message);
    }

    public static void Pan(string root)
    {
        using var player=new CountyController();
        Snapshot Send(Order order)
        {
            order.saveRoot=Path.Combine(root,"Streaming");
            var s=player.Handle(order);
            Check(s.ok,s.status);
            return s;
        }
        var start=Send(new(){action="new",kind="starter",span=1000,grid=129});
        foreach(int n in new[]{169,505})
        {
            Snapshot View(double x,double z,string layers="")=>Send(new(){action="view",cx=x,cy=z,
                span=1000,grid=n,partition=true,horizon=true,layers=layers});
            var first=View(start.cx,start.cy);
            var heights=(float[])first.heights.Clone();
            var colors=(int[])first.colors.Clone();
            double d=first.span*.25;
            foreach(var (dx,dz) in new[]{(1,0),(1,-1),(-1,1),(0,0)})
            {
                double x=first.cx+dx*d,z=first.cy+dz*d;
                var pan=View(x,z);
                Check(pan.grid==n&&pan.cx==x&&pan.cy==z,"missed a snapped pan");
                // Evict the cache before asking for the exact same window directly.
                Send(new(){action="view",cx=x,cy=z,span=1000,grid=33});
                var fresh=Send(new(){action="view",cx=x,cy=z,span=pan.span,grid=n});
                Check(pan.heights.SequenceEqual(fresh.heights) && pan.colors.SequenceEqual(fresh.colors) &&
                    pan.water.SequenceEqual(fresh.water),"reused samples differ from fresh "+n+" terrain");
            }
            Check(first.heights.SequenceEqual(heights)&&first.colors.SequenceEqual(colors),"mutated a retained frame");
            var baseView=View(start.cx,start.cy);
            var borders=View(start.cx,start.cy,"counties,states,cities");
            // A paused simulation can still finish sampling new water pages.
            for(int retry=0;retry<12 && !ReferenceEquals(baseView.water,borders.water);retry++)
            {
                baseView=View(start.cx,start.cy);
                borders=View(start.cx,start.cy,"counties,states,cities");
            }
            Check(borders.naturalView&&borders.grid==n && ReferenceEquals(baseView.heights,borders.heights) &&
                ReferenceEquals(baseView.colors,borders.colors) && ReferenceEquals(baseView.water,borders.water) &&
                baseView.horizonGroves.SequenceEqual(borders.horizonGroves) &&
                borders.shapes.Where(StaticShape).SequenceEqual(baseView.shapes.Where(StaticShape)),
                "boundaries changed the ground or forest");
            var tint=View(start.cx,start.cy,"cities,fertility");
            Check(tint.naturalView&&tint.grid==n&&tint.span==borders.span &&
                ReferenceEquals(tint.heights,borders.heights)&&tint.colors.SequenceEqual(colors)&&
                tint.analysis.Length==n*n&&tint.analysis.Any(c=>c!=0),
                "soil tint moved the terrain or lost its colors under lines");
            var roads=View(start.cx,start.cy,"roadnet");
            Check(roads.shapes.Any(s=>s.type=="stroke"&&s.height==1&&s.yaw==7&&s.width>0&&s.width<roads.cameraSpan*.001),
                "road diagnostics lost their thin centerlines");
            var slope=Send(new(){action="view",cx=start.cx,cy=start.cy,span=1000,grid=n,partition=true,overlay="slope"});
            Check(!slope.naturalView&&ReferenceEquals(slope.heights,borders.heights)&&
                !slope.colors.SequenceEqual(tint.colors),"changing survey ramp resampled the ground or lost the tint");
            var restored=View(start.cx,start.cy);
            Check(restored.naturalView&&restored.analysis.Length==0&&ReferenceEquals(restored.heights,borders.heights)&&
                restored.colors.SequenceEqual(colors),"stale survey after clearing layers");
            var edit=Send(new(){action="raise",x=start.cx,y=start.cy-220,radius=80,grid=n,partition=true});
            Check(!edit.heights.SequenceEqual(restored.heights),"cached a terrain stroke away");
            var undone=Send(new(){action="undo",grid=n,partition=true});
            Check(undone.heights.SequenceEqual(restored.heights),"stale grade after undo");
        }
        Console.WriteLine("Passed snapped pan, road grade, overlay, stroke and replay-buffer checks.");

        foreach(var (pitch,width) in new[]{(-89,28), (0,850), (90,12000)})
        {
            var view=Send(new(){action="view",pitch=pitch,yaw=33,span=width,partition=true});
            Check(view.pitch==pitch&&view.yaw==33&&view.cameraSpan==width,"free camera angles or span clamped");
            var save=Send(new(){action="save"});
            Check(save.pitch==pitch&&save.yaw==33,"an order without a camera changed orientation");
            Send(new(){action="view",pitch=42,yaw=-45,span=500});
            var reload=Send(new(){action="load"});
            Check(reload.pitch==pitch&&reload.yaw==33&&reload.cameraSpan==width,"camera changed on load");
        }
        Console.WriteLine("Passed free camera horizon, upward and top-down save checks.");
    }

    // Access lanes belong to live household geometry, outside the road cache.
    static bool StaticShape(Shape s)=>s.type=="tree" || (s.type=="road" && ((int)s.yaw&64)==0);

    public static void Rivers(CountyController player,Snapshot start)
    {
        Snapshot Wide()=>player.Handle(new Order{action="view",grid=169,partition=true,
            cx=start.extent*.5,cy=start.extent*.5,span=start.extent});
        var world=Wide();
        var lines=world.shapes.Where(p=>p.type=="river").ToArray();
        Check(world.ok && lines.Length is >0 and <=24000 && world.shapes.Count<=300000 &&
              lines.All(p=>p.width>=0&&p.depth>=0&&(p.x!=p.x2||p.y!=p.y2)),"invalid regional river geometry");
        Check(world.RenderWater.Length==world.water.Length &&
              world.RenderWater.Zip(world.water).All(pair=>pair.First==pair.Second ||
                  (pair.First==-9999f&&pair.Second>-9000f)),"river overlay invented water levels");
        var again=Wide();
        Check(again.ok&&again.shapes.Count(p=>p.type=="river")==lines.Length &&
              again.RenderWater.SequenceEqual(world.RenderWater),"unstable regional rivers");
        var back=player.Handle(new Order{action="view",grid=start.grid,cx=start.cameraX,cy=start.cameraY,
            span=start.cameraSpan,yaw=start.yaw,pitch=start.pitch});
        Check(back.ok&&back.seconds==start.seconds&&back.seed==start.seed,"regional view changed simulation");
        Console.WriteLine($"Passed {lines.Length} regional river strips and source water checks.");
    }
}
#endif
