using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    // A world-aligned field shared by all zoom levels. Empty pages point at
    // slot (0,0), which is always black, including its smallest mip.
    internal sealed class SurveyActivityTexture
    {
        const int Side=32,Levels=6,Capacity=8192;
        readonly Material ground;
        Texture2D pages,atlas;
        int resolution;

        internal SurveyActivityTexture(Material ground)=>this.ground=ground;

        static int Offset(int x,int z,byte slotX,byte slotZ,int width)=>
            2*(slotX*Side+x%Side+(slotZ*Side+z%Side)*width);

        internal sealed class Packed
        {
            internal readonly int Resolution,Grid,Width,Height;
            internal readonly byte[] Pages,Atlas;

            internal Packed(int resolution,HashSet<int> occupied)
            {
                Resolution=resolution;
                Grid=Math.Max(1,resolution/Side);
                int columns=1,rows=1;
                while(columns*rows<=occupied.Count)
                    if(columns==rows)columns*=2;else rows*=2;
                Width=columns*Side;
                Height=rows*Side;
                Pages=new byte[2*Grid*Grid];
                int slot=0;
                foreach(int page in occupied)
                {
                    slot++;
                    Pages[page*2]=(byte)(slot%columns);
                    Pages[page*2+1]=(byte)(slot/columns);
                }
                int bytes=0;
                for(int level=0;level<Levels;level++)bytes+=2*(Width>>level)*(Height>>level);
                Atlas=new byte[bytes];
            }

            internal void Write(int x,int z,Vector2 value)
            {
                int page=2*(x/Side+z/Side*Grid);
                int i=Offset(x,z,Pages[page],Pages[page+1],Width);
                Atlas[i]=(byte)(Math.Clamp(value.x,0,1)*255+.5f);
                Atlas[i+1]=(byte)(Math.Clamp(value.y,0,1)*255+.5f);
            }

            // Pages align to every 2 x 2 reduction through level five.
            // Stop there so unrelated slots are never averaged together.
            internal void BuildMips(CancellationToken token)
            {
                int start=0;
                for(int level=1;level<Levels;level++)
                {
                    int w=Width>>level,h=Height>>level;
                    int next=start+8*w*h;
                    for(int z=0,dst=next;z<h;z++)
                    {
                        if((z&15)==0)token.ThrowIfCancellationRequested();
                        for(int src=start+8*z*w,end=src+4*w;src<end;src+=4)
                        {
                            int row=src+4*w;
                            Atlas[dst++]=(byte)((Atlas[src]+Atlas[src+2]+Atlas[row]+Atlas[row+2]+2)/4);
                            Atlas[dst++]=(byte)((Atlas[src+1]+Atlas[src+3]+Atlas[row+1]+Atlas[row+3]+2)/4);
                        }
                    }
                    start=next;
                }
            }
        }

        // Worker only uses data from the completed snapshot. At most 2 MiB
        // for the page table and 21.34 MiB for the two-channel mip chain.
        internal static Packed Pack(Dictionary<int,Vector2> cells,int resolution,CancellationToken token=default)
        {
            token.ThrowIfCancellationRequested();
            if(resolution<=0||resolution>32768||(resolution&(resolution-1))!=0)
                throw new ArgumentOutOfRangeException(nameof(resolution));
            var occupied=new HashSet<int>();
            int count=0;
            while(true)
            {
                int grid=Math.Max(1,resolution/Side);
                occupied.Clear();
                foreach(var pair in cells)
                {
                    if((count++&1023)==0)token.ThrowIfCancellationRequested();
                    if(pair.Value.x<=0&&pair.Value.y<=0)continue;
                    int x=pair.Key%resolution,z=pair.Key/resolution;
                    occupied.Add(x/Side+z/Side*grid);
                    if(occupied.Count==Capacity)break;
                }
                if(occupied.Count<Capacity)break;

                // Extremely dispersed development can fill the page table.
                // Average the whole field, counting absent neighbours as zero.
                var reduced=new Dictionary<int,Vector2>();
                foreach(var pair in cells)
                {
                    if((count++&1023)==0)token.ThrowIfCancellationRequested();
                    int key=pair.Key%resolution/2+pair.Key/resolution/2*(resolution/2);
                    reduced.TryGetValue(key,out var value);
                    reduced[key]=value+pair.Value*.25f;
                }
                cells=reduced;
                resolution/=2;
            }
            if(occupied.Count==0)return null;
            var packed=new Packed(resolution,occupied);
            foreach(var pair in cells)
            {
                if((count++&1023)==0)token.ThrowIfCancellationRequested();
                if(pair.Value.x<=0&&pair.Value.y<=0)continue;
                packed.Write(pair.Key%resolution,pair.Key/resolution,pair.Value);
            }
            packed.BuildMips(token);
            return packed;
        }

        static void Upload(ref Texture2D texture,int width,int height,int levels,byte[] data,string name)
        {
            if(!texture||texture.width!=width||texture.height!=height)
            {
                if(texture)Object.Destroy(texture);
                texture=new Texture2D(width,height,TextureFormat.RG16,levels,true){
                    name=name,wrapMode=TextureWrapMode.Clamp,anisoLevel=0,
                    filterMode=levels==1?FilterMode.Point:FilterMode.Bilinear};
            }
            texture.LoadRawTextureData(data);
            texture.Apply(false,false);
        }

        internal void Publish(Packed packed)
        {
            if(packed==null){Clear();return;}
            Upload(ref pages,packed.Grid,packed.Grid,1,packed.Pages,"Survey activity pages");
            Upload(ref atlas,packed.Width,packed.Height,Levels,packed.Atlas,"Survey activity");
            ground.SetTexture("_ActivityPages",pages);
            ground.SetTexture("_ActivityAtlas",atlas);
            ground.SetVector("_ActivityLayout",new Vector4(packed.Resolution,1f/packed.Grid,
                (float)Side/packed.Width,(float)Side/packed.Height));
            resolution=packed.Resolution;
        }

        // Probe the actual uploaded bytes without keeping a second snapshot.
        // Match the shader's base level even at a seam beside an empty page.
        internal Vector2 At(MapPoint point,double extentMetres)
        {
            if(resolution==0)return Vector2.zero;
            var table=pages.GetPixelData<byte>(0);
            var data=atlas.GetPixelData<byte>(0);
            int grid=pages.width,width=atlas.width;
            Vector2 Read(int u,int v)
            {
                int page=2*(u/Side+v/Side*grid);
                int i=Offset(u,v,table[page],table[page+1],width);
                return new Vector2(data[i],data[i+1])*(1f/255);
            }
            double x=Math.Clamp(point.X*resolution/extentMetres-.5,0,resolution-1);
            double z=Math.Clamp(point.Z*resolution/extentMetres-.5,0,resolution-1);
            int x0=(int)x,z0=(int)z,x1=Math.Min(x0+1,resolution-1),z1=Math.Min(z0+1,resolution-1);
            float t=(float)(x-x0);
            return Vector2.Lerp(Vector2.Lerp(Read(x0,z0),Read(x1,z0),t),
                Vector2.Lerp(Read(x0,z1),Read(x1,z1),t),(float)(z-z0));
        }

        internal void Clear()
        {
            if(ground)
            {
                ground.SetVector("_ActivityLayout",Vector4.zero);
                ground.SetTexture("_ActivityPages",null);
                ground.SetTexture("_ActivityAtlas",null);
            }
            if(pages)Object.Destroy(pages);
            if(atlas)Object.Destroy(atlas);
            pages=atlas=null;
            resolution=0;
        }

    }
}
