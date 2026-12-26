#pragma once
#include "CountyFrame.h"

// An open review is bound to one municipal revision, including its parcel numbering.
struct FCountyCouncil
{
    enum class EView : uint8 { Policy, Review, Expand };
    struct FParcel
    {
        FString Name;
        double Acres=0;
        int32 Properties=0,Farms=0,Homes=0;
        FVector2D LabelPoint=FVector2D::ZeroVector;
        double LabelArea=0;
    };
    EView View=EView::Policy;
    FVector2D Pin=FVector2D::ZeroVector,Target=FVector2D::ZeroVector;
    FString Name,Stage,Error,SketchError,Progress,Guidance;
    int32 TownId=0,Revision=0,Mask=0,Residents=0,Capacity=0;
    double Acres=0,Added=0,Width=0,Refresh=0;
    bool bClaimed=false,bRestricted=false,bDeferred=false,bManage=false;
    bool bDirty=false,bReviewNext=false,bFocusReview=false;
    TArray<FParcel> Parcels;
    TArray<FCountyShape> Geometry;
    TArray<FVector2D> Boundary;

    void Receive(FCountyFrame& Frame);
    int32 ParcelAt(FVector2D Point) const;
};
