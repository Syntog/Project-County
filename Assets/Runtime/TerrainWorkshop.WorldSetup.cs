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
        // The preview and the accepted world share the exact same generated data.
        // Build raster colors in the worker and only touch Unity textures on the main thread.
        sealed class WorldPreview
        {
            public readonly GeneratedWorld World;
            public readonly string Code;
            public readonly int Land,Ocean,Lakes,Rivers,MeanSoil,Peak;
            public Texture2D Terrain,Soil,Borders;
            public readonly List<CityPreview> Cities=new();
            Color32[] landColors,soilColors,borderColors;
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

            // At 16× a texel represents 98.23 m. Evaluate the same continuous fields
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
                    double step=TerrainMap.Extent*area.width/N;
                    double x0=TerrainMap.Extent*area.x,z0=TerrainMap.Extent*area.y;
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
                float inverseSpacing=(float)(N/(TerrainMap.Extent*area.width));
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
                double scale=m/(area.width*TerrainMap.Extent);
                double west=area.x*TerrainMap.Extent,south=area.y*TerrainMap.Extent;
                var seen=new HashSet<int>();
                foreach(var county in world.Counties.Areas)
                {
                    if(token.IsCancellationRequested)return;
                    if(county.IsCity)
                    {
                        if(!regional)Cities.Add(new CityPreview(county));
                        continue;
                    }
                    foreach(int edge in county.Ring)
                    {
                        int id=Math.Abs(edge)-1;
                        if(seen.Add(id))DrawBorder(world.Counties.BorderPoints(id));
                    }
                }
                // Reserve marker space for the seats and larger sites first.
                Cities.Sort((a,b)=>a.Priority!=b.Priority?a.Priority.CompareTo(b.Priority):
                    string.CompareOrdinal(a.Area.Id,b.Area.Id));
                void DrawBorder(IReadOnlyList<JurisdictionMap.Vertex> path)
                {
                    for(int k=1;k<path.Count;k++)
                    {
                        // Skip the outside frame of the world.
                        if(path[k-1].x==path[k].x&&(path[k].x==0||path[k].x==TerrainMap.Extent)||
                            path[k-1].z==path[k].z&&(path[k].z==0||path[k].z==TerrainMap.Extent))continue;
                        double x0=(path[k-1].x-west)*scale,y0=(path[k-1].z-south)*scale;
                        double x1=(path[k].x-west)*scale,y1=(path[k].z-south)*scale;
                        TraceBoundary(borderColors,m,x0,y0,x1,y1,wet);
                    }
                }
            }

            public void Upload()
            {
                Terrain=Texture(resolution,ref landColors);
                Soil=Texture(resolution,ref soilColors);
                Borders=Texture(RegionSize,ref borderColors);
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
                foreach(var city in Cities)if(city.Texture)UnityEngine.Object.Destroy(city.Texture);
            }
        }

        // Sample at half-pixel spacing and keep the strongest coverage at bends.
        // The dark edge separates mint city limits and amber county lines from snow.
        static void TraceBoundary(Color32[] pixels,int width,double x0,double y0,double x1,double y1,byte[] water=null)
        {
            int height=pixels.Length/width;
            if(Math.Max(x0,x1)<0||Math.Min(x0,x1)>=width||Math.Max(y0,y1)<0||Math.Min(y0,y1)>=height)return;
            bool city=water==null;
            int stride=city?0:water.Length==pixels.Length?width:WorldAtlas.Size;
            int sample=stride/width;
            float radius=city?1.25f:.75f;
            Color32 edge=new(13,33,43,175);
            Color32 line=city?new(142,255,227,255):new(255,213,135,255);
            double dx=x1-x0,dy=y1-y0;
            int steps=Math.Max(1,(int)Math.Ceiling(2*Math.Max(Math.Abs(dx),Math.Abs(dy))));
            for(int t=0;t<=steps;t++)
            {
                float x=(float)(x0+dx*t/steps),y=(float)(y0+dy*t/steps);
                for(int row=Math.Max(0,(int)y-2);row<=Math.Min((int)y+2,height-1);row++)
                for(int col=Math.Max(0,(int)x-2);col<=Math.Min((int)x+2,width-1);col++)
                {
                    float a=col+.5f-x,b=row+.5f-y;
                    float d=MathF.Sqrt(a*a+b*b)-radius;
                    if(d>=1.5f)continue;
                    int k=row*width+col;
                    byte wet=city?(byte)0:water[(row*stride+col)*sample];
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
            public float Radius=>Priority switch {0=>7,1=>6,2=>5,3=>4,4=>3,_=>2.5f};
            public bool VisibleAt(float zoom)=>Priority switch {5=>zoom>=4,4=>zoom>=2,_=>true};
            public Texture2D Texture;
            const double PixelsPerWorld=16*WorldPreview.RegionSize;
            readonly double west,north;
            readonly int width,height;
            Color32[] pixels;

            public CityPreview(JurisdictionMap.Area city)
            {
                Area=city;
                Priority=city.IsCountySeat?0:city.SettlementType switch
                {
                    "Regional city"=>1,"Small city"=>2,"Town"=>3,"Village"=>4,"Hamlet"=>5,_=>1
                };
                Center=new Vector2((float)(city.Label.X/TerrainMap.Extent),(float)(city.Label.Z/TerrainMap.Extent));
                const double scale=PixelsPerWorld/TerrainMap.Extent;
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
        static readonly string[] WorldIcons={"water","fields","raise","contours","lake","channel","map","terrain"};
        WorldRecipe draft;
        WorldPreview preview,reference;
        Task<WorldPreview> previewTask,regionTask;
        CancellationTokenSource regionCancel;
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
        string retainedStartId;
        (GeneratedWorld world,MapPoint point)? pendingPreviewStart;
        bool showSoil,showBorders,showCities,confirmWorld,dragDivider;
        bool WorldSetupOpen=>draft!=null;
        string SeedDigits=>draft.seed.ToString("D6",CultureInfo.InvariantCulture);
        bool SeedPending=>seedEntry!=SeedDigits;
        bool PreviewCurrent=>preview!=null&&preview.Code==draft.Code;

        void OpenWorldSetup()
        {
            CloseMenus();
            showSoil=false;
            showBorders=showCities=true;
            previewSplit=.5f;
            previewZoom=1;
            previewCenter=new Vector2(.5f,.5f);
            draft=map?.World?.Recipe.Copy()??new WorldRecipe{regionalRoads=true};
            RequestPreview(true);
        }

        void DisposeWorldSetup()
        {
            CancelRegionalPlan();
            retainedStartId=null;
            previewStart=null;
            previewMarkers.Clear();
            if(reference!=preview)reference?.Release();
            preview?.Release();
            reference=preview=null;
            // Workers never allocate Unity objects or publish changes directly to the scene.
            previewTask=null;
            DropRegion();
            regionTask=null;
            draft=null;
            confirmWorld=false;
        }

        void RequestPreview(bool immediate=false)
        {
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
                if(finished.IsFaulted)
                {
                    var error=finished.Exception.GetBaseException();
                    Debug.LogException(error);
                    if(buildCode==draft.Code)previewError="Could not build this world. Try again.";
                }
                else if(buildCode==draft.Code&&!PreviewCurrent)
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
            previewTask=Task.Run(()=>new WorldPreview(GeneratedWorld.Generate(requested)));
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
                draft=new WorldRecipe{seed=number,type=draft.type,counties=draft.counties,conversion=draft.conversion,
                    regionalRoads=draft.version<6||draft.regionalRoads};
            else if(WorldRecipe.TryParse(text,out var full))draft=full;
            else {seedError="Enter six digits or a PCW1–PCW6 code.";return;}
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

        void DrawWorldSetup()
        {
            if(roadPlan!=null||roadPlanError!=null){DrawRegionalPlan();return;}
            var e=Event.current;
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape)
            {
                e.Use();
                if(confirmWorld)confirmWorld=false;
                else {GUI.FocusControl(null);DisposeWorldSetup();return;}
            }
            if(e.type==EventType.Layout){UpdatePreview();UpdateRegion();}
            float w=Screen.width/uiScale,h=Screen.height/uiScale;
            float side=Mathf.Min(884,w-704,h-64);
            Rect sheet=new((w-side-658)*.5f,(h-side-32)*.5f,side+658,side+32);
            Rect chart=new(sheet.x+386,sheet.y+16,side,side);
            bool enabled=GUI.enabled;
            GUI.enabled=enabled&&!confirmWorld;
            Fill(new Rect(0,0,w,h),new Color(.015f,.045f,.065f,.86f));
            Frame(sheet);
            DrawWorldControls(sheet.x+26,chart.y,side);
            DrawWorldMap(chart);
            DrawWorldSummary(chart.xMax+24,chart.y,side);
            var cancel=new Rect(sheet.x+26,chart.yMax-48,109,46);
            var create=new Rect(sheet.x+145,cancel.y,217,46);
            bool close=SetupButton(cancel,"Cancel");
            bool available=PreviewCurrent&&!SeedPending;
            bool createNow=SetupButton(create,"Create world",available,available);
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

        void DrawWorldControls(float x,float top,float side)
        {
            float gap=(side-726)/5;
            Glyph(new Rect(x,top+7,46,46),"crest",Accent);
            Text(new Rect(x+59,top+1,270,32),"New world",26,Paper,bold:true);
            Text(new Rect(x+60,top+33,264,24),"1,000 × 1,000 miles",15,Accent);
            float y=top+61+gap;
            Text(new Rect(x,y,235,21),"LANDSCAPE",13,Muted,bold:true);
            y+=25;
            for(int i=0;i<WorldTypes.Length;i++)
            {
                string type=WorldTypes[i];
                var tile=new Rect(x+(i%2)*172,y+(i/2)*37,164,33);
                bool chosen=draft.type==type;
                Fill(tile,chosen?Accent:Well);
                if(Hit(tile)&&!chosen)
                {
                    draft=new WorldRecipe{seed=draft.seed,type=type,counties=draft.counties,conversion=draft.conversion,
                        regionalRoads=draft.version<6||draft.regionalRoads};
                    RequestPreview(true);
                }
                Glyph(new Rect(tile.x+10,tile.y+7,20,20),WorldIcons[i],chosen?Ink:Accent);
                Text(new Rect(tile.x+39,tile.y,123,33),new WorldRecipe{type=type}.TypeName,
                    15,chosen?Ink:Paper,bold:chosen);
            }
            y+=155+gap;
            Text(new Rect(x,y,217,26),"SEED OR WORLD CODE",13,Muted,bold:true);
            if(SetupButton(new Rect(x+224,y-3,112,31),"New seed"))
            {
                int old=draft.seed;
                var random=new System.Random(Guid.NewGuid().GetHashCode());
                int next=random.Next(999999);
                draft=new WorldRecipe{type=draft.type,counties=draft.counties,seed=next>=old?next+1:next,
                    conversion=draft.conversion,regionalRoads=draft.version<6||draft.regionalRoads};
                GUI.FocusControl(null);
                RequestPreview(true);
            }
            y+=34;
            var evt=Event.current;
            bool enter=evt.type==EventType.KeyDown&&GUI.GetNameOfFocusedControl()=="world-seed"&&
                (evt.keyCode==KeyCode.Return||evt.keyCode==KeyCode.KeypadEnter);
            if(enter)evt.Use();
            GUI.SetNextControlName("world-seed");
            string value=GUI.TextField(new Rect(x,y,227,34),seedEntry,64,field);
            if(seedEntry!=value){seedEntry=value;seedError=null;}
            if(SeedPending)
            {
                if(SetupButton(new Rect(x+235,y,101,34),"Apply",true)||enter)LoadSeedEntry();
            }
            else if(SetupButton(new Rect(x+235,y,101,34),Time.unscaledTime<copyUntil?"Copied":"Copy code"))
            {
                GUIUtility.systemCopyBuffer=draft.Code;
                copyUntil=Time.unscaledTime+1.25f;
            }
            Text(new Rect(x,y+37,336,22),seedError??(SeedPending?"Apply six digits or a PCW1–PCW6 code.":draft.Code),
                14,seedError==null?Muted:Warm);
            y+=70+gap;
            Fill(new Rect(x,y-11,336,1),Line);
            Text(new Rect(x,y,180,28),"TERRAIN",13,Muted,bold:true);
            if(SetupButton(new Rect(x+264,y-3,72,31),"Reset"))
            {
                draft.rivers=draft.lakes=draft.hills=draft.ocean=50;
                RequestPreview();
            }
            y+=34;
            Tune("Rivers","channel",ref draft.rivers);
            Tune("Lakes","lake",ref draft.lakes);
            Tune("Hills","contours",ref draft.hills);
            Tune("Ocean","water",ref draft.ocean,draft.HasOcean);
            y+=12+gap;
            Fill(new Rect(x,y-6,336,1),Line);
            Glyph(new Rect(x,y+14,20,20),"boundaries",Accent);
            Text(new Rect(x+29,y,150,48),"Counties",16,Paper);
            int change=0;
            if(SetupButton(new Rect(x+199,y+6,40,36),"−",false,draft.counties>4))change=-1;
            Text(new Rect(x+239,y,57,48),draft.counties.ToString(),18,Paper,TextAnchor.MiddleCenter,true);
            if(SetupButton(new Rect(x+296,y+6,40,36),"+",false,draft.counties<16))change=1;
            if(change!=0)
            {
                draft.counties+=change;
                showBorders=true;
                RequestPreview();
            }
            y+=47;
            Text(new Rect(x,y,108,32),"FARMLAND",13,Muted,bold:true);
            bool organic=draft.conversion==LandConversion.Organic;
            bool prefer=SetupButton(new Rect(x+108,y,96,32),"Organic",organic,!SeedPending);
            bool allow=SetupButton(new Rect(x+210,y,126,32),"Unrestricted",!organic,!SeedPending);
            if((prefer&&!organic)||(allow&&organic))
            {
                draft.conversion=prefer?LandConversion.Organic:LandConversion.Unrestricted;
                RequestPreview(true);
            }
            Text(new Rect(x,y+34,336,21),draft.conversion==LandConversion.Organic?
                "Growth favors vacant lots and less fertile fields.":
                "Soil quality has little effect on urban growth.",14,Muted);
            if(draft.version<WorldRecipe.CurrentVersion)
            {
                const string upgrade="Use surveyed settlements (PCW6)";
                if(SetupButton(new Rect(x,top+side-90,336,30),upgrade,false,!SeedPending))
                {
                    draft.version=WorldRecipe.CurrentVersion;
                    draft.regionalRoads=true;
                    showBorders=showCities=true;
                    RequestPreview(true);
                }
            }
            else
            {
                float row=top+side-90;
                Text(new Rect(x,row,106,32),"ROADS",13,Muted,bold:true);
                bool start=SetupButton(new Rect(x+108,row,96,32),"Regional",draft.regionalRoads,!SeedPending);
                bool empty=SetupButton(new Rect(x+210,row,126,32),"No roads",!draft.regionalRoads,!SeedPending);
                if((start||empty)&&draft.regionalRoads!=start)
                {
                    string chosen=previewStart?.Id??retainedStartId;
                    draft.regionalRoads=start;
                    RequestPreview(true);
                    retainedStartId=chosen;
                }
            }

            void Tune(string label,string icon,ref int amount,bool available=true)
            {
                Glyph(new Rect(x,y+8,19,19),icon,available?Accent:Muted);
                Text(new Rect(x+29,y,72,34),label,16,available?Paper:Muted);
                float left=x+100;
                if(available)
                {
                    // Keep the standard IMGUI slider's focus and drag capture.
                    Color prior=GUI.color;
                    GUI.color=Color.clear;
                    float result=GUI.HorizontalSlider(new Rect(left-6,y+9,207,19),amount,0,100);
                    GUI.color=prior;
                    int rounded=Mathf.RoundToInt(result);
                    if(amount!=rounded){amount=rounded;RequestPreview();}
                    float fill=195*amount/100f;
                    Fill(new Rect(left,y+15,195,5),Well,3);
                    Fill(new Rect(left,y+15,fill,5),Accent,3);
                    Fill(new Rect(left+97,y+12,1,11),Line);
                    Fill(new Rect(left+fill-7,y+10,15,15),Paper,8);
                    Text(new Rect(x+299,y,37,34),amount.ToString(),15,Accent,TextAnchor.MiddleRight,true);
                }
                else Text(new Rect(left,y,236,34),"Inland landscape",14,Muted,TextAnchor.MiddleRight);
                y+=34;
            }
        }

        void DrawWorldSummary(float x,float top,float side)
        {
            const int width=224;
            float gap=(side-726)/4;
            Text(new Rect(x,top,188,34),"Preview",21,Paper,bold:true);
            Glyph(new Rect(x+201,top+5,23,23),"layers",Accent);
            float y=top+43;
            Layer("Fertility","farms",ref showSoil);
            Layer("County lines","boundaries",ref showBorders);
            bool cities=draft.version>=5||reference?.Cities.Count>0;
            bool surveyed=draft.version>=6||reference?.World.Recipe.version>=6;
            if(cities)Layer(surveyed?"Settlements":"City limits","cities",ref showCities);
            if(showSoil)
            {
                for(int i=0;i<56;i++)
                    Fill(new Rect(x+i*4,y+6,4,9),WorldPreview.SoilColor(i*100/55));
                Text(new Rect(x,y+18,110,21),"0  Low",13,Muted);
                Text(new Rect(x+110,y+18,114,21),"Rich  100",13,Muted,TextAnchor.MiddleRight);
            }
            else if(surveyed&&showCities)
            {
                SiteSymbol(new Vector2(x+9,y+13),7,true);
                Text(new Rect(x+24,y+1,95,24),"County seat",14,Paper);
                SiteSymbol(new Vector2(x+128,y+13),4,false);
                Text(new Rect(x+141,y+1,83,24),"Other sites",14,Paper);
                Text(new Rect(x,y+21,width,19),"Zoom in for villages and hamlets.",14,Muted);
            }
            else if(cities&&showCities)
            {
                Fill(new Rect(x+6,y+13,12,12),Mint,3);
                Text(new Rect(x+28,y+3,width-28,32),previewZoom>=8?"Mint lines show city limits.":"Click a city marker to zoom.",14,Muted);
            }
            else Text(new Rect(x,y+4,width,32),"Toggle layers independently.",14,Muted);
            y+=50+gap;
            Fill(new Rect(x,y-9,width,1),Line);
            Text(new Rect(x,y,width,26),"WORLD OVERVIEW",13,Muted,bold:true);
            y+=33;
            if(preview!=null)
            {
                const float total=WorldAtlas.Size*WorldAtlas.Size;
                int end=0;
                Bar(preview.Land,new Color(.54f,.73f,.41f));
                Bar(preview.Ocean,new Color(.20f,.45f,.66f));
                Bar(preview.Lakes+preview.Rivers,new Color(.43f,.79f,.90f));
                y+=13;
                Fact("Land",Percent(preview.Land));
                Fact("Ocean",Percent(preview.Ocean));
                Fact("Lakes and rivers",Percent(preview.Lakes+preview.Rivers));
                Fact("Highest peak",preview.Peak.ToString("N0")+" m");
                Fact("Mean fertility",preview.MeanSoil+" / 100");
                if(preview.World.Recipe.version>=6)
                    Fact("County seats / sites",$"{preview.World.Recipe.counties} / {preview.Cities.Count}");
                string Percent(int count)=>(count/total).ToString("P1");
                void Bar(int count,Color color)
                {
                    int length=Mathf.RoundToInt(count/total*width);
                    if(length!=0)Fill(new Rect(x+end,y,length,7),color);
                    end+=length;
                }
            }
            y=top+387+gap*2;
            Fill(new Rect(x,y-9,width,1),Line);
            Text(new Rect(x,y,width,24),"COMPARE",13,Muted,bold:true);
            y+=33;
            if(reference==null)
            {
                if(SetupButton(new Rect(x,y,width,38),"Pin current map",false,PreviewCurrent))
                    {reference=preview;previewSplit=.5f;}
                Text(new Rect(x,y+44,width,21),"Pin a map, then tune it or",14,Muted);
                Text(new Rect(x,y+65,width,21),"load a different seed.",14,Muted);
            }
            else
            {
                if(SetupButton(new Rect(x,y,111,38),"Restore"))
                {
                    draft=reference.World.Recipe.Copy();
                    RequestPreview(true);
                }
                if(SetupButton(new Rect(x+119,y,105,38),"Unpin"))
                {
                    if(reference!=preview)reference.Release();
                    reference=null;
                }
                Text(new Rect(x,y+44,width,21),"Drag the divider to compare.",14,Muted);
                Text(new Rect(x,y+65,width,21),"Create uses the right side.",14,Muted);
            }
            y=top+519+gap*3;
            Fill(new Rect(x,y-9,width,1),Line);
            Text(new Rect(x,y,width,24),"NAVIGATION",13,Muted,bold:true);
            y+=32;
            if(SetupButton(new Rect(x,y,40,36),"−",false,previewZoom>1))ZoomPreview(.5f,new Vector2(.5f,.5f));
            Text(new Rect(x+39,y,65,36),$"{previewZoom:0.#}×",16,Paper,TextAnchor.MiddleCenter,true);
            if(SetupButton(new Rect(x+103,y,40,36),"+",false,previewZoom<16))ZoomPreview(2,new Vector2(.5f,.5f));
            if(SetupButton(new Rect(x+151,y,73,36),"Fit")){previewZoom=1;previewCenter=new Vector2(.5f,.5f);}
            y+=45;
            Text(new Rect(x,y,width,23),"Scroll to zoom  ·  Drag to pan",14,Muted);
            if(previewStart!=null)
            {
                Text(new Rect(x,y+26,162,28),previewStart.Name,15,Warm,bold:true);
                if(SetupButton(new Rect(x+164,y+26,60,28),"Reset"))previewStart=null;
            }
            else Text(new Rect(x,y+23,width,23),draft.version>=6&&showCities?
                "Click a site to start there.":"Hover for local details.",14,Muted);
            if(preview!=null)
            {
                Rect start=new(x,top+side-48,width,46);
                if(SetupButton(start,"Locate starting point"))
                {
                    previewCenter=StartLocation(preview);
                    previewZoom=8;
                    if(reference!=null)previewSplit=.15f;
                    ClampPreview();
                }
            }
            void Layer(string name,string glyph,ref bool active)
            {
                var row=new Rect(x,y,width,35);
                if(Hit(row))active=!active;
                Glyph(new Rect(x+4,y+7,21,21),glyph,active?Accent:Muted);
                Text(new Rect(x+36,y,width-83,35),name,16,active?Accent:Paper);
                Switch(new Rect(x+width-39,y+7,36,21),active);
                y+=35;
            }
            void Fact(string key,string value)
            {
                Text(new Rect(x,y,145,21),key,15,Muted);
                Text(new Rect(x+134,y,90,21),value,15,Paper,TextAnchor.MiddleRight,true);
                y+=21;
            }
        }

        Vector2 StartLocation(WorldPreview view,bool current=true)
        {
            var point=current&&previewStart!=null?previewStart.Label:view.World.Start;
            return new Vector2((float)(point.X/TerrainMap.Extent),(float)(point.Z/TerrainMap.Extent));
        }

        static void SiteSymbol(Vector2 point,float radius,bool seat)
        {
            float x=point.x,y=point.y,r=radius;
            Fill(new Rect(x-r-2,y-r-2,2*r+4,2*r+4),Ink,seat?4:r+2);
            Fill(new Rect(x-r,y-r,2*r,2*r),Mint,seat?2:r);
            if(seat)Fill(new Rect(x-3,y-3,6,6),Ink,3);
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
                float miles=1000/previewZoom;
                int scale=miles>=750?100:miles>=300?50:miles>=140?20:10;
                float extent=chart.width*scale/miles;
                Fill(new Rect(chart.x+12,chart.yMax-50,extent+20,38),Surface,7);
                Fill(new Rect(chart.x+22,chart.yMax-23,extent,2),Accent);
                Text(new Rect(chart.x+22,chart.yMax-49,extent,23),scale+" mi",13,Paper,TextAnchor.MiddleCenter,true);
                if(previewZoom>=4&&reference==null&&PreviewCurrent)
                {
                    var badge=new Rect(chart.xMax-151,chart.yMax-49,139,37);
                    Fill(badge,Surface,8);
                    string status=HasRegion?$"{TerrainMap.Extent/previewZoom/WorldPreview.RegionSize:0} m detail":
                        regionFailed?"Overview":"Refining…";
                    Text(badge,status,14,HasRegion?Accent:Paper,TextAnchor.MiddleCenter,true);
                }
                if(inside&&marker!=null&&inspected.World.Recipe.version>=6)
                {
                    var site=marker.Area;
                    var county=inspected.World.Counties.Find(site.CountyId);
                    var card=new Rect(chart.center.x-224,cursor.y<chart.center.y?chart.yMax-141:chart.y+56,448,85);
                    Fill(card,Surface,8);
                    var title=site.Name+"  ·  "+site.SettlementType+(site.IsCountySeat?"  ·  County seat":"");
                    Text(new Rect(card.x+8,card.y+4,432,25),title,16,Mint,TextAnchor.MiddleCenter,true);
                    string action=uv.x<split?"Pinned map":site==previewStart?"Opening view":"Click to start here";
                    Text(new Rect(card.x+8,card.y+28,432,20),county?.Name+"  ·  "+action,14,Paper,TextAnchor.MiddleCenter);
                    hudText.wordWrap=true;
                    Text(new Rect(card.x+12,card.y+47,424,34),site.SiteReason,14,Muted,TextAnchor.MiddleCenter);
                    hudText.wordWrap=false;
                }
                else if(inside)
                {
                    var world=inspected.World;
                    var p=previewCenter+(uv-new Vector2(.5f,.5f))/previewZoom;
                    const int n=WorldAtlas.Size;
                    int i=Mathf.Clamp((int)(p.x*n),0,n-1)+n*Mathf.Clamp((int)(p.y*n),0,n-1);
                    double east=p.x*TerrainMap.Extent,north=p.y*TerrainMap.Extent;
                    var location=new MapPoint(east,north);
                    var countyArea=world.Counties.CountyAt(location);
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
                    Rect inspectorBox=new(chart.center.x-193,chart.yMax-49,386,37);
                    Fill(inspectorBox,Surface,8);
                    Text(inspectorBox,info,15,Paper,TextAnchor.MiddleCenter,true);
                    var seat=showCities&&showBorders&&wet==0?world.Counties.SeatOf(countyArea):null;
                    if(city!=null||seat!=null)
                    {
                        var nameBox=new Rect(inspectorBox.x,inspectorBox.y-24,386,28);
                        Fill(nameBox,Surface,8);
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

            // Hit testing and painting share the same collision decisions,
            // including at the divider of two differently surveyed maps.
            void GatherMarkers(WorldPreview item,Rect bounds,bool current)
            {
                previewMarkers.Clear();
                float nearest=12*12;
                bool hover=bounds.Contains(cursor);
                foreach(var city in item.Cities)
                {
                    bool selected=current&&city.Area==previewStart;
                    if(!selected&&!city.VisibleAt(previewZoom))continue;
                    var point=At(city.Center);
                    if(!bounds.Contains(point))continue;
                    point.x=Mathf.Clamp(point.x,bounds.x+10,bounds.xMax-10);
                    point.y=Mathf.Clamp(point.y,bounds.y+10,bounds.yMax-10);
                    bool hidden=false;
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
                var start=At(StartLocation(item,right==1));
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
                        SiteSymbol(point,city.Radius,city.Area.IsCountySeat);
                        previewLabels.Add(new Rect(point.x-10,point.y-10,20,20));
                    }
                    foreach(var (city,point) in previewMarkers)
                    {
                        if(marker!=city&&!(right==1&&previewStart==city.Area)&&
                            previewZoom<(city.Priority==0?2:city.Priority<=2?4:8))continue;
                        float top=Mathf.Min(point.y-12,city.Bounds(chart,previewCenter,previewZoom).y);
                        Tag(city.Area.Name,new Vector2(point.x,top-15),Mint);
                    }
                }
                if(showBorders)
                {
                    foreach(var county in item.World.Counties.Areas)
                    {
                        if(county.IsCity)continue;
                        var point=At(new Vector2((float)(county.Label.X/TerrainMap.Extent),(float)(county.Label.Z/TerrainMap.Extent)));
                        if(Tag(county.Name,point,Paper))continue;
                        if(Tag(county.Name,point+Vector2.up*32,Paper))continue;
                        Tag(county.Name,point-Vector2.up*32,Paper);
                    }
                }
                bool Tag(string name,Vector2 point,Color color)
                {
                    if(bounds.width<140||!bounds.Contains(point)||point.y<chart.y+64||point.y>chart.yMax-70)return false;
                    float width=Math.Min(bounds.width-4,TextWidth(name,13,true)+18);
                    var tag=new Rect(Mathf.Clamp(point.x-width*.5f,bounds.x+2,bounds.xMax-width-2),point.y-12,width,24);
                    foreach(var used in previewLabels)if(tag.Overlaps(used))return false;
                    previewLabels.Add(tag);
                    Fill(tag,new Color(.03f,.09f,.11f,.8f),6);
                    Text(tag,name,13,color,TextAnchor.MiddleCenter,true);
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
                    Fill(titleBar,Surface,8);
                    Text(titleBar,$"{r.TypeName}   ·   {r.seed:D6}",15,
                        right<1?Warm:Paper,TextAnchor.MiddleCenter,true);
                }
            }
        }
    }
}
