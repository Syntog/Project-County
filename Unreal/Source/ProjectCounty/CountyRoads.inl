// Members of FDetails. Road cross-sections use the same metre coordinates
// as CountyShapes.Roads and the same class IDs as RoadNetwork.RoadProfile.
void Highway(const FCountyShape& S)
{
    if(G.Count()>=MaxFeatureVertices)return;
    const bool Bridge=S.Type==TEXT("bridge"), Tunnel=S.Type==TEXT("tunnel");
    const bool River=S.Type==TEXT("river");
    const Vec Start(S.X-F.CX,S.Y-F.CY,S.Z),End(S.X2-F.CX,S.Y2-F.CY,S.Z2);
    const double Len=(End-Start).Size2D();
    if(Len<.001 || S.Width<=0.)return;
    const Vec Forward=(End-Start).GetSafeNormal2D();
    const Vec Across(-Forward.Y,Forward.X,0);
    const int32 Kind=FMath::RoundToInt(S.Depth);
    const bool Divided=Kind==0 || Kind==8, Gravel=Kind==4;
    const bool Urban=Kind==2 || Kind==3 || Kind==5;
    const bool Detail=F.Span<5200. && !River && !Tunnel && G.Count()<300000;
    const bool Near=Detail && F.Span<2000. && G.Count()<180000;
    const double W=.5*FMath::Max(S.Width,F.Span*.00125);
    const double Raise=FMath::Clamp(F.Span*.00004,.086,6.);
    // On roads, Height is the start station along the original alignment.
    // Yaw marks junction interiors (1), crosswalk ends (2,4) and cul-de-sacs (8).
    const int32 Flags=River ? 0 : FMath::RoundToInt(S.Yaw);
    const bool Crossing=(Flags&1)!=0;
    const double Walk=Urban && Detail ? 5.*.3048 : 0.;
    const double Paved=W-Walk;
    const int32 Asphalt=Gravel ? 0xa48e70 : 0x41464a;
    constexpr int32 White=0xd4d1c5, Yellow=0xdfad55;

    // Neighbouring stations share the bisector of their edge normals. This
    // keeps the curb continuous without overlapping rectangles on curves.
    auto EdgeAxis=[&](int32 Delta)
    {
        const int32 Other=int32(&S-F.Shapes.GetData())+Delta;
        if(River || !F.Shapes.IsValidIndex(Other))return Across;
        const FCountyShape& Next=F.Shapes[Other];
        if(Next.Width!=S.Width || Next.Depth!=S.Depth)return Across;
        if(Delta>0 ? (Next.Height<=0. || Next.X!=S.X2 || Next.Y!=S.Y2)
                   : (S.Height<=0. || Next.X2!=S.X || Next.Y2!=S.Y))return Across;
        const Vec Dir=Vec(Next.X2-Next.X,Next.Y2-Next.Y,0).GetSafeNormal2D();
        const double Cos=Forward.Dot(Dir);
        return Cos>.45 ? (Across+Vec(-Dir.Y,Dir.X,0))/(1.+Cos) : Across;
    };
    const Vec LeftAxis=EdgeAxis(-1),RightAxis=EdgeAxis(1);
    auto Point=[&](double Along,double Offset,double Lift)
    {
        // Crossing stripes can extend beyond a short station at a portal.
        // Continue along its tangent, never extrapolate the bend normal.
        const double T=FMath::Clamp(Along/Len,0.,1.);
        Vec P=FMath::Lerp(Start,End,T)+Forward*(Along-T*Len)+FMath::Lerp(LeftAxis,RightAxis,T)*Offset;
        if(!Bridge && !River)P.Z=GroundAt(P);
        P.Z+=Raise+Lift;
        return P;
    };
    const double Interval=Detail ? FMath::Clamp(Step*.65,2.,9.) : FMath::Max(4.,Step*.75);
    const int32 Parts=FMath::Clamp(FMath::CeilToInt(Len/Interval),1,160);
    for(int32 I=0;I<Parts;++I)
    {
        const double L=Len*I/Parts,R=Len*(I+1)/Parts;
        if(Tunnel)
        {
            if((FMath::FloorToInt((S.Height+L)/8.)&1)==0)
                G.Quad(Point(L,-W*.42,.05),Point(R,-W*.42,.05),Point(R,W*.42,.05),Point(L,W*.42,.05),Paint(0x9c8570));
            continue;
        }
        if(!Detail)
        {
            G.Quad(Point(L,-W,0.),Point(R,-W,0.),Point(R,W,0.),Point(L,W,0.),Paint(River?0x438a93:Asphalt));
            if(!Bridge)continue;
        }
        else
        {
            // Triangulate each half separately. Paint and wheel tracks sample
            // these same triangles rather than the uneven terrain below them.
            const Vec A[3]={Point(L,-Paved,0),Point(L,0,0),Point(L,Paved,0)};
            const Vec B[3]={Point(R,-Paved,0),Point(R,0,0),Point(R,Paved,0)};
            for(int32 Lane=0;Lane<2;++Lane)
                G.Quad(A[Lane],B[Lane],B[Lane+1],A[Lane+1],Paint(Asphalt));
            auto Deck=[&](double U,double Offset,double Lift)
            {
                const int32 Lane=Offset<0.?0:1;
                const double T=(U-L)/(R-L);
                const double V=Offset/Paved+1.-Lane;
                const Vec P=T>=V ? (1.-T)*A[Lane]+(T-V)*B[Lane]+V*B[Lane+1]
                                 : (1.-V)*A[Lane]+(V-T)*A[Lane+1]+T*B[Lane+1];
                return P+Vec(0,0,Lift);
            };
            auto Band=[&](double From,double To,double Low,double High,int32 Color,double Lift=.048)
            {
                G.Quad(Deck(From,Low,Lift),Deck(To,Low,Lift),Deck(To,High,Lift),Deck(From,High,Lift),Paint(Color));
            };
            auto Dashes=[&](double Offset,int32 Color)
            {
                // Anchor the 12 m cycle to the road, even when clipping or
                // sampling splits a dash between multiple stations.
                for(double U=12.*FMath::FloorToDouble((S.Height+L)/12.)-S.Height;U<R;U+=12.)
                    if(U+3.65>L)Band(FMath::Max(U,L),FMath::Min(U+3.65,R),Offset-.078,Offset+.078,Color);
            };
            if(!Crossing)
            {
                const double Median=Kind==0?6.:(Kind==8?1.8288:0.);
                const double Shoulder=Kind==0?3.048:(Kind==8||Kind==1?1.2192:(Kind==7?.9144:0.));
                if(Divided)Band(L,R,-Median,Median,0x708052,.026);
                for(int32 Sign:{-1,1})
                {
                    const int32 Index=Sign+1;
                    const double Side=double(Sign);
                    const Vec InnerA=A[Index],InnerB=B[Index];
                    if(Walk>0.)
                    {
                        // The walk occupies the outside five feet of the
                        // profile. No concrete face extends under the road.
                        const Vec Rise(0,0,.115);
                        const Vec OuterA=Point(L,W*Side,.085),OuterB=Point(R,W*Side,.085);
                        Vec LipA=InnerA+Rise,LipB=InnerB+Rise;
                        const double Tone=.95+.035*FMath::Sin((S.Height+L)*.53);
                        if(Sign>0)
                        {
                            G.Quad(InnerA,InnerB,LipB,LipA,Paint(0x797870));
                            G.Quad(LipA,LipB,OuterB,OuterA,Paint(0xaaa79b,Tone));
                            G.Quad(OuterA,OuterB,OuterB-Vec(0,0,.38),OuterA-Vec(0,0,.38),Paint(0x756f64));
                        }
                        else
                        {
                            G.Quad(InnerB,InnerA,LipA,LipB,Paint(0x797870));
                            G.Quad(OuterA,OuterB,LipB,LipA,Paint(0xaaa79b,Tone));
                            G.Quad(OuterB,OuterA,OuterA-Vec(0,0,.38),OuterB-Vec(0,0,.38),Paint(0x756f64));
                        }
                    }
                    else if(!Bridge && Kind!=6)
                    {
                        const double Edge=W+(Gravel?.38:.6);
                        const Vec OuterA=Point(L,Edge*Side,-.03),OuterB=Point(R,Edge*Side,-.03);
                        const auto Tint=Paint(Gravel?0x8a785a:0x726e65);
                        if(Sign>0)G.Quad(InnerA,InnerB,OuterB,OuterA,Tint);
                        else G.Quad(OuterA,OuterB,InnerB,InnerA,Tint);
                    }
                    if(Near && !Divided && Kind!=2 && W>2.5)
                    {
                        // Slight changes in aggregate tone along the wheel paths.
                        const double Centre=(Paved-Shoulder)*.5;
                        for(double Delta:{-.72,.72})
                        {
                            const double Track=Side*(Centre+Delta);
                            Band(L,R,Track-.17,Track+.17,Gravel?0xb59e7b:0x3a3e42,.016);
                        }
                    }
                    if(Shoulder>0.)
                    {
                        const double Edge=Side*(W-Shoulder);
                        Band(L,R,FMath::Min(Edge,W*Side),FMath::Max(Edge,W*Side),0x515254,.021);
                        Band(L,R,Edge-.075,Edge+.075,White);
                    }
                    if(Divided)
                    {
                        const double Inside=Median+(Kind==0?1.2192:.6096);
                        Band(L,R,Side*Inside-.075,Side*Inside+.075,Yellow);
                        Dashes(Side*(Inside+W-Shoulder)*.5,White);
                    }
                    if(Kind==2)
                    {
                        Band(L,R,Side*1.83-.07,Side*1.83+.07,Yellow);
                        Dashes(Side*1.55,Yellow);
                        Dashes(Side*(Paved+1.83)*.5,White);
                    }
                }
                if(Kind==3 || Kind==1 || Kind==7)
                {
                    Band(L,R,-.19,-.055,Yellow);
                    Band(L,R,.055,.19,Yellow);
                }
                if(Kind==5)Dashes(0.,0xc8ad70);
            }
        }
        if(Bridge)
        {
            for(double Sign:{-1.,1.})
            {
                const double Edge=W*Sign;
                Vec From=Point(L,Edge,-1.25),To=Point(R,Edge,-1.25);
                if(Sign>0)Swap(From,To);
                const Vec Rise(0,0,1.95);
                G.Quad(From,To,To+Rise,From+Rise,Paint(0x8e8c84));
                if(Detail)
                {
                    G.Quad(Point(L,Edge-.18,.7),Point(R,Edge-.18,.7),
                           Point(R,Edge+.18,.7),Point(L,Edge+.18,.7),Paint(0xbcbab3));
                    G.Quad(To+Vec(0,0,1.24),From+Vec(0,0,1.24),From+Rise,To+Rise,Paint(0xa7a69f));
                }
            }
            for(double U=32.*FMath::CeilToDouble((S.Height+L)/32.)-S.Height;U<R;U+=32.)
            {
                const Vec Mid=Point(U,0.,0.);
                const double Bottom=GroundAt(Mid)-.7;
                if(Mid.Z>Bottom+1.5)
                {
                    FSite Pier(G,Vec(Mid.X,Mid.Y,Bottom),FMath::RadiansToDegrees(FMath::Atan2(Forward.Y,Forward.X)));
                    Pier.Box(0,0,0,1.7,W*1.24,Mid.Z-Bottom-.45,0x968f82);
                    Pier.Box(0,0,Mid.Z-Bottom-1.1,2.45,W*1.95,1.,0xaaa598);
                }
            }
        }
        if(G.Count()>=MaxFeatureVertices)return;
    }
    if(Detail && Urban && !Bridge && (Flags&6) && F.Span<2800.)
    {
        // Only junctions with three or more arms get pedestrian crossings.
        // Extend from the cut into the junction, leaving the approach clear.
        for(double Sign:{-1.,1.})
        {
            if(!(Flags&(Sign>0?2:4)))continue;
            const double At=Sign>0?0.:Len;
            const int32 Bars=FMath::Max(2,FMath::FloorToInt((Paved-.2)*2./.64));
            const double Spacing=(Paved-.2)*2./Bars;
            for(int32 I=0;I<Bars;++I)
            {
                const double Centre=-Paved+.2+(I+.5)*Spacing;
                const double L=At+(Sign>0?.2:-1.84),R=L+1.64;
                G.Quad(Point(L,Centre-.16,.07),Point(R,Centre-.16,.07),
                       Point(R,Centre+.16,.07),Point(L,Centre+.16,.07),Paint(0xd2cec0));
            }
        }
    }
    if(Detail && (Flags&8))
    {
        // The simulation reserves a 14 m radius only on surveyed turnarounds.
        constexpr double Radius=14.;
        const double Mouth=UE_DOUBLE_PI-FMath::Asin(Paved/(Radius-Walk));
        auto Rim=[&](double Angle,double Distance,double Lift)
        {
            Vec P=End+(Forward*FMath::Cos(Angle)+Across*FMath::Sin(Angle))*Distance;
            P.Z=GroundAt(P)+Raise+Lift;
            return P;
        };
        constexpr int32 N=32;
        Vec Prev=Rim(-Mouth,Radius-Walk,.02),Last=Rim(-Mouth,Radius,.13);
        const Vec Hub=Rim(0.,0.,.02),Rise(0,0,.11);
        for(int32 I=1;I<=N;++I)
        {
            const double Angle=Mouth*(2.*I/N-1.);
            const Vec Inner=Rim(Angle,Radius-Walk,.02),Outer=Rim(Angle,Radius,.13);
            G.Tri(Hub,Prev,Inner,Paint(Asphalt));
            G.Quad(Inner,Prev,Prev+Rise,Inner+Rise,Paint(0x77776f));
            G.Quad(Prev+Rise,Last,Outer,Inner+Rise,Paint(0xaaa79b));
            Prev=Inner;Last=Outer;
        }
    }
}
