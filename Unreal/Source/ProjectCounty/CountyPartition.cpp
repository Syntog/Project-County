#include "CountyGame.h"
#include "CountyNativeCollision.h"
#include "CountyNativeHeights.h"
#include "Components/SceneComponent.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "Engine/GameViewportClient.h"
#include "LandscapeComponent.h"
#include "LandscapeHeightfieldCollisionComponent.h"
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

// The partition index is cooked once at a 10 km reference scale. Like
// the camera, the Landscape lives in the current simulation window's
// local coordinates. Reuse the actual streamed actors, never the old
// elevation data, when the window moves to another part of the county.
void ACountyHUD::PreparePartition()
{
    const auto& Grid=Landscape.NativeGrid();
    bNativeActive=bPartitionCounty && bNativeEnabled && County.NaturalView && Grid.Samples.Num()==505*505;
    if(!bNativeActive || (NativeHash==Grid.Hash && NativeSpacing==Grid.Spacing))return;
    NativeProxies.Reset();
    NativeSpacing=Grid.Spacing;
    NativeHash=Grid.Hash;
}

void ACountyHUD::UpdatePartition()
{
    if(!bPartitionAvailable)return;
    auto* PC=Cast<ACountyPlayerController>(GetOwningPlayerController());
    if(!PC)return;
    const auto& Grid=Landscape.NativeGrid();
    const double ReferenceScale=bNativeActive?10000./County.Span:1.;
    PC->FocusLocation=FVector((Centre.X-County.CX)*100.*ReferenceScale,
        (County.CY-Centre.Y)*100.*ReferenceScale,0.);
    PC->FocusRadius=bNativeActive?float(FMath::Clamp(Span*86.*ReferenceScale,165000.,860000.)):0.f;
    ProxyCount=0;
    uint64 Mask=0;
    for(auto It=NativeProxies.CreateIterator();It;++It)
        if(!It->IsValid())It.RemoveCurrent();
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
        // A single-valued Landscape cannot represent an opening under rock.
        // Use the matching cut mesh for only those proxies intersecting a cut.
        bool Visible=Bits!=0 && !(Bits&Landscape.ExcavatedCells()) &&
            Proxy->LandscapeComponents.Num()==4 && FMath::CountBits64(Bits)==4;
        if(Visible && !NativeProxies.Contains(Proxy))
        {
            // Only refresh a complete proxy. Its four components must agree
            // before the matching pieces of the fallback surface are retired.
            const FIntPoint Offset=Proxy->GetSectionBase();
            const FVector Location((Offset.X-252)*NativeSpacing,(Offset.Y-252)*NativeSpacing,Grid.OriginZ);
            const FVector Scale(NativeSpacing,NativeSpacing,Grid.Unit*128.);
            auto* Root=Proxy->GetRootComponent();
            if(!Root || Root->GetAttachParent())Visible=false;
            else
            {
                const FTransform Transform(FQuat::Identity,Location,Scale);
                if(!Transform.Equals(Proxy->GetActorTransform()))
                {
                    // Static Landscape components cannot use MoveComponent.
                    // The local window is rebased atomically with replacement
                    // render and physics data on the game thread.
                    Root->SetRelativeTransform_Direct(Transform);
                    Root->UpdateComponentToWorld(EUpdateTransformFlags::SkipPhysicsUpdate,ETeleportType::TeleportPhysics);
                }
                Proxy->SetActorEnableCollision(true);
                Visible=CountyNativeCollision::Update(Proxy,Grid.Samples) &&
                    CountyNativeHeights::Update(Proxy,Grid);
                if(Visible)NativeProxies.Add(Proxy);
            }
        }
        if(!Visible)NativeProxies.Remove(Proxy);
        // PCW21 keeps the streamed Landscape collision. Draw its matching
        // live mesh so the cooked Alpine Pass material cannot erase TL8 biomes.
        const bool bDrawProxy=Visible && !County.UsesLabTerrain();
        if(Proxy->IsHidden()==bDrawProxy)Proxy->SetActorHiddenInGame(!bDrawProxy);
        if(Proxy->GetActorEnableCollision()!=Visible)Proxy->SetActorEnableCollision(Visible);
        if(!Visible)
        {
            // Landscape builds its Chaos heightfield directly. Turning off the
            // actor alone can leave the old tile in suspension queries after a
            // rebase. Retire the shapes, keeping cooked samples for the next
            // CountyNativeCollision::Update when the proxy becomes visible.
            for(ULandscapeHeightfieldCollisionComponent* Component:Proxy->CollisionComponents)
                if(IsValid(Component) && Component->IsPhysicsStateCreated() &&
                   !Component->IsAsyncCreatePhysicsStateRunning() && !Component->IsAsyncDestroyPhysicsStateRunning())
                    Component->DestroyPhysicsState();
        }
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
    if(!ProxyCount)return TEXT("World Partition  /  awaiting cells");
    return FString::Printf(TEXT("World Partition  /  %d cells  /  %.1f km"),ProxyCount,County.Span*.001);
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
    auto Probe=[&](double Tolerance=1000.)
    {
        const FVector Target=GamePosition(Centre);
        FHitResult Hit;
        const bool Found=GetWorld()->LineTraceSingleByChannel(Hit,Target+FVector(0,0,1500000),
            Target-FVector(0,0,1500000),ECC_Visibility) && Cast<ALandscapeStreamingProxy>(Hit.GetActor());
        const FString Row=FString::Printf(TEXT("%d at %.2f %.2f width %.2f grid %d terrain %.4f collision %.4f native %d\n"),
            TestPhase,Centre.X,Centre.Y,County.Span,County.Grid,Target.Z*.01,Hit.ImpactPoint.Z*.01,Found?1:0);
        FFileHelper::SaveStringToFile(Row,*(Dir/TEXT("elevations.txt")),FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM,
            &IFileManager::Get(),FILEWRITE_Append);
        return Found && FMath::Abs(Target.Z-Hit.ImpactPoint.Z)<Tolerance;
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
        if(bNativeActive || NativeCoverage || County.NaturalView || !Landscape.HasGroundMaps())
            {Fail(TEXT("Analysis needs a visible textured survey surface."));return;}
        Overlay.Empty();Action(TEXT("view"));break;
    case 13:
        if(!Settled||NativeCoverage!=MAX_uint64)return;
        TestGround=Landscape.Height(Centre.X,Centre.Y);
        Point=Centre;Action(TEXT("raise"));break;
    case 14:
        if(!Settled)return;
        if(!bNativeActive || NativeCoverage!=MAX_uint64 || County.Grid!=505 ||
            Landscape.Height(Centre.X,Centre.Y)<=TestGround+.01 || !Probe(10.))
            {Fail(TEXT("Native collision did not follow the brush."));return;}
        TestGround=Landscape.Height(Centre.X,Centre.Y);
        Action(TEXT("save"),TEXT(""),0,TEXT("EditedTest"));break;
    case 15:Action(TEXT("load"),TEXT(""),0,TEXT("EditedTest"));break;
    case 16:
        if(!Settled || NativeCoverage!=MAX_uint64)return;
        if(!bNativeActive || FMath::Abs(Landscape.Height(Centre.X,Centre.Y)-TestGround)>.01 || !Probe(10.))
            {Fail(FString::Printf(TEXT("Sculpted ground changed from %.3f to %.3f on reload."),
                TestGround,Landscape.Height(Centre.X,Centre.Y)));return;}
        Record(TEXT("edited"));
        AlpineVista(2);TestWait=Elapsed+.8;break;
    case 17:
        if(!Settled || !ProxyCount)return;
        if(!bNativeActive || County.Grid!=169 || County.CX<700000 || !Probe(100.))
            {Fail(TEXT("Native ground missing at High Lakes."));return;}
        Record(TEXT("lakes"));Capture(TEXT("HighLakes.png"));break;
    case 18:case 20:case 22:case 24:
    {
        const int32 Corner=(TestPhase-18)/2;
        Span=1024;Tilt=47;
        Centre=FVector2D(Corner&1?County.Extent-512:512,Corner&2?County.Extent-512:512);
        Action(TEXT("view"));TestWait=Elapsed+.6;break;
    }
    case 19:case 21:case 23:case 25:
    {
        if(!Settled || !ProxyCount)return;
        const TCHAR* Edge[]={TEXT("mapSW"),TEXT("mapSE"),TEXT("mapNW"),TEXT("mapNE")};
        const int32 Corner=(TestPhase-19)/2;
        if(!bNativeActive || County.Grid!=169 || County.Span!=1536 ||
            FMath::Abs(County.CX-Centre.X)!=256 || FMath::Abs(County.CY-Centre.Y)!=256 || !Probe(15.))
            {Fail(FString(TEXT("Map edge collision failed at "))+Edge[Corner]);return;}
        Record(Edge[Corner]);break;
    }
    case 26:
        Span=County.Extent;Centre=FVector2D(Span*.5,Span*.5);Tilt=89;
        Action(TEXT("view"));TestWait=Elapsed+.8;break;
    case 27:
        if(!Settled || NativeCoverage!=MAX_uint64)return;
        if(!bNativeActive || County.Span!=County.Extent || !Probe(20.))
            {Fail(TEXT("Full map landscape failed."));return;}
        Record(TEXT("full"));Capture(TEXT("FullMap.png"));break;
    case 28:Action(TEXT("new"),TEXT("starter"));break;
    case 29:
        if(!Settled || !ProxyCount)return;
        if(!bNativeActive || County.Roads<1 || !Probe(20.))
            {Fail(TEXT("Roaded county did not activate native ground."));return;}
        Record(TEXT("town"));
        ImportedRoads=County.Roads;
        First=Centre+FVector2D(-300,160);Point=Centre+FVector2D(300,160);bFirst=true;
        Action(TEXT("road"),TEXT("5"));bFirst=false;break;
    case 30:
        if(!Settled)return;
        if(County.Roads!=ImportedRoads+1)
            {Fail(TEXT("Expected one new street on native ground. ")+County.Status);return;}
        if(!bNativeActive || !ProxyCount || !Probe(20.))
            {Fail(TEXT("Road building lost native collision."));return;}
        Record(TEXT("road"));
        // Include the town perimeter, beyond the starter street camera.
        Span=2400;Tilt=60;Layers.Reset();Action(TEXT("view"));TestWait=Elapsed+.6;break;
    case 31:
        if(!Settled || !ProxyCount)return;
        FirstCoverage=NativeCoverage;
        TestGround=Landscape.Height(Centre.X,Centre.Y);
        Capture(TEXT("SettlementOff.png"));break;
    case 32:
        Layers.Decode(TEXT("cities"));Action(TEXT("view"));break;
    case 33:case 35:
    {
        if(!Settled)return;
        const bool TownLines=County.Shapes.ContainsByPredicate([](const FCountyShape& S)
            {return S.Type==TEXT("stroke") && S.Color==0x8cfadb;});
        if(TownLines!=(TestPhase==33)){Fail(TEXT("Settlement outlines did not toggle."));return;}
        if(!County.NaturalView || !bNativeActive || NativeCoverage!=FirstCoverage || Landscape.RebuiltGround() ||
            !Landscape.HasDetailedGround() ||
            Landscape.Height(Centre.X,Centre.Y)!=TestGround || !Probe(20.))
            {Fail(TEXT("Toggling settlements replaced the ground or changed coverage."));return;}
        if(TestPhase==33)Capture(TEXT("SettlementOn.png"));
        else Capture(TEXT("SettlementRestored.png"));
        break;
    }
    case 34:
        Layers.Reset();Action(TEXT("view"));break;
    default:
        FFileHelper::SaveStringToFile(FString::Printf(TEXT("PASS roads=%d farms=%d shapes=%d"),
            County.Roads,County.Farms,County.Shapes.Num()),*(Dir/TEXT("partition.txt")));
        FPlatformMisc::RequestExit(false);return;
    }
    ++TestPhase;
}
