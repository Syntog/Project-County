#if COUNTY_BRIDGE_TESTS
using ProjectCounty.Foundation;

internal static class CrossingChecks
{
    public static void Run(string root,bool loopback)
    {
        using var player=new CountyController();
        static void Check(bool ok,string reason)
        {
            if(!ok)throw new InvalidOperationException("Granite Narrows "+reason);
        }
        Snapshot Send(Order order)
        {
            order.saveRoot=Path.Combine(root,"Narrows");
            order.grid=169;
            var frame=player.Handle(order);
            Check(frame.ok,order.action+" "+frame.status);
            return frame;
        }
        var preview=Send(new(){action="worldpreview",kind="crossing"});
        var start=Send(new(){action="new",kind="crossing",span=5600});
        Check(start.roads==8&&start.cameraX==preview.cx&&start.cameraY==preview.cy&&start.cameraSpan<1000,
            "preview does not match the opening view");
        var mid=start.grid*start.grid/2;
        var deck=start.shapes.First(s=>s.type=="bridge"&&s.x<=start.cx&&s.x2>=start.cx);
        Check(start.water[mid]>start.heights[mid]&&deck.z>start.water[mid]+20,"bridge opening");
        var wide=Send(new(){action="view",span=2400});
        var portals=wide.shapes.Where(s=>s.type=="tunnel").ToArray();
        Check(portals.Length>0&&portals.Last().x2-portals.First().x>300,"ridge tunnel");
        Check(wide.shapes.Any(s=>s.type=="road"&&((int)s.yaw&1)!=0),"missing junction");
        var x=(portals.Last().x2+portals.First().x)*.5;
        var ridge=Send(new(){action="view",cx=x,cy=start.cy,span=300});
        Check(ridge.heights[mid]>portals.First().z+50,"missing rock over the tunnel");
        Send(new(){action="save",name="Ridge"});
        var removed=Send(new(){action="demolish",x=start.cx,y=start.cy,cx=start.cx,cy=start.cy,span=600});
        Check(removed.roads==start.roads-1&&!removed.shapes.Any(s=>s.type=="bridge"),"bridge removal");
        var restored=Send(new(){action="load",name="Ridge"});
        Check(restored.roads==start.roads&&restored.mapTitle=="Granite Narrows"&&restored.cameraX==x&&
            restored.heights.SequenceEqual(ridge.heights),"save round trip");
        Console.WriteLine("Granite Narrows preview, bridge, tunnel, junction, demolition and reload passed.");
        if(!loopback)return;
        Send(new(){action="new",kind="classic"});
        Send(new(){action="save",name="Coast"});
        Send(new(){action="load",name="Ridge"});
        using var guest=new CountyController();
        var port=int.Parse(Send(new(){action="host"}).network.Split('|')[1]);
        guest.Handle(new Order{action="new",kind="classic",saveRoot=Path.Combine(root,"NarrowsGuest")});
        var join=guest.Handle(new Order{action="join",name="127.0.0.1",value=port});
        Check(join.ok,join.status);
        void WaitForMap(bool crossing)
        {
            var deadline=Environment.TickCount64+15000;
            while(Environment.TickCount64<deadline)
            {
                Send(new(){action="sync",grid=33});
                var g=guest.Handle(new Order{action="sync",grid=33});
                Check(g.ok,g.status);
                if(g.network.Contains("Connected to host")&&g.mapTitle==(crossing?"Granite Narrows":"Cedar Coast")&&
                    (crossing?g.roads==start.roads&&g.cameraX==start.cameraX&&g.cameraY==start.cameraY&&
                        g.shapes.Any(s=>s.type=="tree")&&g.shapes.Any(s=>s.type=="bridge"):g.roads==0))return;
                Thread.Sleep(15);
            }
            throw new TimeoutException("Granite Narrows failed to synchronize.");
        }
        WaitForMap(true);
        Send(new(){action="load",name="Coast"});
        WaitForMap(false);
        Send(new(){action="load",name="Ridge"});
        WaitForMap(true);
        Console.WriteLine("Granite Narrows guest arrival and host replacement in both directions passed.");
    }
}
#endif
