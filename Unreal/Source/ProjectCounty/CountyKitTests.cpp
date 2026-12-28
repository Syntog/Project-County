#include "CountyKitTests.h"

#include "Components/DynamicMeshComponent.h"
#include "Components/InstancedStaticMeshComponent.h"
#include "Components/SplineComponent.h"
#include "Dom/JsonObject.h"
#include "Dom/JsonValue.h"
#include "Engine/StaticMesh.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "GameFramework/Actor.h"
#include "UDynamicMesh.h"
#include "UObject/EnumProperty.h"
#include "UObject/StructOnScope.h"
#include "UObject/UnrealType.h"

namespace CountyKitTests
{
// The subscription binaries expose their Blueprint API without C++ headers.
// Use native parameter initialization and validate types before writing inputs.
AActor* Spawn(UWorld* World, const TCHAR* Path, const FVector& Location)
{
    UClass* Type = FindObject<UClass>(nullptr, Path);
    if (!Type || !Type->IsChildOf(AActor::StaticClass()) || Type->HasAnyClassFlags(CLASS_Abstract)) return nullptr;
    FActorSpawnParameters Params;
    Params.ObjectFlags |= RF_Transient;
    Params.SpawnCollisionHandlingOverride = ESpawnActorCollisionHandlingMethod::AlwaysSpawn;
    return World->SpawnActor<AActor>(Type, Location, FRotator::ZeroRotator, Params);
}

bool Invoke(AActor* Actor, FName Name)
{
    UFunction* Fn = Actor->FindFunction(Name);
    if (!Fn || Fn->NumParms != 0) return false;
    Actor->ProcessEvent(Fn, nullptr);
    return true;
}

USplineComponent* Loop(AActor* Block, FName Name)
{
    auto* Property = FindFProperty<FObjectProperty>(Block->GetClass(), Name);
    return Property ? Cast<USplineComponent>(Property->GetObjectPropertyValue_InContainer(Block)) : nullptr;
}

// Exercise the parcel-driven entry point separately from direct shell creation.
AActor* SpawnParcelBuilding(UObject* Lot, UClass* Style)
{
    UFunction* SpawnBuilding = Lot->FindFunction(TEXT("SpawnModularBuildingOnParcel"));
    if (!SpawnBuilding || !Style) return nullptr;
    auto* Look = FindFProperty<FClassProperty>(SpawnBuilding, TEXT("BuildingStyle"));
    auto* Return = CastField<FObjectProperty>(SpawnBuilding->GetReturnProperty());
    if (!Look || !Return || !Style->IsChildOf(Look->MetaClass)) return nullptr;
    FStructOnScope Args(SpawnBuilding);
    Look->SetObjectPropertyValue_InContainer(Args.GetStructMemory(), Style);
    Lot->ProcessEvent(SpawnBuilding, Args.GetStructMemory());
    return Cast<AActor>(Return->GetObjectPropertyValue_InContainer(Args.GetStructMemory()));
}

// Generate lots on the four sides of a 100 x 80 m block. Count only parcels
// with a real polygon, so a successful dispatch alone cannot pass the test.
int32 Subdivide(AActor* Block, UClass* Style, FJsonObject& Observations)
{
    USplineComponent* Outer = Loop(Block, TEXT("OuterLoop"));
    USplineComponent* ParcelLoop = Loop(Block, TEXT("ParcelGenerationSpline"));
    if (!Outer || !ParcelLoop) return 0;
    Outer->SetSplinePoints({{-5000,-4000,0},{5000,-4000,0},{5000,4000,0},{-5000,4000,0}},
                           ESplineCoordinateSpace::Local, false);
    for (int32 I = 0; I < 4; ++I) Outer->SetSplinePointType(I, ESplinePointType::Linear, false);
    Outer->SetClosedLoop(true);
    if (!Invoke(Block, TEXT("EnsureCounterClockwiseOrder")) || !Invoke(Block, TEXT("UpdateInnerLoopFromOuter")) ||
        !Invoke(Block, TEXT("UpdateParcelGenerationSpline")) || ParcelLoop->GetNumberOfSplinePoints() < 4) return 0;

    UFunction* Generate = Block->FindFunction(TEXT("GenerateParcelsOffset"));
    auto* Parcels = FindFProperty<FArrayProperty>(Block->GetClass(), TEXT("Parcels"));
    auto* Entry = Parcels ? CastField<FObjectProperty>(Parcels->Inner) : nullptr;
    if (!Generate || !Entry) return 0;
    auto* Params = FindFProperty<FStructProperty>(Generate, TEXT("Params"));
    if (!Params) return 0;
    FStructOnScope Args(Generate);
    auto Set = [&](FName Name, double Value)
    {
        auto* Field = FindFProperty<FDoubleProperty>(Params->Struct, Name);
        if (!Field) return false;
        Field->SetPropertyValue_InContainer(Params->ContainerPtrToValuePtr<void>(Args.GetStructMemory()), Value);
        return true;
    };
    if (!Set(TEXT("OffsetAmount"), 2200) || !Set(TEXT("MinParcelWidth"), 1200) ||
        !Set(TEXT("MaxParcelWidth"), 1800) || !Set(TEXT("WidthIrregularity"), 0)) return 0;
    Block->ProcessEvent(Generate, Args.GetStructMemory());

    TArray<TSharedPtr<FJsonValue>> Polygons;
    FScriptArrayHelper Lots(Parcels, Parcels->ContainerPtrToValuePtr<void>(Block));
    for (int32 I = 0; I < Lots.Num(); ++I)
    {
        UObject* Lot = Entry->GetObjectPropertyValue(Lots.GetRawPtr(I));
        if (!IsValid(Lot)) continue;
        auto* Points = FindFProperty<FArrayProperty>(Lot->GetClass(), TEXT("ShapePoints"));
        auto* Vertex = Points ? CastField<FStructProperty>(Points->Inner) : nullptr;
        if (!Vertex || Vertex->Struct != TBaseStructure<FVector>::Get()) continue;
        const auto& Ring = *Points->ContainerPtrToValuePtr<TArray<FVector>>(Lot);
        double TwiceArea = 0;
        for (int32 J = 0; J < Ring.Num(); ++J)
        {
            const FVector& A = Ring[J];
            const FVector& B = Ring[(J+1) % Ring.Num()];
            TwiceArea += A.X * B.Y - B.X * A.Y;
        }
        if (!FMath::IsFinite(TwiceArea) || FMath::Abs(TwiceArea) <= 20000) continue;
        if (Polygons.IsEmpty())
        {
            AActor* Building = SpawnParcelBuilding(Lot, Style);
            Observations.SetBoolField(TEXT("cityBLDParcelBuildingSpawned"), IsValid(Building));
            if (IsValid(Building)) Building->Tags.Add(TEXT("CountyTestParcelBuilding"));
        }
        TArray<TSharedPtr<FJsonValue>> Polygon;
        for (const FVector& Point : Ring)
        {
            TArray<TSharedPtr<FJsonValue>> XY{MakeShared<FJsonValueNumber>(Point.X), MakeShared<FJsonValueNumber>(Point.Y)};
            Polygon.Add(MakeShared<FJsonValueArray>(MoveTemp(XY)));
        }
        Polygons.Add(MakeShared<FJsonValueArray>(MoveTemp(Polygon)));
    }
    Observations.SetArrayField(TEXT("cityBLDParcels"), Polygons);
    return Polygons.Num();
}

bool AddFootprint(AActor* Building)
{
    UFunction* Add = Building->FindFunction(TEXT("AddAuthoredFloorPlate"));
    UFunction* Shell = Building->FindFunction(TEXT("AddAuthoredShellToPlate_GetIndex"));
    UFunction* Enable = Building->FindFunction(TEXT("SetUseAuthoredFloorPlates"));
    if (!Add || !Shell || !Enable || !Invoke(Building, TEXT("ClearAuthoredFloorPlates"))) return false;
    auto* Plate = CastField<FIntProperty>(Add->GetReturnProperty());
    auto* Index = FindFProperty<FIntProperty>(Shell, TEXT("PlateIndex"));
    auto* Points = FindFProperty<FArrayProperty>(Shell, TEXT("PerimeterVertices"));
    auto* Vertex = Points ? CastField<FStructProperty>(Points->Inner) : nullptr;
    auto* Result = CastField<FIntProperty>(Shell->GetReturnProperty());
    auto* Use = FindFProperty<FBoolProperty>(Enable, TEXT("bInUseAuthoredFloorPlates"));
    if (!Plate || !Index || !Result || !Use || !Vertex || Vertex->Struct != TBaseStructure<FVector2D>::Get()) return false;
    FStructOnScope Base(Add), Polygon(Shell), Mode(Enable);
    Building->ProcessEvent(Add, Base.GetStructMemory()); // Ground floor at 0 cm
    if (Plate->GetPropertyValue_InContainer(Base.GetStructMemory()) != 0) return false;
    Index->SetPropertyValue_InContainer(Polygon.GetStructMemory(), 0);
    *Points->ContainerPtrToValuePtr<TArray<FVector2D>>(Polygon.GetStructMemory()) =
        {{-320,-800},{320,-800},{320,800},{-320,800}};
    Building->ProcessEvent(Shell, Polygon.GetStructMemory());
    if (Result->GetPropertyValue_InContainer(Polygon.GetStructMemory()) != 0) return false;
    Use->SetPropertyValue_InContainer(Mode.GetStructMemory(), true);
    Building->ProcessEvent(Enable, Mode.GetStructMemory());
    return true;
}

bool BuildLowrise(AActor* Building, UClass* Style, FJsonObject& Observations)
{
    auto* Look = FindFProperty<FClassProperty>(Building->GetClass(), TEXT("Style"));
    auto* Height = FindFProperty<FFloatProperty>(Building->GetClass(), TEXT("BuildingHeight"));
    auto* Shape = FindFProperty<FArrayProperty>(Building->GetClass(), TEXT("ShapePoints"));
    auto* Vertex = Shape ? CastField<FStructProperty>(Shape->Inner) : nullptr;
    auto* Facades = FindFProperty<FBoolProperty>(Building->GetClass(), TEXT("bAllFloorsFacade"));
    auto* Params = FindFProperty<FStructProperty>(Building->GetClass(), TEXT("GenerationParameters"));
    if (!Look || !Height || !Style || !Style->IsChildOf(Look->MetaClass) || !Facades || !Params ||
        !Vertex || Vertex->Struct != TBaseStructure<FVector>::Get()) return false;
    auto* Floors = FindFProperty<FIntProperty>(Params->Struct, TEXT("NumFloors"));
    auto* Target = FindFProperty<FFloatProperty>(Params->Struct, TEXT("Height"));
    if (!Floors || !Target) return false;
    void* Generation = Params->ContainerPtrToValuePtr<void>(Building);
    if (auto* Mode = FindFProperty<FEnumProperty>(Params->Struct, TEXT("MeshGenerationType")); Mode && Mode->GetEnum())
    {
        UEnum* Types = Mode->GetEnum();
        void* Value = Mode->ContainerPtrToValuePtr<void>(Generation);
        int64 Initial = Mode->GetUnderlyingProperty()->GetSignedIntPropertyValue(Value);
        Observations.SetStringField(TEXT("cityBLDDefaultMeshMode"), Types->GetNameStringByValue(Initial));
        int64 Dynamic = Types->GetValueByNameString(TEXT("EBuildingMeshGenerationType::EBM_DynamicMeshComponent"));
        if (Dynamic != INDEX_NONE) Mode->GetUnderlyingProperty()->SetIntPropertyValue(Value, Dynamic);
        Observations.SetStringField(TEXT("cityBLDTestMeshMode"), Types->GetNameStringByValue(Mode->GetUnderlyingProperty()->GetSignedIntPropertyValue(Value)));
    }
    Floors->SetPropertyValue_InContainer(Generation, 2);
    Target->SetPropertyValue_InContainer(Generation, 700.f);
    // Supply the exposed footprint as well as the authored shell. This lab
    // has no associated street frontage, so all four sides use the facade.
    *Shape->ContainerPtrToValuePtr<TArray<FVector>>(Building) =
        {{-320,-800,0},{320,-800,0},{320,800,0},{-320,800,0}};
    Facades->SetPropertyValue_InContainer(Building, true);
    Look->SetObjectPropertyValue_InContainer(Building, Style);
    Height->SetPropertyValue_InContainer(Building, 700.f);
    return Invoke(Building, TEXT("GenerateModularBuilding"));
}

int32 MeasureBuilding(AActor* Building, FJsonObject& Observations)
{
    int32 Count = 0, Triangles = 0, StaticTriangles = 0, Visible = 0;
    TInlineComponentArray<UMeshComponent*> Meshes(Building, true);
    Observations.SetNumberField(TEXT("cityBLDMeshComponents"), Meshes.Num());
    if (auto* Stories = FindFProperty<FArrayProperty>(Building->GetClass(), TEXT("FloorHeights")))
        Observations.SetNumberField(TEXT("cityBLDFloorHeights"), FScriptArrayHelper(Stories, Stories->ContainerPtrToValuePtr<void>(Building)).Num());
    for (auto* Mesh : Meshes)
    {
        if (!Mesh->IsRegistered() || !Mesh->IsVisible()) continue;
        ++Visible;
        if (auto* Dynamic = Cast<UDynamicMeshComponent>(Mesh))
        {
            UDynamicMesh* Data = Dynamic->GetDynamicMesh();
            if (Data && Data->GetTriangleCount() > 0)
            {
                ++Count;
                Triangles += Data->GetTriangleCount();
            }
        }
        else if (auto* Static = Cast<UStaticMeshComponent>(Mesh); Static && Static->GetStaticMesh())
        {
            auto* Instances = Cast<UInstancedStaticMeshComponent>(Static);
            const int32 Copies = Instances ? Instances->GetInstanceCount() : 1;
            const int32 Faces = Static->GetStaticMesh()->GetNumTriangles(0);
            if (Faces > 0)
            {
                Count += Copies;
                StaticTriangles += Copies * Faces;
            }
        }
    }
    Observations.SetNumberField(TEXT("cityBLDLowriseDynamicTriangles"), Triangles);
    Observations.SetNumberField(TEXT("cityBLDLowriseStaticTriangles"), StaticTriangles);
    Observations.SetNumberField(TEXT("cityBLDVisibleComponents"), Visible);
    return Count;
}

bool Affects(AActor* Zone, FName Name)
{
    UFunction* Fn = Zone->FindFunction(Name);
    auto* Result = Fn ? CastField<FBoolProperty>(Fn->GetReturnProperty()) : nullptr;
    if (!Result) return false;
    FStructOnScope Args(Fn);
    Zone->ProcessEvent(Fn, Args.GetStructMemory());
    return Result->GetPropertyValue_InContainer(Args.GetStructMemory());
}

bool TestZone(AActor* Zone, FJsonObject& Observations, bool& AgentFilter)
{
    UFunction* Limit = Zone->FindFunction(TEXT("SetSpeedLimit"));
    UFunction* Density = Zone->FindFunction(TEXT("SetDensity"));
    if (!Limit || !Density) return false;
    auto* Speed = FindFProperty<FFloatProperty>(Limit, TEXT("NewSpeedLimit"));
    auto* SpeedValue = FindFProperty<FFloatProperty>(Zone->GetClass(), TEXT("SpeedLimit"));
    auto* Multiplier = FindFProperty<FFloatProperty>(Density, TEXT("NewMultiplier"));
    auto* DensityValue = FindFProperty<FFloatProperty>(Zone->GetClass(), TEXT("DensityMultiplier"));
    auto* Agents = FindFProperty<FEnumProperty>(Density, TEXT("NewAgents"));
    if (!Speed || !SpeedValue || !Multiplier || !DensityValue || !Agents || !Agents->GetEnum()) return false;
    Observations.SetBoolField(TEXT("crowdBLDZoneAPI"), true);
    int64 Walkers = Agents->GetEnum()->GetValueByNameString(TEXT("ECrowdBLDZoneAgents::Pedestrians"));
    Observations.SetNumberField(TEXT("crowdBLDPedestrianEnum"), Walkers);
    if (Walkers == INDEX_NONE) return false;
    FStructOnScope Traffic(Limit), Footfall(Density);
    Speed->SetPropertyValue_InContainer(Traffic.GetStructMemory(), 35.f);
    Zone->ProcessEvent(Limit, Traffic.GetStructMemory());
    const float ActualSpeed = SpeedValue->GetPropertyValue_InContainer(Zone);
    Observations.SetNumberField(TEXT("crowdBLDSpeedLimitKph"), ActualSpeed);
    const bool SpeedPedestrians = Affects(Zone, TEXT("AffectsPedestrians"));
    const bool SpeedVehicles = Affects(Zone, TEXT("AffectsVehicles"));
    Observations.SetBoolField(TEXT("crowdBLDSpeedAffectsPedestrians"), SpeedPedestrians);
    Observations.SetBoolField(TEXT("crowdBLDSpeedAffectsVehicles"), SpeedVehicles);
    // SetDensity updates the multiplier and agents only. Select the density
    // mode separately or this remains a vehicle-only speed limit zone.
    auto* Type = FindFProperty<FEnumProperty>(Zone->GetClass(), TEXT("ZoneType"));
    if (!Type || !Type->GetEnum()) return false;
    const int64 DensityMode = Type->GetEnum()->GetValueByNameString(TEXT("ECrowdBLDZoneType::Density"));
    if (DensityMode == INDEX_NONE) return false;
    Type->GetUnderlyingProperty()->SetIntPropertyValue(Type->ContainerPtrToValuePtr<void>(Zone), DensityMode);
    Multiplier->SetPropertyValue_InContainer(Footfall.GetStructMemory(), 0.5f);
    Agents->GetUnderlyingProperty()->SetIntPropertyValue(Agents->ContainerPtrToValuePtr<void>(Footfall.GetStructMemory()), Walkers);
    Zone->ProcessEvent(Density, Footfall.GetStructMemory());
    const float ActualDensity = DensityValue->GetPropertyValue_InContainer(Zone);
    auto* Target = FindFProperty<FEnumProperty>(Zone->GetClass(), TEXT("AffectedAgents"));
    const int64 ZoneMode = Type->GetUnderlyingProperty()->GetSignedIntPropertyValue(Type->ContainerPtrToValuePtr<void>(Zone));
    Observations.SetStringField(TEXT("crowdBLDZoneType"), Type->GetEnum()->GetNameStringByValue(ZoneMode));
    if (Target && Target->GetEnum())
    {
        const int64 Current = Target->GetUnderlyingProperty()->GetSignedIntPropertyValue(Target->ContainerPtrToValuePtr<void>(Zone));
        Observations.SetStringField(TEXT("crowdBLDAffectedAgents"), Target->GetEnum()->GetNameStringByValue(Current));
    }
    const bool Pedestrians = Affects(Zone, TEXT("AffectsPedestrians"));
    const bool Vehicles = Affects(Zone, TEXT("AffectsVehicles"));
    Observations.SetNumberField(TEXT("crowdBLDDensity"), ActualDensity);
    Observations.SetBoolField(TEXT("crowdBLDDensityAffectsPedestrians"), Pedestrians);
    Observations.SetBoolField(TEXT("crowdBLDDensityAffectsVehicles"), Vehicles);
    AgentFilter = SpeedVehicles && !SpeedPedestrians && Pedestrians && !Vehicles;
    return ActualSpeed == 35.f && ActualDensity == .5f && ZoneMode == DensityMode;
}

bool FitRoadZone(AActor* Zone, AActor* Road, FJsonObject& Observations)
{
    UFunction* Fit = Zone->FindFunction(TEXT("BuildFromRoad"));
    UFunction* Contains = Zone->FindFunction(TEXT("ContainsLocation"));
    if (!Fit || !Contains) return false;
    auto* Source = FindFProperty<FObjectProperty>(Fit, TEXT("InRoad"));
    auto* Start = FindFProperty<FFloatProperty>(Fit, TEXT("FromDistance"));
    auto* End = FindFProperty<FFloatProperty>(Fit, TEXT("ToDistance"));
    auto* Success = CastField<FBoolProperty>(Fit->GetReturnProperty());
    auto* Point = FindFProperty<FStructProperty>(Contains, TEXT("Location"));
    auto* Inside = CastField<FBoolProperty>(Contains->GetReturnProperty());
    if (!Source || !Road->IsA(Source->PropertyClass) || !Start || !End || !Success || !Inside ||
        !Point || Point->Struct != TBaseStructure<FVector>::Get()) return false;
    FStructOnScope Args(Fit);
    Source->SetObjectPropertyValue_InContainer(Args.GetStructMemory(), Road);
    Start->SetPropertyValue_InContainer(Args.GetStructMemory(), 600.f);
    End->SetPropertyValue_InContainer(Args.GetStructMemory(), 3000.f);
    Zone->ProcessEvent(Fit, Args.GetStructMemory());
    const bool Built = Success->GetPropertyValue_InContainer(Args.GetStructMemory());
    Observations.SetBoolField(TEXT("crowdBLDBuiltFromRoad"), Built);
    if (!Built) return false;
    auto Test = [&](FVector Position)
    {
        FStructOnScope Query(Contains);
        *Point->ContainerPtrToValuePtr<FVector>(Query.GetStructMemory()) = Position;
        Zone->ProcessEvent(Contains, Query.GetStructMemory());
        return Inside->GetPropertyValue_InContainer(Query.GetStructMemory());
    };
    const FVector Center = Zone->GetActorLocation();
    return Test(Center) && !Test(Center + FVector(50000,0,0));
}
}

