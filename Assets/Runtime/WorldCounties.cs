using System;
using System.Collections.Generic;
using Vertex=ProjectCounty.Foundation.JurisdictionMap.Vertex;
using Border=ProjectCounty.Foundation.JurisdictionMap.Border;
using Area=ProjectCounty.Foundation.JurisdictionMap.AreaDefinition;

namespace ProjectCounty.Foundation
{
    // Partition a continuous survey grid. Each shared edge is stored once, in
    // opposite directions for its two owners, including at three-way junctions.
    internal static class WorldCounties
    {
        const int N=WorldAtlas.Size,D=128,Stride=N/D;
        static readonly string[] Names={"Alder","Brookfield","Cedar","Douglas","Elm","Fairview","Grant","Hawthorne",
            "Ironwood","Jackson","Kingsley","Lakewood","Mason","Northfield","Oak","Pine","Quincy","Redwood","Summit",
            "Thorn","Union","Valley","Willow","York"};
        internal static string CountyName(int seed,int id)=>Names[(seed+id*7)%Names.Length]+" County";

        public static JurisdictionMap Survey(WorldAtlas atlas,WorldRecipe recipe,out byte[] ownership)
        {
            int count=recipe.counties;
            int seed=recipe.seed;
            var pixels=ownership=new byte[N*N];
            var borders=new List<Border>();
            var ids=new Dictionary<(int,int),int>();
            var areas=new List<Area>();
            double bend=recipe.type=="PL"?.28:recipe.type=="MT"?2.2:1.5;
            double Deflection(int t,int salt)
            {
                double Wave(int n)
                {
                    uint hash=unchecked((uint)(n*38237+seed+salt)*2654435761u);
                    hash=unchecked((hash^(hash>>16))*2246822519u);
                    return (int)(hash&65535)/32768.0-1;
                }
                double f=(t%12)/12.0;
                return bend*((1-f)*Wave(t/12)+f*Wave(t/12+1))+.12*Wave(t+256);
            }

            var grid=new Vertex[(D+1)*(D+1)];
            int Key(int x,int z)=>z*(D+1)+x;
            int Pixel(int x,int z)=>Math.Clamp(z,0,N-1)*N+Math.Clamp(x,0,N-1);
            for(int z=0;z<=D;z++)
            for(int x=0;x<=D;x++)
            {
                double u=x+Deflection(z,823)*Math.Min(1,Math.Min(x,D-x)/8.0);
                double v=z+Deflection(x,112)*Math.Min(1,Math.Min(z,D-z)/8.0);
                double Pull(bool east)
                {
                    int delta=0;
                    float best=0;
                    for(int d=-3;d<=3;d++)
                    {
                        int i=Pixel((int)(u*Stride)+(east?d:0),(int)(v*Stride)+(east?0:d));
                        float score=(atlas.Water[i]==3?10:atlas.Ground[i]*.001f)-Math.Abs(d)*.08f;
                        if(score>best){best=score;delta=d;}
                    }
                    return delta*.33/Stride;
                }
                grid[Key(x,z)]=new Vertex {
                    x=(u+(x>0&&x<D?Pull(true):0))*TerrainMap.Extent/D,
                    z=(v+(z>0&&z<D?Pull(false):0))*TerrainMap.Extent/D
                };
            }

            // Favor land-balanced splits with ridges and trunk rivers between counties.
            var sums=new int[grid.Length];
            for(int z=0;z<D;z++)
            for(int x=0;x<D;x++)
            {
                var p=grid[Key(x,z)];
                int land=0;
                for(int b=2;b<Stride;b+=4)
                for(int a=2;a<Stride;a+=4)
                    if(atlas.Water[Pixel((int)(p.x/GeneratedWorld.Cell)+a,(int)(p.z/GeneratedWorld.Cell)+b)]==0)land++;
                sums[Key(x+1,z+1)]=land+sums[Key(x,z+1)]+sums[Key(x+1,z)]-sums[Key(x,z)];
            }
            int Mass(int x,int z,int u,int v)=>sums[Key(u,v)]-sums[Key(x,v)]-sums[Key(u,z)]+sums[Key(x,z)];
            void Divide(int x,int z,int u,int v,int parts)
            {
                if(parts==1){Create(x,z,u,v);return;}
                int first=parts/2;
                bool vertical=u-x>v-z||u-x==v-z&&((x+z+seed)&1)==0;
                int from=vertical?x:z,to=vertical?u:v;
                double best=double.PositiveInfinity;
                int split=(from+to)/2;
                double total=Mass(x,z,u,v);
                for(int s=from+first;s<=to-(parts-first);s++)
                {
                    double fraction=(double)(s-from)/(to-from);
                    double weight=total==0?fraction:Mass(x,z,vertical?s:u,vertical?v:s)/total;
                    double penalty=Math.Abs(weight-(double)first/parts)+.14*Math.Abs(fraction-(double)first/parts);
                    if(penalty>best+.15)continue;
                    int start=vertical?z:x,end=vertical?v:u;
                    for(int p=start;p<end;p++)
                    {
                        var corner=grid[vertical?Key(s,p):Key(p,s)];
                        int k=Pixel((int)(corner.x/GeneratedWorld.Cell),(int)(corner.z/GeneratedWorld.Cell));
                        penalty-=(atlas.Water[k]==3?.13:Math.Max(0,atlas.Ground[k])*.000022)/(end-start);
                    }
                    if(penalty<best){best=penalty;split=s;}
                }
                Divide(x,z,vertical?split:u,vertical?v:split,first);
                Divide(vertical?split:x,vertical?z:split,u,v,parts-first);
            }

            void Create(int x,int z,int u,int v)
            {
                int id=areas.Count;
                int last=Key(x,z);
                var ring=new List<int>();
                var vertices=new List<Vertex>{grid[last]};
                void Edge(int target)
                {
                    if(ids.TryGetValue((target,last),out int shared))ring.Add(-shared);
                    else
                    {
                        borders.Add(new Border{points=new[]{grid[last],grid[target]}});
                        ids.Add((last,target),borders.Count);
                        ring.Add(borders.Count);
                    }
                    vertices.Add(grid[target]);last=target;
                }
                for(int a=x+1;a<=u;a++)Edge(Key(a,z));
                for(int b=z+1;b<=v;b++)Edge(Key(u,b));
                for(int a=u-1;a>=x;a--)Edge(Key(a,v));
                for(int b=v-1;b>=z;b--)Edge(Key(x,b));

                // The preview and the game's closed polygon use exactly the same edges.
                double best=double.PositiveInfinity;
                var label=new Vertex();
                var cuts=new List<double>();
                for(int row=Math.Max(0,(z-4)*Stride);row<Math.Min(N,(v+4)*Stride);row++)
                {
                    cuts.Clear();
                    double north=(row+.5)*GeneratedWorld.Cell;
                    for(int e=1;e<vertices.Count;e++)
                    {
                        var a=vertices[e-1];var b=vertices[e];
                        if((a.z>north)==(b.z>north))continue;
                        cuts.Add((a.x+(b.x-a.x)*((north-a.z)/(b.z-a.z)))/GeneratedWorld.Cell);
                    }
                    cuts.Sort();
                    for(int k=1;k<cuts.Count;k+=2)
                    {
                        int low=Math.Max(0,(int)Math.Ceiling(cuts[k-1]-.5));
                        int high=Math.Min(N,(int)Math.Ceiling(cuts[k]-.5));
                        for(int col=low;col<high;col++)
                        {
                            int index=row*N+col;
                            pixels[index]=(byte)id;
                            double dx=col+.5-(u+x)*Stride*.5,dz=row+.5-(v+z)*Stride*.5;
                            double score=dx*dx+dz*dz+(atlas.Water[index]!=0?N*N*3:0);
                            if(score>=best)continue;
                            best=score;label=new Vertex{x=(col+.5)*GeneratedWorld.Cell,z=north};
                        }
                    }
                }
                areas.Add(new Area{id="county-"+id,name=CountyName(seed,id),
                    label=label,ring=ring.ToArray()});
            }
            Divide(0,0,D,D,count);
            return new JurisdictionMap(new JurisdictionMap.Definition{mapId=recipe.Code,zoomScale=1,
                borders=borders.ToArray(),areas=areas.ToArray()});
        }
    }
}
