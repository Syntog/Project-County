#include "CountyRoadBLDTest.h"

#include "ProceduralMeshComponent.h"
#include "Components/DynamicMeshComponent.h"
#include "Components/InstancedStaticMeshComponent.h"
#include "Dom/JsonObject.h"
#include "Engine/StaticMesh.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "Materials/MaterialInterface.h"
#include "TimerManager.h"
#include "UDynamicMesh.h"
#include "UObject/StructOnScope.h"
#include "UObject/UnrealType.h"

// RoadBLD 1.8.9 is binary only. Use the public Blueprint functions, with
// Unreal's own parameter storage and type checks instead of guessing an ABI.
namespace CountyRoadBLDTest
{
constexpr double TestX=-8500.; // Separate from the visible county mesh comparison.
constexpr double TestZ=25.;

AActor* AddRoad(AActor* Network,UObject* Preset)
{
    auto* Fn=Network->FindFunction(TEXT("AddRoadToRoadNetwork"));
    if(!Fn || Fn->NumParms!=3)return nullptr;
    auto* Style=FindFProperty<FObjectProperty>(Fn,TEXT("Style"));
    auto* Height=FindFProperty<FDoubleProperty>(Fn,TEXT("Height"));
    auto* Result=CastField<FObjectProperty>(Fn->GetReturnProperty());
    if(!Style || !Preset->IsA(Style->PropertyClass) || !Height || !Result)return nullptr;
    FStructOnScope Args(Fn);
    auto* Data=Args.GetStructMemory();
    Style->SetObjectPropertyValue_InContainer(Data,Preset);
    Height->SetPropertyValue_InContainer(Data,TestZ);
    Network->ProcessEvent(Fn,Data);
    return Cast<AActor>(Result->GetObjectPropertyValue_InContainer(Data));
}

bool SetLength(AActor* Road,double Length,FString& Error)
{
    auto* Fn=Road->FindFunction(TEXT("ReplaceControlSplineFromAuthoringPoints"));
    if(!Fn || Fn->NumParms!=3)return false;
    auto* Points=FindFProperty<FArrayProperty>(Fn,TEXT("AuthoringPoints"));
    auto* Point=Points?CastField<FStructProperty>(Points->Inner):nullptr;
    auto* Message=FindFProperty<FStrProperty>(Fn,TEXT("OutError"));
    auto* Accepted=CastField<FBoolProperty>(Fn->GetReturnProperty());
    if(!Point || !Message || !Accepted)return false;
    auto* Position=FindFProperty<FStructProperty>(Point->Struct,TEXT("WorldPosition"));
    if(!Position || Position->Struct!=TBaseStructure<FVector>::Get())return false;
    FStructOnScope Args(Fn);
    auto* Data=Args.GetStructMemory();
    FScriptArrayHelper Values(Points,Points->ContainerPtrToValuePtr<void>(Data));
    for(double Y:{-Length*.5,Length*.5})
    {
        auto* Entry=Values.GetRawPtr(Values.AddValue());
        *Position->ContainerPtrToValuePtr<FVector>(Entry)=FVector(TestX,Y,TestZ);
    }
    Road->ProcessEvent(Fn,Data);
    Error=Message->GetPropertyValue_InContainer(Data);
    return Accepted->GetPropertyValue_InContainer(Data);
}

double ReadLength(UObject* Object,FName Method)
{
    auto* Fn=Object->FindFunction(Method);
    if(!Fn || Fn->NumParms!=1)return -1.;
    auto* Value=CastField<FDoubleProperty>(Fn->GetReturnProperty());
    if(!Value)return -1.;
    FStructOnScope Args(Fn);
    Object->ProcessEvent(Fn,Args.GetStructMemory());
    const double Length=Value->GetPropertyValue_InContainer(Args.GetStructMemory());
    return FMath::IsFinite(Length)?Length:-1.;
}

int32 LaneCount(AActor* Road)
{
    auto* Fn=Road->FindFunction(TEXT("GetAllLanes"));
    if(!Fn || Fn->NumParms!=1)return -1;
    auto* Array=CastField<FArrayProperty>(Fn->GetReturnProperty());
    auto* Lane=Array?CastField<FObjectProperty>(Array->Inner):nullptr;
    if(!Lane)return -1;
    FStructOnScope Args(Fn);
    Road->ProcessEvent(Fn,Args.GetStructMemory());
    FScriptArrayHelper Lanes(Array,Array->ContainerPtrToValuePtr<void>(Args.GetStructMemory()));
    int32 Valid=0;
    for(int32 I=0;I<Lanes.Num();++I)
        if(IsValid(Lane->GetObjectPropertyValue(Lanes.GetRawPtr(I))))++Valid;
    return Valid;
}

// A separate lower-level path for a road whose automatic network rebuild
// produces no RoadGeo. Sample the edited reference line and ask RoadBLD's
// own sweep function to make a 7 m cross section on the resulting path.
template<typename T>
TArray<T>* StructArray(UFunction* Fn,uint8* Data,FName Name)
{
    auto* Array=FindFProperty<FArrayProperty>(Fn,Name);
    auto* Inner=Array?CastField<FStructProperty>(Array->Inner):nullptr;
    return Inner && Inner->Struct==TBaseStructure<T>::Get()?Array->ContainerPtrToValuePtr<TArray<T>>(Data):nullptr;
}

void SweepRoad(AActor* Road,FJsonObject& Report)
{
    auto* Utils=FindObject<UClass>(nullptr,TEXT("/Script/RoadBLDRuntime.RoadBLDDynamicMeshUtils"));
    auto* Fn=Utils?Utils->FindFunctionByName(TEXT("AppendSweepPolylineToDynamicMeshInRanges")):nullptr;
    auto* Position=Road->FindFunction(TEXT("GetWorldPositionAtDistance"));
    Report.SetBoolField(TEXT("roadBLDSweepAvailable"),Fn && Position);
    if(!Fn || Fn->NumParms!=8 || !Position || Position->NumParms!=2)return;
    auto* Target=FindFProperty<FObjectProperty>(Fn,TEXT("TargetMesh"));
    auto* Local=FindFProperty<FStructProperty>(Fn,TEXT("PolyLineTransform"));
    auto* Distances=FindFProperty<FArrayProperty>(Fn,TEXT("SampleDistances"));
    auto* Distance=FindFProperty<FDoubleProperty>(Position,TEXT("Distance"));
    auto* Point=CastField<FStructProperty>(Position->GetReturnProperty());
    if(!Target || Target->PropertyClass!=UDynamicMesh::StaticClass() ||
       !Local || Local->Struct!=TBaseStructure<FTransform>::Get() ||
       !Distances || !CastField<FDoubleProperty>(Distances->Inner) ||
       !Distance || !Point || Point->Struct!=TBaseStructure<FVector2D>::Get())return;
    FStructOnScope Args(Fn),Query(Position);
    auto* Data=Args.GetStructMemory();
    auto* Ranges=StructArray<FVector2D>(Fn,Data,TEXT("GenerationRanges"));
    auto* Samples=StructArray<FTransform>(Fn,Data,TEXT("Samples"));
    auto* Profile=StructArray<FVector2D>(Fn,Data,TEXT("ProfilePoints"));
    if(!Ranges || !Samples || !Profile)return;
    Ranges->Emplace(0.,3600.);
    Profile->Emplace(-350.,0.);
    Profile->Emplace(0.,0.);
    Profile->Emplace(350.,0.);
    *Local->ContainerPtrToValuePtr<FTransform>(Data)=FTransform::Identity;
    double MaxError=0.;
    for(int32 D=0;D<=3600;D+=400)
    {
        Distance->SetPropertyValue_InContainer(Query.GetStructMemory(),D);
        Road->ProcessEvent(Position,Query.GetStructMemory());
        const auto XY=*Point->ContainerPtrToValuePtr<FVector2D>(Query.GetStructMemory());
        if(XY.ContainsNaN())return;
        MaxError=FMath::Max(MaxError,(XY-FVector2D(TestX,D-1800.)).Size());
        Samples->Emplace(FRotator(0,90,0),FVector(XY,TestZ));
        Distances->ContainerPtrToValuePtr<TArray<double>>(Data)->Add(D);
    }
    Report.SetNumberField(TEXT("roadBLDCenterlineErrorCm"),MaxError);
    if(MaxError>1.)return;
    auto* Mesh=NewObject<UDynamicMesh>(Road);
    if(!Mesh)return;
    Target->SetObjectPropertyValue_InContainer(Data,Mesh);
    Utils->GetDefaultObject()->ProcessEvent(Fn,Data);
    FProcMeshSection Section;
    Section.bEnableCollision=true;
    double Area=0.;
    Mesh->ProcessMesh([&](const UE::Geometry::FDynamicMesh3& Geometry)
    {
        // Use the plugin's actual output. Orient each flat face for UE and
        // give it a consistent normal, without relying on debug render modes.
        for(int32 Index:Geometry.TriangleIndicesItr())
        {
            Area+=Geometry.GetTriArea(Index);
            const auto Face=Geometry.GetTriangle(Index);
            const uint32 Start=Section.ProcVertexBuffer.Num();
            for(int32 Vertex:{Face.A,Face.B,Face.C})
            {
                auto& V=Section.ProcVertexBuffer.AddDefaulted_GetRef();
                V.Position=Geometry.GetVertex(Vertex);
                V.Normal=FVector::UpVector;
                V.Color=FColor(6,8,11);
                Section.SectionLocalBox+=V.Position;
            }
            const auto& V=Section.ProcVertexBuffer;
            const bool Reverse=FVector::CrossProduct(V[Start+1].Position-V[Start].Position,
                V[Start+2].Position-V[Start].Position).Z>0;
            Section.ProcIndexBuffer.Append({Start,Start+(Reverse?2:1),Start+(Reverse?1:2)});
        }
    });
    Report.SetNumberField(TEXT("roadBLDSweepTriangles"),Mesh->GetTriangleCount());
    Report.SetNumberField(TEXT("roadBLDSweepAreaM2"),Area/10000.);
    Report.SetBoolField(TEXT("roadBLDSweepVerified"),FMath::IsNearlyEqual(Area,2520000.,100.));
    if(Mesh->GetTriangleCount()==0)return;
    auto* Surface=NewObject<UProceduralMeshComponent>(Road);
    Surface->ComponentTags.Add(TEXT("CountyRoadSweep"));
    Surface->SetCollisionEnabled(ECollisionEnabled::QueryOnly);
    Surface->SetCollisionResponseToAllChannels(ECR_Block);
    Surface->SetMaterial(0,LoadObject<UMaterialInterface>(nullptr,TEXT("/Game/CountySurface.CountySurface")));
    Surface->SetCastShadow(false);
    Surface->RegisterComponent();
    Surface->SetProcMeshSection(0,Section);
    Report.SetBoolField(TEXT("roadBLDSweepRegistered"),Surface->IsRegistered());
    auto* Base=LoadObject<UMaterialInterface>(nullptr,TEXT("/Engine/BasicShapes/BasicShapeMaterial.BasicShapeMaterial"));
    if(!Base)return;
    // These paint strips are county geometry, independent of the mesh test.
    auto* Paint=NewObject<UInstancedStaticMeshComponent>(Road);
    Paint->SetCollisionEnabled(ECollisionEnabled::NoCollision);
    Paint->SetStaticMesh(LoadObject<UStaticMesh>(nullptr,TEXT("/Engine/BasicShapes/Cube.Cube")));
    Paint->SetCastShadow(false);
    Paint->SetMaterial(0,Base);
    Paint->RegisterComponent();
    for(int32 Side:{-1,1})
        Paint->AddInstance(FTransform(FQuat::Identity,FVector(TestX+Side*320.,0,TestZ+1.),FVector(.12,36,.02)));
    for(int32 D=-1500;D<=1500;D+=600)
        Paint->AddInstance(FTransform(FQuat::Identity,FVector(TestX,D,TestZ+1.),FVector(.12,3,.02)));
}

bool Rebuild(AActor* Network,AActor* Road,bool Preview)
{
    auto* Fn=Network->FindFunction(TEXT("RebuildRoadNetworkIncremental"));
    if(!Fn || Fn->NumParms!=3)return false;
    auto* Modified=FindFProperty<FArrayProperty>(Fn,TEXT("ModifiedRoads"));
    auto* Element=Modified?CastField<FObjectProperty>(Modified->Inner):nullptr;
    auto* Quality=FindFProperty<FBoolProperty>(Fn,TEXT("bLowQualityMesh"));
    if(!Element || !Road->IsA(Element->PropertyClass) || !Quality ||
       !FindFProperty<FArrayProperty>(Fn,TEXT("RoadsToIgnore")))return false;
    FStructOnScope Args(Fn);
    FScriptArrayHelper Roads(Modified,Modified->ContainerPtrToValuePtr<void>(Args.GetStructMemory()));
    Element->SetObjectPropertyValue(Roads.GetRawPtr(Roads.AddValue()),Road);
    Quality->SetPropertyValue_InContainer(Args.GetStructMemory(),Preview);
    Network->ProcessEvent(Fn,Args.GetStructMemory());
    return true;
}
}

