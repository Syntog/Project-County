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
        const float ViewRange=22000;
        readonly WaterWorld world;
        readonly TerrainMap terrain;
        readonly Transform root;
        readonly Material dynamicWater,markerMaterial,hullMaterial,cabinMaterial;
        readonly Texture2D mask;
        readonly Color32[] maskPixels=new Color32[MaskSide*MaskSide];
        readonly Dictionary<WaterFlow.TileKey,MeshFilter> views=new();
        readonly HashSet<WaterFlow.TileKey> dirty=new();
        readonly List<WaterFlow.TileKey> removal=new();
        readonly Vector3[] vertices=new Vector3[(Side+1)*(Side+1)];
        readonly Color[] colors=new Color[(Side+1)*(Side+1)];
        readonly int[] triangles=new int[Side*Side*6];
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
                foreach(var view in views.Values)view.gameObject.SetActive(local);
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
                    else view.transform.position=Anchor(key,origin);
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
            if(!views.TryGetValue(key,out MeshFilter filter))
            {
                var item=new GameObject("Water tile",typeof(MeshFilter),typeof(MeshRenderer));
                item.transform.SetParent(root,false);
                item.GetComponent<MeshRenderer>().sharedMaterial=dynamicWater;
                filter=item.GetComponent<MeshFilter>();
                filter.sharedMesh=new Mesh{name="Streamed water"};
                filter.sharedMesh.MarkDynamic();
                views.Add(key,filter);maskDirty=true;
            }
            filter.transform.position=Anchor(key,origin);
            int k=Side+1,count=0;
            float cell=(float)TerrainMap.Spacing;
            for(int z=0;z<k;z++)
            for(int x=0;x<k;x++)
            {
                float head=0,sum=0,ground=0;
                int wet=0;
                VertexCell(key,data,x-1,z-1,ref head,ref sum,ref ground,ref wet);
                VertexCell(key,data,x,z-1,ref head,ref sum,ref ground,ref wet);
                VertexCell(key,data,x-1,z,ref head,ref sum,ref ground,ref wet);
                VertexCell(key,data,x,z,ref head,ref sum,ref ground,ref wet);
                int i=z*k+x;
                vertices[i]=new Vector3(x*cell,wet>0?head/wet:ground*.25f-.1f,z*cell);
                colors[i]=new Color(Mathf.Clamp01(sum/24),0,0,Mathf.Clamp01(sum*2));
                if(x==Side||z==Side)continue;
                if(data.Depth[z*Side+x]<=.016f)continue;
                triangles[count++]=i;triangles[count++]=i+k;triangles[count++]=i+1;
                triangles[count++]=i+1;triangles[count++]=i+k;triangles[count++]=i+k+1;
            }
            Mesh mesh=filter.sharedMesh;
            mesh.Clear();
            if(count>0)
            {
                mesh.SetVertices(vertices);mesh.SetColors(colors);
                mesh.SetIndices(triangles,0,count,MeshTopology.Triangles,0,true);
            }
        }

        void VertexCell(WaterFlow.TileKey key,WaterWorld.Surface fallback,int x,int z,ref float head,
            ref float depth,ref float ground,ref int wet)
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
            float d=data.Depth[i],floor=data.Bed[i];
            ground+=floor;
            if(d<=.016f)return;
            head+=floor+d;depth+=d;wet++;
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
            MeshFilter view=views[key];
            view.gameObject.SetActive(false);
            Object.Destroy(view.sharedMesh);Object.Destroy(view.gameObject);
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
            Object.Destroy(sprayMaterial);
        }
    }
}
