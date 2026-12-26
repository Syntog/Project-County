#include "CountyGame.h"
#include "Engine/GameViewportClient.h"
#include "Engine/World.h"
#include "CollisionShape.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"

// A heightfield only describes the valley underneath a bridge. Keep the
// camera centred on the deck over water without changing terrain picking.
double ACountyHUD::SightHeight(const FVector2D& P) const
{
    const double Terrain=Landscape.Height(P.X,P.Y);
    const double Width=VisibleSpan();
    if(Width>2200. || County.Roads<=0)return Terrain;
    double Height=Terrain;
    for(const int32 I:BridgeShapes)
    {
        const auto& S=County.Shapes[I];
        FVector2D A(S.X,S.Y),D(S.X2-S.X,S.Y2-S.Y);
        const double T=FMath::Clamp((P-A).Dot(D)/FMath::Max(.0001,D.SizeSquared()),0.,1.);
        const double Distance=FVector2D::Distance(P,A+D*T)-.5*S.Width;
        const double Taper=FMath::SmoothStep(0.,FMath::Max(20.,Width*.14),Distance);
        Height=FMath::Max(Height,FMath::Lerp(FMath::Lerp(S.Z,S.Z2,T),Terrain,Taper));
    }
    return Height;
}

void ACountyHUD::CrossingVista(int32 Index)
{
    struct FView { double X,Y,Size,Yaw,Pitch;const TCHAR* Name; };
    static const FView Stops[]={
        {723800,808300,650,-62,26,TEXT("Granite Narrows")},
        {723800,808300,245,-55,20,TEXT("Bridge deck")},
        {724118,808300,133,-9,18,TEXT("West portal")},
        {723365,808206,435,145,48,TEXT("County road junction")},
        {724498,808300,158,-166,21,TEXT("East portal")},
        {723588,808296,160,-6,18,TEXT("West approach")}
    };
    VistaIndex=Index%UE_ARRAY_COUNT(Stops);
    const auto& Stop=Stops[VistaIndex];
    Centre=FVector2D(Stop.X,Stop.Y);Heading=Stop.Yaw;Tilt=Stop.Pitch;Span=Stop.Size;
    bExpandedMap=bView=bFirst=false;
    Action(TEXT("view"));
    Message=Stop.Name;ShowUntil=Elapsed+2.;
}

