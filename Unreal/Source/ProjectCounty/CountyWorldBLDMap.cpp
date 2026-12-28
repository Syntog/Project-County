#include "CountyWorldBLDMap.h"

#if WITH_EDITOR
#include "CountyWorldBLDProbe.h"
#include "Camera/CameraActor.h"
#include "Camera/CameraComponent.h"
#include "Components/DirectionalLightComponent.h"
#include "Components/StaticMeshComponent.h"
#include "Engine/DirectionalLight.h"
#include "Engine/StaticMesh.h"
#include "Engine/StaticMeshActor.h"
#include "Engine/World.h"
#include "GameFramework/WorldSettings.h"
#include "Materials/MaterialInstanceConstant.h"
#include "Misc/PackageName.h"
#include "Misc/ScopeExit.h"
#include "UObject/SavePackage.h"

namespace CountyWorldBLDMap
{
bool BuildStage(UWorld* World)
{
    auto* Cube=LoadObject<UStaticMesh>(nullptr,TEXT("/Engine/BasicShapes/Cube.Cube"));
    auto* Base=LoadObject<UMaterialInterface>(nullptr,TEXT("/Engine/BasicShapes/BasicShapeMaterial.BasicShapeMaterial"));
    if(!Cube || !Base)return false;

    // Keep all lab materials local to this level. No vendor content is needed
    // to load the map, so missing plug-in classes can be reported by the probe.
    auto Paint=[&](FName Name,FLinearColor Color)
    {
        auto* Material=NewObject<UMaterialInstanceConstant>(World,Name,RF_Transactional);
        Material->SetParentEditorOnly(Base);
        Material->SetVectorParameterValueEditorOnly(FMaterialParameterInfo(TEXT("Color")),Color);
        Material->PostEditChange();
        return Material;
    };
    auto* Slate=Paint(TEXT("LabSlate"),FLinearColor(.070f,.100f,.128f));
    auto* Tick=Paint(TEXT("LabTicks"),FLinearColor(.33f,.46f,.52f));
    auto* Corner=Paint(TEXT("LabCorners"),FLinearColor(.95f,.55f,.13f));
    auto Block=[&](FVector Position,FVector Size,UMaterialInterface* Material)
    {
        auto* Actor=World->SpawnActor<AStaticMeshActor>(Position,FRotator::ZeroRotator);
        if(!Actor)return Actor;
        auto* Mesh=Actor->GetStaticMeshComponent();
        Mesh->SetStaticMesh(Cube);
        Mesh->SetMaterial(0,Material);
        Actor->SetActorScale3D(Size/100.);
        if(Material!=Slate)
        {
            Mesh->SetCollisionEnabled(ECollisionEnabled::NoCollision);
            Mesh->SetCastShadow(false);
            Actor->SetFolderPath(TEXT("Scale marks"));
        }
        return Actor;
    };
    auto* Floor=Block(FVector(0,0,-25),FVector(80000,80000,50),Slate);
    if(!Floor)return false;
    Floor->Tags.Add(TEXT("WorldBLDLabFloor"));
    Floor->SetActorLabel(TEXT("Probe floor (Z = 0)"));
    // 40 by 20 m clear area, with a scale tick every 5 m. Keep all marks
    // outside the test area and out of collision queries.
    for(int Side:{-1,1})
    {
        for(int Y=-1500;Y<=1500;Y+=500)
            if(!Block(FVector(Side*1075,Y,1),FVector(Y==0?110:65,10,2),Tick))return false;
        for(int X=-500;X<=500;X+=500)
            if(!Block(FVector(X,Side*2075,1),FVector(10,X==0?110:65,2),Tick))return false;
        for(int End:{-1,1})
        {
            if(!Block(FVector(Side*1020,End*1900,1),FVector(16,256,2),Corner) ||
               !Block(FVector(Side*900,End*2020,1),FVector(224,16,2),Corner))return false;
        }
    }
    return true;
}

bool Light(UWorld* World,FRotator Rotation,float Intensity,FLinearColor Color,bool Shadows)
{
    auto* Sun=World->SpawnActor<ADirectionalLight>();
    if(!Sun)return false;
    auto* Component=Sun->GetComponent();
    Component->SetMobility(EComponentMobility::Movable);
    Sun->SetActorRotation(Rotation);
    Component->SetIntensity(Intensity);
    Component->SetLightColor(Color);
    Component->SetCastShadows(Shadows);
    Component->SetAtmosphereSunLight(false);
    return true;
}
}
#endif

UCountyWorldBLDMapCommandlet::UCountyWorldBLDMapCommandlet()
{
    IsClient=true;IsEditor=true;IsServer=false;LogToConsole=true;
}

int32 UCountyWorldBLDMapCommandlet::Main(const FString& Params)
{
#if WITH_EDITOR
    using namespace CountyWorldBLDMap;
    const FString Name=TEXT("/Game/Lab/WorldBLDLab");
    const FString Filename=FPackageName::LongPackageNameToFilename(Name,FPackageName::GetMapPackageExtension());
    if(FPaths::FileExists(Filename) && !FParse::Param(*Params,TEXT("ReplaceLab")))
    {
        UE_LOG(LogTemp,Error,TEXT("%s already exists. Use -ReplaceLab to rebuild it."),*Filename);
        return 1;
    }
    UPackage* Package=CreatePackage(*Name);
    UWorld::InitializationValues Settings;
    Settings.CreateWorldPartition(false).ShouldSimulatePhysics(false).CreatePhysicsScene(true)
        .CreateNavigation(false).CreateAISystem(false).AllowAudioPlayback(false);
    UWorld* World=UWorld::CreateWorld(EWorldType::Editor,false,FPackageName::GetShortFName(Package->GetFName()),
        Package,true,ERHIFeatureLevel::Num,&Settings);
    if(!World)return 1;
    ON_SCOPE_EXIT { World->DestroyWorld(false); };
    World->SetFlags(RF_Public|RF_Standalone);
    World->GetWorldSettings()->DefaultGameMode=ACountyWorldBLDProbeMode::StaticClass();
    const FVector Eye(-3100,-1000,2350);
    auto* Camera=World->SpawnActor<ACameraActor>(Eye,(FVector(0,0,150)-Eye).Rotation());
    if(!Camera || !BuildStage(World) ||
       !Light(World,FRotator(-52,-38,0),3.8f,FLinearColor(1.f,.95f,.86f),true) ||
       !Light(World,FRotator(-35,129,0),1.45f,FLinearColor(.66f,.81f,1.f),false))
    {
        UE_LOG(LogTemp,Error,TEXT("Failed to assemble the WorldBLD lab."));
        return 1;
    }
    Camera->Tags.Add(TEXT("WorldBLDLabCamera"));
    Camera->GetCameraComponent()->bConstrainAspectRatio=false;
    Camera->GetCameraComponent()->SetFieldOfView(80.f);

    FSavePackageArgs Args;
    Args.TopLevelFlags=RF_Public|RF_Standalone;
    if(!UPackage::SavePackage(Package,World,*Filename,Args))return 1;
    UE_LOG(LogTemp,Display,TEXT("COUNTY_WORLDBLD_MAP_SAVED %s"),*Filename);
    return 0;
#else
    return 1;
#endif
}
