using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectCounty.Foundation
{
    // One texel-snapped sun view for the close forest. Neither allocating the
    // map nor drawing casters is necessary once the camera reaches map scale.
    internal sealed class ForestSun : IDisposable
    {
        static readonly int Window=Shader.PropertyToID("_ForestWindow");
        static readonly int Filter=Shader.PropertyToID("_ForestFilter");
        static readonly int Depth=Shader.PropertyToID("_ForestDepth");
        static readonly int Clock=Shader.PropertyToID("_CountyWindTime");
        static readonly int Viewer=Shader.PropertyToID("_CountyWindEye");
        readonly bool supported=SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.Shadowmap)&&
            SystemInfo.graphicsShaderLevel>=40;
        readonly CommandBuffer depth=new(){name="Nearby tree shadows"};
        readonly Matrix4x4[] copies=new Matrix4x4[480];
        RenderTexture target;
        Vector2 center;
        Vector4 filter;
        float radius;
        int resolution;
        public bool Active {get;private set;}
        public int CostLimit {get;private set;}

        public void Begin(Vector3 eye,Vector3 look,MapPoint origin,float range,bool high)
        {
            Shader.SetGlobalVector(Viewer,new Vector4(eye.x,eye.y,eye.z,1));
            Shader.SetGlobalFloat(Clock,(float)(Time.realtimeSinceStartupAsDouble%100));
            Active=supported&&range<390;
            if(!Active){Disable();return;}

            float span=high?192:128;
            resolution=high?2048:1024;
            CostLimit=high?210000:90000;
            float step=span/resolution;
            // Constant world-space texel size. Snapping after projection keeps
            // the shade still across camera motion and 4096 m origin changes.
            float altitude=eye.y+look.y*range;
            var aim=eye+look*(range*.83f);
            center=Project(new Vector3(aim.x,altitude,aim.z));
            center.x=(float)(Math.Round((center.x+origin.X)/step)*step-origin.X);
            center.y=(float)(Math.Round((center.y+origin.Z)/step)*step-origin.Z);
            radius=span*.48f;
            Shader.SetGlobalVector(Window,new Vector4(center.x-span*.5f,center.y-span*.5f,
                1/span,Mathf.Round(altitude/64)*64));
            filter=new Vector4(Mathf.SmoothStep(0,1,(390-range)/175),1f/resolution,step*1.65f,0);
        }

        // Match ForestShadow.cginc. Include edge trees whose roots lie outside
        // the footprint but whose crowns reach into it.
        static Vector2 Project(Vector3 p)=>new(p.x+p.y*(.55f/.79f),p.z-p.y*(.32f/.79f));
        public bool Contains(Vector3 crown,float size)
        {
            float r=radius+size*.68f;
            return (Project(crown)-center).sqrMagnitude<r*r;
        }

        public void Record()
        {
            depth.Clear();
            if(!target||target.width!=resolution)
            {
                ReleaseTarget();
                target=new RenderTexture(resolution,resolution,16,RenderTextureFormat.Shadowmap){
                    name="Forest sunlight",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
                target.Create();
            }
            depth.SetRenderTarget(target);
            depth.ClearRenderTarget(true,false,Color.clear);
        }

        public int Cast(Mesh mesh,Material material,List<Matrix4x4> instances)
        {
            int draws=0;
            for(int i=0;i<instances.Count;i+=copies.Length)
            {
                int n=Math.Min(copies.Length,instances.Count-i);
                instances.CopyTo(i,copies,0,n);
                depth.DrawMeshInstanced(mesh,0,material,1,copies,n);
                draws++;
            }
            return draws;
        }

        public void Draw()
        {
            // Cached commands still evaluate the same wind clock as the
            // visible models. No new per-tree work on the CPU at rest.
            Graphics.ExecuteCommandBuffer(depth);
            Shader.SetGlobalTexture(Depth,target);
            Shader.SetGlobalVector(Filter,filter);
        }

        public void Disable()
        {
            Active=false;
            Shader.SetGlobalVector(Filter,Vector4.zero);
        }

        void ReleaseTarget()
        {
            if(!target)return;
            Shader.SetGlobalTexture(Depth,null);
            target.Release();
            UnityEngine.Object.Destroy(target);
        }

        public void Dispose()
        {
            Disable();
            depth.Release();
            ReleaseTarget();
        }
    }
}
