// Static road collision is a separate Chaos surface. The painted lanes, lamps,
// rock and terrain remain out of vehicle queries. A thin double-sided triangle
// shell lets both suspension traces and rigid bodies pass beneath the deck.
struct FRoadCollision
{
    FGeometry Mesh;

    void Face(Vec A,Vec B,Vec C,Vec D)
    {
        // Render components mirror the north axis. Bake that reflection here
        // so the physics shape has positive scale and outward surface normals.
        A.Y=-A.Y;B.Y=-B.Y;C.Y=-C.Y;D.Y=-D.Y;
        Mesh.Quad(A,D,C,B,Paint(0x808080));
    }

    void Bore(const FCountyBoreProfile& P,Vec A,Vec B,Vec AxisA,Vec AxisB)
    {
        auto Strip=[&](double Y0,double Z0,double Y1,double Z1)
        {
            Face(A+AxisA*Y0+Vec(0,0,Z0),B+AxisB*Y0+Vec(0,0,Z0),
                 B+AxisB*Y1+Vec(0,0,Z1),A+AxisA*Y1+Vec(0,0,Z1));
        };
        for(int32 I=0;I<P.Count;++I)
        {
            const double Center=P.Center(I);
            const double Inside=P.Half-P.Walk;
            Strip(Center+Inside,0,Center+Inside,P.Curb);
            Strip(Center+Inside,P.Curb,Center+P.Half,P.Curb);
            Strip(Center+P.Half,P.Curb,Center+P.Half,P.Spring);
            for(int32 J=0;J<P.Segments;++J)
            {
                const double U=UE_DOUBLE_PI*J/P.Segments,V=UE_DOUBLE_PI*(J+1)/P.Segments;
                Strip(Center+P.Half*FMath::Cos(U),P.Spring+P.Rise*FMath::Sin(U),
                      Center+P.Half*FMath::Cos(V),P.Spring+P.Rise*FMath::Sin(V));
            }
            Strip(Center-P.Half,P.Spring,Center-P.Half,P.Curb);
            Strip(Center-P.Half,P.Curb,Center-Inside,P.Curb);
            Strip(Center-Inside,P.Curb,Center-Inside,0);
        }
    }

    template<typename FPoint>
    void Section(const FCountyFrame& F,const FCountyShape& S,const FPoint& Point,
                 double Len,double W,Vec AxisA,Vec AxisB)
    {
        const Vec A=Point(0.,0.,0.),B=Point(Len,0.,0.);
        const bool Bridge=S.Type==TEXT("bridge"),Tunnel=S.Type==TEXT("tunnel");
        // Sample the same crown and miter as the road renderer. The two
        // halves also carry the approach ramps across the cut at each end.
        Face(Point(0.,-W,0.),Point(Len,-W,0.),B,A);
        Face(A,B,Point(Len,W,0.),Point(0.,W,0.));
        if(Bridge)
        {
            auto Strip=[&](double Y0,double Z0,double Y1,double Z1)
            {
                Face(A+AxisA*Y0+Vec(0,0,Z0),B+AxisB*Y0+Vec(0,0,Z0),
                     B+AxisB*Y1+Vec(0,0,Z1),A+AxisA*Y1+Vec(0,0,Z1));
            };
            // Full rail envelope. Keep traffic from sliding through the gap
            // below the top rail while keeping the girder clearance accurate.
            for(double Sign:{-1.,1.})
            {
                auto Edge=[&](double U,double Z,double V,double H)
                {
                    if(Sign>0)Strip(U,Z,V,H);else Strip(-V,H,-U,Z);
                };
                Edge(W-.39,0,W-.39,.30);
                Edge(W-.39,.30,W-.25,1.08);
                Edge(W-.25,1.08,W+.05,1.08);
                Edge(W+.05,1.08,W,-.42);
                Edge(W,-.42,W*.84,-.42);
                Edge(W*.84,-.42,W*.84,-1.19);
            }
            Strip(W*.84,-1.19,-W*.84,-1.19);
        }
        if(!Tunnel)return;
        const FCountyBoreProfile P(S.Width*.5,FMath::RoundToInt(S.Depth));
        Bore(P,A,B,AxisA,AxisB);
        // At a real portal only, continue the arch over the approach until
        // the front stonework. Never close the mouth or a clipped frame edge.
        for(int32 Side:{-1,1})
        {
            if(!(int32(S.Yaw)&(Side<0?16:32)))continue;
            const Vec Base=Side<0?A:B;
            Vec Tangent=B-A;
            const int32 Other=int32(&S-F.Shapes.GetData())+Side;
            if(F.Shapes.IsValidIndex(Other))
            {
                const auto& R=F.Shapes[Other];
                if(R.Type==TEXT("road") && (Side<0 ? R.X2==S.X && R.Y2==S.Y : R.X==S.X2 && R.Y==S.Y2))
                {
                    const Vec D(R.X2-R.X,R.Y2-R.Y,R.Z2-R.Z);
                    if(D.Size2D()>.01)Tangent=D;
                }
            }
            const Vec Forward=Tangent.GetSafeNormal2D(),Axis(-Forward.Y,Forward.X,0);
            const double Grade=FMath::Clamp(Tangent.Z/Tangent.Size2D(),-.48,.48);
            const Vec Mouth=Base+(Forward+Vec(0,0,Grade))*(Side*P.Extension);
            if(Side<0)Bore(P,Mouth,A,Axis,AxisA);else Bore(P,B,Mouth,AxisB,Axis);
        }
    }