void ACountyHUD::TestCrossing()
{
    const FString Dir=FPaths::ProjectSavedDir()/TEXT("CountyTests");
    auto Fail=[this](const TCHAR* Reason){Message=Reason;TestPhase=-1;};
    // Enter via the same preset and create buttons as a player. Also verify
    // that the preview service can resolve the new preset before launch.
    if(TestPhase==0 || TestPhase>=100)
    {
        const float MX=(ScreenW-FMath::Min(ScreenH,ScreenW-580.f))*.535f;
        const float W=FMath::Min(398.f,MX-(MX<323?30:40));
        const float L=(MX-W)*.5f;
        if(!Setup.Error.IsEmpty()){Fail(*Setup.Error);return;}
        switch(TestPhase)
        {
        case 0:
            IFileManager::Get().MakeDirectory(*Dir,true);
            PauseModal();Setup.Open(true);TestPhase=100;break;
        case 100:
            SignalClick=FVector2D(L+W-28,27);++TestPhase;break;
        case 101:
            if(!Setup.bPresets){Fail(TEXT("Preset list did not open."));return;}
            SignalClick=FVector2D(L+W*.5f,352+2*(ScreenH-750)/5);++TestPhase;break;
        case 102:
            if(Setup.Draft.Preset!=11){Fail(TEXT("Granite Narrows missing from preset list."));return;}
            if(!Setup.Current.IsValid())return;
            FScreenshotRequest::RequestScreenshot(Dir/TEXT("GraniteSetup.png"),false,false);
            ++TestPhase;break;
        case 103:
            SignalClick=FVector2D(L+W-75,ScreenH-40);TestPhase=1;break;
        }
        TestWait=Elapsed+.35;
        return;
    }
    const TCHAR* Names[]={TEXT("Narrows.png"),TEXT("Span.png"),TEXT("Portal.png"),
        TEXT("Junction.png"),TEXT("EastPortal.png"),TEXT("Approach.png")};
    if(TestPhase==29)
    {
        const FVector Above((Centre.X-County.CX)*100.,(County.CY-Centre.Y)*100.,(TestGround+2.)*100.);
        if(County.Roads!=7 || !BridgeShapes.IsEmpty() || GetWorld()->LineTraceTestByChannel(
            Above,Above-FVector(0,0,400.),ECC_Vehicle))
        {Fail(TEXT("Demolished bridge retained its deck or collision."));return;}
        TestPhase=32;Action(TEXT("load"),TEXT(""),0,TEXT("Granite"));return;
    }
    if(!InNarrows() || County.Roads!=8 || !Landscape.HasPavement() || !Landscape.RoadVertices())
    {Fail(TEXT("Missing playable crossing, road texture or deck vertices."));return;}
    if(TestPhase<=2*UE_ARRAY_COUNT(Names))
    {
        const int32 Index=(TestPhase-1)/2;
        if(TestPhase%2)
        {
            bHidden=Index!=0;
            if(Index)CrossingVista(Index);
            TestWait=Elapsed+.92;
        }
        else
        {
            int32 Piers=0,Portals=0;
            for(const auto& S:County.Shapes)
            {
                if(S.Type==TEXT("pier"))++Piers;
                if(S.Type==TEXT("tunnel") && (int32(S.Yaw)&48))++Portals;
            }
            if(Index==0 && (Piers<2 || SightHeight(Centre)-Landscape.Height(Centre.X,Centre.Y)<15.))
            {Fail(TEXT("Missing piers or bridge clearance."));return;}
            if((Index==2||Index==4)&&Portals!=1){Fail(TEXT("Expected one tunnel opening."));return;}
            if((Index==1||Index==2||Index==4) && !Landscape.CheckRoadCollision(County,Index!=1,Message))
            {TestPhase=-1;return;}
            FScreenshotRequest::RequestScreenshot(Dir/Names[Index],false,false);
            TestWait=Elapsed+.5;
        }
        ++TestPhase;return;
    }
    if(TestPhase==13){++TestPhase;CrossingVista(1);return;}
    if(TestPhase==14 || TestPhase==18)
    {
        bHidden=false;
        const float ButtonX=TestPhase==14 && !TunnelShapes.IsEmpty()?450.f:275.f;
        SignalClick=FVector2D(ButtonX,74);
        ++TestPhase;TestWait=Elapsed+.5;return;
    }
    if(TestPhase==15 || TestPhase==19 || TestPhase==21 || TestPhase==23)
    {
        if(!Ride.Active() || Ride.Last-Ride.First<250.){Fail(TEXT("Road route is incomplete."));return;}
        Ride.Station=FMath::Lerp(Ride.First,Ride.Last,TestPhase==19?.018:TestPhase==23?.89:.5);
        const FVector Eye=RoadEye(Ride.Station);
        Centre=FVector2D(County.CX+Eye.X*.01,County.CY-Eye.Y*.01);
        Action(TEXT("view"));
        bHidden=TestPhase!=19;
        SetView();
        TestWait=Elapsed+1.2;++TestPhase;return;
    }
    if(TestPhase==16 || TestPhase==20 || TestPhase==22 || TestPhase==24)
    {
        const TCHAR* Name=TestPhase==16?TEXT("BridgeRide.png"):TestPhase==20?TEXT("Entrance.png"):
            TestPhase==22?TEXT("Tunnel.png"):TEXT("Daylight.png");
        if(!Ride.Active() || FVector2D::Distance(Centre,FVector2D(County.CX,County.CY))>County.Span*.25)
        {Fail(TEXT("Road-level view lost its terrain window."));return;}
        FFileHelper::SaveStringToFile(FString::Printf(TEXT("%s s=%.2f first=%.2f last=%.2f center=%.2f,%.2f window=%.2f,%.2f span=%.2f grid=%d\n"),
            Name,Ride.Station,Ride.First,Ride.Last,Centre.X,Centre.Y,County.CX,County.CY,County.Span,County.Grid),
            *(Dir/TEXT("inspection.txt")),FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM,&IFileManager::Get(),FILEWRITE_Append);
        FScreenshotRequest::RequestScreenshot(Dir/Name,false,false);
        if(!Landscape.CheckRoadCollision(County,Ride.Tunnel,Message)){TestPhase=-1;return;}
        if(TestPhase==16 || TestPhase==22)
        {
            // Sweep the same lane the inspection camera follows through both
            // approaches, across every section joint and out of the far end.
            const auto Car=FCollisionShape::MakeBox(FVector(176.,89.,69.));
            for(double At=Ride.First+2.;At<Ride.Last-2.;At+=4.)
            {
                const FVector From=RoadEye(At)-FVector(0,0,42.);
                const FVector To=RoadEye(FMath::Min(At+4.,Ride.Last-2.))-FVector(0,0,42.);
                FHitResult Hit;
                if(GetWorld()->SweepSingleByChannel(Hit,From,To,(To-From).Rotation().Quaternion(),ECC_Vehicle,Car))
                {
                    Message=FString::Printf(TEXT("Blocked %s lane at %.1f m by %s"),
                        Ride.Tunnel?TEXT("tunnel"):TEXT("bridge"),At,*GetNameSafe(Hit.GetComponent()));
                    TestPhase=-1;return;
                }
                FCollisionQueryParams Wheel;
                Wheel.bTraceComplex=true;
                if(!GetWorld()->LineTraceSingleByChannel(Hit,From,From-FVector(0,0,160.),ECC_WorldDynamic,Wheel) ||
                   FMath::Abs(Hit.Distance-115.)>10.)
                {
                    Message=FString::Printf(TEXT("Pavement discontinuity at %.1f m, hit %s after %.1f cm"),
                        At,*GetNameSafe(Hit.GetComponent()),Hit.Distance);
                    TestPhase=-1;return;
                }
            }
        }
        TestWait=Elapsed+.5;++TestPhase;return;
    }
    if(TestPhase==17)
    {
        // Change only the normals. A second frame from this same camera
        // verifies that the cooked shader actually samples them.
        Landscape.BindPavement(true);TestPhase=30;TestWait=Elapsed+1.2;return;
    }
    if(TestPhase==30)
    {
        FScreenshotRequest::RequestScreenshot(Dir/TEXT("FlatSurface.png"),false,false);
        TestWait=Elapsed+.5;TestPhase=31;return;
    }
    if(TestPhase==31)
    {
        Landscape.BindPavement();ExitRoadView();TestPhase=18;CrossingVista(2);return;
    }
    if(TestPhase==25){ExitRoadView();++TestPhase;Action(TEXT("save"),TEXT(""),0,TEXT("Granite"));return;}
    if(TestPhase==26){++TestPhase;Action(TEXT("load"),TEXT(""),0,TEXT("Granite"));return;}
    if(TestPhase==27){++TestPhase;CrossingVista(1);TestWait=Elapsed+.55;return;}
    if(TestPhase==28)
    {
        Point=Centre;TestGround=SightHeight(Centre);
        ++TestPhase;Action(TEXT("demolish"));TestWait=Elapsed+.7;return;
    }
    FFileHelper::SaveStringToFile(FString::Printf(TEXT("PASS roads=%d farms=%d shapes=%d"),
        County.Roads,County.Farms,County.Shapes.Num()),*(Dir/TEXT("roads.txt")));
    FPlatformMisc::RequestExit(false);
}
