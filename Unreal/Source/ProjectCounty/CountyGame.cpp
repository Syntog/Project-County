#include "CountyGame.h"
#include "CountyNativeHeights.h"
#include "Misc/ConfigCacheIni.h"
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
    PlayerControllerClass=ACountyPlayerController::StaticClass();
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
    Viewer->GetCameraComponent()->bOverrideAspectRatioAxisConstraint=true;
    Viewer->GetCameraComponent()->SetAspectRatioAxisConstraint(AspectRatio_MaintainYFOV);
    Viewer->GetCameraComponent()->SetFieldOfView(78.f);
    PC->SetViewTarget(Viewer.Get());
    Landscape.Initialize(this);
    bTour=FParse::Param(FCommandLine::Get(),TEXT("CountyTour"));
    bMigrationTest=FParse::Param(FCommandLine::Get(),TEXT("CountyMigrationTest"));
    bToolsTest=FParse::Param(FCommandLine::Get(),TEXT("CountyWorkshopTest"));
    bTerrainTest=FParse::Param(FCommandLine::Get(),TEXT("CountyTerrainTest"));
    bPartitionTest=FParse::Param(FCommandLine::Get(),TEXT("CountyPartitionTest"));
    bPartitionAvailable=PartitionReady();
    bTest=bPartitionTest||bTerrainTest||bToolsTest||bTour||bMigrationTest||FParse::Param(FCommandLine::Get(),TEXT("CountyTest"));
    bSignalTest=FParse::Param(FCommandLine::Get(),TEXT("CountySignalTest"));
    bRoadTest=FParse::Param(FCommandLine::Get(),TEXT("CountyRoadTest"));
    bSettlementTest=FParse::Param(FCommandLine::Get(),TEXT("CountySettlementTest"));
    const bool bBenchmark=FParse::Param(FCommandLine::Get(),TEXT("CountyBenchmark"));
    bTest|=bBenchmark;
    bTest|=bSignalTest||bRoadTest||bSettlementTest;bTitle=!bTest;Speed=0;
    LoadArt();
    int32 Quality=1;
    if(!bTest && GConfig->GetInt(TEXT("County"),TEXT("Quality"),Quality,GGameUserSettingsIni))
        GraphicsLevel=FMath::Clamp(Quality,0,2)*2+1;
    if(!bTest && GConfig->GetInt(TEXT("County"),TEXT("GraphicsLevel"),Quality,GGameUserSettingsIni))
        GraphicsLevel=FMath::Clamp(Quality,0,5);
    DetailPreset=GraphicsLevel/2;
    if(bBenchmark)BeginBenchmark();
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
    if(ActionName==TEXT("town"))
    {
        // Preserve the wire field while placement now sets a future target.
        O.StartingHouseholds=FCString::Atoi(*PlacementGoal);
        const bool IsGuest=County.Network.StartsWith(TEXT("Guest"));
        if(IsGuest||PlacementGoal.IsEmpty()||O.StartingHouseholds<0||O.StartingHouseholds>99999)
        {
            Message=IsGuest?TEXT("Only the host can place a city."):TEXT("Enter a household target from 0 to 99,999.");
            bFail=true;ShowUntil=Elapsed+4;return;
        }
    }
    if(ActionName==TEXT("inspect")){SurveyPin=Point;O.X=Point.X;O.Y=Point.Y;}
    O.Layers=Layers.Encode();
    O.Speed=ModalSpeed>=0?ModalSpeed:Speed;
    O.ResumeSpeed=O.Speed?O.Speed:ResumeSpeed;
    if(ActionName==TEXT("location")){O.X=Point.X;O.Y=Point.Y;}
    if(ActionName==TEXT("directory")||ActionName==TEXT("phasehover")||ActionName==TEXT("sidebar")){O.X=Point.X;O.Y=Point.Y;}
    if(ActionName==TEXT("road")||ActionName==TEXT("roadguide"))
    {
        if(Kind.EndsWith(TEXT("-bend"))){O.Value=Bend.X;O.Radius=Bend.Y;}
        O.Lift=StructMode==2?BridgeHeight:StructMode==3?TunnelDepth:0;
        O.Spacing=RoadSpacing;O.Continuation=FromRoad;
    }
    if(ActionName==TEXT("raise")||ActionName==TEXT("lower")||ActionName==TEXT("smooth")||ActionName==TEXT("flatten"))
    {
        O.X2=BrushStrength;O.Dragging=bStroke;
        if(ActionName==TEXT("flatten") && bLevel){O.Kind=TEXT("target");O.Value=FlattenLevel;}
    }
    if(ActionName==TEXT("council") || ActionName==TEXT("municipal"))
    {
        O.X=Council.Pin.X; O.Y=Council.Pin.Y;
        O.TownId=Council.TownId;O.MunicipalRevision=Council.Revision;
        if(Council.View==FCountyCouncil::EView::Expand && Council.Boundary.Num()>=3)
        for(const auto& Vertex:Council.Boundary)
        {
            if(!O.Name.IsEmpty())O.Name+=TEXT(";");
            O.Name+=FString::Printf(TEXT("%.4f,%.4f"),Vertex.X,Vertex.Y);
        }
    }
    O.Yaw=Heading; O.Pitch=Tilt;
    O.Grid=DetailPreset==2 || Ride.Active()?257:129;
    // The reset response initializes the camera before requesting a window.
    O.Partition=bPartitionCounty && bNativeEnabled && !bReplay &&
        ActionName!=TEXT("new") && ActionName!=TEXT("load") &&
        ActionName!=TEXT("join") && ActionName!=TEXT("disconnect");
    if(ActionName==TEXT("tick")) { O.Dt=Value; O.Value=Speed; }
    if(ActionName==TEXT("new")||ActionName==TEXT("load"))
    {
        if(ActionName==TEXT("new") && Kind!=TEXT("starter") && Kind!=TEXT("classic") && Kind!=TEXT("crossing")) O.Seed=Recipe();
        if(Link.IsBusy() && (Link.Pending==TEXT("new") || Link.Pending==TEXT("load"))) return;
        bOpeningAlpine=ActionName==TEXT("new") && Kind==TEXT("alpine");
        if(bOpeningAlpine){ O.Kind=TEXT("MT");O.Seed=AlpineRecipe(); }
        O.Layers.Empty();O.Span=Kind==TEXT("starter")?1000:5600;
        O.Overlay.Empty(); Overlay.Empty(); bFirst=false; bBend=false; bView=false; TicksDue=0; Editing=0;
        Council=FCountyCouncil();++CouncilSequence;
        // Keep prior saves in the queue when the user immediately opens a county.
        Queue.RemoveAll([](const FCountyOrder& PreviousOrder){return PreviousOrder.Action==TEXT("tick") || PreviousOrder.Action==TEXT("view");});
    }
    if(ActionName!=TEXT("view") && ActionName!=TEXT("tick") && ActionName!=TEXT("roadguide") && ActionName!=TEXT("phasehover")) bFresh=false;
    Queue.Add(MoveTemp(O));
}

