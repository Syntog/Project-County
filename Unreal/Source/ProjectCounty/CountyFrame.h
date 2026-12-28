#pragma once
#include "CoreMinimal.h"

struct FCountyShape
{
    FString Type;
    double X=0,Y=0,Z=0,X2=0,Y2=0,Z2=0,Width=0,Depth=0,Height=0,Yaw=0;
    int32 Color=0;
};

struct FCountyFrame
{
    // Base shapes precede the replaceable map annotations.
    int32 LayerBase=0,LayerStart=0;
    bool LayerOnly=false,MoreLayers=false;
    bool Ok=true, AutoFarms=false, Rural=false;
    FString Status, Detail, Seed, Name, Region, Network;
    double Yaw=-90,Pitch=54;
    double CX=0,CY=0,Span=0,Extent=0,Seconds=0;
    double CameraX=0,CameraY=0,CameraSpan=0;
    int32 Grid=0,Population=0,Jobs=0,Towns=0,Farms=0,Roads=0;
    TArray<FString> Saves;
    TArray<FString> SaveDetails;
    FString Location,Layers;
    FString MapTitle;
    bool CanUndo=false,CanRedo=false;
    int32 Speed=0,ResumeSpeed=1;
    int32 RoadId=0;
    double RoadX=0,RoadY=0;
    TArray<float> Heights,Water;
    TArray<int32> Colors;
    TArray<int32> Analysis;
    TArray<FCountyShape> Shapes;
    bool NaturalView=false;
    bool UsesLabTerrain() const { return Seed.StartsWith(TEXT("PCW21-")); }
    double HorizonScale=0.;
    static constexpr int32 HorizonSides=48,HorizonRings=32;
    static constexpr int32 HorizonSamples=4*HorizonSides*HorizonRings;
    int32 RingSides() const { return UsesLabTerrain()?96:HorizonSides; }
    int32 RingCount() const { return UsesLabTerrain()?64:HorizonRings; }
    TArray<uint32> LabSurface,LabHorizon;
    TArray<float> HorizonHeights,HorizonWater,HorizonGroves;
    TArray<int32> HorizonColors;
};