void RunCountyKitTests(UWorld* World, TSharedRef<FJsonObject> Checks, TSharedRef<FJsonObject> Observations)
{
    using namespace CountyKitTests;
    UClass* Style = LoadObject<UClass>(nullptr,
        TEXT("/CityBLD/CityBLDSampleContent/Styles/BuildingStyles/BuildingStyle_Lowpoly_AmericanLowrise.BuildingStyle_Lowpoly_AmericanLowrise_C"),
        nullptr, LOAD_NoWarn);
    AActor* Block = Spawn(World, TEXT("/Script/CityBLDRuntime.CityBlock"), FVector(18000,0,0));
    const int32 Lots = Block ? Subdivide(Block, Style, *Observations) : 0;
    Observations->SetNumberField(TEXT("cityBLDParcelCount"), Lots);
    Checks->SetBoolField(TEXT("cityBLDSubdivision"), Lots > 1);

    AActor* Building = Spawn(World, TEXT("/Script/CityBLDRuntime.ModularBuildingActor"), FVector(0,0,14));
    const bool Footprint = Building && AddFootprint(Building);
    Checks->SetBoolField(TEXT("cityBLDFloorPlate"), Footprint);
    Observations->SetBoolField(TEXT("cityBLDLowriseStyleLoaded"), Style != nullptr);
    const bool Requested = Footprint && Style && BuildLowrise(Building, Style, *Observations);
    Observations->SetBoolField(TEXT("cityBLDGenerateRequested"), Requested);
    if (Requested)
    {
        Building->Tags.Add(TEXT("CountyTestLowrise"));
        Observations->SetNumberField(TEXT("cityBLDImmediateMeshes"), MeasureBuilding(Building, *Observations));
    }
}