void ACountyHUD::SwitchPanel(int32 Index)
{
    if(bReplay && Index!=10)return;
    if(Panel==9 && Index!=9)
    {
        Lab.ResetSelection(); Overlay.Reset(); bView=true;
        Action(TEXT("clearblock"));
        if(bLabPaused)Speed=LabSpeed;
        bLabPaused=false;
    }
    if(Index==9 && Panel!=9){Layers.bOpen=false;Overlay.Reset(); bView=true;}
    if(Index==9 && Panel!=9 && County.Network.IsEmpty())
    {
        bLabPaused=true; LabSpeed=Speed; Speed=0;
    }
    Panel=Index;
    bViewSettings=false;
    bHidden=false;
    if(Index==9)Select(TEXT("block"),TEXT("custom"));
    else Select(TEXT("inspect"));
}

void ACountyHUD::Select(FString Id,FString Kind)
{
    Guide=FCountyFrame();++GuideSequence;FromRoad=0;bAwaitRoad=false;
    Tool=Id; ToolKind=Kind; bFirst=false; bBend=false; Editing=0; bReplaceConfirm=false; bOverwriteConfirm=false;
    bEditingHomes=false;
    if(Tool==TEXT("town"))PlacementGoal=TEXT("0");
    FarmReview.Reset();
    Council=FCountyCouncil();++CouncilSequence;
    bMeasured=false;
    if(Id==TEXT("measure") || Id==TEXT("area")){SurveyPage=0; Overlay.Empty(); bView=true;}
    if(Id==TEXT("road") || Id==TEXT("measure") || Id==TEXT("area")) Message=TEXT("Select the first point, then the end. Esc cancels.");
    else Message=TEXT("Click the map to use the selected tool. Esc returns to survey.");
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
    if(LastSpeed && !Speed && bReady && !bTest && !bReplay){ TicksDue=0; Action(TEXT("tick")); }
    LastSpeed=Speed;
    if(Speed)ResumeSpeed=Speed;
    if(bReady && Speed && !bReplay && !CapturePhase && !bExitConfirm && !bReplaceConfirm && Link.Pending!=TEXT("new") && Link.Pending!=TEXT("load"))
        TicksDue=FMath::Min(60.,TicksDue+Dt*Speed);
    const FString Finished=Link.Pending;
    FCountyFrame Incoming;
    if(Landscape.IsPreparing() || Link.ReadReply(Incoming))
    {
        if(Incoming.LayerOnly)
        {
            if(Incoming.LayerBase!=County.LayerBase || Incoming.LayerStart!=County.LayerStart ||
                Incoming.LayerStart>County.Shapes.Num() || Incoming.Grid!=County.Grid ||
                Incoming.CX!=County.CX || Incoming.CY!=County.CY || Incoming.Span!=County.Span)
            {
                // Recover from a world change or replaced frame without
                // ever drawing annotations on another terrain lattice.
                Link.Pending.Reset();County.LayerBase=0;bView=true;
                return;
            }
            Incoming.Heights=County.Heights;Incoming.Water=County.Water;
        }
        // Keep exactly one reply in flight. While the CPU prepares a terrain
        // snapshot, the camera and input keep using the last complete frame.
        TSharedPtr<FCountySceneUpdate> Update;
        if((Landscape.IsPreparing() || (Incoming.Grid>3 && Finished!=TEXT("worldpreview") && Finished!=TEXT("overview"))) &&
            !Landscape.Prepare(Incoming,Update))return;
        StreamSample.DecodeMs=Link.LastDecodeMs();
        StreamSample.ReplyMs=Link.ReplyAgeMs();
        Link.Pending.Reset();
        if(Incoming.MoreLayers)bView=true;
        if(Incoming.LayerOnly)
        {
            bFresh=true;
            const double Started=FPlatformTime::Seconds();
            Landscape.Apply(Incoming,MoveTemp(Update));
            County.Shapes.SetNum(County.LayerStart,EAllowShrinking::No);
            County.Shapes.Append(MoveTemp(Incoming.Shapes));
            County.Analysis=MoveTemp(Incoming.Analysis);
            County.Detail=MoveTemp(Incoming.Detail);
            County.CameraX=Incoming.CameraX;County.CameraY=Incoming.CameraY;County.CameraSpan=Incoming.CameraSpan;
            County.Yaw=Incoming.Yaw;County.Pitch=Incoming.Pitch;
            County.MoreLayers=Incoming.MoreLayers;
            StreamSample.ApplyMs=float(1000.*(FPlatformTime::Seconds()-Started));
            StreamSample.PrepareMs=Landscape.LastPrepareMs();
            StreamSample.PartitionMs=0;StreamSample.Rebuilt=false;
            SetView();
            return;
        }
        if(Finished==TEXT("worldpreview")){Setup.Receive(Incoming);bFresh=true;return;}
        if(Finished==TEXT("directory")){Directory.Receive(Incoming);bFresh=true;return;}
        if(Finished==TEXT("households")&&Directory.bOpen&&Directory.bApplyingGoal)
        {
            Directory.bApplyingGoal=false;
            Directory.bGoalFailed=!Incoming.Ok;
            Directory.GoalStatus=Incoming.Status;
            Directory.bDirty=true;Directory.Refresh=0;
        }
        if(Finished==TEXT("sidebar")){Sidebar.Receive(Incoming);bFresh=true;return;}
        if(Finished==TEXT("market")){if(bMarket)ReadMarket(Incoming);bFresh=true;return;}
        if(Finished==TEXT("council"))
        {
            if(Panel==5 && Incoming.Name==FString::FromInt(CouncilSequence))Council.Receive(Incoming);
            bFresh=true;return;
        }
        if(Finished==TEXT("municipal") && Panel==5)
        {
            if(Incoming.Ok)
            {
                Council.View=FCountyCouncil::EView::Policy;
                Council.Boundary.Reset();
            }
            else Council.bReviewNext=false;
            Council.bDirty=true;
        }
        if(Finished==TEXT("labreport"))
        {
            bFail=!Incoming.Ok || !Lab.SaveReport(Incoming.Detail);
            Message=bFail?TEXT("Unable to save the report. Check the block and folder."):TEXT("Saved the block report.");
            ShowUntil=Elapsed+4;bFresh=true;return;
        }
        if(Finished==TEXT("location"))
        {
            HoverAddress=FVector2D(Incoming.CX,Incoming.CY);
            AddressLabel=Incoming.Location;bFresh=true;return;
        }
        if(Finished==TEXT("phasehover")){PhaseReading=Incoming.Detail;PhaseReadingKind=Incoming.Name;return;}
        if(Finished==TEXT("roadguide"))
        {
            if(Incoming.Name==FString::FromInt(GuideSequence))Guide=MoveTemp(Incoming);
            return;
        }
        if(Finished==TEXT("road") && bAwaitRoad)
        {
            bAwaitRoad=false;
            if(Incoming.Ok && Incoming.RoadId>0 && bFirst && Tool==TEXT("road"))
            {
                First=FVector2D(Incoming.RoadX,Incoming.RoadY);FromRoad=Incoming.RoadId;
            }
            else FromRoad=0;
        }
        if(Finished==TEXT("wake") && Incoming.Ok)
        {
            Centre=WakePoint=FVector2D(Incoming.RoadX,Incoming.RoadY);
            WakeStart=Elapsed;Span=720;Tilt=42;Heading=-90;bView=true;
        }
        if(Finished==TEXT("save")&&Incoming.Ok && bSaveWindow)CloseModal();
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
        if(Incoming.Ok)
        {
            if(Finished==TEXT("record"))bRecording=true;
            if(Finished==TEXT("stoprecord")||Finished==TEXT("replay")||Finished==TEXT("new")||Finished==TEXT("load")||Finished==TEXT("join")||Finished==TEXT("host"))bRecording=false;
            if(Finished==TEXT("replay")){bReplay=true;Speed=0;TicksDue=0;}
            if(Finished==TEXT("live"))bReplay=false;
        }
        if(!Incoming.Ok || !Incoming.Status.IsEmpty() || (Finished!=TEXT("tick") && Finished!=TEXT("view")))
        {
            Message=Incoming.Status;ShowUntil=Elapsed+4;
            bFail=!Incoming.Ok;
        }
        if(Incoming.Grid>=3)
        {
            bool Reset=!bReady || (Incoming.Ok && (Finished==TEXT("new")||Finished==TEXT("load")||Finished==TEXT("disconnect"))) ||
                (Incoming.Network.StartsWith(TEXT("Guest")) && (Incoming.Seed!=County.Seed || Incoming.Extent!=County.Extent ||
                    Incoming.MapTitle!=County.MapTitle)) ||
                County.Network.StartsWith(TEXT("Guest"))!=Incoming.Network.StartsWith(TEXT("Guest")) ||
                (Incoming.Network.StartsWith(TEXT("Guest")) && Incoming.Network.Contains(TEXT("Connected")) && !County.Network.Contains(TEXT("Connected")));
            bool bReviewFrame=Incoming.Ok && (Finished==TEXT("replay")||Finished==TEXT("step")||Finished==TEXT("live"));
            if(Reset || bReviewFrame || Incoming.Seed!=County.Seed || Incoming.Extent!=County.Extent)
            {
                MiniMap=nullptr; OverviewRoads=-1; NextOverview=0; bExpandedMap=false;
            }
            else if(Incoming.Ok && (Finished==TEXT("road") || Finished==TEXT("demolish"))) OverviewRoads=-1;
            County=MoveTemp(Incoming);
            BridgeShapes.Reset();
            TunnelShapes.Reset();
            for(int32 I=0;I<County.Shapes.Num();++I)
                if(County.Shapes[I].Type==TEXT("bridge"))BridgeShapes.Add(I);
                else if(County.Shapes[I].Type==TEXT("tunnel"))TunnelShapes.Add(I);
            if(Reset || bReviewFrame){Ride=FRoadView();}
            else if(Ride.Active() && !RefreshRoadView())ExitRoadView();
            if(Reset || bReviewFrame)ZoomGoal=ZoomWidth=0.;
            if(Reset)
            {
                bMarket=false;Market.Reset();
                Layers.Reset();
                if(Finished==TEXT("load"))Layers.Decode(County.Layers);
                if(bSaveWindow){bBackToTitle=false;CloseModal();bTitle=false;}
                bInspector=bTray=bMenu=Directory.bOpen=false;WakeStart=-100;
                SurveyPin.Reset();
                Sidebar=FCountySidebar();bNetworkOpen=false;AddressLabel.Reset();
                PhaseReading.Reset();
                Lab.ResetSelection(); bLevel=false; SurveyPage=0; bLabPaused=false;
                bPartitionCounty=bPartitionAvailable;
                bNativeEnabled=true;
                Origin=Centre=FVector2D(County.CameraX,County.CameraY);
                LastCameraRequest=Centre;
                Span=InitialSpan=County.CameraSpan;
                VistaIndex=0;
                const bool KeepView=Finished==TEXT("load") || InNarrows();
                Heading=KeepView?County.Yaw:-90;
                Tilt=KeepView?FMath::Clamp(County.Pitch,-89.,90.):54;
                bReady=true; bFirst=false; bView=County.MoreLayers;
                if(!bTest) {Panel=0; Select(TEXT("inspect")); Message=County.Status; bFail=!County.Ok;}
                if(Finished==TEXT("new") && InNarrows())
                {
                    LightPreset=1;Landscape.SetSun(LightPreset);CrossingVista(0);
                }
                else if(Finished==TEXT("new") && bOpeningAlpine && County.Seed==AlpineRecipe())
                {
                    bOpeningAlpine=false;
                    LightPreset=1;Landscape.SetSun(1);
                    AlpineVista(0);
                }
                else if(bPartitionCounty)Action(TEXT("view"));
                if(Finished==TEXT("load") && County.Ok)
                {
                    // Never carry a read-only import label over to a writable save.
                    Speed=bTest?0:County.Speed; ResumeSpeed=County.ResumeSpeed; TicksDue=0;
                    if(Slot.StartsWith(TEXT("Classic: ")) || Slot.StartsWith(TEXT("Unity: ")))
                    {
                        Slot.Empty();
                        Message=TEXT("Imported read-only. Press Ctrl+S and name your Unreal copy.");
                    }
                }
            }
            if(bReviewFrame)
            {
                LastCameraRequest=Centre=FVector2D(County.CameraX,County.CameraY);
                Span=County.CameraSpan; Heading=County.Yaw; Tilt=County.Pitch;
                Panel=10; bView=false;
            }
            const double ApplyStart=FPlatformTime::Seconds();
            Landscape.Apply(County,MoveTemp(Update));
            const double PartitionStart=FPlatformTime::Seconds();
            StreamSample.ApplyMs=float((PartitionStart-ApplyStart)*1000.);
            StreamSample.PrepareMs=Landscape.LastPrepareMs();
            StreamSample.Rebuilt=Landscape.RebuiltGround();
            PreparePartition();
            UpdatePartition();
            StreamSample.PartitionMs=float((FPlatformTime::Seconds()-PartitionStart)*1000.);
            SetView();
        }
        if(bTest && bFail) TestPhase=-1;
    }
    // Only request the atlas on a new world or a road change. Keep edits and
    // navigation responsive by yielding to queued actions and throttling growth.
    if(bReady && !bReplay && !CapturePhase && Link.Ready() && !Link.IsBusy() && Queue.IsEmpty() && TestPhase>=0 &&
        (!MiniMap || (!bTest && OverviewRoads!=County.Roads && !bView)) && Elapsed>=NextOverview)
    {
        FCountyOrder Request;
        Request.Action=TEXT("overview");
        NextOverview=Elapsed+3.;
        Link.Dispatch(Request);
    }
    if(bTest && !Benchmark)RunTest();
    if(Link.IsBusy() || !Link.Ready())return;
    if(Queue.IsEmpty() && bReady && !bTest && !CapturePhase && !bReplay)
    {
        if(Layers.bChanged)
        {
            Action(TEXT("view"),Overlay);bView=false;
        }
        else if((TicksDue>=.45 || !County.Network.IsEmpty()) && Elapsed-LastTick>.35)
        {
            Action(TEXT("tick"),TEXT(""),TicksDue); TicksDue=0; bView=false;
        }
        else if(bView && Elapsed-LastRequest>.16)
        {
            Action(TEXT("view"),Overlay); bView=false;
        }
    }
    if(!Queue.IsEmpty())
    {
        // Coalesce successive checkbox changes before the request leaves the HUD.
        if(Queue[0].Action==TEXT("view") || Queue[0].Action==TEXT("tick"))
        {
            Queue[0].LayerBase=County.LayerBase;
            if(Layers.bChanged){Queue[0].Layers=Layers.Encode();Layers.bChanged=false;}
        }
        if(Link.Dispatch(Queue[0]))
        {
            if(Queue[0].Action==TEXT("view") || Queue[0].Action==TEXT("tick"))
                LastCameraRequest=FVector2D(Queue[0].CX,Queue[0].CY);
            LastRequest=Elapsed;
            if(Queue[0].Action==TEXT("tick"))LastTick=Elapsed;
        }
        Queue.RemoveAt(0);
    }
}

