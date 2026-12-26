// Members of FDetails. Positions are in the same local metres as Highway.
// Bridge supports are surveyed by the simulation. Positioning them from a
// clipped view of the deck would move the piers as the player pans the camera.
void BridgePier(const FCountyShape& S)
{
    if(G.Count()>=MaxFeatureVertices || F.Span>=5200.)return;
    const Vec Axis=Vec(S.X2,S.Y2,0.).GetSafeNormal2D();
    if(Axis.IsNearlyZero())return;
    const double W=S.Width*.5;
    const Vec Centre=Vec(S.X-F.CX,S.Y-F.CY,S.Z)+Vec(-Axis.Y,Axis.X,0.)*S.Height;
    const double Datum=S.Z+FMath::Clamp(F.Span*.00004,.086,6.);
    const double Floor=FMath::Min(GroundAt(Centre),S.Depth)-Datum;
    if(Floor>=-1.85 || W<=0.)return;
    FSite Bent(G,Vec(Centre.X,Centre.Y,Datum),FMath::RadiansToDegrees(FMath::Atan2(Axis.Y,Axis.X)));
    const double HalfHead=W*(S.Yaw>.5?.395:.855);
    const double Stem=FMath::Clamp(HalfHead*.41,.78,2.25);
    // Tapered concrete shafts, flared hammerheads and separate bearing seats.
    Bent.Box(0,0,Floor-1.25,2.15,Stem*2.14,-Floor-.39,0xa1a19a,0x898c86,1.72,Stem*1.70);
    Bent.Box(0,0,-2.34,1.74,Stem*1.75,.86,0x999b96,0x80837f,2.30,2.*HalfHead);
    Bent.Box(0,0,-1.52,2.37,2.*HalfHead+.16,.29,0xb7b5a9);
    Bent.Box(0,0,-1.24,1.91,2.*HalfHead-.16,.19,0x465158);
    if(F.Span<2100.)
    {
        Bent.Box(0,0,Floor-.8,3.26,2.*Stem+1.28,1.08,0x777d7b,0xa3a29a,3.,2.*Stem+1.);
        if(Floor< -3.4)
            Bent.Box(0,0,Floor+.28,2.33,2.*Stem+.36,.42,0x898e87,0xaaa99f,2.17,2.*Stem+.15);
    }
}

// Black and amber diagonal panels slope down towards the travelled lane.
void HazardBoard(FSite& Site,double X,double Y,double Bottom,double Half,double Side)
{
    Site.Box(X,Y,Bottom,.12,2*Half,1.32,0x20282c,0xffc654);
    for(int I=0;I<3;++I)
    {
        const double Z=Bottom+.045+I*.42;
        const Vec A=Site.P(X-.068,Y-Half*Side,Z);
        const Vec B=Site.P(X-.068,Y+Half*Side,Z+.235);
        G.Quad(A,B,B+Vec(0,0,.18),A+Vec(0,0,.18),Paint(0xffbe32));
    }
}

