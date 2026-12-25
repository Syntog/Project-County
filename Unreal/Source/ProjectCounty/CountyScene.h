#pragma once

#include "CoreMinimal.h"

class AActor;
class UProceduralMeshComponent;
class UExponentialHeightFogComponent;
struct FCountyFrame;

// World space in the simulation is absolute (metres). Each snapshot moves the
// rendered origin beneath the camera to retain precision at street level.
class FCountyScene
{
public:
    void Initialize(AActor* Owner);
    void Apply(const FCountyFrame& Frame);
    double Height(double X, double Y) const;

private:
    TWeakObjectPtr<UProceduralMeshComponent> Ground;
    TWeakObjectPtr<UProceduralMeshComponent> Water;
    TWeakObjectPtr<UProceduralMeshComponent> Features;
    TWeakObjectPtr<UExponentialHeightFogComponent> Fog;
    TArray<float> Elevations;
    double CentreX = 0.0;
    double CentreY = 0.0;
    double Span = 0.0;
    int32 Side = 0;
    uint32 GroundKey = 0;
    uint32 WaterKey = 0;
    uint32 FeatureKey = 0;
};
