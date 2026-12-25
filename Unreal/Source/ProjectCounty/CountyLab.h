#pragma once
#include "CoreMinimal.h"

// Hundredths keep repeated steps and preset round trips exact.
struct FCountyLotRule
{
    int32 Seed=1, Acres=200, Variation=25, Aspect=155, Setback=40, Spread=55, Rear=20;
    bool bAuto=true;
    TArray<int32> Excluded;
    FString Encode() const;
    FString PresetJson(const FString& BlockKey=FString()) const;
    bool ReadPreset(const FString& Data,const FString& BlockKey=FString());
    bool Save(int32 Index) const;
    bool Load(int32 Index);
};

struct FCountyLabSite
{
    FVector2D Home, Access;
    double Acres;
    int32 Road;
    bool bProposed, bConnected;
};

struct FCountyLabPath
{
    int32 Id;
    TArray<FVector2D> Points;
};

struct FCountyLab
{
    FCountyLotRule Current, Pinned;
    FVector2D Anchor=FVector2D::ZeroVector;
    int32 Tab=0, RoadPage=0, Preset=1;
    int32 View=0, Drag=-1, PinLots=0, FilePage=0;
    double PinAcres=0;
    FString FileName,ReportName,Detail;
    TArray<FString> Files,Metrics,Report,Roads;
    TArray<FCountyLabSite> Sites;
    TArray<FCountyLabPath> Paths;
    void ReadDetail(const FString& Data);
    bool SaveReport(const FString& Data);
    void ListFiles();
    bool bHasPoint=false, bHasPin=false, bShowPin=false, bConfirmSave=false, bSlots=false;

    const FCountyLotRule& Active() const { return bShowPin?Pinned:Current; }
    FString Settings() const { return Active().Encode(); }
    void ResetSelection()
    {
        Current.Excluded.Reset();
        bHasPoint=bHasPin=bShowPin=bConfirmSave=false;
        RoadPage=0;
        Drag=-1;
    }
};