    void Pier(const FCountyFrame& F,const FCountyShape& S)
    {
        const Vec X=Vec(S.X2,S.Y2,0.).GetSafeNormal2D(),Y(-X.Y,X.X,0);
        const double Top=S.Z+FMath::Clamp(F.Span*.00004,.086,6.);
        const Vec Base=Vec(S.X-F.CX,S.Y-F.CY,Top)+Y*S.Height;
        const double Floor=S.Depth-Top;
        if(Floor>=-1.85 || X.IsNearlyZero())return;
        const double Head=S.Width*.5*(S.Yaw>.5?.395:.855);
        const double Stem=FMath::Clamp(Head*.41,.78,2.25);
        auto Ring=[&](double Z0,double L0,double W0,double Z1,double L1,double W1)
        {
            auto Corner=[&](int32 I,double L,double W,double Z)
            {
                return Base+X*((I==0||I==3)?-L:L)+Y*(I<2?-W:W)+Vec(0,0,Z);
            };
            for(int32 I=0;I<4;++I)
            {
                const int32 J=(I+1)%4;
                Face(Corner(I,L0,W0,Z0),Corner(J,L0,W0,Z0),Corner(J,L1,W1,Z1),Corner(I,L1,W1,Z1));
            }
        };
        Ring(Floor-1.25,1.075,Stem*1.07,-2.34,.86,Stem*.875);
        Ring(-2.34,.86,Stem*.875,-1.48,1.15,Head);
        Ring(-1.48,1.15,Head,-1.08,1.15,Head);
    }

    void Publish(AActor* Owner,TWeakObjectPtr<UProceduralMeshComponent>& Body,const FCountyFrame& F)
    {
        if(F.Span<5200.)
            for(const auto& S:F.Shapes)
                if(S.Type==TEXT("pier"))Pier(F,S);
        if(!Mesh.Count())
        {
            if(Body.IsValid() && Body->GetNumSections())Body->ClearAllMeshSections();
            return;
        }
        if(!Body.IsValid())
        {
            auto* Road=NewObject<UProceduralMeshComponent>(Owner);
            Owner->AddInstanceComponent(Road);
            Road->SetupAttachment(Owner->GetRootComponent());
            Road->SetMobility(EComponentMobility::Movable);
            Road->SetCanEverAffectNavigation(false);
            Road->SetHiddenInGame(true);
            Road->SetVisibility(false);
            Road->SetCastShadow(false);
            Road->SetGenerateOverlapEvents(false);
            Road->bUseComplexAsSimpleCollision=true;
            // Synchronous swap avoids leaving the last frame's world origin
            // active during a teleport, demolition, reload or newly cut road.
            Road->bUseAsyncCooking=false;
            Road->SetCollisionEnabled(ECollisionEnabled::QueryAndPhysics);
            Road->SetCollisionObjectType(ECC_WorldStatic);
            Road->SetCollisionResponseToAllChannels(ECR_Ignore);
            // UE 5.7 Chaos Vehicles uses WorldDynamic for spring traces.
            // Visibility stays clear for terrain tools and map selection.
            for(ECollisionChannel Channel:{ECC_WorldDynamic,ECC_Vehicle,ECC_PhysicsBody,ECC_Pawn})
                Road->SetCollisionResponseToChannel(Channel,ECR_Block);
            Road->RegisterComponent();
            Body=Road;
        }
        Mesh.Section.bEnableCollision=true;
        Mesh.Section.bSectionVisible=false;
        Body->SetProcMeshSection(0,Mesh.Section);
    }
};
