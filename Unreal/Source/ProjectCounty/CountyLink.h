#pragma once
#include "CountyFrame.h"
#include "Tasks/Task.h"

struct FCountyOrder
{
    FString Action,Kind,Name,Seed,Overlay;
    double X=0,Y=0,X2=0,Y2=0,Radius=85,Value=0,Dt=0,CX=0,CY=0,Span=2100;
    int32 Grid=129;
    bool Partition=false;
    bool Dragging=false;
    FString Layers;
    int32 Speed=0,ResumeSpeed=1;
    double Lift=0,Spacing=0;
    int32 Continuation=0;
    int32 TownId=0,MunicipalRevision=0;
    int32 StartingHouseholds=0,LayerBase=0;
    double Yaw=-90,Pitch=54;
};

class FCountyLink
{
public:
    bool Start(bool bTesting);
    void Stop();
    bool Dispatch(const FCountyOrder& Order);
    // Leave Pending set until the HUD has the corresponding scene ready.
    bool ReadReply(FCountyFrame& Result);
    FString Issue,Pending;
    bool IsBusy() const { return !Pending.IsEmpty(); }
    bool IsReading() const { return Reading.IsValid(); }
    float LastDecodeMs() const { return DecodeMs; }
    float ReplyAgeMs() const { return float(1000.*(FPlatformTime::Seconds()-SentAt)); }
    bool Ready() const { return Host.IsValid() && Issue.IsEmpty(); }
private:
    struct FReadResult
    {
        enum class EState { Retry, Invalid, Decoded };
        EState State=EState::Retry;
        FCountyFrame Frame;
        float DecodeMs=0;
    };
    UE::Tasks::TTask<FReadResult> Reading;
    FProcHandle Host;
    FString Directory;
    double SentAt=0;
    float DecodeMs=0;
};
