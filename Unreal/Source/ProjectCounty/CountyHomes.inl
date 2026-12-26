// Members of FDetails. Lot axes are the negatives of Unity local X and Z.
// RanchCatalog.Get uses append-only IDs. Preserve each street entrance in metres,
// including the garages that switch sides between otherwise similar plans.
struct FHomeEntry { double Walk, Drive, Width; };

FHomeEntry HomeEntry(int32 Id, double W, bool Detached, uint32 Seed) const
{
    static constexpr FHomeEntry Catalog[] = {
        { 0, 0, 0 }, // procedural
        { -0.647, 0, 0 }, // 1 Wrenfield
        { 1.05, 6.3, 3.54 }, // 2 Briarwood
        { 0, 0, 0 }, // 3 Fairhaven
        { 0, 0, 0 }, // 4 Meadowlark
        { -0.9, -6.55, 6.35 }, // 5 Redstone
        { 0.6, 7, 3.3 }, // 6 Clearwater
        { 0.418, -6.025, 9.72 }, // 7 Highridge
        { 0.123, -5.766, 3.43 }, // 8 Juniper
        { 0, 0, 0 }, // 9 Cottonwood
        { 1.613, 6.764, 6.041 }, // 10 Foxglove
        { 2.14197, 0, 0 }, // 11 C01
        { 0, 0, 0 }, // 12 C02
        { 0.86769, 0, 0 }, // 13 C03
        { -0.20706, 0, 0 }, // 14 C04
        { 0.84005, 0, 0 }, // 15 C05
        { 1.02887, 0, 0 }, // 16 C06
        { 0, 0, 0 }, // 17 C07
        { -2.10073, 0, 0 }, // 18 C08
        { 1.2788, -5.945, 3.347 }, // 19 R01
        { -1.74341, 5.6252, 3.377 }, // 20 R02
        { 0.5448, 4.5098, 5.49 }, // 21 R03
        { -0.20641, 0, 0 }, // 22 R04
        { -1.01482, 2.89453, 5.36 }, // 23 R05
        { 0.81724, 5.51861, 5.41 }, // 24 R06
        { -0.24419, -5.28482, 5.41 }, // 25 R07
        { -1.7765, 5.51861, 5.41 }, // 26 R08
        { 0, 0, 0 }, // 27 T01
        { 1.38411, 0, 0 }, // 28 T02
        { -0.97897, 0, 0 }, // 29 T03
        { -2.895, 5.929, 5.27 }, // 30 T04
        { -2.11, 6.1044, 3.14 }, // 31 T05
        { -2.895, 1.357, 5.27 }, // 32 T06
        { 1.83085, -2.77827, 5.27 }, // 33 T07
        { 1.98995, -4.16877, 5.27 }, // 34 T08
        { 0.82891, 0, 0 }, // 35 M01
        { -0.63543, 1.7488, 3.357 }, // 36 M02
        { 0.47505, -2.0536, 3.357 }, // 37 M03
        { 1.50739, -6.29839, 2.68 }, // 38 M04
        { 0.16979, 3.5776, 3.357 }, // 39 M05
        { -0.81844, 0, 0 }, // 40 M06
        { 0, 0, 0 }, // 41 M07
        { 0.01309, 0, 0 }, // 42 M08
    };
    if (Detached && Id>0 && Id<int32(UE_ARRAY_COUNT(Catalog))) return Catalog[Id];
    if (Detached && W>10. && Seed%4!=0)
    {
        const double Side=(Seed&8)?1.:-1.;
        return { -Side*W*.13, Side*(W*.5-2.34), 3.48 };
    }
    return { 0, 0, 0 };
}

// Collect external edges of the parcel's contiguous yard triangles. Test the
// entire footprint of each prop, including concave corners and clipped holes.
struct FHomeBoundary
{
    struct FEdge { FVector2D A,B; };
    TArray<FEdge,TInlineAllocator<24>> Edges;

    void Add(FVector2D A,FVector2D B)
    {
        const int32 Existing=Edges.IndexOfByPredicate([&](const FEdge& E)
        {
            return (E.A==A && E.B==B) || (E.A==B && E.B==A);
        });
        if (Existing!=INDEX_NONE) Edges.RemoveAtSwap(Existing);
        else Edges.Add(FEdge{A,B});
    }

