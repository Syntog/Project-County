#if COUNTY_UNREAL
// CountyCore includes the bridge sources. Keep the native sampler internal to the host.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("CountyBridgeTests")]
#elif COUNTY_BRIDGE_TESTS
using ProjectCounty.Foundation;

internal static class TerrainLabChecks
{
    const int N=WorldAtlas.Size,PreviewSize=512;
    static bool Elevation(float v)=>v is >=TerrainMap.MinHeight and <=TerrainMap.MaxHeight;
    static bool Unit(float v)=>v is >=0 and <=1;
    static bool Close(float a,float b)=>Math.Abs(a-b)<=.02f;

    // Independent reference from Terrain Lab's TL8 LAB_SCALE probes, seed
    // 360183 at default settings. The same window was measured at 1 km and
    // 1,000 miles. The 250-mile game must preserve its physical elevations.
    static void CheckReferenceSite(LabTerrainField lab,string kind,double centre)
    {
        if(kind is not ("AR" or "MT"))return;
        (float origin,float low,float high)=kind=="AR"?(1.123f,-23.826f,11.910f):(1149.127f,980.588f,1207.915f);
        float ElevationAt(int x,int z)=>lab.Height(centre+x*32,centre+z*32)-WaterFlow.SeaLevel;
        float min=float.MaxValue,max=float.MinValue;
        for(int z=-12;z<=12;++z)
        for(int x=-12;x<=12;++x)
        {
            float h=ElevationAt(x,z);
            min=Math.Min(min,h);
            max=Math.Max(max,h);
        }
        if(!Close(ElevationAt(0,0),origin)||!Close(min,low)||!Close(max,high))
            throw new InvalidDataException($"{kind} disagrees with the standalone TL8 survey at 360183. " +
                $"Origin {ElevationAt(0,0)}, min {min}, max {max}.");
    }

    // Keep only the reference raster and a playable site, so the first native
    // field can be collected while the controller builds an independent draft.
    static (float[] raster,double east,double north,LabTerrainPoint site) Reference(WorldRecipe recipe)
    {
        var atlas=WorldAtlas.Generate(recipe);
        using var lab=atlas.Lab??throw new InvalidDataException(recipe.Code+" did not use Terrain Lab");
        double step=atlas.CellSize;
        if(atlas.ExtentMetres!=402336||step*N!=atlas.ExtentMetres)
            throw new InvalidDataException(recipe.Code+" has an incorrect survey extent");
        CheckReferenceSite(lab,recipe.type,atlas.ExtentMetres*.5);
        int site=(N*3/5)*N+N/3;
        for(int i=0;i<N*N;i++)
        {
            if(!Elevation(atlas.Ground[i])||!Elevation(atlas.Surface[i])||atlas.Surface[i]<atlas.Ground[i]||
               atlas.Water[i]>3||atlas.Forest[i]>100||(atlas.Water[i]==0?atlas.Fertility[i]>100:atlas.Fertility[i]!=255))
                throw new InvalidDataException($"{recipe.Code} invalid survey cell {i}");
            // Prefer a stream to check the playable water stage, clear of camera clamping.
            if(atlas.Water[i]>atlas.Water[site]&&i%N>0&&i%N<N-1&&i/N>0&&i/N<N-1)site=i;
        }

        // Include both outer rows and columns. Native north and atlas row
        // orientation must agree even at the corners of the map.
        for(int j=0;j<=32;j++)
        for(int k=0;k<=32;k++)
        {
            int x=k*(N-1)/32,z=j*(N-1)/32,i=z*N+x;
            double e=(x+.5)*step,n=(z+.5)*step;
            byte kind=lab.WaterAt(e,n,out float stage,out float ground);
            var p=lab.Sample(e,n);
            // Even a rapids channel is bounded by 1.55 * (0.38 + 2.1) m/s.
            if(!Elevation(p.Ground)||!Elevation(p.Stage)||!Elevation(p.Surface)||p.Slope<0||!float.IsFinite(p.Slope)||
               !Unit(p.Moisture)||!Unit(p.Fertility)||!Unit(p.Cover)||p.Biome>6||p.Water>3||
               !(p.FlowX*p.FlowX+p.FlowZ*p.FlowZ<=16)||((p.Water!=0)!=(p.Stage>p.Ground))||
               kind!=p.Water||!Close(stage,p.Stage)||!Close(ground,p.Ground)||
               !Close(p.Ground,atlas.Ground[i])||p.Water!=atlas.Water[i]||!Close(p.Surface,atlas.Surface[i]))
                throw new InvalidDataException($"{recipe.Code} native sample disagrees at cell ({x}, {z})");
        }
        // The overview is streamed north first, with a cell from the centre of each block.
        const int stride=N/PreviewSize;
        var raster=new float[PreviewSize*PreviewSize];
        for(int row=0;row<PreviewSize;row++)
        for(int col=0;col<PreviewSize;col++)
            raster[row*PreviewSize+col]=atlas.Ground[((PreviewSize-1-row)*stride+stride/2)*N+col*stride+stride/2];
        double east=(site%N+.5)*step,north=(site/N+.5)*step;
        return (raster,east,north,lab.Sample(east,north));
    }

    public static void Run(Func<Order,Snapshot> send)
    {
        var previous=new List<float[]>();
        foreach(string kind in new[]{"CO","PL","MT","RH","GL","RV","AR","MX"})
        {
            var recipe=new WorldRecipe{type=kind,seed=360183};
            var expected=Reference(recipe);
            var preview=send(new(){action="worldpreview",kind=kind,seed="360183",value=1});
            if(preview.seed!=recipe.Code||preview.extent!=402336||preview.grid!=PreviewSize||
               !preview.heights.SequenceEqual(expected.raster)||previous.Any(h=>h.SequenceEqual(preview.heights)))
                throw new InvalidDataException(recipe.Code+" repeated a different preset or changed during regeneration");
            previous.Add(preview.heights);
            // At 16 m per vertex the playable sample uses physical channel widths.
            var play=send(new(){action="new",kind=kind,seed=preview.seed,value=1,x=expected.east,y=expected.north,
                grid=17,span=256});
            const int center=8*17+8;
            if(play.seed!=preview.seed||play.extent!=preview.extent||play.cx!=expected.east||play.cy!=expected.north||
               play.grid!=17||!Close(play.heights[center],expected.site.Ground)||
               !Close(play.water[center],expected.site.Water==0?-9999:expected.site.Stage))
                throw new InvalidDataException(recipe.Code+" changed at the selected starting point");
            Console.WriteLine($"Verified {recipe.Code} survey, regeneration and playable sample.");
        }
    }
}
#endif
