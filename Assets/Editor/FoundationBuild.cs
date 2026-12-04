using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using ProjectCounty.Foundation;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

public static class FoundationBuild
{
    const string Scene = "Assets/Scenes/CedarCoast.unity";

    [MenuItem("Project County/Build Windows Player")]
    public static void BuildWindows()
    {
        Verify();
        VerifyMultiplayer();
        var scene=EditorSceneManager.OpenScene(Scene);
        Require(scene.rootCount==1 && scene.GetRootGameObjects()[0].GetComponent<TerrainWorkshop>(),
            "The runtime terrain workshop is missing from Cedar Coast.");
        foreach(string shader in new[]{"CountyLand","CountyWater","CountyGuide"})
            Require(Resources.Load<Shader>(shader),"Missing runtime shader: "+shader);
        Require(Resources.Load<Texture2D>("CedarCoastSkyline"),"Missing title-screen skyline art.");
        string output=Path.GetFullPath("Build/Windows/ProjectCounty.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        var report=BuildPipeline.BuildPlayer(new[]{Scene},output,BuildTarget.StandaloneWindows64,BuildOptions.None);
        Require(report.summary.result==BuildResult.Succeeded,"Unity Windows build failed: "+report.summary.result);
        Debug.Log("Project County built at "+output);
    }

    [MenuItem("Project County/Verify Terrain Data")]
    public static void Verify()
    {
        Require(TerrainMap.Extent==1000*1609.344,"Incorrect region extent.");
        var terrain=new TerrainMap();
        int x=(int)(TerrainMap.Start.X/TerrainMap.Spacing/TerrainMap.TileResolution)*TerrainMap.TileResolution;
        int z=(int)(TerrainMap.Start.Z/TerrainMap.Spacing);
        var seam=new MapPoint(x*TerrainMap.Spacing,z*TerrainMap.Spacing);
        float left=terrain.Sample(x-1,z), border=terrain.Sample(x,z), right=terrain.Sample(x+1,z);
        int events=0;
        terrain.Changed+=area=>{
            Require(area.Overlaps(x-32,z-1,32)&&area.Overlaps(x,z-1,32),"Edit did not invalidate both neighbors.");
            events++;
        };
        terrain.BeginStroke();
        terrain.Dab(seam,180,.85f,.55f,BrushMode.Raise,0);
        terrain.Dab(seam,180,.85f,.20f,BrushMode.Raise,0);
        terrain.EndStroke();
        float raised=terrain.Sample(x,z);
        Require(terrain.Sample(x-1,z)>left&&raised>border&&terrain.Sample(x+1,z)>right,
            "The brush failed to raise all sides of a tile boundary.");
        Require(terrain.Undo()&&terrain.Sample(x-1,z)==left&&terrain.Sample(x,z)==border&&terrain.Sample(x+1,z)==right,
            "Undo did not restore the original ground.");
        Require(terrain.Redo()&&terrain.Sample(x,z)==raised,"Redo did not restore a cross-tile stroke.");
        terrain.BeginStroke();terrain.Dab(seam,180,1,.4f,BrushMode.Lower,0);terrain.EndStroke();
        Require(terrain.Sample(x,z)<raised,"Lower brush failed.");
        terrain.BeginStroke();terrain.Dab(seam,180,1,1,BrushMode.Flatten,150);terrain.EndStroke();
        Require(Mathf.Abs(terrain.Sample(x,z)-150)<1,"Flatten brush failed to approach its target height.");
        terrain.BeginStroke();terrain.Dab(seam,180,1,.8f,BrushMode.Smooth,0);terrain.EndStroke();
        Require(events>=7,"Terrain changes were not published.");
        string save=Path.Combine(Path.GetTempPath(),"County-terrain-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            terrain.Save(save);
            terrain.Save(save);
            var reopened=new TerrainMap();
            reopened.Load(save);
            Require(reopened.EditCount==terrain.EditCount&&
                Mathf.Abs(reopened.Sample(x-1,z)-terrain.Sample(x-1,z))<.001f&&
                Mathf.Abs(reopened.Sample(x,z)-terrain.Sample(x,z))<.001f&&
                Mathf.Abs(reopened.Sample(x+1,z)-terrain.Sample(x+1,z))<.001f,
                "Save/load did not preserve elevations across the tile boundary.");
            var shift=new MapPoint(seam.X-7,seam.Z+10);
            Require(seam.RelativeTo(shift)==new Vector3(7,0,-10),"Rebasing changed world coordinates.");
        }
        finally { if(File.Exists(save))File.Delete(save); }
        Debug.Log("Terrain foundation passed: extent, seam edits, brush modes, undo/redo, save/load, and coordinate rebasing.");
    }

    static void Require(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException(message);
    }

    [MenuItem("Project County/Verify Multiplayer")]
    public static void VerifyMultiplayer()
    {
        var authoritative=new TerrainMap();
        var first=new TerrainMap();
        var second=new TerrainMap();
        using var server=new TerrainSession(authoritative);
        using var a=new TerrainSession(first);
        using var b=new TerrainSession(second);
        MapPoint point=TerrainMap.Start;
        float original=authoritative.Height(point);
        server.Host(0);
        Require(server.Port>0,"Could not start a local multiplayer listener.");
        authoritative.BeginStroke();
        authoritative.Dab(point,100,.7f,.12f,BrushMode.Raise,0);
        authoritative.EndStroke();
        float raised=authoritative.Height(point);
        a.Join("127.0.0.1",server.Port);
        Wait(()=>a.Ready&&Matches(first,raised),"First client did not receive existing terrain.");
        b.Join("127.0.0.1",server.Port);
        Wait(()=>b.Ready&&Matches(second,raised)&&server.Players==3,"Second client did not receive existing terrain.");
        var dab=new TerrainSession.Dab{x=point.X,z=point.Z,radius=280,strength=.75f,seconds=.12f,mode=BrushMode.Lower};
        a.Sculpt(dab);
        Wait(()=>authoritative.Height(point)<raised&&Matches(first,authoritative.Height(point))&&Matches(second,authoritative.Height(point)),
            "Client edit did not replicate before the stroke ended.");
        float beforeSecondDab=authoritative.Height(point);
        a.Sculpt(dab);
        Wait(()=>authoritative.Height(point)<beforeSecondDab&&Matches(first,authoritative.Height(point))&&Matches(second,authoritative.Height(point)),
            "Continuing the brush stroke did not replicate.");
        a.FinishSculpt();
        server.CloseStroke();
        Require(authoritative.Undo(),"Host undo failed.");
        Wait(()=>Matches(first,raised)&&Matches(second,raised),"Host undo did not replicate.");
        Require(authoritative.Undo(),"Host could not undo its own terrain edit.");
        Wait(()=>Matches(first,original)&&Matches(second,original),"Host terrain edit undo did not replicate.");
        b.Stop();
        Wait(()=>server.Players==2,"Host did not remove the disconnected player.");
        Debug.Log("Multiplayer passed: host and two clients, initial state, guest edits, host undo, and disconnect.");

        bool Matches(TerrainMap terrain,float height)=>Mathf.Abs(terrain.Height(point)-height)<.001f;
        void Wait(Func<bool> condition,string error)
        {
            var time=Stopwatch.StartNew();
            while(!condition()&&time.ElapsedMilliseconds<6000)
            {server.Pump();a.Pump();b.Pump();Thread.Sleep(10);}
            Require(condition(),error+" "+server.Status+" / "+a.Status+" / "+b.Status);
        }
    }
}
