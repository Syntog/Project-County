#pragma once

#include "LabState.h"

namespace LabRelief
{
    // Horizontal calibration of the regional contour studies in TL8.
    // Spacing of local rock, drainage and soil layers is in metres.
    inline constexpr double RegionMetres=160000.;
    // Construct once per terrain snapshot. Everything in the hot path is in
    // metres or dimensionless and depends on the document, never the camera.
    struct FProfile
    {
        double Strength=0., Relief=0., Local=0., Grade=0., Steep=0.;
        double Alignment=0., Coast=0., Shelf=0., Plains=0., Benches=0.;
        double Cos=1., Sin=0.;
        struct FPeak { double X,Y,InvLength,InvWidth,Height; };
        TStaticArray<FPeak,7> Peaks{};
        static constexpr int32 Bins=48;
        TArray<TArray<FPeak>> Archipelago;
        static int32 Bin(double U){return FMath::Clamp(FMath::FloorToInt32(U*2.)+Bins/2,0,Bins-1);}
    };
    const TCHAR* Sources(ELabRegion Region);
    FProfile Profile(const FLabRecipe& Recipe);
}
