#pragma once

#include "CoreMinimal.h"

// The bore and its collision use identical station-space sections in metres.
// Multi-carriageway highways retain their original median between two bores.
struct FCountyBoreProfile
{
    static constexpr double Spring=4.65;
    static constexpr double Wall=1.08;
    static constexpr double Walk=.70;
    static constexpr double Curb=.22;
    static constexpr double Extension=6.;
    static constexpr int32 Segments=25;

    const int32 Count;
    const double Half,Rise,Offset;

    FCountyBoreProfile(double W,int32 Kind)
        : Count(Kind==0 || Kind==8?2:1),
          Half(Count==2?(W-(Kind==0?6.:1.8288))*.5+.46:W+.46),
          Rise(FMath::Clamp(Half*.54,1.58,2.65)),
          Offset(Count==2?(W+(Kind==0?6.:1.8288))*.5:0.) {}

    double Center(int32 Bore) const {return Bore?Offset:-Offset;}
};
