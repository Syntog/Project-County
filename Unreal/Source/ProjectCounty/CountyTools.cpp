#include "CountyGame.h"
#include "GameFramework/PlayerController.h"
#include "Engine/GameViewportClient.h"
#include "HAL/PlatformProcess.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"
#include "ImageUtils.h"
#include "ImageCore.h"

namespace
{
    const FLinearColor Accent(.91f,.56f,.16f,1);
    const FLinearColor Soft(.51f,.702f,.652f,1);

    FString Reports(bool bTesting)
    {
        return FPaths::ConvertRelativePathToFull(FPaths::ProjectSavedDir()/
            (bTesting?TEXT("TestCounties"):TEXT("Counties"))/TEXT("Reports"));
    }

    bool JoinImages(const FString& Folder)
    {
        FImage Pair;
        for(int32 I=0;I<2;++I)
        {
            FImage Source;
            if(!FImageUtils::LoadImage(*(Folder/(I?TEXT("screenshot.png"):TEXT("diagnostic.png"))),Source))return false;
            Source.ChangeFormat(ERawImageFormat::BGRA8,EGammaSpace::sRGB);
            if(!I)Pair.Init(Source.SizeX*2,Source.SizeY,ERawImageFormat::BGRA8,EGammaSpace::sRGB);
            if(Pair.SizeX!=Source.SizeX*2||Pair.SizeY!=Source.SizeY)return false;
            const int64 Stride=int64(Source.SizeX)*4;
            for(int32 Y=0;Y<Source.SizeY;++Y)
                FMemory::Memcpy(Pair.RawData.GetData()+(2*Y+I)*Stride,Source.RawData.GetData()+Y*Stride,Stride);
        }
        return FImageUtils::SaveImageByExtension(*(Folder/TEXT("Comparison.png")),Pair);
    }
}

void ACountyHUD::DrawMeasure()
{
    const bool Area=Tool==TEXT("area");
    if((!Area&&Tool!=TEXT("measure")) || (!bMeasured && (!bFirst||!bMapHit)))return;
    auto* PC=GetOwningPlayerController();
    const auto A=bMeasured?MeasureStart:First;
    const auto B=bMeasured?MeasureEnd:Point;
    auto Segment=[this,PC](FVector2D From,FVector2D To)
    {
        FVector2D P,Q;
        if(PC->ProjectWorldLocationToScreen(GamePosition(From,2.),P)&&PC->ProjectWorldLocationToScreen(GamePosition(To,2.),Q))
        {
            DrawLine(P.X,P.Y,Q.X,Q.Y,FLinearColor::Black,5*Unit);
            DrawLine(P.X,P.Y,Q.X,Q.Y,Accent,2*Unit);
        }
    };
    if(Area)
    {
        const FVector2D C(A.X,B.Y),D(B.X,A.Y);
        Segment(A,C);Segment(C,B);Segment(B,D);Segment(D,A);
    }
    else Segment(A,B);
    FVector2D End;
    if(!PC->ProjectWorldLocationToScreen(GamePosition(B,2.),End))return;
    const float X=FMath::Clamp(float(End.X/Unit)+11.f,bInspector?295.f:10.f,ScreenW-540.f);
    const float Y=FMath::Clamp(float(End.Y/Unit)+11.f,84.f,ScreenH-180.f);
    const auto Delta=B-A;
    const double Run=Delta.Size();
    const double Rise=Landscape.Height(B.X,B.Y)-Landscape.Height(A.X,A.Y);
    const double Feet=FMath::Abs(Delta.X)/.3048,Depth=FMath::Abs(Delta.Y)/.3048;
    const double Acres=Feet*Depth/43560.;
    const double Bearing=FMath::Fmod(360.+FMath::RadiansToDegrees(FMath::Atan2(Delta.X,Delta.Y)),360.);
    FString Readout=Area?FString::Printf(TEXT("%.2f ac     %.0f x %.0f ft"),Acres,Feet,Depth):
        FString::Printf(TEXT("%.0f ft     %.3f mi     %.1f deg"),Run/.3048,Run/1609.344,Bearing);
    FString Secondary=Area?FString::Printf(TEXT("%.0f sq ft    Perimeter %.0f ft"),Feet*Depth,2.*(Feet+Depth)):
        FString::Printf(TEXT("Elevation %+.1f ft     Grade %+.1f%%"),Rise/.3048,Run>0?100.*Rise/Run:0.);
    if(Area && Acres>=640.)Readout+=FString::Printf(TEXT("    %.2f sq mi"),Acres/640.);
    Box(X,Y,318,56,FLinearColor::FromSRGBColor(FColor(28,31,36,250)));
    Label(Readout,X+10,Y+8,14,Accent,298);
    Label(Secondary,X+10,Y+31,13,FLinearColor::White,298);
}

