#include "LabWorld.h"
#include "LabTerrain.h"
#include "LabHydrology.h"
#include "LabRegionField.h"

// The host owns the preview lifetime and persists PCW recipes.
FLabWorld::FPtr FLabWorld::Prepare(const FLabDocument& Document)
{
    const FLabRecipe& R=Document.Recipe;
    auto W=MakeShared<FLabWorld,ESPMode::ThreadSafe>();
    const double SurveySpan=R.PhysicalScale?PhysicalSpan:R.Width;
    W->DrainSize=R.PhysicalScale&&R.TerrainHydrology?PhysicalDrainSide:DrainSide;
    const int32 D=W->DrainSize;
    W->Side=!R.Hybrid?D:SurveySpan<=16000.?513:SurveySpan<=160000.?1025:2049;
    const int32 N=W->Side;
    W->Spacing=SurveySpan/(N-1);
    if(R.RegionalPCG&&Document.RegionField&&Document.RegionField->Seed==R.Seed)
        W->Region=Document.RegionField;

    // Build the same analytic river/shore evaluator as the runtime, without
    // recursively requesting the world or baking any player's edits.
    FLabDocument Setup;
    Setup.Recipe=R;
    Setup.Recipe.Hybrid=false;
    // Derive once per survey, including after loading a cache. Camera
    // patches can then reuse the same bank without scanning every river.
    const auto Locate=[&]()
    {
        if(!R.PhysicalScale)return;
        FLabDocument Probe;
        Probe.Recipe=R;
        Probe.RegionField=W->Region;
        FLabTerrain Site(Probe,true);
        Site.World=W;
        Site.Watershed=W->Hydrology;
        W->Origin=Site.ChooseOrigin();
    };
    if(!R.Hybrid)
    {
        // Keep a single rainfall survey across on-demand camera patches.
        // No baked height/landform grids or disk files in this mode.
        Setup.RegionField=W->Region;
        const FLabTerrain Terrain(Setup,true);
        W->Runoff.SetNumZeroed(D*D);
        ParallelFor(D,[&](int32 Y)
        {
            for(int32 X=0;X<D;++X)
                W->Runoff[X+Y*D].X=float(Terrain.Ground(double(X)/(D-1)-.5,double(Y)/(D-1)-.5,FVector2D::ZeroVector));
        });
        W->Hydrology=FLabHydrology::Build(R,Terrain.RiverStyle,W->Runoff,W->Receiver);
        Locate();
        return W;
    }
    FLabTerrain Profile(Setup,true);
    for(const auto& Band:Profile.Bands)
    {
        if(Band.Wavelength<FMath::Max(36.,6.*W->Spacing))break;
        ++W->Split;
    }
    {
        Setup.RegionField=W->Region;
        const FLabTerrain Generator(Setup,true);
        W->Base.SetNumUninitialized(N*N);
        W->Folds.SetNumUninitialized(N*N);
        W->Runoff.SetNumUninitialized(D*D);
        const int32 Stride=(N-1)/(D-1);
        ParallelFor(N,[&](int32 Y)
        {
            for(int32 X=0;X<N;++X)
            {
                const int32 I=X+N*Y;
                const double Bed=Generator.Ground(double(X)/(N-1)-.5,double(Y)/(N-1)-.5,
                    FVector2D::ZeroVector,&W->Base[I],&W->Folds[I],W->Split);
                if(X%Stride==0&&Y%Stride==0)
                    W->Runoff[X/Stride+D*(Y/Stride)]=FVector4f(float(Bed),0,0,0);
            }
        });
        if(R.TerrainHydrology)W->Hydrology=FLabHydrology::Build(R,Profile.RiverStyle,W->Runoff,W->Receiver);
        else W->Route(.01*R.Erosion,.01*R.Sediment);
    }
    W->Filter();
    Locate();
    return W;
}