// Exposed rock along a cut. Interlock the courses with the real bank on
// either side of the arch. The lateral extent stops at the toe of the cut.
void PortalRock(const FSite& Site,double Verge,double Side)
{
    const double Seed=Side>0.?137.:37.;
    auto Random=[&](int32 I,int32 J){return double(GroundDetail::Value(int32(Seed)+I,J));};
    constexpr int32 N=12;
    Vec Rows[2][N+1];
    for(int32 I=0;I<=N;++I)
    {
        const double Y=Verge+1.55*I+.34*Random(I,8);
        const Vec Toe=Site.P(-3.,Side*Y,0.),Crest=Site.P(14.,Side*Y,0.);
        const double Low=GroundAt(Toe),High=GroundAt(Crest);
        // Taper back into the hillside at both ends. If the terrain is
        // lowered, the apron of exposed stone disappears with the bank.
        const double Rise=FMath::Clamp(High-Low-1.,0.,13.);
        const double Cover=FMath::SmoothStep(0.,2.,Rise)*FMath::SmoothStep(0.,7.,double(N-I));
        const double H=Rise*(.78+.17*Random(I,9))*Cover;
        const int32 Col=I%2;
        Vec* Points=Rows[Col];
        for(int32 K=0;K<=N;++K)
        {
            const double T=double(K)/N;
            const double X=-3.6+7.8*T+1.05*Random(I,11)+.52*Random(I,K)+1.25*Random(I/3,K/4);
            Vec P=Site.P(X,Side*(Y+.36*Random(I+17,K)),0.);
            P.Z=Low-.5+H*(T+.038*Random(I+35,K));
            if(!K)P.Z=FMath::Min(P.Z,GroundAt(P)-1.);
            // Return the top horizontally into the bank. Following the
            // uphill elevation here would expose a tall curtain of triangles.
            if(K==N || !I || I==N){P.X=Crest.X;P.Y=Crest.Y;P.Z=FMath::Min(P.Z,High-.4);}
            Points[K]=P;
            if(!I || !K)continue;
            const Vec* Prev=Rows[1-Col];
            const Vec A=Prev[K-1],B=Prev[K],C=Points[K],D=Points[K-1];
            const double Tone=.94+.145*Random(I,K)+.11*Random(61,K);
            const int32 Stone=K<=2?0x877c68:Random(I/2,K/3)>.3?0x756f64:0x86847a;
            if(Side>0.)
            {
                G.Tri(A,B,C,Paint(Stone,Tone));
                G.Tri(A,C,D,Paint(Stone,Tone*.94));
            }
            else
            {
                G.Tri(A,C,B,Paint(Stone,Tone));
                G.Tri(A,D,C,Paint(Stone,Tone*.94));
            }
        }
    }
}

