#include "CountyGame.h"
#include "Engine/GameViewportClient.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"

void ACountyHUD::TestTools()
{
    const FString Dir=FPaths::ProjectSavedDir()/TEXT("CountyTests");
    auto Capture=[&](const TCHAR* File)
    {
        FScreenshotRequest::RequestScreenshot(Dir/File,false,false);
        TestWait=Elapsed+.6;
    };
    auto Fail=[this](const TCHAR* Error){TestPhase=-1;Message=Error;};
    switch(TestPhase++)
    {
    case 0:
        IFileManager::Get().MakeDirectory(*Dir,true);
        ImportedRoads=County.Roads;
        Action(TEXT("record"));break;
    case 1:case 2:case 3:case 4:
    {
        const FVector2D Corners[]={{-250,-490},{250,-490},{250,-300},{-250,-300}};
        First=Centre+Corners[TestPhase-2]; Point=Centre+Corners[(TestPhase-1)%4];
        bFirst=true;Action(TEXT("road"),TEXT("5"));bFirst=false;break;
    }
    case 5:
        if(County.Roads!=ImportedRoads+4){Fail(TEXT("Missing roads around parcel."));break;}
        SwitchPanel(9);Centre.Y-=395; Span=2300; Tilt=78; Point=Centre;LabPick();break;
    case 6:
        if(!County.Detail.Contains(TEXT("lots"))){Fail(TEXT("No lot preview."));break;}
        Capture(TEXT("BlockLab.png"));break;
    case 7:
        if(!Lab.Current.Save(1)){Fail(TEXT("Layout save failed."));break;}
        Lab.Current.Seed=821;
        if(!Lab.Current.Load(1) || Lab.Current.Seed==821){Fail(TEXT("Layout load failed."));break;}
        if(Lab.Current.ReadPreset(TEXT("{}")) || !Lab.Current.ReadPreset(Lab.Current.PresetJson()))
        {Fail(TEXT("Invalid preset validation or export."));break;}
        Lab.Tab=1;Capture(TEXT("Frontage.png"));break;
    case 8:
        SwitchPanel(0);bInspector=true;Centre=Origin;Span=InitialSpan;Tilt=54;Overlay=TEXT("housing");SurveyPage=1;Point=Centre;Action(TEXT("inspect"));break;
    case 9:
        if(!Sidebar.Error.IsEmpty()){Fail(*Sidebar.Error);break;}
        if(Sidebar.Current!=TEXT("land")){--TestPhase;return;}
        Capture(TEXT("Housing.png"));break;
    case 10:
        Overlay.Reset();SurveyPage=2;Layers.Decode(TEXT("arterials,widening"));Layers.Category=7;Layers.bOpen=true;
        Point=Centre;Action(TEXT("inspect"));break;
    case 11:
        if(!Sidebar.Error.IsEmpty()){Fail(*Sidebar.Error);break;}
        if(Sidebar.Current!=TEXT("address")){--TestPhase;return;}
        Capture(TEXT("Government.png"));break;
    case 12:
        Layers.Reset();ChooseTray(5);Select(TEXT("area"));bMeasured=true;
        MeasureStart=First=Centre-FVector2D(120,70); MeasureEnd=Point=Centre+FVector2D(140,80);
        bFirst=true;Action(TEXT("area"));bFirst=false;break;
    case 13:
        if(!County.Detail.Contains(TEXT("acres"))){Fail(TEXT("Area reading missing."));break;}
        Capture(TEXT("Survey.png"));break;
    case 14: ChooseTray(-1);SwitchPanel(10);Action(TEXT("stoprecord"));break;
    case 15: Action(TEXT("replay"));break;
    case 16:
        if(!bReplay || County.Roads!=ImportedRoads || Centre!=Origin || Span!=InitialSpan)
            {Fail(TEXT("Replay did not rewind to the original camera."));break;}
        Capture(TEXT("Replay.png"));break;
    case 17: Action(TEXT("step"),TEXT("end"));break;
    case 18:
        if(County.Roads!=ImportedRoads+4){Fail(TEXT("Lost recorded road changes."));break;}
        Action(TEXT("live"));break;
    case 19:
        if(bReplay || County.Roads!=ImportedRoads+4){Fail(TEXT("Live county changed."));break;}
        Note=TEXT("Workshop test");bIncludeWorld=true;BeginCapture(false);break;
    case 20:
        if(!FPaths::FileExists(CaptureFolder/TEXT("CountyReport.zip"))){Fail(TEXT("Missing ZIP report."));break;}
        BeginCapture(true);break;
    default:
    {
        if(!FPaths::FileExists(CaptureFolder/TEXT("Comparison.png"))){Fail(TEXT("Missing paired capture."));break;}
        FString Samples;
        if(!FFileHelper::LoadFileToString(Samples,*(CaptureFolder/TEXT("frames.csv"))) ||
            !Samples.StartsWith(TEXT("sample,frame_ms,wall_ms,")) || !Samples.Contains(TEXT("\n0,")))
            {Fail(TEXT("Missing frame history for F10."));break;}
        FFileHelper::SaveStringToFile(FString::Printf(TEXT("PASS roads=%d farms=%d shapes=%d"),County.Roads,County.Farms,County.Shapes.Num()),*(Dir/TEXT("workshop.txt")));
        FPlatformMisc::RequestExit(false);break;
    }
    }
}
