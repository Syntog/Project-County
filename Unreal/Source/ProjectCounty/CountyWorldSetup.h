#pragma once
#include "CoreMinimal.h"

struct FCountyFrame;
struct FCountyDraftAtlas;

struct FCountyDraft
{
    static constexpr int32 CurrentVersion=21;
    int32 Preset=2,Version=CurrentVersion;
    FString Seed=TEXT("360183"),Legacy;
    int32 Factors[11]={50,50,50,50,50,50,50,50,50,50,50};
    bool Roads=true,Unrestricted=false;
    FString Code() const;
    bool Read(const FString& Text);
    void UseCurrent() { Version=CurrentVersion;Legacy.Empty(); }
    int32 Miles() const { return Preset<2 || Preset==11 || Version<7 ? 1000 : Version<21 ? 500 : 250; }
    bool Coastal() const { return Preset==2 || Preset==8 || Preset==9; }
};

struct FCountyWorldSetup
{
    bool bOpen=false,bCreating=false,bFromMenu=false,bConfirm=false;
    bool bAdvanced=false,bSoil=false,bStates=true,bCounties=true,bCities=true,bStart=false;
    int32 Entry=0,Drag=0,Match=0,Slider=-1,AdvancedIndex=0;
    bool bRegional=false,bComplete=false,bInit=false,bPicking=false,bPresets=false;
    double Progress=0,NextProbe=0;
    FVector2D Press=FVector2D::ZeroVector,Probe=FVector2D::ZeroVector;
    FString ProgressText,ProbeToken,ProbeLabel,ProbeState,ProbeSeat,ProbeCity;
    FVector2D Seat=FVector2D::ZeroVector;
    uint32 Serial=0;
    double Zoom=1,Split=.5,Due=0,NoticeUntil=0;
    FVector2D Center=FVector2D(.5,.5),Start=FVector2D::ZeroVector,Pointer=FVector2D::ZeroVector;
    FString Text,Search,Pending,Error,Notice,StartLabel;
    FCountyDraft Draft;
    TSharedPtr<FCountyDraftAtlas> Current,Pinned;
    void Open(bool bFreshStart=false);
    void Close();
    void Receive(const FCountyFrame& Frame);
};
