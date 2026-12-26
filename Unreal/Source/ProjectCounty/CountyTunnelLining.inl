// Members of FDetails. The lining extends from mouth to mouth, including
// the short portions on either side of the protected tunnel alignment.
// Use the same miter axes as the pavement. On a curved grade the two rings
// at a common station must coincide, even across a change of interior LOD.
void TunnelLining(const Vec& A,const Vec& B,const Vec& AxisA,const Vec& AxisB,
                  const FCountyBoreProfile& Profile,double Chain,double Travel,bool Entrance=false)
{
    if(Travel<=.001)return;
    const bool Detail=F.Span<2300. && G.Count()<380000;
    const bool Near=Detail && F.Span<1100. && G.Count()<285000;
    const int32 Segments=F.Span<2300.?Profile.Segments:11;
    const double Spring=Profile.Spring,Half=Profile.Half;
    const double Outer=Half+Profile.Wall;
    const double Walk=Half-Profile.Walk, Curb=Profile.Curb;
    const Vec Along=(B-A).GetSafeNormal2D();
    const double Slope=(B.Z-A.Z)/FMath::Max((B-A).Size2D(),.001);
    const double Crown=Spring+Profile.Rise;
    for(int32 Bore=0;Bore<Profile.Count;++Bore)
    {
        const double Shift=Profile.Center(Bore);
        auto P=[&](double T,double Offset,double Z)
        {
            return FMath::Lerp(A,B,T)+FMath::Lerp(AxisA,AxisB,T)*(Offset+Shift)+Vec(0,0,Z);
        };
        auto Strip=[&](double Y0,double Z0,double Y1,double Z1,int32 Ink)
        {
            G.Quad(P(0,Y0,Z0),P(1,Y0,Z0),P(1,Y1,Z1),P(0,Y1,Z1),Paint(Ink));
        };
        // The exterior sheds daylight and casts shadows. Continuous vertex
        // normals on the intrados keep the pools of light smooth on the crown.
        auto Liner=[&](bool Exterior)
        {
            const double Radius=Half+(Exterior?Profile.Wall:0.);
            const double Height=Profile.Rise+(Exterior?Profile.Wall:0.);
            const auto Tint=Paint(Exterior?0x888e8d:0x60686d);
            const int32 Base=G.Count();
            for(int32 I=0;I<=Segments;++I)
            {
                const double Angle=UE_DOUBLE_PI*I/Segments;
                const double C=FMath::Cos(Angle),H=FMath::Sin(Angle);
                auto Vertex=[&](double T,const Vec& Axis)
                {
                    const Vec Horizontal=Axis.GetSafeNormal2D();
                    const Vec Normal=Horizontal*(C/Radius)+(Vec(0,0,1)-Along*Slope)*(H/Height);
                    G.Add(P(T,Radius*C,Spring+Height*H),Normal.GetSafeNormal()*(Exterior?1.:-1.),Tint);
                };
                Vertex(0,AxisA);Vertex(1,AxisB);
                const int32 K=Base+2*I;
                if(I>0)
                {
                    if(Exterior){G.Index(K-2,K,K+1);G.Index(K-2,K+1,K-1);}
                    else{G.Index(K-2,K-1,K+1);G.Index(K-2,K+1,K);}
                }
            }
        };
        Liner(true);Liner(false);
        Strip(Outer,-.40,-Outer,-.40,0x525956);
        if(Profile.Count==2 && Bore==0)
        {
            // Close the space over the original highway median, leaving each
            // carriageway with its own continuous lining.
            Strip(Outer,Spring,2.*Profile.Offset-Outer,Spring,0x7b827e);
            if(Entrance)G.Quad(P(0,Outer,-.40),P(0,Outer,Spring),P(0,2.*Profile.Offset-Outer,Spring),
                                P(0,2.*Profile.Offset-Outer,-.40),Paint(0x868e88));
        }
        for(double Side:{-1.,1.})
        {
            auto Wing=[&](double Y0,double Z0,double Y1,double Z1,int32 Ink)
            {
                if(Side>0.)Strip(Y0,Z0,Y1,Z1,Ink);
                else Strip(-Y1,Z1,-Y0,Z0,Ink);
            };
            Wing(Outer,Spring,Outer,-.40,0x929995);
            Wing(Walk,-.36,Walk,Curb,0x737875);
            Wing(Walk,Curb,Half,Curb,0xb7b7ad);
            if(Entrance)G.Quad(P(0,Side*Walk,-.36),P(0,Side*Walk,Curb),
                P(0,Side*Half,Curb),P(0,Side*Half,-.36),Paint(0xa7aaa0));
            // A continuous white curb line and low, contrasting guide stripe
            // remain readable beyond the range of the individual luminaires.
            Wing(Walk,Curb+.008,Walk+.09,Curb+.008,0xf4ead2);
            Wing(Half,Curb,Half,.77,0x596263);
            Wing(Half,.77,Half,1.02,0x326678);
            Wing(Half,1.02,Half,1.11,0xf0bf62);
            Wing(Half,1.11,Half,3.55,0xb9c3bc);
            Wing(Half,3.55,Half,Spring,0x757f80);
            if(!Detail)continue;
            // Raised conduit tray, cable recess and grout on the enamel tiles.
            Wing(Half,3.51,Half-.15,3.51,0x343d40);
            Wing(Half-.15,3.51,Half-.15,3.70,0x4c575c);
            Wing(Half-.15,3.70,Half,3.70,0x828e90);
            if(!Near)continue;
            for(double Z:{1.92,2.73})Wing(Half-.009,Z,Half-.009,Z+.024,0x84908e);
            Wing(Half-.06,.31,Half-.06,.39,0x9baca7);
        }
        if(Entrance || !Detail)continue;
        // All fixtures are anchored to chainage instead of tessellation or the
        // visible part of the tile. Half-open intervals never double a joint.
        constexpr double Module=3.5;
        const int32 First=int32(FMath::CeilToDouble(Chain/Module));
        for(int32 I=First;I*Module<Chain+Travel;++I)
        {
            const double T=(I*Module-Chain)/Travel;
            const Vec Origin=P(T,0.,0.);
            if(FMath::Abs(Origin.X)>F.Span*.5+Outer+25 || FMath::Abs(Origin.Y)>F.Span*.5+Outer+25)continue;
            const Vec Across=FMath::Lerp(AxisA,AxisB,T);
            const Vec Tangent=Vec(Across.Y,-Across.X,0.).GetSafeNormal2D()+Vec(0,0,Slope);
            auto Q=[&](double U,double Y,double Z){return Origin+Tangent*U+Across*Y+Vec(0,0,Z);};
            if(I%4==2)
            {
                // Suspended LED panel with painted steel case and recessed
                // lens. Place the actual point light below the housing.
                if(Lamps)Lamps->Add(Q(0.,0.,Crown-.78));
                const double Bottom=Crown-.41;
                for(double Side:{-1.,1.})
                {
                    const double Y=.285*Side;
                    G.Quad(Q(-.77,Y,Bottom),Q(.77,Y,Bottom),Q(.77,Y,Crown+.03),Q(-.77,Y,Crown+.03),Paint(0x384247));
                    const double X=.77*Side;
                    G.Quad(Q(X,-.285,Bottom),Q(X,.285,Bottom),Q(X,.285,Crown+.03),Q(X,-.285,Crown+.03),Paint(0x576368));
                }
                G.Quad(Q(-.77,-.285,Bottom),Q(-.77,.285,Bottom),Q(.77,.285,Bottom),Q(.77,-.285,Bottom),Paint(0x323a40));
                G.Quad(Q(-.70,-.218,Bottom-.014),Q(-.70,.218,Bottom-.014),Q(.70,.218,Bottom-.014),Q(.70,-.218,Bottom-.014),Paint(0xfff1ce));
            }
            if(!Near)continue;
            if(I%2==0)
            {
                // Segmental joint with a contrasting concrete edge on the
                // intrados. Leave enough clearance for the pavement crown.
                auto Ring=[&](int32 K,double U)
                {
                    const double Angle=UE_DOUBLE_PI*K/Segments;
                    return Q(U,FMath::Cos(Angle)*(Half-.024),Spring+FMath::Sin(Angle)*(Profile.Rise-.024));
                };
                for(int32 K=0;K<Segments;++K)
                    G.Quad(Ring(K,-.038),Ring(K,.038),Ring(K+1,.038),Ring(K+1,-.038),Paint(0x384447));
            }
            for(double Side:{-1.,1.})
            {
                const double Wall=Side*(Half-.018);
                G.Quad(Q(-.018,Wall,1.11),Q(.018,Wall,1.11),Q(.018,Wall,3.51),Q(-.018,Wall,3.51),Paint(0x727e7c));
                if(I%2==0)
                {
                    const double Edge=Side*(Walk-.015);
                    G.Quad(Q(-.135,Edge,.072),Q(.135,Edge,.072),Q(.135,Edge,.18),Q(-.135,Edge,.18),Paint(0xffcb5a));
                }
                if(I%16!=(Side>0?4:12))continue;
                // Recessed red emergency cabinet and a white pull handle.
                const double Face=Side*(Half-.15);
                G.Quad(Q(-.38,Face,.91),Q(.38,Face,.91),Q(.38,Face,2.08),Q(-.38,Face,2.08),Paint(0xb9422b));
                G.Quad(Q(-.38,Wall,2.08),Q(-.38,Face,2.08),Q(.38,Face,2.08),Q(.38,Wall,2.08),Paint(0x963624));
                for(double EndX:{-.38,.38})
                    G.Quad(Q(EndX,Wall,.91),Q(EndX,Face,.91),Q(EndX,Face,2.08),Q(EndX,Wall,2.08),Paint(0x8b3225));
                const double Latch=Face-Side*.017;
                G.Quad(Q(.218,Latch,1.35),Q(.27,Latch,1.35),Q(.27,Latch,1.64),Q(.218,Latch,1.64),Paint(0xe9ece0));
            }
            if(G.Count()>=MaxFeatureVertices)break;
        }
    }
}
