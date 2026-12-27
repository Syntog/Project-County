using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // Keep one immutable draft, entirely separate from the active county.
    // Creation consumes it only if its complete, validated recipe matches.
    GeneratedWorld draftWorld;
    sealed class DraftRegion
    {
        public readonly CancellationTokenSource Source=new();
        public readonly Task<TerrainMap> Build;
        public volatile float Progress;
        public volatile string Label="Checking settlements and river crossings.";
        public DraftRegion(GeneratedWorld world)
        {
            var token=Source.Token;
            Build=Task.Run(()=>FarmSimulation.BuildRegion(world,token,(fraction,text)=>
                {Progress=fraction;Label=text;}),token);
        }
    }
    DraftRegion draftRegion;
    void CancelDraftRegion()
    {
        if(draftRegion is not {} plan)return;
        draftRegion=null;
        plan.Source.Cancel();
        _=plan.Build.ContinueWith(done=>{_=done.Exception;plan.Source.Dispose();},
            CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
    }
    TerrainMap MapForCreation(WorldRecipe recipe)
    {
        var draft=draftWorld;
        var ready=draftRegion?.Build;
        CancelDraftRegion();
        draftWorld=null;
        if(draft?.Recipe.Code!=recipe.Code)draft=GeneratedWorld.Generate(recipe);
        else if(ready?.IsCompletedSuccessfully==true)return ready.Result;
        return FarmSimulation.BuildRegion(draft,CancellationToken.None,null);
    }

    Snapshot InspectDraft(Order o)
    {
        var world=draftWorld;
        Require(world!=null && o.seed==world.Recipe.Code,"This draft has changed.");
        var point=new MapPoint(Math.Clamp(o.x,0,world.ExtentMetres),Math.Clamp(o.y,0,world.ExtentMetres));
        var county=world.Counties.CountyAt(point);
        var state=world.States?.StateAt(point);
        var wet=world.WaterAt(point.X,point.Z,out _);
        var seat=county!=null&&wet==0?world.Counties.SeatOf(county):null;
        var city=world.Counties.CityAt(point);
        return new Snapshot{
            name=o.name,grid=3,span=1,extent=world.ExtentMetres,colors=new int[9],heights=new float[9],water=new float[9],
            cx=point.X,cy=point.Z,cameraX=seat?.Label.X??0,cameraY=seat?.Label.Z??0,
            region=seat?.Name??"",location=city?.Name??"",
            status=state==null?"":$"{state.Name}   /   {state.LandSquareMiles:N0} sq mi land   /   {state.WaterSquareMiles:N0} water",
            detail=wet switch{
                1=>"Ocean",2=>"Lake",3=>"River",
                _=>$"{county?.Name??"Land"}   /   {world.Height(point.X,point.Z):N0} m   /   Fertility {world.Fertility(point.X,point.Z):N0}/100"
            }
        };
    }

    Snapshot WorldPreview(Order o)
    {
        try
        {
            if(o.kind is "release" or "cancel")
            {
                CancelDraftRegion();
                if(o.kind=="release")draftWorld=null;
                return new Snapshot{grid=3,span=1,extent=1,colors=new int[9],heights=new float[9],water=new float[9]};
            }
            if(o.kind=="inspect")return InspectDraft(o);
            if(o.kind=="regional")
            {
                var recipe=Recipe(o);
                Require(recipe.regionalRoads && (game==null || (!Session.IsHost && offline==null)),"An offline regional draft is required.");
                if(draftWorld?.Recipe.Code!=recipe.Code)
                {
                    CancelDraftRegion();
                    draftWorld=GeneratedWorld.Generate(recipe);
                }
                var plan=draftRegion??=new DraftRegion(draftWorld);
                bool ready=plan.Build.IsCompleted;
                if(ready)plan.Build.GetAwaiter().GetResult();
                return new Snapshot{name=o.name,grid=3,span=1,extent=1,colors=new int[9],heights=new float[9],water=new float[9],
                    jobs=ready?1:0,status=plan.Label,seconds=ready?1:plan.Progress};
            }
            CancelDraftRegion();
            bool fixedMap=o.kind is "starter" or "classic" or "crossing";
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
            var start=o.kind=="starter"?MarketCenter:o.kind=="crossing"?new MapPoint(NarrowsX,NarrowsZ):
                world?.Start??classic.StartingPoint;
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
        var kind=new byte[n*n];
        var level=new float[n*n];
        var banks=full||world?.Shores==null||atlas.Lab!=null?null:new float[n*n];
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
                    kind[at]=classic.WaterAt(east,north,out level[at]);
                    wet[at]=kind[at]==0?0:1;
                    scores[at]=50;
                    woods[at]=classic.Woodland(east,north);
                }
                else if(full)
                {
                    int stride=size/n,k=((n-1-row)*size+col)*stride;
                    int m=k+stride/2*(size+1),coverage=0;
                    kind[at]=atlas.Water[m];level[at]=atlas.Surface[m];
                    for(int j=0;j<stride;j++)
                    for(int i=k+j*size;i<k+j*size+stride;i++)
                    {
                        int fraction=world.Shores?.Coverage(i)??(atlas.Water[i]==0?0:255);
                        coverage+=fraction;
                        if(fraction>0&&kind[at]==0)kind[at]=atlas.Water[i];
                    }
                    wet[at]=coverage/(255f*stride*stride);
                    if(coverage>0&&kind[at]==0)kind[at]=3;
                    s.heights[at]=atlas.Ground[m];
                    scores[at]=atlas.Fertility[m];
                    woods[at]=atlas.Forest[m]*.01f;
                }
                else if(atlas.Lab is {} lab)
                {
                    // Sample the same bed and bank as the playable view. The overview
                    // survey is too coarse to place a shoreline on a zoomed tile.
                    var sample=RenderLabPoint(lab,east,north,step);
                    s.heights[at]=sample.Ground;
                    kind[at]=sample.Water;
                    level[at]=sample.Surface;
                    wet[at]=sample.Water==0?0:1;
                    scores[at]=sample.Water==0?(int)(100*sample.Fertility+.5f):255;
                    woods[at]=sample.Water==0?sample.Cover:0;
                }
                else
                {
                    s.heights[at]=world.Height(east,north);
                    kind[at]=world.WaterAt(east,north,out level[at]);
                    if(banks==null)wet[at]=kind[at]==0?0:1;
                    else
                    {
                        banks[at]=world.Shores.MainBank(east,north);
                        if(world.Shores.Streams!=null&&world.Shores.Streams.Sample(east,north,out var creek))
                        {
                            float width=Math.Min(300,(float)step);
                            float first=Math.Clamp(.5f+creek.Margin/width,0,1);
                            float last=Math.Clamp(.5f+(creek.Margin-2*creek.Radius)/width,0,1);
                            wet[at]=MathF.Sqrt(first-last);
                        }
                    }
                    scores[at]=kind[at]==0?(int)(world.Fertility(east,north)+.5f):255;
                    woods[at]=world.Woodland(east,north);
                }
            }
        });
        // Match TerrainWorkshop's relief, treeline, snow and shore colors.
        // The Unreal preview is streamed north-first, so south is row + 1.
        static int Channel(float value)=>(int)Math.Clamp(value,0,255);
        static int Rgb(float r,float g,float b)=>Channel(r)<<16|Channel(g)<<8|Channel(b);
        static float Fade(float value){value=Math.Clamp(value,0,1);return value*value*(3-2*value);}
        float Height(int i)=>full&&world?.Shores!=null?level[i]:s.heights[i];
        float Tone(int i)=>atlas?.MapTone(Height(i))??Height(i);
        float relief=.013f*Math.Min(5,(float)(s.extent/step/size));
        for(int i=0;i<n*n;i++)
        {
            int w=i%n==0?i:i-1,e=i%n==n-1?i:i+1,b=i>=n*n-n?i:i+n,t=i<n?i:i-n;
            float cover=wet[i];
            if(banks!=null)
            {
                float pixelWidth=.5f*(Math.Abs(banks[e]-banks[w])+Math.Abs(banks[t]-banks[b]));
                cover=Math.Max(cover,Math.Clamp(.5f+banks[i]/Math.Max(pixelWidth,2/128f),0,1));
            }
            int water=0;
            byte body=kind[i];
            if(cover>0)
            {
                if(body==0)body=kind[w]!=0?kind[w]:kind[e]!=0?kind[e]:kind[b]!=0?kind[b]:kind[t]!=0?kind[t]:(byte)3;
                float shelf=1/(1+Math.Max(0,level[i]-s.heights[i])*.023f);
                float coast=world?.Shores!=null?22*(1-cover):kind[w]*kind[e]*kind[b]*kind[t]==0?22:0;
                water=body==3?0x256c98:Rgb(27+shelf*72+coast,73+shelf*106+coast,106+shelf*84+coast);
                if(cover>=1){s.colors[i]=water;s.water[i]=water;continue;}
                if(full&&body==3)cover+=cover*(1-cover);
            }
            int dry=scores[i]<=100?i:scores[w]<=100?w:scores[e]<=100?e:scores[b]<=100?b:t;
            int soil=scores[dry] is >=0 and <=100?scores[dry]:50,band=Math.Min(4,soil/20);
            float trees=woods[dry],grass=soil*.36f;
            float gradient=(Tone(e)-Tone(w)+(Tone(b)-Tone(t))*.8f)*relief;
            float light=1+.38f*gradient/(1+Math.Abs(gradient));
            float red,green,blue;
            if(atlas?.Alpine==true)
            {
                float h=Height(i);
                float dx=(Height(e)-Height(w))*(w==i||e==i?1:.5f)/(float)step;
                float dz=(Height(t)-Height(b))*(t==i||b==i?1:.5f)/(float)step;
                float up=1/MathF.Sqrt(1+dx*dx+dz*dz);
                float aspect=(.55f*dx-.32f*dz)*up;
                float cliffs=Fade((1-up-.036f)/.324f);
                float scree=Fade((h-4000)/6400);
                float snow=Fade((h-6200-aspect*1950)/7700)*Fade((up-.61f)/.34f);
                float turf=(1-cliffs)*(1-scree)*(1-snow);
                float stone=1-snow-turf,alpine=Fade((h-1200)/4900);
                red=(169-grass-trees*82+14*alpine)*turf+138*stone+235*snow;
                green=(196+grass*.28f-trees*68+4*alpine)*turf+149*stone+243*snow;
                blue=(114-grass*.23f-trees*42+16*alpine)*turf+151*stone+248*snow;
                light=1+(light-1)*(.9f-.42f*snow);
            }
            else
            {
                float tone=Tone(i),stone=Math.Clamp((tone-740)/770,0,1),snow=Math.Clamp((tone-1660)/600,0,1);
                red=((224-grass-trees*98)*(1-stone)+164*stone)*(1-snow)+248*snow;
                green=((208+grass*.18f-trees*88)*(1-stone)+153*stone)*(1-snow)+247*snow;
                blue=((151-grass*.4f-trees*53)*(1-stone)+134*stone)*(1-snow)+241*snow;
            }
            int land=Rgb(red*light,green*light,blue*light);
            if(world?.Shores!=null?body==1&&cover>0:kind[w]==1||kind[e]==1||kind[b]==1||kind[t]==1)land=0xf5e7b5;
            else if(world?.Shores==null&&(kind[w]==3||kind[e]==3||kind[b]==3||kind[t]==3))
                land=Rgb(red*light*.73f+8,green*light*.73f+30,blue*light*.73f+42);
            int hue=Blend(ramp[band],ramp[band+1],(soil-band*20)/20d);
            s.colors[i]=Blend(land,water,cover);
            s.water[i]=Blend(Blend(land,hue,.77),water,cover);
        }
        if(!full)return;
        long landArea=0,ocean=0,soilTotal=0;
        double peak=0;
        int count=world==null?n*n:size*size;
        for(int i=0;i<count;i++)
        {
            int cover=world==null?(wet[i]>0?255:0):world.Shores?.Coverage(i)??(atlas.Water[i]==0?0:255);
            if(world==null?kind[i]==1:atlas.Water[i]==1)ocean+=cover;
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
