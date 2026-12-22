using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using ProjectCounty.Foundation;
using UnityEditor;
using Debug=UnityEngine.Debug;

public static class TerrainReplayCheck
{
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Terrain replay: "+message);
    }

    [MenuItem("Project County/Verify Terrain Saves and Shared Lots")]
    public static void Verify()
    {
        Replay(new WorldRecipe {version=6,type="CO",seed=360183,counties=8},1000);
        Replay(new WorldRecipe {version=19,type="CO",seed=360183},500);
        Replay(new WorldRecipe {version=20,type="CO",seed=360183,relief=61,ruggedness=42,erosion=73,
            moisture=64,forest=78,wetlands=69,coast=82},500);
    }

    static void Replay(WorldRecipe recipe,int miles)
    {
        string code=recipe.Code;
        var source=new TerrainMap(world:GeneratedWorld.Generate(recipe),manualRoadsOnly:true);
        var seat=source.Jurisdictions.Find("city-0");
        MapPoint lot;
        using(var session=new TerrainSession(source))
        {
            session.SetSimulationSpeed(0);
            Require(SurveyCheck.Street(session,seat.Label,225,out var street)&&
                session.BuildRoad(street)&&session.PlaceTown(seat.Label),"could not found "+code);
            var city=source.Towns.InArea(seat.Id);
            Require(city!=null&&city.Homes.Count>0&&session.ManageCity(city.Id,MunicipalAction.Claim,
                city.MunicipalRevision),"claim failed for "+code);
            lot=city.Homes[0].Point;
            session.Sculpt(new TerrainSession.Dab{x=lot.X,z=lot.Z,radius=42,strength=1,seconds=.15f,
                mode=BrushMode.Flatten,target=source.Height(lot)+1.5f});
            session.FinishSculpt();
            Require(source.EditCount>0&&source.Roads.Roads.Count>0,"no graded lot or street for "+code);
        }

        // Write a named game archive and open it without an existing atlas.
        var restored=GameSaveCheck.RestoreSurvey(source,seat);
        Require(restored.ExtentMetres==miles*1609.344&&restored.SampleCount==(miles==1000?131072:65536),
            "wrong grid extent for "+code);
        Compare(source,restored,lot);
        Debug.Log($"Terrain replay passed {code} at {miles} miles. Restored {seat.Name}, "+
            $"{restored.EditCount} grade samples and {restored.Roads.Roads.Count} roads.");
        if(recipe.version==20)Network(restored,lot);
    }

    static bool Near(MapPoint a,MapPoint b)=>Math.Abs(a.X-b.X)<.001&&Math.Abs(a.Z-b.Z)<.001;

    static void Compare(TerrainMap original,TerrainMap copy,MapPoint lot)
    {
        Require(copy.World?.Recipe.Code==original.World.Recipe.Code&&copy.ExtentMetres==original.ExtentMetres,
            "world or bounds changed");
        var city=original.Towns.InArea("city-0");
        var other=copy.Towns.InArea("city-0");
        Require(other!=null&&other.Claimed&&other.MunicipalRevision==city.MunicipalRevision&&
            other.Limits.CountyId==city.Limits.CountyId&&other.Residents==city.Residents&&
            other.Homes.Count==city.Homes.Count&&Near(other.Homes[0].Point,lot),"claim or occupied lot changed");
        Require(copy.Roads.Roads.Count==original.Roads.Roads.Count,"street count changed");
        foreach(var pair in original.Roads.Roads)
        {
            var a=pair.Value.Road;
            Require(copy.Roads.Roads.TryGetValue(pair.Key,out var b)&&a.type==b.Road.type&&
                Near(a.Start,b.Road.Start)&&Near(a.End,b.Road.End),"street alignment changed");
        }
        var edits=copy.Export().ToDictionary(s=>(s.x,s.z),s=>s.height);
        Require(edits.Count==original.EditCount&&Math.Abs(original.Height(lot)-copy.Height(lot))<.001f,
            "graded lot changed");
        foreach(var sample in original.Export())
            Require(edits.TryGetValue((sample.x,sample.z),out float h)&&Math.Abs(sample.height-h)<.001f,
                "saved grade sample changed");
    }

    // Pick the two sides of a natural coast using the actual sub-cell bank.
    static (MapPoint wet,MapPoint dry) Shore(TerrainMap map,TerrainSession session)
    {
        const int n=WorldAtlas.Size;
        double cell=map.World.CellSize;
        var mask=map.Atlas.Water;
        for(int z=12;z<n-12;z+=7)
        for(int x=12;x<n-12;x++)
        {
            int i=z*n+x;
            if(mask[i]!=1||mask[i+1]!=0)continue;
            double north=(z+.5)*cell,left=(x+.5)*cell,right=left+cell;
            if(map.WaterKind(left,north)!=1||map.WaterKind(right,north)!=0)continue;
            for(int step=0;step<18;step++)
            {
                double mid=(left+right)*.5;
                if(map.World.Shores.Signed(mid,north)>=0)left=mid;
                else right=mid;
            }
            var wet=new MapPoint(left-48,north);
            var dry=new MapPoint(right+48,north);
            if(map.WaterKind(wet.X,north)==1&&map.WaterKind(dry.X,north)==0&&
                !session.CanPlaceTownOn(wet)&&session.CanPlaceTownOn(dry))return (wet,dry);
        }
        throw new InvalidOperationException("No natural coastal crossing for the shared terrain test.");
    }

    static void Network(TerrainMap map,MapPoint lot)
    {
        var remote=new TerrainMap();
        using var host=new TerrainSession(map);
        using var guest=new TerrainSession(remote);
        host.SetSimulationSpeed(0);
        host.Host(0);
        var (wet,dry)=Shore(map,host);
        Join();
        // Send a live brush stroke from the client and require the same
        // acknowledgment from the host before reconnecting for a fresh copy.
        int gx=(int)Math.Round(lot.X/TerrainMap.Spacing),gz=(int)Math.Round(lot.Z/TerrainMap.Spacing);
        float Grade()=>map.Export().Single(s=>s.x==gx&&s.z==gz).height;
        float before=Grade();
        guest.Sculpt(new TerrainSession.Dab{x=lot.X,z=lot.Z,radius=36,strength=.4f,seconds=.08f,mode=BrushMode.Raise});
        guest.FinishSculpt();
        long id=guest.GetDebugSnapshot().lastSentTerrainEditId;
        Wait(()=>id>0&&host.GetDebugSnapshot().lastAppliedTerrainEditId==id&&
            guest.GetDebugSnapshot().lastAppliedTerrainEditId==id,"live terrain edit");
        Require(Grade()>before+.25f,"guest stroke did not raise the marked lot");
        Compare(map,remote,lot);
        guest.Stop();
        Wait(()=>host.Players==1,"disconnect");
        Join();
        Debug.Log($"PCW20 shared lot edit {id} and reconnect passed. Coast at {wet.X+48:F1}, {wet.Z:F1} m.");

        void Join()
        {
            guest.Join("127.0.0.1",host.Port);
            Wait(()=>guest.Ready&&host.Players==2,"guest join");
            Compare(map,remote,lot);
            Require(host.CanManageCity(map.Towns.InArea("city-0"))&&!guest.CanManageCity(remote.Towns.InArea("city-0")),
                "claim authority changed");
            foreach(var p in new[]{wet,dry})
                Require(map.World.Shores.Signed(p.X,p.Z)==remote.World.Shores.Signed(p.X,p.Z)&&
                    map.WaterKind(p.X,p.Z)==remote.WaterKind(p.X,p.Z)&&
                    map.WaterLevel(p.X,p.Z)==remote.WaterLevel(p.X,p.Z)&&map.Height(p)==remote.Height(p)&&
                    host.CanPlaceTownOn(p)==guest.CanPlaceTownOn(p),"guest water edge or placement mismatch");
        }

        void Wait(Func<bool> ready,string action)
        {
            var timer=Stopwatch.StartNew();
            while(!ready()&&timer.ElapsedMilliseconds<60000){host.Pump();guest.Pump();Thread.Sleep(8);}
            Require(ready(),action+" failed. "+host.Status+" / "+guest.Status);
        }
    }
}
