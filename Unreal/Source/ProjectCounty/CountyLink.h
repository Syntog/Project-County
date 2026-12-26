#pragma once
#include "CountyFrame.h"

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
    double Yaw=-90,Pitch=54;
};

class FCountyLink
{
public:
    bool Start(bool bTesting);
    void Stop();
    bool Dispatch(const FCountyOrder& Order);
    bool Receive(FCountyFrame& Result);
    FString Issue,Pending;
    bool IsBusy() const { return !Pending.IsEmpty(); }
    bool Ready() const { return Host.IsValid() && Issue.IsEmpty(); }
private:
    FProcHandle Host;
    FString Directory;
    double SentAt=0;
};
