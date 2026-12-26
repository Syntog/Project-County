// Included in FDetails. All geometry is in the same metre-based frame as roads.
// A full 505 x 505 field would otherwise spend six vertices per cell. Reuse
// lattice corners within a crop, leaving exact clipped edges at parcel limits.
    TArray<int32> CropCorners{};
    int32 CropDetailCount=0;

    void CultivatedGround(const FCountyShape& S,Vec* Points,int32 Count)
    {
        const int32 N=F.Grid;
        if(CropCorners.IsEmpty())CropCorners.Init(INDEX_NONE,N*N);
        const double Half=F.Span*.5;
        int32 Corners[12];
        const auto Tint=Paint(S.Color);
        for(int32 K=0;K<Count;++K)
        {
            auto& P=Points[K];
            const double U=(P.X+Half)/Step,V=(P.Y+Half)/Step;
            const int32 X=FMath::Clamp(FMath::RoundToInt(U),0,N-1);
            const int32 Y=FMath::Clamp(FMath::RoundToInt(V),0,N-1);
            const int32 I=Y*N+X;
            const bool Snap=FMath::Abs(U-X)<1.e-6 && FMath::Abs(V-Y)<1.e-6;
            int32& Existing=CropCorners[I];
            if(Snap && Existing>=0 && G.Section.ProcVertexBuffer[Existing].Color==Tint)
            {
                Corners[K]=Existing;
                continue;
            }
            P.Z=GroundAt(P)+FMath::Max(.029,F.Span*.000012)*(1.+S.Yaw);
            const double DX=(F.Heights[I+(X+1<N)]-F.Heights[I-(X>0)])/(X==0||X==N-1?Step:2.*Step);
            const double DY=(F.Heights[I+(Y+1<N)*N]-F.Heights[I-(Y>0)*N])/(Y==0||Y==N-1?Step:2.*Step);
            Corners[K]=G.Add(P,Vec(-DX,-DY,1.).GetSafeNormal(),Tint);
            if(Snap)Existing=Corners[K];
        }
        for(int32 J=2;J<Count;++J)
            if(Corners[0]!=Corners[J-1] && Corners[J-1]!=Corners[J] && Corners[J]!=Corners[0])
                G.Index(Corners[0],Corners[J-1],Corners[J]);
    }

    Vec OnFarm(Vec Point,double Lift=.08) const
    {
        Point.Z=GroundAt(Point)+Lift;
        return Point;
    }

    // Narrow bands are resampled along both shoulders to follow edited grades.
    void FarmBand(Vec A,Vec B,double Width,double Lift,int32 Color)
    {
        const Vec Along=(B-A).GetSafeNormal2D();
        const Vec Edge=Vec(-Along.Y,Along.X,0.)*(Width*.5);
        const int32 Parts=FMath::Max(1,FMath::CeilToInt((B-A).Size2D()/FMath::Clamp(F.Span/190.,1.5,14.)));
        auto L=OnFarm(A+Edge,Lift),R=OnFarm(A-Edge,Lift);
        for(int32 I=1;I<=Parts;++I)
        {
            const auto Mid=FMath::Lerp(A,B,double(I)/Parts);
            const auto Left=OnFarm(Mid+Edge,Lift),Right=OnFarm(Mid-Edge,Lift);
            G.Quad(R,Right,Left,L,Paint(Color));
            L=Left;R=Right;
        }
    }

    // Horizontal cylinders for tyres and round bales. Facets are retained on
    // the tread while the flat ends use separate normals.
    void FarmRoll(FSite& Site,double X,double Y,double Z,double W,double R,int32 Rim,int32 Face)
    {
        const Vec Left=Site.P(X-W*.5,Y,Z),Right=Site.P(X+W*.5,Y,Z);
        auto Last=R*Site.AxisY;
        for(int32 I=1;I<=12;++I)
        {
            const double T=I*(UE_DOUBLE_PI/6.);
            const Vec Next=R*(Site.AxisY*FMath::Cos(T)+Vec::UpVector*FMath::Sin(T));
            G.Quad(Left+Last,Left+Next,Right+Next,Right+Last,Paint(Rim));
            G.Tri(Left,Left+Next,Left+Last,Paint(Face));
            G.Tri(Right,Right+Last,Right+Next,Paint(Face));
            Last=Next;
        }
    }

    void FarmTractor(FSite& Cab)
    {
        constexpr int32 Green=0x477447,Dark=0x343733,Gold=0xe4b64c;
        Cab.Box(0,0,.48,1.19,3.17,.46,Dark);
        Cab.Box(0,-.93,.93,1.04,1.62,.69,Green,0x6a9045,.93,1.55);
        Cab.Box(0,-1.76,.95,.85,.06,.53,Dark);
        Cab.Box(0,-1.88,.54,1.17,.39,.35,0x595955);
        Cab.Box(0,.62,.94,1.45,1.46,1.66,0x3c5861,Dark,1.33,1.31);
        Cab.Box(0,.62,2.6,1.68,1.62,.14,Green);
        Cab.Drum(.44,-.66,1.61,.061,.064,1.04,Dark,6);
        Cab.Drum(-.57,1.,2.74,.101,.09,.14,0xf69933,6);
        for(double Sign:{-1.,1.})
        {
            Cab.Box(.68*Sign,-.08,.93,.079,.09,1.7,Dark);
            Cab.Box(.68*Sign,1.31,.93,.079,.09,1.7,Dark);
            Cab.Box(.92*Sign,.89,1.59,.51,1.56,.13,Green);
            Cab.Box(.38*Sign,-1.80,1.36,.18,.06,.11,0xffeabb);
            for(bool Rear:{true,false})
            {
                const double R=Rear?.77:.5,X=Sign*(Rear?.91:.83),Y=Rear?.94:-1.23,W=Rear?.5:.38;
                FarmRoll(Cab,X,Y,R,W,R,0x302e2b,0x24221f);
                FarmRoll(Cab,X+Sign*W*.5,Y,R,.055,R*.56,Gold,Gold);
                FarmRoll(Cab,X+Sign*(W*.5+.03),Y,R,.068,R*.21,Dark,Dark);
            }
        }
    }

    void Farmstead(const FCountyShape& S,Vec Anchor)
    {
        // The farmhouse faces the road. The barn, grain bin and work apron
        // all fit in the simulation's reserved 30 m square at any heading.
        const double Heading=S.Yaw+180.;
        FSite Yard(G,OnFarm(Anchor,0.),Heading);
        const bool Close=F.Span<1800. && G.Count()<320000;
        const bool Near=F.Span<650. && Close;
        const uint32 Seed=uint32(S.X*10.)*73856093u ^ uint32(S.Y*10.)*19349663u;
        FSite Home(G,OnFarm(Yard.P(-5.5,-.7,0.)),Heading);
        FSite Barn(G,OnFarm(Yard.P(5.5,1.4,0.)),Heading);
        constexpr int32 Trim=0xf2e5c9, Slate=0x454e56, Board=0xa34732;
        Home.House(7.15,6.45,5.7,(Seed&8u)?0xe9d9b4:0xe4e4d9,Seed,Close);
        Barn.Box(0,0,-.8,7.1,10.,5.3,S.Color);
        // Two pitches and a metal ridge cap give the hay loft its profile.
        Barn.Box(0,0,4.5,7.7,10.6,2.38,Slate,Slate,4.9,10.6);
        Barn.Box(0,0,6.88,4.9,10.6,1.26,0x535d68,Slate,.1,10.6);
        if(Close)
        {
            FarmBand(Yard.P(-7.8,-6.4,0.),Yard.P(8.7,-6.4,0.),4.8,.071,0xb79f7e);
            FarmBand(Yard.P(5.5,-6.,0.),Yard.P(5.5,-3.5,0.),4.,.086,0xac9576);
            Home.Box(1.,-4.18,0.,4.65,1.95,.26,0x948068);
            Home.Box(1.,-4.1,2.7,4.85,2.3,.22,Slate);
            for(double X:{-1.12,1.,3.12})Repeat(Home,X,-5.,.2,.15,.15,2.55,Trim);
            Barn.Box(0,0,8.09,.26,10.85,.17,0x939493);
            Barn.Box(0,.25,7.73,1.35,1.4,1.5,Trim);
            Barn.Box(0,.25,9.23,1.63,1.64,.86,Slate,Slate,.04,.04);
            Barn.Windows(0,-.47,8.3,1.12,.67,3);
            Barn.Box(0,-5.04,0.,3.8,.12,3.75,0x4b312a);
            Barn.Box(0,-5.11,3.73,4.36,.17,.21,Trim);
            // Paint the loft end walls separately from the standing-seam roof.
            for(double Sign:{-1.,1.})
            {
                Barn.Box(0,5.31*Sign,4.5,7.39,.04,2.38,Board,Board,4.6,.04);
                Barn.Box(0,5.31*Sign,6.88,4.6,.04,1.16,Board,Board,.03,.04);
            }
            Barn.Box(0,-5.32,4.42,7.68,.12,.16,Trim);
            Barn.Box(0,-5.32,5.,1.65,.08,1.5,Trim);
            Barn.Windows(0,-5.38,5.12,1.62,1.25,2);
            for(double X:{-1.,1.})
            {
                Barn.Box(X*3.78,-5.35,4.53,.16,.09,2.37,Trim,Trim,.16,.09,-X*1.39);
                Barn.Box(X*2.39,-5.35,6.88,.17,.09,1.25,Trim,Trim,.17,.09,-X*2.35);
                // Side windows on the farmhouse look out over the workyard.
                for(double Y:{-1.45,1.45})
                {
                    Home.Box(X*3.59,Y,1.07,.13,1.38,1.65,Trim);
                    Home.Box(X*3.67,Y,1.20,.07,1.15,1.39,0x384c52);
                    Home.Box(X*3.72,Y,1.2,.05,.07,1.39,Trim);
                    Home.Box(X*3.72,Y,1.88,.05,1.16,.07,Trim);
                    for(double Side:{-1.,1.})Home.Box(X*3.62,Y+Side*.82,1.12,.09,.25,1.52,0x435b51);
                }
                Barn.Box(X*3.46,-5.04,0.,.2,.15,4.5,Trim);
                Barn.Box(X*1.94,-5.15,0.,.15,.12,3.8,Trim);
                Barn.Box(X*.94,-5.135,.06,1.79,.08,3.5,Board);
                // White cross braces on each sliding door.
                for(double Dir:{-1.,1.})
                {
                    const double A=X*.94-Dir*.79,B=X*.94+Dir*.79;
                    G.Quad(Barn.P(A-.09,-5.19,.12),Barn.P(A+.09,-5.19,.12),
                        Barn.P(B+.09,-5.19,3.5),Barn.P(B-.09,-5.19,3.5),Paint(Trim));
                }
                for(int32 K=-2;K<=2;++K)
                {
                    Barn.Box(X*3.57,K*1.83,2.25,.08,1.28,1.27,Trim);
                    Barn.Box(X*3.63,K*1.83,2.36,.08,1.1,1.05,0x364c53);
                }
            }
            if(Near)
            {
                FSite Tractor(G,OnFarm(Yard.P(5.5,-6.38,0.),.11),Heading+6.);
                FarmTractor(Tractor);
                for(int32 I=-6;I<=6;++I)
                    for(double X:{-1.,1.})
                    {
                        Barn.Box(3.85*X,I*.78,4.5,.055,.052,2.38,0x6b757d,0x6b757d,.055,.052,-X*1.4);
                        Barn.Box(2.45*X,I*.78,6.88,.055,.052,1.26,0x6b757d,0x6b757d,.055,.052,-X*2.4);
                    }
                for(int32 I=-9;I<=9;++I)
                    for(double Sign:{-1.,1.})
                        Repeat(Barn,Sign*3.56,I*.5,.03,.07,.047,4.42,0x873a2c);
                Home.Box(-2.1,-5.38,-.15,1.35,.6,.63,0x5f763d);
                Home.Box(.88,-5.4,-.14,1.8,.54,.28,0xb3a28b);
                for(double X:{-8.,-6.35})
                    Yard.Drum(X,5.,-.35,.76,.76,1.78,0xc8a25b,10);
            }
        }
        // S.Z2 is cultivated acreage on a farm shape. Match the simulation
        // view's 60-acre expansion threshold, including after subdivision.
        if(S.Z2>=60.)
        {
            FSite Silo(G,OnFarm(Yard.P(-2.1,7.3,0.)),Heading);
            const int32 Sides=Near?16:Close?10:6;
            Silo.Drum(0,0,-.85,2.27,2.27,10.25,0xbcc0b9,Sides);
            Silo.Drum(0,0,9.4,2.45,.21,1.75,0x69727a,Sides);
            if(Close)
            {
                for(int32 I=1;I<=5;++I)Silo.Drum(0,0,I*1.84,2.32,2.32,.09,0x878f8d,Sides);
                for(double X:{-.28,.28})Repeat(Silo,X,-2.36,0.,.072,.08,9.65,Slate);
                if(Near)for(int32 I=1;I<=23;++I)Repeat(Silo,0,-2.37,I*.4,.57,.065,.06,Slate);
            }
        }
    }

    // Clip detail to the sampled frame before tessellation. Keep station
    // distances measured from the original first point as the camera pans.
    void Agriculture(const FCountyShape& S)
    {
        const Vec A(S.X-F.CX,S.Y-F.CY,0.),B(S.X2-F.CX,S.Y2-F.CY,0.);
        if(S.Type==TEXT("farm")){ Farmstead(S,A);return; }
        if((B-A).SizeSquared2D()<.01)return;
        const Vec D=(B-A).GetSafeNormal2D(),L(-D.Y,D.X,0.);
        if(S.Type==TEXT("ag-drive"))
        {
            FarmBand(A,B,S.Width,.088,S.Color);
            if(F.Span<950.)
                for(double Side:{-.91,.91})FarmBand(A+Side*L,B+Side*L,.47,.112,0x8f795c);
            return;
        }
        if(CropDetailCount>=128000 || G.Count()>=MaxFeatureVertices-140000)return;
        const int32 Before=G.Count();
        const double Half=F.Span*.5+3.;
        double Start=0.,End=(B-A).Size2D();
        auto Trim=[&](double Position,double Rate)
        {
            if(FMath::Abs(Rate)<1.e-9)return FMath::Abs(Position)<=Half;
            const double From=(-Half-Position)/Rate,To=(Half-Position)/Rate;
            Start=FMath::Max(Start,FMath::Min(From,To));
            End=FMath::Min(End,FMath::Max(From,To));
            return End>Start;
        };
        if(!Trim(A.X,D.X)||!Trim(A.Y,D.Y))return;
        const Vec P=A+Start*D,Q=A+End*D;
        if(S.Type==TEXT("ag-holding"))
        {
            FarmBand(P,Q,S.Width,S.Height,S.Color);
        }
        else if(S.Type==TEXT("ag-orchard"))
        {
            // Short, broad fruit crowns use the same indexed boughs and
            // light variation as woodland, without random conifers.
            const bool Close=F.Span<570.;
            const double Interval=F.Span<1300.?6.:12.;
            for(double T=FMath::CeilToDouble(Start/Interval)*Interval;T<=End;T+=Interval)
            {
                const Vec Root=OnFarm(A+D*T,0.);
                const uint32 Seed=uint32((Root.X+F.CX)*10.)*175649u ^ uint32((Root.Y+F.CY)*10.)*42589u;
                const auto Tint=FLinearColor::FromSRGBColor(FColor((S.Color>>16)&255,(S.Color>>8)&255,S.Color&255));
                FCountyCrown Tree{G,Seed|1u,Tint,9};
                const double H=3.4+Tree.Random()*.85;
                if(F.Span<=1300.)Tree.Limb(Root-Vec::UpVector*.35,Root+Vec::UpVector*2.,.18,5);
                Tree.Crown(Root+Vec::UpVector*(H*.24),H*.76,S.Width*.45,Close?8:5,Close?3:2,false,1.1);
                if(Close)
                    for(double Sign:{-1.,1.})
                        Tree.Crown(Root+Vec::UpVector*(H*.3)+L*(1.02*Sign),H*.48,1.05,5,2,false,.96);
            }
        }
        else if(S.Type==TEXT("ag-fence") && F.Span<1150.)
        {
            // Break the fence at the middle of a long run for a machinery gate.
            constexpr double Spacing=4.;
            const double Middle=(B-A).Size2D()*.5;
            const auto Up=Vec::UpVector;
            auto Previous=OnFarm(P,0.);
            double Last=Start;
            for(double T=(FMath::FloorToDouble(Start/Spacing)+1)*Spacing;;T+=Spacing)
            {
                const double Next=FMath::Min(T,End);
                const Vec Post=OnFarm(A+D*Next,0.);
                if(F.Span<600.)
                {
                    FSite Stake(G,Post,0.);
                    Repeat(Stake,0,0,-.15,.16,.16,1.53,S.Color);
                }
                if(Middle<11. || Last>Middle || Next<Middle)
                {
                    for(double Z:{.58,1.08})
                    {
                        const Vec V=Previous+Up*Z,W=Post+Up*Z,H=Up*.13;
                        G.Quad(V,W,W+H,V+H,Paint(S.Color));
                        G.Quad(W,V,V+H,W+H,Paint(S.Color));
                        G.Quad(V+H-L*.05,W+H-L*.05,W+H+L*.05,V+H+L*.05,Paint(0xb89a69));
                    }
                }
                if(T>=End)break;
                Last=Next;Previous=Post;
            }
        }
        else if(S.Type==TEXT("ag-wheat"))
        {
            // One indexed ridge per group of stalks. Dark lower edges, sunlit
            // ears and irregular height keep the canopy legible from above.
            const int32 Parts=FMath::Max(1,FMath::CeilToInt((End-Start)/FMath::Clamp(F.Span/140.,1.8,16.)));
            const Vec Side=L*(S.Width*.5),Up=Vec::UpVector;
            for(int32 I=0;I<=Parts;++I)
            {
                const Vec M=FMath::Lerp(P,Q,double(I)/Parts);
                const double Wave=FMath::Sin((M.X+F.CX)*.58+(M.Y+F.CY)*.27);
                const int32 J=G.Add(OnFarm(M-Side,.11),(.7*Up-.7*L).GetSafeNormal(),Paint(S.Color,.73));
                G.Add(OnFarm(M,.71+.075*Wave),Up,Paint(S.Color,1.23+.08*Wave));
                G.Add(OnFarm(M+Side,.11),(.7*Up+.7*L).GetSafeNormal(),Paint(S.Color,.79));
                if(I>0)for(int32 K=J;K<=J+1;++K)
                {
                    G.Index(K-3,K,K+1);
                    G.Index(K-3,K+1,K-2);
                }
            }
        }
        else
        {
            FarmBand(P,Q,S.Width,.085,S.Color);
            if(S.Type==TEXT("ag-swath") && F.Span<900.)
            {
                const uint32 Seed=uint32(S.X*10.)*73856093u ^ uint32(S.Y*10.)*19349663u;
                if(Seed%3==0)
                {
                    const double Offset=4.+(Seed>>9)%34;
                    for(double T=Offset;T<=End;T+=49.)
                    {
                        if(T<Start)continue;
                        FSite Bale(G,OnFarm(A+D*T,.08),FMath::RadiansToDegrees(FMath::Atan2(D.Y,D.X))+90.);
                        FarmRoll(Bale,0.,0.,.75,1.47,.76,0xc39a4c,0xe1bb69);
                        if(F.Span<480.)for(double X:{-.42,.42})
                            FarmRoll(Bale,X,0.,.75,.064,.775,0xa88146,0xc39a4c);
                    }
                }
            }
        }
        CropDetailCount+=G.Count()-Before;
    }