void RunCountyRoadBLDTest(UWorld* World,TSharedRef<FJsonObject> Checks,TSharedRef<FJsonObject> Observations)
{
    using namespace CountyRoadBLDTest;
    auto* Class=FindObject<UClass>(nullptr,TEXT("/Script/RoadBLDRuntime.DynamicRoadNetwork"));
    auto* Style=LoadClass<UObject>(nullptr,TEXT("/RoadBLD/RoadBLD/Blueprints/Data/RoadKits_System/RP_DefaultRoadPreset.RP_DefaultRoadPreset_C"));
    Checks->SetBoolField(TEXT("roadBLDDefaultPreset"),Style && !Style->HasAnyClassFlags(CLASS_Abstract));
    Checks->SetBoolField(TEXT("roadBLDNetworkSpawned"),false);
    if(!World || !Style || Style->HasAnyClassFlags(CLASS_Abstract) ||
       !Class || !Class->IsChildOf(AActor::StaticClass()) || Class->HasAnyClassFlags(CLASS_Abstract))return;
    auto* Network=World->SpawnActor<AActor>(Class,FVector::ZeroVector,FRotator::ZeroRotator);
    Checks->SetBoolField(TEXT("roadBLDNetworkSpawned"),IsValid(Network));
    if(!IsValid(Network))return;
    Network->Tags.Add(TEXT("CountyTestNetwork"));
    auto* Road=AddRoad(Network,NewObject<UObject>(Network,Style));
    Checks->SetBoolField(TEXT("roadBLDRoadCreated"),IsValid(Road));
    if(!IsValid(Road))return;
    FString Error;
    for(double Length:{2400.,3600.})
    {
        const bool Accepted=SetLength(Road,Length,Error);
        const double Actual=Accepted?ReadLength(Road,TEXT("GetLength")):-1.;
        Observations->SetNumberField(Length==2400.?TEXT("roadBLDFirstLengthCm"):TEXT("roadBLDEditedLengthCm"),Actual);
        Checks->SetBoolField(Length==2400.?TEXT("roadBLDCreate24m"):TEXT("roadBLDExtend36m"),
            Accepted && FMath::IsNearlyEqual(Actual,Length,1.));
        if(!Accepted)
        {
            Observations->SetStringField(TEXT("roadBLDAuthoringError"),Error.IsEmpty()?TEXT("Unsupported API or rejected points"):Error);
            return;
        }
    }
    const int32 Lanes=LaneCount(Road);
    Observations->SetNumberField(TEXT("roadBLDLanes"),Lanes);
    Checks->SetBoolField(TEXT("roadBLDLanesCreated"),Lanes>0);
    Observations->SetNumberField(TEXT("roadBLDNetworkLength"),ReadLength(Network,TEXT("GetCumulativeRoadLength")));
    SweepRoad(Road,*Observations);
    const bool Requested=Lanes>0 && Rebuild(Network,Road,false);
    Observations->SetBoolField(TEXT("roadBLDRebuildRequested"),Requested);
    if(!Requested)return;
    // Retry at preview quality after the world has started ticking, only
    // when the full build never started. Never interrupt an async build.
    FTimerHandle Retry;
    World->GetTimerManager().SetTimer(Retry,FTimerDelegate::CreateWeakLambda(Network,
        [Network,WeakRoad=TWeakObjectPtr<AActor>(Road),Observations]
        {
            auto* Pending=FindFProperty<FBoolProperty>(Network->GetClass(),TEXT("bRebuildInProgress"));
            auto* Generation=FindFProperty<FIntProperty>(Network->GetClass(),TEXT("RebuildGeneration"));
            if(!Pending || !Generation || !WeakRoad.IsValid())return;
            const int32 Started=Generation->GetPropertyValue_InContainer(Network);
            Observations->SetNumberField(TEXT("roadBLDFullBuildGeneration"),Started);
            if(Started==0 && !Pending->GetPropertyValue_InContainer(Network))
                Observations->SetBoolField(TEXT("roadBLDPreviewRequested"),Rebuild(Network,WeakRoad.Get(),true));
        }),1.5f,false);
}

