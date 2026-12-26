#include "CountyGame.h"
#include "Engine/Canvas.h"
#include "CanvasItem.h"
#include "GlobalRenderResources.h"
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
    constexpr int32 N=8;
    FVector2D Grid[N+1][N+1];
    bool Seen[N+1][N+1]={};
    TArray<FCanvasUVTri> Fill;
    const auto GoldInk=FLinearColor::FromSRGBColor(FColor(255,190,64));
    const auto Border=FLinearColor::FromSRGBColor(FColor(25,26,30));
    const auto MutedInk=FLinearColor::FromSRGBColor(FColor(185,194,204));
    auto Triangle=[&](FVector2D P,FVector2D Q,FVector2D R)
    {
        auto& Tri=Fill.AddDefaulted_GetRef();
        Tri.V0_Pos=P;Tri.V1_Pos=Q;Tri.V2_Pos=R;
        Tri.V0_Color=Tri.V1_Color=Tri.V2_Color=GoldInk.CopyWithNewOpacity(.18f);
    };
    for(int32 I=0;I<=N;++I)
        for(int32 J=0;J<=N;++J)
        {
            if(!Area && I!=J)continue;
            const FVector2D Site(A.X+(B.X-A.X)*I/N,A.Y+(B.Y-A.Y)*J/N);
            Seen[I][J]=PC->ProjectWorldLocationToScreen(GamePosition(Site,2.),Grid[I][J]);
            if(Area && I && J && Seen[I][J] && Seen[I-1][J-1] && Seen[I-1][J] && Seen[I][J-1])
            {
                Triangle(Grid[I-1][J-1],Grid[I][J-1],Grid[I][J]);
                Triangle(Grid[I-1][J-1],Grid[I][J],Grid[I-1][J]);
            }
        }
    if(!Fill.IsEmpty())
    {
        FCanvasTriangleItem Tint(Fill,GWhiteTexture);
        Tint.BlendMode=SE_BLEND_Translucent;
        Canvas->DrawItem(Tint);
    }
    auto Edge=[&](int32 I,int32 J,int32 U,int32 V)
    {
        if(!Seen[I][J]||!Seen[U][V])return;
        const auto P=Grid[I][J],Q=Grid[U][V];
        DrawLine(P.X,P.Y,Q.X,Q.Y,Border,4*Unit);
        DrawLine(P.X,P.Y,Q.X,Q.Y,GoldInk,2*Unit);
    };
    auto Pin=[&](int32 I,int32 J,float Radius)
    {
        if(!Seen[I][J])return;
        const auto P=Grid[I][J];
        for(int32 K=2;K>=0;K-=2)
        {
            const float R=(Radius+K)*Unit;
            for(float DY=-R;DY<=R;DY++)
            {
                const float DX=FMath::Sqrt(FMath::Max(0.f,R*R-DY*DY));
                DrawRect(K?Border:GoldInk,P.X-DX,P.Y+DY,2*DX,1.2f);
            }
        }
    };
    for(int32 I=1;I<=N;++I)
    {
        if(!Area){Edge(I-1,I-1,I,I);continue;}
        Edge(I-1,0,I,0);Edge(I-1,N,I,N);Edge(0,I-1,0,I);Edge(N,I-1,N,I);
    }
    if(Area){Pin(N,0,4);Pin(0,N,4);}
    Pin(0,0,7);Pin(N,N,7);
    if(!Seen[N][N])return;
    const FVector2D End=Grid[N][N]/Unit;
    const FVector2D Delta=B-A;
    const double Run=Delta.Size(),Miles=Run/1609.344;
    const double Rise=Landscape.Height(B.X,B.Y)-Landscape.Height(A.X,A.Y);
    const double Feet=FMath::Abs(Delta.X)/.3048,Depth=FMath::Abs(Delta.Y)/.3048;
    const double Acres=Feet*Depth/43560.;
    auto Number=[](double V,int32 Places)
    {
        FNumberFormattingOptions Options;
        Options.SetMinimumFractionalDigits(Places).SetMaximumFractionalDigits(Places);
        return FText::AsNumber(V,&Options).ToString();
    };
    auto Length=[&](double V){return Number(V,V<1000?1:0);};
    FString Title,Mode,Values[3];
    const TCHAR* Labels[]={Area?TEXT("E\u2013W \u00d7 N\u2013S"):TEXT("Length"),Area?TEXT("Area"):TEXT("Bearing"),
        Area?TEXT("Perimeter"):TEXT("Rise / grade")};
    if(Area)
    {
        Title=Acres>0&&Acres<.001?FString(TEXT("<0.001 acres")):Number(Acres,Acres<1?3:2)+TEXT(" acres");
        Mode=Acres>=640?Number(Acres/640,2)+TEXT(" sq mi"):FString(TEXT("AREA"));
        Values[0]=Length(Feet)+TEXT(" \u00d7 ")+Length(Depth)+TEXT(" ft");
        Values[1]=Number(Feet*Depth,0)+TEXT(" sq ft");
        Values[2]=Length(2.*(Feet+Depth))+TEXT(" ft");
    }
    else
    {
        const double Bearing=FMath::Fmod(360.+FMath::RadiansToDegrees(FMath::Atan2(Delta.X,Delta.Y)),360.);
        static const TCHAR* const Directions[]={TEXT("N"),TEXT("NNE"),TEXT("NE"),TEXT("ENE"),TEXT("E"),TEXT("ESE"),TEXT("SE"),TEXT("SSE"),
            TEXT("S"),TEXT("SSW"),TEXT("SW"),TEXT("WSW"),TEXT("W"),TEXT("WNW"),TEXT("NW"),TEXT("NNW")};
        Title=Miles>0&&Miles<.0001?FString(TEXT("<0.0001 mi")):Number(Miles,Miles<.1?4:3)+TEXT(" mi");
        Mode=TEXT("DISTANCE");
        Values[0]=Length(Run/.3048)+TEXT(" ft");
        Values[1]=Run>0?FString::Printf(TEXT("%s  %03d\u00b0"),Directions[int32(Bearing/22.5+.5)%16],int32(FMath::RoundToInt(Bearing)%360)):TEXT("\u2014");
        Values[2]=Run<.3048?TEXT("\u2014"):FString::Printf(TEXT("%+.1f ft  \u00b7  %+.1f%%"),Rise/.3048,100.*Rise/Run);
    }
    const bool Over=bOver;
    float Width=FMath::Max(226.f,TextWidth(Title,21,true)+TextWidth(Mode,12,true)+40);
    for(const auto& Text:Values)Width=FMath::Max(Width,108+TextWidth(Text,14));
    const float Right=ScreenW-16-(Layers.bOpen?350:MiniWidth()+40);
    const float Bottom=TrayTop()-42;
    const float X=FMath::Clamp(float(End.X+Width+20>Right?End.X-Width-18:End.X+18),bInspector?325.f:12.f,Right-Width);
    const float Y=FMath::Clamp(float(End.Y-53),Layers.bOpen?95.f:52.f,Bottom-106);
    FrameBox(X,Y,Width,106);Box(X,Y,3,106,GoldInk);
    Label(Title,X+14,Y+7,21,GoldInk,Width-20,true);
    Label(Mode,X+Width-12-TextWidth(Mode,12,true),Y+13,12,MutedInk,Width-20,true);
    Box(X+14,Y+37,Width-26,1,MutedInk.CopyWithNewOpacity(.3f));
    for(int32 I=0;I<3;++I)
    {
        Label(Labels[I],X+14,Y+43+20*I,13,MutedInk);
        Label(Values[I],X+Width-12-TextWidth(Values[I],14),Y+42+20*I,14,FLinearColor::White);
    }
    if(Area)
    {
        FBox2D Readout(FVector2D(X,Y),FVector2D(X+Width,Y+106)),Other(ForceInit);
        auto Tag=[&](int32 I,int32 J,double Value)
        {
            if(!Seen[0][0]||!Seen[I][J]||!Seen[I/2][J/2])return;
            const FString Caption=Length(Value)+TEXT(" ft");
            const float W=TextWidth(Caption,13,true)+16;
            const FVector2D Mid=Grid[I/2][J/2]/Unit;
            const FBox2D Rect(Mid-FVector2D(W/2,11),Mid+FVector2D(W/2,11));
            if(FVector2D::Distance(Grid[0][0],Grid[I][J])<(W+36)*Unit||Readout.Intersect(Rect)||
                (Other.bIsValid&&Other.Intersect(Rect))||Rect.Min.X<12||Rect.Max.X>Right||Rect.Min.Y<52||Rect.Max.Y>Bottom)return;
            FrameBox(Rect.Min.X,Rect.Min.Y,W,22);
            Label(Caption,Rect.Min.X+8,Rect.Min.Y+3,13,GoldInk,W-14,true);
            Other=Rect;
        };
        Tag(N,0,Feet);Tag(0,N,Depth);
    }
    bOver=Over;
}

