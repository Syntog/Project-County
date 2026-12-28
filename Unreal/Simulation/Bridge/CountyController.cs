using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace ProjectCounty.Foundation;

// One instance per game. All domain mutations and snapshot reads run in order on the owner thread.
// Loading and generating create a separate session until the replacement is known to be usable.
public sealed partial class CountyController : IDisposable
{
    sealed class County : IDisposable
    {
        public readonly TerrainMap Map;
        public readonly TerrainSession Session;
        public readonly WaterWorld Water;
        public MapPoint Focus;
        public double Span=2400, Seconds, Yaw, Pitch=60;
        public string Name, Message,AnnexationNotice;
        public bool Starter;
        public int GroundRevision, WaterRevision;
        public County(TerrainMap map, string name)
        {
            Map=map;
            Name=name;
            Focus=map.StartingPoint;
            Water=new WaterWorld(map);
            Session=new TerrainSession(map,Water);
            Session.SetSimulationSpeed(0);
            Session.Clock.Restore(0,0);
            Session.RoadStatus+=s=>Message=s;
            Session.TownStatus+=(s,_)=>Message=s;
            map.Changed+=_=>GroundRevision++;
            map.Reloaded+=()=>GroundRevision++;
            map.Towns.BoundaryChanged+=()=>GroundRevision++;
            map.Towns.MunicipalityChanged+=town=>
            {
                if(town.Proposal!=null&&!town.Deferred&&Session.CanManageCity(town))
                    AnnexationNotice=$"{town.Name} | Optional land survey ready. City limits expand automatically.";
            };
            Water.Changed+=_=>WaterRevision++;
            Water.Reset+=()=>WaterRevision++;
        }
        public void Dispose()
        {
            Session.Dispose();
            Water.Dispose();
        }
    }

    County game;
    GameSaves saves;
    string[] saveNames=[];
    string lastDetail="";
    MapPoint? inspection;
    double surveyedAt;
    bool disposed;
    internal TerrainMap Map=>game.Map;
    internal TerrainSession Session=>game.Session;

    public void Dispose()
    {
        if(disposed)return;
        CancelDraftRegion();
        game?.Dispose();
        offline?.Dispose();
        disposed=true;
    }

