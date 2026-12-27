#include "LabHydrology.h"

namespace
{
    template<int32 N> FVector2D Grid(int32 I){return FVector2D(I%N,I/N);}
    template<int32 N> bool Edge(int32 I){return I<N||I>=N*N-N||I%N==0||I%N==N-1;}
    template<int32 N,class F> void Neighbours(int32 I,F Visit)
    {
        for(int32 Y=-1;Y<=1;++Y)for(int32 X=-1;X<=1;++X)
        {
            const int32 J=I+N*Y+X;
            if((X||Y)&&J>=0&&J<N*N&&FMath::Abs(I%N-J%N)<=1)Visit(J,X&&Y?.70710678f:1.f);
        }
    }

    // Priority flood finds each saddle, starting only at open edges or the sea.
    // Strictly descending steps use local grade. On flats, keep the
    // first lower-ranked flood parent, so even a closed depression has an exit.
    template<int32 N>
    void Route(const TArray<float>& Bed,TArray<float>& Level,TArray<int32>& To,TArray<int32>& Order,
        const TArray<float>& Gullies)
    {
        constexpr int32 SurveyCells=N*N;
        TArray<int32> Heap;
        To.Init(INDEX_NONE,SurveyCells);
        Level=Bed;
        Order.Reset(SurveyCells);
        const auto Lower=[&](int32 A,int32 B)
        {
            if(Level[A]!=Level[B])return Level[A]<Level[B];
            if(Bed[A]!=Bed[B])return Bed[A]<Bed[B];
            return A<B;
        };
        for(int32 I=0;I<SurveyCells;++I)
            if(Edge<N>(I)||Bed[I]<=0.f)
            {
                To[I]=I;
                Level[I]=FMath::Max(0.f,Bed[I]);
                // On the extended survey all sea cells share the lowest
                // stage. Seed them together instead of sorting open ocean.
                if constexpr(N==FLabWorld::PhysicalDrainSide)
                {
                    if(Bed[I]<=0.f){Order.Add(I);continue;}
                }
                Heap.HeapPush(I,Lower);
            }
        const auto Flood=[&](int32 I)
        {
            Neighbours<N>(I,[&](int32 J,float)
            {
                if(To[J]!=INDEX_NONE)return;
                To[J]=I;
                Level[J]=FMath::Max(Level[I],Bed[J]);
                Heap.HeapPush(J,Lower);
            });
        };
        for(int32 I:Order)Flood(I);
        while(!Heap.IsEmpty())
        {
            int32 I;
            Heap.HeapPop(I,Lower,EAllowShrinking::No);
            Order.Add(I);
            Flood(I);
        }
        for(int32 I:Order)
        {
            if(To[I]==I)continue;
            float Best=0.f;
            Neighbours<N>(I,[&](int32 J,float InverseRun)
            {
                float Grade=(Level[I]-Level[J])*InverseRun;
                // On a volcanic cone a whole sector can have the same D8
                // descent. Prefer incipient gullies among comparable drops.
                // Positive weights cannot route uphill or change spill flats.
                if(!Gullies.IsEmpty()&&Grade>0.f&&Bed[J]>0.f)
                    Grade*=FMath::Clamp(1.f+(Gullies[J]-Gullies[I])*InverseRun,.42f,1.62f);
                if(Grade>Best){Best=Grade;To[I]=J;}
            });
        }
    }

    void Accumulate(const TArray<float>& Rain,const TArray<int32>& Order,const TArray<int32>& To,TArray<float>& Q)
    {
        Q=Rain;
        for(int32 K=Order.Num()-1;K>=0;--K)
        {
            const int32 I=Order[K];
            if(I!=To[I])Q[To[I]]+=Q[I];
        }
    }

