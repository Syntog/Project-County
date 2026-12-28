#include "CountyGame.h"
#include "Engine/GameViewportClient.h"
#include "Misc/CommandLine.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"

void ACountyHUD::TestSignal()
{
    const FString Dir=FPaths::ProjectSavedDir()/TEXT("CountyTests");
    auto Fail=[this](FString Reason){TestPhase=-1;Message=Reason;};
    auto Shot=[&](const TCHAR* Name)
    {
        FScreenshotRequest::RequestScreenshot(Dir/Name,false,false);
        TestWait=Elapsed+.55;
    };
    // -CountySignalTest -CountyPlacementTest exercises the placement panel on
    // a generated region. Map clicks use Action because tests disable picking.
    if(FParse::Param(FCommandLine::Get(),TEXT("CountyPlacementTest")))
    {
        auto Click=[&](double X,double Y){SignalClick=FVector2D(X,Y);TestWait=Elapsed+.25;};
        auto Category=[&](int32 Index)
        {
            const float Step=FMath::Min(121.f,(ScreenW-24.f)/8);
            Click(ScreenW-16-Step*(7.5-Index),66);
        };
        auto RefreshLayers=[&](const TCHAR* Expected)
        {
            if(!bView||Layers.Encode()!=Expected)
            {Fail(TEXT("Overlay checkbox did not update. Expected ")+FString(Expected)+TEXT(", got ")+Layers.Encode());return false;}
            // Automatic ticks and camera refresh are disabled for test runs.
            // Submit the same view request as Pump after the UI toggles a row.
            Action(TEXT("view"),Overlay);bView=false;TestWait=Elapsed+.65;return true;
        };
        auto Tinted=[&](){return County.Analysis.ContainsByPredicate([](int32 Pixel){return Pixel!=0;});};
        switch(TestPhase)
        {
        case 0:
            IFileManager::Get().MakeDirectory(*Dir,true);
            Action(TEXT("new"),TEXT("PL"));
            Queue.Last().Seed=TEXT("PCW21-PL-360183-50-50-50-50");break;
        case 1:case 8:
            if(TestPhase==1&&County.Towns){Fail(TEXT("A new region already contains active cities."));return;}
            if(TestPhase==8&&(County.Towns!=1||County.Population!=0))
            {Fail(TEXT("Zero-household city had unexpected population."));return;}
            OpenDirectory(TEXT("seats"));TestWait=Elapsed+.3;break;
        case 2:case 9:
            if(Directory.bDirty||Directory.bPending)return;
            if(Directory.Rows.Num()<2){Fail(TEXT("No sites available."));return;}
            OpenDirectory(Directory.Rows[TestPhase==2?0:1].Other);TestWait=Elapsed+.3;break;
        case 3:case 10:
            if(Directory.bDirty||Directory.bPending)return;
            if(Directory.bDeveloped||Directory.Layer!=TEXT("city")||!Directory.HouseholdGoal.IsEmpty())
            {Fail(TEXT("Undeveloped site offered a target."));return;}
            Centre=Point=Directory.Target;Span=1700;Tilt=68;
            Directory.bOpen=false;ChooseTray(3);Action(TEXT("view"));break;
        case 4:case 11:
            Click(FMath::Min((ScreenW-918)*.5f,ScreenW-16-MiniWidth()-35-6-918)+186,ScreenH-73);break;
        case 5:case 12:
            if(Tool!=TEXT("town")||PlacementGoal!=TEXT("0")){Fail(TEXT("Placement did not default to zero."));return;}
            Click(190,109);break;
        case 6:case 13:
            if(PlacementGoal!=TEXT("1000")){Fail(TEXT("Target preset did not apply."));return;}
            Click(TestPhase==6?146:78,109);break;
        case 7:
            if(PlacementGoal!=TEXT("0")){Fail(TEXT("Zero preset did not apply."));return;}
            Action(TEXT("town"));break;
        case 14:
            if(!bEditingHomes){Fail(TEXT("Could not select an exact target."));return;}
            PlacementGoal=TEXT("31");bEditingHomes=false;Shot(TEXT("CityPlacement.png"));break;
        case 15:Speed=3;Action(TEXT("town"));break;
        case 16:
            if(Speed!=3||County.Towns!=2||County.Population!=0||County.Seconds!=0)
            {Fail(FString::Printf(TEXT("Unexpected city placement. Speed %d, %d towns, %d residents, %.1f seconds. "),
                Speed,County.Towns,County.Population,County.Seconds)+County.Status);return;}
            ChooseTray(-1);Shot(TEXT("CityPlaced.png"));break;
        case 17:
            Speed=0;TicksDue=0;OpenDirectory(TEXT("town"));TestWait=Elapsed+.3;break;
        case 18:
            if(Directory.bDirty||Directory.bPending)return;
            if(!Directory.bDeveloped||Directory.Stats.FindRef(TEXT("householdTarget"))!=TEXT("31"))
            {Fail(TEXT("Placed city did not retain its target."));return;}
            Directory.bOpen=false;bView=false;Action(TEXT("view"),Overlay);TestWait=Elapsed+.65;break;
        case 19:
            if(Tinted()||Layers.Count()){Fail(TEXT("Unexpected overlay at start."));return;}
            Shot(TEXT("OverlayOff.png"));break;
        case 20:Click(ScreenW-170,18);break;
        case 21:
            if(!Layers.bOpen){Fail(TEXT("Overlays menu did not open."));return;}
            Category(2);break;
        case 22:case 25:
            if(Layers.Category!=2){Fail(TEXT("Boundaries menu did not open."));return;}
            Click(ScreenW-37,228);break;
        case 23:if(!RefreshLayers(TEXT("ownership")))return;break;
        case 24:
            if(!Tinted()){Fail(TEXT("Missing land ownership colors."));return;}
            Shot(TEXT("OwnershipOn.png"));break;
        case 26:case 32:case 38:if(!RefreshLayers(TEXT("")))return;break;
        case 27:
            if(Tinted()){Fail(TEXT("Land ownership colors remained after deselection."));return;}
            Category(4);break;
        case 28:case 31:
            if(Layers.Category!=4){Fail(TEXT("Terrain menu did not open."));return;}
            Click(ScreenW-37,168);break;
        case 29:if(!RefreshLayers(TEXT("fertility")))return;break;
        case 30:
            if(!Tinted()){Fail(TEXT("Missing fertility colors."));return;}
            Shot(TEXT("FertilityOn.png"));break;
        case 33:
            if(Tinted()){Fail(TEXT("Fertility colors remained after deselection."));return;}
            Category(0);break;
        case 34:case 37:
            if(Layers.Category!=0){Fail(TEXT("Roads menu did not open."));return;}
            Click(ScreenW-37,138);break;
        case 35:if(!RefreshLayers(TEXT("roadnet")))return;break;
        case 36:
            if(!County.Shapes.ContainsByPredicate([](const FCountyShape& S){return S.Type==TEXT("stroke");}))
            {Fail(TEXT("Missing road network strokes."));return;}
            Shot(TEXT("RoadNetworkOn.png"));break;
        case 39:
            if(Speed||County.Seconds!=0||County.Population||Tinted()||
                County.Shapes.ContainsByPredicate([](const FCountyShape& S){return S.Type==TEXT("stroke");}))
            {Fail(TEXT("Paused overlay changes affected simulation or left geometry behind."));return;}
            Shot(TEXT("OverlayRestored.png"));break;
        case 40:
            Action(TEXT("tick"),TEXT(""),120.);break;
        case 41:
            if(County.Population<=0||County.Population>31*3||County.Seconds!=120.)
            {Fail(TEXT("The placed city did not develop on the simulation clock."));return;}
            Shot(TEXT("CityGrowing.png"));break;
        default:
            FFileHelper::SaveStringToFile(TEXT("PASS towns=2 residents=0 target=31 speed=3 seconds=0 overlays=3"),*(Dir/TEXT("placement.txt")));
            FPlatformMisc::RequestExit(false);return;
        }
        ++TestPhase;return;
    }
    switch(TestPhase)
    {
    case 0:
        IFileManager::Get().MakeDirectory(*Dir,true);
        for(auto Key:{TEXT("CedarCoastSkyline"),TEXT("ProjectCountyLogo"),TEXT("crest"),TEXT("surface6"),TEXT("layers")})
            if(!Art.Contains(Key)){Fail(FString(TEXT("No artwork for "))+Key);return;}
        if(!Art.Contains(TEXT("CountyWordmark"))){Fail(TEXT("Missing title."));return;}
        bTitle=true;Shot(TEXT("Title.png"));break;
    case 1:
        bTitle=false;ChooseTray(-1);Shot(TEXT("Dashboard.png"));break;
    case 2:ChooseTray(1);Shot(TEXT("Roads.png"));break;
    case 3:
        First=Centre+FVector2D(-300,160);Point=Centre+FVector2D(300,160);bFirst=true;
        Action(TEXT("roadguide"),RouteKind(),0,FString::FromInt(++GuideSequence));break;
    case 4:
        if(!Guide.Ok || Guide.Shapes.Num()<2 || Guide.Detail.IsEmpty()){Fail(TEXT("No road blueprint. ")+Guide.Status);return;}
        ChooseTray(0);Select(TEXT("flatten"));Shot(TEXT("TerrainTray.png"));break;
    case 5:ChooseTray(2);Shot(TEXT("Water.png"));break;
    case 6:ChooseTray(3);Select(TEXT("countryhome"),TEXT("Deep"));Shot(TEXT("Cities.png"));break;
    case 7:
        if(!bTray||Tray!=4){ChooseTray(4);TestWait=Elapsed+.35;return;}
        if(!Sidebar.Error.IsEmpty()){Fail(Sidebar.Error);return;}
        if(Sidebar.Current.IsEmpty())return;
        Shot(TEXT("Farms.png"));break;
    case 8:ChooseTray(5);Shot(TEXT("Measure.png"));break;
    case 9:ChooseTray(-1);Layers.Decode(TEXT("arterials,widening"));Layers.Category=7;Layers.bOpen=true;
        Action(TEXT("view"));break;
    case 10:
        if(Layers.Count()!=2 || !County.NaturalView || !Landscape.HasDetailedGround())
            {Fail(TEXT("Line overlays replaced the terrain."));return;}
        Shot(TEXT("Overlays.png"));break;
    case 11:
        Layers.bOpen=false;Action(TEXT("save"),TEXT(""),0,TEXT("Signal County"));break;
    case 12:
        if(County.Saves.IsEmpty()||County.SaveDetails.Num()!=County.Saves.Num()){Fail(TEXT("Save metadata missing."));return;}
        OpenSaves(false);break;
    case 13:Shot(TEXT("Saves.png"));break;
    case 14:
        CloseModal();Layers.Reset();Action(TEXT("load"),TEXT(""),0,TEXT("Signal County"));break;
    case 15:
        if(Layers.Count()!=2){Fail(TEXT("Saved overlay selection lost."));return;}
        if(County.MapTitle!=TEXT("Cedar Works")){Fail(TEXT("Starter name lost on reload."));return;}
        Layers.Reset();Action(TEXT("view"));OpenDirectory(TEXT("cities"));TestWait=Elapsed+.4;break;
    case 16:
        if(Directory.bDirty||Directory.bPending)return;
        if(!Directory.Error.IsEmpty() || Directory.Rows.IsEmpty()){Fail(TEXT("No city directory. ")+Directory.Error);return;}
        Shot(TEXT("Directory.png"));break;
    case 17:
        Directory.bOpen=false;SignalClick=FVector2D(ScreenW-24,18);TestWait=Elapsed+.2;break;
    case 18:
        if(!bMenu){Fail(TEXT("Menu button did not open."));return;}
        Shot(TEXT("Menu.png"));break;
    case 19:
        SignalClick=FVector2D(ScreenW-120,102);TestWait=Elapsed+.65;break;
    case 20:
        if(!Setup.bOpen){Fail(TEXT("New world button did not open."));return;}
        if(!Setup.Error.IsEmpty()){Fail(Setup.Error);return;}
        if(!Setup.Current.IsValid())return;
        Shot(TEXT("Setup.png"));break;
    case 21:
        Setup.Close();CloseModal();ChooseTray(-1);
        SignalClick=FVector2D(ScreenW*.5-250,ScreenH-34);TestWait=Elapsed+.18;break;
    case 22:case 23:case 24:case 25:case 26:case 27:
    {
        int32 Index=TestPhase-22;
        if(!bTray || Tray!=Index){Fail(FString::Printf(TEXT("Toolbar click %d failed."),Index));return;}
        SignalClick=FVector2D(ScreenW*.5-250+100*FMath::Min(Index+1,5),ScreenH-34);
        TestWait=Elapsed+.18;break;
    }
    case 28:
        if(bTray || Tool!=TEXT("inspect")){Fail(TEXT("Re-click did not release measurement."));return;}
        break;
    case 29:OpenDirectory(TEXT("government"));TestWait=Elapsed+.4;break;
    case 30:
        if(Directory.bDirty||Directory.bPending)return;
        if(!Directory.bGovernment || !Directory.Error.IsEmpty() || Directory.Rows.IsEmpty())
        {Fail(TEXT("No government directory. ")+Directory.Error);return;}
        Shot(TEXT("GovernmentPanel.png"));break;
    case 31:Directory.bOpen=false;ChooseTray(3);TestWait=Elapsed+.4;break;
    case 32:
        if(!Sidebar.Error.IsEmpty()){Fail(Sidebar.Error);return;}
        if(Sidebar.Current.IsEmpty())return;
        Shot(TEXT("CityPanel.png"));break;
    case 33:ChooseTray(-1);SignalClick=FVector2D(ScreenW-72,18);TestWait=Elapsed+.3;break;
    case 34:
        if(!bNetworkOpen){Fail(TEXT("Network button did not open."));return;}
        Shot(TEXT("Network.png"));break;
    case 35:bNetworkOpen=false;bMenu=bQuality=true;Shot(TEXT("Quality.png"));break;
    case 36:OpenReportOptions();Shot(TEXT("ReportOptions.png"));break;
    case 37:
        bReportOpen=bMenu=bQuality=false;
        OpenDirectory(TEXT("cities"));TestWait=Elapsed+.3;break;
    case 38:
        if(Directory.bDirty||Directory.bPending)return;
        if(Directory.Rows.IsEmpty()){Fail(TEXT("No settlement to select."));return;}
        SignalClick=FVector2D(ScreenW*.5+30,ScreenH*.5-80);TestWait=Elapsed+.3;break;
    case 39:
        if(Directory.bDirty||Directory.bPending)return;
        if(Directory.Layer!=TEXT("city")||Directory.HouseholdGoal.IsEmpty()){Fail(TEXT("No city target."));return;}
        SignalClick=FVector2D(ScreenW*.5+148,ScreenH*.5+144);TestWait=Elapsed+.3;break;
    case 40:
        if(Directory.HouseholdGoal!=TEXT("1000")){Fail(TEXT("Household preset failed."));return;}
        SignalClick=FVector2D(ScreenW*.5+388,ScreenH*.5+144);TestWait=Elapsed+.3;break;
    case 41:
        if(Directory.bApplyingGoal||Directory.bDirty||Directory.bPending)return;
        if(Directory.Stats.FindRef(TEXT("householdTarget"))!=TEXT("1000"))
        {Fail(TEXT("Target not applied. ")+Directory.GoalStatus);return;}
        Shot(TEXT("HouseholdTarget.png"));break;
    default:
        FFileHelper::SaveStringToFile(FString::Printf(TEXT("PASS roads=%d farms=%d shapes=%d"),
            County.Roads,County.Farms,County.Shapes.Num()),*(Dir/TEXT("signal.txt")));
        FPlatformMisc::RequestExit(false);return;
    }
    ++TestPhase;
}
