using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        static readonly Color32 StateLine=new(163,226,255,255);
        static readonly Color32 StateInk=new(18,39,60,235);

        // The preview and the accepted world share the exact same generated data.
        // Build raster colors in the worker and only touch Unity textures on the main thread.
        sealed class WorldPreview
        {
            public readonly GeneratedWorld World;
            public readonly string Code;
            public readonly int Land,Ocean,Lakes,Rivers,MeanSoil,Peak;
            public Texture2D Terrain,Soil,Borders,StateBorders;
            public readonly List<CityPreview> Cities=new();
            Color32[] landColors,soilColors,borderColors,stateColors;
            readonly int resolution;
            public const int RegionSize=1024;
            static readonly Color32[] Stops={
                new(158,67,38,255),new(222,146,72,255),new(248,220,129,255),
                new(166,194,91,255),new(66,150,86,255),new(13,86,71,255)};

            public static Color32 SoilColor(int value)
            {
                int i=Math.Min(4,value/20);
                return Color32.Lerp(Stops[i],Stops[i+1],(value-20*i)/20f);
            }
            static byte Channel(float c)=>(byte)(c<0?0:c>255?255:c);
            static Color32 Rgb(float r,float g,float b)=>new(Channel(r),Channel(g),Channel(b),255);
            static float Clamp(float v)=>v<0?0:v>1?1:v;

            // At 16× a texel spans 49.1 m, or 98.2 m on legacy worlds. Use the same fields
            // that the simulation and streamed meshes sample after confirmation.
            public WorldPreview(GeneratedWorld world,Rect area=default,CancellationToken token=default)
            {
                World=world;
                Code=world.Recipe.Code;
                bool regional=area.width>0;
                int N=resolution=regional?RegionSize:WorldAtlas.Size;
                var a=world.Atlas;
                var e=regional?new float[N*N]:a.Ground;
                var wet=regional?new byte[N*N]:a.Water;
                var level=regional?new float[N*N]:a.Surface;
                var scores=regional?new byte[N*N]:a.Fertility;
                var forest=regional?new byte[N*N]:a.Forest;
                var shores=world.Shores;
                var margins=regional&&shores!=null?new byte[N*N]:null;
                var creeks=regional&&shores?.Streams!=null?new byte[N*N]:null;
                if(regional)
                {
                    double step=world.ExtentMetres*area.width/N;
                    double x0=world.ExtentMetres*area.x,z0=world.ExtentMetres*area.y;
                    var options=new ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Math.Min(6,Environment.ProcessorCount-1))};
                    Parallel.For(0,N,options,row=>
                    {
                        if(token.IsCancellationRequested)return;
                        double z=z0+(row+.5)*step;
                        for(int x=0,i=N*row;x<N;x++,i++)
                        {
                            double east=x0+(x+.5)*step;
                            if(margins!=null)
                            {
                                float distance=shores.MainBank(east,z);
                                margins[i]=(byte)(128+distance*128);
                                if(creeks!=null&&shores.Streams.Sample(east,z,out var creek))
                                {
                                    // A narrow stream can cross between pixel centres.
                                    // Integrate both banks, preserving the tapered tip.
                                    float width=Math.Min(300,(float)step);
                                    float left=Clamp(.5f+creek.Margin/width);
                                    float right=Clamp(.5f+(creek.Margin-2*creek.Radius)/width);
                                    creeks[i]=(byte)(255*MathF.Sqrt(left-right)+.5f);
                                    if(creek.Margin>=0){wet[i]=3;level[i]=creek.Head;}
                                }
                            }
                            if(margins==null||margins[i]>=128)wet[i]=world.WaterAt(east,z,out level[i]);
                            e[i]=world.Height(east,z);
                            if(wet[i]!=0){scores[i]=255;continue;}
                            scores[i]=(byte)(world.Fertility(east,z)+.5f);
                            forest[i]=(byte)(world.Woodland(east,z)*100+.5f);
                        }
                    });
                    if(token.IsCancellationRequested)return;
                }
                else area=new Rect(0,0,1,1);
                float relief=.013f*Math.Min(5,1/area.width*N/WorldAtlas.Size);
                float inverseSpacing=(float)(N/(world.ExtentMetres*area.width));
                static float Fade(float t){t=Clamp(t);return t*t*(3-2*t);}
                var ramp=new Color32[101];
                for(int i=0;i<=100;i++)ramp[i]=SoilColor(i);
                landColors=new Color32[N*N];
                soilColors=new Color32[N*N];
                long soil=0;
                int dryArea=0,seaArea=0,lakeArea=0,riverArea=0;
                var heights=shores!=null&&!regional?a.Surface:e;
                float highest=0;
                for(int z=0,i=0;z<N;z++)
                for(int x=0;x<N;x++,i++)
                {
                    if(x==0&&token.IsCancellationRequested)return;
                    int w=x==0?i:i-1,r=x==N-1?i:i+1,s=z==0?i:i-N,n=z==N-1?i:i+N;
                    float h=heights[i];
                    int coverage=wet[i]==0?0:255;
                    if(margins!=null)
                    {
                        // Integrate the bank over the pixel footprint. Reuse
                        // adjacent signed samples to estimate the local slope.
                        int d=margins[i]-128;
                        coverage=d>=0?255:0;
                        if(Math.Abs(d)<96)
                        {
                            float width=.5f*(Math.Abs(margins[r]-margins[w])+Math.Abs(margins[n]-margins[s]));
                            coverage=(int)(Clamp(.5f+d/Math.Max(width,2f))*255+.5f);
                        }
                    }
                    else if(shores!=null)coverage=shores.Coverage(i);
                    if(creeks!=null)coverage=Math.Max(coverage,creeks[i]);
                    byte kind=wet[i];
                    Color32 water=default;
                    if(coverage>0)
                    {
                        // A curved river can cross a dry atlas cell between
                        // samples. Take its color from the adjacent water body.
                        if(kind==0)kind=wet[w]!=0?wet[w]:wet[r]!=0?wet[r]:wet[s]!=0?wet[s]:wet[n]!=0?wet[n]:(byte)3;
                        if(kind==1)seaArea+=coverage;
                        else if(kind==2)lakeArea+=coverage;
                        else riverArea+=coverage;
                        float shelf=1/(1+Math.Max(0,level[i]-e[i])*.023f);
                        float coast=shores==null?(wet[w]*wet[r]*wet[s]*wet[n]==0?22:0):22*(1-coverage/255f);
                        water=kind==3?new Color32(37,108,152,255):
                            Rgb(27+shelf*72+coast,73+shelf*106+coast,106+shelf*84+coast);
                        if(coverage==255){landColors[i]=soilColors[i]=water;continue;}
                    }
                    dryArea+=255-coverage;
                    if(h>highest)highest=h;
                    // A newly exposed bank may have had the old water sentinel
                    // at its center. Borrow soil and trees from a dry neighbor.
                    int dry=scores[i]<=100?i:scores[w]<=100?w:scores[r]<=100?r:scores[s]<=100?s:n;
                    int fertility=scores[dry]<=100?scores[dry]:50;
                    soil+=fertility*(255-coverage);
                    float gradient=(a.MapTone(heights[r])-a.MapTone(heights[w])+(a.MapTone(heights[s])-a.MapTone(heights[n]))*.8f)*relief;
                    float sunlight=1+.38f*gradient/(1+Math.Abs(gradient));
                    float trees=forest[dry]/100f;
                    float grass=fertility*.36f;
                    float red,green,blue;
                    if(a.Alpine)
                    {
                        // Match CountyLand's slope and snow bands in metres at
                        // both zoom levels. Only the map shading uses MapTone.
                        float gx=(heights[r]-heights[w])*inverseSpacing*(w==i||r==i?1:.5f);
                        float gz=(heights[n]-heights[s])*inverseSpacing*(s==i||n==i?1:.5f);
                        float up=1/MathF.Sqrt(1+gx*gx+gz*gz);
                        float aspect=(.55f*gx-.32f*gz)*up;
                        float cliffs=Fade((1-up-.036f)/.324f);
                        float scree=Fade((h-4000)/6400);
                        float snow=Fade((h-6200-aspect*1950)/7700)*Fade((up-.61f)/.34f);
                        float turf=(1-cliffs)*(1-scree)*(1-snow);
                        float stone=1-snow-turf;
                        float alpine=Fade((h-1200)/4900);
                        red=(169-grass-trees*82+14*alpine)*turf+138*stone+235*snow;
                        green=(196+grass*.28f-trees*68+4*alpine)*turf+149*stone+243*snow;
                        blue=(114-grass*.23f-trees*42+16*alpine)*turf+151*stone+248*snow;
                        sunlight=1+(sunlight-1)*(.9f-.42f*snow);
                    }
                    else
                    {
                        float tone=a.MapTone(h);
                        float stone=Clamp((tone-740)/770);
                        float snow=Clamp((tone-1660)/600);
                        red=((224-grass-trees*98)*(1-stone)+164*stone)*(1-snow)+248*snow;
                        green=((208+grass*.18f-trees*88)*(1-stone)+153*stone)*(1-snow)+247*snow;
                        blue=((151-grass*.4f-trees*53)*(1-stone)+134*stone)*(1-snow)+241*snow;
                    }
                    Color32 c=Rgb(red*sunlight,green*sunlight,blue*sunlight);
                    if(shores!=null)
                    {
                        if(kind==1&&coverage>0)c=new Color32(245,231,181,255);
                    }
                    else if(wet[w]==1||wet[r]==1||wet[s]==1||wet[n]==1)c=new Color32(245,231,181,255);
                    else if(wet[w]==3||wet[r]==3||wet[s]==3||wet[n]==3)
                        c=Rgb(red*sunlight*.73f+8,green*sunlight*.73f+30,blue*sunlight*.73f+42);
                    landColors[i]=c;
                    var hue=ramp[fertility];
                    soilColors[i]=Rgb(c.r*.23f+hue.r*.77f,c.g*.23f+hue.g*.77f,c.b*.23f+hue.b*.77f);
                    if(coverage>0)
                    {
                        float opacity=coverage/255f;
                        // Emphasize thin channels in the downscaled overview
                        // without counting that emphasis as additional water.
                        if(!regional&&kind==3)opacity+=opacity*(1-opacity);
                        landColors[i]=Color32.Lerp(c,water,opacity);
                        soilColors[i]=Color32.Lerp(soilColors[i],water,opacity);
                    }
                }
                Land=(dryArea+127)/255;
                Ocean=(seaArea+127)/255;
                Lakes=(lakeArea+127)/255;
                Rivers=(riverArea+127)/255;
                MeanSoil=(int)((soil+dryArea/2)/Math.Max(1,dryArea));
                Peak=(int)(highest+.5f);

                // Use the actual jurisdiction geometry at every scale. Sampling
                // the atlas ID texture here would turn curves into stairs at 16×.
                const int m=RegionSize;
                borderColors=new Color32[m*m];
                double scale=m/(area.width*world.ExtentMetres);
                double west=area.x*world.ExtentMetres,south=area.y*world.ExtentMetres;
                var seen=new HashSet<int>();
                foreach(var county in world.Counties.Areas)
                {
                    if(token.IsCancellationRequested)return;
                    if(county.IsCity)
                    {
                        if(!regional)Cities.Add(new CityPreview(county,world.ExtentMetres));
                        continue;
                    }
                    foreach(int edge in county.Ring)
                    {
                        int id=Math.Abs(edge)-1;
                        if(seen.Add(id))DrawBorder(world.Counties.BorderPoints(id));
                    }
                }
                // Use the same shared arcs as the in-game state overlay, including over water.
                if(world.States!=null)
                {
                    stateColors=new Color32[m*m];
                    foreach(int edge in world.States.BorderIds)
                    {
                        if(token.IsCancellationRequested)return;
                        DrawBorder(world.Counties.BorderPoints(edge),true);
                    }
                }
                // Reserve marker space for the seats and larger sites first.
                Cities.Sort((a,b)=>a.Priority!=b.Priority?a.Priority.CompareTo(b.Priority):
                    string.CompareOrdinal(a.Area.Id,b.Area.Id));
                void DrawBorder(IReadOnlyList<JurisdictionMap.Vertex> path,bool state=false)
                {
                    for(int k=1;k<path.Count;k++)
                    {
                        // Skip the outside frame of the world.
                        if(path[k-1].x==path[k].x&&(path[k].x==0||path[k].x==world.ExtentMetres)||
                            path[k-1].z==path[k].z&&(path[k].z==0||path[k].z==world.ExtentMetres))continue;
                        double x0=(path[k-1].x-west)*scale,y0=(path[k-1].z-south)*scale;
                        double x1=(path[k].x-west)*scale,y1=(path[k].z-south)*scale;
                        TraceBoundary(state?stateColors:borderColors,m,x0,y0,x1,y1,state?null:wet,state);
                    }
                }
            }

            public void Upload()
            {
                Terrain=Texture(resolution,ref landColors);
                Soil=Texture(resolution,ref soilColors);
                Borders=Texture(RegionSize,ref borderColors);
                if(stateColors!=null)StateBorders=Texture(RegionSize,ref stateColors);
                static Texture2D Texture(int size,ref Color32[] pixels)
                {
                    var texture=new Texture2D(size,size,TextureFormat.RGBA32,true)
                        {wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear};
                    texture.SetPixels32(pixels);
                    texture.Apply(true,true);
                    pixels=null;
                    return texture;
                }
            }

            public void Release()
            {
                if(Terrain)UnityEngine.Object.Destroy(Terrain);
                if(Soil)UnityEngine.Object.Destroy(Soil);
                if(Borders)UnityEngine.Object.Destroy(Borders);
                if(StateBorders)UnityEngine.Object.Destroy(StateBorders);
                foreach(var city in Cities)if(city.Texture)UnityEngine.Object.Destroy(city.Texture);
            }
        }

        // Sample at half-pixel spacing and keep the strongest coverage at bends.
        // A dark outline separates jurisdiction lines from snow and light terrain.
        static void TraceBoundary(Color32[] pixels,int width,double x0,double y0,double x1,double y1,
            byte[] water=null,bool state=false)
        {
            int height=pixels.Length/width;
            if(Math.Max(x0,x1)<0||Math.Min(x0,x1)>=width||Math.Max(y0,y1)<0||Math.Min(y0,y1)>=height)return;
            int stride=water==null?0:water.Length==pixels.Length?width:WorldAtlas.Size;
            int sample=stride/width;
            float radius=state?1.5f:water==null?1.25f:.75f;
            int pad=state?3:2;
            Color32 edge=state?StateInk:new(13,33,43,175);
            Color32 line=state?StateLine:water==null?new(142,255,227,255):new(255,213,135,255);
            double dx=x1-x0,dy=y1-y0;
            int steps=Math.Max(1,(int)Math.Ceiling(2*Math.Max(Math.Abs(dx),Math.Abs(dy))));
            for(int t=0;t<=steps;t++)
            {
                float x=(float)(x0+dx*t/steps),y=(float)(y0+dy*t/steps);
                for(int row=Math.Max(0,(int)y-pad);row<=Math.Min((int)y+pad,height-1);row++)
                for(int col=Math.Max(0,(int)x-pad);col<=Math.Min((int)x+pad,width-1);col++)
                {
                    float a=col+.5f-x,b=row+.5f-y;
                    float d=MathF.Sqrt(a*a+b*b)-radius;
                    if(d>=1.5f)continue;
                    int k=row*width+col;
                    byte wet=water==null?(byte)0:water[(row*stride+col)*sample];
                    if(wet==1||pixels[k].a==255)continue;
                    var color=Color32.Lerp(edge,line,.5f-d);
                    if(d>.5f)color.a=(byte)(edge.a*(1.5f-d));
                    if(wet==3)color.a=(byte)(color.a*.75f);
                    if(color.a>pixels[k].a)pixels[k]=color;
                }
            }
        }

        // A city may occupy only three pixels of the overview. Store its small
        // footprint at the finest preview scale, including for pinned comparisons.
        sealed class CityPreview
        {
            public readonly JurisdictionMap.Area Area;
            public readonly Vector2 Center;
            public readonly int Priority;
            public float Radius=>Priority switch {0=>6,1=>5,2=>4,3=>3,4=>2.5f,_=>2};
            public bool VisibleAt(float zoom)=>Priority switch {5=>zoom>=4,4=>zoom>=2,_=>true};
            public Texture2D Texture;
            const double PixelsPerWorld=16*WorldPreview.RegionSize;
            readonly double west,north;
            readonly int width,height;
            Color32[] pixels;

            public CityPreview(JurisdictionMap.Area city,double extentMetres)
            {
                Area=city;
                Priority=city.IsCountySeat?0:city.SettlementType switch
                {
                    "Regional city"=>1,"Small city"=>2,"Town"=>3,"Village"=>4,"Hamlet"=>5,_=>1
                };
                Center=new Vector2((float)(city.Label.X/extentMetres),(float)(city.Label.Z/extentMetres));
                double scale=PixelsPerWorld/extentMetres;
                west=city.minX*scale-3;
                double south=city.minZ*scale-3;
                width=(int)Math.Ceiling(city.maxX*scale-west)+3;
                height=(int)Math.Ceiling(city.maxZ*scale-south)+3;
                north=south+height;
                pixels=new Color32[width*height];
                var path=city.Perimeter;
                for(int i=1;i<path.Count;i++)
                    TraceBoundary(pixels,width,path[i-1].X*scale-west,path[i-1].Z*scale-south,
                        path[i].X*scale-west,path[i].Z*scale-south);
            }

            // A world can contain many tiny sites. Upload limits only when a
            // zoomed slice actually needs the outline, once per visible city.
            public void DrawOutline(Rect clip,Rect uv)
            {
                if(!Texture)
                {
                    Texture=new Texture2D(width,height,TextureFormat.RGBA32,true)
                        {wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear};
                    Texture.SetPixels32(pixels);
                    Texture.Apply(true,true);
                    pixels=null;
                }
                GUI.DrawTextureWithTexCoords(clip,Texture,uv,true);
            }

            public Rect Bounds(Rect chart,Vector2 center,float zoom)
            {
                double scale=chart.width*zoom/PixelsPerWorld;
                return new Rect(chart.center.x+(float)((west-center.x*PixelsPerWorld)*scale),
                    chart.center.y+(float)((center.y*PixelsPerWorld-north)*scale),
                    (float)(width*scale),(float)(height*scale));
            }
        }

        static readonly string[] WorldTypes={"CO","PL","MT","RH","GL","RV","AR","MX"};
        WorldRecipe draft;
        WorldPreview preview,reference;
        Task<WorldPreview> previewTask,regionTask;
        CancellationTokenSource previewCancel,regionCancel;
        WorldPreview region;
        Rect regionArea;
        string regionCode;
        float regionAfter;
        bool regionFailed;
        string buildCode,seedEntry,previewError,seedError;
        float buildAfter,copyUntil,previewZoom,previewSplit;
        Vector2 previewCenter,previewPress;
        readonly List<Rect> previewLabels=new();
        readonly List<(CityPreview city,Vector2 point)> previewMarkers=new();
        JurisdictionMap.Area previewStart;
        readonly List<(JurisdictionMap.Area County,JurisdictionMap.Area Seat)> previewMatches=new();
        string previewQuery="";
        int previewMatch;
        string retainedStartId;
        bool advancedTerrain;
        int advancedIndex;
        static readonly (string label,string effect,string hint)[] TerrainOptions={
            ("Relief","Raise hills and mountain peaks.","Watch peak elevation in the overview."),
            ("Ruggedness","Add smaller ridges and hollows.","Zoom in on a slope to see the detail."),
            ("Erosion","Widen valleys and soften steep banks.","Zoom in on a river bend."),
            ("Moisture","Darken grass and enrich the soil.","Use the Fertility layer to compare."),
            ("Forest cover","Increase the area covered by trees.","Look for darker patches on the map."),
            ("Wetlands","Spread marshes across low banks.","Inspect a sheltered shore or floodplain."),
            ("Coast complexity","Shape smaller bays and headlands.","Follow the edges of islands and coasts.")
        };

        ref int TerrainAmount(int index)
        {
            switch(index)
            {
                case 0:return ref draft.relief;
                case 1:return ref draft.ruggedness;
                case 2:return ref draft.erosion;
                case 3:return ref draft.moisture;
                case 4:return ref draft.forest;
                case 5:return ref draft.wetlands;
                case 6:return ref draft.coast;
                default:throw new ArgumentOutOfRangeException(nameof(index));
            }
        }
        (GeneratedWorld world,MapPoint point)? pendingPreviewStart;
        bool showSoil,showStates,showBorders,showCities,confirmWorld,dragDivider;
        bool WorldSetupOpen=>draft!=null;
        string SeedDigits=>draft.seed.ToString("D6",CultureInfo.InvariantCulture);
        bool SeedPending=>seedEntry!=SeedDigits;
        bool PreviewCurrent=>preview!=null&&preview.Code==draft.Code;
        bool CanFindCounty=>reference==null&&PreviewCurrent&&
            (preview.World.Recipe.AutomaticSurvey||preview.World.Recipe.counties>16);

        // Randomness belongs to the editor only. Once chosen, all generation
        // (including slider changes and the accepted world) uses the recipe.
        int lastOpeningSeed=-1,lastDraftSeed=-1;
        int FreshSeed()
        {
            var random=new System.Random(Guid.NewGuid().GetHashCode());
            int next;
            do next=random.Next(1000000);
            while(next==lastOpeningSeed||next==lastDraftSeed||next==draft?.seed||next==map?.World?.Recipe.seed);
            return next;
        }

        void OpenWorldSetup()
        {
            CloseMenus();
            advancedTerrain=false;
            advancedIndex=0;
            showSoil=false;
            showStates=showBorders=showCities=true;
            previewSplit=.5f;
            previewZoom=1;
            previewCenter=new Vector2(.5f,.5f);
            draft=map?.World?.Recipe.Copy()??new WorldRecipe{regionalRoads=true};
            if(draft.version<6)draft.regionalRoads=true;
            draft.version=WorldRecipe.CurrentVersion;
            draft.seed=lastOpeningSeed=FreshSeed();
            RequestPreview(true);
        }

        void DisposeWorldSetup()
        {
            if(draft!=null)lastDraftSeed=draft.seed;
            CancelRegionalPlan();
            retainedStartId=null;
            previewStart=null;
            previewMarkers.Clear();
            if(reference!=preview)reference?.Release();
            preview?.Release();
            reference=preview=null;
            // Dropping the window must stop the survey as well as discard its pixels.
            if(previewTask!=null)
            {
                var source=previewCancel;
                source.Cancel();
                _=previewTask.ContinueWith(done=>{
                    if(done.IsFaulted)_=done.Exception;
                    source.Dispose();
                },CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
                previewTask=null;
                previewCancel=null;
            }
            previewMatches.Clear();
            DropRegion();
            regionTask=null;
            draft=null;
            confirmWorld=false;
        }

        void RequestPreview(bool immediate=false)
        {
            if(draft.version<20)advancedTerrain=false;
            if(!draft.HasOcean&&advancedIndex==6)advancedIndex=0;
            // Wait for the previous worker to wind down in UpdatePreview before
            // starting another large survey. Fast changes cannot queue up worlds.
            if(previewTask!=null&&buildCode!=draft.Code)previewCancel.Cancel();
            previewQuery="";
            previewMatches.Clear();
            retainedStartId=null;
            if(!PreviewCurrent){previewStart=null;previewMarkers.Clear();}
            copyUntil=0;
            previewError=seedError=null;
            seedEntry=SeedDigits;
            buildAfter=Time.unscaledTime+(immediate?0:.22f);
            if(reference!=null&&reference.Code==draft.Code&&reference!=preview)
            {
                preview?.Release();
                preview=reference;
            }
        }

        void UpdatePreview()
        {
            if(previewTask!=null)
            {
                if(!previewTask.IsCompleted)return;
                var finished=previewTask;
                previewTask=null;
                bool cancelled=previewCancel.IsCancellationRequested||finished.IsCanceled;
                previewCancel.Dispose();
                previewCancel=null;
                if(finished.IsFaulted)
                {
                    var error=finished.Exception.GetBaseException();
                    if(!cancelled)
                    {
                        Debug.LogException(error);
                        if(buildCode==draft.Code)previewError="Could not build this world. Try again.";
                    }
                }
                else if(!cancelled&&buildCode==draft.Code&&!PreviewCurrent)
                {
                    if(preview!=reference)preview?.Release();
                    preview=finished.Result;
                    preview.Upload();
                }
            }
            if(PreviewCurrent&&retainedStartId!=null)
            {
                previewStart=preview.World.Counties.Find(retainedStartId);
                retainedStartId=null;
            }
            if(PreviewCurrent||previewError!=null||Time.unscaledTime<buildAfter)return;
            var requested=draft.Copy();
            buildCode=requested.Code;
            previewCancel=new CancellationTokenSource();
            var token=previewCancel.Token;
            previewTask=Task.Run(()=>new WorldPreview(GeneratedWorld.Generate(requested,token),token:token),token);
        }

        Rect ViewArea=>new(previewCenter.x-.5f/previewZoom,previewCenter.y-.5f/previewZoom,
            1/previewZoom,1/previewZoom);
        bool HasRegion=>region!=null&&regionArea==ViewArea&&regionCode==preview?.Code&&reference==null;
        void DropRegion()
        {
            regionCancel?.Cancel();
            regionCancel?.Dispose();
            regionCancel=null;
            region?.Release();
            region=null;
            regionCode=null;
            regionFailed=false;
        }

        void UpdateRegion()
        {
            bool eligible=previewZoom>=4&&reference==null&&PreviewCurrent;
            if((!eligible||regionCode!=preview.Code||regionArea!=ViewArea)&&regionCode!=null)
                DropRegion();
            if(regionTask!=null)
            {
                if(!regionTask.IsCompleted)return;
                var finished=regionTask;
                regionTask=null;
                if(finished.IsFaulted)
                {
                    Debug.LogException(finished.Exception.GetBaseException());
                    regionFailed=regionCode!=null;
                }
                else if(regionCancel!=null)
                {
                    region=finished.Result;
                    region.Upload();
                }
            }
            if(!eligible||regionFailed||region!=null)return;
            if(regionCode==null)
            {
                regionCode=preview.Code;
                regionArea=ViewArea;
                regionAfter=Time.unscaledTime+.28f;
            }
            if(Time.unscaledTime<regionAfter)return;
            regionCancel=new CancellationTokenSource();
            var token=regionCancel.Token;
            var world=preview.World;
            var area=regionArea;
            regionTask=Task.Run(()=>new WorldPreview(world,area,token));
        }

        void LoadSeedEntry()
        {
            string text=seedEntry.Trim();
            if(text.Length==6&&int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out int number))
                draft=new WorldRecipe{seed=number,type=draft.type,conversion=draft.conversion,
                    regionalRoads=draft.version<6||draft.regionalRoads};
            else if(WorldRecipe.TryParse(text,out var full))draft=full;
            else {seedError=$"Enter six digits or a PCW1–PCW{WorldRecipe.CurrentVersion} code.";return;}
            GUI.FocusControl(null);
            RequestPreview(true);
        }

        bool SetupButton(Rect r,string label,bool active=false,bool available=true)
        {
            Fill(r,active?Accent:Well);
            bool on=GUI.enabled;
            GUI.enabled=on&&available;
            bool click=Hit(r);
            Text(r,label,15,!available?Muted:active?Ink:Paper,TextAnchor.MiddleCenter,true);
            GUI.enabled=on;
            return click;
        }

        internal static Rect PreviewChart(float w,float h)
        {
            float side=Mathf.Min(h,w-580);
            return new Rect((w-side)*.535f,(h-side)*.5f,side,side);
        }

        void DrawWorldSetup()
        {
            if(roadPlan!=null||roadPlanError!=null){DrawRegionalPlan();return;}
            var e=Event.current;
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape&&GUI.GetNameOfFocusedControl()!="preview-search")
            {
                e.Use();
                if(confirmWorld)confirmWorld=false;
                else {GUI.FocusControl(null);DisposeWorldSetup();return;}
            }
            if(e.type==EventType.Layout){UpdatePreview();UpdateRegion();}
            // The map occupies the largest true square between two desktop inspectors.
            float w=Screen.width/uiScale,h=Screen.height/uiScale;
            Rect chart=PreviewChart(w,h);
            float left=chart.x,right=w-chart.xMax;
            bool enabled=GUI.enabled;
            GUI.enabled=enabled&&!confirmWorld;
            Fill(new Rect(0,0,w,h),new Color32(14,19,24,255));
            Fill(new Rect(0,0,left,h),Surface);
            Fill(new Rect(chart.xMax,0,right,h),Surface);
            float controls=Mathf.Min(398,left-(left<323?30:40));
            float summary=Mathf.Min(340,right-(right<281?30:40));
            float inset=(left-controls)*.5f;
            DrawWorldControls(inset,controls,h);
            DrawWorldMap(chart);
            DrawWorldSummary(chart.xMax+(right-summary)*.5f,summary,h);
            float bottom=h-60;
            Fill(new Rect(inset,bottom-16,controls,1),Line);
            bool close=SetupButton(new Rect(inset,bottom,88,40),"Cancel");
            bool available=PreviewCurrent&&!SeedPending;
            bool createNow=SetupButton(new Rect(inset+98,bottom,controls-98,40),"Create world",available,available);
            GUI.enabled=enabled;
            if(createNow&&map!=null){createNow=false;confirmWorld=true;}
            if(confirmWorld)
            {
                Fill(new Rect(0,0,w,h),new Color(.01f,.04f,.05f,.68f));
                float x=w*.5f-239,y=h*.5f-100;
                Frame(new Rect(x,y,478,200));
                Text(new Rect(x+25,y+16,432,36),"Replace the current world?",23,Paper,bold:true);
                Text(new Rect(x+25,y+57,432,26),"Unsaved changes to the current world will be lost.",16,Warm);
                Text(new Rect(x+25,y+83,432,26),"Go back to save your progress before switching.",15,Muted);
                if(SetupButton(new Rect(x+25,y+132,192,42),"Go back"))confirmWorld=false;
                createNow=SetupButton(new Rect(x+228,y+132,225,42),"Replace world",true);
            }
            if(createNow||close)
            {
                GUI.FocusControl(null);
                if(createNow)AcceptWorldPreview();
                else DisposeWorldSetup();
            }
        }

        // The camera choice belongs to this launch, never to the world seed.
        void AcceptWorldPreview()
        {
            if(preview.World.Recipe.regionalRoads)
            {
                confirmWorld=false;
                DropRegion();
                roadPlan=new RegionalPlan(preview.World);
                return;
            }
            CommitWorldPreview(null);
        }

        void CommitWorldPreview(RoadNetwork roads)
        {
            var world=preview.World;
            pendingRoads=roads;
            pendingPreviewStart=previewStart==null?null:(world,previewStart.Label);
            DisposeWorldSetup();
            StartGeneratedWorld(world);
        }

        MapPoint TakePreviewStart()
        {
            var chosen=pendingPreviewStart;
            pendingPreviewStart=null;
            return chosen.HasValue&&chosen.Value.world==map.World?chosen.Value.point:map.StartingPoint;
        }

        void SetupSection(float x,float y,float width,string label)
        {
            Text(new Rect(x,y,width,24),label,13,Muted,bold:true);
            float start=TextWidth(label,13,true)+12;
            Fill(new Rect(x+start,y+11,width-start,1),Line);
        }

        bool SetupLink(Rect r,string label)
        {
            bool click=Hit(r);
            Text(r,label,14,GUI.enabled?Warm:Muted,TextAnchor.MiddleRight);
            return click;
        }

        GUIStyle seedField;
