#include "LabRegionField.h"

bool FLabRegionField::Prepare() const
{
    FScopeLock Guard(&InitLock);
    if(!Raster.IsEmpty())return true;
    const int32 N=Side*Side;
    if(Raw.Num()!=N)return false;
    float Low=1.f,High=0.f;
    for(float V:Raw)
    {
        if(!FMath::IsFinite(V))return false;
        Low=FMath::Min(Low,V);
        High=FMath::Max(High,V);
    }
    if(High-Low<.0001f)return false;
    Raster.SetNumUninitialized(N);
    TArray<int32> Order,Down;
    TArray<float> Flux,Delta;
    Order.SetNumUninitialized(N);
    Down.SetNumUninitialized(N);
    for(int32 I=0;I<N;++I)
    {
        const float V=FMath::Clamp((Raw[I]-Low)/(High-Low),0.f,1.f);
        Raster[I]=FVector3f(V,V,0);
        Order[I]=I;
    }
    // Strict downhill D8 routing is acyclic. Accumulate from high to low,
    // then move sediment in a separate buffer so traversal cannot bias slopes.
    for(int32 Pass=0;Pass<5;++Pass)
    {
        Order.Sort([this](int32 A,int32 B)
        {
            return Raster[A].Y!=Raster[B].Y?Raster[A].Y>Raster[B].Y:A<B;
        });
        Flux.Init(1.f,N);
        Delta.Init(0.f,N);
        for(int32 I:Order)
        {
            Down[I]=I;
            const int32 X=I%Side,Y=I/Side;
            float Best=0.f;
            for(int32 DY=-1;DY<=1;++DY)for(int32 DX=-1;DX<=1;++DX)
            {
                if(X+DX<0||X+DX>=Side||Y+DY<0||Y+DY>=Side)continue;
                const int32 J=I+DY*Side+DX;
                const float S=(Raster[I].Y-Raster[J].Y)*(DX&&DY?.707107f:1.f);
                if(S>Best){Best=S;Down[I]=J;}
            }
            if(Down[I]!=I)Flux[Down[I]]+=Flux[I];
        }
        for(int32 I:Order)
        {
            const int32 J=Down[I];
            const float Flow=FMath::Min(1.f,FMath::Log2(Flux[I])/8.f);
            Raster[I].Z=FMath::Max(Raster[I].Z,Flow);
            const float S=Raster[I].Y-Raster[J].Y;
            const float Cut=FMath::Min(.32f*S,.16f*FMath::Max(0.f,S-.038f)+.36f*Flow*S);
            Delta[I]-=Cut;
            Delta[J]+=.36f*Cut;
        }
        for(int32 I=0;I<N;++I)Raster[I].Y=FMath::Clamp(Raster[I].Y+Delta[I],0.f,1.f);
    }
    Weather();
    return true;
}

