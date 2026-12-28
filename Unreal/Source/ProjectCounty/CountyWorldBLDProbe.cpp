#include "CountyWorldBLDProbe.h"

#include "CountyKitTests.h"
#include "CountyRoadBLDTest.h"
#include "Camera/CameraActor.h"
#include "Components/InstancedStaticMeshComponent.h"
#include "Components/SplineComponent.h"
#include "Dom/JsonObject.h"
#include "Engine/Canvas.h"
#include "Engine/GameViewportClient.h"
#include "Engine/StaticMesh.h"
#include "Engine/Texture2D.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "GameFramework/PlayerController.h"
#include "HAL/FileManager.h"
#include "Interfaces/IPluginManager.h"
#include "Materials/MaterialInterface.h"
#include "Misc/CommandLine.h"
#include "Misc/EngineVersion.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"
#include "Modules/ModuleManager.h"
#include "ProceduralMeshComponent.h"
#include "Serialization/JsonSerializer.h"
#include "TimerManager.h"
#include "WorldBLDDynamicMeshGenerator.h"
#include "WorldBLDGeoCenteringUtils.h"
#include "WorldBLDKitElementComponent.h"
#include "WorldBLDPrefab.h"
#include "WorldBLDRuntimeUtilsLibrary.h"
#if PLATFORM_WINDOWS
#include "Windows/WindowsHWrapper.h"
#endif