void ACountyHUD::Tick(float DeltaSeconds)
{
    Super::Tick(DeltaSeconds);
    // The next tick gives us the interval that contained the prior update.
    // Freeze the ring during screenshot encoding so it cannot swamp a hitch.
    constexpr int32 Capacity=16384;
    const double Now=FPlatformTime::Seconds();
    if(SampleStart>0.)
    {
        StreamSample.FrameMs=DeltaSeconds*1000.f;
        StreamSample.WallMs=float((Now-SampleStart)*1000.);
        if(FrameTimes.IsEmpty())FrameTimes.Reserve(Capacity);
        if(FrameTimes.Num()<Capacity)FrameTimes.Add(StreamSample);
        else {FrameTimes[FrameIndex]=StreamSample;FrameIndex=(FrameIndex+1)%Capacity;}
    }
    // Benchmark every interval, including ticks where Pump returns early
    // waiting for a worker, the host, or an overview.
    if(Benchmark)TickBenchmark(Now);
    StreamSample={};
    SampleStart=CapturePhase?0.:Now;
    if(CapturePhase)UpdateCapture();
    Pump(DeltaSeconds);
    StreamSample.PumpMs=float((FPlatformTime::Seconds()-Now)*1000.);
    if(bReady && !bTest && !CapturePhase)MoveView(DeltaSeconds);
    if(bPartitionAvailable)
    {
        const double Start=FPlatformTime::Seconds();
        UpdatePartition();
        StreamSample.PartitionMs+=float((FPlatformTime::Seconds()-Start)*1000.);
    }
    StreamSample.Requested=float(Span);
    StreamSample.Visible=float(VisibleSpan());
    StreamSample.Tile=float(County.Span);
    StreamSample.Grid=County.Grid;
    StreamSample.Shapes=County.Shapes.Num();
    StreamSample.Proxies=ProxyCount;
    StreamSample.Layers=Layers.Count();
    StreamSample.Reading=Link.IsReading();
    StreamSample.Preparing=Landscape.IsPreparing();
    StreamSample.Natural=County.NaturalView;
}
FVector ACountyHUD::GamePosition(const FVector2D& P,double Up) const
{
    return FVector((P.X-County.CX)*100.,(County.CY-P.Y)*100.,(Landscape.Height(P.X,P.Y)+Up)*100.);
}
namespace
{
    // The survey span is bounded by the map. Map it continuously to an
    // orbit radius in metres, retaining the existing .31 scale in town.
    // The furthest radius fits the map's bounding circle even mid-orbit.
    struct FCountyZoom
    {
        const double Extent;
        double HalfSlope,Curve;
        FCountyZoom(const APlayerController* PC,const UCameraComponent* Lens,double Size):Extent(Size)
        {
            int32 W=0,H=0;
            PC->GetViewportSize(W,H);
            const double Aspect=W>0 && H>0?double(W)/H:Lens->AspectRatio;
            HalfSlope=FMath::Tan(FMath::DegreesToRadians(.5*Lens->FieldOfView))*
                FMath::Min(1.,Aspect)/Lens->AspectRatio;
            const double Reach=.74*FMath::Sqrt(1.+1./(HalfSlope*HalfSlope));
            Curve=1.-.31/Reach;
        }
        double Distance(double Width) const
        {
            return .31*Width/(1.-Curve*FMath::Square(Width/Extent));
        }
        double WidthAt(double Metres) const
        {
            if(Metres>=Distance(Extent))return Extent;
            if(Metres<=Distance(28.))return 28.;
            const double D=Metres/.31;
            return 2.*D/(1.+FMath::Sqrt(1.+4.*Curve*FMath::Square(D/Extent)));
        }
    };
}

