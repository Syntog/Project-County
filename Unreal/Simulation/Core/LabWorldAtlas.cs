using System;
using System.Threading;
using System.Threading.Tasks;

namespace ProjectCounty.Foundation
{
    public sealed partial class WorldAtlas
    {
        // Set only for PCW21. Older saves still use their original height field.
        internal readonly LabTerrainField Lab;

        WorldAtlas(WorldRecipe recipe,int region,CancellationToken token)
        {
            ExtentMetres=recipe.ExtentMetres;
            CellSize=ExtentMetres/Size;
            DetailScale=TerrainMap.Extent/ExtentMetres;
            DetailKey=GeneratedWorld.DetailSeed(recipe.seed);
            LegacyUnrealSurvey=recipe.LegacyUnrealSurvey;
            Moisture=(recipe.moisture-50)/50f;
            Wetlands=(recipe.wetlands-50)/50f;
            RiverThreshold=1150+(100-recipe.rivers)*(100-recipe.rivers);
            Lab=new LabTerrainField(recipe,region);
            try
            {
                var options=new ParallelOptions{
                    MaxDegreeOfParallelism=workers.MaxDegreeOfParallelism,CancellationToken=token
                };
                // Use physical centre samples. Never feed the increased width
                // of a far-view river back into the simulation or saved map.
                Parallel.For(0,Size,options,()=>new LabTerrainPoint[Size],(z,_,row)=>
                {
                    Lab.SampleRow(CellSize*.5,(z+.5)*CellSize,CellSize,0,row);
                    for(int x=0,i=z*Size;x<Size;++x,++i)
                    {
                        ref readonly var p=ref row[x];
                        Ground[i]=p.Ground;
                        Surface[i]=p.Surface;
                        Water[i]=p.Water;
                        Fertility[i]=p.Water==0?Percent(p.Fertility):(byte)255;
                        Forest[i]=p.Water==0?Percent(p.Cover):(byte)0;
                    }
                    return row;
                },_=>{});

                // DrainageMap indexes county cells, while TL8 itself routes
                // over a larger, uncropped survey. Only index the final result.
                BuildLabDrainage(token,out int[] links,out int[] flow);
                Drainage=new DrainageMap(this,links,flow,token);
                landmarks=TraceLandmarks(links,flow,RiverThreshold);
                token.ThrowIfCancellationRequested();
                Shores=new WorldShorelines(this,Lab,options);
                token.ThrowIfCancellationRequested();
            }
            catch
            {
                Lab.Dispose();
                throw;
            }

            static byte Percent(float v)=>(byte)Math.Clamp((int)(100*v+.5f),0,100);
        }
    }
}
