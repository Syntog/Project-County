#pragma once

#include "LabState.h"

// TL8 snapshot. North-west first. Grids include both map edges, in metres.
// Never mutated after publication to preview or simulation workers.
struct FLabWorld
{
    using FPtr=TSharedPtr<const FLabWorld,ESPMode::ThreadSafe>;
    static constexpr int32 DrainSide=257;
    // A TL8 document is a window into one fixed survey. The extra border
    // provides upstream terrain and room to frame a seed's characteristic site.
    static constexpr double PhysicalSpan=2048000.;
    static constexpr int32 PhysicalDrainSide=1025;
    static FPtr Prepare(const FLabDocument& Document);
    float Elevation(double X,double Y) const;
    FVector4f Landforms(double X,double Y,double Pitch) const;
    FVector4f Watercourse(double X,double Y) const;

    int32 Side=0,Split=0,DrainSize=DrainSide;
    double Spacing=0.;
    FVector2D Origin=FVector2D::ZeroVector;
    TSharedPtr<const struct FLabHydrology,ESPMode::ThreadSafe> Hydrology;
    TArray<float> Base;
    TArray<FVector4f> Folds;  // displacement, slope east/south, parent signal
    TArray<FVector4f> Runoff; // bed, upstream area, sediment, incision
    TArray<int32> Receiver;   // downstream neighbour, self at outlets
    TSharedPtr<const FLabRegionField,ESPMode::ThreadSafe> Region;
private:
    void Route(double Erosion,double Sediment);
    void Filter();
    // Low-pass the baked offset for coarse previews. Derived, never serialized.
    TArray<TArray<float>> Overview;
};