    // The routing grid is filtered to avoid capturing every small hollow.
    // A crest in that filter can be hundreds of metres above a real bank.
    // Lower unsupported profiles *before* meshing, keeping the original
    // receiver graph. A decrease is free downstream and across a spill
    // flat. Taper it upstream so an isolated low point cannot make a step.
    template<int32 N>
    void FitStages(const TArray<FVector4f>& Survey,const TArray<int32>& To,
        const TArray<float>& Bed,const TArray<float>& Datum,FLabHydrology& H)
    {
        auto& Stage=H.Surface;
        struct FEntry {float Z;int32 I;};
        TArray<FEntry> Heap;
        const auto Lower=[](const FEntry& A,const FEntry& B){return A.Z<B.Z;};
        const auto Limit=[&](int32 I,float Z)
        {
            if(Z>=Stage[I])return;
            Stage[I]=Z;
            Heap.HeapPush(FEntry{Z,I},Lower);
        };
        const float Run=float(H.CellSize);
        for(int32 I=0;I<N*N;++I)
        {
            if(Datum[I]<=0.f)continue;
            // Keep the depth of the basin itself. Only the excess fill
            // from smoothing the bare terrain can lower a water level.
            float Excess=Bed[I]-(Survey[I].X-Survey[I].W);
            if(H.Lakes[I].Y>0.f)
            {
                // Constrain the entire pool at its lowest actual rim.
                Neighbours<N>(I,[&](int32 J,float)
                {
                    if(H.Lakes[J].Y>0.f||Bed[J]<Datum[I])return;
                    const float T=H.Lakes[I].Y/(Bed[J]-Bed[I]);
                    const float Rim=FMath::Lerp(Survey[I].X,Survey[J].X,T);
                    Excess=FMath::Max(Excess,Datum[I]-Rim);
                });
            }
            // Bound incision at isolated outliers and keep above-sea
            // reaches from becoming new ocean outlets.
            if(Excess>0.f)
                Limit(I,Datum[I]-FMath::Min3(Excess,.23f*Run,.55f*Datum[I]));
        }
        while(!Heap.IsEmpty())
        {
            FEntry E;
            Heap.HeapPop(E,Lower,EAllowShrinking::No);
            if(E.Z>Stage[E.I])continue;
            Limit(To[E.I],E.Z);
            Neighbours<N>(E.I,[&](int32 J,float Inv)
            {
                const float Rise=Datum[J]-Datum[E.I];
                if(Rise==0.f)Limit(J,E.Z);
                else if(To[J]==E.I)Limit(J,E.Z+Rise+.035f*Run/Inv);
            });
        }
    }

    struct FPool
    {
        TArray<int32> Nodes;
        double Volume=0.;
    };
}

FLabHydrology::FPtr FLabHydrology::Build(const FLabRecipe& R,ELabRiver RiverStyle,TArray<FVector4f>& Survey,TArray<int32>& Receiver)
{
    return R.PhysicalScale?BuildSurvey<FLabWorld::PhysicalDrainSide>(R,RiverStyle,Survey,Receiver):
        BuildSurvey<Side>(R,RiverStyle,Survey,Receiver);
}