void ACountyHUD::FitMap()
{
    if(!Viewer.IsValid() || County.Extent<=0.)return;
    const FCountyZoom Lens(GetOwningPlayerController(),Viewer->GetCameraComponent(),County.Extent);
    Centre=FVector2D(County.Extent*.5,County.Extent*.5);
    Span=Lens.WidthAt(.55*County.Extent/Lens.HalfSlope);
    ZoomGoal=ZoomWidth=0.;
    Tilt=90.;Heading=-90.;bExpandedMap=false;bView=true;
}

void ACountyHUD::Orbit(double YawDelta,double TiltDelta)
{
    Heading=FRotator::NormalizeAxis(Heading+YawDelta);
    Tilt=FMath::Clamp(Tilt+TiltDelta,-89.,90.);
}

double ACountyHUD::SurfaceHeight(const FVector2D& P) const
{
    const double Ground=Landscape.Height(P.X,P.Y);
    const int32 N=County.Grid;
    if(N<2 || County.Span<=0. || County.Water.Num()!=N*N)return Ground;
    const double U=FMath::Clamp(((P.X-County.CX)/County.Span+.5)*(N-1),0.,double(N-1));
    const double V=FMath::Clamp(((P.Y-County.CY)/County.Span+.5)*(N-1),0.,double(N-1));
    const int32 X=FMath::Min(int32(U),N-2),Y=FMath::Min(int32(V),N-2),I=Y*N+X;
    // Interpolate the signed depths on the same diagonal as the water mesh.
    // A dry sentinel in a mixed triangle must never pull the eye underwater.
    const auto Depth=[&](int32 J)
    {
        const float Bed=County.Heights[J];
        if(County.Water[J]>-9000.f)return County.Water[J]-Bed;
        float Stage=Bed;
        if(County.LabSurface.IsValidIndex(4*J+3))
            FMemory::Memcpy(&Stage,&County.LabSurface[4*J+3],sizeof(Stage));
        return FMath::Min(0.f,Stage-Bed);
    };
    const float D[]={Depth(I),Depth(I+1),Depth(I+N),Depth(I+N+1)};
    return Ground+FMath::Max(0.,CountyNativeHeights::TriangleHeight(D,2,U-X,V-Y));
}

