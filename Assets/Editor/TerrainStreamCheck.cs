using System;
using System.Reflection;
using ProjectCounty.Foundation;
using UnityEditor;
using UnityEngine;

public static class TerrainStreamCheck
{
    const float Overview=2200000;
    const int N=TerrainMap.TileResolution;

    static void Require(bool valid,string reason)
    {
        if(!valid)throw new InvalidOperationException("Terrain streaming: "+reason);
    }

    [MenuItem("Project County/Verify Terrain Streaming")]
    public static void Verify()
    {
        var recipe=new WorldRecipe{version=20,type="CO",seed=360183};
        var first=GeneratedWorld.Generate(recipe);
        recipe.relief=80;recipe.forest=85;
        var other=GeneratedWorld.Generate(recipe);
        Require(first.Recipe.Code!=other.Recipe.Code,"advanced settings lost from code");
        var map=new TerrainMap(world:first,manualRoadsOnly:true);
        var root=new GameObject("Terrain streaming check");
        int quality=QualitySettings.GetQualityLevel();
        try
        {
            using var tiles=new TerrainTiles(root.transform,map);
            using var session=new TerrainSession(map);
            var site=map.StartingPoint;
            var ocean=FindOcean(map,site);
            Tick(site,Overview);
            var before=Inspect(first);

            // Leave half a split in flight. Jump to another part of the map
            // and back to regional scale before the four children can publish.
            Tick(site,220);Tick(site,220);
            Require(tiles.VisibleCount==1&&tiles.LastMeshBuildCount==1,"expected a staged split");
            Tick(ocean,Overview);
            Require(tiles.VisibleCount==1&&tiles.LastMeshBuildCount==0&&Inspect(first)==before,
                "kept building an obsolete view or exposed a partial split");

            // Switch worlds during a second split. The coordinates match but
            // the elevation and vegetation samples must be replaced together.
            Tick(site,220);Tick(site,220);
            Switch(other);
            var changed=Inspect(other);
            Require(changed.height!=before.height&&changed.forest!=before.forest,
                "same-seed worlds shared stale heights or forest cover");
            Switch(first);
            var replay=Inspect(first);
            Require(replay==before,"returning to the first code changed its survey mesh");

            float height=map.Height(site);
            map.BeginStroke();
            map.Dab(site,96,1,4,BrushMode.Flatten,height+2);
            map.EndStroke();
            Require(map.Height(site)>height+1&&session.CanPlaceTownOn(site)&&!session.CanPlaceTownOn(ocean),
                "invalid dry or submerged placement fixture");
            var baseline=SampleLot();
            foreach(int level in new[]{0,QualitySettings.names.Length-1})
            {
                QualitySettings.SetQualityLevel(level,false);
                Tick(site,Overview);
                Require(baseline.Equals(SampleLot()),"visual quality changed ground, water, ownership or placement");
            }
            Debug.Log($"PCW20 streaming passed. Discarded partial splits, checked {(N+1)*(N+1)} survey vertices "+
                $"per view, restored {first.Recipe.Code} after {other.Recipe.Code} and preserved a graded lot.");

            void Tick(MapPoint focus,float distance)
            {
                tiles.Update(focus,default,distance);
                Require(tiles.VisibleCount>0&&tiles.LastMeshBuildCount<=1,"blank view or mesh budget exceeded");
            }

            void Switch(GeneratedWorld world)
            {
                // Use the guest snapshot path with two already surveyed
                // worlds to avoid regenerating both maps at every switch.
                var replace=typeof(TerrainMap).GetMethod("ReplaceRemote",BindingFlags.Instance|BindingFlags.NonPublic);
                Require(replace!=null,"missing remote world replacement");
                replace.Invoke(map,new object[]{world.Counties,true,false,world,0d,0,0d,null});
                Require(tiles.VisibleCount==0&&map.World==world,"old tiles survived a world change");
                Tick(site,Overview);
            }

            (uint height,uint forest) Inspect(GeneratedWorld expected)
            {
                var filters=root.GetComponentsInChildren<MeshFilter>();
                Require(filters.Length==1&&filters[0].name=="Land","unexpected overview surface");
                var mesh=filters[0].sharedMesh;
                var vertices=mesh.vertices;
                var colors=mesh.colors32;
                Require(vertices.Length==(N+1)*(N+1)+4*N&&colors.Length==vertices.Length&&mesh.uv2.Length==0,
                    "recycled overview retained another level's vertex layout");
                int step=map.SampleCount/N;
                uint heights=2166136261u,woods=2166136261u;
                for(int z=0,i=0;z<=N;z++)
                for(int x=0;x<=N;x++,i++)
                {
                    int sx=x*step,sz=z*step;
                    float h=expected.Height(sx*TerrainMap.Spacing,sz*TerrainMap.Spacing);
                    int col=Math.Min(WorldAtlas.Size-1,x*WorldAtlas.Size/N);
                    int row=Math.Min(WorldAtlas.Size-1,z*WorldAtlas.Size/N);
                    byte forest=expected.Atlas.Forest[row*WorldAtlas.Size+col];
                    Require(vertices[i].y==h&&map.Sample(sx,sz)==h&&colors[i].g==forest*255/100,
                        "reused survey vertex belongs to the wrong world");
                    heights=unchecked((heights^(uint)BitConverter.SingleToInt32Bits(h))*16777619u);
                    woods=unchecked((woods^colors[i].g)*16777619u);
                }
                return (heights,woods);
            }

            (float,float,byte,float,bool,bool,string,SiteSurvey) SampleLot()=>
                (map.Height(site),map.Height(ocean),map.WaterKind(ocean.X,ocean.Z),map.WaterLevel(ocean.X,ocean.Z),
                    session.CanPlaceTownOn(site),session.CanPlaceTownOn(ocean),map.Jurisdictions.CountyAt(site)?.Id,
                    map.Suitability.At(site.X,site.Z));
        }
        finally
        {
            QualitySettings.SetQualityLevel(quality,false);
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    static MapPoint FindOcean(TerrainMap map,MapPoint site)
    {
        for(int row=16;row<WorldAtlas.Size;row+=64)
        for(int col=16;col<WorldAtlas.Size;col+=64)
        {
            if(map.Atlas.Water[row*WorldAtlas.Size+col]!=1)continue;
            var p=new MapPoint((col+.5)*map.World.CellSize,(row+.5)*map.World.CellSize);
            if(Math.Abs(site.X-p.X)>10000&&map.WaterKind(p.X,p.Z)==1)return p;
        }
        throw new InvalidOperationException("Missing offshore test point.");
    }
}
