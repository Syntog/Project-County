#pragma once

#include "LabWorld.h"

// Immutable, derived from a survey of the uncut landscape. Distances in grid
// cells, elevations in metres. Keep channels analytic below survey resolution.
struct FLabHydrology
{
    using FPtr=TSharedPtr<const FLabHydrology,ESPMode::ThreadSafe>;
    static constexpr int32 Side=FLabWorld::DrainSide, Cells=Side*Side;
    struct FReach
    {
        FVector2D Start,Delta;
        double InverseLength2,Width,WidthDelta,Level,Drop;
        int32 Cell,Age;
    };
    struct FWater
    {
        double Surface=0.,Bed=0.,Flood=0.,Energy=0.,Depth=0.;
        FVector2D Flow=FVector2D::ZeroVector;
    };
    static FPtr Build(const FLabRecipe& Recipe,ELabRiver Style,TArray<FVector4f>& Survey,TArray<int32>& Receiver);
    FWater At(FVector2D P,double Pitch,double Ground) const;
    FVector2D Along(double Fraction) const;
    TArray<FReach> Reaches;
    TArray<int32> Main;
    TArray<float> Surface,Discharge;
    TArray<FVector2f> Lakes; // Spill height and signed depth. Negative on the bank.
    int32 GridSide=Side;
    int32 Basins=0,Outlets=0,Heads=0;
    double CellSize=0.;
private:
    template<int32 N> static FPtr BuildSurvey(const FLabRecipe& Recipe,ELabRiver Style,
        TArray<FVector4f>& Survey,TArray<int32>& Receiver);
    TArray<TArray<int32>> Lookup;
    TArray<FVector3f> Banks; // weighted spill, weighted bed, bank influence
    double Scour=0.,Speed=1.;
    bool IslandStreams=false;
};