void ACountyHUD::OpenReportOptions()
{
    if(CapturePhase||bReplay)return;
    if(bStroke){bStroke=false;Action(TEXT("finishbrush"));}
    bMenu=bDebug=bIncludeWorld=false;
    bReportOpen=true;Note.Reset();Editing=6;
}

void ACountyHUD::ReportOptions()
{
    const float X=(ScreenW-456)*.5f+18,Y=(ScreenH-310)*.5f;
    const auto GoldInk=FLinearColor::FromSRGBColor(FColor(255,190,64));
    const auto MutedInk=FLinearColor::FromSRGBColor(FColor(185,194,204));
    bOver=true;
    Box(0,0,ScreenW,ScreenH,FLinearColor(0,0,0,.43f));
    FrameBox(X-18,Y,456,310);
    Label(TEXT("DEBUG REPORT"),X,Y+13,15,GoldInk,315,true);
    Box(X,Y+44,420,1,FLinearColor::FromSRGBColor(FColor(68,73,80)));
    Label(TEXT("What happened?   (optional)"),X,Y+57,14,FLinearColor::White);
    Box(X,Y+84,420,95,Editing==6?GoldInk:MutedInk);
    Box(X+1,Y+85,418,93,FLinearColor::FromSRGBColor(FColor(38,42,49)));
    if(Hover(X,Y+84,420,95)&&bClick){Editing=6;bClick=false;}
    // Keep the caret in view when the note exceeds the four visible lines.
    FString Input=Note+(Editing==6?TEXT("|"):TEXT(""));
    TArray<FString> Rows;
    while(!Input.IsEmpty())
    {
        int32 End=FMath::Min(Input.Len(),112);
        while(End>1 && TextWidth(Input.Left(End),14)>401)--End;
        if(End<Input.Len())
        {
            const int32 Space=Input.Left(End).Find(TEXT(" "),ESearchCase::CaseSensitive,ESearchDir::FromEnd);
            if(Space>0)End=Space+1;
        }
        Rows.Add(Input.Left(End));Input.RightChopInline(End);
    }
    const int32 Start=FMath::Max(Rows.Num()-4,0);
    for(int32 I=Start;I<Rows.Num();++I)Label(Rows[I],X+9,Y+92+19*(I-Start),14,FLinearColor::White,402);
    if(Hover(X,Y+187,420,30)&&bClick){bIncludeWorld=!bIncludeWorld;bClick=false;}
    Box(X,Y+194,16,16,bIncludeWorld?GoldInk:MutedInk);
    Box(X+1,Y+195,14,14,bIncludeWorld?GoldInk:FLinearColor::Black);
    if(bIncludeWorld)Icon(TEXT("check"),X+1,Y+195,14,FLinearColor::Black);
    Label(TEXT("Include current map snapshot"),X+25,Y+194,14,FLinearColor::White);
    Label(TEXT("The report stays on this computer."),X,Y+224,13,MutedInk);
    if(Segment(TEXT(""),TEXT("close"),X+392,Y+7,30,30)||Button(TEXT("Cancel"),X+174,Y+259,101,33))
    {bReportOpen=false;Editing=0;return;}
    if(Button(TEXT("Save report"),X+284,Y+259,136,33,true))
    {bReportOpen=false;Editing=0;BeginCapture(false);}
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
    if(Button(TEXT("Report options   Shift+F9"),26,169,245,32,true))OpenReportOptions();
    Paragraph(TEXT("Both captures include frame timings. A ZIP also includes town data. Review names, notes and map data before sharing."),26,222,245,5,13);
    if(Button(TEXT("Capture ZIP"),26,316,120,32,true)){Note.Reset();bIncludeWorld=false;BeginCapture(false);}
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
        Message=TEXT("Ask the host to create the report.");ShowUntil=Elapsed+4;bFail=true;return;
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
    // Include the lead-up to F9 and F10. Preserve the two original columns.
    // Worker intervals are reported on the reply tick and overlap other frames.
    FString CSV=TEXT("sample,frame_ms,wall_ms,pump_ms,decode_ms,prepare_ms,apply_ms,partition_ms,reply_ms,")
        TEXT("requested_m,visible_m,tile_m,grid,shapes,proxies,layers,reading,preparing,rebuilt,natural\n");
    int32 FirstSample=FrameTimes.Num();
    double Duration=0.;
    while(FirstSample>0 && Duration<60000.)
    {
        --FirstSample;
        Duration+=FrameTimes[(FrameIndex+FirstSample)%FrameTimes.Num()].WallMs;
    }
    CSV.Reserve(256+130*(FrameTimes.Num()-FirstSample));
    for(int32 I=FirstSample;I<FrameTimes.Num();++I)
    {
        const auto& S=FrameTimes[(FrameIndex+I)%FrameTimes.Num()];
        CSV.Appendf(TEXT("%d,%.3f,%.3f,%.3f,%.3f,%.3f,%.3f,%.3f,%.3f,%.2f,%.2f,%.2f,%d,%d,%d,%d,%d,%d,%d,%d\n"),
            I-FirstSample,S.FrameMs,S.WallMs,S.PumpMs,S.DecodeMs,S.PrepareMs,S.ApplyMs,S.PartitionMs,S.ReplyMs,
            S.Requested,S.Visible,S.Tile,S.Grid,S.Shapes,S.Proxies,S.Layers,
            int32(S.Reading),int32(S.Preparing),int32(S.Rebuilt),int32(S.Natural));
    }
    const bool Saved=FFileHelper::SaveStringToFile(CSV,*(CaptureFolder/TEXT("frames.csv")),FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM);
    if(bPairOnly)
    {
        if(!JoinImages(CaptureFolder)){Abort(TEXT("Capture size changed or image write failed. Original views retained."));return;}
        if(!Saved){Abort(TEXT("Saved the comparison, but could not write frame timings."));return;}
        Message=TEXT("Comparison.png and frames.csv saved in Reports / ")+ReportId.Left(8)+TEXT("...  Press F7 to view.");
        ShowUntil=Elapsed+4;
        return;
    }
    const FString Info=FString::Printf(TEXT("tool=%s\npanel=%d\nspeed=%d\nbrushStrength=%.2f\nlayout=%s\nresidents=%d\njobs=%d\n"),
        *Tool,Panel,Speed,BrushStrength,*Lab.Settings(),County.Population,County.Jobs);
    if(!Saved || !FFileHelper::SaveStringToFile(Info,*(CaptureFolder/TEXT("workshop.txt")),FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM))
    {
        Abort(TEXT("Could not write the capture data."));return;
    }
    Action(TEXT("report"),ReportId,bIncludeWorld?1:0,Note);
}