    public Snapshot Handle(Order o)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        ArgumentNullException.ThrowIfNull(o);
        idleSurvey=null;
        string action=(o.action??"").Trim().ToLowerInvariant();
        if(action=="worldpreview")return WorldPreview(o);
        if(game!=null && action=="directory")return DirectoryQuery(o);
        if(game!=null && action=="market")return MarketReport(o);
        if(game!=null && action=="sidebar")return SidebarQuery(o);
        if(game!=null && action=="council")return CouncilQuery(o);
        if(game!=null && action=="labreport")return LabReport(o);
        if(game!=null && action=="location")return LocationAt(o);
        if(game!=null && action=="roadguide")return RoadGuide(o);
        // The phase legend follows the pointer without moving a pinned survey.
        if(game!=null && action=="phasehover")
        {
            var hover=new Snapshot{grid=3,span=1,extent=Map.ExtentMetres,heights=new float[9],
                water=new float[9],colors=new int[9]};
            hover.ok=o.x>=0&&o.x<=hover.extent&&o.y>=0&&o.y<=hover.extent;
            hover.name=o.kind;
            if(hover.ok)
            {
                var at=new MapPoint(o.x,o.y);
                if(Array.IndexOf(GrowthKeys,o.kind)>=0)
                {
                    hover.span=Math.Clamp(game.Span,28,hover.extent);
                    var around=new Window(o.x-hover.span/2,o.y-hover.span/2,o.x+hover.span/2,o.y+hover.span/2);
                    hover.detail=GrowthSurvey(hover,around,at,o.kind=="localplans"?"streets":o.kind,true);
                }
                else hover.detail=PhaseAt(at);
            }
            return hover;
        }
        // Minimap reads must not move the player's camera, advance time, or clear a pending lot preview.
        if(reviewIndex>=0 || action=="replay"){layerBase=0;return Review(o,action);}
        if(action=="overview")return game==null?new Snapshot{ok=false,status="No county loaded."}:CaptureOverview();
        var result=new Snapshot();
        try
        {
            if(saves==null)
            {
                var root=string.IsNullOrWhiteSpace(o.saveRoot)
                    ?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MilCaminos","Unreal")
                    :Path.GetFullPath(o.saveRoot);
                saves=new GameSaves(root);
                RefreshSaves();
            }
            UnityEngine.Time.frameCount++;
            if(action is not ("sync" or "tick" or "view" or "save" or "refresh" or "unitysaves" or "report" or "record" or "stoprecord"))ClearPlan();
            if(action is "new" or "regionalroads")
                Require(game==null||(!Session.IsHost&&offline==null),"Disconnect before changing worlds.");
            if(action=="load")Require(offline==null,"Only the host can load the shared game.");
            if(action=="new")NewGame(o,result);
            else if(action=="load")Load(o,result);
            else
            {
                if(game==null)NewGame(new Order{kind="starter"},result);
                game.Message=game.AnnexationNotice=null;
                if(o.span>0&&double.IsFinite(o.span))game.Span=Math.Clamp(o.span,28,Map.ExtentMetres);
                if(double.IsFinite(o.cx)&&double.IsFinite(o.cy)&&(o.cx!=0||o.cy!=0))
                    game.Focus=Bound(new(o.cx,o.cy));
                ApplyCamera(o,game);
                if(action is not ("tick" or "view" or "sync" or "report" or "record" or "stoprecord"))
                {
                    lastDetail="";
                    inspection=null;
                }
                if(!Network(o,action,result))Execute(o,action,result);
                if(action is "tick" or "view" or "sync" && string.IsNullOrEmpty(result.status)&&game.AnnexationNotice!=null)
                    result.status=game.AnnexationNotice;
            }
        }
        catch(Exception e) when (e is not OutOfMemoryException)
        {
            result.ok=false;
            result.status=e.GetBaseException().Message;
        }
        if(game==null)return result;
        // A same-window layer change describes the terrain already on
        // screen. Accept background water tiles on the next full view or
        // game tick, so an unrelated distant tile cannot force a rebuild.
        if(action=="view"&&o.layerUpdates&&layerBase!=0&&o.layerBase==layerBase&&
            string.IsNullOrEmpty(o.overlay)&&string.IsNullOrEmpty(o.kind))
        {
            var window=DisplayWindow(o);
            if(layerWindow==(window.x,window.z,window.width,window.grid,o.horizon))
            {
                Capture(result,o);
                return result;
            }
        }
        game.Water.Update();
        // A Unity workshop frame typically consumes a fraction of a millisecond for water
        // sampling. The Unreal client requests fewer frames, so service a bounded batch.
        long until=Environment.TickCount64+12;
        while(!game.Water.SaveTerrainReady&&Environment.TickCount64<until)game.Water.Update(saving:true);
        Capture(result,o);
        if(result.ok)
        {
            if(action is "new" or "load" or "regionalroads" or "host" or "join" or "disconnect")ResetRecording();
            if(recording)RecordFrame(result,action);
        }
        return result;
    }

    static void Require(bool condition,string status)
    {
        if(!condition)throw new InvalidOperationException(status);
    }

    MapPoint Bound(MapPoint p)=>new(Math.Clamp(p.X,0,Map.ExtentMetres),Math.Clamp(p.Z,0,Map.ExtentMetres));
    MapPoint Point(double x,double y)
    {
        Require(x>=0&&x<=Map.ExtentMetres&&y>=0&&y<=Map.ExtentMetres,"Choose a point inside the world.");
        return new MapPoint(x,y);
    }

    static WorldRecipe Recipe(Order o)
    {
        var code=(o.seed??"").Trim();
        if(WorldRecipe.TryParse(code,out var parsed))return parsed;
        int seed=360183;
        if(code!="")Require(int.TryParse(code,out seed),"Enter a six-digit seed or a valid PCW world code.");
        var recipe=new WorldRecipe {type=(o.kind??"").Trim().ToUpperInvariant(),seed=seed};
        Require(recipe.Valid,"Choose an available landscape and a seed between 0 and 999999.");
        return recipe;
    }

    void Replace(County next)
    {
        var previous=game;
        game=next;
        lastDetail="";
        inspection=null;
        previous?.Dispose();
    }

    static void ApplyCamera(Order o,County c)
    {
        if(o.pitch is not double pitch||!double.IsFinite(pitch)||!double.IsFinite(o.yaw))return;
        c.Yaw=o.yaw%360;
        c.Pitch=Math.Clamp(pitch,GameState.MinimumPitch,90);
    }

    void NewGame(Order o,Snapshot r)
    {
        string kind=(o.kind??"").Trim().ToLowerInvariant();
        if(kind=="crossing")
        {
            Replace(GraniteNarrows());
            r.status="Granite Narrows ready";
            return;
        }
        bool starter=kind is "" or "starter";
        TerrainMap map;
        if(starter||kind=="classic")map=new TerrainMap(manualRoadsOnly:true);
        else
        {
            map=MapForCreation(Recipe(o));
        }
        var next=new County(map,starter?"Cedar Works":map.World?.Recipe.TypeName??"Cedar Coast"){Starter=starter};
        try
        {
            if(o.span>0&&double.IsFinite(o.span))next.Span=Math.Clamp(o.span,28,map.ExtentMetres);
            ApplyCamera(o,next);
            if(starter)StartMarket(next);
            else if(o.value==1)next.Focus=new MapPoint(Math.Clamp(o.x,0,map.ExtentMetres),Math.Clamp(o.y,0,map.ExtentMetres));
            if(!string.IsNullOrWhiteSpace(o.name))next.Name=o.name.Trim();
        }
        catch {next.Dispose();throw;}
        Replace(next);
        r.status=starter?"Cedar Works | Local processor and grocery connected":game.Name+" ready";
    }

    // The fixed tutorial starts with an occupied market street and open land for the building tools.
    static void StartMarket(County c)
    {
        var center=MarketCenter;
        MapPoint At(double x,double z)=>new(center.X+x,center.Z+z);
        var m=c.Map;
        c.Focus=center;
        m.BeginStroke();
        m.Dab(center,950,1,7,BrushMode.Flatten,100);
        m.EndStroke();
        Require(c.Session.BuildRoad(RoadRequest.Between(At(-800,0),At(800,0),null,type:RoadType.LocalStreet)),
            c.Message??"Unable to build starter road.");
        Require(c.Session.PlaceIndustry(At(-100,30),IndustryKind.Grocery),c.Message??"Unable to open starter grocery.");
        Require(c.Session.PlaceIndustry(At(100,30),IndustryKind.Factory),c.Message??"Unable to open starter factory.");
        Require(c.Session.BuildRoad(RoadRequest.Between(At(500,0),At(500,-500),null,type:RoadType.RuralGravel)),
            c.Message??"Unable to connect the farm approach.");
        m.Towns.InitializeCedarWorks(center,c.Session.WaterCover);
        c.Session.Clock.Restore(c.Seconds,0);
    }

    void Advance(double dt,double rate)
    {
        if(!double.IsFinite(dt)||dt<=0)
        {
            Session.SetSimulationSpeed(0);
            Session.Clock.Restore(game.Seconds,0);
            if(Session.IsHost)
            {
                Session.Pump();
                Session.PublishSimulationTime(game.Seconds);
            }
            return;
        }
        int speed=rate is 1 or 3 or 5 or 10?(int)rate:1;
        Session.SetSimulationSpeed(speed);
        dt=Math.Min(dt,3600);
        // The player supplies the simulation duration for each update. The water worker
        // and guest sessions also need the host's rate between successive player ticks.
        while(dt>0)
        {
            double step=Math.Min(dt,5);
            dt-=step;
            game.Seconds+=step;
            Session.Clock.Restore(game.Seconds,speed);
            Session.Pump();
            game.Water.Update();
        }
        if(Session.IsHost)Session.PublishSimulationTime(game.Seconds);
    }

    const string UnityPrefix="Unity: ",ClassicPrefix="Classic: ";
    bool showClassicSaves;

    // Inspect each component from the root before enumerating. A link anywhere
    // in the chain must not turn a local import into a scan of another folder.
    static bool PlainDirectory(DirectoryInfo folder)=>
        (folder.Parent==null||PlainDirectory(folder.Parent))&&folder.Exists&&
        (folder.Attributes&FileAttributes.ReparsePoint)==0;

    // A label is a lookup key only, never a path. Enumerate again at load time
    // so a disappeared file or a replacement link cannot reuse a cached path.
    IEnumerable<GameSaves.Entry> Imports(bool classic)
    {
        DirectoryInfo folder;
        if(classic)
        {
            if(!showClassicSaves)yield break;
            string profile=UnityEngine.Application.LoopbackProfile??
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if(!Path.IsPathFullyQualified(profile)||profile.StartsWith(@"\\",StringComparison.Ordinal))yield break;
            folder=new DirectoryInfo(Path.Combine(profile,"AppData","LocalLow","Project County",
                "Project County Terrain Workshop","SaveGames"));
        }
        else
        {
            var root=new DirectoryInfo(Path.GetDirectoryName(saves.Folder));
            if(!PlainDirectory(root))yield break;
            folder=root.CreateSubdirectory("Import");
        }
        FileInfo[] files;
        try
        {
            if(!PlainDirectory(folder))yield break;
            files=folder.GetFiles("*.county",new EnumerationOptions
            {
                RecurseSubdirectories=false,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true
            });
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){yield break;}
        foreach(var file in files.OrderByDescending(f=>f.LastWriteTimeUtc))
        {
            if((file.Attributes&FileAttributes.ReparsePoint)!=0||
                !file.Extension.Equals(".county",StringComparison.OrdinalIgnoreCase))continue;
            yield return new GameSaves.Entry{Name=(classic?ClassicPrefix:UnityPrefix)+file.Name,Path=file.FullName,
                Saved=file.LastWriteTimeUtc,Details="Unity import  /  Read only"};
        }
    }

    string[] saveDetails=[];
    const string PreviousPrefix="Previous: ", DamagedPrefix="Unreadable: ";
    void RefreshSaves()
    {
        var items=Imports(true).Concat(saves.List().Concat(Imports(false)).OrderByDescending(v=>v.Saved)).Take(4096).ToArray();
        saveNames=items.Select(v=>(v.Unreadable?DamagedPrefix:v.Backup?PreviousPrefix:"")+v.Name).ToArray();
        saveDetails=items.Select(v=>v.Unreadable?v.Details:$"{v.Saved.ToLocalTime():MMM d, yyyy   HH:mm:ss}   /   {v.Details}").ToArray();
    }

    static bool IsQuick(string name)=>string.IsNullOrWhiteSpace(name)||
        name.Trim().Equals("Quicksave",StringComparison.OrdinalIgnoreCase);

    GameSaves.Entry Slot(string name)
    {
        return saves.List().FirstOrDefault(v=>!v.Backup&&!v.Unreadable&&
            (IsQuick(name)?v.Quick:!v.Quick&&string.Equals(v.Name,name.Trim(),StringComparison.OrdinalIgnoreCase)));
    }

    void Save(Order o,Snapshot r)
    {
        Require(!Session.IsGuest,"Only the host can save a session.");
        Require(!IsImport(o.name)&&!o.name.StartsWith(PreviousPrefix)&&!o.name.StartsWith(DamagedPrefix),
            "Choose a new name for your copy.");
        bool quick=IsQuick(o.name);
        var target=quick?null:Slot(o.name);
        string name=quick?"Quicksave":o.name.Trim();
        WriteArchive(saves,name,target,quick,o.layers,o.speed,o.resumeSpeed);
        RefreshSaves();
        r.status="Saved "+name;
    }

    void WriteArchive(GameSaves destination,string name,GameSaves.Entry target=null,bool quick=false,string layers="",
        int speed=0,int resumeSpeed=1)
    {
        Require(speed is 0 or 1 or 3 or 5 or 10 && resumeSpeed is 1 or 3 or 5 or 10,"Invalid simulation speed.");
        var state=new GameState{starterMarket=game.Starter,graniteNarrows=Map.GraniteNarrows,seconds=game.Seconds,speed=speed,resumeSpeed=resumeSpeed,focusX=game.Focus.X,focusZ=game.Focus.Z,
            range=(float)game.Span,heading=(float)game.Yaw,pitch=(float)game.Pitch};
        SaveLayers(state,layers);
        Session.CloseStroke();
        var deadline=Environment.TickCount64+15000;
        while(!game.Water.SaveTerrainReady)
        {
            game.Water.Update(saving:true);
            Require(Environment.TickCount64<deadline,"The water simulation is busy. Try saving again.");
        }
        destination.Write(Map,game.Water.CaptureSave(),state,name,target,quick);
    }

    static bool IsClassic(string name)=>name?.Trim().StartsWith(ClassicPrefix,StringComparison.OrdinalIgnoreCase)==true;
    static bool IsImport(string name)=>IsClassic(name)||name?.Trim().StartsWith(UnityPrefix,StringComparison.OrdinalIgnoreCase)==true;

    void Load(Order o,Snapshot r)
    {
        bool importing=IsImport(o.name);
        var slot=importing?Imports(IsClassic(o.name)).FirstOrDefault(v=>v.Name.Equals(o.name,StringComparison.OrdinalIgnoreCase)):
            o.name.StartsWith(PreviousPrefix)?saves.List().FirstOrDefault(v=>v.Backup&&!v.Unreadable&&PreviousPrefix+v.Name==o.name):Slot(o.name);
        Require(slot!=null,"No matching save found.");
        var file=importing?saves.ReadUnity(slot,game?.Map):saves.Read(slot,game?.Map);
        // All files are validated above. Retain the live session while hosting:
        // TerrainSession.LoadSave publishes a full reset to every connected peer.
        bool hosting=game?.Session.IsHost==true;
        var next=hosting?game:new County(new TerrainMap(manualRoadsOnly:true),slot.Name);
        try
        {
            next.Session.LoadSave(file);
            r.layers=o.layers=LoadLayers(file.game);
            next.Seconds=file.game.seconds;
            r.speed=file.game.speed;
            r.resumeSpeed=file.game.resumeSpeed;
            next.Name=slot.Name;
            next.Starter=file.game.starterMarket;
            next.Focus=new MapPoint(file.game.focusX,file.game.focusZ);
            // Unity stores eye-to-focus distance and clockwise degrees from
            // north. Unreal stores the sampled tile width and yaw from east.
            next.Span=importing?(float)Math.Clamp(file.game.range/.31,28,next.Map.ExtentMetres):file.game.range;
            next.Yaw=importing?(file.game.heading-90f)%360f:file.game.heading;
            next.Pitch=file.game.pitch;
        }
        catch {if(!hosting)next.Dispose();throw;}
        if(hosting)
        {
            lastDetail="";
            inspection=null;
            next.Message=null;
        }
        else Replace(next);
        r.status=importing?"Imported read-only. Save under a new name.":"Loaded "+slot.Name;
    }

    void Execute(Order o,string action,Snapshot r)
    {
        switch(action)
        {
            case "view":return;
            case "finishbrush":Session.FinishSculpt();return;
            case "record":
                Require(!Session.IsGuest&&!Session.IsHost,"Recording requires an offline county.");
                ResetRecording(); recording=true;
                r.status="Recording recent simulation frames. Select Tools to review.";return;
            case "stoprecord":
                recording=false; r.status=$"Recorded {history.Count} frames.";return;
            case "report":WriteReport(o,r);return;
            case "heightmap":ExportLandscape(r);return;
            case "tick":Advance(o.dt,o.value);return;
            case "households":
            {
                Require(!Session.IsGuest,"Only the host can change household targets.");
                Require(o.value is >=0 and <=99999 && o.value==Math.Truncate(o.value),
                    "Enter a whole number from 0 to 99,999.");
                // Resolve the directory's stable area ID on the live map. A camera
                // move or boundary change must never redirect an order to a neighbor.
                var area=Map.Jurisdictions.Find(o.kind);
                Require(area?.IsCity==true,"Reopen the city to set its target.");
                var town=Map.Towns.InArea(area.Id);
                Require(town!=null,"Place a city before setting its target.");
                Require(Map.Jurisdictions.CityAt(town.Center)?.Id==area.Id,"This settlement has changed. Reopen its details.");
                r.status=Map.Towns.SetHouseholdTarget(town.Center,(int)o.value,game.Seconds,Session.WaterCover);
                return;
            }
            case "save":Save(o,r);return;
            case "unitysaves":
                showClassicSaves=!showClassicSaves;
                RefreshSaves();
                int count=saveNames.Count(IsClassic);
                r.status=!showClassicSaves?"Unity Classic originals hidden.":count==0?"No Unity Classic saves found.":
                    $"Unity Classic | {count} read-only {(count==1?"save":"saves")}. Use Ctrl+S to keep an Unreal copy.";
                return;
            case "refresh":RefreshSaves();r.status="Saves and imports refreshed";return;
            case "clearblock":ClearPlan();r.status="Preview cleared";return;
            case "undo":case "redo":
                Require(action=="undo"?Map.Undo():Map.Redo(),"No terrain change to "+action+".");
                r.status=action=="undo"?"Terrain edit undone":"Terrain edit restored";return;
            case "rural":
                Session.SetRuralEnabled(o.value!=0);
                r.status=Map.Towns.RuralEnabled?"Rural homes enabled":"Rural homes disabled";return;
            case "autofarms":
                Session.SetAutomaticFarms(o.value!=0);
                r.status=Session.AutomaticFarmsEnabled?"Farm growth enabled":"Farm growth disabled";return;
            case "regionalroads":
                Require(Map.World!=null&&!Map.StarterRoadsInitialized&&Map.Roads.Roads.Count==0&&
                    Map.Farms.Farms.Count==0&&Map.Towns.Towns.Count==0&&Map.EditCount==0,
                    "Regional roads need a new, undeveloped generated world.");
                var recipe=Map.World.Recipe.Copy();
                recipe.regionalRoads=true;
                NewGame(new Order{kind=recipe.type,seed=recipe.Code,span=game.Span},r);return;
        }

        MapPoint p=Point(o.x,o.y);
        switch(action)
        {
            case "block":PreviewLots(p,o,r);return;
            case "countryhome":
                Require(!Session.IsGuest,"Only the host can place rural properties.");
                Require(Enum.TryParse<RuralLayout>(o.kind,out var layout)&&Enum.IsDefined(layout),"Choose a rural layout.");
                Require(Map.Towns.PlanRural(p,layout,Session.WaterCover,out var property,out string reason,true),reason??"No suitable frontage.");
                r.status="Rural property established.";return;
            case "wake":
                Require(!Map.IsProcedural,"The boat wake demo is available on Cedar Coast.");
                r.roadY=TerrainMap.Start.Z-300;r.roadX=TerrainMap.ShoreX(r.roadY)-690;
                r.status="Boat wake test  /  Cedar Coast";return;
            case "inspect":
                lastDetail=Inspect(p);inspection=p;surveyedAt=game.Seconds;r.status="Land survey";return;
            case "area":
            case "measure":
                var end=Point(o.x2,o.y2);
                var survey=new MapMeasurements(p,end);
                if(action=="area")
                {
                    lastDetail=$"{survey.Acres:N2} acres | {survey.SquareMiles:N4} sq mi | {survey.WidthFeet:N1} x {survey.HeightFeet:N1} ft | {survey.SquareFeet:N0} sq ft | Perimeter {survey.PerimeterFeet:N1} ft";
                    r.status="Survey area";return;
                }
                double distance=survey.Feet*.3048;
                double rise=Map.Height(end)-Map.Height(p);
                lastDetail=$"{distance:N1} m | {survey.Feet:N1} ft | {survey.Miles:F3} mi | {survey.Direction} {survey.Bearing:F1} deg | Rise {rise:F1} m | Grade {(distance>0?100*rise/distance:0):F1}%";
                r.status="Survey distance";return;
            case "town":
                Require(!Session.IsGuest,"Only the host can place a city.");
                r.status=Map.Towns.PlacePlannedCity(p,o.startingHouseholds,game.Seconds,Session.WaterCover);
                return;
            case "factory":case "plaza":case "grocery":case "tower":
                var kind=action switch {"factory"=>IndustryKind.Factory,"plaza"=>IndustryKind.Plaza,
                    "grocery"=>IndustryKind.Grocery,_=>IndustryKind.OneWorldTradeCenter};
                Require(Session.PlaceIndustry(p,kind),game.Message??"Choose land beside a local road.");
                r.status=game.Message??"Property built";return;
            case "farm":
                Require(Map.Farms.TryFoundOffRoad(p,Session.WaterCover),"Choose a dry, open site within reach of a rural road.");
                r.status="Farm founded";return;
            case "divide":
                var parcel=Map.Farms.PlotAt(p);
                Require(parcel!=null,"Select a farm field to divide.");
                bool divided=Session.TryDivide(parcel.Owner.Id,parcel.Record.id,out var response);
                Require(divided,response);r.status=response??"Farm divided";return;
            case "operator":
                var owner=Map.Farms.At(p);
                Require(owner!=null,"Choose an existing farm.");
                int targetOperator=o.value==0?owner.Id:(int)o.value;
                if(o.kind=="join")
                {
                    var other=Map.Farms.At(Point(o.x2,o.y2));
                    Require(other!=null && other.OperatorId!=owner.OperatorId,"Select a farm with a different operator.");
                    targetOperator=other.Id;
                }
                bool changed=Session.SetFarmOperator(owner.Id,targetOperator,out string info);
                Require(changed,info);r.status=info??"Farm operator updated";return;
            case "municipal":
                var municipality=Map.Towns.At(p);
                Require(municipality!=null,"Choose a site inside the town.");
                // Never apply an old selection to a replacement proposal or another town.
                if(o.townId!=0)
                    Require(municipality.Id==o.townId&&municipality.MunicipalRevision==o.municipalRevision,
                        "City limits or policy changed. Review the current survey.");
                Require(Enum.TryParse<MunicipalAction>(o.kind,true,out var decision)&&Enum.IsDefined(decision),
                    "Choose a municipal action.");
                if(decision==MunicipalAction.ManualExpansion)
                {
                    var vertices=ExpansionBoundary(o.name);
                    Require(Session.ExpandCity(municipality.Id,municipality.MunicipalRevision,vertices),
                        game.Message??"City expansion unavailable.");
                }
                else
                {
                    int mask=0;
                    if(decision==MunicipalAction.Approve&&municipality.Proposal is {Length:>0} parcels)
                    {
                        int all=(1<<parcels.Length)-1;
                        Require((o.townId==0?o.value>=0:o.value>0)&&o.value<=all&&Math.Truncate(o.value)==o.value,
                            "Choose at least one parcel from the current proposal.");
                        mask=o.value==0?all:(int)o.value;
                    }
                    Require(Session.ManageCity(municipality.Id,decision,municipality.MunicipalRevision,mask),
                        game.Message??"City policy unavailable.");
                }
                lastDetail=MunicipalReport(municipality);
                r.status=game.Message??"Policy updated";return;
            case "road":case "preview":
                var request=Road(o,p,Point(o.x2,o.y2));
                if(action=="preview")
                {
                    var plan=Session.PreviewRoad(request);
                    Require(plan.CanBuild,plan.Error??"Unsuitable route.");
                    r.status=plan.Warning??$"{plan.Path.Length:N0} m | {plan.Path.GradePercent:F1}% grade";
                    return;
                }
                Require(Session.BuildRoad(request,Session.IsGuest?null:path=>{
                    if(path==null)return;
                    r.roadX=path.Road.End.X;r.roadY=path.Road.End.Z;r.roadId=path.Road.id;
                }),game.Message??"Unsuitable road route.");
                r.status=game.Message??"Road built";return;
            case "demolish":
                var path=Map.Roads.Pick(p,(float)Math.Clamp(game.Span*.009,14,62),out _);
                Require(path!=null,"Select a road segment.");
                Session.RemoveRoad(path.Road.id);
                Require(Session.IsGuest||!Map.Roads.Roads.ContainsKey(path.Road.id),game.Message??"Segment in use.");
                r.status=game.Message??"Removed road";return;
            case "raise":case "lower":case "flatten":case "smooth":
                var mode=Enum.Parse<BrushMode>(action,true);
                float radius=(float)Math.Clamp(o.radius>0?o.radius:85,24,1600);
                float target=mode==BrushMode.Flatten&&o.kind=="target"?(float)o.value:Map.GroundHeight(p);
                float strength=mode==BrushMode.Flatten?.7f:mode==BrushMode.Smooth?.4f:.075f;
                try
                {
                    int steps=(int)Math.Ceiling(strength/.16f);
                    for(int i=0;i<steps;i++)
                        Session.Sculpt(new TerrainSession.Dab{x=p.X,z=p.Z,mode=mode,radius=radius,
                            strength=o.x2 is >0 and <=1?(float)o.x2:1,seconds=strength/steps,target=Math.Clamp(target,TerrainMap.MinHeight,TerrainMap.MaxHeight)});
                }
                finally {if(!o.dragging)Session.FinishSculpt();}
                r.status=$"{mode} | {radius:N0} m brush";return;
            case "water":
                float volume=(float)Math.Clamp(o.value>0?o.value:10000,1,WaterWorld.MaxPourVolume);
                if(Session.IsGuest)
                {
                    Require(Session.SimulationSpeed>0,"Ask the host to resume before adding water.");
                    Session.Pour(p,volume);
                }
                else game.Water.Pour(p.X,p.Z,volume);
                r.status=$"Released {volume:N0} cubic metres";return;
            default:throw new ArgumentException("Unknown county action.");
        }
    }

    FarmVertex[] ExpansionBoundary(string value)
    {
        var vertices=(value??"").Split(';',StringSplitOptions.TrimEntries);
        Require(vertices.Length is >=3 and <=64,"Draw a boundary with 3 to 64 corners.");
        var boundary=new FarmVertex[vertices.Length];
        for(int i=0;i<vertices.Length;i++)
        {
            var pair=vertices[i].Split(',',StringSplitOptions.TrimEntries);
            if(pair.Length!=2||!double.TryParse(pair[0],NumberStyles.Float,CultureInfo.InvariantCulture,out double x)||
               !double.TryParse(pair[1],NumberStyles.Float,CultureInfo.InvariantCulture,out double z))
                throw new ArgumentException($"Invalid boundary corner {i+1}.");
            boundary[i]=new FarmVertex(Point(x,z));
        }
        return boundary;
    }

    RoadRequest Road(Order o,MapPoint start,MapPoint end)
    {
        var terms=(o.kind??"").Split('-');
        if(!Enum.TryParse<RoadType>(terms[0],true,out var type)||!RoadProfile.Valid(type))type=RoadType.LocalStreet;
        var style=terms.Length>1&&Enum.TryParse<RoadStructure>(terms[1],true,out var parsed)&&Enum.IsDefined(parsed)
            ?parsed:RoadStructure.Auto;
        if(terms.Contains("parallel",StringComparer.OrdinalIgnoreCase))
        {
            var basis=Map.Roads.Pick(start,(float)Math.Clamp(game.Span*.009,14,62),out _);
            Require(basis!=null,"Choose a source road for the parallel route.");
            float side=basis.SideAt(end);
            float minimum=RoadNetwork.ParallelMinimum(basis.Profile,RoadProfile.For(type));
            float distance=o.spacing>0?(float)o.spacing:Math.Abs(side);
            Require(distance<=RoadNetwork.MaximumSpacing,"Parallel road spacing cannot exceed 220 m.");
            return new RoadRequest{type=type,parallelTo=basis.Road.id,structure=style==RoadStructure.Auto?RoadStructure.Surface:style,
                lift=(float)o.lift,offset=(side<0?-1:1)*Math.Max(minimum,distance)};
        }
        MapPoint? bend=null;
        if(terms.Contains("bend",StringComparer.OrdinalIgnoreCase))bend=Point(o.value,o.radius);
        else if(terms.Contains("curve",StringComparer.OrdinalIgnoreCase))
        {
            double dx=end.X-start.X,dz=end.Z-start.Z,length=Math.Sqrt(dx*dx+dz*dz);
            Require(length>8,"Choose a longer curve.");
            double offset=o.value==0?length*.25:o.value;
            bend=Point((start.X+end.X)*.5-dz*offset/length,(start.Z+end.Z)*.5+dx*offset/length);
        }
        var request=RoadRequest.Between(start,end,bend,fromRoadEnd:o.continuation,type:type);
        request.structure=style;
        var lift=o.lift>0?o.lift:o.value;
        request.lift=style switch {
            RoadStructure.Bridge=>lift>0?(float)Math.Clamp(lift,3,RoadNetwork.MaxLift):9,
            RoadStructure.Tunnel=>lift>0?(float)Math.Clamp(lift,8,RoadNetwork.MaxLift):11,
            _=>0
        };
        return request;
    }
}