void ACountyHUD::SetView()
{
    if(!Viewer.IsValid())return;
    if(GetOwningPlayerController()->GetViewTarget()!=Viewer.Get())GetOwningPlayerController()->SetViewTarget(Viewer.Get());
    if(Ride.Active())
    {
        const FVector Eye=RoadEye(Ride.Station);
        const FVector Forward=RoadEye(Ride.Station+Ride.Direction*7.)-RoadEye(Ride.Station-Ride.Direction*1.2);
        Viewer->SetActorLocationAndRotation(Eye,Forward.Rotation());
        return;
    }
    if(County.Extent<=0.)return;
    const FCountyZoom Lens(GetOwningPlayerController(),Viewer->GetCameraComponent(),County.Extent);
    constexpr double Clearance=1.75;
    FVector Aim=GamePosition(Centre);
    Aim.Z=100.*(FMath::Max(SightHeight(Centre),SurfaceHeight(Centre))+Clearance);
    // Beyond level, look up around the eye instead of orbiting underground.
    // Raise the eye over hills and water without forcing the pitch back down.
    const FRotator Arm(-FMath::Max(0.,Tilt),Heading,0.);
    FVector Eye=Aim-Arm.Vector()*(100.*Lens.Distance(VisibleSpan()));
    const FVector2D Foot(County.CX+Eye.X*.01,County.CY-Eye.Y*.01);
    Eye.Z=FMath::Max(Eye.Z,100.*(SurfaceHeight(Foot)+Clearance));
    Viewer->SetActorLocationAndRotation(Eye,FRotator(-Tilt,Heading,0.));
}
double ACountyHUD::VisibleSpan() const
{
    return ZoomGoal==Span && ZoomWidth>0. && !Ride.Active()?ZoomWidth:Span;
}

