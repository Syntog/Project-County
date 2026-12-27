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

    // Coastal recording regression. Count physical samples, never preview
    // water widened for display. A dry map should not classify as one marsh.
    static void CheckCoastalHabitats()
    {
        var recipe=new WorldRecipe{type="CO",seed=730521};
        using var lab=new LabTerrainField(recipe,0);
        const int side=128;
        double step=recipe.ExtentMetres/(double)side;
        var row=new LabTerrainPoint[side];
        int dry=0,marsh=0;
        for(int j=0;j<side;++j)
        {
            lab.SampleRow(.5*step,(j+.5)*step,step,0,row);
            foreach(var p in row)
            {
                if(p.Water!=0)continue;
                ++dry;
                if(p.Biome==3)++marsh;
            }
        }
        if(dry==0||marsh*2>=dry)
            throw new InvalidDataException($"Coastal 730521 has {marsh} wetlands among {dry} dry sites.");
        Console.WriteLine($"Coastal 730521 wetlands {marsh}/{dry} dry sites.");
    }

    static void CheckPlanting(Func<Order,Snapshot> send,double east,double north)
    {
        // Match physical cell spacing across zoom levels to remove shoreline
        // approximation as a variable. Both views use the full tree lattice.
        Snapshot View(int width)=>send(new(){action="view",cx=east,cy=north,span=width,grid=width/4+1});
        var close=View(256);
        var wider=View(512);
        var stems=close.shapes.Where(p=>p.type=="tree").ToList();
        var cover=close.shapes.Where(p=>p.type=="flora").ToList();
        if(stems.Count==0||cover.Count==0||stems.Any(p=>p.x2<0||p.x2>=32)||
            cover.Any(p=>p.x2<32||p.x2>=96)||stems.Concat(cover).Any(p=>!double.IsFinite(p.z)||p.depth<=0||p.z2<=0))
            throw new InvalidDataException($"Missing or invalid Terrain Lab planting ({stems.Count} stems, {cover.Count} ground sites).");
        var retained=wider.shapes.Where(p=>p.type=="tree").Select(p=>(p.x,p.y,p.x2,p.y2,p.depth,p.yaw)).ToHashSet();
        if(stems.Any(p=>!retained.Contains((p.x,p.y,p.x2,p.y2,p.depth,p.yaw))))
            throw new InvalidDataException("A Terrain Lab tree disappeared or changed species, size or orientation across zoom.");
        Snapshot Near(double width)=>send(new(){action="view",cx=east,cy=north,span=width,partition=true,pitch=0});
        var eye=Near(28);
        var back=Near(80);
        if(eye.cameraSpan!=28 || back.cameraSpan!=80 || eye.span<144 || eye.span!=back.span ||
            eye.cx!=back.cx || eye.cy!=back.cy || !eye.heights.SequenceEqual(back.heights))
            throw new InvalidDataException("The detailed terrain shifted during close camera zoom.");
        Console.WriteLine($"Verified {stems.Count} stable trees and {cover.Count} ground sites in Coastal.");
    }

    // Keep only the reference raster and a playable site, so the first native
    // field can be collected while the controller builds an independent draft.
    static (float[] raster,double east,double north,LabTerrainPoint site,double groveX,double groveZ) Reference(WorldRecipe recipe)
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
        // Search for a grove instead of tying the regression to a particular
        // coastline. Use an interior neighbourhood away from camera clamping.
        int grove=0,best=-1;
        if(recipe.type=="CO")
        {
            for(int z=8;z<N-8;z+=3)
            for(int x=8;x<N-8;x+=3)
            {
                int i=z*N+x;
                int score=4*atlas.Forest[i]+atlas.Forest[i+1]+atlas.Forest[i-1]+atlas.Forest[i+N]+atlas.Forest[i-N];
                if(score>best){grove=i;best=score;}
            }
        }
        return (raster,east,north,lab.Sample(east,north),(grove%N+.5)*step,(grove/N+.5)*step);
    }

    public static void Run(Func<Order,Snapshot> send)
    {
        CheckCoastalHabitats();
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
            if(kind=="CO")CheckPlanting(send,expected.groveX,expected.groveZ);
        }
    }
}
#endif