void CollectCountyRoadBLDResults(UWorld* World,TSharedRef<FJsonObject> Observations)
{
    // Observe asynchronously generated geometry separately from spline edits.
    auto* Geo=FindObject<UClass>(nullptr,TEXT("/Script/RoadBLDRuntime.RoadGeo"));
    int32 Actors=0,DynamicTriangles=0,StaticTriangles=0;
    for(TActorIterator<AActor> It(World);It;++It)
    {
        if(It->ActorHasTag(TEXT("CountyTestNetwork")))
        {
            if(auto* Pending=FindFProperty<FBoolProperty>(It->GetClass(),TEXT("bRebuildInProgress")))
                Observations->SetBoolField(TEXT("roadBLDRebuildPending"),Pending->GetPropertyValue_InContainer(*It));
            if(auto* Generation=FindFProperty<FIntProperty>(It->GetClass(),TEXT("RebuildGeneration")))
                Observations->SetNumberField(TEXT("roadBLDRebuildGeneration"),Generation->GetPropertyValue_InContainer(*It));
        }
        if(!Geo || !It->IsA(Geo))continue;
        ++Actors;
        TInlineComponentArray<UMeshComponent*> Meshes(*It);
        for(auto* Mesh:Meshes)
        {
            if(!Mesh->IsRegistered())continue;
            if(auto* Dynamic=Cast<UDynamicMeshComponent>(Mesh))
            {
                if(auto* Data=Dynamic->GetDynamicMesh())DynamicTriangles+=Data->GetTriangleCount();
            }
            else if(auto* Static=Cast<UStaticMeshComponent>(Mesh))
            {
                auto* Instances=Cast<UInstancedStaticMeshComponent>(Static);
                if(UStaticMesh* Data=Static->GetStaticMesh())
                    StaticTriangles+=Data->GetNumTriangles(0)*(Instances?Instances->GetInstanceCount():1);
            }
        }
    }
    Observations->SetNumberField(TEXT("roadBLDGeoActors"),Actors);
    Observations->SetNumberField(TEXT("roadBLDDynamicTriangles"),DynamicTriangles);
    Observations->SetNumberField(TEXT("roadBLDStaticTriangles"),StaticTriangles);
    // A visible surface does not imply gameplay collision. Ignore the lab
    // floor by requiring the trace to hit the plug-in's geometry actor.
    FHitResult Hit;
    const FVector Point(CountyRoadBLDTest::TestX+100.,0,0);
    FCollisionQueryParams Trace(SCENE_QUERY_STAT(CountyRoadBLD),true);
    const bool SweepHit=World->LineTraceSingleByChannel(Hit,Point+FVector(0,0,500),Point-FVector(0,0,50),
        ECC_Visibility,Trace) && Hit.GetComponent() && Hit.GetComponent()->ComponentHasTag(TEXT("CountyRoadSweep"));
    Observations->SetBoolField(TEXT("roadBLDSweepTrace"),SweepHit);
    if(SweepHit)Trace.AddIgnoredComponent(Hit.GetComponent());
    const bool HitRoad=Geo && World->LineTraceSingleByChannel(Hit,Point+FVector(0,0,500),
        Point-FVector(0,0,50),ECC_Visibility,Trace)
        && Hit.GetActor() && Hit.GetActor()->IsA(Geo);
    Observations->SetBoolField(TEXT("roadBLDVisibilityTrace"),HitRoad);
}
