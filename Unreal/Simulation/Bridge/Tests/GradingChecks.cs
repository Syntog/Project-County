#if COUNTY_BRIDGE_TESTS
using ProjectCounty.Foundation;

internal static class GradingChecks
{
    static void Check(bool ok,string what)
    {
        if(!ok)throw new InvalidOperationException("Road grade: "+what);
    }

    public static void Run(string root)
    {
        using var player=new CountyController();
        Snapshot Send(Order order)
        {
            order.saveRoot=Path.Combine(root,"Grading");
            if(order.grid==0)order.grid=169;
            var s=player.Handle(order);
            Check(s.ok,order.action+" "+order.kind+" "+s.status);
            return s;
        }
        var start=Send(new(){action="new",kind="starter",span=900});
        double x=start.cx,y=start.cy;
        var bridge=Send(new(){action="road",kind="1-bridge",x=x-300,y=y-200,x2=x+300,y2=y-200,lift=11});
        var supports=bridge.shapes.Where(p=>p.type=="pier").ToList();
        Check(supports.Count>=8&&supports.All(p=>p.z-p.depth>=2&&Math.Abs(p.x2-1)<.0001),"support stations");
        double crossing=supports[supports.Count/2].x;
        var under=Send(new(){action="road",kind="5-surface",x=crossing,y=y-280,x2=crossing,y2=y-120});
        Check(!under.shapes.Any(p=>p.type=="pier"&&Math.Abs(p.x-crossing)<5),"pier in the street below");
        var built=Send(new(){action="road",kind="1-tunnel",x=x-300,y=y-355,x2=x+300,y2=y-355,lift=14,grid=505});
        foreach(var type in new[]{"bridge","tunnel"})
        {
            var pieces=built.shapes.Where(p=>p.type==type).ToArray();
            Check(pieces.Length>2&&pieces.Count(p=>((int)p.yaw&16)!=0)==1&&pieces.Count(p=>((int)p.yaw&32)!=0)==1&&
                ((int)pieces.First().yaw&16)!=0&&((int)pieces.Last().yaw&32)!=0,"missing or repeated "+type+" portal");
            Check(pieces.All(p=>p.x2-p.x>=.001),"zero-length "+type+" segment");
        }
        static double Ground(Snapshot s,double east,double north)
        {
            double unit=s.span/(s.grid-1);
            int i=(int)Math.Round((east-s.cx+s.span*.5)/unit);
            int j=(int)Math.Round((north-s.cy+s.span*.5)/unit);
            return s.heights[j*s.grid+i];
        }
        Check(Ground(built,x,y-355)>built.shapes.First(p=>p.type=="tunnel"&&p.x>=x).z+8,"tunnel cover");
        Check(Ground(built,x,y-200)<built.shapes.First(p=>p.type=="bridge"&&p.x>=x).z-6,"bridge opening");
        var ramps=built.shapes.Where(p=>p.type=="road"&&((int)p.yaw&128)!=0).ToArray();
        Check(ramps.Length>=8,"missing approaches");
        foreach(var p in ramps)
        {
            double gap=(p.z+p.z2)*.5-Ground(built,(p.x+p.x2)*.5,p.y);
            Check(gap>0&&gap<.7,"approach clearance "+gap);
        }
        var near=Send(new(){action="view",cx=x,cy=y-355,span=105,partition=true});
        Check(near.shapes.Any(p=>p.type=="tunnel")&&
            !near.shapes.Any(p=>p.type=="tunnel"&&((int)p.yaw&48)!=0),"a clipped tile invented a portal");
        var distant=Send(new(){action="view",cx=x,cy=y,span=16000});
        Check(!distant.shapes.Any(p=>p.type=="pier"),"distant pier detail");
        foreach(var type in new[]{"bridge","tunnel"})
        {
            var detail=built.shapes.Where(p=>p.type==type).ToArray();
            var remote=distant.shapes.Where(p=>p.type==type).ToArray();
            Check(remote.First().x==detail.First().x&&remote.Last().x2==detail.Last().x2,"moved "+type+" at distance");
        }
        var saved=Send(new(){action="save",name="Structures",span=900,grid=505});
        var restored=Send(new(){action="load",name="Structures",grid=505});
        Check(saved.heights.SequenceEqual(restored.heights)&&
            saved.shapes.Count(p=>p.type=="pier")==restored.shapes.Count(p=>p.type=="pier"),"grade round trip");
        Console.WriteLine("Bridge clearance, piers, tunnel cover, clipped portals, approaches and reloaded terrain passed.");
    }
}
#endif
