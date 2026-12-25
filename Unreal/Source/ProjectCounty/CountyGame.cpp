#include "CountyGame.h"
#include "Camera/CameraActor.h"
#include "Camera/CameraComponent.h"
#include "GameFramework/PlayerController.h"
#include "Engine/World.h"
#include "Engine/Engine.h"
#include "Engine/GameViewportClient.h"
#include "Engine/Texture2D.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"
#include "Misc/CommandLine.h"
#include "Kismet/KismetSystemLibrary.h"

ACountyMode::ACountyMode()
{
    DefaultPawnClass=nullptr;
    bStartPlayersAsSpectators=true;
    HUDClass=ACountyHUD::StaticClass();
}

void ACountyHUD::BeginPlay()
{
    Super::BeginPlay();
    APlayerController* PC=GetOwningPlayerController();
    if(!PC) return;
    SetActorTickEnabled(true);
    PC->bAutoManageActiveCameraTarget=false;
    PC->bShowMouseCursor=true;
    PC->SetInputMode(FInputModeGameAndUI().SetLockMouseToViewportBehavior(EMouseLockMode::DoNotLock).SetHideCursorDuringCapture(false));
    Viewer=GetWorld()->SpawnActor<ACameraActor>();
    if(!Viewer.IsValid()) return;
    Viewer->GetCameraComponent()->bConstrainAspectRatio=false;
    Viewer->GetCameraComponent()->SetFieldOfView(60.f);
    PC->SetViewTarget(Viewer.Get());
    Landscape.Initialize(this);
    bTour=FParse::Param(FCommandLine::Get(),TEXT("CountyTour"));
    bMigrationTest=FParse::Param(FCommandLine::Get(),TEXT("CountyMigrationTest"));
    bTest=bTour||bMigrationTest||FParse::Param(FCommandLine::Get(),TEXT("CountyTest"));
    if(bTest) Speed=0;
    if(Link.Start(bTest))
    {
        Action(TEXT("new"),TEXT("starter"));
        Message=TEXT("Preparing Cedar Works...");
    }
}
void ACountyHUD::EndPlay(const EEndPlayReason::Type Reason)
{
    Link.Stop();
    Super::EndPlay(Reason);
}
void ACountyHUD::Action(FString ActionName,FString Kind,double Value,const FString& Name)
{
    if(Queue.Num()>12 || !Link.Ready())return;
    FCountyOrder O;
    O.Action=ActionName; O.Kind=Kind; O.Value=Value; O.Seed=Code; O.Name=Name;
    O.Overlay=Overlay; O.Radius=Brush; O.Span=Span; O.CX=Centre.X; O.CY=Centre.Y;
    O.X=bFirst?First.X:Point.X; O.Y=bFirst?First.Y:Point.Y;
    O.X2=Point.X; O.Y2=Point.Y;
    if(ActionName==TEXT("road") && Kind.EndsWith(TEXT("-bend"))){ O.Value=Bend.X; O.Radius=Bend.Y; }
    if(ActionName==TEXT("municipal") && Kind==TEXT("ManualExpansion"))
    {
        O.X=Municipality.X; O.Y=Municipality.Y;
        for(const auto& Vertex:Boundary)
        {
            if(!O.Name.IsEmpty())O.Name+=TEXT(";");
            O.Name+=FString::Printf(TEXT("%.4f,%.4f"),Vertex.X,Vertex.Y);
        }
    }
    O.Yaw=Heading; O.Pitch=Tilt;
    if(ActionName==TEXT("tick")) { O.Dt=Value; O.Value=Speed; }
    if(ActionName==TEXT("new")||ActionName==TEXT("load"))
    {
        if(ActionName==TEXT("new") && Kind!=TEXT("starter") && Kind!=TEXT("classic")) O.Seed=Recipe();
        if(Link.IsBusy() && (Link.Pending==TEXT("new") || Link.Pending==TEXT("load"))) return;
        O.Span=Kind==TEXT("starter")?1000:5600;
        O.Overlay.Empty(); Overlay.Empty(); bFirst=false; bBend=false; bView=false; TicksDue=0; Editing=0;
        bTownPicked=false; Boundary.Reset();
        // Keep prior saves in the queue when the user immediately opens a county.
        Queue.RemoveAll([](const FCountyOrder& PreviousOrder){return PreviousOrder.Action==TEXT("tick") || PreviousOrder.Action==TEXT("view");});
    }
    if(ActionName!=TEXT("view") && ActionName!=TEXT("tick")) bFresh=false;
    Queue.Add(MoveTemp(O));
}

