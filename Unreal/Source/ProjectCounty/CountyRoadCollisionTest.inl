#include "CollisionShape.h"

// Called by the rendered Windows test after an actual road frame has settled.
// World queries intentionally include every actor, including the native ground.
bool FCountyScene::CheckRoadCollision(const FCountyFrame& Frame,bool Tunnel,FString& Error) const
{
    auto Fail=[&](const TCHAR* Text){Error=Text;return false;};
    auto* Body=RoadBody.Get();
    if(!Body || Body->GetCollisionEnabled()!=ECollisionEnabled::QueryAndPhysics ||
       Body->GetCollisionResponseToChannel(ECC_Visibility)!=ECR_Ignore ||
       Body->GetCollisionResponseToChannel(ECC_PhysicsBody)!=ECR_Block)
        return Fail(TEXT("Missing vehicle body or invalid terrain-picking channels."));
    UWorld* World=Body->GetWorld();
    const auto* Kind=Tunnel?TEXT("tunnel"):TEXT("bridge");
    const double Lift=FMath::Clamp(Frame.Span*.00004,.086,6.);
    auto Local=[&](double X,double Y,double Z)
    {
        return FVector(X-Frame.CX,Frame.CY-Y,Z+Lift);
    };
    const FCountyShape* Selected=nullptr;
    const FCountyShape* Portal=nullptr;
    double Best=TNumericLimits<double>::Max();
    for(const auto& S:Frame.Shapes)
    {
        if(S.Type!=Kind)continue;
        if(Tunnel && (int32(S.Yaw)&48))Portal=&S;
        FVector P=Local((S.X+S.X2)*.5,(S.Y+S.Y2)*.5,0.);
        if(P.SizeSquared2D()>=Best || FMath::Abs(S.X2-S.X)+FMath::Abs(S.Y2-S.Y)<.08)continue;
        // Select an open bay for the transverse underpass sweep.
        if(!Tunnel && Frame.Shapes.ContainsByPredicate([&](const FCountyShape& Pier)
        {
            return Pier.Type==TEXT("pier") &&
                (P-Local(Pier.X,Pier.Y,0.)).SizeSquared2D()<36.;
        }))continue;
        Selected=&S;
        Best=P.SizeSquared2D();
    }
    if(!Selected)return Fail(TEXT("No surveyed span visible for collision checks."));
    const auto& S=*Selected;
    const double W=S.Width*.5;
    const FCountyBoreProfile P(W,int32(S.Depth));
    const FVector A=Local(S.X,S.Y,S.Z),B=Local(S.X2,S.Y2,S.Z2);
    const FVector Forward=(B-A).GetSafeNormal2D(),Across(Forward.Y,-Forward.X,0.);
    const FVector Center=(A+B)*.5;
    const FVector Up=FVector::UpVector;
    const FVector Lane=Center+Across*(Tunnel?P.Center(0):0.);
    FHitResult Hit;
    FCollisionQueryParams Simple;
    FCollisionQueryParams Complex;
    Complex.bTraceComplex=true;
    // Two wheel paths, a suspension ray and a tyre sweep through the surface.
    for(double Sign:{-1.,1.})
    {
        const FVector At=Lane+Across*(.87*Sign);
        if(!World->LineTraceSingleByChannel(Hit,(At+Up*1.5)*100.,(At-Up)*100.,ECC_WorldDynamic,Complex) ||
           Hit.GetComponent()!=Body || FMath::Abs(Hit.ImpactPoint.Z-At.Z*100.)>8. || Hit.ImpactNormal.Z<.80)
        {
            Error=FString::Printf(TEXT("%s suspension miss at %.2f,%.2f,%.2f on station %.2f. Hit %s own=%d z=%.2f n=%.2f span=%.2f"),
                Kind,At.X,At.Y,At.Z,S.Height,*GetNameSafe(Hit.GetComponent()),Hit.GetComponent()==Body,
                Hit.ImpactPoint.Z*.01,Hit.ImpactNormal.Z,Frame.Span);
            return false;
        }
        if(!World->SweepSingleByChannel(Hit,(At+Up*1.5)*100.,(At-Up)*100.,FQuat::Identity,ECC_Vehicle,
            FCollisionShape::MakeSphere(32.f),Simple) || Hit.GetComponent()!=Body || Hit.ImpactNormal.Z<.80)
            return Fail(TEXT("Vehicle tyre did not land on its road surface."));
    }
    const double Wall=Tunnel?P.Half:W;
    const FVector SideTest=Lane+Up*(Tunnel?1.2:.55);
    if(!World->SweepSingleByChannel(Hit,SideTest*100.,(SideTest+Across*(Wall+1.))*100.,FQuat::Identity,
        ECC_Vehicle,FCollisionShape::MakeSphere(14.f),Simple) || Hit.GetComponent()!=Body ||
        FMath::Abs((Hit.ImpactPoint*.01-SideTest).Dot(Across)-Wall)>.58)
        return Fail(Tunnel?TEXT("Vehicle missed the bore wall."):TEXT("Vehicle missed the bridge rail."));
    const auto Car=FCollisionShape::MakeBox(FVector(172.,87.,68.));
    if(!Tunnel)
    {
        const FVector Low=Center-Up*3.8;
        const FVector Offset=Across*(W+3.);
        if(World->SweepTestByChannel((Low-Offset)*100.,(Low+Offset)*100.,Across.Rotation().Quaternion(),
            ECC_Vehicle,Car,Simple))
            return Fail(TEXT("A vehicle cannot pass under the open bridge bay."));
    }
    else
    {
        if(!World->LineTraceSingleByChannel(Hit,(Lane+Up*2.)*100.,(Lane+Up*10.)*100.,ECC_Vehicle,Simple) ||
            Hit.GetComponent()!=Body || FMath::Abs((Hit.ImpactPoint*.01-Lane).Z-P.Spring-P.Rise)>.15)
            return Fail(TEXT("Tunnel collision roof differs from the arch."));
        // Traverse the projected 6 m entrance as well as the surveyed boundary.
        const auto& T=Portal?*Portal:S;
        FVector Start=Local(T.X,T.Y,T.Z),End=Local(T.X2,T.Y2,T.Z2);
        const FVector Dir=(End-Start)/(End-Start).Size2D();
        const FVector Offset=FVector(Dir.Y,-Dir.X,0.)*P.Center(0)+Up*1.12;
        const FVector Origin=Portal?((int32(T.Yaw)&16)?Start:End):(Start+End)*.5;
        const FVector From=Origin+Offset-Dir*12.,To=Origin+Offset+Dir*12.;
        if(World->SweepTestByChannel(From*100.,To*100.,Dir.Rotation().Quaternion(),ECC_Vehicle,Car,Simple))
            return Fail(TEXT("A vehicle cannot traverse the tunnel or its entrance."));
    }
    return true;
}
