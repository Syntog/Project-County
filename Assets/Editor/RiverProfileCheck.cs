using System;
using ProjectCounty.Foundation;
using UnityEditor;
using Debug=UnityEngine.Debug;

public static class RiverProfileCheck
{
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Coastal river regression: "+message);
    }

    // Five Coastal reports from build 2b91691. Check the same physical
    // ground used by the player, independently of the current camera LOD.
    [MenuItem("Project County/Verify Coastal River Profiles")]
    public static void Verify()
    {
        Require(WorldRecipe.TryParse("PCW17-CO-147850-50-50-50-50-R",out var recipe),"missing recipe");
        var world=GeneratedWorld.Generate(recipe);
        var streams=world.Shores.Streams;
        var map=new TerrainMap(world:world,manualRoadsOnly:true);
        DrainageCheck.Verify(world.Atlas);
        DrainageCheck.VerifyChannels(world.Atlas);
        int wet=0;
        for(int i=streams.MainSegments;i<streams.Count;i++)
        {
            var s=streams[i];
            Require(s.H1<=s.H0,"uphill creek");
            if(i%113!=0)continue;
            double x=((double)s.X0+s.X1)/2,z=((double)s.Z0+s.Z1)/2;
            Require(map.WaterKind(x,z)==3&&world.Height(x,z)<map.WaterLevel(x,z),"broken or dry creek");
            wet++;
        }
        Require(wet>1000,"too few creek sections");

        // The nearest real channel at each of the three reported raised
        // reaches must be lower than both banks beyond the immediate lip.
        foreach(var (x,z) in new[]{(451566,418606),(450447,418577),(446536,416604)})
        {
            int nearest=-1;
            double best=150*150;
            for(int i=streams.MainSegments;i<streams.Count;i++)
            {
                var s=streams[i];
                double a=s.X0-x,b=s.Z0-z,d=a*a+b*b;
                if(d<best){best=d;nearest=i;}
            }
            Require(nearest>=0,"lost a tributary");
            var reach=streams[nearest];
            double dx=reach.X1-reach.X0,dz=reach.Z1-reach.Z0;
            double length=Math.Sqrt(dx*dx+dz*dz);
            float water=map.WaterLevel(reach.X0,reach.Z0);
            Require(map.WaterKind(reach.X0,reach.Z0)==3,"missing channel at reported bank");
            foreach(int side in new[]{-1,1})
            foreach(int distance in new[]{40,80,130,180,220})
            {
                double offset=side*(reach.R0+distance)/length;
                double u=reach.X0+dz*offset,v=reach.Z0-dx*offset;
                Require(map.WaterKind(u,v)==0&&world.Height(u,v)>water,"perched stream at "+x+", "+z);
            }
        }

        // The old abrupt transition followed the edge of the fine lookup
        // halo. Sweep the full confluence, including the submerged bed.
        float maxStep=0;
        for(int x=450889;x<=451401;x++)
        for(int z=418999;z<=419511;z++)
        {
            float h=world.Height(x,z);
            maxStep=Math.Max(maxStep,Math.Abs(world.Height(x+.5,z)-h));
            maxStep=Math.Max(maxStep,Math.Abs(world.Height(x,z+.5)-h));
        }
        Require(maxStep<.5f,"discontinuous bank or bed at the confluence");
        Debug.Log($"PCW17 Coastal passed. {wet} creek samples, three bank profiles, largest half-metre step {maxStep:F3} m.");
    }
}