void ACountyHUD::Select(FString Id,FString Kind)
{
    Tool=Id; ToolKind=Kind; bFirst=false; bBend=false; Editing=0; bReplaceConfirm=false; bOverwriteConfirm=false;
    bTownPicked=false; Boundary.Reset();
    ParcelMask=0;
    if(ToolKind==TEXT("Approve")) { Overlay=TEXT("county"); bView=true; }
    if(Id==TEXT("road") || Id==TEXT("measure")) Message=TEXT("Select the first point, then the end. Right click cancels.");
    else Message=TEXT("Click the map to use ")+Id+TEXT(". Right click returns to survey.");
    bFail=false;
}

bool ACountyHUD::CacheOverview(const FCountyFrame& Frame)
{
    if(!Frame.Ok || Frame.Grid<3 || Frame.Grid*Frame.Grid!=Frame.Colors.Num() ||
        Frame.Seed!=County.Seed || Frame.Extent!=County.Extent) return false;
    TArray<FColor> Pixels;
    Pixels.Reserve(Frame.Colors.Num());
    for(int32 RGB:Frame.Colors)
        Pixels.Emplace((RGB>>16)&255,(RGB>>8)&255,RGB&255,255);
    const TConstArrayView64<uint8> Bytes(reinterpret_cast<const uint8*>(Pixels.GetData()),Pixels.Num()*sizeof(FColor));
    UTexture2D* Texture=UTexture2D::CreateTransient(Frame.Grid,Frame.Grid,PF_B8G8R8A8,NAME_None,Bytes);
    if(!Texture)return false;
    Texture->SRGB=true;
    Texture->Filter=TF_Bilinear;
    Texture->AddressX=Texture->AddressY=TA_Clamp;
    Texture->UpdateResource();
    MiniMap=Texture;
    OverviewRoads=Frame.Roads;
    return true;
}

void ACountyHUD::Pump(float Dt)
{
    Elapsed+=Dt;
    if(LastSpeed && !Speed && bReady && !bTest){ TicksDue=0; Action(TEXT("tick")); }
    LastSpeed=Speed;
    if(bReady && Speed && !bExitConfirm && !bReplaceConfirm && Link.Pending!=TEXT("new") && Link.Pending!=TEXT("load"))
        TicksDue=FMath::Min(60.,TicksDue+Dt*Speed);
    const FString Finished=Link.Pending;
    FCountyFrame Incoming;
    if(Link.Receive(Incoming))
    {
        if(Finished==TEXT("overview"))
        {
            // Never apply the minimap as the visible landscape or camera.
            if(!CacheOverview(Incoming))
            {
                Message=TEXT("Unable to prepare the overview. ")+Incoming.Status;
                if(bTest)TestPhase=-1;
            }
            return;
        }
        bFresh=true;
        if(!Incoming.Ok || !Incoming.Status.IsEmpty() || (Finished!=TEXT("tick") && Finished!=TEXT("view")))
        {
            Message=Incoming.Status;
            bFail=!Incoming.Ok;
        }
        if(Incoming.Grid>=3)
        {
            bool Reset=!bReady || (Incoming.Ok && (Finished==TEXT("new")||Finished==TEXT("load")||Finished==TEXT("disconnect"))) ||
                County.Network.StartsWith(TEXT("Guest"))!=Incoming.Network.StartsWith(TEXT("Guest")) ||
                (Incoming.Network.StartsWith(TEXT("Guest")) && Incoming.Network.Contains(TEXT("Connected")) && !County.Network.Contains(TEXT("Connected")));
            if(Reset || Incoming.Seed!=County.Seed || Incoming.Extent!=County.Extent)
            {
                MiniMap=nullptr; OverviewRoads=-1; NextOverview=0; bExpandedMap=false;
            }
            else if(Incoming.Ok && (Finished==TEXT("road") || Finished==TEXT("demolish"))) OverviewRoads=-1;
            County=MoveTemp(Incoming);
            if(Reset)
            {
                Origin=Centre=FVector2D(County.CX,County.CY);
                Span=InitialSpan=County.Span;
                Heading=Finished==TEXT("load")?County.Yaw:-90;
                Tilt=Finished==TEXT("load")?FMath::Clamp(County.Pitch,21.,89.):54;
                bReady=true; bFirst=false; bView=false;
                if(!bTest) {Panel=0; Select(TEXT("inspect")); Message=County.Status; bFail=!County.Ok;}
                if(Finished==TEXT("load") && County.Ok)
                {
                    // Never carry a read-only import label over to a writable save.
                    Speed=0; TicksDue=0;
                    if(Slot.StartsWith(TEXT("Classic: ")) || Slot.StartsWith(TEXT("Unity: ")))
                    {
                        Slot.Empty();
                        Message=TEXT("Imported read-only. Paused. Open Saves and enter a new name for your Unreal copy.");
                    }
                }
            }
            Landscape.Apply(County);
            SetView();
        }
        if(bTest && bFail) TestPhase=-1;
    }
    // Only request the atlas on a new world or a road change. Keep edits and
    // navigation responsive by yielding to queued actions and throttling growth.
    if(bReady && Link.Ready() && !Link.IsBusy() && Queue.IsEmpty() && TestPhase>=0 &&
        (!MiniMap || (!bTest && OverviewRoads!=County.Roads && !bView)) && Elapsed>=NextOverview)
    {
        FCountyOrder Request;
        Request.Action=TEXT("overview");
        NextOverview=Elapsed+3.;
        Link.Dispatch(Request);
    }
    if(bTest)RunTest();
    if(Link.IsBusy() || !Link.Ready())return;
    if(Queue.IsEmpty() && bReady && !bTest)
    {
        if(bView && Elapsed-LastRequest>.16)
        {
            Action(TEXT("view"),Overlay); bView=false;
        }
        else if((TicksDue>=.45 || !County.Network.IsEmpty()) && Elapsed-LastRequest>.35)
        {
            Action(TEXT("tick"),TEXT(""),TicksDue); TicksDue=0;
        }
    }
    if(!Queue.IsEmpty())
    {
        if(Link.Dispatch(Queue[0])) LastRequest=Elapsed;
        Queue.RemoveAt(0);
    }
}

