#pragma once

#include "CoreMinimal.h"

// Selection and tray visibility are independent. Closing the tray leaves the
// selected overlays on the map and in the next save.
struct FCountyOverlays
{
    bool bOpen=false,bChanged=false;
    bool bLegend=true;
    int32 Category=-1;
    TArray<FString> Active;

    int32 Count() const {return Active.Num();}
    FString Encode() const {return FString::Join(Active,TEXT(","));}
    void Decode(const FString& Encoded);
    void Reset()
    {
        bOpen=bChanged=false;
        bLegend=true;
        Category=-1;
        Active.Reset();
    }
};