template<int32 N>
FLabHydrology::FPtr FLabHydrology::BuildSurvey(const FLabRecipe& R,ELabRiver RiverStyle,
    TArray<FVector4f>& Survey,TArray<int32>& Receiver)
{
    constexpr int32 SurveyCells=N*N,Bins=(N-1)/2;
    check(Survey.Num()==SurveyCells);
    auto H=MakeShared<FLabHydrology,ESPMode::ThreadSafe>();
    H->GridSide=N;
    const double SpanMetres=R.PhysicalScale?FLabWorld::PhysicalSpan:R.Width;
    H->CellSize=SpanMetres/(N-1);
    H->Lookup.SetNum(Bins*Bins);
    H->Lakes.Init(FVector2f(0.f,-1.f),SurveyCells);
    auto& Q=H->Discharge;
    auto& Level=H->Surface;
    TArray<float> Bed,Rain,Temp;
    TArray<int32> Order;
    Bed.SetNumUninitialized(SurveyCells);
    Rain.SetNumUninitialized(SurveyCells);
    Temp.SetNumUninitialized(SurveyCells);
    int32 Land=0;
    for(int32 I=0;I<SurveyCells;++I)
    {
        Bed[I]=Survey[I].X;
        Land+=Bed[I]>0.f;
    }
    // Regional slopes, not individual hummocks or the camera mesh, determine
    // catchments. Keep the coast fixed during filtering and the erosion pass.
    for(int32 Pass=0;Pass<4;++Pass)
    {
        for(int32 I=0;I<SurveyCells;++I)
        {
            float Sum=4.f*Bed[I],Weight=4.f;
            if(Bed[I]>0.f)Neighbours<N>(I,[&](int32 J,float W)
            {
                Sum+=W*FMath::Max(0.f,Bed[J]);Weight+=W;
            });
            Temp[I]=Sum/Weight;
        }
        Swap(Bed,Temp);
    }
    FRandomStream Weather(int32(uint32(R.Seed)*196613u+uint32(R.Region)*65537u+73u));
    const double Angle=Weather.FRand()*UE_TWO_PI;
    const FVector2D Wind(FMath::Cos(Angle),FMath::Sin(Angle));
    const float Season=.58f+1.01f*Weather.FRand();
    const double Retention=Weather.FRand();
    const double Spacing=Weather.FRand();
    const double PhaseX=Weather.FRand()*64.;
    const FVector2D Phase(PhaseX,Weather.FRand()*64.);
    // TL8 uses approximately 126 km and 48 km weather systems, even if
    // only a small crop of the common catchment survey is visible.
    constexpr double ClimateSpan=402336.;
    H->IslandStreams=R.Region==ELabRegion::Islands;
    TArray<float> Gullies;
    if(H->IslandStreams)
    {
        // Use one seed-locked field for both passes. Bias the receiver choice
        // without adding relief to the coast, the lake rims or the survey.
        Gullies.SetNumZeroed(SurveyCells);
        for(int32 I=0;I<SurveyCells;++I)if(Bed[I]>0.f)
        {
            const FVector2D P=Grid<N>(I);
            Gullies[I]=3.1f*FMath::PerlinNoise2D(P*.135+Phase)+1.04f*FMath::PerlinNoise2D(P*.37-Phase);
        }
    }
    for(int32 I=0;I<SurveyCells;++I)
    {
        if(Bed[I]<=0.f){Rain[I]=0.f;continue;}
        const FVector2D P=Grid<N>(I)/(N-1);
        const FVector2D WeatherSpace=R.PhysicalScale?P*(SpanMetres/ClimateSpan):P;
        const double Storm=FMath::PerlinNoise2D(WeatherSpace*3.2+Phase)+.42*FMath::PerlinNoise2D(WeatherSpace*8.4+Phase);
        const double Exposure=FVector2D::DotProduct(P-FVector2D(.5,.5),Wind);
        const double Rise=FMath::Min(.45,Bed[I]/(R.PhysicalScale?8500.:.12*SpanMetres));
        Rain[I]=float(Season*(.38+.0124*R.Moisture)*
            FMath::Clamp(.92+1.05*Exposure+1.12*Storm+Rise,.12,2.7));
    }
    Route<N>(Bed,Level,Receiver,Order,Gullies);
    Accumulate(Rain,Order,Receiver,Q);
    // A first runoff pass incises receiving slopes. Re-route over the worn
    // surface before extracting lakes and streams. Survey.X remains reusable.
    TArray<float> Load;
    Load.Init(0.f,SurveyCells);
    for(int32 K=SurveyCells-1;K>=0;--K)
    {
        const int32 I=Order[K],J=Receiver[I];
        const float Drop=FMath::Max(0.f,Bed[I]-FMath::Max(0.f,Bed[J]));
        const float Capacity=FMath::Min(.46f*Drop,float(.085*H->CellSize))*FMath::Min(1.f,FMath::Log2(1.f+Q[I])/9.f);
        const float Cut=R.Erosion*.01f*FMath::Max(0.f,Capacity-.13f*Load[I]);
        const float Deposit=.004f*R.Sediment*FMath::Max(0.f,Load[I]-Capacity);
        if(I!=J)Load[J]+=Load[I]+Cut-Deposit;
        Survey[I].Z=FMath::Min(1.f,Deposit/float(.01*H->CellSize));
        Survey[I].W=Cut;
        Temp[I]=Bed[I]<=0.f?Bed[I]:Bed[I]-Cut+FMath::Min(Deposit,float(.01*H->CellSize));
        // On broad flanks let smaller tributaries converge on the gullies
        // carrying the first pass of runoff instead of carving parallel lanes.
        if(H->IslandStreams)Gullies[I]+=.004f*R.Erosion*FMath::Log2(1.f+Q[I]);
    }
    Swap(Bed,Temp);
    Temp.Empty();
    Load.Empty();
    Route<N>(Bed,Level,Receiver,Order,Gullies);
    Accumulate(Rain,Order,Receiver,Q);
    Rain.Empty();
    Gullies.Empty();
    float Peak=0.f;
    for(int32 I:Order)
    {
        Survey[I].Y=FMath::Min(1.f,FMath::Log2(1.f+Q[I])/10.f);
        if(I!=Receiver[I])Peak=FMath::Max(Peak,Q[I]);
    }

    // Only inundate real sub-spill cells. All members share a saddle height.
    // The lake slider sets a water budget; skipped pools drain via their pass.
    TArray<FPool> Pools;
    TArray<uint8> Seen;
    Seen.Init(0,SurveyCells);
    if(R.Lakes>0)for(int32 I:Order)
    {
        if(Seen[I]||Bed[I]<=0.f||Bed[I]>=Level[I])continue;
        FPool Pool;
        Seen[I]=1;
        Pool.Nodes.Add(I);
        for(int32 K=0;K<Pool.Nodes.Num();++K)
        {
            const int32 J=Pool.Nodes[K];
            Pool.Volume+=Level[J]-Bed[J];
            Neighbours<N>(J,[&](int32 L,float)
            {
                if(!Seen[L]&&Level[L]==Level[I]&&Bed[L]>0.f&&Bed[L]<Level[L])
                {
                    Seen[L]=1;
                    Pool.Nodes.Add(L);
                }
            });
        }
        if(Pool.Nodes.Num()>=7)Pools.Add(MoveTemp(Pool));
    }
    Pools.Sort([](const FPool& A,const FPool& B)
    {
        return A.Volume==B.Volume?A.Nodes[0]<B.Nodes[0]:A.Volume>B.Volume;
    });
    Seen.Empty();
    const bool District=R.Region==ELabRegion::Lakes;
    const double Storage=(District?.095:.009)+(District?.31:.097)*Retention*Retention;
    int32 Budget=FMath::RoundToInt(Storage*Land*(R.Lakes*.02)*(.65+.007*R.Moisture));
    // Scale the number of eligible basins by contributing land area in
    // the survey, never by the playable crop or the camera footprint.
    const double Watersheds=R.PhysicalScale?FMath::Max(1.,Land*FMath::Square(H->CellSize/ClimateSpan)):1.;
    const int32 PoolLimit=FMath::CeilToInt((District?16.+23.*Retention:2.+12.*Retention)*R.Lakes*.02*Watersheds);
    for(const FPool& Pool:Pools)
    {
        if(H->Basins>=PoolLimit)break;
        if(Pool.Nodes.Num()>Budget)continue;
        Budget-=Pool.Nodes.Num();
        ++H->Basins;
        for(int32 I:Pool.Nodes)H->Lakes[I]=FVector2f(Level[I],Level[I]-Bed[I]);
    }
    Pools.Empty();
    TArray<float> Original=Level;
    FitStages<N>(Survey,Receiver,Bed,Original,*H);
    // Build a horizontal transition outside each lake. A height-based
    // fade can cover only a few metres on a steep slope. Keep one full
    // ring at the spill elevation for clipping and a second for blending.
    H->Banks.Init(FVector3f::ZeroVector,SurveyCells);
    for(int32 I:Order)if(H->Lakes[I].Y>0.f)
    {
        H->Lakes[I].X=Level[I];
        H->Banks[I]=FVector3f(Level[I],Level[I]-H->Lakes[I].Y,1.f);
    }
    for(int32 I:Order)if(H->Lakes[I].Y>0.f)
        Neighbours<N>(I,[&](int32 J,float)
        {
            if(H->Lakes[J].Y>0.f||Bed[J]<=0.f)return;
            const float Rim=FMath::Max(Level[I],H->Lakes[J].X);
            // Keep the original contour where the basin was sound.
            // On a lowered shoreline cut into the slope, never push the
            // dry ring up by the amount the water was lowered.
            const float Rise=FMath::Max(.001f,Bed[J]-Original[I]);
            const float Height=FMath::Max(Rim+.001f,FMath::Min(Bed[J],Rim+Rise));
            H->Lakes[J]=FVector2f(Rim,Rim-Height);
            H->Banks[J]=FVector3f(Rim,Height,1.f);
        });
    for(int32 I:Order)if(H->Lakes[I].X>0.f&&H->Lakes[I].Y<0.f)
        Neighbours<N>(I,[&](int32 J,float)
        {
            if(H->Lakes[J].X>0.f||Bed[J]<=0.f)return;
            const float Rim=H->Lakes[I].X;
            if(H->Banks[J].X>=.5f*Rim)return;
            H->Banks[J]=FVector3f(.5f*Rim,.5f*FMath::Max(Rim,Bed[J]),.5f);
        });

    Bed.Empty();
    Original.Empty();
    if(!R.Rivers||Peak<=0.f)return H;
    const double StreamScale=H->IslandStreams?.48:R.Region==ELabRegion::Valley?1.24:R.Region==ELabRegion::Mountains?.78:1.;
    // Q is the sum of rainfall weights. On the fixed survey, a stream
    // starts at a rainfall-weighted area in square km. Volcanic islands
    // can sustain short streams with considerably smaller catchments.
    const double TributaryFactor=FMath::Pow(2.,(55.-R.Tributaries)/24.);
    const double SourceKm2=(H->IslandStreams?95.+145.*Spacing:480.+910.*Spacing)*TributaryFactor;
    const double Threshold=R.PhysicalScale?
        FMath::Min(.34*Peak,SourceKm2/FMath::Square(H->CellSize*.001)):
        (H->IslandStreams?.75:1.)*FMath::Min(.34*Peak,FMath::Max(7.,Land*(.003+.009*Spacing)*TributaryFactor));
    // A stream that first crosses the runoff threshold on the beach
    // used to turn into a square inlet. Filter sources, never mouths.
    // On very small islands retain the longest eligible drainage.
    TArray<int32> Remaining;
    int32 MinRun=0;
    if(H->IslandStreams)
    {
        Remaining.SetNumZeroed(SurveyCells);
        for(int32 I:Order)if(I!=Receiver[I])
        {
            Remaining[I]=Remaining[Receiver[I]]+1;
            if(Q[I]>=Threshold)MinRun=FMath::Max(MinRun,Remaining[I]);
        }
        MinRun=FMath::Min(MinRun,R.PhysicalScale?7:9);
    }
    // Follow each source downstream. Never drop a reach after a confluence.
    // The strongest incoming link also defines our Riverbank camera path.
    TArray<int32> Parent,Age,Index;
    TArray<FVector2D> Point,Next;
    Parent.Init(INDEX_NONE,SurveyCells);
    Index.Init(INDEX_NONE,SurveyCells);
    Age.Init(0,SurveyCells);
    for(int32 K=SurveyCells-1;K>=0;--K)
    {
        const int32 I=Order[K],J=Receiver[I];
        if(Q[I]<Threshold||I==J)continue;
        if(Parent[I]==INDEX_NONE)
        {
            if(H->IslandStreams&&Remaining[I]<MinRun)continue;
            ++H->Heads;
        }
        Index[I]=0; // Accepted, assigned its reach ID below.
        if(Parent[J]==INDEX_NONE||Q[I]>Q[Parent[J]])Parent[J]=I;
        Age[J]=FMath::Max(Age[J],Age[I]+1);
    }
    // Smooth only the vertices belonging to retained paths. The survey
    // may have a million cells, while most of them carry no channel.
    Order.RemoveAll([&](int32 I){return Parent[I]==INDEX_NONE&&Index[I]==INDEX_NONE;});
    TArray<int32> Vertex;
    Vertex.SetNumUninitialized(SurveyCells);
    Point.SetNumUninitialized(Order.Num());
    Next.SetNumUninitialized(Order.Num());
    int32 End=INDEX_NONE;
    double Best=-1.;
    for(int32 K=0;K<Order.Num();++K)
    {
        const int32 I=Order[K];
        Vertex[I]=K;
        Point[K]=Grid<N>(I);
        if(Receiver[I]!=I||Parent[I]==INDEX_NONE)continue;
        ++H->Outlets;
        const double Score=Q[I]*FMath::Min(1.,Age[I]/25.);
        if(Score>Best){Best=Score;End=I;}
    }
    // Relax D8 stair steps, sharing each junction between every incoming
    // reach. Keep lake crossings and outlets on their surveyed coordinates.
    for(int32 Pass=0;Pass<5;++Pass)
    {
        for(int32 I:Order)
        {
            const int32 K=Vertex[I];
            Next[K]=Point[K];
            if(Parent[I]!=INDEX_NONE&&Receiver[I]!=I&&H->Lakes[I].X==0.f)
                Next[K]=.50*Point[K]+.25*(Point[Vertex[Parent[I]]]+Point[Vertex[Receiver[I]]]);
        }
        Swap(Next,Point);
    }
    if(H->IslandStreams)
    {
        // Bend the shared nodes, not individual segments. Offsets are
        // transverse to the relaxed path and vanish near lakes and outlets.
        Next=Point;
        for(int32 I:Order)
        {
            if(Index[I]==INDEX_NONE||Parent[I]==INDEX_NONE||Remaining[I]<2||H->Lakes[I].X>0.f)continue;
            const int32 K=Vertex[I];
            const FVector2D D=(Point[Vertex[Receiver[I]]]-Point[Vertex[Parent[I]]]).GetSafeNormal();
            const double Bend=1.10*FMath::PerlinNoise2D(Point[K]*.19-Phase)
                +.29*FMath::PerlinNoise2D(Point[K]*.43+Phase);
            Next[K]+=FVector2D(-D.Y,D.X)*FMath::Clamp(Bend,-.47,.47);
        }
        Swap(Next,Point);
    }
    const double Style=RiverStyle==ELabRiver::Canyon?.68:RiverStyle==ELabRiver::Braided?1.30:
        RiverStyle==ELabRiver::Delta?1.17:RiverStyle==ELabRiver::Rapids?.84:1.;
    H->Speed=RiverStyle==ELabRiver::Rapids?1.55:RiverStyle==ELabRiver::Delta?.65:1.;
    H->Scour=(.55+.009*R.Erosion)*(1.15-.003*R.Sediment);
    const auto Width=[&](int32 I)
    {
        if(R.PhysicalScale)
        {
            const double CatchmentKm2=Q[I]*FMath::Square(H->CellSize*.001);
            const double Radius=32.*StreamScale*Style*FMath::Sqrt(.02*R.Rivers)*
                FMath::Pow(CatchmentKm2/1000.,.42);
            return FMath::Min(200.,Radius)/H->CellSize*FMath::SmoothStep(-.32,4.,double(Age[I]));
        }
        const double WidthCells=.23*StreamScale*Style*FMath::Sqrt(.02*R.Rivers)*
            FMath::Pow(Q[I]/320.,.47);
        return FMath::Min3(2.45,540./H->CellSize,WidthCells)*FMath::SmoothStep(-.32,4.,double(Age[I]));
    };
    H->Reaches.Reserve(Order.Num()-H->Outlets);
    for(int32 I:Order)
    {
        const int32 J=Receiver[I];
        if(Index[I]==INDEX_NONE)continue;
        const FVector2D From=Point[Vertex[I]],To=Point[Vertex[J]];
        const FVector2D D=To-From;
        const double A=Width(I),B=Width(J);
        const int32 Id=H->Reaches.Add({From,D,1./FMath::Max(1.e-10,D.SizeSquared()),A,B-A,
            Level[I],Level[I]-Level[J],I,Age[I]});
        Index[I]=Id;
        // Include the whole transition apron even at overview resolution.
        const double Pad=R.PhysicalScale?5.5:FMath::Max(A,B)+3.5;
        const auto Bin=[](double V){return FMath::Clamp(int32(V*.5),0,Bins-1);};
        for(int32 Y=Bin(FMath::Min(From.Y,To.Y)-Pad);Y<=Bin(FMath::Max(From.Y,To.Y)+Pad);++Y)
        for(int32 X=Bin(FMath::Min(From.X,To.X)-Pad);X<=Bin(FMath::Max(From.X,To.X)+Pad);++X)
            H->Lookup[Y*Bins+X].Add(Id);
    }
    if(End!=INDEX_NONE)
    {
        for(int32 I=Parent[End];I!=INDEX_NONE;I=Parent[I])H->Main.Add(Index[I]);
        Algo::Reverse(H->Main);
    }
    return H;
}

