// Members of FDetails. Road cross-sections use the same metre coordinates
// as CountyShapes.Roads and the same class IDs as RoadNetwork.RoadProfile.
void Highway(const FCountyShape& S)
{
    const bool Bridge=S.Type==TEXT("bridge"), Tunnel=S.Type==TEXT("tunnel");
    const Vec Start(S.X-F.CX,S.Y-F.CY,S.Z),End(S.X2-F.CX,S.Y2-F.CY,S.Z2);
    const double Len=(End-Start).Size2D();
    if(Len<.001 || S.Width<=0.)return;
    const Vec Forward=(End-Start).GetSafeNormal2D();
    const Vec Across(-Forward.Y,Forward.X,0);
    const int32 Kind=FMath::RoundToInt(S.Depth);
    const bool Divided=Kind==0 || Kind==8, Gravel=Kind==4;
    const bool Urban=Kind==2 || Kind==3 || Kind==5;
    const bool Detail=F.Span<5200. && G.Count()<300000;
    const bool Near=Detail && F.Span<2000. && G.Count()<180000;
    // Native windows include a margin around the camera. A minimum based on
    // the full tile made distant roads several times wider than their symbol.
    const double FloorWidth=F.Span*(F.Grid==169 || F.Grid==505?.0005:.0008);
    const double W=.5*FMath::Max(S.Width,F.Span<5200.?F.Span*.00125:FloorWidth);
    const double Raise=FMath::Clamp(F.Span*.00004,.086,6.);
    // On roads, Height is the start station along the original alignment.
    // Yaw marks junction interiors (1), crosswalk ends (2,4) and cul-de-sacs (8).
    const int32 Flags=FMath::RoundToInt(S.Yaw);
    const bool Crossing=(Flags&1)!=0;
    const bool Access=(Flags&64)!=0,Approach=(Flags&128)!=0;
    if(G.Count()>=MaxFeatureVertices && !(Bridge||Tunnel||Approach))return;
    const double Grading=Access?0.:Bridge || Tunnel || (Approach && F.Span<5200.)?1.:
        FMath::Clamp(FMath::Min((12.-Step)/6.,(5200.-F.Span)/2100.),0.,1.);
    const double Median=Kind==0?6.:(Kind==8?1.8288:0.);
    FGeometry* Surface=Gravel?Loose:Hard;
    const double Walk=Urban && Detail && !Tunnel ? 5.*.3048 : 0.;
    const double Paved=W-Walk;
    const int32 Asphalt=Gravel ? 0xa48e70 : 0x41464a;
    constexpr int32 White=0xd4d1c5, Yellow=0xdfad55;

    // Neighbouring stations share the bisector of their edge normals. This
    // keeps the curb continuous without overlapping rectangles on curves.
    // Bring the crown to zero at flat deck seats and intersections. Gravel
    // stops just below asphalt where two surveyed surfaces share a junction.
    const double BaseFall=Bridge || Tunnel || Crossing?0.:(Gravel?.035:.02);
    double FallA=BaseFall,FallB=BaseFall;
    double RecessA=Gravel && Crossing?.06:0.,RecessB=RecessA;
    auto EdgeAxis=[&](int32 Delta,double& Fall,double& Recess)
    {
        const int32 Other=int32(&S-F.Shapes.GetData())+Delta;
        if(!F.Shapes.IsValidIndex(Other))return Across;
        const FCountyShape& Next=F.Shapes[Other];
        if(Next.Width!=S.Width || Next.Depth!=S.Depth)return Across;
        if(Delta>0 ? (Next.Height<=0. || Next.X!=S.X2 || Next.Y!=S.Y2)
                   : (S.Height<=0. || Next.X2!=S.X || Next.Y2!=S.Y))return Across;
        if(Next.Type==TEXT("bridge") || Next.Type==TEXT("tunnel") || (int32(Next.Yaw)&1))Fall=0.;
        if(Gravel && (int32(Next.Yaw)&1))Recess=.06;
        const Vec Dir=Vec(Next.X2-Next.X,Next.Y2-Next.Y,0).GetSafeNormal2D();
        const double Cos=Forward.Dot(Dir);
        return Cos>.45 ? (Across+Vec(-Dir.Y,Dir.X,0))/(1.+Cos) : Across;
    };
    const Vec LeftAxis=EdgeAxis(-1,FallA,RecessA),RightAxis=EdgeAxis(1,FallB,RecessB);
    if(F.Span>=5200. && !Bridge && !Tunnel)
    {
        DrapeStrip(Start-LeftAxis*W,End-RightAxis*W,End+RightAxis*W,Start+LeftAxis*W,Raise,Paint(Asphalt));
        return;
    }
    if(Bridge || Tunnel)RoadStructure(S,Start,End,LeftAxis,RightAxis,W,Raise,Flags);
    auto Point=[&](double Along,double Offset,double Lift)
    {
        // Crossing stripes can extend beyond a short station at a portal.
        // Continue along its tangent, never extrapolate the bend normal.
        const double T=FMath::Clamp(Along/Len,0.,1.);
        Vec P=FMath::Lerp(Start,End,T)+Forward*(Along-T*Len)+FMath::Lerp(LeftAxis,RightAxis,T)*Offset;
        // Share one design elevation across the section. Normal crossfall
        // drains to the shoulders. A bridge keeps the rail-seat elevation.
        const double Crown=FMath::Lerp(FallA,FallB,T);
        const double Fall=FMath::Max(0.,FMath::Abs(Offset)-Median)*Crown;
        const double Design=P.Z-Fall-FMath::Lerp(RecessA,RecessB,T);
        P.Z=Grading>=1.?Design:FMath::Lerp(GroundAt(P),Design,Grading);
        P.Z+=Raise+Lift;
        return P;
    };
    if(Collision && (Bridge || Tunnel || Approach) && F.Span<5200.)
        Collision->Section(F,S,Point,Len,W,LeftAxis,RightAxis);
    if(G.Count()>=MaxFeatureVertices || (Tunnel && F.Span>=5200.))return;
    const double Interval=Detail ? FMath::Clamp(Step*.65,2.,9.) : FMath::Max(4.,Step*.75);
    const int32 Parts=FMath::Clamp(FMath::CeilToInt(Len/Interval),1,160);
    for(int32 I=0;I<Parts;++I)
    {
        const double L=Len*I/Parts,R=Len*(I+1)/Parts;
        if(!Detail)
        {
            G.Quad(Point(L,-W,0.),Point(R,-W,0.),Point(R,W,0.),Point(L,W,0.),Paint(Asphalt));
            continue;
        }
        else
        {
            // Triangulate each half separately. Paint and wheel tracks sample
            // these same triangles rather than the uneven terrain below them.
            const Vec A[3]={Point(L,-Paved,0),Point(L,0,0),Point(L,Paved,0)};
            const Vec B[3]={Point(R,-Paved,0),Point(R,0,0),Point(R,Paved,0)};
            for(int32 Lane=0;Lane<2;++Lane)
            {
                if(Surface && Surface->Count()<125000)
                    Pavement::Strip(*Surface,A[Lane],B[Lane],B[Lane+1],A[Lane+1],
                        S.Height+L,R-L,Paved*(Lane-1),Paved*Lane,Gravel);
                else G.Quad(A[Lane],B[Lane],B[Lane+1],A[Lane+1],Paint(Asphalt));
            }
            auto Deck=[&](double U,double Offset,double Lift)
            {
                const int32 Lane=Offset<0.?0:1;
                const double T=(U-L)/(R-L);
                const double V=Offset/Paved+1.-Lane;
                const Vec P=T>=V ? (1.-T)*A[Lane]+(T-V)*B[Lane]+V*B[Lane+1]
                                 : (1.-V)*A[Lane]+(V-T)*A[Lane+1]+T*B[Lane+1];
                return P+Vec(0,0,Lift);
            };
            auto Band=[&](double From,double To,double Low,double High,int32 Color,double Lift=.018)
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
                    else if(!Bridge && !Tunnel)
                    {
                        // A compacted apron meets the actual terrain samples,
                        // with a second crushed-stone slope into the cut/fill.
                        const double Lip=W+(Gravel?.23:.34),Toe=Lip+(Gravel?.48:1.08);
                        auto Foot=[&](double U)
                        {
                            Vec V=Point(U,Toe*Side,0.);
                            V.Z=GroundAt(V)-.035;
                            return V;
                        };
                        const Vec LipA=Point(L,Lip*Side,-.07),LipB=Point(R,Lip*Side,-.07);
                        const Vec FootA=Foot(L),FootB=Foot(R);
                        auto Slope=[&](Vec P,Vec Q,Vec U,Vec V,FColor Tint)
                        {
                            if(Sign>0)G.Quad(P,Q,V,U,Tint);
                            else G.Quad(U,V,Q,P,Tint);
                        };
                        Slope(InnerA,InnerB,LipA,LipB,Paint(Gravel?0x957c59:0x736e65));
                        const bool Cut=FootA.Z>InnerA.Z || FootB.Z>InnerB.Z;
                        Slope(LipA,LipB,FootA,FootB,Paint(Cut?0x827463:0x908465,.92+.073*FMath::Sin((S.Height+L)*.51)));
                        if(Near && !Access && (Shoulder>0. || Gravel))
                        {
                            // Reflectors remain fixed to surveyed distances through changing LOD.
                            constexpr double Pitch=25.;
                            const double At=Pitch*FMath::CeilToDouble((S.Height+L)/Pitch)-S.Height;
                            if(At<R)
                            {
                                Vec Base=Point(At,Side*Lip,0.);
                                const double Yaw=FMath::RadiansToDegrees(FMath::Atan2(Forward.Y,Forward.X));
                                FSite Post(G,Base,Yaw);
                                Post.Box(0,0,-.47,.09,.125,1.20,0xd3cfc0);
                                Post.Box(0,0,.73,.094,.132,.19,0x282d30);
                                Post.Box(0,0,.78,.105,.093,.07,Sign<0?0xffc84b:0xf7f3de);
                                Post.Box(0,0,.92,.09,.125,.075,0xd3cfc0);
                            }
                        }
                    }
                    if(Near && !Divided && Kind!=2 && W>2.5 && !Access)
                    {
                        // Slight changes in aggregate tone along the wheel paths.
                        const double Centre=(Paved-Shoulder)*.5;
                        for(double Delta:{-.72,.72})
                        {
                            const double Track=Side*(Centre+Delta);
                            if(Tracks && !Gravel && Tracks->Count()<90000)
                            {
                                // Polished asphalt uses the same UVs as the aggregate below.
                                const double Lo=Track-.175,Hi=Track+.175;
                                Pavement::Strip(*Tracks,Deck(L,Lo,.005),Deck(R,Lo,.005),
                                    Deck(R,Hi,.005),Deck(L,Hi,.005),S.Height+L,R-L,Lo,Hi,false);
                            }
                            else if(Gravel)Band(L,R,Track-.14,Track+.14,0xb29c77,.008);
                        }
                    }
                    if(Shoulder>0.)
                    {
                        const double Edge=Side*(W-Shoulder);
                        Band(L,R,FMath::Min(Edge,W*Side),FMath::Max(Edge,W*Side),0x515254,.008);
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
            P.Z=FMath::Lerp(GroundAt(P),End.Z,Grading)+Raise+Lift;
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