    bool Fits(double X,double Y,double W,double D) const
    {
        const FVector2D Centre(X,Y);
        const double U=W*.5+.09,V=D*.5+.09;
        bool Inside=false;
        for (const FEdge& E:Edges)
        {
            const FVector2D A=E.A-Centre,B=E.B-Centre;
            if ((A.Y>0.)!=(B.Y>0.) && A.X-A.Y*(B.X-A.X)/(B.Y-A.Y)>0.) Inside=!Inside;
            if (FMath::Min(A.X,B.X)>U || FMath::Max(A.X,B.X)<-U ||
                FMath::Min(A.Y,B.Y)>V || FMath::Max(A.Y,B.Y)<-V) continue;
            if (FMath::Abs(A.X*B.Y-A.Y*B.X)<=U*FMath::Abs(B.Y-A.Y)+V*FMath::Abs(B.X-A.X)) return false;
        }
        return Inside;
    }
};

void HomeYard(FSite& Lot,const FCountyShape& S,double W,double D,const FHomeEntry& Entry,
              bool Duplex,bool Apartments,bool Fine,uint32 Seed)
{
    const double Front=D*.5;
    FHomeBoundary Yard;
    if (Fine)
    {
        auto Local=[&](double X,double Y)
        {
            const Vec Delta(X-S.X,Y-S.Y,0.);
            return FVector2D(Delta.Dot(Lot.AxisX),Delta.Dot(Lot.AxisY));
        };
        const int32 HomeIndex=int32(&S-F.Shapes.GetData());
        for (int32 It=HomeIndex-1; It>=0 && F.Shapes[It].Type==TEXT("yard"); --It)
        {
            if (HomeIndex-It>80) { Yard.Edges.Reset(); break; }
            const FCountyShape& Tri=F.Shapes[It];
            const FVector2D A=Local(Tri.X,Tri.Y),B=Local(Tri.X2,Tri.Y2),C=Local(Tri.Width,Tri.Depth);
            Yard.Add(A,B);
            Yard.Add(B,C);
            Yard.Add(C,A);
        }
    }
    auto Ground=[&](double X,double Y){ return GroundAt(Lot.P(X,Y,0.))-Lot.Origin.Z; };

    // Filter once at the surveyed access point. Both edges of an approach can
    // meet different segments on a curved street. A country lane instead ends
    // at the garage's six-metre apron (TownSimulation.TryRuralLane).
    const Vec Out=-Lot.AxisY;
    const double Target=Out.Dot(Vec(S.X2-S.X,S.Y2-S.Y,0.));
    const Vec Apron=Lot.P(Entry.Drive,-Front-6.,0.);
    double RuralWidth=0.;
    TArray<const FCountyShape*,TInlineAllocator<12>> Street;
    for (const auto* Road:AccessRoads)
    {
        if ((int32(Road->Yaw)&64)!=0)
        {
            const Vec End(Road->X2-F.CX,Road->Y2-F.CY,0.);
            if ((End-Apron).SizeSquared2D()<.04) RuralWidth=Road->Width;
            continue;
        }
        if (Target<=0. || Target>Front+40.) continue;
        const double Radius=10.+W*.5;
        if (FMath::Max(Road->X,Road->X2)<S.X2-Radius || FMath::Min(Road->X,Road->X2)>S.X2+Radius ||
            FMath::Max(Road->Y,Road->Y2)<S.Y2-Radius || FMath::Min(Road->Y,Road->Y2)>S.Y2+Radius) continue;
        Street.Add(Road);
    }
    auto Curb=[&](double X)
    {
        const Vec P=Lot.P(X,0.,0.);
        double End=DBL_MAX;
        for (const auto* Road:Street)
        {
            const Vec A(Road->X-F.CX,Road->Y-F.CY,0.);
            const Vec R(Road->X2-Road->X,Road->Y2-Road->Y,0.);
            const double Den=Out.Cross(R).Z;
            if (FMath::Abs(Den)<.001) continue;
            const double T=(A-P).Cross(R).Z/Den;
            if (T<=Front || T>Front+40. || (Target>0. && FMath::Abs(Target-T)>10.)) continue;
            const double U=(A-P).Cross(Out).Z/Den;
            if (U<0. || U>1.) continue;
            const double Skew=R.Size2D()/FMath::Abs(Den);
            if (Skew<1.65) End=FMath::Min(End,T-Road->Width*.5*Skew);
        }
        return End;
    };
    auto Approach=[&](double X,double Half,double Begin,bool Drive)
    {
        const double L=Curb(X-Half),R=Curb(X+Half);
        if (L==DBL_MAX || R==DBL_MAX || FMath::Min(L,R)<=Begin+.14 || FMath::Abs(L-R)>Half*2.6) return;
        const int32 N=FMath::CeilToInt((FMath::Max(L,R)-Begin)/2.);
        auto Corner=[&](double Side,int32 I)
        {
            const double T=double(I)/N, Y=-FMath::Lerp(Begin,Side<0.?L:R,T);
            const double Z=Ground(X+Side,Y)+.064;
            return Lot.P(X+Side,Y,I==0 && Begin==Front ? FMath::Max(.10,Z) : Z);
        };
        const int32 Paving=Drive && (Seed&1)?0x636560:0xb9b1a2;
        for (int32 I=0; I<N; ++I)
            G.Quad(Corner(-Half,I),Corner(-Half,I+1),Corner(Half,I+1),Corner(Half,I),Paint(Paving,I%2?.97:1.));
        if (Fine && Drive && Seed%3!=2 && FMath::Min(L,R)>Begin+5.3)
        {
            const double Y=-Begin-2.75;
            const double Z=Ground(X,Y);
            if (Y+2.3<-Front || Yard.Fits(X,Y,2.,4.7))
            {
                if (FMath::Abs(Ground(X,Y+2.25)-Z)<.15 && FMath::Abs(Ground(X,Y-2.25)-Z)<.15)
                    Lot.ParkedCar(X,Y,Z+.09,Seed%2?0x974a39:0x76a7b4);
            }
        }
    };
    if (RuralWidth>0.)
    {
        const double Half=FMath::Max(RuralWidth,Entry.Width)*.5;
        auto Edge=[&](double Sign,int32 I)
        {
            const double X=Entry.Drive+Sign*FMath::Lerp(Half,RuralWidth*.5,I/3.);
            const double Y=-Front-I*2.;
            const double Z=Ground(X,Y)+.08;
            return Lot.P(X,Y,I==0?FMath::Max(.1,Z):Z);
        };
        for (int32 I=0; I<3; ++I)
            G.Quad(Edge(-1.,I),Edge(-1.,I+1),Edge(1.,I+1),Edge(1.,I),Paint(0xa5987d));
    }
    else if (!Street.IsEmpty())
    {
        if (Duplex) Approach(-1.1,.57,Front,false);
        Approach(Duplex?1.1:Entry.Walk,Apartments?1.34:.57,Front,false);
        if (Entry.Width>0.) Approach(Entry.Drive,Entry.Width*.5,Front,true);
        else if (!Apartments && Fine)
        {
            const double X=((Seed&16)?-1.:1.)*(W*.5+1.58);
            if (Yard.Fits(X,-Front+1.9,2.66,5.96)) Approach(X,1.33,Front-4.85,true);
        }
    }
    if (!Fine || Yard.Edges.IsEmpty()) return;

    // Reserve the two access strips before placing anything along the facade.
    const double Clear=Duplex?1.8:Apartments?1.55:.71;
    const double DriveWidth=FMath::Max(RuralWidth,Entry.Width);
    auto Free=[&](double X,double Radius)
    {
        return FMath::Abs(X-Entry.Walk)>Clear+Radius &&
            (DriveWidth<=0. || FMath::Abs(X-Entry.Drive)>DriveWidth*.5+Radius+.1);
    };
    for (int32 I=0; I<5; ++I)
    {
        const double X=(I-2)*W*.188,Y=-Front-.67;
        if (!Free(X,.48) || !Yard.Fits(X,Y,.97,.97)) continue;
        Lot.Drum(X,Y,Ground(X,Y)-.09,.45,.33,.58+.12*((Seed+I)%3),I%2?0x456c39:0x638346,6);
    }
    if (Apartments) return;
    if (RuralWidth==0. && !Street.IsEmpty())
    {
        for (double X:{-W*.39,W*.39})
        {
            if (!Free(X,.28)) continue;
            const double Edge=Curb(X);
            if (Edge==DBL_MAX || Edge<Front+3.) continue;
            const double Y=1.7-Edge,Z=Ground(X,Y);
            if (!Yard.Fits(X,Y,.45,.7)) continue;
            Repeat(Lot,X,Y,Z-.15,.11,.11,1.19,0x795337);
            Repeat(Lot,X,Y,Z+1.,.32,.56,.27,0x324955);
            Repeat(Lot,X+.18,Y,Z+1.12,.04,.16,.24,0xae4738);
            break;
        }
    }
    const double Rear=Front+3.;
    const double TreeX=W*((Seed&64)?.29:-.29);
    if (Seed%5!=0 && Yard.Fits(TreeX,Rear,4.2,4.2))
    {
        const double Z=Ground(TreeX,Rear);
        Lot.Drum(TreeX,Rear,Z-.18,.19,.12,2.6,0x6b4935,6);
        Lot.Drum(TreeX,Rear,Z+1.7,.75,1.99,1.86,0x335937,7);
        Lot.Drum(TreeX,Rear,Z+3.56,1.99,.47,2.2,Seed%2?0x597f41:0x466f44,7);
    }
    // The other half of the back garden can hold a small pool, shed or raised
    // beds. Reject sites that would need additional grading.
    const double X0=-TreeX;
    if (W>8.4 && Yard.Fits(X0,Rear,4.25,3.32))
    {
        const double Z=Ground(X0,Rear);
        bool Level=true;
        for (double X:{X0-2.,X0+2.})
            for (double Y:{Rear-1.6,Rear+1.6})
                if (FMath::Abs(Ground(X,Y)-Z)>.16) Level=false;
        if (Level)
        {
            switch ((Seed>>7)%6)
            {
                case 0:
                    Lot.Box(X0,Rear,Z-.18,4.15,3.18,.37,0xaba496,0xd4cfc1);
                    Lot.Box(X0,Rear,Z+.19,3.62,2.66,.02,0x478b90,0x68a5a0);
                    break;
                case 1:
                    Lot.Box(X0,Rear,Z-.22,2.78,2.41,2.29,0x9e6d52);
                    Lot.Box(X0,Rear,Z+2.07,3.04,2.69,.66,0x505357,0x505357,3.04,.025);
                    Repeat(Lot,X0,Rear-1.22,Z,.94,.09,1.87,0x795337);
                    break;
                case 2:
                case 3:
                    for (double X:{X0-1.24,X0,X0+1.24})
                    {
                        Lot.Box(X,Rear,Z-.18,.97,2.86,.47,0x99714f,0x644b46);
                        for (double Y:{Rear-.88,Rear,Rear+.88})
                            Lot.Box(X,Y,Z+.29,.73,.72,.36,0x527447,0x829560,.48,.51);
                    }
                    break;
                default: break;
            }
        }
    }
    // One short run of rails, lowered into the ground at each post.
    if (Seed%3==0)
    {
        const double Span=FMath::Min(W,14.);
        const int32 N=FMath::CeilToInt(Span/1.85);
        for (double Y:{Rear+3.,Front+1.})
        {
            if (!Yard.Fits(0.,Y,Span+.2,.25)) continue;
            const int32 Timber=(Seed&4)?0xd4cfc1:0x99714f;
            for (int32 J=0; J<=N; ++J)
            {
                const double X=Span*(double(J)/N-.5);
                Repeat(Lot,X,Y,Ground(X,Y)-.22,.12,.12,1.36,Timber);
                if (J==N) break;
                const double Mid=X+Span/(2.*N);
                for (double Lift:{.48,.92})
                    Repeat(Lot,Mid,Y,Ground(Mid,Y)+Lift,Span/N,.075,.13,Timber);
            }
            break;
        }
    }
}

