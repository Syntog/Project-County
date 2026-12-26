#include "CountyGame.h"
#include "CountyBoreProfile.h"
#include "Camera/CameraActor.h"

namespace
{
double SectionLength(const FCountyShape& S)
{
    return FVector2D(S.X2-S.X,S.Y2-S.Y).Size();
}
}

// A road-level inspection is a camera mode. It never inserts a vehicle
// into the simulation, changes a survey or adds a road to a save.
bool ACountyHUD::StartRoadView(bool Tunnel)
{
    if(Ride.Active() || ChangingWorld() || bFirst || bReplay)return false;
    FRoadView Next;
    Next.Tunnel=Tunnel;
    Next.PreviousCentre=Centre;
    Next.PreviousSpan=Span;
    double Best=DBL_MAX;
    // Prefer the closer entrance, including the approach before the arch.
    // Inside a long span the available window may contain no entrance.
    for(int32 I:Tunnel?TunnelShapes:BridgeShapes)
    {
        const auto& S=County.Shapes[I];
        FVector2D A(S.X,S.Y),B(S.X2,S.Y2);
        const double Len=(B-A).Size();
        if(Len<.001)continue;
        auto Offer=[&](double T,int32 Direction,bool Portal)
        {
            const double Cost=(Centre-FMath::Lerp(A,B,T)).Size()+(Portal?0.:County.Span*2);
            if(Cost>=Best)return;
            Best=Cost;Next.Road=S.Color;Next.Direction=Direction;
            Next.Station=S.Height+T*Len-(Portal?Direction*(Tunnel?17.:6.):0.);
        };
        if(int32(S.Yaw)&16)Offer(0.,1,true);
        if(int32(S.Yaw)&32)Offer(1.,-1,true);
        Offer(FMath::Clamp((Centre-A).Dot(B-A)/(Len*Len),0.,1.),1,false);
    }
    if(!Next.Active())return false;
    Ride=MoveTemp(Next);
    if(!RefreshRoadView()){Ride=FRoadView();return false;}
    const FVector Eye=RoadEye(Ride.Station);
    Centre=FVector2D(County.CX+Eye.X*.01,County.CY-Eye.Y*.01);
    Span=590.;
    Ride.Moving=!bTest;
    bMapHit=bView=false;
    Action(TEXT("view"),Overlay);
    SetView();
    return true;
}

bool ACountyHUD::RefreshRoadView()
{
    Ride.Sections.Reset();
    double FirstStation=DBL_MAX,LastStation=-DBL_MAX;
    bool Found=false;
    for(int32 I=0;I<County.Shapes.Num();++I)
    {
        const auto& S=County.Shapes[I];
        if(S.Color!=Ride.Road)continue;
        const bool Target=S.Type==(Ride.Tunnel?TEXT("tunnel"):TEXT("bridge"));
        if(!Target && !(S.Type==TEXT("road") && (int32(S.Yaw)&128)))continue;
        const double End=S.Height+SectionLength(S);
        if(End-S.Height<.001)continue;
        Found|=Target;
        Ride.Sections.Add(I);
        FirstStation=FMath::Min(FirstStation,S.Height);
        LastStation=FMath::Max(LastStation,End);
    }
    if(!Found)return false;
    Ride.First=FirstStation;Ride.Last=LastStation;
    Ride.Station=FMath::Clamp(Ride.Station,FirstStation,LastStation);
    return true;
}

FVector ACountyHUD::RoadEye(double Station) const
{
    // Match the miter at a bend by averaging the offset direction at
    // adjoining stations. Sample in centimetres relative to the current tile.
    int32 Index=0;
    while(Index+1<Ride.Sections.Num() && County.Shapes[Ride.Sections[Index+1]].Height<=Station)++Index;
    const auto& S=County.Shapes[Ride.Sections[Index]];
    const FVector A(S.X-County.CX,County.CY-S.Y,S.Z),B(S.X2-County.CX,County.CY-S.Y2,S.Z2);
    const double T=(Station-S.Height)/(B-A).Size2D();
    const FVector Axis=(B-A).GetSafeNormal2D();
    auto Right=[&](int32 Delta)
    {
        FVector Side(-Axis.Y,Axis.X,0.);
        if(!Ride.Sections.IsValidIndex(Index+Delta))return Side;
        const auto& Adj=County.Shapes[Ride.Sections[Index+Delta]];
        const FVector D=FVector(Adj.X2-Adj.X,Adj.Y-Adj.Y2,0.).GetSafeNormal2D();
        const double Dot=Axis.Dot(D);
        return Dot>.45?(Side+FVector(-D.Y,D.X,0.))/(1.+Dot):Side;
    };
    FCountyBoreProfile Section(S.Width*.5,int32(S.Depth));
    const double Offset=Section.Count==2?Section.Offset:FMath::Min(1.71,.21*S.Width);
    const double Lift=1.57+FMath::Clamp(County.Span*.00004,.086,6.);
    return (FMath::Lerp(A,B,T)+FMath::Lerp(Right(-1),Right(1),T)*Offset*Ride.Direction+FVector(0,0,Lift))*100.;
}

void ACountyHUD::ExitRoadView()
{
    Centre=Ride.PreviousCentre;Span=Ride.PreviousSpan;
    Ride=FRoadView();
    bHidden=false;bMapHit=false;bView=true;
    SetView();
}

void ACountyHUD::MoveRoadView(double Dt)
{
    APlayerController* PC=GetOwningPlayerController();
    if(PC->WasInputKeyJustPressed(EKeys::Escape)){ExitRoadView();return;}
    if(PC->WasInputKeyJustPressed(EKeys::Tab))bHidden=!bHidden;
    if(PC->WasInputKeyJustPressed(EKeys::SpaceBar))Ride.Moving=!Ride.Moving;
    int32 Manual=int32(PC->IsInputKeyDown(EKeys::W))-int32(PC->IsInputKeyDown(EKeys::S));
    if(Manual)Ride.Moving=false;
    const double Step=(Manual?Manual:Ride.Moving?1:0)*Ride.Direction*FMath::Min(.1,Dt)*
        (PC->IsInputKeyDown(EKeys::LeftShift)?26.:12.);
    Ride.Station=FMath::Clamp(Ride.Station+Step,Ride.First,Ride.Last);
    if(Ride.Station==Ride.First || Ride.Station==Ride.Last)Ride.Moving=false;
    const auto Eye=RoadEye(Ride.Station);
    Centre=FVector2D(County.CX+Eye.X*.01,County.CY-Eye.Y*.01);
    if(FVector2D::Distance(Centre,LastCameraRequest)>Span*.22)bView=true;
    SetView();
}

void ACountyHUD::DrawRoadView()
{
    const float X=(ScreenW-754)*.5f,Y=ScreenH-62;
    FrameBox(X,Y,754,44);
    Label(FString::Printf(TEXT("%s   /   %.0f m"),Ride.Tunnel?TEXT("TUNNEL"):TEXT("BRIDGE"),Ride.Station),
        X+16,Y+13,15,FLinearColor::White,193,true);
    if(Segment(Ride.Moving?TEXT("Pause"):TEXT("Travel"),TEXT(""),X+210,Y+5,92,34,true))Ride.Moving=!Ride.Moving;
    Label(TEXT("W / S   Move      Shift   Fast      Tab   Hide"),X+325,Y+14,14,FLinearColor::White,282);
    if(Segment(TEXT("Exit    Esc"),TEXT(""),X+616,Y+5,132,34))ExitRoadView();
}