namespace
{
using FUtils = UWorldBLDRuntimeUtilsLibrary;
constexpr int LabWidth = 1440, LabHeaderHeight = 66, LabFooterHeight = 94, LabHeight = LabHeaderHeight + LabFooterHeight;

// A closed service loop with two 20 m straights. All distances are in cm.
TArray<FVector> Track(double Radius, double Z)
{
    TArray<FVector> Points;
    for (int32 Side : {1, -1})
    {
        for (int32 I = 0; I <= 24; ++I)
        {
            const double Angle = UE_DOUBLE_PI * I / 24.;
            Points.Emplace(Side * Radius * FMath::Cos(Angle),
                Side * (1000. + Radius * FMath::Sin(Angle)), Z);
        }
    }
    return Points;
}

double Area(const TArray<FVector>& Ring)
{
    double TwiceArea = 0;
    for (int32 I = 0; I < Ring.Num(); ++I)
        TwiceArea += FVector::CrossProduct(Ring[I], Ring[(I+1) % Ring.Num()]).Z;
    return FMath::Abs(TwiceArea) * .5;
}

// Draw exactly the triangles WorldBLD produced. Validate coverage independently
// against the two input polygons so a filled-in island cannot pass this probe.
bool DrawPolygon(UProceduralMeshComponent* Mesh, UMaterialInterface* Material,
    int32 Section, const TArray<FVector>& Outline, const TArray<TArray<FVector>>& Holes,
    FColor Color, FJsonObject* Report = nullptr)
{
    auto* Generator = NewObject<UWorldBLDDynamicMeshGenerator>(Mesh->GetOwner());
    Generator->AddDelaunayTriangulatedPolygonWithHoles(Material, Outline, Holes);
    const FMeshDescription* Data = Generator->GetMeshDescription();
    if (!Data || !Data->Triangles().Num()) return false;

    FProcMeshSection Output;
    double ActualArea = 0;
    for (FTriangleID Id : Data->Triangles().GetElementIDs())
    {
        const int32 First = Output.ProcVertexBuffer.Num();
        for (FVertexID Vertex : Data->GetTriangleVertices(Id))
        {
            auto& Point = Output.ProcVertexBuffer.AddDefaulted_GetRef();
            Point.Position = FVector(Data->GetVertexPosition(Vertex));
            Point.Normal = FVector::UpVector;
            Point.Color = FLinearColor::FromSRGBColor(Color).ToFColor(false);
            Output.SectionLocalBox += Point.Position;
        }
        const auto& V = Output.ProcVertexBuffer;
        const double Cross = FVector::CrossProduct(V[First+1].Position - V[First].Position,
            V[First+2].Position - V[First].Position).Z;
        ActualArea += FMath::Abs(Cross) * .5;
        Output.ProcIndexBuffer.Add(First);
        Output.ProcIndexBuffer.Add(First + (Cross > 0 ? 2 : 1));
        Output.ProcIndexBuffer.Add(First + (Cross > 0 ? 1 : 2));
    }
    const double ExpectedArea = Area(Outline) - (Holes.IsEmpty() ? 0. : Area(Holes[0]));
    Mesh->SetProcMeshSection(Section, Output);
    Mesh->SetMaterial(Section, Material);
    if (Report)
    {
        FJsonObject& Observations = *Report;
        Observations.SetNumberField(TEXT("asphaltTriangles"), Data->Triangles().Num());
        Observations.SetNumberField(TEXT("asphaltAreaM2"), ActualArea / 10000.);
        Observations.SetNumberField(TEXT("expectedAsphaltAreaM2"), ExpectedArea / 10000.);
        // WorldBLD 1.5 implements the static mesh bake under WITH_EDITOR.
        Observations.SetBoolField(TEXT("worldBLDCreateMeshReturnedStaticMesh"),
            Generator->CreateMesh(Mesh->GetOwner(), NAME_None, RF_Transient) != nullptr);
    }
    return FMath::IsNearlyEqual(ActualArea, ExpectedArea, ExpectedArea * .0001);
}

bool BuildSurface(UProceduralMeshComponent* Mesh, UMaterialInterface* Material,
    int32 Section, double Outside, double Inside, double Z, FColor Color, FJsonObject& Observations)
{
    TArray<TArray<FVector>> Holes;
    if (Inside > 0) Holes.Add(Track(Inside, Z));
    return DrawPolygon(Mesh, Material, Section, Track(Outside, Z), Holes,
        Color, Section == 0 ? &Observations : nullptr);
}

// Recenter both local and world-space outputs, then inset each lot slightly so
// neighboring polygons have a visible seam. The JSON retains the raw points.
bool DrawParcels(UWorld* World, FJsonObject& Observations)
{
    const TArray<TSharedPtr<FJsonValue>>* Lots = nullptr;
    if (!Observations.TryGetArrayField(TEXT("cityBLDParcels"), Lots) || Lots->Num() < 2) return false;
    FBox Bounds(ForceInit);
    TArray<TArray<FVector>> Shapes;
    for (const auto& Lot : *Lots)
    {
        auto& Shape = Shapes.AddDefaulted_GetRef();
        for (const auto& Vertex : Lot->AsArray())
        {
            const auto& XY = Vertex->AsArray();
            if (XY.Num()!=2) return false;
            FVector Point(XY[0]->AsNumber(), XY[1]->AsNumber(), 0);
            if (Shape.IsEmpty() || !Shape.Last().Equals(Point, .01)) Shape.Add(Point);
            Bounds += Point;
        }
        if (Shape.Num()>2 && Shape[0].Equals(Shape.Last(), .01)) Shape.Pop();
        if (Shape.Num()<3) return false;
    }
    auto* Material = LoadObject<UMaterialInterface>(nullptr, TEXT("/Game/CountySurface.CountySurface"));
    auto* Actor = World->SpawnActor<AActor>();
    if (!Material || !Actor) return false;
    auto* Mesh = NewObject<UProceduralMeshComponent>(Actor);
    Actor->SetRootComponent(Mesh);
    Mesh->SetCollisionEnabled(ECollisionEnabled::NoCollision);
    Mesh->RegisterComponent();
    Actor->SetActorLocation(FVector(18000, 0, 10));
    const FColor Colors[] = {FColor(30,91,100),FColor(55,128,123),FColor(56,101,130),FColor(77,138,114)};
    int32 Rendered = 0;
    for (int32 I = 0; I < Shapes.Num(); ++I)
    {
        auto& Ring = Shapes[I];
        const FVector Center = FBox(Ring).GetCenter();
        for (auto& Vertex : Ring) Vertex = FMath::Lerp(Vertex, Center, .035) - Bounds.GetCenter();
        if (DrawPolygon(Mesh, Material, I, Ring, {}, Colors[I % 4])) ++Rendered;
    }
    Observations.SetNumberField(TEXT("cityBLDRenderedLots"), Rendered);
    return Rendered == Shapes.Num();
}

void RunLoop(UWorld* World, FJsonObject& Checks, FJsonObject& Observations)
{
    auto* Prefab = World->SpawnActor<AWorldBLDPrefab>(FVector(130, 230, 0), FRotator::ZeroRotator);
    const bool Ready = Prefab && Prefab->GetRootComponent() && Prefab->KitElementComponent &&
        Prefab->KitElementComponent->IsRegistered();
    Checks.SetBoolField(TEXT("spawnPrefabWithKitComponent"), Ready);
    if (!Ready) return;

    const auto Points = Track(600, 8);
    // Invoke these with valid inputs and report the game-world guard separately
    // from the tests on components constructed using the engine.
    Observations.SetBoolField(TEXT("worldBLDAddedClosedSpline"),
        FUtils::AddClosedLinearSplineToActor(Prefab, Points) != nullptr);
    Observations.SetBoolField(TEXT("worldBLDAddedInstancedMesh"),
        FUtils::AddInstancedMeshComponentToActor(Prefab) != nullptr);

    auto* Spline = NewObject<USplineComponent>(Prefab);
    Spline->SetupAttachment(Prefab->GetRootComponent());
    Spline->RegisterComponent();
    Spline->SetSplinePoints(Points, ESplineCoordinateSpace::World, false);
    Spline->SetClosedLoop(true, false);
    FUtils::SetAllSplinePointTypesToLinear(Spline);
    bool Stable = FWorldBLDGeoCenteringUtils::CenterActorOnSplineBoundsXY(Prefab, Spline, {Spline});
    for (int32 I = 0; I < Points.Num(); ++I)
        Stable &= Spline->GetLocationAtSplinePoint(I, ESplineCoordinateSpace::World).Equals(Points[I], .1);
    Checks.SetBoolField(TEXT("recenterPreservedSpline"), Stable && Prefab->GetActorLocation().IsNearlyZero(.1));

    const double RawArea = FUtils::ApproximateSurfaceAreaOfClosedSpline(Spline);
    Observations.SetNumberField(TEXT("worldBLDSplineAreaRaw"), RawArea);
    Observations.SetNumberField(TEXT("splineAreaCm2"), Area(Points));
    Observations.SetNumberField(TEXT("splineAreaRatio"), RawArea / Area(Points));
    FVector Hit;
    const bool Crosses = FUtils::SegmentIntersection2D(Points[24], Points[25],
        FVector(-900, 0, 8), FVector(900, 0, 8), Hit);
    Checks.SetBoolField(TEXT("segmentIntersection"), Crosses && Hit.Equals(FVector(-600, 0, 8), .1));

    auto* Mesh = NewObject<UProceduralMeshComponent>(Prefab);
    Mesh->SetupAttachment(Prefab->GetRootComponent());
    Mesh->SetCollisionEnabled(ECollisionEnabled::NoCollision);
    Mesh->RegisterComponent();
    auto* Material = LoadObject<UMaterialInterface>(nullptr, TEXT("/Game/CountySurface.CountySurface"));
    Checks.SetBoolField(TEXT("delaunayAsphaltWithHole"), Material &&
        BuildSurface(Mesh, Material, 0, 800, 400, 5, FColor(42, 50, 58), Observations));
    Checks.SetBoolField(TEXT("delaunayIslandAndEdges"), Material &&
        BuildSurface(Mesh, Material, 1, 377, 0, 12, FColor(66, 121, 89), Observations) &&
        BuildSurface(Mesh, Material, 2, 400, 377, 14, FColor(217, 210, 192), Observations) &&
        BuildSurface(Mesh, Material, 3, 823, 800, 14, FColor(217, 210, 192), Observations));
    Checks.SetBoolField(TEXT("countyProceduralSections"), Mesh->IsRegistered() && Mesh->GetNumSections() == 4);

    // The plugin produces local frames, UE owns the instanced renderer.
    FSplineSamplingParams Params;
    Params.SamplingMode = ESplineSampleMode::Uniform;
    Params.SamplingDistance = Spline->GetSplineLength() / 32.f;
    Params.StartDistance = Params.SamplingDistance * .5f;
    TArray<FTransform> Samples;
    FUtils::SampleSplineToTransforms(Spline, Params, Samples);
    Observations.SetNumberField(TEXT("laneMarkSamples"), Samples.Num());
    auto* Marks = NewObject<UInstancedStaticMeshComponent>(Prefab);
    Marks->SetupAttachment(Prefab->GetRootComponent());
    Marks->SetCollisionEnabled(ECollisionEnabled::NoCollision);
    Marks->SetStaticMesh(LoadObject<UStaticMesh>(nullptr, TEXT("/Engine/BasicShapes/Cube.Cube")));
    Marks->SetCastShadow(false);
    Marks->SetMaterial(0, LoadObject<UMaterialInterface>(nullptr,
        TEXT("/Engine/BasicShapes/BasicShapeMaterial.BasicShapeMaterial")));
    Marks->RegisterComponent();
    int32 Placed = 0;
    for (FTransform Sample : Samples)
    {
        const FVector P = Sample.GetLocation();
        const double R = FVector2D(P.X, FMath::Max(0., FMath::Abs(P.Y) - 1000.)).Size();
        if (!FMath::IsNearlyEqual(R, 600., 2.)) continue;
        Sample.SetScale3D(FVector(1.20, .14, .02));
        if (Marks->AddInstance(Sample) != INDEX_NONE) ++Placed;
    }
    Checks.SetBoolField(TEXT("uniformSplineSampling"), Placed == 32 && Samples.Num() == 32);
    Checks.SetBoolField(TEXT("discoverInstancedLaneMarks"), Marks->GetStaticMesh() &&
        Marks->GetInstanceCount() == 32 && FUtils::GetInstancedMeshComponentsFromActor(Prefab).Contains(Marks));
}
}