// Extend the shell into the hillside, but keep the recessed mouth on the
// excavated approach. No holes are required in the collision heightfield.
void TunnelMouth(const Vec& Boundary,const Vec& Into,double Slope,double W,int32 Kind)
{
    const bool Close=F.Span<2300. && G.Count()<330000;
    const bool Split=Kind==0 || Kind==8;
    const double Median=Kind==0?6.:1.8288;
    const double Half=Split?(W-Median)*.5+.46:W+.46;
    const double Spring=4.65,Rise=FMath::Clamp(Half*.54,1.58,2.65);
    const int Count=Close?25:11;
    const double Grade=FMath::Clamp(Slope,-.48,.48);
    const Vec Mouth=Boundary-6.*(Into+Vec(0,0,Grade));
    FSite Site(G,Mouth,FMath::RadiansToDegrees(FMath::Atan2(Into.Y,Into.X)));
    for(int Bore=0;Bore<(Split?2:1);++Bore)
    {
        const double Shift=Split?(Bore?1.:-1.)*(W+Median)*.5:0.;
        auto P=[&](double X,double Y,double Z){return Site.P(X,Shift+Y,Z+Grade*X);};
        auto Arch=[&](double Angle,double Pad,double X,double Drop=0.)
        {
            return P(X,FMath::Cos(Angle)*(Half+Pad),Spring+FMath::Sin(Angle)*(Rise+Pad)-Drop);
        };
        constexpr double Recess=4.55,Back=16.,Rim=1.08;
        // The rear edge drops under the protected ground at the crown.
        for(int I=0;I<Count;++I)
        {
            const double A=UE_DOUBLE_PI*I/Count,B=UE_DOUBLE_PI*(I+1)/Count;
            G.Quad(Arch(A,0.,0.),Arch(B,0.,0.),Arch(B,Rim,0.),Arch(A,Rim,0.),Paint(0xb0b1a8,I%2?.98:.91));
            G.Quad(Arch(A,Rim,0.),Arch(B,Rim,0.),Arch(B,Rim,Back,2.55),Arch(A,Rim,Back,2.55),Paint(0x858e8d));
            G.Quad(Arch(B,0.,0.),Arch(A,0.,0.),Arch(A,0.,Recess),Arch(B,0.,Recess),Paint(0x313941));
            G.Tri(P(Recess,0,Spring),Arch(B,0.,Recess),Arch(A,0.,Recess),Paint(0x080e14));
            G.Tri(P(Back,0,-1.),Arch(A,Rim,Back,2.55),Arch(B,Rim,Back,2.55),Paint(0x555e60));
            if(!Close)continue;
            // A projecting stone archivolt with mortared joints and a deeper keystone.
            const double Lip=I==Count/2?-.40:-.23;
            const double Gap=.042*(B-A);
            const double U=A+Gap,V=B-Gap;
            G.Quad(Arch(U,.04,Lip),Arch(V,.04,Lip),Arch(V,.84,Lip),Arch(U,.84,Lip),
                Paint(I==Count/2?0xeee3cc:0xd5d1c2,I%3==1?.92:1.));
            G.Quad(Arch(U,.84,Lip),Arch(V,.84,Lip),Arch(V,.84,0.),Arch(U,.84,0.),Paint(0xc3c1b7));
            G.Quad(Arch(V,.04,Lip),Arch(U,.04,Lip),Arch(U,.04,0.),Arch(V,.04,0.),Paint(0x727778));
            G.Quad(Arch(U,.04,Lip),Arch(U,.84,Lip),Arch(U,.84,0.),Arch(U,.04,0.),Paint(0x737876));
            G.Quad(Arch(V,.84,Lip),Arch(V,.04,Lip),Arch(V,.04,0.),Arch(V,.84,0.),Paint(0x737876));
        }
        G.Quad(P(Recess,-Half,-1.),P(Recess,-Half,Spring),P(Recess,Half,Spring),P(Recess,Half,-1.),Paint(0x080e14));
        G.Quad(P(.01,-Half,.12),P(Recess,-Half,.12),P(Recess,Half,.12),P(.01,Half,.12),Paint(0x2b3035));
        for(double Side:{-1.,1.})
        {
            const double Outer=Side*(Half+Rim);
            const double Wall=Side*Half;
            const double Edge=Shift+Side*(Half+Rim*.5);
            G.Quad(P(0.,Outer,-1.),P(0.,Outer,Spring),P(Back,Outer,Spring-2.55),P(Back,Outer,-1.),Paint(0x929995));
            G.Quad(P(0.,Wall,-1.),P(0.,Wall,Spring),P(Recess,Wall,Spring),P(Recess,Wall,-1.),Paint(0x3c4347));
            Site.Box(0.,Edge,-1.1,.7,Rim,Spring+1.1,0xaaa99e);
            Site.Box(-.16,Edge,Spring-.33,.96,Rim+.28,.36,0xd6d0bd);
            // Retaining cheeks taper and flare away from the cut.
            const bool Middle=Split && Side*Shift<0.;
            if(!Middle && Close && F.Span<1500. && GroundAt(P(14.,Outer,0.))>Mouth.Z+3.)
                PortalRock(Site,FMath::Abs(Shift)+Half+Rim-.18,Side);
            const double Reach=Middle?5.:12.;
            const double Flare=Middle?0.:1.42*Side;
            const Vec Hi=P(0.,Wall,Spring-.36),Lo=P(-Reach,Wall+Flare,.37);
            const Vec Ho=P(0.,Outer,Spring-.36),Low=P(-Reach,Wall+Flare+.54*Side,.37);
            G.Quad(P(0.,Wall,-1.4),P(-Reach,Wall+Flare,-1.4),Lo,Hi,Paint(0x767d7c));
            G.Quad(P(0.,Outer,-1.4),P(-Reach,Wall+Flare+.54*Side,-1.4),Low,Ho,Paint(0x95998e));
            G.Quad(Lo,Hi,Ho,Low,Paint(0xc8c4b5));
            G.Quad(Lo,Low,Low-Vec(0,0,1.8),Lo-Vec(0,0,1.8),Paint(0x8a908b));
            if(!Close)continue;
            // The warning boards face the driver on the inside of each wall.
            HazardBoard(Site,-.48,Shift+Side*(Half-.18),.35,.235,Side);
            Site.Box(-.43,Shift+Side*(Half-.18),-.28,.16,.1,.73,0x434e55);
            Site.Box(-.34,Edge,Spring-.89,.22,.48,.34,0x3a4041);
            Site.Box(-.48,Edge,Spring-.82,.10,.32,.20,0xffc260);
            const double Lane=Side*(Half-.72);
            if(Lamps && F.Span<1250. && Lamps->Num()<8)
                Lamps->Add(P(.59,Side*(Half-.49),Spring-.89));
            G.Quad(P(0,Lane-.08,.145),P(Recess,Lane-.08,.145),P(Recess,Lane+.08,.145),P(0,Lane+.08,.145),Paint(0x938d70));
            for(double X:{.62,2.32,3.92})
            {
                Site.Box(X,Shift+Side*(Half-.125),Spring-.6+X*Grade,.69,.26,.17,0x575b58);
                Site.Box(X,Shift+Side*(Half-.19),Spring-.66+X*Grade,.54,.16,.115,0xffdb8c);
            }
        }
    }
}

