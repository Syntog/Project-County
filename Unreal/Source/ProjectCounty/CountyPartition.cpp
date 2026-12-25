#include "CountyGame.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "Engine/GameViewportClient.h"
#include "LandscapeComponent.h"
#include "LandscapeStreamingProxy.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"
#include "WorldPartition/WorldPartition.h"
#include "WorldPartition/WorldPartitionSubsystem.h"
#include "WorldPartition/WorldPartitionStreamingSource.h"

bool ACountyPlayerController::GetStreamingSourcesInternal(TArray<FWorldPartitionStreamingSource>& Sources) const
{
    if(FocusRadius<=0)return false;
    auto& Source=Sources.AddDefaulted_GetRef();
    Source.Name=TEXT("CountyFocus");
    Source.Location=FocusLocation;
    Source.TargetState=EStreamingSourceTargetState::Activated;
    Source.bForce2D=true;
    auto& Circle=Source.Shapes.AddDefaulted_GetRef();
    Circle.bUseGridLoadingRange=false;
    Circle.Radius=FocusRadius;
    return true;
}

bool ACountyHUD::PartitionReady() const
{
    const auto* World=GetWorld();
    const auto* Partition=World?World->GetWorldPartition():nullptr;
    return Partition && Partition->IsInitialized() && Partition->IsStreamingEnabled() &&
        World->GetMapName().EndsWith(TEXT("AlpinePass"));
}

void ACountyHUD::UpdatePartition()
{
    if(!bPartitionAvailable)return;
    auto* PC=Cast<ACountyPlayerController>(GetOwningPlayerController());
    if(!PC)return;
    // A 505 by 505 display frame is supplied only for the ungraded Alpine
    // tile. Outside it, or after a brush edit, restore editable ground.
    bNativeActive=bPartitionCounty && bNativeEnabled && County.Ok && County.NaturalView &&
        County.Network.IsEmpty() && !bReplay && County.Grid==505 && County.Span==10000 &&
        County.CX==132000 && County.CY==232000 && County.Seed==AlpineRecipe();
    PC->FocusLocation=GamePosition(Centre);
    PC->FocusRadius=bNativeActive?float(FMath::Clamp(Span*86.,165000.,860000.)):0.f;
    ProxyCount=0;
    uint64 Mask=0;
    for(TActorIterator<ALandscapeStreamingProxy> It(GetWorld());It;++It)
    {
        ALandscapeStreamingProxy* Proxy=*It;
        uint64 Bits=0;
        if(bNativeActive)
        {
            for(const ULandscapeComponent* C:Proxy->LandscapeComponents)
            {
                if(!C||!C->IsRegistered()||C->ComponentSizeQuads!=63)continue;
                const FIntPoint Base=C->GetSectionBase();
                if(Base.X<0||Base.Y<0||Base.X>441||Base.Y>441||Base.X%63||Base.Y%63)continue;
                Bits|=uint64(1)<<(Base.Y/63*8+Base.X/63);
            }
        }
        const bool Visible=Bits!=0 && Proxy->LandscapeComponents.Num()==4 && FMath::CountBits(Bits)==4;
        if(Proxy->IsHidden()==Visible)Proxy->SetActorHiddenInGame(!Visible);
        if(Proxy->GetActorEnableCollision()!=Visible)Proxy->SetActorEnableCollision(Visible);
        if(Visible){Mask|=Bits;++ProxyCount;}
    }
    NativeCoverage=Mask;
    Landscape.SetCoverage(Mask);
}

FString ACountyHUD::PartitionStatus() const
{
    if(!bPartitionAvailable)return TEXT("Editable terrain  /  map not cooked");
    if(!bPartitionCounty)return TEXT("Editable terrain");
    if(!bNativeActive)return TEXT("Editable terrain  /  live simulation");
    return FString::Printf(TEXT("World Partition  /  %d of 16 loaded"),ProxyCount);
}

