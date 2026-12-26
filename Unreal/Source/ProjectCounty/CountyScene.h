#pragma once

#include "CoreMinimal.h"

class AActor;
class UInstancedStaticMeshComponent;
class UProceduralMeshComponent;
class UExponentialHeightFogComponent;
class UDirectionalLightComponent;
class UPointLightComponent;
class USkyLightComponent;
class UMaterialInterface;
class UTexture2D;
struct FCountyFrame;

// World space in the simulation is absolute (metres). Each snapshot moves the
// rendered origin beneath the camera to retain precision at street level.
class FCountyScene
{
public:
    void Initialize(AActor* Owner);
    void Apply(const FCountyFrame& Frame);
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
    int32 DetailSize() const { return Resolution; }

private:
    TWeakObjectPtr<UProceduralMeshComponent> Ground;
    TWeakObjectPtr<UProceduralMeshComponent> Background;
    uint64 Covered=0;
    uint64 CutMask=0;
    TBitArray<> Openings;
    TWeakObjectPtr<UProceduralMeshComponent> Horizon;
    TWeakObjectPtr<UProceduralMeshComponent> Forest;
    TWeakObjectPtr<UProceduralMeshComponent> FarForest;
    TWeakObjectPtr<UMaterialInterface> SurfaceMaterial;
    TWeakObjectPtr<UMaterialInterface> TerrainBase;
    TWeakObjectPtr<UTexture2D> TileDiffuse,TileRelief;
    TWeakObjectPtr<UDirectionalLightComponent> SunKey, SkyFill;
    TArray<TWeakObjectPtr<UPointLightComponent>> PortalLights;
    TWeakObjectPtr<USkyLightComponent> SkyLight;
    int32 Resolution=2048;
    bool bTextured=false;
    TWeakObjectPtr<UProceduralMeshComponent> Water;
    TWeakObjectPtr<UProceduralMeshComponent> Features,Parcels;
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
    uint32 ForestKey = 0;
};
