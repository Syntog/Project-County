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
        VerifyWater();
        var scene=EditorSceneManager.OpenScene(Scene);
        Require(scene.rootCount==1 && scene.GetRootGameObjects()[0].GetComponent<TerrainWorkshop>(),
            "The runtime terrain workshop is missing from Cedar Coast.");
        foreach(string shader in new[]{"CountyLand","CountyWater","CountyGuide","CountyWaterMarker","CountySeaSpray"})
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
        for(int row=0;row<=256;row++)
        for(int column=0;column<=256;column++)
            Require(float.IsFinite(TerrainMap.BaseHeight(column*TerrainMap.Extent/256,row*TerrainMap.Extent/256)),
                "A region-scale terrain sample had an invalid elevation.");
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
        Debug.Log("Terrain foundation passed: extent, finite elevations, seam edits, brush modes, undo/redo, save/load, and coordinate rebasing.");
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
        foreach(int speed in new[]{3,5,10,1})
        {
            server.SetSimulationSpeed(speed);
            Wait(()=>a.SimulationSpeed==speed&&b.SimulationSpeed==speed,"Host simulation speed did not reach both guests.");
        }
        a.SetSimulationSpeed(10);
        Require(a.SimulationSpeed==1&&server.SimulationSpeed==1,"A guest changed the host's simulation speed.");
        server.SetSimulationSpeed(5);
        server.SetSmoothOcean(true);
        b.Stop();
        Wait(()=>server.Players==2,"Host did not remove the disconnected player.");
        b.Join("127.0.0.1",server.Port);
        Wait(()=>b.Ready&&b.SimulationSpeed==5&&b.SmoothOcean,
            "A rejoining guest did not receive the host's simulation settings.");
        server.SetSimulationSpeed(1);
        Wait(()=>a.SmoothOcean&&b.SmoothOcean,"Host ocean flow mode did not reach both guests.");
        a.SetSmoothOcean(false);
        Require(a.SmoothOcean&&server.SmoothOcean,"A guest changed the host's ocean flow mode.");
        server.SetSmoothOcean(false);
        Wait(()=>!a.SmoothOcean&&!b.SmoothOcean,"Host ocean flow mode did not return to standard on both guests.");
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

    [MenuItem("Project County/Verify Water")]
    public static void VerifyWater()
    {
        const int row=15;
        var solver=new WaterFlow();
        var ocean=new WaterFlow.TileKey(10,10);
        var basin=new WaterFlow.TileKey(11,10);
        var oceanBed=new float[WaterFlow.Count];
        var oceanSource=new byte[WaterFlow.Count];
        var bed=new float[WaterFlow.Count];
        var source=new byte[WaterFlow.Count];
        Array.Fill(oceanBed,-4);Array.Fill(oceanSource,(byte)2);Array.Fill(bed,8);
        for(int z=12;z<19;z++)for(int x=1;x<9;x++)bed[z*WaterFlow.Side+x]=-2;
        solver.SetTerrain(ocean,oceanBed,oceanSource);
        solver.SetTerrain(basin,(float[])bed.Clone(),source);
        solver.Tick();
        Require(solver.DepthAt(basin,4,row)==0,"A sealed crater filled without a connection.");
        long idle=solver.Steps;
        solver.Tick();
        Require(solver.Steps==idle,"Stable water kept ticking.");
        bed[row*WaterFlow.Side]=-2;
        var clock=Stopwatch.StartNew();
        solver.SetTerrain(basin,bed,source);
        solver.Tick();
        Require(solver.DepthAt(basin,0,row)>0&&solver.DepthAt(basin,4,row)==0,"The breached basin did not fill progressively.");
        for(int i=0;i<4000&&solver.ActiveCount>0;i++)solver.Tick();
        Require(solver.DepthAt(basin,4,row)>1.8f&&solver.ActiveCount==0,"The connected basin did not fill and settle.");
        Debug.Log("Water flow passed: sealed basin, ocean breach, cross-tile flow, idle sleep. Solver work for the entire fixture: "+clock.ElapsedMilliseconds+" ms.");

        solver.Clear();
        var end=new WaterFlow.TileKey(12,10);
        var channel=new float[WaterFlow.Count];
        var rim=new float[WaterFlow.Count];
        Array.Fill(channel,8);
        Array.Fill(rim,float.NegativeInfinity);
        for(int x=0;x<WaterFlow.Side;x++)channel[row*WaterFlow.Side+x]=-2;
        rim[row*WaterFlow.Side+6]=2;
        solver.SetTerrain(ocean,oceanBed,oceanSource);
        solver.SetTerrain(basin,channel,source,null,(float[])rim.Clone());
        solver.SetTerrain(end,(float[])channel.Clone(),source);
        for(int i=0;i<26;i++)solver.Tick();
        Require(solver.DepthAt(basin,4,row)>1.8f&&solver.DepthAt(end,14,row)==0,
            "Below-sea cells flooded through an above-sea ridge.");
        rim[row*WaterFlow.Side+6]=-2;
        solver.SetTerrain(basin,channel,source,null,rim);
        for(int i=0;i<20;i++)solver.Tick();
        Require(solver.DepthAt(end,14,row)>1.8f,"The coastal front took longer than 1.6 seconds to fill the channel fixture.");
        Debug.Log("Coastal speed passed: rapid front across two tiles, dry behind a closed ridge, and progressive fill after opening it.");
        VerifySmoothOcean();

        solver.Clear();
        Array.Fill(bed,8);
        for(int z=11;z<21;z++)for(int x=11;x<21;x++)bed[z*WaterFlow.Side+x]=-1;
        solver.SetTerrain(basin,bed,source);
        solver.Pour(basin,15,15,10);
        for(int i=0;i<4000&&solver.ActiveCount>0;i++)solver.Tick();
        float retained=0;
        for(int z=0;z<WaterFlow.Side;z++)for(int x=0;x<WaterFlow.Side;x++)retained+=solver.DepthAt(basin,x,z);
        Require(Mathf.Abs(retained-10)<.001f&&solver.DepthAt(basin,16,15)>0&&solver.ActiveCount==0,
            "A finite inland pour did not conserve volume and settle.");

        solver.Clear();
        var lakeBed=new float[WaterFlow.Count];
        var lakeDepth=new float[WaterFlow.Count];
        Array.Fill(lakeBed,140);
        int center=row*WaterFlow.Side+15;
        lakeBed[center]=lakeBed[center+1]=110;
        lakeDepth[center]=lakeDepth[center+1]=12;
        solver.SetTerrain(basin,lakeBed,source,lakeDepth);
        var partial=(float[])lakeBed.Clone();
        partial[center]=117;
        solver.SetTerrain(basin,partial,source);
        Require(solver.DepthAt(basin,15,row)==5&&solver.DepthAt(basin,16,row)==12,
            "Raising a high-altitude lake bed changed the local waterline or removed neighboring water.");
        var filled=(float[])partial.Clone();
        filled[center]=123;
        solver.SetTerrain(basin,filled,source);
        solver.Tick();
        Require(solver.DepthAt(basin,15,row)==0&&solver.DepthAt(basin,16,row)==12,
            "Land above the previous waterline held water or displaced it into a neighboring cell.");
        var raisedOcean=(float[])oceanBed.Clone();
        raisedOcean[center]=2;
        solver.SetTerrain(ocean,oceanBed,oceanSource);
        solver.SetTerrain(ocean,raisedOcean,oceanSource);
        solver.Tick();
        Require(solver.DepthAt(ocean,15,row)==0&&Mathf.Abs(solver.DepthAt(ocean,16,row)-4.22f)<.001f,
            "An ocean cell followed raised land or changed the sea level beside it.");
        Debug.Log("Raised terrain water passed: the coastal and elevated lake waterlines stayed fixed, and covered cells dried.");

        var hostMap=new TerrainMap();
        var guestMap=new TerrainMap();
        using var hostWater=new WaterWorld(hostMap);
        using var guestWater=new WaterWorld(guestMap);
        using var host=new TerrainSession(hostMap,hostWater);
        using var guest=new TerrainSession(guestMap,guestWater);
        MapPoint fill=TerrainMap.Start;
        var key=WaterWorld.TileAt(fill.X,fill.Z);
        host.Host(0);
        guest.Join("127.0.0.1",host.Port);
        Wait(()=>guest.Ready,"Water client did not connect.");
        guest.Pour(fill,2800);
        Wait(()=>hostWater.Surfaces.TryGetValue(key,out var live)&&Array.Exists(live.Depth,d=>d>.03f)&&
            guestWater.Surfaces.TryGetValue(key,out var copy)&&Array.Exists(copy.Depth,d=>d>.03f),
            "Guest pour did not appear on the host and client.");
        string save=Path.Combine(Path.GetTempPath(),"County-water-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            WaterFrame[] frames=hostWater.Export();
            hostMap.Save(save,frames);
            WaterFrame[] reopened=new TerrainMap().Load(save);
            Require(reopened.Length==frames.Length&&reopened[0].samples==frames[0].samples,
                "The save did not preserve water levels.");
        }
        finally {if(File.Exists(save))File.Delete(save);}
        Debug.Log("Water multiplayer and save passed: guest pour, host snapshots, and persisted water levels.");

        Require(ReferenceEquals(host.Clock,hostWater.Clock),"The water solver did not use the session's game clock.");
        long normalSteps=MeasureWaterSteps(1),fastSteps=MeasureWaterSteps(10);
        Require(normalSteps is >=3 and <=7&&fastSteps is >=38 and <=62,
            $"The simulation clock produced {normalSteps} steps at 1× and {fastSteps} at 10× in 400 ms.");
        Debug.Log($"Water simulation speed passed: {normalSteps} steps at 1× and {fastSteps} steps at 10× in equal real time.");

        // Flatten a natural lake before the solver has loaded its terrain.
        host.SetSimulationSpeed(1);
        MapPoint lake=TerrainMap.LakeCenter;
        var lakeKey=WaterWorld.TileAt(lake.X,lake.Z);
        int lakeX=(int)(lake.X/TerrainMap.Spacing)%WaterFlow.Side;
        int lakeZ=(int)(lake.Z/TerrainMap.Spacing)%WaterFlow.Side;
        int lakeIndex=lakeZ*WaterFlow.Side+lakeX;
        Require(!hostWater.Surfaces.ContainsKey(lakeKey)&&hostMap.Height(lake)<TerrainMap.LakeHeight,
            "The first-edit lake fixture was already loaded or dry.");
        hostMap.BeginStroke();
        hostMap.Dab(lake,96,1,1,BrushMode.Flatten,80);
        hostMap.EndStroke();
        Wait(()=>CoveredLakeCell(hostWater)&&CoveredLakeCell(guestWater),
            "Flattening a previously unloaded natural lake did not dry the cell on the host and guest.");
        Debug.Log("Water flattening passed: a previously unloaded lake dried on the host and guest.");

        bool CoveredLakeCell(WaterWorld water)=>water.Surfaces.TryGetValue(lakeKey,out var cell)&&
            cell.Bed[lakeIndex]>TerrainMap.LakeHeight&&cell.Depth[lakeIndex]==0;

        long MeasureWaterSteps(int speed)
        {
            double beforeChange=host.Clock.Seconds;
            host.SetSimulationSpeed(speed);
            double afterChange=host.Clock.Seconds;
            Require(afterChange>=beforeChange&&afterChange-beforeChange<.20,"A speed change jumped the game clock.");
            host.Pour(fill,15000);
            long start=hostWater.Steps;
            var duration=Stopwatch.StartNew();
            double gameStart=host.Clock.Seconds;
            while(duration.ElapsedMilliseconds<400)
            {
                host.Pump();guest.Pump();hostWater.Update();guestWater.Update();
                Thread.Sleep(8);
            }
            double elapsedGame=host.Clock.Seconds-gameStart;
            Require(Math.Abs(elapsedGame-duration.Elapsed.TotalSeconds*speed)<.14,
                $"The shared game clock did not advance at {speed}×.");
            return hostWater.Steps-start;
        }

        void Wait(Func<bool> condition,string message)
        {
            clock.Restart();
            while(!condition()&&clock.ElapsedMilliseconds<7000)
            {host.Pump();guest.Pump();hostWater.Update();guestWater.Update();Thread.Sleep(8);}
            Require(condition(),message);
        }
    }

    static void VerifySmoothOcean()
    {
        const int row=15;
        var ocean=new WaterFlow.TileKey(10,10);
        var basins=new WaterFlow.TileKey(11,10);
        var oceanBed=new float[WaterFlow.Count];
        var oceanSource=new byte[WaterFlow.Count];
        var localSource=new byte[WaterFlow.Count];
        Array.Fill(oceanBed,-4);Array.Fill(oceanSource,(byte)2);

        var narrow=MakeCoast(1,true,out var narrowBed,out var narrowSill);
        var wide=MakeCoast(3,true,out _,out _);
        narrow.Tick();wide.Tick();
        Require(narrow.DepthAt(basins,0,row)>0&&narrow.DepthAt(basins,3,row)==0&&narrow.DepthAt(basins,11,row)==0,
            "Smooth ocean fill skipped cells instead of entering from the mouth.");
        for(int i=0;i<24;i++){narrow.Tick();wide.Tick();}
        float narrowVolume=FirstBasinDepth(narrow),wideVolume=FirstBasinDepth(wide);
        Require(wideVolume>narrowVolume&&narrow.DepthAt(basins,11,row)==0,
            "The opening width did not affect inflow, or a closed sill leaked.");
        int elapsed=25;
        while(narrow.DepthAt(basins,5,row)<1&&elapsed<2000){narrow.Tick();elapsed++;}
        Require(narrow.DepthAt(basins,5,row)>=1,"The first basin failed to fill through the narrow cut.");
        Require(narrow.DepthAt(basins,11,row)==0,"A high sill let standing ocean water enter the second basin.");
        for(int i=0;i<2000&&narrow.DepthAt(basins,6,row)<1.32f;i++)narrow.Tick();
        Require(narrow.DepthAt(basins,6,row)>=1.32f,"Water did not reach the spill channel in the first basin.");
        var openSill=(float[])narrowSill.Clone();
        openSill[row*WaterFlow.Side+6]=-.85f;
        narrow.SetTerrain(basins,narrowBed,localSource,null,openSill);
        narrow.Tick();
        Require(narrow.DepthAt(basins,7,row)>0&&narrow.DepthAt(basins,11,row)==0,
            "The breach did not create a local advancing front toward the second basin.");
        int spill=1;
        while(narrow.DepthAt(basins,11,row)<.5f&&spill<2000){narrow.Tick();spill++;}
        Require(narrow.DepthAt(basins,11,row)>=.5f,"The second basin failed to fill through the open channel.");
        var standard=MakeCoast(1,false,out var standardBed,out _);
        int standardFirst=0,standardSpill=0;
        while(standard.DepthAt(basins,5,row)<1&&standardFirst<elapsed){standard.Tick();standardFirst++;}
        for(int i=0;i<2000&&standard.DepthAt(basins,6,row)<1.32f;i++)standard.Tick();
        standard.SetTerrain(basins,standardBed,localSource,null,openSill);
        while(standard.DepthAt(basins,11,row)<.5f&&standardSpill<spill){standard.Tick();standardSpill++;}
        Require(standardFirst<elapsed&&standardSpill<spill,"The standard fill was expected to be faster in the same fixture.");
        Debug.Log($"Smooth ocean passed: first basin reached 1 m in {elapsed*WaterFlow.TickSeconds:F2} simulated s " +
            $"(standard {standardFirst*WaterFlow.TickSeconds:F2} s), second reached 0.5 m in {spill*WaterFlow.TickSeconds:F2} s " +
            $"after the breach (standard {standardSpill*WaterFlow.TickSeconds:F2} s). " +
            $"Early inflow wide/narrow ratio {wideVolume/narrowVolume:F2}.");

        WaterFlow MakeCoast(int width,bool smooth,out float[] bed,out float[] sill)
        {
            var solver=new WaterFlow();
            solver.SetSmoothOcean(smooth);
            bed=new float[WaterFlow.Count];
            sill=new float[WaterFlow.Count];
            Array.Fill(bed,8);
            Array.Fill(sill,float.NegativeInfinity);
            for(int z=row-2;z<=row+2;z++)
            {
                for(int x=2;x<=6;x++)bed[z*WaterFlow.Side+x]=-2;
                for(int x=10;x<=14;x++)bed[z*WaterFlow.Side+x]=-2;
            }
            for(int z=row-width/2;z<=row+width/2;z++)
                bed[z*WaterFlow.Side]=bed[z*WaterFlow.Side+1]=-2;
            for(int x=7;x<10;x++)bed[row*WaterFlow.Side+x]=-.85f;
            sill[row*WaterFlow.Side+6]=.60f;
            solver.SetTerrain(ocean,oceanBed,oceanSource);
            solver.SetTerrain(basins,bed,localSource,null,sill);
            return solver;
        }

        float FirstBasinDepth(WaterFlow solver)
        {
            float depth=0;
            for(int z=row-2;z<=row+2;z++)
            for(int x=2;x<=6;x++)depth+=solver.DepthAt(basins,x,z);
            return depth;
        }
    }
}
