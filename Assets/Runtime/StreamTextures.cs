using System;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    // Keep the small tributaries as vectors. Even an 8192-wide world texture
    // would represent a 10 m creek with only a twentieth of a texel.
    internal sealed class StreamTextures : IDisposable
    {
        const int N=WorldAtlas.Size;
        readonly Texture2D grid,segments;
        readonly Vector4 layout;

        internal static StreamTextures Bind(HeadwaterNetwork streams,Material ground,Material water)
        {
            var textures=streams!=null&&streams.Indices.Length>0?new StreamTextures(streams):null;
            Set(ground);
            Set(water);
            return textures;

            void Set(Material material)
            {
                material.SetTexture("_CountyStreamGrid",textures?.grid);
                material.SetTexture("_CountyStreamSegments",textures?.segments);
                material.SetVector("_CountyStreamLayout",textures?.layout??Vector4.zero);
            }
        }

        StreamTextures(HeadwaterNetwork streams)
        {
            // The extra row holds the sentinel for the last cell. The exact
            // same list ranges and endpoints are queried by the terrain CPU.
            grid=DataTexture(N,N+1,TextureFormat.RFloat,"Stream cell offsets");
            var starts=grid.GetPixelData<float>(0);
            for(int i=0;i<streams.Offsets.Length;i++)starts[i]=streams.Offsets[i];
            grid.Apply(false,true);

            // Consecutive endpoint texels never straddle rows. Repeat shared
            // segments across bins so the shader needs no dependent index fetch.
            const int pairs=2048;
            int rows=(streams.Indices.Length+pairs-1)/pairs;
            segments=DataTexture(pairs*2,rows,TextureFormat.RGBAFloat,"Stream endpoints");
            var data=segments.GetPixelData<Vector4>(0);
            for(int i=0;i<streams.Indices.Length;i++)
            {
                var line=streams.Segments[streams.Indices[i]];
                data[i*2]=new Vector4(line.X0,line.Z0,line.R0,line.H0);
                data[i*2+1]=new Vector4(line.X1,line.Z1,line.R1,line.H1);
            }
            segments.Apply(false,true);
            layout=new Vector4(N,pairs,1f/rows,(float)GeneratedWorld.Cell/128);
        }

        static Texture2D DataTexture(int w,int h,TextureFormat format,string name)=>
            new(w,h,format,false,true){name=name,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};

        public void Dispose()
        {
            if(Application.isPlaying){Object.Destroy(grid);Object.Destroy(segments);}
            else {Object.DestroyImmediate(grid);Object.DestroyImmediate(segments);}
        }
    }
}
