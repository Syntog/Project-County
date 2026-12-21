using System;
using System.Collections.Generic;
using ProjectCounty.Foundation;
using UnityEditor;
using UnityEngine;

public static class ProgressiveTileCheck
{
    const int N=TerrainMap.TileResolution,Pitch=N+1;

    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Progressive terrain: "+message);
    }

    [MenuItem("Project County/Verify Progressive Terrain Tiles")]
    public static void Verify()
    {
        var world=GeneratedWorld.Generate(new WorldRecipe{version=15,type="PL"});
        var map=new TerrainMap(world:world,manualRoadsOnly:true);
        var focus=map.StartingPoint;
        float height=map.Height(focus);
        var survey=map.Suitability.At(focus.X,focus.Z);
        var root=new GameObject("Progressive terrain check");
        try
        {
            using var tiles=new TerrainTiles(root.transform,map);
            // A step-eight tile splits at one quarter of the local view range.
            const float split=(float)(N*8*TerrainMap.Spacing/.25);
            int far=Settle(split*1.25f),near=Settle(split*.98f);
            Require(near>far,"zoom did not refine the displayed terrain");
            int joins=CheckEdges(root,near,map.SampleCount);
            for(int i=0;i<12;i++)
            {
                Tick(split*(i%2==0?1.02f:.98f));
                Require(tiles.VisibleCount==near&&tiles.LastMeshBuildCount==0,"oscillation at the split threshold");
            }
            Require(Settle(split*1.25f)==far,"zooming back out did not release the finer tiles");
            Debug.Log($"PCW15 Plains streaming passed. {far} to {near} tiles, {joins} mixed-detail edges, stable survey.");

            void Tick(float range)
            {
                tiles.Update(focus,default,range);
                Require(tiles.VisibleCount>0&&tiles.LastMeshBuildCount<=1,"blank frame or multiple mesh builds");
                Require(map.Height(focus)==height,"the surveyed ground moved");
            }

            int Settle(float range)
            {
                for(int i=0,quiet=0;i<2048;i++)
                {
                    int previous=tiles.VisibleCount;
                    Tick(range);
                    quiet=tiles.LastMeshBuildCount==0&&tiles.VisibleCount==previous?quiet+1:0;
                    if(quiet<3)continue;
                    var now=map.Suitability.At(focus.X,focus.Z);
                    Require(now.Grade==survey.Grade&&now.Buildable==survey.Buildable&&now.Housing==survey.Housing,
                        "zoom changed the site's grade or suitability");
                    return tiles.VisibleCount;
                }
                throw new InvalidOperationException($"Terrain streaming did not settle at {range} m");
            }
        }
        finally {UnityEngine.Object.DestroyImmediate(root);}
        CheckAnchors(map);
        WorldGenerationCheck.VerifyProgressiveReplay(map);
    }

    static void CheckAnchors(TerrainMap map)
    {
        var previous=new TerrainMap(world:GeneratedWorld.Generate(new WorldRecipe{version=14,type="PL"}));
        Require(WorldGenerationCheck.Fingerprint(map.Atlas)==WorldGenerationCheck.Fingerprint(previous.Atlas),
            "PCW15 changed the regional map");
        double cell=map.World.CellSize;
        int wet=0,higher=0,lower=0,marks=0;
        for(int z=12;z<WorldAtlas.Size-1;z+=17)
        for(int x=8;x<WorldAtlas.Size-1;x+=13)
        {
            var corner=new MapPoint(x*cell,z*cell);
            Require(map.Height(corner)==previous.Height(corner),"regional terrain vertex moved");
            var p=new MapPoint((x+.5)*cell,(z+.5)*cell);
            byte kind=map.WaterKind(p.X,p.Z);
            Require(kind==previous.WaterKind(p.X,p.Z),"shore crossing moved");
            float change=map.Height(p)-previous.Height(p);
            if(kind!=0)
            {
                wet++;
                Require(change==0&&map.WaterLevel(p.X,p.Z)==previous.WaterLevel(p.X,p.Z),"bed or water level moved");
            }
            else if(map.Atlas.LandmarkAt(x,z)!=WorldAtlas.Landmark.None)
            {
                marks++;
                Require(change==0,"survey landmark moved");
            }
            else if(change>.15f)higher++;
            else if(change<-.15f)lower++;
        }
        Require(wet>0&&marks>0&&higher>100&&lower>100,"missing banks, landmarks, shoulders or swales");
        Debug.Log($"PCW15 Plains matched {marks} landmarks and {wet} water samples, gained {higher} rises and {lower} dips.");
    }

    static int CheckEdges(GameObject root,int expected,int samples)
    {
        // Read active top surfaces only. The skirt must not conceal a gap in the shared border.
        var edges=new List<(int line,int start,int span,int first,int stride,Vector3[] grid,Vector3[] normals,
            List<Vector4> cover,List<Vector3> work)>();
        long area=0;
        int blending=0;
        int Sample(float metres)=>(int)Math.Round(metres/TerrainMap.Spacing);
        foreach(var filter in root.GetComponentsInChildren<MeshFilter>())
        {
            if(filter.name!="Land")continue;
            var v=filter.sharedMesh.vertices;
            var normals=filter.sharedMesh.normals;
            var blend=filter.sharedMesh.uv2;
            if(blend.Length>0)
            {
                for(int row=0;row<=N;row++)
                for(int col=0;col<=N;col++)
                {
                    var delta=blend[row*Pitch+col];
                    if(col==0||row==0||col==N||row==N||((row|col)&1)==0)
                        Require(delta.x==0,"zoom transition moved a shared vertex");
                    else if(delta.x!=0&&delta.y>0)blending++;
                }
            }
            var p=filter.transform.position;
            int x=Sample(p.x),z=Sample(p.z),span=Sample(v[N].x);
            var cover=new List<Vector4>();
            var work=new List<Vector3>();
            filter.sharedMesh.GetUVs(2,cover);
            filter.sharedMesh.GetUVs(3,work);
            Require(cover.Count==(span<=N*8?v.Length:0)&&work.Count==(span<=N*4?v.Length:0),
                "missing ground cover or grading masks at the expected detail level");
            area+=(long)span*span;
            edges.Add((z,x,span,0,1,v,normals,cover,work));
            edges.Add((z+span,x,span,N*Pitch,1,v,normals,cover,work));
            edges.Add((x,z,span,0,Pitch,v,normals,cover,work));
            edges.Add((x+span,z,span,N,Pitch,v,normals,cover,work));
        }
        Require(blending>0,"missing interior zoom transitions");
        Require(edges.Count==4*expected&&area==(long)samples*samples,"incomplete displayed terrain");
        int horizontal=0,vertical=0,materials=0;
        foreach(var a in edges)
        foreach(var b in edges)
        {
            if(a.stride!=b.stride||a.line!=b.line||a.span>=b.span||
                a.start<b.start||a.start+a.span>b.start+b.span)continue;
            if(a.stride==1)horizontal++;else vertical++;
            for(int i=0;i<=N;i++)
            {
                float t=((a.start-b.start)*N+i*a.span)/(float)b.span;
                int j=Math.Min((int)t,N-1),index=b.first+j*b.stride;
                float target=Mathf.Lerp(b.grid[index].y,b.grid[index+b.stride].y,t-j);
                float actual=a.grid[a.first+i*a.stride].y;
                if(!(Math.Abs(target-actual)<.001f))
                    throw new InvalidOperationException($"Open LOD edge at line {a.line}, start {a.start}, vertex {i}: {actual} vs {target} m");
                var normal=Vector3.Lerp(b.normals[index],b.normals[index+b.stride],t-j);
                var measured=a.normals[a.first+i*a.stride];
                if(!((measured-normal).sqrMagnitude<1e-8f))
                    throw new InvalidOperationException($"Shading at {a.line}, start {a.start}, vertex {i}, strides {a.span}/{b.span}, t={t}: {measured:F5} vs {normal:F5}");
                // At the outer detail limit the coarser tile carries no
                // mask. The fine edge must taper to zero there as well.
                if(a.cover.Count==0)continue;
                int fine=a.first+i*a.stride;
                var cover=b.cover.Count==0?Vector4.zero:Vector4.Lerp(b.cover[index],b.cover[index+b.stride],t-j);
                Require((a.cover[fine]-cover).sqrMagnitude<1e-8f,"discontinuous ground cover across tile levels");
                if(cover.sqrMagnitude>0&&t>j&&t<j+1)materials++;
                if(a.work.Count==0)continue;
                var work=b.work.Count==0?Vector3.zero:Vector3.Lerp(b.work[index],b.work[index+b.stride],t-j);
                Require((a.work[fine]-work).sqrMagnitude<1e-8f,"discontinuous graded surface across tile levels");
            }
        }
        Require(horizontal>0&&vertical>0,"missing mixed-detail edges in one or both directions");
        Require(materials>0,"no interpolated ground cover along mixed-detail edges");
        return horizontal+vertical;
    }
}
