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
        const float ViewRange=22000;
        readonly WaterWorld world;
        readonly TerrainMap terrain;
        readonly Transform root;
        readonly Material dynamicWater,markerMaterial,hullMaterial,cabinMaterial;
        readonly Texture2D mask;
        readonly Color32[] maskPixels=new Color32[MaskSide*MaskSide];
        sealed class TileView
        {
            public GameObject Object;
            public MeshRenderer Renderer;
            public Texture2D Texture;
            public readonly Color[] Pixels=new Color[TextureSide*TextureSide];
            public float Uploaded;
        }

        readonly Dictionary<WaterFlow.TileKey,TileView> views=new();
        readonly HashSet<WaterFlow.TileKey> dirty=new();
        readonly List<WaterFlow.TileKey> removal=new();
        readonly Mesh waterGrid;
        readonly MaterialPropertyBlock properties=new();
        readonly float[] heights=new float[TextureSide*TextureSide];
        readonly float[] signedDepth=new float[TextureSide*TextureSide];
        readonly GameObject marker,boat;
        readonly ParticleSystem spray;
        readonly Material sprayMaterial;
        int maskX=int.MinValue,maskZ=int.MinValue;
        bool maskDirty=true,near=true,search=true;
        MapPoint lastFocus,lastOrigin,boatOrigin;
        float lastRange,boatStart;
        float nextSpray;
        bool boatActive;
        public double UploadMilliseconds {get;private set;}

        public WaterView(Transform parent,WaterWorld world,TerrainMap terrain)
        {
            this.world=world;this.terrain=terrain;
            root=new GameObject("Water surfaces").transform;
            root.SetParent(parent,false);
            dynamicWater=new Material(Resources.Load<Shader>("CountyWater"));
            dynamicWater.SetFloat("_DynamicWater",1);
            waterGrid=MakeGrid();
            mask=new Texture2D(MaskSide,MaskSide,TextureFormat.RGBA32,false,true) {
                wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Point
            };
            Shader.SetGlobalTexture("_CountyWaterMask",mask);
            markerMaterial=Solid(new Color(.26f,.82f,.96f));
            hullMaterial=Solid(new Color(.13f,.29f,.36f));
            cabinMaterial=Solid(new Color(.89f,.87f,.76f));
            marker=Shape("Water source",PrimitiveType.Sphere,root,markerMaterial);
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
            boatOrigin=point;boatStart=Time.unscaledTime;boatActive=true;boat.SetActive(true);
        }

        void Mark(WaterFlow.TileKey key)
        {
            search=true;
            dirty.Add(key);
            var west=new WaterFlow.TileKey(key.X-1,key.Z);
            var east=new WaterFlow.TileKey(key.X+1,key.Z);
            var south=new WaterFlow.TileKey(key.X,key.Z-1);
            var north=new WaterFlow.TileKey(key.X,key.Z+1);
            if(views.ContainsKey(west))dirty.Add(west);
            if(views.ContainsKey(east))dirty.Add(east);
            if(views.ContainsKey(south))dirty.Add(south);
            if(views.ContainsKey(north))dirty.Add(north);
        }

        public void Update(MapPoint focus,MapPoint origin,float range)
        {
            long start=Stopwatch.GetTimestamp();
            Shader.SetGlobalVector("_CountyWaterOrigin",new Vector4((float)origin.X,(float)origin.Z,0,0));
            UpdateVessel(origin);
            UpdateSpray(focus,origin,range);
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
            var center=WaterWorld.TileAt(focus.X,focus.Z);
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
                foreach(var key in removal){Remove(key);dirty.Add(key);}
            }

            // One mesh upload per frame, with the nearest pending surface first.
            WaterFlow.TileKey best=default;
            double nearest=reach;
            bool found=false;
            if(search)foreach(var key in dirty)
            {
                double distance=Distance(key,focus);
                if(distance>nearest)continue;
                best=key;nearest=distance;found=true;
            }
            if(found){dirty.Remove(best);Build(best,origin);}
            else search=false;
            if(maskDirty)RefreshMask();
            UploadMilliseconds=(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency;
        }

        static double Distance(WaterFlow.TileKey key,MapPoint point) =>
            Math.Max(Math.Abs((key.X+.5)*WaterWorld.TileMeters-point.X),Math.Abs((key.Z+.5)*WaterWorld.TileMeters-point.Z));

        static Vector3 Anchor(WaterFlow.TileKey key,MapPoint origin) =>
            new MapPoint(key.X*(double)WaterWorld.TileMeters,key.Z*(double)WaterWorld.TileMeters).RelativeTo(origin);

        static Mesh MakeGrid()
        {
            int k=Side+1;
            var points=new Vector3[k*k];
            var uv=new Vector2[k*k];
            var indices=new int[Side*Side*6];
            float cell=(float)TerrainMap.Spacing;
            int at=0;
            for(int z=0;z<=Side;z++)
            for(int x=0;x<=Side;x++)
            {
                int i=z*k+x;
                points[i]=new Vector3(x*cell,0,z*cell);
                uv[i]=new Vector2((x+1f)/TextureSide,(z+1f)/TextureSide);
                if(x==Side||z==Side)continue;
                indices[at++]=i;indices[at++]=i+k;indices[at++]=i+1;
                indices[at++]=i+1;indices[at++]=i+k;indices[at++]=i+k+1;
            }
            return new Mesh{name="Reusable water grid",vertices=points,uv=uv,triangles=indices,
                bounds=new Bounds(new Vector3(WaterWorld.TileMeters*.5f,1200,WaterWorld.TileMeters*.5f),
                    new Vector3(WaterWorld.TileMeters,6000,WaterWorld.TileMeters))};
        }

        void UpdateVessel(MapPoint origin)
        {
            if(!boatActive)return;
            double time=Time.unscaledTime-boatStart;
            double angle=time*.028;
            double x=boatOrigin.X+Math.Sin(angle)*180,z=boatOrigin.Z+(Math.Cos(angle)-1)*180;
            float dx=(float)Math.Cos(angle),dz=-(float)Math.Sin(angle);
            var point=new MapPoint(x,z);
            Vector3 worldPosition=point.RelativeTo(origin,WaterFlow.SeaLevel+.26f*Mathf.Sin((float)time*1.7f));
            boat.transform.SetPositionAndRotation(worldPosition,Quaternion.Euler(
                .65f*Mathf.Sin((float)time*1.7f),Mathf.Atan2(dx,dz)*Mathf.Rad2Deg,0));
            Shader.SetGlobalVector("_CountyVessel",new Vector4(worldPosition.x,worldPosition.z,dx,dz));
            Shader.SetGlobalFloat("_CountyWakeEnabled",1);
        }

        void UpdateSpray(MapPoint focus,MapPoint origin,float range)
        {
            float time=Time.unscaledTime;
            if(range>1800||time<nextSpray||Math.Abs(TerrainMap.CoastDistance(focus.X,focus.Z))>range*1.4+220)return;
            nextSpray=time+.18f;
            if(lastOrigin.X!=origin.X||lastOrigin.Z!=origin.Z)spray.Clear();
            for(int i=0;i<5;i++)
            {
                double z=Math.Max(0,Math.Min(TerrainMap.Extent,focus.Z+(i-2)*range*.32f));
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

        void Build(WaterFlow.TileKey key,MapPoint origin)
        {
            if(!world.Surfaces.TryGetValue(key,out var data))return;
            bool existing=views.TryGetValue(key,out TileView view);
            // Dry upland edits are irrelevant to the water renderer.
            if(!existing)
            {
                bool wet=false,belowSea=false;
                for(int i=0;i<WaterFlow.Count;i++){wet|=data.Depth[i]>.012f;belowSea|=data.Bed[i]<WaterFlow.SeaLevel;}
                double x=(key.X+.5)*WaterWorld.TileMeters,z=(key.Z+.5)*WaterWorld.TileMeters;
                bool masksSea=belowSea&&TerrainMap.CoastDistance(x,z)<WaterWorld.TileMeters*1.5;
                bool masksLake=TerrainMap.LakeDistance(x,z)<1.6;
                if(!wet&&!masksSea&&!masksLake)return;
                var item=new GameObject("Water tile",typeof(MeshFilter),typeof(MeshRenderer));
                item.transform.SetParent(root,false);
                item.GetComponent<MeshFilter>().sharedMesh=waterGrid;
                var renderer=item.GetComponent<MeshRenderer>();
                renderer.sharedMaterial=dynamicWater;
                var texture=new Texture2D(TextureSide,TextureSide,TextureFormat.RGBAFloat,false,true) {
                    wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear
                };
                view=new TileView{Object=item,Renderer=renderer,Texture=texture};
                views.Add(key,view);maskDirty=true;
            }
            view.Object.transform.position=Anchor(key,origin);
            for(int z=-1;z<=Side;z++)
            for(int x=-1;x<=Side;x++)
            {
                ReadCell(key,data,x,z,out float bed,out float depth);
                int i=(z+1)*TextureSide+x+1;
                heights[i]=bed+depth;
                signedDepth[i]=depth>.012f?1-Mathf.Exp(-depth*.5f):-.25f;
            }
            float now=Time.time;
            float blend=Mathf.Clamp01((now-view.Uploaded)/.105f);
            for(int z=0;z<TextureSide;z++)
            for(int x=0;x<TextureSide;x++)
            {
                int i=z*TextureSide+x;
                float height=heights[i],depth=signedDepth[i];
                if(depth<0)
                {
                    float sum=0;int count=0;
                    if(x>0)Accumulate(i-1);
                    if(x+1<TextureSide)Accumulate(i+1);
                    if(z>0)Accumulate(i-TextureSide);
                    if(z+1<TextureSide)Accumulate(i+TextureSide);
                    if(count>0)height=sum/count;
                    void Accumulate(int index)
                    {
                        if(signedDepth[index]<=0)return;
                        sum+=heights[index];count++;
                    }
                }
                Color previous=view.Pixels[i];
                view.Pixels[i]=existing?
                    new Color(Mathf.Lerp(previous.r,previous.g,blend),height,Mathf.Lerp(previous.b,previous.a,blend),depth):
                    new Color(height,height,depth,depth);
            }
            view.Uploaded=now;
            view.Texture.SetPixels(view.Pixels);view.Texture.Apply(false,false);
            properties.Clear();
            properties.SetTexture("_WaterField",view.Texture);
            properties.SetFloat("_WaterUploaded",now);
            view.Renderer.SetPropertyBlock(properties);
        }

        void ReadCell(WaterFlow.TileKey key,WaterWorld.Surface fallback,int x,int z,out float bed,out float depth)
        {
            var data=fallback;
            if(x<0||x>=Side||z<0||z>=Side)
            {
                var neighbor=new WaterFlow.TileKey(key.X+(x<0?-1:x>=Side?1:0),key.Z+(z<0?-1:z>=Side?1:0));
                if(world.Surfaces.TryGetValue(neighbor,out var next))
                {data=next;x=(x+Side)%Side;z=(z+Side)%Side;}
                else {x=Mathf.Clamp(x,0,Side-1);z=Mathf.Clamp(z,0,Side-1);}
            }
            int i=z*Side+x;
            bed=data.Bed[i];depth=data.Depth[i];
        }

        void RefreshMask()
        {
            Array.Clear(maskPixels,0,maskPixels.Length);
            foreach(var key in views.Keys)
            {
                int x=key.X-maskX,z=key.Z-maskZ;
                if(x>=0&&z>=0&&x<MaskSide&&z<MaskSide)maskPixels[z*MaskSide+x]=new Color32(255,0,0,255);
            }
            mask.SetPixels32(maskPixels);mask.Apply(false,false);maskDirty=false;
        }

        void Remove(WaterFlow.TileKey key)
        {
            TileView view=views[key];
            view.Object.SetActive(false);
            Object.Destroy(view.Texture);Object.Destroy(view.Object);
            views.Remove(key);maskDirty=true;
        }

        void Clear()
        {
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
            Object.Destroy(mask);Object.Destroy(dynamicWater);Object.Destroy(markerMaterial);
            Object.Destroy(hullMaterial);Object.Destroy(cabinMaterial);
            Object.Destroy(sprayMaterial);Object.Destroy(waterGrid);
        }
    }
}