void ACountyHUD::DiagnosticTools()
{
    Label(TEXT("LOCAL REPORTS"),26,136,13,Accent);
    if(bReplay)
    {
        Label(TEXT("REPLAY"),26,167,18,Accent);
        Paragraph(Message,26,200,245,4);
        if(Button(TEXT("First"),26,275,120,32))Action(TEXT("step"),TEXT("start"));
        if(Button(TEXT("Last"),151,275,120,32))Action(TEXT("step"),TEXT("end"));
        if(Button(TEXT("Previous"),26,314,120,32))Action(TEXT("step"),TEXT(""),-1);
        if(Button(TEXT("Next"),151,314,120,32))Action(TEXT("step"));
        if(Button(TEXT("Return to live county"),26,369,245,34,true))Action(TEXT("live"));
        Paragraph(TEXT("Use the arrows to step through the recorded county. Esc returns to the paused game. Editing is locked during replay."),26,427,245,6);
        return;
    }
    if(Button(Editing==6?Note.Right(25)+TEXT("|"):Note.IsEmpty()?TEXT("Add a note..."):Note,26,169,245,32,Editing==6))Editing=Editing==6?0:6;
    if(Button(bIncludeWorld?TEXT("Include save    On"):TEXT("Include save    Off"),26,207,245,31,bIncludeWorld))bIncludeWorld=!bIncludeWorld;
    Paragraph(TEXT("Includes both screen views, timings and town data. Review visible names and notes before sharing. Nothing uploads."),26,248,245,4,12);
    if(Button(TEXT("Capture ZIP"),26,316,120,32,true))BeginCapture(false);
    if(Button(TEXT("Pair    F10"),151,316,120,32))BeginCapture(true);
    if(Button(TEXT("Open reports folder"),26,354,245,30))
    {
        const FString Path=Reports(bTest);
        if(IFileManager::Get().MakeDirectory(*Path,true))FPlatformProcess::ExploreFolder(*Path);
    }
    Label(TEXT("SIMULATION REPLAY"),26,407,13,Accent);
    if(County.Network.IsEmpty())
    {
        if(Button(bRecording?TEXT("Stop"):TEXT("Record"),26,433,120,32,bRecording))Action(bRecording?TEXT("stoprecord"):TEXT("record"));
        if(Button(TEXT("Review"),151,433,120,32))Action(TEXT("replay"));
        Paragraph(TEXT("Record keeps up to 180 recent views in memory. Starting again, switching counties or connecting clears the recording."),26,479,245,4,12);
    }
    else Paragraph(TEXT("Disconnect to record or review. Only the host can create a shared county report."),26,437,245,5);
}

void ACountyHUD::BeginCapture(bool bPair)
{
    if(CapturePhase || bReplay)return;
    if(!bPair && County.Network.StartsWith(TEXT("Guest")))
    {
        Message=TEXT("Ask the host to create the report.");bFail=true;return;
    }
    ReportId=FGuid::NewGuid().ToString(EGuidFormats::Digits);
    CaptureFolder=Reports(bTest)/ReportId;
    bPairOnly=bPair;
    Editing=0;
    CaptureStart=Elapsed;
    CapturePhase=1;
    bFail=false;
}

void ACountyHUD::UpdateCapture()
{
    auto Abort=[this](const TCHAR* Error)
    {
        Message=Error; bFail=true; CapturePhase=0;
        if(bTest)TestPhase=-1;
    };
    if(Elapsed-CaptureStart>30.){Abort(TEXT("Capture timed out. Try again when the county is idle."));return;}
    if(Link.IsBusy() || Queue.Num() || FScreenshotRequest::IsScreenshotRequested())return;
    const FString Hud=CaptureFolder/TEXT("diagnostic.png"), Scene=CaptureFolder/TEXT("screenshot.png");
    if(CapturePhase==1)
    {
        if(!IFileManager::Get().MakeDirectory(*CaptureFolder,true)){Abort(TEXT("Cannot create the reports folder."));return;}
        FScreenshotRequest::RequestScreenshot(Hud,false,false);
        CapturePhase=2;
        return;
    }
    if(CapturePhase==2)
    {
        if(!FPaths::FileExists(Hud))return;
        FScreenshotRequest::RequestScreenshot(Scene,false,false);
        CapturePhase=3;
        return;
    }
    if(!FPaths::FileExists(Scene))return;
    CapturePhase=0;
    if(bPairOnly)
    {
        if(!JoinImages(CaptureFolder)){Abort(TEXT("Capture size changed or image write failed. Original views retained."));return;}
        Message=TEXT("Comparison.png saved in Reports / ")+ReportId.Left(8)+TEXT("...  Open Tools to view.");
        return;
    }
    FString CSV=TEXT("sample,frame_ms\n");
    for(int32 I=0;I<FrameTimes.Num();++I)
        CSV+=FString::Printf(TEXT("%d,%.3f\n"),I,FrameTimes[(FrameIndex+I)%FrameTimes.Num()]);
    const FString Info=FString::Printf(TEXT("tool=%s\npanel=%d\nspeed=%d\nbrushStrength=%.2f\nlayout=%s\nresidents=%d\njobs=%d\n"),
        *Tool,Panel,Speed,BrushStrength,*Lab.Settings(),County.Population,County.Jobs);
    if(!FFileHelper::SaveStringToFile(CSV,*(CaptureFolder/TEXT("frames.csv")),FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM)
        || !FFileHelper::SaveStringToFile(Info,*(CaptureFolder/TEXT("workshop.txt")),FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM))
    {
        Abort(TEXT("Could not write the capture data."));return;
    }
    Action(TEXT("report"),ReportId,bIncludeWorld?1:0,Note);
}
