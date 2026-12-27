#pragma once

#include "../LabRuntime.h"

// The county host supplies one north-first PCG field per terrain seed.
// The first terrain worker derives drainage and erosion. Every level
// of detail samples the same immutable result.
struct FLabRegionField
{
    static constexpr int32 Side=257;
    int32 Seed=-1;
    TArray<float> Raw;
    bool Prepare() const;
    FVector3f At(double X,double Y) const; // raw, eroded, drainage
    // Eroded elevation, upstream area, deposited sediment and local grade.
    FVector4f GeologyAt(double X,double Y) const;
private:
    friend struct FLabWorld;
    void Weather() const;
    mutable FCriticalSection InitLock;
    mutable TArray<FVector3f> Raster;
    mutable TArray<FVector4f> Geology;
};