// Front, right, rear, left share a clockwise local basis with outward winding.
// Siding, transoms and window trim are facade quads rather than nested boxes.
void Residence(FSite& Lot,const FCountyShape& S,double W,double D,double H,uint32 Seed)
{
    const int32 Plan=FMath::RoundToInt(S.Z2),Kind=Plan&3,Id=Plan>>2;
    const bool Apartments=Kind>=2 || S.Type==TEXT("building");
    const bool Duplex=Kind==1 && !Apartments;
    const int32 Floors=FMath::Clamp(FMath::RoundToInt(H/2.85),1,64);
    const FHomeEntry Entry=HomeEntry(Id,W,!Apartments && !Duplex,Seed);
    const bool Close=F.Span<3200. && G.Count()<330000;
    const bool Fine=Close && F.Span<1500. && Lot.Origin.SizeSquared2D()<480.*480. && G.Count()<245000;
    static constexpr int32 Roofs[] = {0x86513e,0x59656b,0x615950,0x415568,0x6c5a49,0x534c4b};
    static constexpr int32 Doors[] = {0x954d3a,0x315665,0x406155,0x553a30,0x774635};
    constexpr int32 Trim=0xe8e8dd,Dark=0x364044,Glass=0x325563,Brick=0x98583f;
    const int32 Roof=Roofs[(Seed>>3)%UE_ARRAY_COUNT(Roofs)];
    const int32 Wall=S.Color ? S.Color : 0xd0b498;
    const int32 Door=Doors[Seed%UE_ARRAY_COUNT(Doors)];
    const double U=W*.5,V=D*.5;
    if (W<3.7 || D<4.2)
    {
        Lot.Box(0.,0.,-.22,W,D,H+.22,Wall,Roof);
        return;
    }

    // Recess the facade so all projections and roof overhangs stay inside
    // the reservation. The slab and steps meet the approach at local -V.
    const double Recess=Apartments?1.12:FMath::Min(1.86,D*.24);
    const double HalfW=U-.28,Front=-V+Recess,Back=V-.29;
    const double Centre=(Front+Back)*.5,Depth=Back-Front;
    const double Bay=H/Floors;
    Lot.Box(0.,Centre,-.22,2.*HalfW,Depth,H+.22,Wall,Apartments?0x787877:Wall);
    auto Panel=[&](int32 Side,double X,double Z,double Width,double Height,double Relief,int32 Tint)
    {
        const Vec Across=Side==0?Lot.AxisX:Side==1?Lot.AxisY:Side==2?-Lot.AxisX:-Lot.AxisY;
        const Vec Normal=Side==0?-Lot.AxisY:Side==1?Lot.AxisX:Side==2?Lot.AxisY:-Lot.AxisX;
        const Vec Base=Lot.P(0.,Centre,Z)+Normal*((Side%2?HalfW:Depth*.5)+Relief)+Across*(X-Width*.5);
        const Vec Right=Base+Across*Width,Up(0.,0.,Height);
        G.Quad(Base,Right,Right+Up,Base+Up,Paint(Tint));
    };

    // Mono-pitch sides meet a centred ridge. Close the gable ends in siding
    // and add the fascia separately so there is no zero-width cap triangle.
    auto Gable=[&](double X,double Y,double Z,double Width,double Length,double Rise,bool Forward)
    {
        const Vec Across=Forward?Lot.AxisX:Lot.AxisY;
        const Vec Along=Forward?Lot.AxisY:-Lot.AxisX;
        const Vec Mid=Lot.P(X,Y,Z),End=Along*Length*.5,Run=Across*Width*.5;
        const Vec A=Mid-End-Run,B=Mid-End+Run,C=Mid+End+Run,E=Mid+End-Run;
        const Vec Peak=Mid+Vec(0.,0.,Rise),P=Peak-End,Q=Peak+End;
        G.Tri(A,B,P,Paint(Wall));
        G.Tri(C,E,Q,Paint(Wall));
        G.Quad(A,P,Q,E,Paint(Roof));
        G.Quad(P,B,C,Q,Paint(Roof,.92));
        if (!Fine) return;
        const Vec Lip=Along*.016,Drop(0.,0.,.126);
        G.Quad(A-Lip-Drop,P-Lip-Drop,P-Lip,A-Lip,Paint(Trim));
        G.Quad(P-Lip-Drop,B-Lip-Drop,B-Lip,P-Lip,Paint(Trim));
        Repeat(Lot,X,Y,Z+Rise-.042,Forward?.14:Length,Forward?Length:.14,.095,Dark);
    };
    if (Apartments)
    {
        Lot.Box(0.,Centre,H,W-.23,D-Recess-.08,.28,0xc9c3b7,0x6a6d6d);
        if (Kind==3)
        {
            Lot.Box(0.,Centre,H+.28,W*.57,Depth*.43,2.58,0x456977,0x666c69);
            Lot.Box(0.,Centre,H+2.86,W*.60,Depth*.46,.28,0xd4cfc1,0x9d9c93);
            Lot.Box(0.,Centre,H+3.14,W*.22,Depth*.23,1.76,0x505357,0x9d9c93);
            if (Close)
                for (double X:{-HalfW,HalfW})
                    for (double Y:{Front,Back})
                        Repeat(Lot,X,Y,0.,.43,.48,H+.73,0xd4cfc1);
        }
        else Lot.Box(W*.16,Centre,H+.28,W*.28,Depth*.33,1.45,0x666c69,0x9d9c93);
        if (Close)
        {
            for (double Y:{Front+1.6,Back-1.6})
            {
                Repeat(Lot,-W*.23,Y,H+.28,1.45,1.71,.75,0xd4cfc1);
                Lot.Drum(-W*.23,Y,H+1.03,.5,.5,.08,Dark,8);
            }
            for (double X:{-HalfW,HalfW})
                Repeat(Lot,X,Centre,H+.22,.17,Depth,.30,0xd4cfc1);
            for (double Y:{Front,Back})
                Repeat(Lot,0.,Y,H+.22,W-.44,.17,.30,0xd4cfc1);
        }
    }
    else
    {
        const double Length=Depth+.52;
        const double Rise=FMath::Clamp(.26*FMath::Min(Length,W),1.16,3.45);
        if (W<Depth*.86) Gable(0.,Centre,H,W,Length,Rise,true);
        else if (Seed%3==0) Gable(0.,Centre,H,Length,W,Rise,false);
        else Lot.Box(0.,Centre,H,W,Length,Rise,Roof,Roof,W*.61,.02);
        if (Close)
        {
            Lot.Box(0.,Centre,H-.14,W-.015,Length-.015,.14,Trim);
            if (Seed%4!=0)
            {
                const double X=.21*W,Y=Centre+Depth*.17;
                Lot.Box(X,Y,H,.63,.8,Rise+.46,Brick);
                Repeat(Lot,X,Y,H+Rise+.46,.78,.95,.16,0xd4cfc1);
            }
        }
    }
    if (!Close) return;

    if (Fine && !Apartments)
    {
        for (double X:{-HalfW+.053,HalfW-.053})
            Repeat(Lot,X,Front-.015,0.,.118,.12,H-.14,Trim);
        if (Seed%3==1)
        {
            for (double Z=.31; Z<H-.2; Z+=.29)
                Panel(0,0.,Z,W-.73,.022,.012,0x928372);
        }
        else Panel(0,0.,0.,2.*HalfW,.53,.018,Brick);
    }
    auto Window=[&](int32 Side,double X,double Z,double Width,double Height,bool Framed)
    {
        const bool Sky=((Seed+uint32(FMath::RoundToInt((X+W+Z)*7.)))%4)==0;
        if (Framed) Panel(Side,X,Z-.08,Width+.18,Height+.16,.032,Trim);
        Panel(Side,X,Z,Width,Height,.051,Sky?0x587e8c:Glass);
        if (!Framed) return;
        Panel(Side,X,Z+Height*.48,Width,.055,.069,Trim);
        if (Width>1.1) Panel(Side,X,Z,.05,Height,.071,Trim);
        if (Side==0 && !Apartments && Seed%2 && Width>1.12)
            for (double Sign:{-1.,1.}) Repeat(Lot,X+Sign*(Width*.5+.19),Front-.056,Z,.19,.09,Height,Dark);
    };

    // Split each floor into bays. Leave openings for the door and attached
    // garage. Upper floors keep their full width above the entrance.
    for (int32 Side=0; Side<4; ++Side)
    {
        if (!Fine && !Apartments && Side%2) continue;
        const double WallSpan=(Side%2?Depth:HalfW*2.)-.34;
        const int32 Bays=FMath::Clamp(FMath::FloorToInt(WallSpan/(Apartments?2.7:2.45)),1,Apartments?10:7);
        const double Pitch=WallSpan/Bays;
        const double Width=FMath::Min(Pitch*.56,Apartments?1.96:1.54);
        for (int32 I=0; I<Floors; ++I)
        {
            const double Z=I*Bay;
            if (Apartments && (I>7 || !Fine))
            {
                Panel(Side,0.,Z+.72,WallSpan-.13,Bay*.52,.038,Glass);
                if (I==0 && Side==0) Panel(Side,0.,0.,3.,2.5,.05,Wall);
                continue;
            }
            if (Apartments && I>0) Panel(Side,0.,Z,WallSpan+.33,.19,.026,0xd4cfc1);
            for (int32 J=0; J<Bays; ++J)
            {
                const double X=Pitch*(J+.5)-WallSpan*.5;
                if (I==0 && Side==0)
                {
                    if (FMath::Abs(X-Entry.Walk)<Width*.5+(Duplex?1.96:Apartments?1.53:.96)) continue;
                    if (Entry.Width>0. && FMath::Abs(X-Entry.Drive)<(Width+Entry.Width)*.5+.43) continue;
                }
                Window(Side,X,Z+.78,Width,Bay*.48,Fine && (Side==0 || (!Apartments && Side==2)));
                if (Apartments && Side==0 && I>0 && J%3==1)
                {
                    Repeat(Lot,X,Front-.46,Z,Pitch*.91,.98,.16,0xd4cfc1);
                    Repeat(Lot,X,Front-.89,Z+.96,Pitch*.91,.08,.09,Dark);
                    for (double Sign:{-1.,1.})
                        Repeat(Lot,X+Sign*Pitch*.43,Front-.89,Z+.14,.065,.065,.87,Dark);
                    Panel(0,X,Z+.18,Pitch*.86,.69,.891,0x587e8c);
                }
            }
        }
        if (Apartments && (!Fine || Floors>8))
        {
            const double Start=Fine?Bay*8.:0.;
            for (int32 J=1; J<Bays; ++J)
                Panel(Side,Pitch*J-WallSpan*.5,Start,.245,H-Start,.056,Wall);
        }
    }

    const double Walk=Entry.Walk;
    double Porch=FMath::Min(Duplex?4.22:Apartments?3.4:2.84,W-2.*FMath::Abs(Walk)-.12);
    if (Entry.Width>0.)
        Porch=FMath::Min(Porch,2.*FMath::Abs(Walk-Entry.Drive)-Entry.Width-.42);
    Porch=FMath::Max(Porch,1.36);
    Lot.Box(Walk,-V+Recess*.5,-.14,Porch,Recess,.30,0xaba496);
    auto Doorway=[&](double X)
    {
        const double Width=Apartments?2.37:1.;
        Panel(0,X,.14,Width+.22,2.29,.08,Trim);
        Panel(0,X,.16,Width,2.11,.10,Apartments?Glass:Door);
        if (!Fine) return;
        if (Apartments) Panel(0,X,.16,.08,2.11,.12,Trim);
        else
        {
            Panel(0,X,1.34,.68,.73,.117,Glass);
            Panel(0,X+.33,1.04,.08,.1,.12,0xd6b46d);
        }
    };
    Doorway(Duplex?1.1:Walk);
    if (Duplex) Doorway(-1.1);
    Lot.Box(Walk,Front-Recess*.47,2.52,Porch,Recess*.96,.16,Trim,Roof);
    if (!Apartments && (Seed&4))
        Gable(Walk,Front-Recess*.47,2.68,Porch,Recess*.96,.55,true);
    if (Fine && Porch>1.56)
        for (double Sign:{-1.,1.})
            Repeat(Lot,Walk+Sign*(Porch*.5-.12),-V+.22,.16,.15,.15,2.36,Trim);

    if (Entry.Width>0.)
    {
        const double X=Entry.Drive;
        const double Span=FMath::Min(Entry.Width+.32,W-2.*FMath::Abs(X)-.04);
        Lot.Box(X,-V+Recess*.5,-.09,Span,Recess,.09+2.66,Wall);
        Lot.Box(X,-V+Recess*.5,2.66,Span,Recess,.15,Trim,Roof);
        Gable(X,Front,2.81,Span,2.*Recess,FMath::Min(Span*.22,1.46),true);
        const int32 Bays=Entry.Width>7.5?3:Entry.Width>4.7?2:1;
        for (int32 I=0; I<Bays; ++I)
        {
            const double Mid=X+Span*((I+.5)/Bays-.5),Width=Span/Bays-.35;
            Panel(0,Mid,.06,Width+.11,2.38,Recess+.011,Dark);
            Panel(0,Mid,.1,Width,2.27,Recess+.029,Trim);
            if (!Fine) continue;
            for (int32 J=1; J<=4; ++J) Panel(0,Mid,.1+J*.45,Width,.032,Recess+.044,0x9d9c93);
            Lot.Windows(Mid,-V-.06,1.99,Width-.2,.28,4,Glass);
        }
    }
    HomeYard(Lot,S,W,D,Entry,Duplex,Apartments,Fine,Seed);
}
