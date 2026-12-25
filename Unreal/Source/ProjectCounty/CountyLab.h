#pragma once
#include "CoreMinimal.h"

// Hundredths keep repeated steps and preset round trips exact.
struct FCountyLotRule
{
    int32 Seed=1, Acres=200, Variation=25, Aspect=155, Setback=40, Spread=55, Rear=20;
    bool bAuto=true;
    TArray<int32> Excluded;
    FString Encode() const;
    FString PresetJson() const;
    bool ReadPreset(const FString& Data);
    bool Save(int32 Index) const;
    bool Load(int32 Index);
};

struct FCountyLab
{
    FCountyLotRule Current, Pinned;
    FVector2D Anchor=FVector2D::ZeroVector;
    int32 Tab=0, RoadPage=0, Preset=1;
    bool bHasPoint=false, bHasPin=false, bShowPin=false, bConfirmSave=false;
    FString PinSummary;

    const FCountyLotRule& Active() const { return bShowPin?Pinned:Current; }
    FString Settings() const { return Active().Encode(); }
    void ResetSelection()
    {
        Current.Excluded.Reset();
        bHasPoint=bHasPin=bShowPin=bConfirmSave=false;
        RoadPage=0;
        PinSummary.Reset();
    }
};