void FLabWorld::Route(double Erosion,double Sediment)
{
    // Flood the actual world after its lake, ocean and river cuts. Wet cells
    // and open map edges are sinks. The pop order also breaks ties on flats.
    constexpr int32 D=DrainSide,Count=D*D;
    TArray<float> Spill,Area,Load;
    TArray<int32> Queue,Order;
    Receiver.Init(INDEX_NONE,Count);
    Spill.SetNumUninitialized(Count);
    Queue.Reserve(Count);
    Order.Reserve(Count);
    const auto Lower=[&Spill](int32 A,int32 B)
    {
        return Spill[A]!=Spill[B]?Spill[A]<Spill[B]:A<B;
    };
    const auto Visit=[&](int32 I,int32 Parent)
    {
        Receiver[I]=Parent;
        Spill[I]=I==Parent?Runoff[I].X:FMath::Max(Spill[Parent],Runoff[I].X);
        Queue.HeapPush(I,Lower);
    };
    for(int32 I=0;I<Count;++I)
        if(Runoff[I].X<=0.f||I<D||I>=Count-D||I%D==0||I%D==D-1)Visit(I,I);
    while(!Queue.IsEmpty())
    {
        int32 I;
        Queue.HeapPop(I,Lower,EAllowShrinking::No);
        Order.Add(I);
        for(int32 Y=-1;Y<=1;++Y)for(int32 X=-1;X<=1;++X)
        {
            const int32 J=I+Y*D+X;
            if(Receiver.IsValidIndex(J)&&FMath::Abs(J%D-I%D)<=1&&Receiver[J]==INDEX_NONE)Visit(J,I);
        }
    }
    Area.Init(1.f,Count);
    Load.Init(0.f,Count);
    const float Cell=float(Spacing*(Side-1)/(D-1));
    for(int32 K=Count-1;K>=0;--K)
    {
        const int32 I=Order[K],J=Receiver[I];
        FVector4f& Node=Runoff[I];
        Node.Y=FMath::Min(1.f,FMath::Log2(Area[I])/10.f);
        if(I==J)continue;
        const float Drop=FMath::Max(0.f,Node.X-Runoff[J].X);
        const float Capacity=FMath::Min(.22f*Drop,.055f*Cell)*Node.Y;
        const float Cut=float(Erosion)*FMath::Max(0.f,Capacity-.1f*Load[I]);
        const float Deposit=float(Sediment)*.45f*FMath::Max(0.f,Load[I]-Capacity);
        Node.Z=FMath::Min(1.f,Deposit/FMath::Max(.01f,.01f*Cell));
        Node.W=Cut;
        Load[J]+=Load[I]+Cut-Deposit;
        Area[J]+=Area[I];
    }
}

namespace
{
    template<class T>
    T ReadWorldGrid(const TArray<T>& Grid,int32 N,double X,double Y)
    {
        const double East=FMath::Clamp(X+.5,0.,1.)*(N-1),South=FMath::Clamp(Y+.5,0.,1.)*(N-1);
        const int32 I=FMath::Min(int32(East),N-2),J=FMath::Min(int32(South),N-2),A=J*N+I;
        const float U=float(East-I),V=float(South-J);
        return FMath::Lerp(FMath::Lerp(Grid[A],Grid[A+1],U),FMath::Lerp(Grid[A+N],Grid[A+N+1],U),V);
    }
}

void FLabWorld::Filter()
{
    if(!Split)return;
    // A centred tent kernel preserves map alignment, including the last row.
    for(int32 N=Side;N>9;N=(N+1)/2)
    {
        const int32 M=(N+1)/2;
        TArray<float> Next;
        Next.SetNumUninitialized(M*M);
        for(int32 Y=0;Y<M;++Y)for(int32 X=0;X<M;++X)
        {
            float Sum=0.f;
            for(int32 J=-1;J<=1;++J)for(int32 I=-1;I<=1;++I)
            {
                const int32 K=FMath::Clamp(2*Y+J,0,N-1)*N+FMath::Clamp(2*X+I,0,N-1);
                Sum+=(I?1.f:2.f)*(J?1.f:2.f)*(N==Side?Folds[K].X:Overview.Last()[K]);
            }
            Next[Y*M+X]=Sum*.0625f;
        }
        Overview.Add(MoveTemp(Next));
    }
}

float FLabWorld::Elevation(double X,double Y) const
{
    return ReadWorldGrid(Base,Side,X,Y);
}

FVector4f FLabWorld::Landforms(double X,double Y,double Pitch) const
{
    FVector4f State=ReadWorldGrid(Folds,Side,X,Y);
    if(Pitch<=Spacing||Overview.IsEmpty())return State;
    const double Level=FMath::Min(double(Overview.Num()),FMath::Log2(Pitch/Spacing));
    const auto Sample=[&](int32 I)
    {
        return I==0?State.X:ReadWorldGrid(Overview[I-1],1+((Side-1)>>I),X,Y);
    };
    const int32 Lo=int32(Level);
    State.X=FMath::Lerp(Sample(Lo),Sample(FMath::Min(Lo+1,Overview.Num())),float(Level-Lo));
    return State;
}

FVector4f FLabWorld::Watercourse(double X,double Y) const
{
    return ReadWorldGrid(Runoff,DrainSize,X,Y);
}
