using System;
using System.Collections.Generic;
using ProjectCounty.Foundation;
using UnityEditor;
using Debug=UnityEngine.Debug;

public static class MountainRiverCheck
{
    const int N=WorldAtlas.Size;
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("PCW18 rivers: "+message);
    }

    [MenuItem("Project County/Verify Mountain Rivers and Lake Outlets")]
    public static void Verify()
    {
        VerifySlopes(Generate("PCW18-MT-608831-50-50-50-50-R"));
        VerifyLakes(Generate("PCW18-AR-440809-50-50-50-50-R"));
    }

    static GeneratedWorld Generate(string code)
    {
        Require(WorldRecipe.TryParse(code,out var recipe),"unreadable world code");
        var world=GeneratedWorld.Generate(recipe);
        DrainageCheck.Verify(world.Atlas);
        DrainageCheck.VerifyChannels(world.Atlas);
        var rivers=world.Shores.Valleys;
        var streams=world.Shores.Streams;
        float steepest=0;
        void Check(float dx,float dz,float drop)
        {
            float run=MathF.Sqrt(dx*dx+dz*dz);
            Require(drop>=0&&drop<=.12f*run+.001f,"uphill or excessively steep water");
            steepest=Math.Max(steepest,drop/Math.Max(.001f,run));
        }
        for(int i=0;i<rivers.Count;i++)
        {
            var s=rivers[i];
            Check(s.B.X-s.A.X,s.B.Z-s.A.Z,s.A.Level-s.B.Level);
        }
        for(int i=streams.MainSegments;i<streams.Count;i++)
        {
            var s=streams[i];
            Check(s.X1-s.X0,s.Z1-s.Z0,s.H0-s.H1);
            Require(s.R1>=s.R0,"creek narrows downstream");
        }
        Debug.Log($"PCW18 {recipe.TypeName} checked {rivers.Count+streams.Count-streams.MainSegments} reaches. Maximum grade {steepest:P2}.");
        return world;
    }

    static void VerifySlopes(GeneratedWorld world)
    {
        var s=world.Shores.Streams;
        int high=0;
        for(int i=s.MainSegments;i<s.Count;i++)
        {
            var p=s[i];
            if(p.H0>8000)high++;
            if(i%101!=0)continue;
            double x=((double)p.X0+p.X1)/2,z=((double)p.Z0+p.Z1)/2;
            Require(world.Shores.Signed(x,z)>=0,"dry creek");
            float bed=world.Height(x,z);
            Require(bed<(p.H0+p.H1)*.5f+.02f,"exposed bed");
        }
        // The previous network sent 66,594 fine segments above 8 km.
        // Keep substantial lower-valley drainage as the summit fans recede.
        Require(high<5000&&s.Springs>3000&&s.Forks>2000,"missing valleys or excessive summit branching");
        foreach(var (x,z) in new[]{(427339,431058),(423865,478775),(432393,455248)})
            Require(world.Shores.Signed(x,z)<0,"channel on a reported cliff");
        Debug.Log($"PCW18 Mountains passed with {s.Springs} springs, {s.Forks} forks and {high} high alpine creek segments.");
    }

    static void VerifyLakes(GeneratedWorld world)
    {
        // Two lake views and the smaller western pond from build c31974a.
        // Verify the displaced, playable path all the way to the common river.
        var atlas=world.Atlas;
        var rivers=world.Shores.Valleys;
        var map=new TerrainMap(world:world,manualRoadsOnly:true);
        var paths=new Dictionary<int,List<int>>();
        for(int i=0;i<rivers.Count;i++)
        {
            var r=rivers[i];
            if(!paths.TryGetValue(r.From,out var list))paths[r.From]=list=new List<int>();
            list.Add(i);
        }
        int samples=0;
        foreach(int lake in new[]{567+1390*N,556+1396*N,573+1376*N})
        {
            Require(atlas.Water[lake]==2,"missing lake");
            int cursor=lake;
            for(int step=0;cursor!=571+1374*N;step++)
            {
                Require(step<64,"outlet missed the receiving river");
                Require(paths.TryGetValue(cursor,out var path),"outlet ended on land");
                int next=atlas.Drainage.Downstream(cursor);
                foreach(int index in path)
                {
                    var r=rivers[index];
                    Require(r.To==next,"outlet crossed a divide");
                    double dx=r.B.X-r.A.X,dz=r.B.Z-r.A.Z;
                    int count=Math.Max(1,(int)Math.Ceiling(Math.Sqrt(dx*dx+dz*dz)/5));
                    for(int n=0;n<=count;n++)
                    {
                        double x=r.A.X+dx*n/count,z=r.A.Z+dz*n/count;
                        float level=map.WaterLevel(x,z);
                        Require(map.WaterKind(x,z)!=0&&Math.Abs(level-atlas.Surface[lake])<.03f&&
                            world.Height(x,z)<level,"dry gap or step in a lake outlet");
                        samples++;
                    }
                }
                cursor=next;
            }
        }
        foreach(int i in new[]{569+1401*N,564+1400*N,577+1379*N,574+1368*N})
            Require(atlas.Water[i]==3&&atlas.Water[atlas.Drainage.Downstream(i)]==2,"missing lake inlet");
        Debug.Log($"PCW18 Archipelago passed. Four lake inlets and {samples} wet samples on three outlet paths.");
    }
}