#if COUNTY_CAPTURE_SMOKE
        internal Action<string> CaptureWorldCode;
#endif

        void DrawWorldControls(float x,float width,float height)
        {
            float gap=(height-750)/5;
            Glyph(new Rect(x,19,38,38),"crest",Accent);
            Text(new Rect(x+50,14,width-50,30),"New world",24,Paper,bold:true);
            Text(new Rect(x+50,41,width-50,21),$"{draft.ExtentMiles:N0} × {draft.ExtentMiles:N0} miles",15,Muted);
            if(draft.version>=6&&draft.version<WorldRecipe.CurrentVersion&&!SeedPending&&
                SetupLink(new Rect(x+width-104,36,104,26),$"Use PCW{WorldRecipe.CurrentVersion}"))
                Upgrade();

            float y=77+gap;
            SetupSection(x,y,width-88,"SEED OR WORLD CODE");
            if(SetupLink(new Rect(x+width-80,y,80,24),"New seed"))
            {
                draft.seed=FreshSeed();
                if(draft.version<6)draft.regionalRoads=true;
                draft.version=WorldRecipe.CurrentVersion;
                GUI.FocusControl(null);
                RequestPreview(true);
            }
            y+=29;
            var evt=Event.current;
            bool enter=evt.type==EventType.KeyDown&&GUI.GetNameOfFocusedControl()=="world-seed"&&
                (evt.keyCode==KeyCode.Return||evt.keyCode==KeyCode.KeypadEnter);
            if(enter)evt.Use();
            seedField??=new GUIStyle(field){alignment=TextAnchor.MiddleLeft,font=interfaceFont,
                fontSize=16,padding=new RectOffset(10,8,0,0)};
            GUI.SetNextControlName("world-seed");
            string value=GUI.TextField(new Rect(x,y,width-98,33),seedEntry,64,seedField);
            if(seedEntry!=value){seedEntry=value;seedError=null;}
            Rect action=new(x+width-91,y,91,33);
            if(SeedPending)
            {
                if(SetupButton(action,"Apply",true)||enter)LoadSeedEntry();
            }
            else if(SetupButton(action,Time.unscaledTime<copyUntil?"Copied":"Copy code"))
            {
                string shared=draft.Code;
#if COUNTY_CAPTURE_SMOKE
                if(CaptureWorldCode!=null)CaptureWorldCode(shared);
                else
#endif
                    GUIUtility.systemCopyBuffer=shared;
                copyUntil=Time.unscaledTime+1.25f;
            }
            // The entry scrolls while pasting. Keep the entire code visible
            // below it, splitting before the advanced values on narrow screens.
            string code=SeedPending?seedEntry.Trim():draft.Code;
            string help=seedError??(SeedPending&&!code.StartsWith("PCW",StringComparison.OrdinalIgnoreCase)?
                $"Apply six digits or a PCW1–PCW{WorldRecipe.CurrentVersion} code.":code);
            if(TextWidth(help,13)>width&&help.Length>1)
            {
                int split=help.LastIndexOf("-A",StringComparison.OrdinalIgnoreCase);
                if(split<12||help.Length-split<12)split=help.Length/2;
                Text(new Rect(x,y+34,width,16),help[..split],13,Muted);
                Text(new Rect(x,y+50,width,16),help[split..],13,Muted);
            }
            else Text(new Rect(x,y+36,width,22),help,13,seedError==null?Muted:Warm);

            y+=69+gap;
            if(draft.version>=20)
            {
                int changed=0;
                for(int i=0;i<TerrainOptions.Length;i++)if(TerrainAmount(i)!=50)changed++;
                float half=width*.5f;
                if(Choice(new Rect(x,y,half,26),"Landscape",!advancedTerrain))advancedTerrain=false;
                if(Choice(new Rect(x+half,y,half,26),changed==0?"Advanced":$"Advanced · {changed}",advancedTerrain))
                    advancedTerrain=true;
            }
            else SetupSection(x,y,width,"LANDSCAPE");
            if(advancedTerrain)DrawAdvanced();
            else DrawBasic();

            void DrawBasic()
            {
                y+=28;
                float column=(width+6)*.5f;
                for(int i=0;i<WorldTypes.Length;i++)
                {
                    string type=WorldTypes[i];
                    var row=new Rect(x+(i%2)*column,y+(i/2)*30,column-6,28);
                    bool chosen=draft.type==type;
                    if(chosen)Fill(row,new Color32(255,190,64,22));
                    if(Hit(row)&&!chosen)
                    {
                        draft=new WorldRecipe{version=draft.version,seed=draft.seed,type=type,counties=draft.counties,
                            states=draft.states,conversion=draft.conversion,regionalRoads=draft.regionalRoads};
                        RequestPreview(true);
                    }
                    float cy=row.center.y;
                    Fill(new Rect(row.x+7,cy-6,12,12),chosen?Accent:Border,6);
                    Fill(new Rect(row.x+9,cy-4,8,8),Surface,4);
                    if(chosen)Fill(new Rect(row.x+11,cy-2,4,4),Accent,2);
                    Text(new Rect(row.x+27,row.y,row.width-27,28),new WorldRecipe{type=type}.TypeName,
                        15,chosen?Warm:Paper,bold:chosen);
                }
                y+=130+gap;
                SetupSection(x,y,width-74,"TERRAIN");
                if(SetupLink(new Rect(x+width-70,y,70,24),"Reset all"))
                {
                    draft.rivers=draft.lakes=draft.hills=draft.ocean=50;
                    for(int i=0;i<TerrainOptions.Length;i++)TerrainAmount(i)=50;
                    RequestPreview();
                }
                y+=27;
                Tune("Rivers",ref draft.rivers);
                Tune("Lakes",ref draft.lakes);
                Tune("Hills",ref draft.hills);
                Tune("Ocean",ref draft.ocean,draft.HasOcean);
            }

            void DrawAdvanced()
            {
                y+=34;
                for(int i=0;i<TerrainOptions.Length;i++,y+=25)
                {
                    bool available=i!=6||draft.HasOcean;
                    var row=new Rect(x,y,width,25);
                    if(available&&Hit(row))advancedIndex=i;
                    bool chosen=advancedIndex==i;
                    if(chosen)
                    {
                        Fill(row,new Color32(255,190,64,22));
                        Fill(new Rect(x,y,3,25),Accent);
                    }
                    int amount=TerrainAmount(i);
                    Text(new Rect(x+10,y,width-106,25),TerrainOptions[i].label,15,
                        !available?Muted:chosen?Warm:Paper,bold:chosen);
                    Text(new Rect(x+width-96,y,86,25),available?amount.ToString():"Inland map",14,
                        available&&amount!=50?Warm:Muted,TextAnchor.MiddleRight);
                }
                y+=6+gap;
                var option=TerrainOptions[advancedIndex];
                SetupSection(x,y,width-56,option.label.ToUpperInvariant());
                if(SetupLink(new Rect(x+width-48,y,48,24),"Reset")&&TerrainAmount(advancedIndex)!=50)
                {
                    TerrainAmount(advancedIndex)=50;
                    RequestPreview();
                }
                y+=24;
                Tune("Strength",ref TerrainAmount(advancedIndex));
                Text(new Rect(x,y,width,19),option.effect,14,Paper);
                Text(new Rect(x,y+19,width,19),option.hint,14,Muted);
                y+=36;
            }

            y+=13+gap;
            SetupSection(x,y,width,"WORLD SETTINGS");
            y+=29;
            string surveyNote=draft.version==WorldRecipe.CurrentVersion?"Dry land sets state and county counts.":
                draft.version==19?$"Use PCW{WorldRecipe.CurrentVersion} for advanced terrain controls.":
                draft.version==18?$"PCW{WorldRecipe.CurrentVersion} reshapes shores and the seabed.":
                draft.version==17?$"PCW{WorldRecipe.CurrentVersion} changes rivers and lake outlets.":
                draft.version==16?$"PCW{WorldRecipe.CurrentVersion} reshapes banks and confluences.":
                draft.version>=14?$"PCW{WorldRecipe.CurrentVersion} can alter rivers, valleys and sites.":
                $"PCW{WorldRecipe.CurrentVersion} reshapes this landscape.";
            Text(new Rect(x,y,width,28),surveyNote,14,Muted);
            y+=39;
            if(draft.version<6)
            {
                if(SetupButton(new Rect(x,y,width,30),$"Use PCW{WorldRecipe.CurrentVersion} · 500 miles and states",false,!SeedPending))
                    Upgrade();
            }
            else if(Option("Roads","Regional","No roads",draft.regionalRoads))
            {
                string chosen=previewStart?.Id??retainedStartId;
                draft.regionalRoads=!draft.regionalRoads;
                RequestPreview(true);
                retainedStartId=chosen;
            }
            y+=39;
            bool organic=draft.conversion==LandConversion.Organic;
            if(Option("Farmland","Organic","Unrestricted",organic))
            {
                draft.conversion=organic?LandConversion.Unrestricted:LandConversion.Organic;
                RequestPreview(true);
            }
            Text(new Rect(x,y+34,width,21),draft.conversion==LandConversion.Organic?
                "Growth favors vacant lots and poorer soil.":
                "Soil has little effect on urban growth.",14,Muted);

            void Upgrade()
            {
                if(draft.version<6){draft.regionalRoads=true;showBorders=showCities=true;}
                showStates=true;
                draft.version=WorldRecipe.CurrentVersion;
                RequestPreview(true);
            }

            bool Option(string title,string first,string second,bool useFirst)
            {
                Text(new Rect(x,y,80,30),title,15,Paper);
                float span=Mathf.Min(220,width-82),left=x+width-span;
                bool a=Choice(new Rect(left,y,span*.45f,30),first,useFirst);
                bool b=Choice(new Rect(left+span*.45f,y,span*.55f,30),second,!useFirst);
                return !SeedPending&&(useFirst?b:a);
            }

            bool Choice(Rect r,string label,bool active)
            {
                Fill(r,active?Line:Well);
                bool click=Hit(r);
                if(active)Fill(new Rect(r.x,r.yMax-2,r.width,2),Accent);
                Text(r,label,14,active?Paper:Muted,TextAnchor.MiddleCenter,active);
                return click;
            }

            void Tune(string label,ref int amount,bool available=true)
            {
                Text(new Rect(x,y,66,30),label,15,available?Paper:Muted);
                float left=x+72,track=width-116;
                if(available)
                {
                    // Retain the native slider's keyboard focus and mouse capture.
                    Color prior=GUI.color;
                    GUI.color=Color.clear;
                    float result=GUI.HorizontalSlider(new Rect(left-6,y+6,track+12,20),amount,0,100);
                    GUI.color=prior;
                    int rounded=Mathf.RoundToInt(result);
                    if(amount!=rounded){amount=rounded;RequestPreview();}
                    float fill=track*amount/100f;
                    Fill(new Rect(left,y+14,track,3),Line);
                    Fill(new Rect(left,y+14,fill,3),Accent);
                    Fill(new Rect(left+track*.5f,y+11,1,10),Muted);
                    Fill(new Rect(left+fill-5,y+9,10,13),Paper,2);
                    Text(new Rect(x+width-36,y,36,30),amount.ToString(),15,Paper,TextAnchor.MiddleRight);
                }
                else Text(new Rect(left,y,width-72,30),"Inland landscape",14,Muted,TextAnchor.MiddleRight);
                y+=30;
            }
        }

        void DrawWorldSummary(float x,float width,float height)
        {
            float gap=(height-750)/4;
            Text(new Rect(x,14,width,30),"World overview",22,Paper,bold:true);
            int miles=draft.ExtentMiles;
            Text(new Rect(x,41,width,21),$"{miles*miles:N0} sq mi total",15,Muted);
            Glyph(new Rect(x+width-34,23,30,30),"map",Accent);
            float y=77+gap;
            float factHeight=Mathf.Min(23,21+gap/5);
            // The draft has no survey yet. Never show counts from the previous
            // seed while the worker is calculating the new land area.
            var current=PreviewCurrent?preview:null;
            if(current!=null)
            {
                const float total=WorldAtlas.Size*WorldAtlas.Size;
                float end=0;
                Color land=new Color32(150,191,113,255),ocean=new Color32(68,134,184,255),fresh=new Color32(112,203,227,255);
                Bar(current.Land,land);
                Bar(current.Ocean,ocean);
                Bar(current.Lakes+current.Rivers,fresh);
                y+=16;
                double area=current.World.States?.LandSquareMiles??miles*miles*(double)current.Land/total;
                Fact("Land",$"{area:N0} sq mi  ·  "+Percent(current.Land),land);
                Fact("Ocean",Percent(current.Ocean),ocean);
                Fact("Lakes and rivers",Percent(current.Lakes+current.Rivers),fresh);
                y+=5;
                Fact("Highest peak",current.Peak.ToString("N0")+" m");
                Fact("Mean fertility",current.MeanSoil+" / 100");
                string Percent(int count)=>(100*count/total).ToString("0.0")+"%";
                void Bar(int count,Color color)
                {
                    float length=count/total*width;
                    if(length>0)Fill(new Rect(x+end,y,length,7),color);
                    end+=length;
                }
            }
            else
            {
                Fill(new Rect(x,y,width,7),Well);
                Text(new Rect(x,y+16,width,24),previewError==null?"Surveying land and water…":"Survey unavailable",15,Muted);
                y+=21+5*factHeight;
            }
            y+=5;
            var survey=current?.World.Recipe;
            SurveyTotal(0,"States",current?.World.States==null?null:survey.states,StateLine);
            SurveyTotal(1,"Counties",survey?.counties,Warm);
            SurveyTotal(2,"Sites",survey?.version>=5?current.Cities.Count:null,Mint);

            y=253+gap*2;
            SetupSection(x,y,width,"MAP LAYERS");
            y+=28;
            bool states=draft.version>=8||reference?.World.States!=null;
            float rowHeight=states?27:31;
            Layer("Fertility","farms",ref showSoil);
            if(states)Layer("State lines","map",ref showStates,StateLine);
            Layer("County lines","boundaries",ref showBorders);
            bool cities=draft.version>=5||reference?.Cities.Count>0;
            bool surveyed=draft.version>=6||reference?.World.Recipe.version>=6;
            if(cities)Layer(surveyed?"Surveyed sites":"City limits","cities",ref showCities);
            y+=5;
            if(showSoil)
            {
                for(int i=0;i<56;i++)
                    Fill(new Rect(x+i*width/56,y+6,width/56+1,8),WorldPreview.SoilColor(i*100/55));
                Text(new Rect(x,y+18,110,21),"0  Low",13,Muted);
                Text(new Rect(x+width-110,y+18,110,21),"Rich  100",13,Muted,TextAnchor.MiddleRight);
            }
            else if(surveyed&&showCities)
            {
                SiteSymbol(new Vector2(x+8,y+12),6,true);
                Text(new Rect(x+22,y,96,23),"County seat",14,Paper);
                SiteSymbol(new Vector2(x+width*.54f,y+12),4,false);
                Text(new Rect(x+width*.54f+14,y,96,23),"Other sites",14,Paper);
                Text(new Rect(x,y+22,width,20),states&&showStates?
                    "Hover for state land and water totals.":"Zoom in for villages and hamlets.",14,Muted);
            }
            else if(cities&&showCities)
                Text(new Rect(x,y,width,32),previewZoom>=8?"Mint lines show city limits.":"Click a city marker to zoom.",14,Muted);
            else if(states&&showStates)
                Text(new Rect(x,y,width,32),"Hover for state land and water totals.",14,Muted);

            y=445+gap*3;
            bool searchable=CanFindCounty;
            if(searchable)
            {
                SetupSection(x,y,width-70,"COUNTY FINDER");
                if(SetupLink(new Rect(x+width-68,y,68,24),"Pin map"))
                    {reference=preview;previewSplit=.5f;GUI.FocusControl(null);}
            }
            else SetupSection(x,y,width,"COMPARE");
            y+=30;
            if(searchable)DrawCountyFinder(x,y,width);
            else if(reference==null)
            {
                if(SetupButton(new Rect(x,y,width,33),"Pin current map",false,PreviewCurrent))
                    {reference=preview;previewSplit=.5f;}
                Text(new Rect(x,y+39,width,21),"Pin this view to compare seeds or",14,Muted);
                Text(new Rect(x,y+59,width,21),"adjust terrain side by side.",14,Muted);
            }
            else
            {
                float half=(width-8)*.5f;
                if(SetupButton(new Rect(x,y,half,33),"Restore"))
                {
                    draft=reference.World.Recipe.Copy();
                    RequestPreview(true);
                }
                if(SetupButton(new Rect(x+half+8,y,half,33),"Unpin"))
                {
                    if(reference!=preview)reference.Release();
                    reference=null;
                }
                Text(new Rect(x,y+39,width,21),"Drag the divider to compare.",14,Muted);
                Text(new Rect(x,y+59,width,21),"Create uses the right side.",14,Muted);
            }
            y=height-191;
            SetupSection(x,y,width,"NAVIGATION");
            y+=29;
            if(SetupButton(new Rect(x,y,34,30),"−",false,previewZoom>1))ZoomPreview(.5f,new Vector2(.5f,.5f));
            Text(new Rect(x+34,y,60,30),$"{previewZoom:0.#}×",15,Paper,TextAnchor.MiddleCenter,true);
            if(SetupButton(new Rect(x+94,y,34,30),"+",false,previewZoom<16))ZoomPreview(2,new Vector2(.5f,.5f));
            if(SetupButton(new Rect(x+width-92,y,92,30),"Fit map")){previewZoom=1;previewCenter=new Vector2(.5f,.5f);}
            y+=36;
            Text(new Rect(x,y,width,22),"Scroll to zoom  ·  Drag to pan",14,Muted);
            if(previewStart!=null)
            {
                Text(new Rect(x,y+21,width-54,23),previewStart.Name,14,Warm,bold:true);
                if(SetupLink(new Rect(x+width-52,y+21,52,23),"Reset"))previewStart=null;
            }
            else Text(new Rect(x,y+21,width,23),searchable&&showBorders?"Click land to start at its county seat.":
                draft.version>=6&&showCities?"Click a site to start there.":"Hover for local details.",14,Muted);
            Fill(new Rect(x,height-76,width,1),Line);
            if(SetupButton(new Rect(x,height-60,width,40),"Locate starting point",false,PreviewCurrent))
            {
                previewCenter=StartLocation(preview);
                previewZoom=8;
                if(reference!=null)previewSplit=.15f;
                ClampPreview();
            }

            void Layer(string name,string glyph,ref bool active,Color? accent=null)
            {
                var row=new Rect(x,y,width,rowHeight);
                if(Hit(row))active=!active;
                Glyph(new Rect(x,row.center.y-9.5f,19,19),glyph,active?accent??Warm:Muted);
                Text(new Rect(x+30,y,width-55,rowHeight),name,15,Paper);
                Rect box=new(x+width-18,row.center.y-8,16,16);
                if(active)Switch(box,true);
                else Outline(box,Border);
                y+=rowHeight;
            }
            void SurveyTotal(int column,string name,int? count,Color color)
            {
                float span=width/3,start=x+column*span;
                if(column>0)Fill(new Rect(start,y+5,1,30),Line);
                Text(new Rect(start,y,span,22),count?.ToString("N0")??"—",18,color,TextAnchor.MiddleCenter,true);
                Text(new Rect(start,y+21,span,18),name,14,Muted,TextAnchor.MiddleCenter);
            }
            void Fact(string key,string value,Color? swatch=null)
            {
                float start=x;
                if(swatch.HasValue)
                {
                    Fill(new Rect(x,y+(factHeight-7)*.5f,7,7),swatch.Value);
                    start+=16;
                }
                Text(new Rect(start,y,136,factHeight),key,15,Muted);
                Text(new Rect(x,y,width,factHeight),value,15,Paper,TextAnchor.MiddleRight,true);
                y+=factHeight;
            }
        }

        Vector2 StartLocation(WorldPreview view,bool current=true)
        {
            var point=current&&previewStart!=null?previewStart.Label:view.World.Start;
            return new Vector2((float)(point.X/view.World.ExtentMetres),(float)(point.Z/view.World.ExtentMetres));
        }

        void FilterPreview(string value)
        {
            previewQuery=value;
            previewMatch=0;
            if(string.IsNullOrWhiteSpace(value))previewMatches.Clear();
            else FindCountySeats(preview.World.Counties,previewMatches,value);
        }

        void DrawCountyFinder(float x,float y,float width)
        {
            string value=CountySearch(new Rect(x,y,width,28),"preview-search",previewQuery,out bool enter);
            if(value!=previewQuery)FilterPreview(value);
            int count=previewMatches.Count;
            if(count==0)
            {
                Text(new Rect(x,y+34,width,24),string.IsNullOrWhiteSpace(value)?
                    "Choose a result to start at its seat.":"No matching counties or seats.",14,Muted);
                return;
            }
            y+=33;
            if(count>1)
            {
                if(SetupButton(new Rect(x,y,26,42),"‹"))previewMatch=(previewMatch+count-1)%count;
                if(SetupButton(new Rect(x+width-26,y,26,42),"›"))previewMatch=(previewMatch+1)%count;
                x+=30;width-=60;
            }
            var (county,seat)=previewMatches[previewMatch];
            var row=new Rect(x,y,width,42);
            Fill(row,Well);
            if(Hit(row)||enter)FocusCounty(county);
            Text(new Rect(x,y,width,22),county.Name,14,Paper,TextAnchor.MiddleCenter,true);
            string index=count>1?$"  ·  {previewMatch+1} / {count}":"";
            Text(new Rect(x,y+20,width,21),seat.Name+index,13,Mint,TextAnchor.MiddleCenter);
        }

        void FocusCounty(JurisdictionMap.Area county)
        {
            if(!PreviewCurrent||preview.World.Counties.SeatOf(county) is not { } seat)return;
            previewStart=seat;
            previewCenter=StartLocation(preview);
            previewZoom=16;
            ClampPreview();
        }

        static void SiteSymbol(Vector2 point,float radius,bool seat)
        {
            float x=point.x,y=point.y,r=radius;
            Fill(new Rect(x-r-2,y-r-2,2*r+4,2*r+4),Ink,seat?4:r+2);
            Fill(new Rect(x-r,y-r,2*r,2*r),Mint,seat?2:r);
            if(seat)Fill(new Rect(x-r*.5f,y-r*.5f,r,r),Ink,r*.5f);
        }
        void ClampPreview()
        {
            float half=.5f/previewZoom;
            previewCenter.x=Mathf.Clamp(previewCenter.x,half,1-half);
            previewCenter.y=Mathf.Clamp(previewCenter.y,half,1-half);
        }
        void ZoomPreview(float factor,Vector2 anchor)
        {
            float next=Mathf.Clamp(previewZoom*factor,1,16);
            previewCenter+=(anchor-new Vector2(.5f,.5f))*(1/previewZoom-1/next);
            previewZoom=next;
            ClampPreview();
        }

        void DrawWorldMap(Rect chart)
        {
            Fill(chart,Well);
            var e=Event.current;
            Vector2 cursor=e.mousePosition;
            bool inside=chart.Contains(cursor);
            Vector2 uv=new((cursor.x-chart.x)/chart.width,(chart.yMax-cursor.y)/chart.height);
            Vector2 At(Vector2 p)=>new(chart.center.x+(p.x-previewCenter.x)*chart.width*previewZoom,
                chart.center.y-(p.y-previewCenter.y)*chart.height*previewZoom);
            // Use projected dry land per county so that an archipelago and an
            // inland map reveal names at comparable spacing on screen.
            float CountySpan(WorldPreview item)=>item.World.Recipe.counties<=16?float.PositiveInfinity:
                chart.width*previewZoom*Mathf.Sqrt((float)item.Land/item.World.Recipe.counties)/WorldAtlas.Size;
            float split=reference==null?0:previewSplit;
            var inspected=uv.x<split?reference:preview;
            CityPreview marker=null;
            if(inside&&showCities&&inspected!=null&&e.type==EventType.MouseUp)
            {
                bool current=uv.x>=split;
                GatherMarkers(inspected,current?SliceBounds(split,1):SliceBounds(0,split),current);
            }
            int id=GUIUtility.GetControlID(FocusType.Passive);
            if(GUI.enabled)
            {
                if(inside&&e.type==EventType.ScrollWheel)
                {
                    ZoomPreview(e.delta.y<0?1.25f:.8f,uv);
                    e.Use();
                }
                if(inside&&e.type==EventType.MouseDown&&e.button==0)
                {
                    GUI.FocusControl(null);
                    GUIUtility.hotControl=id;
                    previewPress=cursor;
                    dragDivider=reference!=null&&Mathf.Abs(uv.x-previewSplit)*chart.width<17;
                    e.Use();
                }
                if(GUIUtility.hotControl==id&&e.type==EventType.MouseDrag)
                {
                    if(dragDivider)previewSplit=Mathf.Clamp(uv.x,.08f,.92f);
                    else
                    {
                        previewCenter+=new Vector2(-e.delta.x,e.delta.y)/(chart.width*previewZoom);
                        ClampPreview();
                    }
                    e.Use();
                }
                if(GUIUtility.hotControl==id&&e.type==EventType.MouseUp)
                {
                    GUIUtility.hotControl=0;
                    if(!dragDivider&&marker!=null&&(previewPress-cursor).sqrMagnitude<16)
                    {
                        if(uv.x>=split&&PreviewCurrent&&draft.version>=6)previewStart=marker.Area;
                        previewZoom=16;
                        previewCenter=marker.Center;
                        if(reference!=null)previewSplit=uv.x<split?.85f:.15f;
                        ClampPreview();
                    }
                    else if(!dragDivider&&inside&&showBorders&&CanFindCounty&&(previewPress-cursor).sqrMagnitude<16)
                    {
                        var p=previewCenter+(uv-new Vector2(.5f,.5f))/previewZoom;
                        double x=p.x*preview.World.ExtentMetres,z=p.y*preview.World.ExtentMetres;
                        if(preview.World.WaterAt(x,z,out _)==0)
                            FocusCounty(preview.World.Counties.CountyAt(new MapPoint(x,z)));
                    }
                    e.Use();
                }
            }
            if(preview!=null&&e.type==EventType.Repaint)
            {
                if(reference!=null)DrawSlice(reference,0,split);
                DrawSlice(preview,split,1);
                if(reference!=null)
                {
                    float bx=chart.x+split*chart.width;
                    Fill(new Rect(bx-1.5f,chart.y,3,chart.height),Paper);
                    var grip=new Rect(bx-16,chart.center.y-18,32,36);
                    Fill(grip,Ink,12);
                    Text(grip,"‹ ›",19,Paper,TextAnchor.MiddleCenter,true);
                }
                // Pinned and current maps can have different physical scales.
                var scaleView=inside?inspected:reference??preview;
                float miles=scaleView.World.Recipe.ExtentMiles/previewZoom;
                int scale=miles>=750?100:miles>=300?50:miles>=140?20:miles>=65?10:5;
                float extent=chart.width*scale/miles;
                Fill(new Rect(chart.x+12,chart.yMax-50,extent+20,38),Surface,2);
                Fill(new Rect(chart.x+22,chart.yMax-23,extent,2),Accent);
                Text(new Rect(chart.x+22,chart.yMax-49,extent,23),scale+" mi",13,Paper,TextAnchor.MiddleCenter,true);
                if(previewZoom>=4&&reference==null&&PreviewCurrent)
                {
                    var badge=new Rect(chart.xMax-151,chart.yMax-49,139,37);
                    Fill(badge,Surface,2);
                    string status=HasRegion?$"{preview.World.ExtentMetres/previewZoom/WorldPreview.RegionSize:0} m detail":
                        regionFailed?"Overview":"Refining…";
                    Text(badge,status,14,HasRegion?Accent:Paper,TextAnchor.MiddleCenter,true);
                }
                if(inside&&marker!=null&&inspected.World.Recipe.version>=6)
                {
                    var site=marker.Area;
                    var county=inspected.World.Counties.Find(site.CountyId);
                    var state=showStates?inspected.World.States?.StateFor(site):null;
                    var card=Inspection(448,85,state,56);
                    var title=site.Name+"  ·  "+site.SettlementType+(site.IsCountySeat?"  ·  County seat":"");
                    Text(new Rect(card.x+8,card.y+4,432,25),title,TextWidth(title,16,true)>432?14:16,Mint,TextAnchor.MiddleCenter,true);
                    string action=uv.x<split?"Pinned map":site==previewStart?"Opening view":"Click to start here";
                    Text(new Rect(card.x+8,card.y+28,432,20),showBorders?county?.Name+"  ·  "+action:action,
                        14,Paper,TextAnchor.MiddleCenter);
                    hudText.wordWrap=true;
                    Text(new Rect(card.x+12,card.y+47,424,34),"Surveyed site  ·  "+site.SiteReason,14,Muted,TextAnchor.MiddleCenter);
                    hudText.wordWrap=false;
                }
                else if(inside)
                {
                    var world=inspected.World;
                    var p=previewCenter+(uv-new Vector2(.5f,.5f))/previewZoom;
                    const int n=WorldAtlas.Size;
                    int i=Mathf.Clamp((int)(p.x*n),0,n-1)+n*Mathf.Clamp((int)(p.y*n),0,n-1);
                    double east=p.x*world.ExtentMetres,north=p.y*world.ExtentMetres;
                    var location=new MapPoint(east,north);
                    var state=showStates?world.States?.StateAt(location):null;
                    var countyArea=showBorders?world.Counties.CountyAt(location):null;
                    var city=showCities?world.Counties.CityAt(location):null;
                    bool detailed=HasRegion||world.Shores!=null;
                    byte wet=detailed?world.WaterAt(east,north,out _):world.Atlas.Water[i];
                    double height=detailed?world.Height(east,north):world.Atlas.Ground[i];
                    double fertility=detailed?world.Fertility(east,north):world.Atlas.Fertility[i];
                    string info=wet switch
                    {
                        1=>"Ocean",2=>"Lake",3=>"River",
                        _=>(countyArea?.Name??"Land")+"   ·   "+Math.Round(height)+
                            " m   ·   Fertility "+Math.Round(fertility)+"/100"
                    };
                    float panel=Mathf.Min(430,chart.width-300);
                    var seat=showCities&&showBorders&&wet==0?world.Counties.SeatOf(countyArea):null;
                    var card=Inspection(panel,city!=null||seat!=null?57:35,state,12);
                    Text(new Rect(card.x,card.yMax-35,panel,35),info,15,Paper,TextAnchor.MiddleCenter,true);
                    if(city!=null||seat!=null)
                    {
                        var nameBox=new Rect(card.x,card.y,panel,28);
                        string name=city!=null?city.Name+"  ·  "+(city.SettlementType??"City limits"):
                            "County seat  ·  "+seat.Name;
                        Text(nameBox,name,14,Mint,TextAnchor.MiddleCenter,true);
                    }
                }
            }
            if(!PreviewCurrent)
            {
                var badge=new Rect(chart.center.x-182,chart.center.y-29,364,58);
                Fill(badge,Surface,12);
                if(previewError!=null)
                {
                    if(SetupButton(badge,previewError))RequestPreview(true);
                }
                else
                {
                    Text(badge,preview==null?"Generating world…":"Updating preview…",17,Paper,TextAnchor.MiddleCenter,true);
                    Fill(new Rect(badge.x+12+240*Mathf.PingPong(Time.unscaledTime*.85f,1),badge.yMax-6,100,3),Accent,2);
                }
            }

            Rect SliceBounds(float left,float right)=>new(chart.x+left*chart.width,chart.y,
                (right-left)*chart.width,chart.height);

            // Place the same state summary above a site or a terrain reading.
            // Keep it away from the pointer, including on the pinned half.
            Rect Inspection(float width,float height,StateSurvey.State state,float bottom)
            {
                float header=state==null?0:48;
                float top=chart.yMax-bottom-height-header;
                if(cursor.y>top-8)top=chart.y+56;
                float x=chart.center.x-width*.5f;
                if(state!=null)
                {
                    Fill(new Rect(x,top,width,header),StateInk);
                    string count=state.CountyCount==1?"1 county":state.CountyCount+" counties";
                    Text(new Rect(x,top+2,width,23),state.Name+"  ·  "+count,16,StateLine,TextAnchor.MiddleCenter,true);
                    Text(new Rect(x,top+23,width,22),
                        $"Land {state.LandSquareMiles:N0} sq mi   ·   Water {state.WaterSquareMiles:N0} sq mi",
                        14,Paper,TextAnchor.MiddleCenter);
                }
                var body=new Rect(x,top+header,width,height);
                Fill(body,Surface,2);
                return body;
            }

            // Hit testing and painting share the same collision decisions,
            // including at the divider of two differently surveyed maps.
            void GatherMarkers(WorldPreview item,Rect bounds,bool current)
            {
                previewMarkers.Clear();
                bool compact=CountySpan(item)<95;
                float nearest=compact?7*7:12*12;
                bool hover=bounds.Contains(cursor);
                foreach(var city in item.Cities)
                {
                    bool selected=current&&city.Area==previewStart;
                    if(!selected&&(!city.VisibleAt(previewZoom)||compact&&!city.Area.IsCountySeat))continue;
                    var point=At(city.Center);
                    if(!bounds.Contains(point))continue;
                    point.x=Mathf.Clamp(point.x,bounds.x+10,bounds.xMax-10);
                    point.y=Mathf.Clamp(point.y,bounds.y+10,bounds.yMax-10);
                    bool hidden=false;
                    if(compact&&showStates&&!selected)
                    {
                        foreach(var state in item.World.States.Areas)
                        {
                            var p=At(new Vector2((float)(state.Label.X/item.World.ExtentMetres),
                                (float)(state.Label.Z/item.World.ExtentMetres)));
                            if(Mathf.Abs(p.x-point.x)<78&&Mathf.Abs(p.y-point.y)<26){hidden=true;break;}
                        }
                        if(hidden)continue;
                    }
                    foreach(var other in previewMarkers)
                    {
                        float gap=city.Radius+other.city.Radius+6;
                        if((other.point-point).sqrMagnitude<gap*gap){hidden=true;break;}
                    }
                    if(hidden&&!selected)continue;
                    previewMarkers.Add((city,point));
                    if(!hover)continue;
                    float distance=(point-cursor).sqrMagnitude;
                    if(distance<nearest){nearest=distance;marker=city;}
                }
            }

            void DrawSlice(WorldPreview item,float left,float right)
            {
                var bounds=SliceBounds(left,right);
                var area=new Rect(previewCenter.x+(left-.5f)/previewZoom,previewCenter.y-.5f/previewZoom,
                    (right-left)/previewZoom,1/previewZoom);
                var raster=HasRegion?region:item;
                if(raster!=item)area=new Rect(0,0,1,1);
                GUI.DrawTextureWithTexCoords(bounds,showSoil?raster.Soil:raster.Terrain,area,false);
                if(showBorders)GUI.DrawTextureWithTexCoords(bounds,raster.Borders,area,true);
                if(showStates&&raster.StateBorders)GUI.DrawTextureWithTexCoords(bounds,raster.StateBorders,area,true);
                var start=At(StartLocation(item,right==1));
                float span=CountySpan(item);
                previewLabels.Clear();
                previewLabels.Add(new Rect(start.x-12,start.y-12,24,24));
                if(showCities)
                {
                    foreach(var city in item.Cities)
                    {
                        var box=city.Bounds(chart,previewCenter,previewZoom);
                        if(Math.Max(box.width,box.height)<16||!box.Overlaps(bounds))continue;
                        var clip=Rect.MinMaxRect(Math.Max(box.x,bounds.x),Math.Max(box.y,bounds.y),
                            Math.Min(box.xMax,bounds.xMax),Math.Min(box.yMax,bounds.yMax));
                        var uvRect=new Rect((clip.x-box.x)/box.width,(box.yMax-clip.yMax)/box.height,
                            clip.width/box.width,clip.height/box.height);
                        city.DrawOutline(clip,uvRect);
                        previewLabels.Add(box);
                    }
                    GatherMarkers(item,bounds,right==1);
                    foreach(var (city,point) in previewMarkers)
                    {
                        SiteSymbol(point,span<95?3:city.Radius,city.Area.IsCountySeat);
                        previewLabels.Add(new Rect(point.x-10,point.y-10,20,20));
                    }
                }
                // Reserve state names before county and site names so a single
                // county sharing a state's anchor cannot hide the state.
                if(showStates&&item.World.States!=null)
                {
                    foreach(var state in item.World.States.Areas)
                    {
                        var point=Project(state.Label);
                        if(!bounds.Contains(point))continue;
                        if(Tag(state.Name,point,StateLine,state))continue;
                        for(int step=32;step<=96;step+=32)
                        {
                            if(Tag(state.Name,point+Vector2.up*step,StateLine,state)||
                                Tag(state.Name,point-Vector2.up*step,StateLine,state)||
                                Tag(state.Name,point+Vector2.right*step,StateLine,state)||
                                Tag(state.Name,point-Vector2.right*step,StateLine,state))break;
                        }
                    }
                }
                if(showCities)
                {
                    foreach(var (city,point) in previewMarkers)
                    {
                        if(marker!=city&&!(right==1&&previewStart==city.Area)&&
                            (span<165||previewZoom<(city.Priority==0?2:city.Priority<=2?4:8)))continue;
                        float top=Mathf.Min(point.y-12,city.Bounds(chart,previewCenter,previewZoom).y);
                        Tag(city.Area.Name,new Vector2(point.x,top-15),Mint);
                    }
                }
                if(showBorders&&span>=110)
                {
                    foreach(var county in item.World.Counties.Areas)
                    {
                        if(county.IsCity)continue;
                        var point=Project(county.Label);
                        if(Tag(county.Name,point,Paper,county:county))continue;
                        if(Tag(county.Name,point+Vector2.up*32,Paper,county:county))continue;
                        Tag(county.Name,point-Vector2.up*32,Paper,county:county);
                    }
                }
                Vector2 Project(MapPoint point)=>At(new Vector2((float)(point.X/item.World.ExtentMetres),
                    (float)(point.Z/item.World.ExtentMetres)));
                bool Tag(string name,Vector2 point,Color color,StateSurvey.State state=null,JurisdictionMap.Area county=null)
                {
                    if(bounds.width<140||!bounds.Contains(point)||point.y<chart.y+64||point.y>chart.yMax-70)return false;
                    int size=state==null?13:16;
                    float width=Math.Min(bounds.width-4,TextWidth(name,size,true)+(state==null?18:24));
                    float height=state==null?24:27;
                    var tag=new Rect(Mathf.Clamp(point.x-width*.5f,bounds.x+2,bounds.xMax-width-2),point.y-height*.5f,width,height);
                    foreach(var used in previewLabels)if(tag.Overlaps(used))return false;
                    if(county!=null&&item.World.Recipe.counties>16)
                    {
                        var offset=tag.center-chart.center;
                        var p=previewCenter+new Vector2(offset.x,-offset.y)/(chart.width*previewZoom);
                        if(!county.Contains(new MapPoint(p.x*item.World.ExtentMetres,p.y*item.World.ExtentMetres)))
                            return false;
                    }
                    if(state!=null)
                    {
                        // A nudged label must stay in the represented state.
                        var offset=tag.center-chart.center;
                        var p=previewCenter+new Vector2(offset.x,-offset.y)/(chart.width*previewZoom);
                        if(item.World.StateAt((int)(p.x*WorldAtlas.Size),(int)(p.y*WorldAtlas.Size))!=state.Index)
                            return false;
                        Fill(tag,StateInk);
                        Fill(new Rect(tag.x,tag.yMax-2,tag.width,2),StateLine);
                    }
                    else Fill(tag,new Color(.03f,.09f,.11f,.8f),2);
                    previewLabels.Add(tag);
                    Text(tag,name,size,color,TextAnchor.MiddleCenter,true);
                    return true;
                }
                if(start.x>bounds.x+11&&start.x<bounds.xMax-11&&start.y>bounds.y+11&&start.y<bounds.yMax-11)
                {
                    Fill(new Rect(start.x-10,start.y-10,20,20),Ink,10);
                    Fill(new Rect(start.x-7,start.y-7,14,14),Warm,7);
                    Fill(new Rect(start.x-3,start.y-3,6,6),Ink,3);
                }
                var r=item.World.Recipe;
                if(bounds.width>=225)
                {
                    Rect titleBar=new(bounds.x+12,bounds.y+12,201,34);
                    Fill(titleBar,Surface,2);
                    string comparison=reference==null?"":
                        reference.World.ExtentMetres!=preview.World.ExtentMetres?$" · {r.ExtentMiles} mi":
                        reference.World.Recipe.version!=preview.World.Recipe.version?$" · PCW{r.version}":"";
                    Text(titleBar,$"{r.TypeName} · {r.seed:D6}{comparison}",comparison.Length==0?15:13,
                        right<1?Warm:Paper,TextAnchor.MiddleCenter,true);
                }
            }
        }
    }
}