void FLabRegionField::Weather()const
{
    // Work in normalized height, independent of the recipe. A change to an
    // erosion or sediment slider can reuse the same immutable seed cache.
    constexpr int32 N=Side*Side;
    Geology.SetNumUninitialized(N);
    for(int32 I=0;I<N;++I)Geology[I]=FVector4f(Raster[I].X,0.f,0.f,0.f);
    TArray<float> Delta,Spill,Area,Load;
    TArray<int32> Heap,Order,Receiver;
    Heap.Reserve(N);
    Order.Reserve(N);
    Spill.SetNumUninitialized(N);
    const auto Lower=[&Spill](int32 A,int32 B)
    {
        return Spill[A]!=Spill[B]?Spill[A]<Spill[B]:A<B;
    };
    for(int32 Pass=0;Pass<3;++Pass)
    {
        // Simultaneous talus movement. Visit each edge once and conserve the
        // mass exchanged between cells, including at the outer boundary.
        Delta.Init(0.f,N);
        const auto Creep=[&](int32 A,int32 B)
        {
            const float D=Geology[A].X-Geology[B].X;
            const float Move=.16f*FMath::Sign(D)*FMath::Max(0.f,FMath::Abs(D)-.018f);
            Delta[A]-=Move;
            Delta[B]+=Move;
        };
        for(int32 I=0;I<N;++I)
        {
            if(I%Side!=Side-1)Creep(I,I+1);
            if(I<N-Side)Creep(I,I+Side);
        }
        for(int32 I=0;I<N;++I)
        {
            Geology[I].X+=Delta[I];
            Geology[I].Z+=FMath::Max(0.f,Delta[I]);
        }

        // Priority flood from all map outlets. Traverse filled depressions
        // through their spill point without raising the actual bed. Even
        // across flats every receiver precedes its donors in Order.
        Receiver.Init(INDEX_NONE,N);
        Order.Reset();
        const auto Visit=[&](int32 J,int32 Drain,float Level)
        {
            Receiver[J]=Drain;
            Spill[J]=FMath::Max(Level,Geology[J].X);
            Heap.HeapPush(J,Lower);
        };
        for(int32 I=0;I<N;++I)
            if(I<Side||I>=N-Side||I%Side==0||I%Side==Side-1)Visit(I,I,0.f);
        while(!Heap.IsEmpty())
        {
            int32 I;
            Heap.HeapPop(I,Lower,EAllowShrinking::No);
            Order.Add(I);
            const int32 X=I%Side,Y=I/Side;
            for(int32 DY=-1;DY<=1;++DY)for(int32 DX=-1;DX<=1;++DX)
            {
                if(X+DX<0||X+DX>=Side||Y+DY<0||Y+DY>=Side)continue;
                const int32 J=I+DY*Side+DX;
                if(Receiver[J]==INDEX_NONE)Visit(J,I,Spill[I]);
            }
        }
        Area.Init(1.f,N);
        Load.Init(0.f,N);
        Delta.Init(0.f,N);
        for(int32 K=N-1;K>=0;--K)
        {
            const int32 I=Order[K],J=Receiver[I];
            const float Grade=FMath::Max(0.f,Geology[I].X-Geology[J].X)*
                ((FMath::Abs(I-J)==1||FMath::Abs(I-J)==Side)?1.f:.707107f);
            const float Flow=FMath::Min(1.f,FMath::Log2(Area[I])/10.f);
            Geology[I].Y=Flow;
            Geology[I].W=FMath::Min(1.f,Grade*22.f);
            if(I==J)continue; // Export sediment and runoff to the open boundary.
            const float Capacity=Grade*(.06f+.72f*Flow);
            const float Cut=FMath::Min(.28f*Grade,.56f*FMath::Max(0.f,Capacity-Load[I]));
            const float Deposit=FMath::Min(.012f,.58f*FMath::Max(0.f,Load[I]-Capacity));
            Delta[I]=Deposit-Cut;
            Geology[I].Z+=Deposit;
            Load[J]+=Load[I]+Cut-Deposit;
            Area[J]+=Area[I];
        }
        for(int32 I=0;I<N;++I)Geology[I].X=FMath::Clamp(Geology[I].X+Delta[I],0.f,1.f);
    }
    for(FVector4f& G:Geology)G.Z=FMath::Min(1.f,G.Z*48.f);
}

template<class T>
static T SampleLabRegion(const TArray<T>& Raster,double X,double Y)
{
    constexpr int32 Side=FLabRegionField::Side;
    const double U=FMath::Clamp(X+.5,0.,1.)*(Side-1),V=FMath::Clamp(Y+.5,0.,1.)*(Side-1);
    const int32 I=FMath::Min(int32(U),Side-2),J=FMath::Min(int32(V),Side-2),A=I+J*Side;
    const float F=float(U-I),G=float(V-J);
    return FMath::Lerp(FMath::Lerp(Raster[A],Raster[A+1],F),
        FMath::Lerp(Raster[A+Side],Raster[A+Side+1],F),G);
}

FVector3f FLabRegionField::At(double X,double Y)const
{
    return SampleLabRegion(Raster,X,Y);
}

FVector4f FLabRegionField::GeologyAt(double X,double Y)const
{
    return SampleLabRegion(Geology,X,Y);
}