void ACountyWorldBLDLabHUD::ShowReadings(const FJsonObject& Checks, const FJsonObject& Observations)
{
#if PLATFORM_WINDOWS
    // Like the county HUD, use the installed Windows typeface. Cache both
    // strips in a single texture so drawing the lab does no per-frame layout.
    BITMAPINFO Info{};
    Info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    Info.bmiHeader.biWidth = LabWidth;
    Info.bmiHeader.biHeight = -LabHeight;
    Info.bmiHeader.biPlanes = 1;
    Info.bmiHeader.biBitCount = 32;
    HDC DC = CreateCompatibleDC(nullptr);
    if (!DC) return;
    void* Pixels = nullptr;
    HBITMAP Image = CreateDIBSection(DC, &Info, DIB_RGB_COLORS, &Pixels, nullptr, 0);
    if (Image && Pixels)
    {
        auto PreviousImage = SelectObject(DC, Image);
        auto* Colors = static_cast<FColor*>(Pixels);
        for (int I = 0; I < LabWidth * LabHeight; ++I) Colors[I] = FColor(17, 30, 40);
        SetBkMode(DC, TRANSPARENT);
        const COLORREF White = RGB(244, 248, 249), Muted = RGB(164, 189, 204);
        const COLORREF Amber = RGB(255, 194, 100), Green = RGB(116, 224, 177);
        auto Text = [&](int X, int Y, int Size, COLORREF Tint, const FString& Line)
        {
            HFONT Font = CreateFontW(-Size, 0, 0, 0, FW_MEDIUM, 0, 0, 0, DEFAULT_CHARSET,
                OUT_TT_PRECIS, CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY, DEFAULT_PITCH, L"Bahnschrift");
            auto PreviousFont = SelectObject(DC, Font);
            SetTextColor(DC, Tint);
            TextOutW(DC, X, Y, *Line, Line.Len());
            SelectObject(DC, PreviousFont);
            DeleteObject(Font);
        };
        auto Verified = [&](const TCHAR* Key) {
            bool Value = false;
            return Checks.TryGetBoolField(Key, Value) && Value;
        };
        auto Count = [&](const TCHAR* Key) {
            int32 Value = 0;
            Observations.TryGetNumberField(Key, Value);
            return Value;
        };
        Text(32, 16, 29, White, TEXT("WorldBLD runtime lab"));
        Text(330, 23, 17, Muted, UE_BUILD_SHIPPING ? TEXT("UE 5.9   /   SHIPPING") : TEXT("UE 5.9   /   EDITOR"));
        Text(585, 22, 18, White, TEXT("1   Loop          2   Parcels          3   Road"));
        Text(1296, 22, 18, White, TEXT("ESC   Exit lab"));
        if (Checks.Values.IsEmpty()) Text(32, LabHeaderHeight + 31, 22, Muted, TEXT("Generating geometry and testing kit controls..."));
        else
        {
            int32 Passed = 0;
            for (const auto& Item : Checks.Values) Passed += Item.Value->AsBool() ? 1 : 0;
            Text(1020, 21, 20, Passed == Checks.Values.Num() ? Green : Amber,
                FString::Printf(TEXT("%d of %d checks passed"), Passed, Checks.Values.Num()));
            auto Column = [&](int X, bool Success, const TCHAR* Label, const FString& Value)
            {
                Text(X, LabHeaderHeight + 17, 16, Success ? Green : Amber, Label);
                Text(X, LabHeaderHeight + 44, 21, White, Value);
            };
            Column(32, Verified(TEXT("delaunayAsphaltWithHole")), TEXT("WORLDBLD   /   LOOP"),
                FString::Printf(TEXT("%d asphalt triangles"), Count(TEXT("asphaltTriangles"))));
            const int32 Faces = Count(TEXT("roadBLDSweepTriangles"));
            Column(374, Verified(TEXT("roadBLDAutomaticMesh")), TEXT("ROADBLD   /   TRIANGLES"),
                FString::Printf(TEXT("%d swept   /   %d automatic"), Faces,
                    Count(TEXT("roadBLDDynamicTriangles")) + Count(TEXT("roadBLDStaticTriangles"))));
            Column(730, Verified(TEXT("cityBLDLowrise")) && Verified(TEXT("cityBLDSubdivision")), TEXT("CITYBLD   /   LOWRISE"),
                FString::Printf(TEXT("%d lots   /   %d meshes"), Count(TEXT("cityBLDParcelCount")), Count(TEXT("cityBLDLowriseMeshCount"))));
            const bool Zone = Verified(TEXT("crowdBLDZoneControls"));
            Column(1080, Zone, TEXT("CROWDBLD   /   ZONE TEST"),
                Zone ? TEXT("Speed and density verified") : TEXT("Controls unverified"));
        }
        GdiFlush();
        for (int I = 0; I < LabWidth * LabHeight; ++I) Colors[I].A = 255;
        const TConstArrayView64<uint8> Bytes(static_cast<uint8*>(Pixels), LabWidth * LabHeight * 4);
        Readings = UTexture2D::CreateTransient(LabWidth, LabHeight, PF_B8G8R8A8, NAME_None, Bytes);
        if (Readings) Readings->UpdateResource();
        SelectObject(DC, PreviousImage);
    }
    if (Image) DeleteObject(Image);
    DeleteDC(DC);
#endif
}