void CollectCountyKitResults(UWorld* World, TSharedRef<FJsonObject> Checks, TSharedRef<FJsonObject> Observations)
{
    using namespace CountyKitTests;
    int32 Meshes = 0, ParcelMeshes = 0;
    AActor* Road = nullptr;
    UClass* RoadClass = FindObject<UClass>(nullptr, TEXT("/Script/RoadBLDRuntime.DynamicRoad"));
    for (TActorIterator<AActor> It(World); It; ++It)
    {
        if (It->ActorHasTag(TEXT("CountyTestLowrise"))) Meshes = MeasureBuilding(*It, *Observations);
        if (It->ActorHasTag(TEXT("CountyTestParcelBuilding")))
        {
            auto Metrics = MakeShared<FJsonObject>();
            ParcelMeshes = MeasureBuilding(*It, *Metrics);
            Observations->SetObjectField(TEXT("cityBLDParcelBuilding"), Metrics);
        }
        if (RoadClass && It->IsA(RoadClass)) Road = *It;
    }
    Observations->SetNumberField(TEXT("cityBLDLowriseMeshCount"), Meshes);
    Observations->SetNumberField(TEXT("cityBLDParcelMeshCount"), ParcelMeshes);
    Observations->SetBoolField(TEXT("cityBLDParcelRendered"), ParcelMeshes > 0);
    Checks->SetBoolField(TEXT("cityBLDLowrise"), Meshes > 0);

    AActor* Zone = Spawn(World, TEXT("/Script/CrowdBLDRuntime.CrowdBLDZone"), FVector(0,18000,0));
    Observations->SetBoolField(TEXT("crowdBLDZoneSpawned"), Zone != nullptr);
    bool Edited = false, Containment = false, AgentFilter = false;
    if (Zone)
    {
        if (Road && Checks->HasField(TEXT("roadBLDExtend36m")) && Checks->GetBoolField(TEXT("roadBLDExtend36m")))
            Containment = FitRoadZone(Zone, Road, *Observations);
        Edited = TestZone(Zone, *Observations, AgentFilter);
    }
    Checks->SetBoolField(TEXT("crowdBLDZoneControls"), Edited);
    Checks->SetBoolField(TEXT("crowdBLDRoadZoneContainment"), Containment);
    Checks->SetBoolField(TEXT("crowdBLDPedestrianFilter"), AgentFilter);
    if (Zone) Zone->Destroy();
}
