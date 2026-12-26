#pragma once

#include "CoreMinimal.h"

class ALandscapeStreamingProxy;
struct FCountyFrame;

namespace CountyNativeHeights
{
    // UE's Landscape indices split each north-first cell from (0,0) to
    // (1,1). Simulation rows run south to north, so the shared edge is
    // (1,0) to (0,1) here. P points at the southwest sample.
    inline double TriangleHeight(const float* P,int32 Stride,double X,double Y)
    {
        if(X+Y<=1.)return (1.-X-Y)*P[0]+X*P[1]+Y*P[Stride];
        return (1.-Y)*P[1]+(1.-X)*P[Stride]+(X+Y-1.)*P[Stride+1];
    }

    // CPU data for one immutable, north-first 505 x 505 Landscape window.
    // Both collision and rendering use the same quantized samples and scale.
    struct FGrid
    {
        TArray<uint16> Samples;
        TArray<FColor> Pixels;
        double Spacing=0,OriginZ=0,Unit=0;
        uint32 Hash=0;
        void Prepare(const FCountyFrame& Frame);
    };

    bool Update(ALandscapeStreamingProxy* Proxy,const FGrid& Data);
}