void ACountyHUD::AdvanceZoom(double Dt)
{
    if(ZoomWidth<=0. || ZoomGoal!=Span || Ride.Active())
    {
        ZoomGoal=ZoomWidth=0.;
        return;
    }
    // Ease in real camera distance, independently of incoming tile sizes.
    const FCountyZoom Lens(GetOwningPlayerController(),Viewer->GetCameraComponent(),County.Extent);
    const double Current=Lens.Distance(ZoomWidth);
    const double Delta=FMath::Loge(Lens.Distance(Span)/Current);
    const double Step=FMath::Clamp(Dt,0.,.05);
    ZoomWidth=Lens.WidthAt(Current*FMath::Exp(FMath::Clamp(Delta*(1.-FMath::Exp(-17.*Step)),-4.8*Step,4.8*Step)));
    if(FMath::Abs(Delta)<.001)ZoomGoal=ZoomWidth=0.;
}

void ACountyHUD::Zoom(double Ratio)
{
    if(!Viewer.IsValid() || County.Extent<=0. || Ride.Active())return;
    const FCountyZoom Lens(GetOwningPlayerController(),Viewer->GetCameraComponent(),County.Extent);
    const double Next=Lens.WidthAt(Lens.Distance(Span)*Ratio);
    if(Next==Span)return;
    ZoomWidth=VisibleSpan();
    ZoomGoal=Span=Next;
    bView=true;
}
bool ACountyHUD::ChangingWorld() const
{
    if(Link.Pending==TEXT("new")||Link.Pending==TEXT("load"))return true;
    return Queue.ContainsByPredicate([](const FCountyOrder& Order)
    {
        return Order.Action==TEXT("new")||Order.Action==TEXT("load");
    });
}

