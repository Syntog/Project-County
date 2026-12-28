#pragma once

#include "CoreMinimal.h"
#include "Tasks/Task.h"
#include "CountyNativeHeights.h"

class AActor;
class UInstancedStaticMeshComponent;
class UProceduralMeshComponent;
class UExponentialHeightFogComponent;
class UDirectionalLightComponent;
class UPointLightComponent;
class USkyLightComponent;
class UMaterialInterface;
class UMaterialInstanceDynamic;
class UTexture2D;
struct FCountyFrame;
struct FCountySceneUpdate;
namespace CountyLandscape { struct FGeometry; }

// World space in the simulation is absolute (metres). Each snapshot moves the
// rendered origin beneath the camera to retain precision at street level.
class FCountyScene
{
public:
    void Initialize(AActor* Owner);
    bool IsPreparing() const { return Preparing.IsValid(); }
    float LastPrepareMs() const { return PrepareMs; }
    bool RebuiltGround() const { return bRebuiltGround; }
    bool Prepare(FCountyFrame& Frame,TSharedPtr<FCountySceneUpdate>& Update);
    void Apply(const FCountyFrame& Frame,TSharedPtr<FCountySceneUpdate> Update=nullptr);
    double Height(double X, double Y) const;
    void SetSun(int32 Preset);
    void SetCoverage(uint64 Coverage);
    void SetDetail(int32 Size,const FCountyFrame& Frame);
    bool HasPavement() const {return bPavement;}
    void BindPavement(bool FlatTest=false);
    bool InstancedProps() const {return bInstanceProps;}
    int32 PropCount() const {return PlacedProps;}
    int32 RoadVertices() const {return SurfaceVertices;}
    bool CheckRoadCollision(const FCountyFrame& Frame,bool Tunnel,FString& Error) const;
    uint64 ExcavatedCells() const {return CutMask;}
    bool HasGroundMaps() const { return bTextured; }
    bool HasDetailedGround() const { return bTextured || bUsesNativeMaterial; }
    bool HasLabScenery() const {return bLabSurface && bTextured && LabLand.IsValid() && LabWater.IsValid() && !PlantBatches.IsEmpty();}
    const CountyNativeHeights::FGrid& NativeGrid() const { return Native; }
    int32 DetailSize() const { return Resolution; }

private:
    UE::Tasks::TTask<TSharedPtr<FCountySceneUpdate>> Preparing;
    TSharedPtr<FCountySceneUpdate> CreateUpdate(const FCountyFrame& Frame);
    uint64 Revision=0;
    float PrepareMs=0;
    bool bRebuiltGround=false;
    CountyNativeHeights::FGrid Native;
    TWeakObjectPtr<UProceduralMeshComponent> Ground;
    TWeakObjectPtr<UProceduralMeshComponent> Background;
    TSharedPtr<CountyLandscape::FGeometry> StandbyGround;
    bool bCoverageDirty=false;
    bool bLabSurface=false;
    uint64 Covered=0;
    uint64 CutMask=0;
    TBitArray<> Openings;
    TWeakObjectPtr<UProceduralMeshComponent> Horizon;
    TWeakObjectPtr<UProceduralMeshComponent> Forest;
    TWeakObjectPtr<UProceduralMeshComponent> FarForest;
    TArray<TWeakObjectPtr<UInstancedStaticMeshComponent>> PlantBatches,HorizonBatches;
    bool bTriedLabPlants=false;
    TWeakObjectPtr<UMaterialInterface> SurfaceMaterial;
    TWeakObjectPtr<UMaterialInterface> TerrainBase;
    TWeakObjectPtr<UMaterialInstanceDynamic> LabLand,LabWater;
    TWeakObjectPtr<UMaterialInterface> NativeMaterial;
    TWeakObjectPtr<UTexture2D> TileDiffuse,TileRelief;
    TWeakObjectPtr<UDirectionalLightComponent> SunKey, SkyFill;
    TArray<TWeakObjectPtr<UPointLightComponent>> PortalLights;
    TWeakObjectPtr<USkyLightComponent> SkyLight;
    int32 Resolution=2048;
    bool bTextured=false;
    bool bUsesNativeMaterial=false;
    TWeakObjectPtr<UProceduralMeshComponent> Water;
    TWeakObjectPtr<UProceduralMeshComponent> Features,Parcels;
    TWeakObjectPtr<UProceduralMeshComponent> Survey,Annotations;
    TMap<int32,TWeakObjectPtr<UInstancedStaticMeshComponent>> PropBatches;
    int32 PlacedProps=0;
    bool bInstanceProps=false;
    TWeakObjectPtr<UProceduralMeshComponent> Asphalt,Gravel,WheelPaths;
    TWeakObjectPtr<UProceduralMeshComponent> RoadBody;
    bool bPavement=false;
    int32 SurfaceVertices=0;
    TWeakObjectPtr<UExponentialHeightFogComponent> Fog;
    TArray<float> Elevations;
    double CentreX = 0.0;
    double CentreY = 0.0;
    double Span = 0.0;
    int32 Side = 0;
    uint32 GroundKey = 0;
    uint32 WaterKey = 0;
    uint32 FeatureKey = 0;
    uint32 ParcelKey = 0;
    uint32 SurveyKey = 0;
    uint32 AnnotationKey = 0;
    uint32 ForestKey = 0;
    uint32 GroveKey = 0;
};