FVector2D FLabHydrology::Along(double Fraction) const
{
    const int32 N=GridSide;
    if(Main.IsEmpty())return FVector2D::ZeroVector;
    const double K=FMath::Clamp(Fraction,0.,1.)*Main.Num();
    const int32 I=FMath::Min(int32(K),Main.Num()-1);
    const FReach& Reach=Reaches[Main[I]];
    return (Reach.Start+Reach.Delta*(K-I)-FVector2D((N-1)*.5,(N-1)*.5))*CellSize;
}

FLabHydrology::FWater FLabHydrology::At(FVector2D P,double Pitch,double Ground) const
{
    const int32 N=GridSide,Bins=(N-1)/2;
    FWater W;
    W.Bed=Ground;
    if(Ground<0.)return W;
    const FVector2D UV=P/CellSize+FVector2D((N-1)*.5,(N-1)*.5);
    if(UV.X<0.||UV.Y<0.||UV.X>N-1||UV.Y>N-1)return W;
    const int32 X=FMath::Min(N-2,int32(UV.X)),Y=FMath::Min(N-2,int32(UV.Y)),I=X+N*Y;
    const int32 Bin=X/2+Bins*(Y/2);
    const float U=float(UV.X-X),V=float(UV.Y-Y);
    // Interpolate the weighted bank datum separately from its influence.
    // This also keeps an elevated water plane level across dry edge samples.
    const FVector3f Bank=FMath::Lerp(FMath::Lerp(Banks[I],Banks[I+1],U),
        FMath::Lerp(Banks[I+N],Banks[I+N+1],U),V);
    double PoolDepth=-DBL_MAX;
    if(Bank.Z>0.f)
    {
        const double Fit=FMath::SmoothStep(0.,1.,double(Bank.Z));
        double Spill=double(Bank.X)/Bank.Z;
        // Two nearby lakes can share a dry corner. The wet corners
        // determine the plane, and the shared bed determines the divide.
        for(int32 K:{I,I+1,I+N,I+N+1})
            if(Lakes[K].Y>0.f){Spill=Lakes[K].X;break;}
        const double Floor=double(Bank.Y)/Bank.Z;
        const double Clearance=Floor-Spill;
        // Preserve a little ground variation without cutting holes in
        // the shore or raising the lake floor above its constant plane.
        const double Detail=FMath::Clamp(Ground-Floor,-.30*FMath::Abs(Clearance),.30*FMath::Abs(Clearance));
        W.Bed=FMath::Lerp(Ground,Floor+Detail,Fit);
        W.Surface=FMath::Lerp(0.,Spill,Fit);
        W.Flood=Fit;
        PoolDepth=W.Surface-W.Bed;
    }
    // Just over half a mesh diagonal keeps a wet vertex along the
    // channel while preserving the narrow, physical width at zero pitch.
    const bool Physical=GridSide==FLabWorld::PhysicalDrainSide;
    const bool Tapered=IslandStreams||Physical;
    const double Coverage=FMath::Min(Physical?2.:1.55,(Tapered?.76:1.04)*Pitch/CellSize);
    double Best=3.5,Stage=0.,Width=0.,Grade=0.;
    const FReach* Chosen=nullptr;
    for(int32 J:Lookup[Bin])
    {
        const FReach& S=Reaches[J];
        const FVector2D Delta=UV-S.Start;
        const double T=FMath::Clamp(FVector2D::DotProduct(Delta,S.Delta)*S.InverseLength2,0.,1.);
        const double R=S.Width+S.WidthDelta*T;
        // At coarse pitch maintain connected triangles. Keep the source
        // taper, even in the overview, without changing physical widths.
        const double Taper=Tapered?.18+.82*FMath::SmoothStep(0.,2.,S.Age+T):
            FMath::Min(1.,.18+R*CellSize/1.5);
        const double Effective=FMath::Max(R,Coverage*Taper);
        const double D2=(Delta-T*S.Delta).SizeSquared();
        // Nearest-reach selection alone can switch elevations halfway
        // across a bend. Blend the profiles in their overlap, retaining
        // the exact union of the channel footprints.
        constexpr double Overlap=.24;
        if(D2>=FMath::Square(FMath::Max(0.,Best+Effective+Overlap)))continue;
        const double Gap=FMath::Sqrt(D2)-Effective;
        if(Gap>=3.5||Gap>=Best+Overlap)continue;
        const double Mix=Chosen?FMath::SmoothStep(-Overlap,Overlap,Best-Gap):1.;
        Width=FMath::Lerp(Width,Effective,Mix);
        Stage=FMath::Lerp(Stage,S.Level-T*S.Drop,Mix);
        Grade=FMath::Lerp(Grade,S.Drop*FMath::Sqrt(S.InverseLength2)/CellSize,Mix);
        if(Gap<Best){Best=Gap;Chosen=&S;}
    }
    if(Chosen)
    {
        const double Depth=FMath::Clamp(.12*Width*CellSize,.06,12.)*Scour;
        const double Span=FMath::Min(3.5,1.6+Width);
        const double Outside=FMath::Max(0.,Best);
        const double Fade=1.-FMath::SmoothStep(0.,Span,Outside);
        const double Inside=1.-FMath::Square(FMath::Clamp(1.+Best/Width,0.,1.));
        // Keep a dry shoulder above the river before fading the valley
        // into the hillside. Don't raise long ridges on the low bank.
        const double Shoulder=Outside*CellSize;
        const double Rise=Shoulder*(.045+FMath::Min(.19,.5*Grade));
        const double Shelf=FMath::Clamp(W.Bed-Stage,.45*Rise,2.*Rise);
        const double Margin=FMath::Min(.30,Span*.20);
        const double Valley=1.-FMath::SmoothStep(Margin,Span,Outside);
        double Profile=Stage+Shelf-Depth*Inside;
        if(Tapered&&Coverage>0.)
        {
            // At overview scale one edge can cross the whole bank. A capped
            // wet depth opposite a tall dry vertex snaps the intersection
            // to that wet vertex. Give the clipper linear signed clearance
            // within one step, then blend back to the physical valley walls.
            const double Coarse=FMath::SmoothStep(.04,.20,Coverage);
            const double Rim=1.-FMath::SmoothStep(1.32,2.1,Outside/Coverage);
            const double Clearance=Depth*Best/FMath::Max(Width,Coverage);
            Profile=FMath::Lerp(Profile,Stage+Clearance,Coarse*Rim);
        }
        const double RiverBed=FMath::Lerp(W.Bed,Profile,Valley);
        const double RiverLevel=FMath::Lerp(W.Surface,Stage,Valley);
        // Blend over the stream mouth on the dry side as well as below
        // water. Keep the deepest cut at the inlet and the sill level
        // fixed across the flooded part of the basin.
        const double Mouth=FMath::Max3(.25,Depth,.035*CellSize);
        const double Pool=Bank.Z>0.f?FMath::SmoothStep(-Mouth,0.,PoolDepth)*FMath::SmoothStep(0.,1.,double(Bank.Z)):0.;
        const double Cut=RiverLevel-RiverBed;
        W.Surface=FMath::Lerp(RiverLevel,W.Surface,Pool);
        W.Bed=W.Surface-FMath::Lerp(Cut,FMath::Max(Cut,PoolDepth),Pool);
        W.Flood=FMath::Max(W.Flood,Fade);
        W.Energy=FMath::Clamp(.10+Grade*5.2,.1,1.);
        W.Flow=Chosen->Delta.GetSafeNormal()*(Speed*(.38+2.1*W.Energy)*FMath::Sqrt(Inside)*
            (1.-FMath::SmoothStep(0.,1.,PoolDepth)));
    }
    W.Depth=W.Surface-W.Bed;
    return W;
}
