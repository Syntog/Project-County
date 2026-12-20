using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    public sealed class WaterView : IDisposable
    {
        const int MaskSide=128;
        const int Side=WaterFlow.Side;
        const int TextureSide=Side+2;
        const int AtlasColumns=32;
        const int AtlasSize=AtlasColumns*TextureSide;
        const float ViewRange=22000;
        readonly WaterWorld world;
        readonly TerrainMap terrain;
        readonly Transform root;
        readonly Material dynamicWater,markerMaterial,hullMaterial,cabinMaterial;
        readonly Texture2D mask,maskDraft,pageUpload,atlas,upload,waveTexture;
        readonly Color[] maskPixels=new Color[MaskSide*MaskSide];
        readonly Stack<int> freeSlots=new();
        sealed class TileView
        {
            public GameObject Object;
            public int Slot;
            public readonly Color[] Pixels=new Color[TextureSide*TextureSide];
            public float[] Bed;
            public float Uploaded;
        }

        readonly Dictionary<WaterFlow.TileKey,TileView> views=new();
        readonly Dictionary<WaterFlow.TileKey,long> dirty=new();
        long updateOrder;
        readonly List<WaterFlow.TileKey> removal=new();
        readonly Mesh waterGrid;
        readonly GameObject marker,boat;
        readonly ParticleSystem spray;
        readonly Material sprayMaterial;
        int maskX=int.MinValue,maskZ=int.MinValue;
        bool maskDirty=true,near=true,search=true;
        MapPoint lastFocus,lastOrigin,boatOrigin;
        float lastRange;
        double boatStart,nextSpray;
        int spraySpeed=1;
        bool boatActive;
        public double UploadMilliseconds {get;private set;}

        internal WorkshopRenderDiagnostics.WaterState DiagnosticState(Plane[] frustum)
        {
            var visible=new List<WorkshopRenderDiagnostics.WaterTile>();
            int visibleCount=0;
            foreach(var (key,view) in views)
            {
                if(!view.Object.activeInHierarchy||
                    !GeometryUtility.TestPlanesAABB(frustum,view.Object.GetComponent<MeshRenderer>().bounds))continue;
                visibleCount++;
                if(visible.Count>=256)continue;
                int wetCells=0;
                float maxCoverage=0;
                for(int z=1;z<=Side;z++)
                for(int x=1;x<=Side;x++)
                {
                    float coverage=view.Pixels[z*TextureSide+x].a;
                    if(coverage>=.012f)wetCells++;
                    maxCoverage=Mathf.Max(maxCoverage,coverage);
                }
                visible.Add(new WorkshopRenderDiagnostics.WaterTile {
                    x=key.X,z=key.Z,atlasSlot=view.Slot,wetCells=wetCells,maxTargetCoverage=maxCoverage,
                    uploadAgeSeconds=Mathf.Max(0,Time.unscaledTime-view.Uploaded),pendingUpload=dirty.ContainsKey(key)
                });
            }
            return new WorkshopRenderDiagnostics.WaterState {
                shader=dynamicWater.shader.name,streamingEnabled=near,maskRefreshPending=maskDirty,
                maskTileX=near?maskX:0,maskTileZ=near?maskZ:0,maskTileSpan=MaskSide,atlasCapacity=AtlasColumns*AtlasColumns,
                tileMeters=WaterWorld.TileMeters,cellsPerSide=Side,cachedTiles=views.Count,tilesInFrustum=visibleCount,
                pendingUploads=dirty.Count,tiles=visible.ToArray()
            };
        }

        internal void SetDiagnosticDepthTest(int comparison)=>dynamicWater.SetInt("_DepthTest",comparison);

        public WaterView(Transform parent,WaterWorld world,TerrainMap terrain)
        {
            this.world=world;this.terrain=terrain;
            root=new GameObject("Water surfaces").transform;
            root.SetParent(parent,false);
            dynamicWater=new Material(Resources.Load<Shader>("CountyWater"));
            dynamicWater.SetFloat("_DynamicWater",1);
            waterGrid=MakeGrid();
            mask=new Texture2D(MaskSide,MaskSide,TextureFormat.RGBAFloat,false,true) {
                wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Point
            };
            mask.Apply(false,true);
            maskDraft=new Texture2D(MaskSide,MaskSide,TextureFormat.RGBAFloat,false,true);
            pageUpload=new Texture2D(1,1,TextureFormat.RGBAFloat,false,true);
            atlas=new Texture2D(AtlasSize,AtlasSize,TextureFormat.RGBAFloat,false,true) {
                wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear
            };
            atlas.Apply(false,true);
            upload=new Texture2D(TextureSide,TextureSide,TextureFormat.RGBAFloat,false,true);
            for(int i=AtlasColumns*AtlasColumns-1;i>=0;i--)freeSlots.Push(i);
            Shader.SetGlobalTexture("_CountyWaterMask",mask);
            Shader.SetGlobalTexture("_CountyWaterAtlas",atlas);
            waveTexture=MakeWaveTexture();
            Shader.SetGlobalTexture("_CountyWaterWaves",waveTexture);
            markerMaterial=Solid(new Color(.26f,.82f,.96f));
            hullMaterial=Solid(new Color(.13f,.29f,.36f));
            cabinMaterial=Solid(new Color(.89f,.87f,.76f));
            marker=Shape("Water source",PrimitiveType.Sphere,root,markerMaterial);
            marker.layer=WorkshopCapture.OverlayLayer;
            marker.SetActive(false);
            boat=new GameObject("Wake test vessel");
            boat.transform.SetParent(root,false);
            GameObject hull=Shape("Hull",PrimitiveType.Cube,boat.transform,hullMaterial);
            hull.transform.localScale=new Vector3(12,3.5f,43);
            GameObject cabin=Shape("Cabin",PrimitiveType.Cube,boat.transform,cabinMaterial);
            cabin.transform.localPosition=new Vector3(0,3.16f,-5);
            cabin.transform.localScale=new Vector3(9,3,14);
            boat.SetActive(false);
            sprayMaterial=new Material(Resources.Load<Shader>("CountySeaSpray"));
            spray=new GameObject("Shore spray",typeof(ParticleSystem)).GetComponent<ParticleSystem>();
            spray.transform.SetParent(root,false);
            var main=spray.main;
            main.playOnAwake=false;main.simulationSpace=ParticleSystemSimulationSpace.World;
            main.maxParticles=100;main.gravityModifier=.85f;
            var emission=spray.emission;emission.enabled=false;
            var shape=spray.shape;shape.enabled=false;
            var renderer=spray.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial=sprayMaterial;renderer.renderMode=ParticleSystemRenderMode.Billboard;
            spray.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            world.Changed+=Mark;
            world.Reset+=Clear;
        }

        static Texture2D MakeWaveTexture()
        {
            const int size=256;
            var texture=new Texture2D(size,size,TextureFormat.RGBA32,true,true) {
                name="Water ripples",wrapMode=TextureWrapMode.Repeat,
                filterMode=FilterMode.Trilinear,anisoLevel=8
            };
            var height=new float[size*size];
            var pixels=new Color32[height.Length];
            for(int z=0;z<size;z++)
            for(int x=0;x<size;x++)
            {
                float u=x/(float)size,v=z/(float)size;
                height[z*size+x]=.58f*TileNoise(u,v,5.5f,12.1f)+
                    .29f*TileNoise(u,v,12.7f,41.2f)+.13f*TileNoise(u,v,26.1f,75.3f);
            }
            for(int z=0;z<size;z++)
            for(int x=0;x<size;x++)
            {
                int left=(x+size-1)%size,right=(x+1)%size,back=(z+size-1)%size,front=(z+1)%size;
                float dx=height[z*size+right]-height[z*size+left];
                float dz=height[front*size+x]-height[back*size+x];
                int index=z*size+x;
                pixels[index]=(Color32)new Color(Mathf.Clamp01(.5f-dx*8),Mathf.Clamp01(.5f-dz*8),height[index],1);
            }
            texture.SetPixels32(pixels);
            texture.Apply(true,true);
            return texture;

            static float TileNoise(float u,float v,float scale,float seed)
            {
                float x=u*scale+seed,y=v*scale+seed*.71f;
                float tx=Mathf.SmoothStep(0,1,u),ty=Mathf.SmoothStep(0,1,v);
                return Mathf.Lerp(Mathf.Lerp(Mathf.PerlinNoise(x,y),Mathf.PerlinNoise(x-scale,y),tx),
                    Mathf.Lerp(Mathf.PerlinNoise(x,y-scale),Mathf.PerlinNoise(x-scale,y-scale),tx),ty);
            }
        }

        static Material Solid(Color color)
        {
            var material=new Material(Resources.Load<Shader>("CountyWaterMarker"));
            material.SetColor("_Color",color);
            return material;
        }

        static GameObject Shape(string label,PrimitiveType primitive,Transform parent,Material material)
        {
            var item=GameObject.CreatePrimitive(primitive);
            item.name=label;item.transform.SetParent(parent,false);
            item.GetComponent<Renderer>().sharedMaterial=material;
            Object.Destroy(item.GetComponent<Collider>());
            return item;
        }

        public void Marker(MapPoint point,MapPoint origin,float elevation,float radius,bool show)
        {
            marker.SetActive(show);
            if(!show)return;
            marker.transform.position=point.RelativeTo(origin,elevation+radius*.6f);
            marker.transform.localScale=Vector3.one*radius;
        }

        public void StartVessel(MapPoint point)
        {
            boatOrigin=point;boatStart=world.Clock.Seconds;boatActive=true;boat.SetActive(true);
        }

        void Mark(WaterFlow.TileKey key)
        {
            search=true;
            dirty.TryAdd(key,updateOrder++);
        }

        public void Update(MapPoint focus,MapPoint origin,float range)
        {
            long start=Stopwatch.GetTimestamp();
            double simulationTime=world.Clock.Seconds;
            float presentationTime=Time.unscaledTime;
            Shader.SetGlobalFloat("_CountySimulationTime",(float)simulationTime);
            Shader.SetGlobalFloat("_CountyWaterPresentationTime",presentationTime);
            Shader.SetGlobalVector("_CountyWaterOrigin",new Vector4((float)origin.X,(float)origin.Z,0,0));
            UpdateVessel(origin,simulationTime);
            UpdateSpray(focus,origin,range,simulationTime);
            bool local=range<ViewRange;
            if(near!=local)
            {
                near=local;
                search=true;
                foreach(var view in views.Values)view.Object.SetActive(local);
                maskDirty=true;
            }
            Shader.SetGlobalFloat("_CountyWaterMaskEnabled",local?1:0);
            if(!local)return;
            var center=WaterWorld.TileAt(focus.X,focus.Z,terrain.SampleCount/WaterFlow.Side);
            int x0=center.X-MaskSide/2,z0=center.Z-MaskSide/2;
            if(x0!=maskX||z0!=maskZ)
            {
                maskX=x0;maskZ=z0;maskDirty=true;
            }
            Shader.SetGlobalVector("_CountyWaterMaskArea",new Vector4(
                (float)(maskX*(double)WaterWorld.TileMeters-origin.X),
                (float)(maskZ*(double)WaterWorld.TileMeters-origin.Z),
                1/(WaterWorld.TileMeters*MaskSide),0));

            bool cameraChanged=lastRange!=range||lastOrigin.X!=origin.X||lastOrigin.Z!=origin.Z||
                Math.Abs(focus.X-lastFocus.X)>125||Math.Abs(focus.Z-lastFocus.Z)>125;
            double reach=Math.Min(ViewRange,Math.Max(2000,range*2.2));
            if(cameraChanged)
            {
                lastFocus=focus;lastOrigin=origin;lastRange=range;removal.Clear();search=true;
                foreach(var (key,view) in views)
                {
                    if(Distance(key,focus)>reach+1200)removal.Add(key);
                    else view.Object.transform.position=Anchor(key,origin);
                }
                foreach(var key in removal){Remove(key);Mark(key);}
            }

            // A nearby active tile cannot continually jump ahead of an older update.
            // Keep upload work bounded as the surge spreads into multiple visible tiles.
            for(int i=0;i<3&&search;i++)
            {
                WaterFlow.TileKey best=default;
                long oldest=long.MaxValue;
                foreach(var (key,order) in dirty)
                {
                    if(order>=oldest||Distance(key,focus)>reach||(freeSlots.Count==0&&!views.ContainsKey(key)))continue;
                    best=key;oldest=order;
                }
                if(oldest==long.MaxValue){search=false;break;}
                dirty.Remove(best);
                Build(best,origin,presentationTime);
                if(Stopwatch.GetTimestamp()-start>=Stopwatch.Frequency/1000)break;
            }
            if(maskDirty)RefreshMask();
            UploadMilliseconds=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency;
        }

        static double Distance(WaterFlow.TileKey key,MapPoint point) =>
            Math.Max(Math.Abs((key.X+.5)*WaterWorld.TileMeters-point.X),Math.Abs((key.Z+.5)*WaterWorld.TileMeters-point.Z));

        static Vector3 Anchor(WaterFlow.TileKey key,MapPoint origin) =>
            new MapPoint(key.X*(double)WaterWorld.TileMeters,key.Z*(double)WaterWorld.TileMeters).RelativeTo(origin);

        static Mesh MakeGrid()
        {
            int k=Side+4;
            var points=new Vector3[k*k];
            var indices=new int[(k-1)*(k-1)*6];
            float cell=(float)TerrainMap.Spacing;
            int at=0;
            for(int z=0;z<k;z++)
            for(int x=0;x<k;x++)
            {
                int i=z*k+x;
                points[i]=new Vector3(Coordinate(x)*cell,0,Coordinate(z)*cell);
                if(x==k-1||z==k-1)continue;
                indices[at++]=i;indices[at++]=i+k;indices[at++]=i+1;
                indices[at++]=i+1;indices[at++]=i+k;indices[at++]=i+k+1;
            }
            return new Mesh{name="Reusable water grid",vertices=points,triangles=indices,
                bounds=new Bounds(new Vector3(WaterWorld.TileMeters*.5f,(TerrainMap.MaxHeight+TerrainMap.MinHeight)*.5f,
                    WaterWorld.TileMeters*.5f),new Vector3(WaterWorld.TileMeters+cell,
                    TerrainMap.MaxHeight-TerrainMap.MinHeight+2000,WaterWorld.TileMeters+cell))};

            float Coordinate(int index)=>index switch
            {
                0=>-.5f,1=>0,
                Side+2=>Side,Side+3=>Side+.5f,
                _=>index-1.5f
            };
        }

        void UpdateVessel(MapPoint origin,double simulationTime)
        {
            if(!boatActive)return;
            double time=simulationTime-boatStart;
            double angle=time*.028;
            double x=boatOrigin.X+Math.Sin(angle)*180,z=boatOrigin.Z+(Math.Cos(angle)-1)*180;
            float dx=(float)Math.Cos(angle),dz=-(float)Math.Sin(angle);
            var point=new MapPoint(x,z);
            float level=terrain.IsProcedural?terrain.WaterLevel(x,z):WaterFlow.SeaLevel;
            Vector3 worldPosition=point.RelativeTo(origin,level+.26f*Mathf.Sin((float)time*1.7f));
            boat.transform.SetPositionAndRotation(worldPosition,Quaternion.Euler(
                .65f*Mathf.Sin((float)time*1.7f),Mathf.Atan2(dx,dz)*Mathf.Rad2Deg,0));
            Shader.SetGlobalVector("_CountyVessel",new Vector4(worldPosition.x,worldPosition.z,dx,dz));
            Shader.SetGlobalFloat("_CountyWakeEnabled",1);
        }

        void UpdateSpray(MapPoint focus,MapPoint origin,float range,double simulationTime)
        {
            int speed=world.Clock.Speed;
            if(speed!=spraySpeed)
            {
                var main=spray.main;
                main.simulationSpeed=speed;
                spraySpeed=speed;
            }
            if(speed==0||range>1800||simulationTime<nextSpray)return;
            if(!terrain.IsProcedural&&Math.Abs(TerrainMap.CoastDistance(focus.X,focus.Z))>range*1.4+220)return;
            nextSpray=simulationTime+.18;
            float time=(float)simulationTime;
            if(lastOrigin.X!=origin.X||lastOrigin.Z!=origin.Z)spray.Clear();
            if(terrain.IsProcedural)
            {
                // Probe radial lines around the camera, independent of the
                // orientation of the shore or the number of nearby islands.
                bool ocean=Ocean(focus);
                for(int i=0;i<12;i++)
                {
                    double angle=(i+.5)*Math.PI/6;
                    double dx=Math.Cos(angle),dz=Math.Sin(angle);
                    double reach=range*.9+120;
                    var end=new MapPoint(focus.X+reach*dx,focus.Z+reach*dz);
                    if(end.X<0||end.Z<0||end.X>terrain.ExtentMetres||end.Z>terrain.ExtentMetres||Ocean(end)==ocean)continue;
                    var a=ocean?focus:end;
                    var b=ocean?end:focus;
                    for(int step=0;step<10;step++)
                    {
                        var mid=new MapPoint((a.X+b.X)*.5,(a.Z+b.Z)*.5);
                        if(Ocean(mid))a=mid;else b=mid;
                    }
                    if(terrain.Height(b)<WaterFlow.SeaLevel||
                       Mathf.Sin((float)a.Z*.064f+(float)a.X*.021f-time*1.55f)<.63f)continue;
                    float slope=terrain.Gradient(b).magnitude;
                    float sign=ocean?1:-1;
                    spray.Emit(new ParticleSystem.EmitParams{
                        position=a.RelativeTo(origin,WaterFlow.SeaLevel+.5f),
                        velocity=new Vector3((float)dx*sign,2.9f+Mathf.Min(slope,2)*2.5f,(float)dz*sign),
                        startColor=new Color32(208,233,231,148),startSize=1.6f+Mathf.Min(slope,2)*.9f,startLifetime=.72f
                    },1);
                }
                return;
            }
            bool Ocean(MapPoint point)=>terrain.WaterKind(point.X,point.Z)==1&&terrain.Height(point)<WaterFlow.SeaLevel;
            for(int i=0;i<5;i++)
            {
                double z=Math.Max(0,Math.Min(terrain.ExtentMetres,focus.Z+(i-2)*range*.32f));
                double approximate=TerrainMap.ShoreX(z);
                // Bracket the actual beach. Skip inland dry cuts and elevated coast.
                double a=approximate-160,b=approximate+160;
                if(terrain.Height(new MapPoint(a,z))>WaterFlow.SeaLevel||
                    terrain.Height(new MapPoint(b,z))<WaterFlow.SeaLevel)continue;
                for(int j=0;j<7;j++)
                {
                    double middle=(a+b)*.5;
                    if(terrain.Height(new MapPoint(middle,z))>WaterFlow.SeaLevel)b=middle;
                    else a=middle;
                }
                if(Mathf.Sin((float)z*.064f+(float)a*.021f-time*1.55f)<.63f)continue;
                float slope=terrain.Gradient(new MapPoint(b,z)).magnitude;
                var particle=new ParticleSystem.EmitParams{
                    position=new MapPoint(a-1,z).RelativeTo(origin,WaterFlow.SeaLevel+.5f),
                    velocity=new Vector3(1.2f,2.9f+Mathf.Min(slope,2)*2.5f,Mathf.Sin(i*31.1f+time)*1.3f),
                    startColor=new Color32(208,233,231,148),startSize=1.6f+Mathf.Min(slope,2)*.9f,startLifetime=.72f
                };
                spray.Emit(particle,1);
            }
        }

        void Build(WaterFlow.TileKey key,MapPoint origin,float now)
        {
            if(!world.Surfaces.TryGetValue(key,out var data))return;
            bool existing=views.TryGetValue(key,out TileView view);
            // Dry upland edits are irrelevant to the water renderer.
            if(!existing)
            {
                bool wet=false,belowSea=false;
                for(int i=0;i<WaterFlow.Count;i++){wet|=data.Depth[i]>.012f;belowSea|=data.Bed[i]<WaterFlow.SeaLevel;}
                double x=(key.X+.5)*WaterWorld.TileMeters,z=(key.Z+.5)*WaterWorld.TileMeters;
                if(!wet)
                {
                    if(terrain.IsProcedural)
                    {
                        // Dry cuts through a former river or lake must also
                        // hide the unmodified sheet beneath the live tile.
                        bool mask=false;
                        for(int i=0;i<WaterFlow.Count;i++)
                        {
                            double px=(key.X*Side+i%Side+.5)*TerrainMap.Spacing;
                            double pz=(key.Z*Side+i/Side+.5)*TerrainMap.Spacing;
                            if(terrain.WaterKind(px,pz)==0)continue;
                            mask=true;break;
                        }
                        if(!mask)return;
                    }
                    else if(!(belowSea&&TerrainMap.CoastDistance(x,z)<WaterWorld.TileMeters*1.5)&&
                        TerrainMap.LakeDistance(x,z)>=1.6)return;
                }
                if(freeSlots.Count==0)return;
                var item=new GameObject("Water tile",typeof(MeshFilter),typeof(MeshRenderer));
                item.transform.SetParent(root,false);
                item.GetComponent<MeshFilter>().sharedMesh=waterGrid;
                var renderer=item.GetComponent<MeshRenderer>();
                renderer.sharedMaterial=dynamicWater;
                view=new TileView{Object=item,Slot=freeSlots.Pop()};
                views.Add(key,view);
            }
            view.Object.transform.position=Anchor(key,origin);
            float blend=Mathf.Clamp01((now-view.Uploaded)/.08f);
            for(int z=-1;z<=Side;z++)
            for(int x=-1;x<=Side;x++)
            {
                int i=(z+1)*TextureSide+x+1;
                bool halo=x<0||x>=Side||z<0||z>=Side;
                if(existing&&halo)continue;
                ReadCell(key,data,x,z,!existing,halo,out float bed,out float depth,out float baseBed,out float baseDepth);
                float opacity=Coverage(depth);
                float height=(bed+depth)*opacity;
                float fromHeight,fromCoverage;
                if(existing)
                {
                    Color previous=view.Pixels[i];
                    bool raised=bed>view.Bed[z*Side+x];
                    fromHeight=raised?height:Mathf.Lerp(previous.r,previous.g,blend);
                    fromCoverage=raised?opacity:Mathf.Lerp(previous.b,previous.a,blend);
                }
                else
                {
                    fromCoverage=Coverage(baseDepth);
                    fromHeight=(baseBed+baseDepth)*fromCoverage;
                }
                view.Pixels[i]=new Color(fromHeight,height,fromCoverage,opacity);
            }
            view.Bed=data.Bed;
            view.Uploaded=now;
            upload.SetPixels(view.Pixels);upload.Apply(false,false);
            Graphics.CopyTexture(upload,0,0,0,0,TextureSide,TextureSide,atlas,0,0,
                view.Slot%AtlasColumns*TextureSide,view.Slot/AtlasColumns*TextureSide);
            if(!maskDirty)
            {
                int x=key.X-maskX,z=key.Z-maskZ;
                if(x>=0&&z>=0&&x<MaskSide&&z<MaskSide)
                {
                    pageUpload.SetPixel(0,0,new Color(view.Slot+1,view.Uploaded,0,1));
                    pageUpload.Apply(false,false);
                    Graphics.CopyTexture(pageUpload,0,0,0,0,1,1,mask,0,0,x,z);
                }
            }
        }

        static float Coverage(float depth)=>depth>.012f?1-Mathf.Exp(-depth*.5f):0;

        void ReadCell(WaterFlow.TileKey key,WaterWorld.Surface data,int x,int z,bool initial,bool halo,
            out float bed,out float depth,out float baseBed,out float baseDepth)
        {
            baseBed=0;baseDepth=0;
            if(initial)
            {
                int sx=key.X*Side+x,sz=key.Z*Side+z;
                double px=(sx+.5)*TerrainMap.Spacing,pz=(sz+.5)*TerrainMap.Spacing;
                byte original=terrain.InitialWater(px,pz);
                if(original!=0)
                {
                    float level=original==1?terrain.WaterLevel(px,pz):WaterFlow.SeaLevel;
                    baseBed=(terrain.UneditedSample(Mathf.Clamp(sx+1,0,terrain.SampleCount),Mathf.Clamp(sz,0,terrain.SampleCount))+
                        terrain.UneditedSample(Mathf.Clamp(sx,0,terrain.SampleCount),Mathf.Clamp(sz+1,0,terrain.SampleCount)))*.5f;
                    baseDepth=Mathf.Max(0,level-baseBed);
                }
            }
            if(halo)
            {
                bed=baseBed;depth=baseDepth;
                return;
            }
            int i=z*Side+x;
            bed=data.Bed[i];depth=data.Depth[i];
            baseDepth=WaterFlow.TrimDepth(baseDepth,baseBed,bed);
            baseBed=Mathf.Max(baseBed,bed);
        }

        void RefreshMask()
        {
            Array.Clear(maskPixels,0,maskPixels.Length);
            foreach(var (key,view) in views)
            {
                int x=key.X-maskX,z=key.Z-maskZ;
                if(x>=0&&z>=0&&x<MaskSide&&z<MaskSide)
                    maskPixels[z*MaskSide+x]=new Color(view.Slot+1,view.Uploaded,0,1);
            }
            maskDraft.SetPixels(maskPixels);maskDraft.Apply(false,false);
            Graphics.CopyTexture(maskDraft,mask);maskDirty=false;
        }

        void Remove(WaterFlow.TileKey key)
        {
            TileView view=views[key];
            view.Object.SetActive(false);
            freeSlots.Push(view.Slot);Object.Destroy(view.Object);
            views.Remove(key);maskDirty=true;
        }

        void Clear()
        {
            nextSpray=0;
            boatActive=false;
            boat.SetActive(false);
            spray.Clear();
            Shader.SetGlobalFloat("_CountyWakeEnabled",0);
            removal.Clear();removal.AddRange(views.Keys);
            foreach(var key in removal)Remove(key);
            dirty.Clear();maskDirty=true;
        }

        public void Dispose()
        {
            world.Changed-=Mark;world.Reset-=Clear;
            Shader.SetGlobalFloat("_CountyWaterMaskEnabled",0);
            Shader.SetGlobalFloat("_CountyWakeEnabled",0);
            Clear();Object.Destroy(root.gameObject);
            Object.Destroy(mask);Object.Destroy(maskDraft);Object.Destroy(pageUpload);
            Object.Destroy(atlas);Object.Destroy(upload);Object.Destroy(waveTexture);
            Object.Destroy(dynamicWater);Object.Destroy(markerMaterial);
            Object.Destroy(hullMaterial);Object.Destroy(cabinMaterial);
            Object.Destroy(sprayMaterial);Object.Destroy(waterGrid);
        }
    }
}
