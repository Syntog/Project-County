using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // Keep one immutable draft, entirely separate from the active county.
    // Creation consumes it only if its complete, validated recipe matches.
    GeneratedWorld draftWorld;
    GeneratedWorld WorldForCreation(WorldRecipe recipe)
    {
        var draft=draftWorld;
        draftWorld=null;
        return draft?.Recipe.Code==recipe.Code?draft:GeneratedWorld.Generate(recipe);
    }

    Snapshot WorldPreview(Order o)
    {
        try
        {
            if(o.kind=="release")
            {
                draftWorld=null;
                return new Snapshot{grid=3,span=1,extent=1,colors=new int[9],heights=new float[9],water=new float[9]};
            }
            bool fixedMap=o.kind is "starter" or "classic";
            if(fixedMap)draftWorld=null;
            else
            {
                var recipe=Recipe(o);
                if(draftWorld?.Recipe.Code!=recipe.Code)
                {
                    draftWorld=null;
                    draftWorld=GeneratedWorld.Generate(recipe);
                }
            }
            var world=fixedMap?null:draftWorld;
            var classic=fixedMap?new TerrainMap(manualRoadsOnly:true):null;
            var start=o.kind=="starter"?MarketCenter:world?.Start??classic.StartingPoint;
            var survey=world?.Counties??classic.Jurisdictions;
            double extent=world?.ExtentMetres??classic.ExtentMetres;
            double zoom=Math.Clamp(double.IsFinite(o.value)?o.value:1,1,16);
            double width=extent/zoom;
            double Origin(double focus)=>Math.Clamp(double.IsFinite(focus)?focus*extent-width*.5:0,0,extent-width);
            double west=Origin(o.cx),south=Origin(o.cy);
            const int n=512;
            var result=new Snapshot
            {
                name=o.name,seed=world?.Recipe.Code??o.kind,grid=n,extent=extent,span=width,
                cx=start.X,cy=start.Z,cameraX=west,cameraY=south,cameraSpan=width,
                colors=new int[n*n],heights=new float[n*n],water=new float[n*n]
            };
            DrawDraft(world,classic,result);
            var seen=new HashSet<int>();
            foreach(var area in survey.Areas)
            {
                if(area.IsCity)
                {
                    var county=survey.Find(area.CountyId);
                    result.shapes.Add(new Shape{type=area.Name+"\t"+(county?.Name??""),
                        x=area.Label.X,y=area.Label.Z,color=area.IsCountySeat?2:1});
                    result.towns++;
                }
                else result.farms++;
                foreach(int edge in area.Ring)
                {
                    int id=Math.Abs(edge)-1;
                    if(area.IsCity||seen.Add(id))Border(id,area.IsCity?4:1);
                }
            }
            if(world?.States!=null)
            {
                foreach(var state in world.States.Areas)
                {
                    result.shapes.Add(new Shape{type=state.Name,x=state.Label.X,y=state.Label.Z,
                        x2=state.LandSquareMiles,y2=state.WaterSquareMiles,color=3});
                    result.jobs++;
                }
                foreach(int id in world.States.BorderIds)Border(id,2);
            }
            return result;

            // Rasterize the actual survey arcs at the requested zoom. The
            // high byte carries independent county, state and city masks.
            void Border(int id,int flags)
            {
                var line=survey.BorderPoints(id);
                for(int k=1;k<line.Count;k++)
                {
                    var a=line[k-1];var b=line[k];
                    double x=(a.x-west)*n/width,y=(a.z-south)*n/width;
                    double dx=(b.x-a.x)*n/width,dy=(b.z-a.z)*n/width;
                    if(Math.Max(x,x+dx)<0||Math.Min(x,x+dx)>=n||Math.Max(y,y+dy)<0||Math.Min(y,y+dy)>=n)continue;
                    int length=Math.Max(1,(int)Math.Ceiling(Math.Max(Math.Abs(dx),Math.Abs(dy))));
                    for(int i=0;i<=length;i++)
                    {
                        int u=(int)Math.Floor(x+dx*i/length),v=(int)Math.Floor(y+dy*i/length);
                        if((uint)u<n&&(uint)v<n)result.colors[(n-1-v)*n+u]|=flags<<24;
                    }
                }
            }
        }
        catch(Exception e) when(e is not OutOfMemoryException)
        {
            return new Snapshot{ok=false,name=o.name,status=e.GetBaseException().Message};
        }
    }

    // Preview frames are never applied to the playable scene. Their three
    // raster planes carry relief colors, elevations and exact 24-bit soil RGB.
    static void DrawDraft(GeneratedWorld world,TerrainMap classic,Snapshot s)
    {
        const int size=WorldAtlas.Size;
        int n=s.grid;
        var atlas=world?.Atlas;
        bool full=s.span==s.extent;
        double step=s.span/n;
        var scores=new int[n*n];
        var woods=new float[n*n];
        var wet=new float[n*n];
        int[] ramp=[0x9e4326,0xde9248,0xf8dc81,0xa6c25b,0x429656,0x0d5647];
        Parallel.For(0,n,new ParallelOptions{MaxDegreeOfParallelism=6},row=>
        {
            double north=s.cameraY+(n-row-.5)*step;
            for(int col=0;col<n;col++)
            {
                int at=row*n+col;
                double east=s.cameraX+(col+.5)*step;
                if(world==null)
                {
                    s.heights[at]=TerrainMap.BaseHeight(east,north);
                    wet[at]=classic.WaterKind(east,north);
                    scores[at]=50;
                    woods[at]=classic.Woodland(east,north);
                }
                else if(full)
                {
                    int stride=size/n,k=((n-1-row)*size+col)*stride;
                    int m=k+stride/2*(size+1),coverage=0;
                    bool stream=false;
                    for(int j=0;j<stride;j++)
                    for(int i=k+j*size;i<k+j*size+stride;i++)
                    {
                        int fraction=world.Shores?.Coverage(i)??(atlas.Water[i]==0?0:255);
                        coverage+=fraction;
                        stream|=fraction>0&&atlas.Water[i]==3;
                    }
                    wet[at]=Math.Min(1,coverage*(stream?3.5f:1)/(255*stride*stride));
                    s.heights[at]=atlas.Ground[m];
                    scores[at]=atlas.Fertility[m];
                    woods[at]=atlas.Forest[m]*.01f;
                }
                else
                {
                    s.heights[at]=world.Height(east,north);
                    wet[at]=world.WaterAt(east,north,out _)==0?0:1;
                    scores[at]=(int)world.Fertility(east,north);
                    woods[at]=world.Woodland(east,north);
                }
            }
        });
        for(int i=0;i<n*n;i++)
        {
            int soil=Math.Clamp(scores[i],0,100),band=Math.Min(4,soil/20);
            double h=s.heights[i],dx=h-s.heights[i%n==0?i:i-1],dy=h-s.heights[i<n?i:i-n];
            int land=Blend(0xc6b171,0x80a15b,soil*.01);
            land=Blend(land,0x285c4b,woods[i]);
            land=Blend(land,0x9f8d76,(h-700)/900);
            land=Blend(land,0xecece7,(h-1700)/750);
            double slope=(dx+dy)*3/step;
            land=Blend(land,slope>0?0xfff8e3:0x13202c,Math.Min(.45,Math.Abs(slope)));
            int blue=Blend(0x337ca1,0x163b5e,-h/130);
            s.colors[i]=Blend(land,blue,wet[i]);
            s.water[i]=Blend(Blend(ramp[band],ramp[band+1],(soil-band*20)/20d),blue,wet[i]);
        }
        if(!full)return;
        long landArea=0,ocean=0,soilTotal=0;
        double peak=0;
        int count=world==null?n*n:size*size;
        for(int i=0;i<count;i++)
        {
            int cover=world==null?(wet[i]>0?255:0):world.Shores?.Coverage(i)??(atlas.Water[i]==0?0:255);
            if(world==null?wet[i]==1:atlas.Water[i]==1)ocean+=cover;
            if(cover==255)continue;
            landArea+=255-cover;
            int soil=world==null?scores[i]:atlas.Fertility[i];
            soilTotal+=(255-cover)*(soil is >=0 and <=100?soil:50);
            peak=Math.Max(peak,world==null?s.heights[i]:atlas.Ground[i]);
        }
        double total=255d*count;
        s.shapes.Add(new Shape{type="survey",x=landArea/total,y=ocean/total,z=peak,
            x2=soilTotal/(double)Math.Max(1,landArea),y2=landArea/total*Math.Pow(s.extent/1609.344,2)});
    }
}
