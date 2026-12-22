using System;
using ProjectCounty.Foundation;
using UnityEditor;
using Debug=UnityEngine.Debug;

public static class ShoreCheck
{
    const int N=WorldAtlas.Size;

    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("PCW19 shores: "+message);
    }

    [MenuItem("Project County/Verify Shores and Seafloor")]
    public static void Verify()
    {
        Archipelago(Generate("PCW19-AR-440809-50-50-50-50"));
        Lakes(Generate("PCW19-GL-360183-50-50-50-50"));
        Coast(Generate("PCW19-CO-360183-50-50-50-50"));
    }

    static TerrainMap Generate(string code)
    {
        Require(WorldRecipe.TryParse(code,out var recipe),"unreadable code "+code);
        var world=GeneratedWorld.Generate(recipe);
        Require(world.Coasts!=null,"missing shore survey for "+code);
        return new TerrainMap(world:world,manualRoadsOnly:true);
    }

    static void Archipelago(TerrainMap map)
    {
        var atlas=map.Atlas;
        float Depth(int x,int z)
        {
            double a=(x+.5)*atlas.CellSize,b=(z+.5)*atlas.CellSize;
            Require(atlas.Water[z*N+x]==1&&map.WaterKind(a,b)==1&&map.WaterLevel(a,b)==WaterFlow.SeaLevel,
                $"closed strait at {x},{z}");
            return WaterFlow.SeaLevel-map.World.Height(a,b);
        }
        // Cross each volcanic arc from a submerged saddle into open sea.
        float inner=Depth(433,1402),north=Depth(468,1718);
        float outer=Depth(1014,682),south=Depth(943,308);
        float low=float.MaxValue,high=0;
        foreach(var (x,z) in new[]{(166,1517),(746,1390),(1406,1410),(1964,1318)})
        {
            float h=atlas.Surface[z*N+x];
            low=Math.Min(low,h);
            high=Math.Max(high,h);
        }
        Debug.Log($"PCW19 Archipelago saddle/offshore depths {inner:F1}/{north:F1} and {outer:F1}/{south:F1} m. "+
            $"Cone elevations {low:F0} to {high:F0} m.");
        Require(low>250&&high-low>150,"lost distinct volcanic summits");
        Require(inner>5&&outer>5&&north>inner+80&&south>outer+150,"missing submerged ridge or deep channel");

        // The same lake exit as the PCW18 drainage fixture. Check the playable
        // centreline so a newly raised bank cannot block the outlet.
        const int lake=567+1390*N;
        var rivers=map.World.Shores.Valleys;
        int exits=0;
        for(int i=0;i<rivers.Count;i++)
        {
            var r=rivers[i];
            if(r.From!=lake)continue;
            Require(r.To==atlas.Drainage.Downstream(lake),"displaced lake outlet");
            for(int k=0;k<=8;k++)
            {
                double x=r.A.X+(r.B.X-r.A.X)*k/8.0,z=r.A.Z+(r.B.Z-r.A.Z)*k/8.0;
                float head=map.WaterLevel(x,z);
                Require(map.WaterKind(x,z)!=0&&Math.Abs(head-atlas.Surface[lake])<.03f&&map.World.Height(x,z)<head,
                    "dry gap or water step at lake outlet");
            }
            exits++;
        }
        Require(atlas.Water[lake]==2&&exits>0,"missing Archipelago lake outlet");
    }

    static void Lakes(TerrainMap map)
    {
        var atlas=map.Atlas;
        int flats=0,outlets=0;
        for(int z=2;z<N-2;z++)
        for(int x=2,i=z*N+2;x<N-2;x++,i++)
        {
            if(atlas.Water[i]!=2)continue;
            int next=atlas.Drainage.Downstream(i);
            if(next>=0&&atlas.Water[next]==3)
            {
                Require(atlas.Surface[next]<=atlas.Surface[i],"uphill lake exit");
                outlets++;
            }
            if(x%23!=0||z%23!=0)continue;
            bool flat=true;
            for(int b=-2;b<=2;b++)
            for(int a=-2;a<=2;a++)
                if(atlas.Water[i+b*N+a]!=2||atlas.Surface[i+b*N+a]!=atlas.Surface[i])flat=false;
            if(!flat)continue;
            double u=(x+.72)*atlas.CellSize,v=(z+.35)*atlas.CellSize;
            float level=map.WaterLevel(u,v);
            Require(map.WaterKind(u,v)==2&&Math.Abs(level-atlas.Surface[i])<.01f&&map.World.Height(u,v)<level,
                $"lake plane or bed changed at {x},{z}");
            flats++;
        }
        Debug.Log($"PCW19 Great Lakes checked {flats} open-water samples and {outlets} river outlets.");
        Require(flats>100&&outlets>0,"missing inland lake or drainage");
    }

    static void Coast(TerrainMap map)
    {
        var world=map.World;
        var water=map.Atlas.Water;
        double step=world.CellSize,rockRise=0,coveRise=0;
        int rocks=0,coves=0,beaches=0;
        float maxRock=0;
        // Locate the curved shoreline between neighbouring sea and land
        // centres. Compare the dry rise at equal distances on each profile.
        for(int z=2;z<N-2;z++)
        for(int x=2,i=z*N+2;x<N-2;x++,i++)
        {
            if(water[i]!=1)continue;
            if(water[i+1]==0)Section(x,z,1,0);
            if(water[i-1]==0)Section(x,z,-1,0);
            if(water[i+N]==0)Section(x,z,0,1);
            if(water[i-N]==0)Section(x,z,0,-1);
        }
        rockRise/=Math.Max(1,rocks);
        coveRise/=Math.Max(1,coves);
        Debug.Log($"PCW19 Coastal checked {rocks} headlands (peak rock {maxRock:F2}), {beaches} beaches, "+
            $"{coves} marsh coves. Mean rise over 32 m {rockRise:F2} vs {coveRise:F2} m.");
        Require(rocks>0&&beaches>0&&coves>0,"missing coast profiles");
        Require(rockRise>coveRise+.5,"headlands no steeper than sheltered coves");

        void Section(int col,int row,int dx,int dz)
        {
            // Stay on the open coast, away from lakes and river mouths.
            for(int j=row-2;j<=row+2;j++)
            for(int i=col-2;i<=col+2;i++)
                if(water[j*N+i]>1)return;
            double x=(col+.5)*step,z=(row+.5)*step;
            if(world.Shores.Signed(x,z)<=0||world.Shores.Signed(x+dx*step,z+dz*step)>=0)return;
            double left=0,right=step;
            for(int k=0;k<10;k++)
            {
                double mid=(left+right)*.5;
                if(world.Shores.Signed(x+dx*mid,z+dz*mid)>=0)left=mid;
                else right=mid;
            }
            x+=dx*(left+right)*.5;z+=dz*(left+right)*.5;
            double a=x-32*dx,b=z-32*dz,u=x+32*dx,v=z+32*dz;
            // Exclude narrow tributaries and transects crossing a second bank.
            if(world.Shores.Signed(a,b)<.03||world.Shores.Signed(u,v)>-.03||map.WaterKind(a,b)==3)return;
            var p=world.Coasts.Sample(x,z);
            float rise=world.Height(u,v)-WaterFlow.SeaLevel;
            Require(p.Weight>0&&map.WaterKind(a,b)==1&&map.WaterKind(u,v)==0&&
                world.Fertility(a,b)<0&&world.Fertility(u,v)>=0&&world.Height(a,b)<WaterFlow.SeaLevel&&rise>0,
                $"land and water disagree near {x:F0},{z:F0}");
            maxRock=Math.Max(maxRock,p.Rock);
            if(p.Rock>.4f&&p.Shelter<.5f){rocks++;rockRise+=rise;}
            else if(p.Marsh>.5f&&p.Shelter>.6f){coves++;coveRise+=rise;}
            else if(p.Rock<.2f&&p.Marsh<.2f)beaches++;
        }
    }
}