// Runs only in an isolated --test player directory. Require actual spatial
// load / unload and collision, not just a map name or streaming setting.
void ACountyHUD::TestPartition()
{
    const FString Dir=FPaths::ProjectSavedDir()/TEXT("CountyTests");
    auto Fail=[this](const FString& Why){Message=Why;TestPhase=-1;};
    if(!bPartitionAvailable){Fail(TEXT("No streaming World Partition Alpine Pass map."));return;}
    auto* Subsystem=GetWorld()->GetSubsystem<UWorldPartitionSubsystem>();
    if(!Subsystem){Fail(TEXT("No streaming subsystem."));return;}
    const bool Settled=Subsystem->IsAllStreamingCompleted() && Subsystem->IsStreamingCompleted(GetOwningPlayerController());
    auto Move=[this](double DX,double DY,double Width)
    {
        Centre=FVector2D(132000.+DX,232000.+DY);Span=Width;Tilt=52;
        SetView();UpdatePartition();TestWait=Elapsed+1.25;
    };
    auto Capture=[&](const TCHAR* File)
    {
        FScreenshotRequest::RequestScreenshot(Dir/File,false,false);
        TestWait=Elapsed+.8;
    };
    auto Probe=[&]()
    {
        const FVector Target=GamePosition(Centre);
        FHitResult Hit;
        if(!GetWorld()->LineTraceSingleByChannel(Hit,Target+FVector(0,0,700000),Target-FVector(0,0,700000),ECC_Visibility)
            || !Cast<ALandscapeStreamingProxy>(Hit.GetActor()))return false;
        return FMath::Abs(Target.Z-Hit.ImpactPoint.Z)<1000.;
    };
    auto Record=[&](const TCHAR* Step)
    {
        const FString Row=FString::Printf(TEXT("%s %d %016llx\n"),Step,ProxyCount,(unsigned long long)NativeCoverage);
        FFileHelper::SaveStringToFile(Row,*(Dir/TEXT("cells.txt")),FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM,
            &IFileManager::Get(),FILEWRITE_Append);
    };
    switch(TestPhase)
    {
    case 0:
        bHidden=true;Action(TEXT("new"),TEXT("alpine"));break;
    case 1:
        if(!bNativeActive){Fail(TEXT("Alpine display frame was not selected."));return;}
        if(!Settled || ProxyCount!=16 || NativeCoverage!=MAX_uint64)return;
        Record(TEXT("overview"));TestWait=Elapsed+1;break;
    case 2:Capture(TEXT("Native.png"));break;
    case 3:Move(-3250,3250,1150);break;
    case 4:
        if(!Settled || ProxyCount==16 || !ProxyCount)return;
        if(!(NativeCoverage&1) || !Probe()){Fail(TEXT("Northwest Landscape collision did not match."));return;}
        FirstCoverage=NativeCoverage;Record(TEXT("northwest"));Capture(TEXT("Northwest.png"));break;
    case 5:Action(TEXT("tick"),TEXT(""),1.);break;
    case 6:
        if(!bNativeActive || NativeCoverage!=FirstCoverage){Fail(TEXT("Clock lost the active landscape."));return;}
        Action(TEXT("save"),TEXT(""),0,TEXT("NativeTest"));break;
    case 7:Action(TEXT("load"),TEXT(""),0,TEXT("NativeTest"));break;
    case 8:
        if(!bNativeActive || Centre!=FVector2D(128750,235250) || Span!=1150){Fail(TEXT("Native camera did not reload."));return;}
        if(!Settled || NativeCoverage!=FirstCoverage)return;
        Move(3250,-3250,1150);break;
    case 9:
        if(!Settled || ProxyCount==16 || !ProxyCount || NativeCoverage==FirstCoverage)return;
        if((NativeCoverage&1) || !(NativeCoverage&(uint64(1)<<63)) || !Probe()){Fail(TEXT("Southeast Landscape collision did not match."));return;}
        Record(TEXT("southeast"));Capture(TEXT("Southeast.png"));break;
    case 10:
        Move(0,0,10000);break;
    case 11:
        if(!Settled || NativeCoverage!=MAX_uint64)return;
        Record(TEXT("return"));Overlay=TEXT("slope");Action(TEXT("view"),Overlay);break;
    case 12:
        if(bNativeActive || NativeCoverage || Landscape.HasGroundMaps()){Fail(TEXT("Native surface covered the overlay."));return;}
        Overlay.Empty();Action(TEXT("view"));break;
    case 13:
        if(!Settled||NativeCoverage!=MAX_uint64)return;
        Point=Centre;Action(TEXT("raise"));break;
    case 14:
        if(bNativeActive || NativeCoverage || County.Grid!=129){Fail(TEXT("Brush did not hand off to editable terrain."));return;}
        Action(TEXT("save"),TEXT(""),0,TEXT("EditedTest"));break;
    case 15:Action(TEXT("load"),TEXT(""),0,TEXT("EditedTest"));break;
    default:
        if(!Settled)return;
        if(bNativeActive||NativeCoverage||County.Grid!=129){Fail(TEXT("Sculpted ground was replaced."));return;}
        Record(TEXT("edited"));
        FFileHelper::SaveStringToFile(FString::Printf(TEXT("PASS roads=%d farms=%d shapes=%d"),
            County.Roads,County.Farms,County.Shapes.Num()),*(Dir/TEXT("partition.txt")));
        FPlatformMisc::RequestExit(false);return;
    }
    ++TestPhase;
}