void ACountyHUD::Tick(float DeltaSeconds)
{
    Super::Tick(DeltaSeconds);
    Pump(DeltaSeconds);
    if(bReady && !bTest)MoveView(DeltaSeconds);
}
FVector ACountyHUD::GamePosition(const FVector2D& P,double Up) const
{
    return FVector((P.X-County.CX)*100.,(P.Y-County.CY)*100.,(Landscape.Height(P.X,P.Y)+Up)*100.);
}
void ACountyHUD::SetView()
{
    if(!Viewer.IsValid())return;
    if(GetOwningPlayerController()->GetViewTarget()!=Viewer.Get())GetOwningPlayerController()->SetViewTarget(Viewer.Get());
    FRotator R(-Tilt,Heading,0);
    FVector Aim=GamePosition(Centre,1.0);
    FVector Eye=Aim-R.Vector()*Span*43.;
    Eye.Z=FMath::Max(Eye.Z,100.*(Landscape.Height(Eye.X*.01+County.CX,Eye.Y*.01+County.CY)+4.));
    Viewer->SetActorLocationAndRotation(Eye,(Aim-Eye).Rotation());
}
void ACountyHUD::Zoom(double Ratio)
{
    Span=FMath::Clamp(Span*Ratio,64.,County.Extent);
    bView=true;
}
void ACountyHUD::MoveView(double Dt)
{
    APlayerController* PC=GetOwningPlayerController();
    if(!PC || !Viewer.IsValid()) return;
    float X,Y;
    if(!PC->GetMousePosition(X,Y)) { bMapHit=false; return; }
    Previous=Mouse;
    Mouse=FVector2D(X,Y)/Unit;
    if(Editing!=0){TextEntry();return;}
    const auto Press=[PC](FKey K){return PC->WasInputKeyJustPressed(K);};
    const auto Held=[PC](FKey K){return PC->IsInputKeyDown(K);};
    if(Press(EKeys::Escape))
    {
        if(bReplaceConfirm){bReplaceConfirm=false;bOverwriteConfirm=false;}
        else if(bExpandedMap)bExpandedMap=false;
        else if(bFirst||Tool!=TEXT("inspect"))Select(TEXT("inspect"));
        else if(bHidden)bHidden=false;
        else bExitConfirm=!bExitConfirm;
    }
    if(bExitConfirm || bReplaceConfirm)return;
    if(Press(EKeys::RightMouseButton))Select(TEXT("inspect"));
    if(Press(EKeys::Tab))bHidden=!bHidden;
    if(!County.Network.StartsWith(TEXT("Guest")))
    {
        if(Press(EKeys::SpaceBar))Speed=Speed?0:1;
        if(Press(EKeys::F5))Action(TEXT("save"));
        if(Press(EKeys::F9)){Panel=6; bReplaceConfirm=true; Slot=TEXT("Quicksave");}
        if(Press(EKeys::One))Speed=1;
        if(Press(EKeys::Two))Speed=3;
        if(Press(EKeys::Three))Speed=5;
        if(Press(EKeys::Four))Speed=10;
    }
    if(Press(EKeys::Home)){Centre=Origin; Span=InitialSpan; Heading=-90; Tilt=54; bView=true;}
    if(Press(EKeys::End)){Zoom(County.Extent/Span); Tilt=89.; Heading=-90.;}
    if(Press(EKeys::R)){Panel=1; Select(TEXT("road"),TEXT("5"));}
    if(Press(EKeys::M))Select(TEXT("measure"));
    if(Press(EKeys::LeftBracket))Brush=FMath::Max(24.,Brush*.8);
    if(Press(EKeys::RightBracket))Brush=FMath::Min(1600.,Brush*1.25);
    if(!bOver)
    {
        if(Press(EKeys::MouseScrollUp))Zoom(.78);
        if(Press(EKeys::MouseScrollDown))Zoom(1./.78);
    }
    const FVector2D D=Mouse-Previous;
    const bool Shift=Held(EKeys::LeftShift)||Held(EKeys::RightShift);
    if(Held(EKeys::MiddleMouseButton) && !Shift)
    {
        Heading+=D.X*.32;
        Tilt=FMath::Clamp(Tilt+D.Y*.34,21.,89.);
    }
    Heading+=Dt*55.*(int(Held(EKeys::E))-int(Held(EKeys::Q)));
    const double A=FMath::DegreesToRadians(Heading);
    const FVector2D Forward(FMath::Cos(A),FMath::Sin(A)),Right(-Forward.Y,Forward.X);
    const double Rate=FMath::Min(.1,Dt)*Span*(Shift?.58:.16);
    Centre+=Rate*((int(Held(EKeys::W))-int(Held(EKeys::S)))*Forward+(int(Held(EKeys::D))-int(Held(EKeys::A)))*Right);
    if(Held(EKeys::MiddleMouseButton)&&Shift) Centre+=(Forward*D.Y-Right*D.X)*Span*.00034;
    const double R=.5*Span;
    Centre.X=FMath::Clamp(Centre.X,R,County.Extent-R);
    Centre.Y=FMath::Clamp(Centre.Y,R,County.Extent-R);
    if(FVector2D::Distance(Centre,FVector2D(County.CX,County.CY))>Span*.125)bView=true;
    SetView();
    FVector Eye,Dir;
    bMapHit=false;
    if(PC->DeprojectScreenPositionToWorld(X,Y,Eye,Dir) && Dir.Z<-.001)
    {
        // March to the first intersection, then refine on the same triangles
        // used by the renderer. Collision cooking may finish a frame later.
        double Low=0,High=0;
        for(int32 I=1;I<=96;++I)
        {
            High=Span*150.*I/96.;
            const FVector T=Eye+Dir*High;
            if(T.Z<=Landscape.Height(County.CX+T.X*.01,County.CY+T.Y*.01)*100.)
            {
                for(int32 J=0;J<16;++J)
                {
                    const double Mid=(Low+High)*.5;
                    const FVector V=Eye+Dir*Mid;
                    if(V.Z>Landscape.Height(County.CX+V.X*.01,County.CY+V.Y*.01)*100.)Low=Mid;
                    else High=Mid;
                }
                const FVector P=Eye+Dir*High;
                Point=FVector2D(County.CX+P.X*.01,County.CY+P.Y*.01);
                bMapHit=FMath::Max(FMath::Abs(P.X),FMath::Abs(P.Y))<=County.Span*50.;
                break;
            }
            Low=High;
        }
    }
}