void RoadStructure(const FCountyShape& S,const Vec& Start,const Vec& End,const Vec& LeftAxis,
                   const Vec& RightAxis,double W,double Raise,int32 Flags)
{
    const double Len=(End-Start).Size2D();
    if(Len<.001 || F.Span>15000. || G.Count()>=MaxFeatureVertices)return;
    const Vec Forward=(End-Start).GetSafeNormal2D();
    const Vec Lift(0,0,Raise);
    const int32 Index=int32(&S-F.Shapes.GetData());
    if(S.Type==TEXT("tunnel"))
    {
        // Base the portal slope on the real approach instead of extrapolating
        // the level portion of a long tunnel into the descending cut.
        for(int32 Side:{-1,1})
        {
            if(!(Flags&(Side<0?16:32)))continue;
            const Vec At=Side<0?Start:End;
            Vec In=Forward*(-Side);
            double Slope=(End.Z-Start.Z)/Len*(-Side);
            if(F.Shapes.IsValidIndex(Index+Side))
            {
                const auto& Road=F.Shapes[Index+Side];
                const Vec A(Road.X-F.CX,Road.Y-F.CY,Road.Z),B(Road.X2-F.CX,Road.Y2-F.CY,Road.Z2);
                if(Road.Type==TEXT("road") && (Side<0?B:A).Equals(At,.02) && (B-A).Size2D()>.01)
                {
                    const Vec Tangent=(B-A)*(-Side);
                    In=Tangent.GetSafeNormal2D();
                    Slope=Tangent.Z/Tangent.Size2D();
                }
            }
            TunnelMouth(At+Lift,In,Slope,W,int32(S.Depth));
        }
        return;
    }
    const bool Detail=F.Span<5200. && G.Count()<450000;
    const bool Close=F.Span<2400. && G.Count()<310000;
    const double Heading=FMath::RadiansToDegrees(FMath::Atan2(Forward.Y,Forward.X));
    auto CrossSection=[&](double Y0,double Z0,double Y1,double Z1,int32 RGB)
    {
        const Vec A=Start+Lift+LeftAxis*Y0+Vec(0,0,Z0);
        const Vec B=End+Lift+RightAxis*Y0+Vec(0,0,Z0);
        const Vec C=End+Lift+RightAxis*Y1+Vec(0,0,Z1);
        const Vec D=Start+Lift+LeftAxis*Y1+Vec(0,0,Z1);
        G.Quad(A,B,C,D,Paint(RGB));
    };
    // Closed deck soffit, cantilever overhang, steel fascia and chamfered
    // concrete parapets. Shared station axes keep the sweeps joined on curves.
    CrossSection(W,-.42,-W,-.42,0x585f61);
    if(Detail)
    {
        CrossSection(W*.84,-1.09,-W*.84,-1.09,0x344450);
        if(Close)
        {
            // Shallow longitudinal stiffeners catch the low sun beneath the deck.
            for(double Rib:{-.55,0.,.55})
            {
                CrossSection(Rib*W-.09,-1.075,Rib*W-.09,-1.22,0x384654);
                CrossSection(Rib*W+.09,-1.22,Rib*W-.09,-1.22,0x556971);
                CrossSection(Rib*W+.09,-1.22,Rib*W+.09,-1.075,0x293b46);
            }
        }
    }
    for(double Side:{-1.,1.})
    {
        auto Strip=[&](double A,double Z0,double B,double Z1,int32 Ink)
        {
            if(Side>0.)CrossSection(A,Z0,B,Z1,Ink);
            else CrossSection(-B,Z1,-A,Z0,Ink);
        };
        Strip(W,-.04,W,-.42,0xaaa89e);
        Strip(W-.39,-.08,W-.39,.30,0x848984);
        Strip(W-.39,.30,W-.29,.59,0x989d98);
        Strip(W-.29,.59,W+.05,.59,0xd4d0c3);
        Strip(W+.05,.59,W+.05,-.04,0xb7b8b0);
        Strip(W+.05,-.04,W,-.04,0x666a68);
        if(!Detail)continue;
        Strip(W*.84,-.42,W*.84,-1.09,0x3d5963);
        Strip(W*.84,-1.09,W*.84+.14,-1.09,0x71858a);
        Strip(W*.84+.14,-1.09,W*.84+.14,-1.19,0x627780);
        Strip(W*.84+.14,-1.19,W*.84-.09,-1.19,0x435761);
        Strip(W-.25,.93,W-.25,1.08,0x394851);
        Strip(W-.25,1.08,W-.03,1.08,0xbfc6c5);
        Strip(W-.03,1.08,W-.03,.93,0x576d75);
        Strip(W-.03,.93,W-.25,.93,0x404e56);
    }
    if(!Detail)return;
    // At most one alignment owns a post, including a station which lands
    // exactly at the spacing interval. Use its actual chainage on bends.
    double Travel=Len;
    if(F.Shapes.IsValidIndex(Index+1))
    {
        const auto& Next=F.Shapes[Index+1];
        if(Next.X==S.X2 && Next.Y==S.Y2 && Next.Height>S.Height && Next.Height-S.Height<Len*1.2)
            Travel=Next.Height-S.Height;
    }
    const double Pitch=Close?3.5:7.;
    const int32 FirstPost=int32(FMath::CeilToDouble(S.Height/Pitch));
    for(int32 N=FirstPost;N<FirstPost+256 && N*Pitch<S.Height+Travel;++N)
    {
        const double T=(N*Pitch-S.Height)/Travel;
        const Vec Centre=FMath::Lerp(Start,End,T)+Lift;
        const Vec Axis=FMath::Lerp(LeftAxis,RightAxis,T);
        if(FMath::Abs(Centre.X)>F.Span*.5+W || FMath::Abs(Centre.Y)>F.Span*.5+W)continue;
        for(double Side:{-1.,1.})
        {
            FSite Post(G,Centre+Axis*((W-.14)*Side),Heading);
            Post.Box(0.,0.,.58,.15,.135,.43,0x42555e);
            if(Close && N%3==0)
                Post.Box(0.,0.,.77,.172,.15,.115,0xffb941);
            if(Close && N%2==0)
                Post.Box(0.,Side*(.18-W*.16),-1.10,.095,.16,.70,0x67818a);
            // Slim staggered cantilever luminaires on engineered paved spans.
            if(Close && N%10==5 && (N%20<10)==(Side>0) && S.Depth!=4 && S.Depth!=6)
            {
                Post.Box(0,0,.58,.30,.29,.74,0x4a5960);
                Post.Box(0,0,1.30,.176,.17,5.15,0x7e9397,0x9ea9a9,.117,.120);
                Post.Box(0,0,6.44,.12,.135,.42,0x818d91,0x99aaaa,.13,.18,0.,-1.44*Side);
                Post.Box(0,-Side*1.55,6.77,.47,1.06,.14,0x3e4f57,0x819197,.33,.91);
                Post.Box(0,-Side*1.55,6.68,.34,.83,.10,0xffda91);
            }
        }
        if(G.Count()>=MaxFeatureVertices)return;
    }
    for(int32 Which:{-1,1})
    {
        if(!(Flags&(Which<0?16:32)))continue;
        const Vec At=(Which<0?Start:End)+Lift;
        FSite Seat(G,At,Heading+(Which<0?0.:180.));
        const double Base=FMath::Min(-2.55,GroundAt(At)-At.Z-1.15);
        Seat.Box(-.37,0.,Base,1.65,W*2.04,-Base-.17,0x94968d);
        Seat.Box(.46,0.,-1.82,1.76,W*1.92,.67,0xaaa99f);
        for(double Side:{-1.,1.})
        {
            Seat.Box(-.90,Side*(W-.18),Base,2.62,.60,-Base+.27,0x9b9d94,0xccccbe);
            Seat.Box(.04,Side*(W-.15),-.48,.62,.58,1.62,0x9ea196,0xdcdaca);
            if(Close)HazardBoard(Seat,-.33,Side*(W-.15),.33,.206,Side);
        }
    }
}