void ACountyWorldBLDLabHUD::DrawHUD()
{
    Super::DrawHUD();
    if (!GIsEditor && PlayerOwner && PlayerOwner->WasInputKeyJustPressed(EKeys::Escape))
        FPlatformMisc::RequestExit(false);
    if (PlayerOwner)
    {
        int32 View = PlayerOwner->WasInputKeyJustPressed(EKeys::One) ? 1 :
            PlayerOwner->WasInputKeyJustPressed(EKeys::Two) ? 2 :
            PlayerOwner->WasInputKeyJustPressed(EKeys::Three) ? 3 : 0;
        if (View) SelectLabView(View);
    }
    if (!Canvas) return;
    if (!Readings) ShowReadings(FJsonObject(), FJsonObject());
    if (!Readings) return;
    const float Scale = FMath::Min(Canvas->SizeX / float(LabWidth), Canvas->SizeY / 810.f);
    const float X = (Canvas->SizeX - LabWidth * Scale) * .5f;
    auto Strip = [&](float Y, float Start, float Height)
    {
        if (X > 0) DrawRect(FLinearColor::FromSRGBColor(FColor(17, 30, 40)), 0, Y, Canvas->SizeX, Height * Scale);
        DrawTexture(Readings, X, Y, LabWidth * Scale, Height * Scale, 0, Start / LabHeight, 1, Height / LabHeight);
    };
    Strip(0, 0, LabHeaderHeight);
    Strip(Canvas->SizeY - LabFooterHeight * Scale, LabHeaderHeight, LabFooterHeight);
}

