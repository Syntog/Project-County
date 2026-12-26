// Road frontage is negative local Y. Fit the loading apron, parking and
// building inside the footprint approved by the parcel solver.
void Workplace(FSite& Lot,const FCountyShape& S,double W,double D,double H)
{
    const bool Store=S.Type==TEXT("grocery");
    const bool Campus=S.Type==TEXT("plaza");
    const double Fwd=-.5*D;
    const double Apron=FMath::Min(D*.38,Campus?16.:9.);
    const double Face=Fwd+Apron,Back=D*.485,Depth=Back-Face,Mid=(Back+Face)*.5;
    const double Side=W*.465;
    const int32 Frame=0x324955, Trim=0xd4cfc1;
    const int32 Sign=Store?0x216049:0x9f4129;
    const double Eave=H*.82;
    Lot.Box(0,0,-.35,W,D,.41,0x72716d,0x555957);
    Lot.Box(0,Mid,.06,2*Side,Depth,Eave,S.Color,0x978f7f);
    Lot.Box(0,Mid,Eave,2*Side+.24,Depth+.24,.34,Frame,0xc8c7ba);
    for(double Y:{Face,Back})Repeat(Lot,0,Y,Eave+.33,2*Side+.3,.24,.29,Trim);
    for(double X:{-Side,Side})Repeat(Lot,X,Mid,Eave+.33,.24,Depth,.29,Trim);
    // HVAC housings, intake grilles and duct runs.
    for(int I=0;I<(Campus?4:2);++I)
    {
        const double X=Side*(-.61+.46*I);
        Lot.Box(X,Mid,Eave+.34,3.2,2.3,1.06,0x86918c,Trim);
        for(double Offset:{-.74,.74})Lot.Drum(X+Offset,Mid,Eave+1.4,.56,.56,.1,Frame,10);
        Repeat(Lot,X,Mid+Depth*.16,Eave+.34,.91,Depth*.32,.54,Trim);
    }
    for(int I=-3;I<=3;++I)
    {
        const double Y=Mid+Depth*I/7.;
        for(double X:{-Side,Side})
        {
            Repeat(Lot,X,Y,.1,.33,.31,Eave-.1,Trim);
            Lot.Box(X,Y+Depth*.064,Eave*.64,.14,Depth*.092,1.09,Frame);
        }
    }
    Lot.Box(0,Face-.73,.06,Side*2,1.46,.17,0xaea99e,0xd2c9b6);
    if(Store)
    {
        // Recessed glazed shopfront with a raised entry and striped canopy.
        Lot.Box(0,Face-.12,.25,Side*1.92,.24,3.45,0x254455);
        for(int I=-8;I<=8;++I)Repeat(Lot,Side*I*.117,Face-.27,.24,.092,.12,3.46,Trim);
        for(double X:{-.97,.97})Lot.Box(X,Face-.3,.25,1.81,.12,2.53,0x538084);
        Lot.Box(0,Face-.89,3.51,Side*2,1.91,.52,Sign);
        Lot.Box(0,Face-.37,4.,8.,.88,2.94,Sign,0x597864);
        // Wheat emblem above the entrance.
        Repeat(Lot,0,Face-.85,4.24,.1,.10,2.37,0xe4b75a);
        for(int I=0;I<3;++I)
            for(double X:{-.44,.44})
                Lot.Box(X,Face-.91,4.49+.55*I,.55,.12,.42,0xe4b75a,0,.19,.12,X*.68,0);
        for(double X:{-Side*.85,-Side*.37,Side*.37,Side*.85})
            Repeat(Lot,X,Face-1.59,.22,.2,.2,3.34,Frame);
    }
    else
    {
        const int Bays=Campus?5:2;
        // Roll-up doors, bumpers, dock seals, hazard bollards and office.
        for(int I=0;I<Bays;++I)
        {
            const double X=Side*(.86-1.12*(I+.5)/Bays);
            Lot.Box(X,Face-.19,.24,4.16,.38,4.51,Frame);
            Lot.Box(X,Face-.4,.57,3.63,.11,3.89,0xc7c1b5);
            for(int J=1;J<9;++J)Repeat(Lot,X,Face-.47,.58+.42*J,3.57,.06,.04,0x737979);
            for(double End:{-1.84,1.84})Lot.Drum(X+End,Face-.93,.23,.12,.12,1.27,0xe4b75a,6);
        }
        Lot.Box(-Side*.65,Face-.55,.23,Side*.65,1.2,4.31,Sign);
        Lot.Windows(-Side*.65,Face-1.19,.85,Side*.57,2.31,4);
        Lot.Box(0,Face-.44,5.22,Side*1.98,1.,.51,Sign);
        Lot.Windows(0,Face-.08,Eave*.73,Side*1.91,1.14,Campus?22:12);
        for(int I=0;I<(Campus?3:1);++I)
        {
            const double X=Side*.68-I*3.9,Y=Mid+Depth*.27;
            Lot.Drum(X,Y,Eave+.34,1.43,1.43,2.7,0x80918e,12);
            Lot.Drum(X,Y,Eave+3.,1.07,.85,7.1,0x9e533d,12);
            for(double Z:{8.1,9.3})Lot.Drum(X,Y,Eave+Z,.93,.92,.54,Trim,12);
            Lot.Drum(X,Y,Eave+10.,.94,.94,.23,Frame,12);
        }
        for(int I=0;I<(Campus?4:2);++I)
        {
            const double X=-Side*.71+I*3.98,Y=Mid+Depth*.31;
            Lot.Drum(X,Y,Eave+.34,1.83,1.83,3.72,0xa3ada8,14);
            Lot.Drum(X,Y,Eave+4.06,1.86,.41,.82,Trim,14);
        }
    }
    // Carry the asphalt out to the surveyed curb. Sample the grade instead
    // of leaving a vertical step where the level pad meets the road.
    const Vec Out=-Lot.AxisY;
    const double Target=Out.Dot(Vec(S.X2-S.X,S.Y2-S.Y,0.));
    const double Start=D*.5;
    double Curb=DBL_MAX;
    for(const auto* Road:AccessRoads)
    {
        const Vec A(Road->X-F.CX,Road->Y-F.CY,0.);
        const Vec R(Road->X2-Road->X,Road->Y2-Road->Y,0.);
        const double Den=Out.Cross(R).Z;
        if(FMath::Abs(Den)<.001)continue;
        const double Along=(A-Lot.Origin).Cross(Out).Z/Den;
        const double T=(A-Lot.Origin).Cross(R).Z/Den;
        if(Along<-.001||Along>1.001||T<Start||T>Start+35.||FMath::Abs(T-Target)>12.)continue;
        Curb=FMath::Min(Curb,T-Road->Width*.5*R.Size2D()/FMath::Abs(Den));
    }
    if(Curb>Start+.4 && Curb<Start+35.)
    {
        auto Corner=[&](double X,double Along)
        {
            Vec P=Lot.P(X,-Along,.061);
            const double T=FMath::Clamp((Along-Start)/FMath::Min(3.,Curb-Start),0.,1.);
            P.Z=FMath::Lerp(P.Z,GroundAt(P)+.075,T);
            return P;
        };
        const int Slices=FMath::CeilToInt(Curb-Start);
        for(int I=0;I<Slices;++I)
        {
            const double A=FMath::Lerp(Start,Curb,double(I)/Slices);
            const double B=FMath::Lerp(Start,Curb,double(I+1)/Slices);
            const double L=A-Start<2.?W*.5:4.6;
            const double R=B-Start<2.?W*.5:4.6;
            const Vec Left=Corner(-L,A),Right=Corner(L,A),NextLeft=Corner(-R,B),NextRight=Corner(R,B);
            G.Quad(Left,NextLeft,NextRight,Right,Paint(0x555957));
            auto BaseEdge=[&](Vec P){P.Z=GroundAt(P)-.10;return P;};
            G.Quad(BaseEdge(Left),BaseEdge(NextLeft),NextLeft,Left,Paint(0x737570));
            G.Quad(BaseEdge(NextRight),BaseEdge(Right),Right,NextRight,Paint(0x737570));
        }
    }
    if(Campus && Apron>=12.)
    {
        // A parked box truck backed up to the eastern dock.
        const double X=Side*(.86-1.12*.5/5.),Y=Face-5.02;
        Lot.Box(X,Y-1.10,.61,2.40,9.8,.45,Frame);
        Lot.Box(X,Y,1.06,2.55,7.48,2.88,0xe9e3d0,Trim);
        Lot.Box(X,Y-4.97,1.06,2.46,2.23,1.29,Sign);
        Lot.Box(X,Y-4.97,2.35,2.39,2.23,.96,Frame,Sign,2.33,1.94,0,.11);
        Lot.Box(X,Y-6.13,1.04,2.47,.13,.34,Trim);
        for(double SideX:{-1.18,1.18})
        {
            Repeat(Lot,X+SideX*1.085,Y,1.56,.04,7.48,.24,Sign);
            for(double Axle:{1.82,.70,-5.14})
                Lot.Box(X+SideX,Y+Axle,.08,.33,1.04,.93,0x272b2f,0,.33,.65);
        }
    }
    const int Stalls=FMath::FloorToInt(Side/2.72);
    if(Apron>6.75)for(int I=-Stalls;I<=Stalls;++I)
    {
        const double X=2.72*I,Y=Face-4.06;
        if(!Store && X>-Side*.32)continue;
        if(FMath::Abs(I)>=1)Repeat(Lot,X,Y,.066,.095,4.96,.019,Trim);
        if(I<Stalls && (I<-1||I>=1) && (I+Stalls)%3!=1)
        {
            constexpr int32 Paints[]={0x526e84,0xbbb8a9,0xb45938,0x354044,0x958d73};
            Lot.ParkedCar(X+1.36,Y,.09,Paints[(I+Stalls)%5]);
        }
    }
}
