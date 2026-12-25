#pragma once
#include "CoreMinimal.h"

struct FCountyFrame;

struct FCountyDirectory
{
    struct FRoute
    {
        FString Key,Query;
        int32 Page=0;
    };
    struct FItem
    {
        FString Key,Name,Note,Value,Other;
    };
    bool bOpen=false,bTyping=false,bPending=false,bDirty=false,bVisitFirst=false,bDeveloped=false;
    FRoute Current;
    TArray<FRoute> History;
    TArray<FItem> Rows,Links;
    TArray<FString> Facts;
    FString Title,Tab,Layer,Group,Column,Error;
    FVector2D Target=FVector2D::ZeroVector,Pin=FVector2D::ZeroVector;
    double Width=0,Pitch=78,Refresh=0;
    int32 Pages=1,Count=0;
    void Receive(const FCountyFrame& Frame);
};