void ACountyWorldBLDLabHUD::SelectLabView(int32 View)
{
    if (!PlayerOwner) return;
    AActor* Camera = PlayerOwner->GetViewTarget();
    if (!Camera || !Camera->ActorHasTag(TEXT("WorldBLDLabCamera"))) return;
    const FVector Focus(View == 2 ? 18000. : View == 3 ? -8500. : 0., 0, 0);
    const FVector Offset = View == 2 ? FVector(-1400, 0, 16500) : View == 3 ? FVector(-2420,-1450,2710) : FVector(-3100,-1000,2500);
    Camera->SetActorLocationAndRotation(Focus + Offset, (FVector(0,0,150) - Offset).Rotation());
}

ACountyWorldBLDProbeMode::ACountyWorldBLDProbeMode()
{
    DefaultPawnClass = nullptr;
    HUDClass = ACountyWorldBLDLabHUD::StaticClass();
}

void ACountyWorldBLDProbeMode::StartPlay()
{
    Super::StartPlay();
    UWorld* World = GetWorld();
    auto Report = MakeShared<FJsonObject>();
    auto Checks = MakeShared<FJsonObject>();
    auto Observations = MakeShared<FJsonObject>();
    Report->SetObjectField(TEXT("checks"), Checks);
    Report->SetObjectField(TEXT("observations"), Observations);
    Report->SetBoolField(TEXT("editorBuild"), WITH_EDITOR != 0);
    Report->SetBoolField(TEXT("shippingBuild"), UE_BUILD_SHIPPING != 0);
    Report->SetStringField(TEXT("engineVersion"), FEngineVersion::Current().ToString());
    Report->SetStringField(TEXT("map"), World->GetOutermost()->GetName());
    const auto Plugin = IPluginManager::Get().FindPlugin(TEXT("WorldBLD"));
    Report->SetStringField(TEXT("pluginVersion"), Plugin ? Plugin->GetDescriptor().VersionName : TEXT("unknown"));
    auto Versions = MakeShared<FJsonObject>();
    for (const auto* Name : {TEXT("RoadBLD"), TEXT("CityBLD"), TEXT("CrowdBLD"), TEXT("TwinBLD")})
    {
        const auto Kit = IPluginManager::Get().FindPlugin(Name);
        if (Kit) Versions->SetStringField(Name, Kit->GetDescriptor().VersionName);
    }
    Report->SetObjectField(TEXT("kitDescriptors"), Versions);
    for (const auto* Name : {TEXT("WorldBLDBootstrap"), TEXT("WorldBLDRuntime"), TEXT("RoadBLDRuntime"),
        TEXT("ClothoidsModule"), TEXT("CityBLDRuntime"), TEXT("CrowdBLDRuntime")})
        Checks->SetBoolField(Name, FModuleManager::Get().IsModuleLoaded(Name));
    for (const auto* Name : {TEXT("WorldBLDEditor"), TEXT("RoadBLDEditorToolkit"), TEXT("CityBLDEditor"),
        TEXT("CrowdBLDEditor"), TEXT("TwinBLDEditor")})
        Observations->SetBoolField(Name, FModuleManager::Get().IsModuleLoaded(Name));

    APlayerController* PC = World->GetFirstPlayerController();
    ACameraActor* Camera = nullptr;
    for (TActorIterator<ACameraActor> It(World); It; ++It)
        if (It->ActorHasTag(TEXT("WorldBLDLabCamera"))) { Camera = *It; break; }
    if (PC && Camera) PC->SetViewTarget(Camera);
    Checks->SetBoolField(TEXT("labCamera"), PC && Camera && PC->GetViewTarget() == Camera);

    RunLoop(World, *Checks, *Observations);
    RunCountyKitTests(World, Checks, Observations);
    Checks->SetBoolField(TEXT("cityBLDParcelDisplay"), DrawParcels(World, *Observations));
    RunCountyRoadBLDTest(World, Checks, Observations);
    int32 View = 1;
    FParse::Value(FCommandLine::Get(), TEXT("WorldBLDView="), View);
    if (PC)
        if (auto* HUD = Cast<ACountyWorldBLDLabHUD>(PC->GetHUD())) HUD->SelectLabView(View);
    // RoadBLD can enqueue work across frames. Sample the outcome after giving
    // the game thread time to process it, without blocking the editor or render.
    FTimerHandle Collect;
    GetWorldTimerManager().SetTimer(Collect, FTimerDelegate::CreateWeakLambda(this,
        [World, Report, Checks, Observations] {
            CollectCountyKitResults(World, Checks, Observations);
            CollectCountyRoadBLDResults(World, Observations);
            Checks->SetBoolField(TEXT("roadBLDAutomaticMesh"),
                Observations->GetNumberField(TEXT("roadBLDStaticTriangles")) +
                Observations->GetNumberField(TEXT("roadBLDDynamicTriangles")) > 0);
            for (const TCHAR* Key : {TEXT("roadBLDSweepVerified"), TEXT("roadBLDSweepRegistered"), TEXT("roadBLDSweepTrace")})
            {
                bool Success = false;
                Checks->SetBoolField(Key, Observations->TryGetBoolField(Key, Success) && Success);
            }
            if (auto* Controller = World->GetFirstPlayerController())
                if (auto* HUD = Cast<ACountyWorldBLDLabHUD>(Controller->GetHUD()))
                    HUD->ShowReadings(*Checks, *Observations);
            bool Passed = true;
            for (const auto& Item : Checks->Values) Passed &= Item.Value->AsBool();
            Report->SetBoolField(TEXT("passed"), Passed);
            FString Path, Json;
            if (!FParse::Value(FCommandLine::Get(), TEXT("WorldBLDReport="), Path))
                Path = FPaths::ProjectSavedDir() / TEXT("CountyTests/WorldBLD.json");
            if (FPaths::GetExtension(Path).Equals(TEXT("json"), ESearchCase::IgnoreCase))
            {
                IFileManager::Get().MakeDirectory(*FPaths::GetPath(Path), true);
                FJsonSerializer::Serialize(Report, TJsonWriterFactory<>::Create(&Json));
                if (!FFileHelper::SaveStringToFile(Json, *Path, FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM))
                    UE_LOG(LogTemp, Error, TEXT("Unable to save WorldBLD probe report at %s"), *Path);
            }
        }), 3.5f, false);
    FString ImagePath;
    FTimerHandle Shot, Exit;
    if (FParse::Value(FCommandLine::Get(), TEXT("WorldBLDScreenshot="), ImagePath) &&
        FPaths::GetExtension(ImagePath).Equals(TEXT("png"), ESearchCase::IgnoreCase))
    {
        IFileManager::Get().MakeDirectory(*FPaths::GetPath(ImagePath), true);
        GetWorldTimerManager().SetTimer(Shot, [ImagePath] {
            FScreenshotRequest::RequestScreenshot(ImagePath, false, false);
        }, 4.5f, false);
    }
    if (!GIsEditor && FParse::Param(FCommandLine::Get(), TEXT("WorldBLDAutoExit")))
        GetWorldTimerManager().SetTimer(Exit, [] { FPlatformMisc::RequestExit(false); }, 6.f, false);
}