void ACountyHUD::MoveView(double Dt)
{
    APlayerController* PC=GetOwningPlayerController();
    if(!PC || !Viewer.IsValid()) return;
    float X,Y;
    if(!PC->GetMousePosition(X,Y)) { bMapHit=false; return; }
    Previous=Mouse;
    Mouse=FVector2D(X,Y)/Unit;
    if(bMarket)
    {
        if(PC->WasInputKeyJustPressed(EKeys::Escape))bMarket=false;
        return;
    }
    if(Ride.Active()){MoveRoadView(Dt);return;}
    if(Setup.bOpen || (Directory.bOpen && (!Directory.bGovernment || Directory.bTyping)) || ChangingWorld())return;
    if(bSaveWindow && (Link.Pending==TEXT("save") ||
        Queue.ContainsByPredicate([](const FCountyOrder& O){return O.Action==TEXT("save");})))return;
    if(bReportOpen)
    {
        if(PC->WasInputKeyJustPressed(EKeys::Escape)){bReportOpen=false;Editing=0;}
        else if(Editing)TextEntry();
        return;
    }
    if(Editing!=0){TextEntry();return;}
    const auto Press=[PC](FKey K){return PC->WasInputKeyJustPressed(K);};
    const auto Held=[PC](FKey K){return PC->IsInputKeyDown(K);};
    const bool Shift=Held(EKeys::LeftShift)||Held(EKeys::RightShift);
    const bool Ctrl=Held(EKeys::LeftControl)||Held(EKeys::RightControl);
    if(bStroke && !Held(EKeys::LeftMouseButton)){bStroke=false;Action(TEXT("finishbrush"));}
    if(bReplay)
    {
        if(Press(EKeys::Escape))Action(TEXT("live"));
        else if(Press(EKeys::Left))Action(TEXT("step"),TEXT(""),-1);
        else if(Press(EKeys::Right))Action(TEXT("step"));
        return;
    }
    const bool EditingCount=bEditingHomes&&Tool==TEXT("town");
    if(EditingCount)
    {
        if(Press(EKeys::Escape)||Press(EKeys::Enter))bEditingHomes=false;
    }
    else if(!Directory.bOpen)
    {
        if(Press(EKeys::Escape))
        {
            if(bReplaceConfirm){bReplaceConfirm=false;bOverwriteConfirm=false;}
            else if(bExitConfirm)bExitConfirm=false;
            else if(bSaveWindow)CloseModal();
            else if(bQuality||bDebug){bQuality=bDebug=false;}
            else if(bMenu)bMenu=false;
            else if(bNetworkOpen)bNetworkOpen=false;
            else if(Layers.bOpen)Layers.bOpen=false;
            else if(bExpandedMap)bExpandedMap=false;
            else if(bFirst || FarmReview.IsSet())Select(Tool,ToolKind);
            else if(bMeasured){bMeasured=false;Message.Empty();ShowUntil=0;}
            else if(bTray && Tray==4 && SurveyPin.IsSet()){SurveyPin.Reset();Sidebar=FCountySidebar();Select(TEXT("inspect"));}
            else if(bTray||bInspector||Panel!=0)ChooseTray(-1);
            else if(bHidden)bHidden=false;
            else if(bTitle)bExitConfirm=true;
            else bMenu=true;
            return;
        }
        if(bExitConfirm || bReplaceConfirm || bTitle || bSaveWindow)return;
        if(Ctrl&&(Press(EKeys::S)||Press(EKeys::L))){OpenSaves(Press(EKeys::S));return;}
        if(Press(EKeys::Tab))bHidden=!bHidden;
        if(Press(EKeys::F10)){BeginCapture(true);return;}
        if(Press(EKeys::F7)){ChooseTray(-1);SwitchPanel(10);return;}
        if(Shift && Press(EKeys::F9)){OpenReportOptions();return;}
        if(Press(EKeys::F9)){Note.Reset();bIncludeWorld=false;BeginCapture(false);return;}
        if(Press(EKeys::F8)){const bool Open=Panel!=9;ChooseTray(-1);if(Open)SwitchPanel(9);return;}
        if(Press(EKeys::G)||Press(EKeys::L)||Press(EKeys::O))
        {
            if(Panel==9)ChooseTray(-1);
            bHidden=false;bMenu=bNetworkOpen=false;
            if(Press(EKeys::O)){Layers.bOpen=!Layers.bOpen;Layers.Category=-1;bExpandedMap=false;}
            else if(Press(EKeys::G))OpenDirectory(TEXT("government"));
            else if(bInspector && SurveyPage==1)ChooseTray(-1);
            else {ChooseTray(-1);bInspector=true;SurveyPage=1;Overlay=TEXT("agriculture");bView=true;}
            return;
        }
        if(!County.Network.StartsWith(TEXT("Guest")))
        {
            if(Press(EKeys::F5))Action(TEXT("save"));
            if(!bLabPaused)
            {
                if(Press(EKeys::SpaceBar))Speed=Speed?0:ResumeSpeed;
                if(Press(EKeys::One))Speed=1;
                if(Press(EKeys::Two))Speed=3;
                if(Press(EKeys::Three))Speed=5;
                if(Press(EKeys::Four))Speed=10;
                if(Held(EKeys::LeftControl)||Held(EKeys::RightControl))
                {
                    if(Press(EKeys::Z))Action(TEXT("undo"));
                    if(Press(EKeys::Y))Action(TEXT("redo"));
                }
            }
        }
        if(Press(EKeys::Home)||Press(EKeys::End))FitMap();
        if(Press(EKeys::R)){ChooseTray(1);Select(TEXT("road"),TEXT("5"));}
        if(Press(EKeys::M)){ChooseTray(5);Select(Shift?TEXT("area"):TEXT("measure"));}
        if(Panel==1 && (StructMode==2 || StructMode==3))
        {
            auto& Lift=StructMode==2?BridgeHeight:TunnelDepth;
            Lift=FMath::Clamp(Lift+int(Press(EKeys::PageUp))-int(Press(EKeys::PageDown)),StructMode==2?3.:8.,60.);
        }
        if(Press(EKeys::LeftBracket))Brush=FMath::Max(24.,Brush*.8);
        if(Press(EKeys::RightBracket))Brush=FMath::Min(1600.,Brush*1.25);
    }
    if(!bOver)
    {
        double Steps=PC->GetInputAnalogKeyState(EKeys::MouseWheelAxis);
        if(Steps==0.)Steps=int(Press(EKeys::MouseScrollUp))-int(Press(EKeys::MouseScrollDown));
        if(Steps!=0.)Zoom(FMath::Pow(.78,FMath::Clamp(Steps,-12.,12.)));
    }
    AdvanceZoom(Dt);
    const FVector2D D=Mouse-Previous;
    const bool Drag=Held(EKeys::RightMouseButton);
    Orbit((Drag?D.X*.32:0.)+Dt*55.*(int(Held(EKeys::E))-int(Held(EKeys::Q))),Drag?D.Y*.34:0.);
    const double A=FMath::DegreesToRadians(Heading);
    const FVector2D Forward(FMath::Cos(A),-FMath::Sin(A)),Right(Forward.Y,-Forward.X);
    const double Width=VisibleSpan();
    const double Rate=FMath::Min(.1,Dt)*Width*(Shift?.58:.16);
    if(!EditingCount)Centre+=Rate*((int(Held(EKeys::W))-int(Held(EKeys::S)))*Forward+(int(Held(EKeys::D))-int(Held(EKeys::A)))*Right);
    if(Held(EKeys::MiddleMouseButton)) Centre+=(Forward*D.Y-Right*D.X)*Width*.00034;
    const double R=.5*Span;
    Centre.X=FMath::Clamp(Centre.X,R,County.Extent-R);
    Centre.Y=FMath::Clamp(Centre.Y,R,County.Extent-R);
    // Native tiles are snapped to a lattice. Compare to the last requested
    // camera, otherwise an idle view near a tile edge would refresh forever.
    if(FVector2D::Distance(Centre,LastCameraRequest)>Span*.125)bView=true;
    SetView();
    FVector Eye,Dir;
    bMapHit=PC->DeprojectScreenPositionToWorld(X,Y,Eye,Dir) && PickTerrain(Eye,Dir,Point);
}

