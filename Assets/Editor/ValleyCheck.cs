using System;
using System.Collections.Generic;
using ProjectCounty.Foundation;
using UnityEditor;
using Debug=UnityEngine.Debug;

public static class ValleyCheck
{
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("River valley "+message);
    }

    [MenuItem("Project County/Verify River Valleys")]
    public static void Verify()
    {
        Require(RiverValleys.FloorWidth(10000,.002f)>RiverValleys.FloorWidth(10000,.06f)*3&&
            RiverValleys.FloorWidth(10000,.002f)>RiverValleys.FloorWidth(1000,.002f),"floor does not respond to grade and area");
        Require(WorldRecipe.TryParse("PCW16-RV-004812-84-36-67-50",out var recipe),"invalid test recipe");
        var world=GeneratedWorld.Generate(recipe);
        var channels=world.Shores.Valleys;
        var map=new TerrainMap(world:world);
        DrainageCheck.Verify(world.Atlas);
        int bends=0,steeper=0,seams=0,forks=0,outlets=0;
        var joins=new Dictionary<(float,float),RiverValleys.Station>();
        double tile=TerrainMap.TileResolution*TerrainMap.Spacing;
        for(int i=0;i<channels.Count;i++)
        {
            var r=channels[i];
            var a=r.A;var b=r.B;
            Require(b.Level<=a.Level&&a.Width>0&&a.Depth>0&&a.Radius>0,"invalid downstream section");
            if(r.From>=0&&world.Atlas.Water[r.From]==2)outlets++;
            if(r.To>=0&&world.Atlas.Water[r.To]==3&&b.Radius<300)
            {
                if(joins.TryGetValue((b.X,b.Z),out var other))
                {
                    Require(other.Level==b.Level&&other.Depth==b.Depth&&other.Width==b.Width&&other.Radius==b.Radius,
                        "mismatched tributary junction");
                    forks++;
                }
                else joins.Add((b.X,b.Z),b);
            }

            // Cross the finest real tile boundary on a slant. Probe both
            // sides through the gameplay samplers, including the submerged bed.
            double dx=b.X-a.X,dz=b.Z-a.Z;
            double Edge(double x,double y)=>Math.Floor(x/tile)==Math.Floor(y/tile)?-1:
                (Math.Floor(Math.Max(x,y)/tile)*tile-x)/(y-x);
            double t=Math.Max(Edge(a.X,b.X),Edge(a.Z,b.Z));
            if(t>.001&&t<.999&&i%29==0)
            {
                var x=a.X+dx*t;var z=a.Z+dz*t;
                float head=map.WaterLevel(x,z),bed=world.Height(x,z);
                Require(map.WaterKind(x,z)==3&&Math.Abs(head-(a.Level+t*(b.Level-a.Level)))<.015&&bed<head,
                    "dry or raised channel at a tile edge");
                double u=x+dx*.0001,v=z+dz*.0001;
                Require(Math.Abs(world.Height(u,v)-bed)<.1&&map.WaterLevel(u,v)<=head+.01,"step at a tile edge");
                seams++;
            }
            if(a.Radius>310&&Math.Abs(a.Bend)>.55&&b.Bend*a.Bend>0)
            {
                // Start at the centreline, find each displaced shore and
                // measure the actual rise 25 metres back from the water.
                double length=Math.Sqrt(dx*dx+dz*dz);
                double nx=-dz/length*Math.Sign(a.Bend),nz=dx/length*Math.Sign(a.Bend);
                double Rise(int side)
                {
                    double low=0,high=a.Radius*2+300;
                    double X(double d)=>a.X+nx*side*d;
                    double Z(double d)=>a.Z+nz*side*d;
                    for(int j=0;j<16;j++)
                    {
                        double mid=(low+high)*.5;
                        if(map.WaterKind(X(mid),Z(mid))!=0)low=mid;else high=mid;
                    }
                    return world.Height(X(high+25),Z(high+25))-map.WaterLevel(X(low),Z(low));
                }
                double inner=Rise(1),outer=Rise(-1);
                if(outer>inner+.35)steeper++;
                bends++;
            }
        }

        var streams=world.Shores.Streams;
        Require(streams.ReferenceCount<(1<<24),"stream index exceeds GPU precision");
        for(int i=0;i<streams.Count;i++)
        {
            var s=streams[i];
            Require(s.H1<=s.H0,"headwater runs uphill");
            if(i%181!=0)continue;
            double x=((double)s.X0+s.X1)*.5,z=((double)s.Z0+s.Z1)*.5;
            Require(map.WaterKind(x,z)!=0&&Math.Abs(map.WaterLevel(x,z)-(s.H0+s.H1)*.5)<.05,
                "dry or mismatched tributary");
        }
        Debug.Log($"PCW16 checked {seams} tile edges, {forks} tributary joins, {outlets} lake outflows, "+
            $"{steeper} of {bends} measured outside banks steeper, {streams.Count} stream segments.");
        Require(seams>100&&forks>100&&outlets>0,"missing tile or junction coverage");
        Require(bends>=20&&steeper>.65*bends,"outside banks are not consistently steeper");
        CheckGorges();
        CheckLakeBends();
    }

    static void CheckLakeBends()
    {
        Require(WorldRecipe.TryParse("PCW16-GL-742196-80-100-50-50",out var recipe),"invalid lake recipe");
        var world=GeneratedWorld.Generate(recipe);
        // The same lake outlet used in the player captures. Two nearby arms
        // must share a continuous terrace where their profiles overlap.
        float largest=0;
        foreach(var (x,z) in new[]{(695737,110540),(695703,110380),(695786,110760),(694797,109939),(695761,109703)})
        for(int i=-48;i<=48;i++)
        for(int j=-48;j<=48;j++)
        {
            double u=x+i*.5,v=z+j*.5;
            float height=world.Height(u,v);
            largest=Math.Max(largest,Math.Abs(world.Height(u+.5,v)-height));
            largest=Math.Max(largest,Math.Abs(world.Height(u,v+.5)-height));
        }
        Require(largest<.25f,"a step between adjacent bends cuts through a lake peninsula");
        Debug.Log($"PCW16 lake outlet, largest half-metre bank step {largest:F3} m.");
    }

    static void CheckGorges()
    {
        Require(WorldRecipe.TryParse("PCW16-MT-360183-50-50-50-50",out var recipe),"invalid mountain recipe");
        var world=GeneratedWorld.Generate(recipe);
        var channels=world.Shores.Valleys;
        int profiles=0;
        float largest=0;
        // The narrowest profiles end partway through the shore filter.
        // Walk across both banks in metres to catch a switch to raw terrain.
        for(int i=0;i<channels.Count;i+=17)
        {
            var r=channels[i];
            var a=r.A;
            if(a.Gorge<.7f||a.Radius<100)continue;
            double dx=r.B.X-a.X,dz=r.B.Z-a.Z,length=Math.Sqrt(dx*dx+dz*dz);
            for(int side=-1;side<=1;side+=2)
            {
                float previous=0;
                for(int j=0;j<265;j++)
                {
                    double d=side*(a.Radius+j);
                    float height=world.Height(a.X-d*dz/length,a.Z+d*dx/length);
                    if(j>0)largest=Math.Max(largest,Math.Abs(previous-height));
                    previous=height;
                }
                profiles++;
            }
        }
        Require(profiles>1000&&largest<10,"ledge at a mountain bank");

        // A rounded spring next to a lower lake must stay on its own slope.
        var streams=world.Shores.Streams;
        var map=new TerrainMap(world:world);
        int springs=0;
        for(int i=0;i<streams.Count;i++)
        {
            var s=streams[i];
            if(s.R0!=0)continue;
            Require(map.WaterKind(s.X0,s.Z0)!=0&&Math.Abs(map.WaterLevel(s.X0,s.Z0)-s.H0)<.01,
                "a spring was displaced into another basin");
            springs++;
        }
        Require(springs>0,"missing springs");
        Debug.Log($"PCW16 verified {springs} mountain springs and {profiles} gorge profiles.");
    }
}