void ACountyHUD::RunTest()
{
    const FString Dir=FPaths::ProjectSavedDir()/TEXT("CountyTests");
    if(!Link.Issue.IsEmpty() || Elapsed>180 || TestPhase<0)
    {
        IFileManager::Get().MakeDirectory(*Dir,true);
        FFileHelper::SaveStringToFile(TEXT("FAIL ")+Message+Link.Issue,*(Dir/TEXT("result.txt")));
        FPlatformMisc::RequestExit(false);
        return;
    }
    if(!bReady||!bFresh||Link.IsBusy()||Queue.Num()||Elapsed<3||Elapsed<TestWait)return;
    if(bMigrationTest)
    {
        // Read one explicitly supplied test copy. Never browse real player folders.
        IFileManager::Get().MakeDirectory(*Dir,true);
        switch(TestPhase++)
        {
        case 0: Action(TEXT("load"),TEXT(""),0,TEXT("Unity: Fixture.county")); break;
        case 1:
            ImportedRoads=County.Roads; ImportedFarms=County.Farms; ImportedResidents=County.Population;
            if(!MiniMap || County.Seed.IsEmpty()){TestPhase=-1;Message=TEXT("Missing imported landscape");break;}
            Panel=6;
            FScreenshotRequest::RequestScreenshot(Dir/TEXT("Imported.png"),false,false);
            TestWait=Elapsed+1.; break;
        case 2: Action(TEXT("save"),TEXT(""),0,TEXT("Converted")); break;
        case 3: Action(TEXT("new"),TEXT("starter")); break;
        case 4: Action(TEXT("load"),TEXT(""),0,TEXT("Converted")); break;
        case 5:
            if(County.Roads!=ImportedRoads || County.Farms!=ImportedFarms || County.Population!=ImportedResidents)
            {
                TestPhase=-1; Message=TEXT("Converted county changed on reload"); break;
            }
            Action(TEXT("tick"),TEXT(""),2); break;
        default:
            FFileHelper::SaveStringToFile(FString::Printf(TEXT("PASS roads=%d farms=%d residents=%d"),ImportedRoads,ImportedFarms,ImportedResidents),*(Dir/TEXT("migration.txt")));
            FPlatformMisc::RequestExit(false);
        }
        return;
    }
    if(bTour)
    {
        auto Capture=[&](const TCHAR* Filename)
        {
            FScreenshotRequest::RequestScreenshot(Dir/Filename,false,false);
            TestWait=Elapsed+1.0;
        };
        switch(TestPhase++)
        {
        case 0:IFileManager::Get().MakeDirectory(*Dir,true);Capture(TEXT("Starter.png"));break;
        case 1:Profile=4;bRegional=false;Panel=7;Action(TEXT("new"),TEXT("MT"));break;
        case 2:Panel=3;Tilt=31;SetView();TestWait=Elapsed+1;break;
        case 3:Capture(TEXT("Mountains.png"));break;
        case 4:Profile=2;bRegional=true;Action(TEXT("new"),TEXT("CO"));break;
        case 5:
            if(County.Farms<1||County.Roads<1){Message=TEXT("Empty region");TestPhase=-1;break;}
            Panel=4; TestWait=Elapsed+1;break;
        case 6:Capture(TEXT("Regional.png"));break;
        case 7:bExpandedMap=true;TestWait=Elapsed+.5;break;
        case 8:Capture(TEXT("Navigation.png"));break;
        case 9:
            JumpToMap(.625,.25);
            Action(TEXT("view"),Overlay);
            break;
        case 10:
            if(!MiniMap || OverviewRoads!=County.Roads || FMath::Abs(County.CX/County.Extent-.625)>1.e-6 ||
                FMath::Abs(County.CY/County.Extent-.75)>1.e-6 || County.Span>25000.)
            {
                TestPhase=-1; Message=TEXT("Minimap navigation failed"); break;
            }
            Span=County.Extent;Centre=FVector2D(Span*.5,Span*.5);Tilt=89;Overlay=TEXT("county");Panel=0;Action(TEXT("view"),Overlay);break;
        case 11:TestWait=Elapsed+1;break;
        case 12:Capture(TEXT("Overview.png"));break;
        default:
            FFileHelper::SaveStringToFile(FString::Printf(TEXT("PASS roads=%d farms=%d shapes=%d"),County.Roads,County.Farms,County.Shapes.Num()),*(Dir/TEXT("tour.txt")));
            FPlatformMisc::RequestExit(false);
        }
        return;
    }
    switch(TestPhase++)
    {
    case 0:
        IFileManager::Get().MakeDirectory(*Dir,true);
        FScreenshotRequest::RequestScreenshot(Dir/TEXT("CedarWorks.png"),false,false);
        First=Centre+FVector2D(-300,160);Point=Centre+FVector2D(300,160);bFirst=true;
        Action(TEXT("road"),TEXT("5")); bFirst=false; break;
    case 1: Point=Centre+FVector2D(0,-220);Action(TEXT("raise"));break;
    case 2: Action(TEXT("tick"),TEXT(""),10);break;
    case 3: Action(TEXT("save"),TEXT(""),0,TEXT("Smoke"));break;
    case 4: Action(TEXT("load"),TEXT(""),0,TEXT("Smoke"));break;
    default:
        FFileHelper::SaveStringToFile(FString::Printf(TEXT("PASS grid=%d roads=%d population=%d shapes=%d"),County.Grid,County.Roads,County.Population,County.Shapes.Num()),*(Dir/TEXT("result.txt")));
        FPlatformMisc::RequestExit(false);
        break;
    }
}