bool ACountyHUD::PickTerrain(const FVector& Eye,const FVector& Dir,FVector2D& Hit) const
{
    // Clip to the editable tile first. At a shallow angle the eye can be
    // outside the region, and even an upward ray can strike a hillside.
    const double Half=County.Span*50.;
    double Start=0.,End=Eye.Size()+County.Span*150.+2000000.;
    for(int32 Axis=0;Axis<2;++Axis)
    {
        if(FMath::Abs(Dir[Axis])<1.e-10)
        {
            if(FMath::Abs(Eye[Axis])>Half)return false;
            continue;
        }
        const double A=(-Half-Eye[Axis])/Dir[Axis],B=(Half-Eye[Axis])/Dir[Axis];
        Start=FMath::Max(Start,FMath::Min(A,B));
        End=FMath::Min(End,FMath::Max(A,B));
        if(Start>=End)return false;
    }
    const auto Above=[&](double Distance)
    {
        const FVector P=Eye+Distance*Dir;
        return P.Z>100.*Landscape.Height(County.CX+P.X*.01,County.CY-P.Y*.01);
    };
    if(Half<=0. || !Above(Start))return false;
    const int32 Steps=FMath::Clamp(FMath::CeilToInt((End-Start)*Dir.Size2D()*County.Grid/Half),96,1500);
    double Low=Start;
    for(int32 I=1;I<=Steps;++I)
    {
        double High=FMath::Lerp(Start,End,double(I)/Steps);
        if(Above(High)){Low=High;continue;}
        for(int32 J=0;J<24;++J)
        {
            const double Mid=(Low+High)*.5;
            if(Above(Mid))Low=Mid;
            else High=Mid;
        }
        const FVector P=Eye+Dir*High;
        Hit=FVector2D(County.CX+P.X*.01,County.CY-P.Y*.01);
        return true;
    }
    return false;
}

void ACountyHUD::RunTest()
{
    const FString Dir=FPaths::ProjectSavedDir()/TEXT("CountyTests");
    if(!Link.Issue.IsEmpty() || Elapsed>180 || TestPhase<0)
    {
        if(bPartitionTest && TestPhase>=0)
            Message=FString::Printf(TEXT("Partition step %d, grid %d, %d proxies. "),TestPhase,County.Grid,ProxyCount)+Message;
        IFileManager::Get().MakeDirectory(*Dir,true);
        FFileHelper::SaveStringToFile(TEXT("FAIL ")+Message+Link.Issue,*(Dir/TEXT("result.txt")));
        FPlatformMisc::RequestExit(false);
        return;
    }
    if(!bReady||!bFresh||Link.IsBusy()||Queue.Num()||Elapsed<3||Elapsed<TestWait)return;
    if(bRoadTest){TestCrossing();return;}
    if(bSettlementTest){TestSettlements();return;}
    if(bSignalTest){TestSignal();return;}
    if(bToolsTest){if(!CapturePhase)TestTools();return;}
    if(bPartitionTest){TestPartition();return;}
    if(bTerrainTest){TestTerrain();return;}
    if(bMigrationTest)
    {
        // Read one explicitly supplied test copy. Never browse real player folders.
        IFileManager::Get().MakeDirectory(*Dir,true);
        switch(TestPhase++)
        {
        case 0: Action(TEXT("load"),TEXT(""),0,TEXT("Unity: Fixture.county")); break;
        case 1:
            ImportedRoads=County.Roads; ImportedFarms=County.Farms; ImportedResidents=County.Population;
            ImportedYaw=Heading;ImportedPitch=Tilt;
            if(!MiniMap || County.Seed.IsEmpty()){TestPhase=-1;Message=TEXT("Missing imported landscape");break;}
            Panel=6;
            FScreenshotRequest::RequestScreenshot(Dir/TEXT("Imported.png"),false,false);
            TestWait=Elapsed+1.; break;
        case 2:
            if(FParse::Param(FCommandLine::Get(),TEXT("CountyReference")))
            {
                const TCHAR* Cmd=FCommandLine::Get();
                FString Seed;
                if(!FParse::Value(Cmd,TEXT("RefMap="),Seed) || Seed!=County.Seed ||
                    !FParse::Value(Cmd,TEXT("RefX="),Centre.X) || !FParse::Value(Cmd,TEXT("RefZ="),Centre.Y) ||
                    !FParse::Value(Cmd,TEXT("RefYaw="),Heading) || !FParse::Value(Cmd,TEXT("RefPitch="),Tilt) ||
                    !FParse::Value(Cmd,TEXT("RefSpan="),Span) || !FMath::IsFinite(Span) || Span<28 || Span>County.Extent)
                {
                    TestPhase=-1; Message=TEXT("Invalid reference camera or mismatched map.");break;
                }
                bHidden=true;Action(TEXT("view"));break;
            }
            TestPhase=7;Action(TEXT("save"),TEXT(""),0,TEXT("Converted"));break;
        case 3:
            FScreenshotRequest::RequestScreenshot(Dir/TEXT("Reference.png"),false,false);
            TestWait=Elapsed+1.;break;
        case 4:
            Overlay=TEXT("arterials");Action(TEXT("view"),Overlay);break;
        case 5:
            FScreenshotRequest::RequestScreenshot(Dir/TEXT("Arterials.png"),false,false);
            TestWait=Elapsed+1.;break;
        case 6:
            Overlay.Reset();
            bHidden=false;Centre=Origin;Span=InitialSpan;
            Heading=ImportedYaw;Tilt=ImportedPitch;
            Action(TEXT("save"),TEXT(""),0,TEXT("Converted"));break;
        case 7: Action(TEXT("new"),TEXT("starter"));break;
        case 8: Action(TEXT("load"),TEXT(""),0,TEXT("Converted"));break;
        case 9:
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
            if(!MiniMap || OverviewRoads!=County.Roads || FMath::Abs(Centre.X/County.Extent-.625)>1.e-6 ||
                FMath::Abs(Centre.Y/County.Extent-.75)>1.e-6 || Span>25000. ||
                FMath::Max(FMath::Abs(County.CX-Centre.X),FMath::Abs(County.CY-Centre.Y))+Span*.5>County.Span*.5+.01)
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
