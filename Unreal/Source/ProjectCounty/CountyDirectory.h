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
    bool bGovernment=false,bLocate=false;
    TOptional<FVector2D> BackPin;
    FVector2D BackCentre=FVector2D::ZeroVector;
    double BackHeading=0,BackTilt=0,BackSpan=0;
    TMap<FString,FString> Stats;
    FRoute Current;
    TArray<FRoute> History;
    TArray<FItem> Rows,Links;
    TArray<FString> Facts;
    FString Title,Tab,Layer,Group,Column,Error;
    FString HouseholdGoal,GoalStatus;
    bool bEditGoal=false,bReplaceGoal=false,bGoalFailed=false,bApplyingGoal=false;
    FVector2D Target=FVector2D::ZeroVector,Pin=FVector2D::ZeroVector;
    double Width=0,Pitch=78,Refresh=0;
    int32 Pages=1,Count=0;
    void Receive(const FCountyFrame& Frame);
};

struct FCountySidebar
{
    TMap<FString,FString> Values;
    TArray<FCountyDirectory::FItem> Rows;
    FString Current,Request,Error;
    FVector2D Target=FVector2D::ZeroVector,LastPoint=FVector2D::ZeroVector;
    double Span=0,Refresh=0;
    int32 Page=0,Pages=1,Mode=2,Use=0;
    bool bClosed=false,bFocus=false,bSeats=false,bTint=true;
    void Receive(const FCountyFrame& Frame);
};
