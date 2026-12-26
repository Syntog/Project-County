#include "CountyScene.h"

#include "CountyFrame.h"
#include "CountyBoreProfile.h"
#include "Components/DirectionalLightComponent.h"
#include "Components/PointLightComponent.h"
#include "Components/ExponentialHeightFogComponent.h"
#include "Components/SkyAtmosphereComponent.h"
#include "Components/SkyLightComponent.h"
#include "Engine/DirectionalLight.h"
#include "Engine/ExponentialHeightFog.h"
#include "Engine/PostProcessVolume.h"
#include "Engine/SkyLight.h"
#include "Engine/World.h"
#include "Engine/Texture2D.h"
#include "TextureResource.h"
#include "Async/ParallelFor.h"
#include "Materials/MaterialInstanceDynamic.h"
#include "Materials/MaterialInterface.h"
#include "Misc/Crc.h"
#include "Misc/CommandLine.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"
#include "ProceduralMeshComponent.h"

namespace CountyLandscape
{
using Vec = FVector;
constexpr double Centimetres = 100.;
constexpr int32 MaxFeatureVertices = 600000;

// The two lit vertex materials use one section per component. Keep the
// swatches for older cooks where neither material was included.
constexpr int32 Swatches[] = {
    0x85985b,0x779458,0x979f61,0xb2ac6a,0xcaba93,0x587b4b,0x466f44,0x335937,
    0x285069,0x366e88,0x478b90,0x68a5a0,0x325563,0x76a7b4,0xaec7cc,0x364044,
    0x505357,0x706e65,0x80898b,0xadaa9b,0xd4cfc1,0xe8e8dd,0xbba17e,0xd9b77d,
    0x9e6d52,0xb97556,0x974a39,0x6b4935,0x606962,0xc2a555,0xc65347,0x358441,
    0x829560,0x849763,0x849560,0x859861,0x8c9b62,0x85935d,0x939d5f,0x879d65,
    0x779160,0x789263,0x75905d,0x6f8f5e,0x688a57,0x6f8955,0x747d4a,0x526c4d,
    0x789558,0x88a35c,0x89a564,0x8c9b59,0x9aa362,0xa5a966,0x34444b,0x544d45,
    0x527447,0x5e7b48,0x66824b,0x6a844e,0x728950,0x788e53,0x809455,0x83965a,
    0x85995c,0x89985c,0x909e60,0x939f63,0x98a364,0x9ea565,0xa4a864,0xabb068
};

void UploadPalette(UProceduralMeshComponent* Mesh,const FProcMeshSection& Source)
{
    constexpr int32 Num=UE_ARRAY_COUNT(Swatches);
    FProcMeshSection Groups[Num];
    FColor Colors[Num];
    for (int32 I=0; I<Num; ++I)
    {
        const int32 RGB=Swatches[I];
        Colors[I]=FColor((RGB>>16)&255,(RGB>>8)&255,RGB&255);
        Groups[I].bEnableCollision=Source.bEnableCollision;
    }
    TMap<uint32,int32> Mapped;
    auto FindGroup=[&](const FColor& C)
    {
        const uint32 Key=C.ToPackedARGB();
        if (auto* Found=Mapped.Find(Key)) return *Found;
        // Compare perceptual RGB values, as linear distances tend to collapse
        // the darkest greens of the forest into a single shade.
        const FColor RGB=FLinearColor(float(C.R)/255.f,float(C.G)/255.f,float(C.B)/255.f).ToFColor(true);
        int32 Best=0,Distance=MAX_int32;
        for (int32 I=0;I<Num;++I)
        {
            const int32 D=FMath::Square(RGB.R-Colors[I].R) + FMath::Square(RGB.G-Colors[I].G) + FMath::Square(RGB.B-Colors[I].B);
            if (D<Distance) { Best=I; Distance=D; }
        }
        Mapped.Add(Key,Best);
        return Best;
    };
    // Reuse the most recent palette section for each shared terrain vertex.
    TArray<FIntPoint> Remap;
    Remap.Init(FIntPoint(-1,-1),Source.ProcVertexBuffer.Num());
    for (int32 I=0;I+2<Source.ProcIndexBuffer.Num();I+=3)
    {
        // Use the face centroid to preserve both sides of sloping boundaries
        // when the diagnostic renderer has to use one tint per triangle.
        const auto& A=Source.ProcVertexBuffer[Source.ProcIndexBuffer[I]].Color;
        const auto& B=Source.ProcVertexBuffer[Source.ProcIndexBuffer[I+1]].Color;
        const auto& C=Source.ProcVertexBuffer[Source.ProcIndexBuffer[I+2]].Color;
        const int32 Bucket=FindGroup(FColor((A.R+B.R+C.R+1)/3,(A.G+B.G+C.G+1)/3,(A.B+B.B+C.B+1)/3));
        auto& Group=Groups[Bucket];
        for (int32 J=0;J<3;++J)
        {
            const int32 K=Source.ProcIndexBuffer[I+J];
            FIntPoint& Ref=Remap[K];
            if (Ref.X!=Bucket)
            {
                const FProcMeshVertex& V=Source.ProcVertexBuffer[K];
                Ref.X=Bucket;
                Ref.Y=Group.ProcVertexBuffer.Add(V);
                Group.SectionLocalBox+=V.Position;
            }
            Group.ProcIndexBuffer.Add(Ref.Y);
        }
    }
    // Allocate the slots first. Moving the ranges into already existing
    // sections keeps bounds and collision updates to one publish per frame.
    if (Mesh->GetNumSections()!=Num) Mesh->SetProcMeshSection(Num-1,FProcMeshSection());
    for (int32 I=1;I<Num;++I) *Mesh->GetProcMeshSection(I)=MoveTemp(Groups[I]);
    Mesh->SetProcMeshSection(0,Groups[0]);
}

FColor Paint(int32 RGB, double Amount = 1.)
{
    const FColor SRGB((RGB >> 16) & 255, (RGB >> 8) & 255, RGB & 255);
    const auto Linear = FLinearColor::FromSRGBColor(SRGB);
    const float Scale = float(Amount);
    return FLinearColor(Linear.R*Scale, Linear.G*Scale, Linear.B*Scale).ToFColor(false);
}

struct FGeometry
{
    FProcMeshSection Section;

    int32 Count() const { return Section.ProcVertexBuffer.Num(); }

    int32 Add(const Vec& P, const Vec& N, const FColor Color)
    {
        FProcMeshVertex& V = Section.ProcVertexBuffer.AddDefaulted_GetRef();
        V.Position = P*Centimetres;
        V.Normal = N;
        V.Tangent.TangentX = (FMath::Abs(N.Z) > .85 ? Vec::RightVector : Vec::UpVector).Cross(N).GetSafeNormal();
        V.Color = Color;
        Section.SectionLocalBox += V.Position;
        return Count()-1;
    }

    void Index(int32 A, int32 B, int32 C)
    {
        // Colour geometry is authored counterclockwise. UE front faces use the opposite winding.
        Section.ProcIndexBuffer.Add(A);
        Section.ProcIndexBuffer.Add(C);
        Section.ProcIndexBuffer.Add(B);
    }

    void Tri(Vec A, Vec B, Vec C, FColor Color)
    {
        const Vec Normal = (B-A).Cross(C-A).GetSafeNormal();
        if (Normal.IsNearlyZero()) return;
        const int32 First = Add(A,Normal,Color);
        Add(B,Normal,Color); Add(C,Normal,Color);
        Index(First,First+1,First+2);
    }

    void Quad(Vec A, Vec B, Vec C, Vec D, FColor Color)
    {
        const Vec Normal = (C-A).Cross(D-B).GetSafeNormal();
        if (Normal.IsNearlyZero()) return;
        const int32 First = Add(A,Normal,Color);
        Add(B,Normal,Color); Add(C,Normal,Color); Add(D,Normal,Color);
        Index(First,First+1,First+2);
        Index(First,First+2,First+3);
    }

    void Upload(UProceduralMeshComponent* Mesh, bool Collision=false)
    {
        if (Count() == 0)
        {
            Mesh->ClearAllMeshSections();
            return;
        }
        Section.bEnableCollision = Collision;
        if (Cast<UMaterialInstanceDynamic>(Mesh->GetMaterial(0)) && Mesh->GetMaterial(1)) UploadPalette(Mesh,Section);
        else Mesh->SetProcMeshSection(0,Section);
    }
};

// Small buildings use one local, metre-based coordinate system. Shapes sharing
// a frame are batched in a single section so thousands of lots need no actors.
struct FSite
{
    FGeometry& G;
    Vec Origin, AxisX, AxisY;
    FSite(FGeometry& InG, const Vec& O, double Yaw) : G(InG), Origin(O)
    {
        const double Rad = FMath::DegreesToRadians(Yaw);
        AxisX = Vec(FMath::Cos(Rad),FMath::Sin(Rad),0);
        AxisY = Vec(-AxisX.Y,AxisX.X,0);
    }

    Vec P(double X, double Y, double Z) const
    {
        return Origin + X*AxisX + Y*AxisY + Vec(0,0,Z);
    }

    // Optional upper width, depth and offset allow hipped roofs, chimneys and cupolas.
    void Box(double X, double Y, double Z, double W, double D, double H, int32 Wall, int32 Roof=0,
             double TopW=-1.,double TopD=-1.,double ShiftX=0.,double ShiftY=0.)
    {
        if (W<=0 || D<=0 || H<=0) return;
        const double U = TopW<0 ? W*.5 : TopW*.5, V = TopD<0 ? D*.5 : TopD*.5;
        const double L=X-W*.5, R=X+W*.5, F=Y-D*.5, B=Y+D*.5;
        const double TX=X+ShiftX, TY=Y+ShiftY, T=Z+H;
        const Vec A0=P(L,F,Z), B0=P(R,F,Z), C0=P(R,B,Z), D0=P(L,B,Z);
        const Vec A1=P(TX-U,TY-V,T), B1=P(TX+U,TY-V,T), C1=P(TX+U,TY+V,T), D1=P(TX-U,TY+V,T);
        G.Quad(A0,B0,B1,A1,Paint(Wall));
        G.Quad(B0,C0,C1,B1,Paint(Wall,.89));
        G.Quad(C0,D0,D1,C1,Paint(Wall,.95));
        G.Quad(D0,A0,A1,D1,Paint(Wall,.93));
        if (U>.0001 && V>.0001) G.Quad(A1,B1,C1,D1,Paint(Roof ? Roof : Wall));
    }

    void Drum(double X,double Y,double Z,double R,double TopR,double H,int32 RGB,int32 Sides)
    {
        Vec Last = P(X+R,Y,Z), LastTop=P(X+TopR,Y,Z+H);
        for (int32 I=1; I<=Sides; ++I)
        {
            const double T = I*2.*UE_DOUBLE_PI/Sides;
            const double A=FMath::Cos(T),B=FMath::Sin(T);
            const Vec Next = P(X+R*A,Y+R*B,Z);
            const Vec Top = P(X+TopR*A,Y+TopR*B,Z+H);
            const auto C=Paint(RGB,.96+.04*B);
            if (TopR < .001) G.Tri(Last,Next,Top,C);
            else
            {
                G.Quad(Last,Next,Top,LastTop,C);
                G.Tri(P(X,Y,Z+H),LastTop,Top,C);
            }
            Last=Next;
            LastTop=Top;
        }
    }

    // A set of recessed bands and front windows, held slightly off the facade.
    void Windows(double X, double Y, double Z, double Width, double Height, int32 Bays, int32 Color=0x365161)
    {
        for (int32 I=0; I<Bays; ++I)
        {
            const double L=X-Width*.5+Width*(I+.11)/Bays;
            const double R=L+Width*.78/Bays;
            G.Quad(P(L,Y,Z),P(R,Y,Z),P(R,Y,Z+Height),P(L,Y,Z+Height),Paint(Color));
        }
    }

    void ParkedCar(double X,double Y,double Z,int32 Color)
    {
        Box(X,Y,Z,1.78,4.33,.24,0x364044);
        Box(X,Y,Z+.24,1.87,4.50,.67,Color);
        Box(X,Y+.04,Z+.91,1.74,3.,.65,0x325563,Color,1.53,1.93);
        Box(X,Y-2.26,Z+.48,1.48,.05,.18,0xd4cfc1);
    }

    void House(double W,double D,double H,int32 Wall,uint32 Seed,bool Close)
    {
        static constexpr int32 Roofs[] = {0x874c3f,0x59656b,0x636053,0x415568,0x826052,0x644b46};
        const int32 Roof=Roofs[Seed%UE_ARRAY_COUNT(Roofs)];
        const double Eave=FMath::Max(2.85,H*.72);
        const double RoofH=FMath::Max(H-Eave,FMath::Min(2.6,D*.22));
        Box(0,0,-.5,W,D,Eave+.5,Wall);
        Box(0,0,Eave,W+.68,D+.68,RoofH,Roof,Roof,W*.75,.016);
        if (!Close) return;
        Box(-W*.23,-D*.48,0,W*.49,D*.34,Eave*.8,Wall);
        Box(-W*.23,-D*.48,Eave*.8,W*.53,D*.39,RoofH*.63,Roof,Roof,W*.3,.025);
        Windows(-W*.23,-D*.65-.025,Eave*.23,W*.39,Eave*.41,2);
        Windows(W*.24,-D*.5-.025,Eave*.28,W*.35,Eave*.35,2);
        Windows(W*.067,-D*.5-.04,.04,1.45,FMath::Min(Eave*.84,2.35),1,0x654a37);
        const double Back=D*.5+.04;
        for (int32 I=0;I<3;++I)
        {
            const double L=(I-1.29)*W*.2875,R=L+W*.158;
            G.Quad(P(R,Back,Eave*.27),P(L,Back,Eave*.27),P(L,Back,Eave*.65),P(R,Back,Eave*.65),Paint(0x325563));
        }
        Box(0,0,Eave-.15,W+.16,D+.16,.19,0xd4cfc1);
        Box(W*.065,-D*.61,-.14,W*.16,D*.22,.28,0xb9ae9d);
        if (Seed%3==0) Box(W*.3,D*.17,Eave,.76,.64,RoofH*1.15,0x965b43);
        Box(W*.24,-D*.57,-.12,W*.22,D*.14,.24,0xb3a185);
        Box(-W*.29,D*.52,-.08,W*.32,.41,.68,0x466f44);
        if (Seed%4!=0)
        {
            const double X=W*.36,Y=D*.48;
            Drum(X,Y,0,.16,.14,2.4,0x6b4935,5);
            Drum(X,Y,1.,1.2,2.25,2.92,0x335937,6);
            Drum(X,Y,3.92,2.25,.6,2.37,0x466f44,6);
        }
    }

    void Industry(const FString& Type,double W,double D,double H,int32 Wall,bool Close)
    {
        const bool Grocery = Type==TEXT("grocery");
        const bool Plaza = Type==TEXT("plaza");
        const double RW = W*.96, RD=D*.73;
        Box(0,0,-.65,W,D,.73,0x6e716e,0x89877e);
        Box(0,D*.1,.08,RW,RD,H*.82,Wall,0xc6c4b2);
        Box(0,D*.1,H*.82,RW+.26,RD+.26,.38,0x59656a,0xb7b8ad);
        Box(-W*.21,D*.20,H*.82+.38,W*.19,D*.20,H*.1,0x6d8080,0x889695);
        if (Grocery)
        {
            if (Close) Windows(0,-D*.265-.06,.3,RW*.93,H*.52,9,0x2f4b54);
            Box(0,-D*.311,H*.55,RW*.94,D*.11,H*.16,0x2b6852);
            Box(0,-D*.31,H*.65,RW*.26,D*.119,H*.25,0xe6d6a1);
        }
        else
        {
            Box(-W*.22,D*.17,H*.82+.02,W*.26,D*.24,H*.39,0x7a8382,0xbab8a3);
            const int32 Stacks = Plaza ? 2 : 1;
            for (int32 J=0; J<Stacks; ++J)
            {
                const double X= W*(.36-.17*J);
                Drum(X,D*.27,H*.82,1.05,.75,H*1.30,0x9c5a44,8);
                Drum(X,D*.27,H*1.96,.84,.79,H*.09,0xe1d4b1,8);
            }
            if (Close)
            {
                Windows(W*.16,-D*.265-.06,.08,W*.55,H*.51,Plaza ? 7 : 4,0x4b5553);
                Windows(0,-D*.265-.06,H*.61,RW*.9,H*.14,12);
            }
        }
        if (Close)
        {
            const double Y=D*.466+.04;
            for (int32 I=0;I<4;++I)
            {
                const double X=(I-1.5)*W*.21;
                Box(X,Y,H*.11,W*.155,.12,H*.36,0x606962);
                Box(X,Y+.25,H*.47,W*.17,.78,.29,0x34444b);
                Box(X,Y,H*.61,W*.172,.13,H*.085,0x325563);
            }
            Box(W*.2,D*.14,H*.82+.38,W*.09,D*.1,H*.11,0x706e65,0x9d9c93);
            Box(W*.34,D*.14,H*.82+.38,W*.09,D*.1,H*.11,0x706e65,0x9d9c93);
            for (int32 I=0; I<9; ++I)
            {
                const double X=(I-4)*W*.108;
                Box(X,-D*.41,.08,.11,D*.14,.034,0xe6debe);
                if (I%3==1) ParkedCar(X+W*.055,-D*.405,.09,I==1 ? 0x5f858e : 0xac6047);
            }
        }
    }

    void Homestead(double W,double D,double H,int32 Color,bool Close)
    {
        const double RH=H*.61;
        Box(-W*.105,0,-.4,W*.69,D*.8,RH+.4,Color);
        Box(-W*.105,0,RH,W*.73,D*.84,H*.39,0x6f7774,0xa7ada5,W*.73,.015);
        Drum(W*.35,D*.15,-.25,W*.117,W*.117,H*1.38,0xaeb2a4,10);
        Drum(W*.35,D*.15,H*1.38-.25,W*.128,0,H*.29,0x515658,10);
        if (!Close) return;
        Windows(-W*.105,-D*.4-.04,.05,W*.3,RH*.83,1,0x47392c);
        Box(-W*.105,-D*.405,RH*.83,W*.31,.22,.23,0xf0e1b9);
        for (int I=1; I<=5; ++I)
            Drum(W*.35,D*.15,H*.21*I,W*.12,W*.12,.11,0x7e8783,10);
    }

    void Landmark(double Width,double H)
    {
        const double R=Width*.5, Base=H*.112, Deck=H*.767;
        Box(0,0,-1,Width*1.16,Width*1.16,1.6,0x989c96);
        Box(0,0,.58,Width,Width,Base,0x607580);
        // The main shaft transitions from a square podium to a rotated crown.
        const Vec Edges[4] = {P(-R,-R,Base),P(R,-R,Base),P(R,R,Base),P(-R,R,Base)};
        const Vec Peaks[4] = {P(0,-R,Deck),P(R,0,Deck),P(0,R,Deck),P(-R,0,Deck)};
        for (int32 I=0; I<4; ++I)
        {
            const int32 J=(I+1)%4;
            G.Tri(Edges[I],Edges[J],Peaks[I],Paint(0x7498ab));
            G.Tri(Peaks[I],Edges[J],Peaks[J],Paint(0x496f87));
            G.Tri(Peaks[I],Peaks[J],P(0,0,Deck),Paint(0xbac6c5));
            for (int32 Band=1; Band<82; ++Band)
            {
                const double F=Band/82., T=F+.0015;
                const Vec Bias=(AxisX*FMath::Sin(I*UE_DOUBLE_HALF_PI) - AxisY*FMath::Cos(I*UE_DOUBLE_HALF_PI))*.078;
                auto Stripe=[&](Vec A,Vec B,Vec C,Vec D)
                {
                    G.Quad(FMath::Lerp(A,C,F)+Bias,FMath::Lerp(B,D,F)+Bias,
                        FMath::Lerp(B,D,T)+Bias,FMath::Lerp(A,C,T)+Bias,Paint(0x96aeb5));
                };
                Stripe(Edges[I],Edges[J],Peaks[I],Peaks[I]);
                Stripe(Edges[J],Edges[J],Peaks[I],Peaks[J]);
            }
        }
        Drum(0,0,Deck,R*.42,R*.42,H*.02,0x8d9da7,12);
        Drum(0,0,H*.78,2.95,.43,H*.22,0xc4cac8,8);
    }
};

#include "CountyGround.inl"
#include "CountyPavement.inl"
#include "CountyExcavation.inl"

void BuildRelief(const FCountyFrame& F, FGeometry& Land,const TBitArray<>& Openings)
{
    const int32 N=F.Grid;
    const double Step=F.Span/(N-1);
    const double Half=F.Span*.5;
    const bool HasColors=F.Colors.Num()==N*N;
    Land.Section.ProcVertexBuffer.Reserve(N*N+4*N);
    Land.Section.ProcIndexBuffer.Reserve(6*N*N+24*N);

    for (int32 Y=0; Y<N; ++Y)
    {
        for (int32 X=0; X<N; ++X)
        {
            const int32 I=Y*N+X;
            const double GX=(F.Heights[I+(X+1<N)]-F.Heights[I-(X>0)]) / (X==0||X==N-1 ? Step : 2.*Step);
            const double GY=(F.Heights[I+(Y+1<N)*N]-F.Heights[I-(Y>0)*N]) / (Y==0||Y==N-1 ? Step : 2.*Step);
            const Vec A(X*Step-Half,Y*Step-Half,F.Heights[I]);
            // World-anchored variation avoids crawling grain when the viewing square moves.
            const double U=F.CX+A.X, V=F.CY+A.Y;
            const double Value=.98+.062*FMath::Sin(.073*U+.023*V)+.072*FMath::Sin(.0038*U-.0063*V)
                +.032*FMath::Sin(.095*U-.089*V);
            Land.Add(A,Vec(-GX,-GY,1.).GetSafeNormal(),Paint(HasColors ? F.Colors[I] : 0x7d9559,Value));
            Land.Section.ProcVertexBuffer.Last().UV0=FVector2D(.5+GroundDetail::Interior*(double(X)/(N-1)-.5),
                .5+GroundDetail::Interior*(double(Y)/(N-1)-.5));
            if (Y>0 && X>0 && (Openings.IsEmpty() || !Openings[I]))
            {
                Land.Index(I-N-1,I-N,I);
                Land.Index(I-N-1,I,I-1);
            }
        }
    }


}

#include "CountyHorizon.inl"

void BuildWater(const FCountyFrame& F,FGeometry& Sea)
{
    const int32 N=F.Grid;
    if (F.Water.Num()!=N*N) return;
    const double Step=F.Span/(N-1), Half=F.Span*.5;
    // Reject dry cells. At the shore, extend the adjacent wet sample under
    // higher ground so the depth buffer cuts a sloped coastline.
    TArray<int32> WaterIndex;
    WaterIndex.Init(INDEX_NONE,N*N);
    for (int32 Y=0; Y<N; ++Y)
    {
        for (int32 X=0; X<N; ++X)
        {
            const int32 I=Y*N+X;
            double W=F.Water[I];
            const bool Wet=W>-9000.;
            if (!Wet)
            {
                for (int32 J=FMath::Max(0,Y-1);J<=FMath::Min(N-1,Y+1);++J)
                    for (int32 K=FMath::Max(0,X-1);K<=FMath::Min(N-1,X+1);++K)
                        W=FMath::Max(W,double(F.Water[J*N+K]));
                if (W<=-9000.) continue;
                W=FMath::Min(W,double(F.Heights[I])-.09);
            }
            const double Depth=Wet ? W-F.Heights[I] : 0.;
            const int32 Tint=Depth>15. ? 0x26546a : Depth>3. ? 0x316e82 : Depth>1.?0x40848c:0x65a59b;
            const double U=F.CX+X*Step-Half,V=F.CY+Y*Step-Half;
            const double Waves=FMath::Sin(U*.117+V*.63);
            WaterIndex[I]=Sea.Add(Vec(U-F.CX,V-F.CY,W+.032),Vec(.002*Waves,.009*Waves,1.).GetSafeNormal(),
                                  Paint(Tint,1.+Waves*.044));
            if (X>0 && Y>0)
            {
                auto Face=[&](int32 A,int32 B)
                {
                    if ((Wet || F.Water[A]>-9000 || F.Water[B]>-9000) &&
                        WaterIndex[A]!=INDEX_NONE && WaterIndex[B]!=INDEX_NONE)
                        Sea.Index(WaterIndex[A],WaterIndex[B],WaterIndex[I]);
                };
                Face(I-N-1,I-N);
                Face(I-1,I-N-1);
            }
        }
    }
}

#include "CountyTrees.inl"
#include "CountyRoadCollision.inl"

struct FDetails
{
    const FCountyFrame& F;
    const FCountyScene& Scene;
    FGeometry& G;
    double Step;
    TArray<const FCountyShape*> AccessRoads;
    FGeometry* Hard=nullptr;
    FGeometry* Loose=nullptr;
    FGeometry* Tracks=nullptr;
    TArray<Vec>* Lamps=nullptr;
    FRoadCollision* Collision=nullptr;

    double GroundAt(const Vec& P) const { return Scene.Height(P.X+F.CX,P.Y+F.CY); }

    // Follow the parcel heading to the actual road edge. Short paths remain
    // attached to their house as the slope is regraded beneath the road.
    void Driveway(FSite& Lot,double W,double D,uint32 Seed)
    {
        const Vec Out=-Lot.AxisY;
        const double X0=W*.225;
        const Vec Centre=Lot.Origin+Lot.AxisX*X0;
        double End=DBL_MAX;
        for (const auto* Road : AccessRoads)
        {
            const Vec A(Road->X-F.CX,Road->Y-F.CY,0.);
            const Vec B(Road->X2-F.CX,Road->Y2-F.CY,0.);
            const Vec Along=B-A;
            const double Den=Out.Cross(Along).Z;
            if (FMath::Abs(Den)<.001) continue;
            const double T=(A-Centre).Cross(Along).Z/Den;
            if (T<D*.52 || T>D*.5+22.) continue;
            const double Fraction=(A-Centre).Cross(Out).Z/Den;
            if (Fraction<0. || Fraction>1.) continue;
            End=FMath::Min(End,T-Road->Width*.5-.2);
        }
        const double Start=D*.51;
        if (End==DBL_MAX || End<Start+.85) return;
        const double Half=FMath::Min(1.56,W*.18);
        auto Corner=[&](double T,double DX)
        {
            Vec Q=Centre+Out*T+Lot.AxisX*DX;
            Q.Z=GroundAt(Q)+.052;
            return Q;
        };
        const int32 N=FMath::CeilToInt((End-Start)/3.);
        for (int32 I=0; I<N; ++I)
        {
            const double U=FMath::Lerp(Start,End,double(I)/N);
            const double V=FMath::Lerp(Start,End,double(I+1)/N);
            G.Quad(Corner(U,-Half),Corner(V,-Half),Corner(V,Half),Corner(U,Half),Paint(0xadaa9b));
        }
        if (End-Start>6. && Seed%3!=2)
        {
            const double Y=Start+3.24;
            Lot.ParkedCar(X0,-Y,Corner(Y,0.).Z-Lot.Origin.Z+.03,Seed%2==0?0x974a39:0x76a7b4);
        }
    }

#include "CountyStructures.inl"
#include "CountyRoads.inl"

    // Intersect each crop triangle with the two ground triangles beneath each
    // grid cell. Interpolating just its three heights made distant fields float.
    void Field(const FCountyShape& S)
    {
        const Vec A(S.X-F.CX,S.Y-F.CY,0),B(S.X2-F.CX,S.Y2-F.CY,0),C(S.Width-F.CX,S.Depth-F.CY,0);
        const double Half=F.Span*.5;
        auto Cell=[&](double P){ return FMath::Clamp(FMath::FloorToInt((P+Half)/Step),0,F.Grid-2); };
        const int32 X0=Cell(FMath::Min3(A.X,B.X,C.X)), X1=Cell(FMath::Max3(A.X,B.X,C.X));
        const int32 Y0=Cell(FMath::Min3(A.Y,B.Y,C.Y)), Y1=Cell(FMath::Max3(A.Y,B.Y,C.Y));
        auto Clip=[&](Vec* In,int32 Count,Vec* Out,Vec U,Vec V)
        {
            if (!Count) return 0;
            auto SideOf=[&](Vec P) {return (V.X-U.X)*(P.Y-U.Y)-(V.Y-U.Y)*(P.X-U.X);};
            int32 K=0;
            Vec Prev=In[Count-1];
            double Last=SideOf(Prev);
            for (int32 I=0;I<Count;++I)
            {
                const Vec P=In[I];
                const double Side=SideOf(P);
                if ((Side<0)!=(Last<0)) Out[K++]=FMath::Lerp(Prev,P,Last/(Last-Side));
                if (Side>=0.) Out[K++]=P;
                Last=Side;
                Prev=P;
            }
            return K;
        };
        const bool Inverted=(B-A).Cross(C-A).Z<0.;
        auto Patch=[&](Vec U,Vec V,Vec W,double Shade)
        {
            Vec P[12]={A,Inverted?C:B,Inverted?B:C}, Q[12];
            int32 N=Clip(P,3,Q,U,V);
            N=Clip(Q,N,P,V,W);
            N=Clip(P,N,Q,W,U);
            if (N<3) return;
            for (int32 I=0; I<N; ++I) Q[I].Z=GroundAt(Q[I])+FMath::Max(.029,F.Span*.000012)*(1.+S.Yaw);
            const auto Tint=Paint(S.Color ? S.Color : 0xb4a85a,Shade);
            for (int32 I=1; I<N-1; ++I) G.Tri(Q[0],Q[I],Q[I+1],Tint);
        };
        for (int32 Y=Y0;Y<=Y1;++Y)
        {
            for (int32 X=X0;X<=X1;++X)
            {
                if (G.Count()>=MaxFeatureVertices) return;
                const Vec L(X*Step-Half,Y*Step-Half,0),R=L+Vec(Step,Step,0);
                const double Shade=(FMath::FloorToInt((L.X+F.CX)/Step)&1) ? .96:1.;
                Patch(L,L+Vec(Step,0,0),R,Shade);
                Patch(L,R,L+Vec(0,Step,0),Shade);
            }
        }
    }

    void Place(const FCountyShape& S)
    {
        const bool Tree=S.Type==TEXT("tree");
        const bool Tower=S.Type==TEXT("tower");
        const bool Close=F.Span<3200. && G.Count()<320000;
        const double W=FMath::Max(.3,S.Width),D=FMath::Max(.3,S.Depth);
        const double H=FMath::Max(.5,S.Height);
        const uint32 Seed=HashCombineFast(GetTypeHash(FMath::RoundToInt(S.X*10.)),GetTypeHash(FMath::RoundToInt(S.Y*10.)));
        Vec P(S.X-F.CX,S.Y-F.CY,0);
        P.Z=GroundAt(P);
        // The model's road-facing side is +Y. The local meshes put their doors at -Y.
        FSite Lot(G,P,S.Yaw+(Tree?0.:180.));
        if (Tree)
        {
            BuildCountyTree(Lot,S,Seed,F.Span,G.Count());
            return;
        }
        if (F.Span>18000. && !Tower)
        {
            Lot.Box(0,0,-.5,W,D,H+.5,S.Color ? S.Color : 0x97887a);
            return;
        }

        double Low=P.Z,High=P.Z;
        for (double X : {-W*.5,W*.5})
        {
            for (double Y : {-D*.5,D*.5})
            {
                const double Z=GroundAt(Lot.P(X,Y,0.));
                Low=FMath::Min(Low,Z);
                High=FMath::Max(High,Z);
            }
        }
        Lot.Origin.Z=High;
        if (High-Low>.15) Lot.Box(0.,0.,Low-High-.20,W,D,High-Low+.24,0x948a78);
        if (Tower) Lot.Landmark(W,H);
        else if (S.Type==TEXT("farm")) Lot.Homestead(W,D,H,S.Color ? S.Color : 0xac4939,Close);
        else if (S.Type==TEXT("factory") || S.Type==TEXT("plaza") || S.Type==TEXT("grocery"))
            Lot.Industry(S.Type,W,D,H,S.Color ? S.Color : 0xad6448,Close);
        else if (S.Type==TEXT("house"))
        {
            Lot.House(W,D,H,S.Color ? S.Color : 0xd0b498,Seed,Close);
            if (Close) Driveway(Lot,W,D,Seed);
        }
        else
        {
            Lot.Box(0,0,-.22,W,D,H+.22,S.Color ? S.Color : 0xbba380,0x868678);
            Lot.Box(W*.15,0,H,W*.33,D*.42,1.13,0x666c69,0x9d9c93);
            if (Close)
            {
                const int32 Floors=FMath::Clamp(FMath::FloorToInt(H/3.),1,32);
                for (int32 I=0; I<Floors; ++I)
                    Lot.Windows(0,-D*.5-.04,.68+H*I/Floors,W*.94,H*.54/Floors,6);
            }
        }
    }

    void Build()
    {
        for (const auto& S : F.Shapes)
        {
            if (S.Type==TEXT("pier"))BridgePier(S);
            else if (S.Type==TEXT("road") || S.Type==TEXT("bridge") || S.Type==TEXT("tunnel") || S.Type==TEXT("river"))
            {
                Highway(S);
                if (F.Span<3200. && S.Type==TEXT("road") && AccessRoads.Num()<1600) AccessRoads.Add(&S);
            }
        }
        for (const auto& S : F.Shapes)
        {
            if (S.Type==TEXT("road") || S.Type==TEXT("bridge") || S.Type==TEXT("tunnel") ||
                S.Type==TEXT("river") || S.Type==TEXT("pier") || S.Type==TEXT("tree") || S.Type==TEXT("field") || S.Type==TEXT("yard")) continue;
            Place(S);
        }
        for (const auto& S : F.Shapes)
        {
            if (G.Count()>=MaxFeatureVertices) break;
            if (S.Type==TEXT("field") || S.Type==TEXT("yard")) Field(S);
        }
    }
};

template<class T> uint32 HashBuffer(const TArray<T>& Values, uint32 CRC)
{
    return FCrc::MemCrc32(Values.GetData(),Values.Num()*sizeof(T),CRC);
}
}

void FCountyScene::BindPavement(bool FlatTest)
{
    auto* Dedicated=LoadObject<UMaterialInterface>(nullptr,TEXT("/Game/CountyPavement.CountyPavement"),nullptr,LOAD_NoWarn);
    auto* Source=Dedicated?Dedicated:TerrainBase.Get();
    bPavement=CountyLandscape::Pavement::Bind(Source,Asphalt.Get(),false,Dedicated!=nullptr,false,FlatTest)
        && CountyLandscape::Pavement::Bind(Source,Gravel.Get(),true,Dedicated!=nullptr,false,FlatTest)
        && CountyLandscape::Pavement::Bind(Source,WheelPaths.Get(),false,Dedicated!=nullptr,true,FlatTest);
}

void FCountyScene::Initialize(AActor* Owner)
{
    if (!Owner || !Owner->GetWorld() || Ground.IsValid()) return;
    auto* World=Owner->GetWorld();
    auto* Scene=World->SpawnActor<AActor>();
    if (!Scene) return;
    Scene->SetOwner(Owner);
    auto* Root=NewObject<USceneComponent>(Scene);
    Scene->SetRootComponent(Root);
    Scene->AddInstanceComponent(Root);
    Root->RegisterComponent();
    auto* Surface=LoadObject<UMaterialInterface>(nullptr,TEXT("/Game/CountySurface.CountySurface"),nullptr,LOAD_NoWarn);
    if(!Surface && !FParse::Param(FCommandLine::Get(),TEXT("CountyPalette")))
    {
        Surface=LoadObject<UMaterialInterface>(nullptr,
            TEXT("/Engine/EditorMaterials/Dataflow/DataflowVertexMaterial.DataflowVertexMaterial"),nullptr,LOAD_NoWarn);
    }
    const bool Palette=Surface==nullptr;
    if (Palette)
    {
        UE_LOG(LogTemp,Warning,TEXT("CountySurface not loaded. Using engine colour fallback."));
        Surface=LoadObject<UMaterialInterface>(nullptr,TEXT("/Engine/BasicShapes/BasicShapeMaterial.BasicShapeMaterial"));
    }
    if(FParse::Param(FCommandLine::Get(),TEXT("CountyRoadTest")) || FParse::Param(FCommandLine::Get(),TEXT("CountyTest")) || FParse::Param(FCommandLine::Get(),TEXT("CountyTour")) ||
        FParse::Param(FCommandLine::Get(),TEXT("CountyWorkshopTest")) || FParse::Param(FCommandLine::Get(),TEXT("CountyTerrainTest")) ||
        FParse::Param(FCommandLine::Get(),TEXT("CountySignalTest")) || FParse::Param(FCommandLine::Get(),TEXT("CountyPartitionTest")))
    {
        const FString TestDir=FPaths::ProjectSavedDir()/TEXT("CountyTests");
        IFileManager::Get().MakeDirectory(*TestDir,true);
        FFileHelper::SaveStringToFile(Surface?Surface->GetPathName():FString(TEXT("MISSING")),*(TestDir/TEXT("material.txt")));
    }
    auto Create=[&](bool Query,bool Cast)
    {
        auto* Mesh=NewObject<UProceduralMeshComponent>(Scene);
        Scene->AddInstanceComponent(Mesh);
        Mesh->SetupAttachment(Root);
        // Simulation Z points north. Unreal +Y is south with the default camera.
        Mesh->SetRelativeScale3D(FVector(1.,-1.,1.));
        Mesh->SetMobility(EComponentMobility::Movable);
        Mesh->SetCanEverAffectNavigation(false);
        Mesh->SetCastShadow(Cast);
        Mesh->bUseAsyncCooking=true;
        Mesh->SetCollisionEnabled(Query ? ECollisionEnabled::QueryOnly : ECollisionEnabled::NoCollision);
        Mesh->SetCollisionResponseToAllChannels(ECR_Ignore);
        if (Query) Mesh->SetCollisionResponseToChannel(ECC_Visibility,ECR_Block);
        if (Surface && Palette)
        {
            for (int32 I=0; I<UE_ARRAY_COUNT(CountyLandscape::Swatches); ++I)
            {
                const int32 RGB=CountyLandscape::Swatches[I];
                auto* Tint=UMaterialInstanceDynamic::Create(Surface,Mesh);
                Tint->SetVectorParameterValue(TEXT("Color"),FLinearColor::FromSRGBColor(
                    FColor((RGB>>16)&255,(RGB>>8)&255,RGB&255)));
                Mesh->SetMaterial(I,Tint);
            }
        }
        else if (Surface) Mesh->SetMaterial(0,Surface);
        Mesh->RegisterComponent();
        return Mesh;
    };
    Ground=Create(true,true);
    Background=Create(true,true);
    Horizon=Create(false,false);
    Forest=Create(false,true);
    FarForest=Create(false,false);
    if(!Palette)
    {
        SurfaceMaterial=Surface;
        TerrainBase=CountyLandscape::GroundMaterial();
        CountyLandscape::PaintForest(TerrainBase.Get(),Forest.Get());
    }
    Water=Create(false,false);
    Features=Create(false,true);
    Asphalt=Create(false,true);
    Gravel=Create(false,true);
    WheelPaths=Create(false,false);
    if(!Palette)BindPavement();

    if (auto* Sun=World->SpawnActor<ADirectionalLight>())
    {
        auto* Light=Sun->FindComponentByClass<UDirectionalLightComponent>();
        SunKey=Light;
        Light->SetMobility(EComponentMobility::Movable);
        Sun->SetActorRotation(FRotator(-51.,-48.,0.));
        Light->SetIntensity(3.80f);
        Light->SetLightColor(FLinearColor(1.f,.973f,.91f));
        Light->SetAtmosphereSunLight(true);
        Light->SetDynamicShadowDistanceMovableLight(185000.f);
        Light->DynamicShadowCascades=4;
        Light->CascadeDistributionExponent=2.4f;
        Light->SetShadowBias(.38f);
        Light->ContactShadowLength=.018f;
        Light->SetLightSourceAngle(1.3f);
        Light->SetCastShadows(true);
    }
    if (auto* Atmosphere=World->SpawnActor<ASkyAtmosphere>())
    {
        Atmosphere->GetComponent()->SetMobility(EComponentMobility::Movable);
        Atmosphere->GetComponent()->SetSkyLuminanceFactor(FLinearColor(1.f,1.f,1.f));
    }
    // A fixed, cool fill keeps shadows legible at county and street scale.
    // Recapturing a moving terrain window can otherwise change scene exposure.
    if (auto* Fill=World->SpawnActor<ADirectionalLight>())
    {
        auto* Light=Fill->FindComponentByClass<UDirectionalLightComponent>();
        SkyFill=Light;
        Light->SetMobility(EComponentMobility::Movable);
        Fill->SetActorRotation(FRotator(-43.,135.,0.));
        Light->SetIntensity(1.42f);
        Light->SetLightColor(FLinearColor(.72f,.86f,1.f));
        Light->SetAtmosphereSunLight(false);
        Light->SetCastShadows(false);
    }
    if (auto* Sky=World->SpawnActor<ASkyLight>())
    {
        auto* Light=Sky->GetLightComponent();
        SkyLight=Light;
        Light->SetMobility(EComponentMobility::Movable);
        Light->SetIntensity(.13f);
        Light->SetLowerHemisphereColor(FLinearColor(.08f,.095f,.11f));
        Light->RecaptureSky();
    }
    if (auto* Grade=World->SpawnActor<APostProcessVolume>())
    {
        Grade->bUnbound=true;
        auto& S=Grade->Settings;
        S.bOverride_AutoExposureMethod=true;
        S.AutoExposureMethod=AEM_Manual;
        S.bOverride_AutoExposureApplyPhysicalCameraExposure=true;
        S.AutoExposureApplyPhysicalCameraExposure=false;
        S.bOverride_AutoExposureBias=true;
        S.AutoExposureBias=.08f;
        S.bOverride_AmbientOcclusionIntensity=true;
        S.AmbientOcclusionIntensity=.88f;
        S.bOverride_AmbientOcclusionRadius=true;
        S.AmbientOcclusionRadius=180.f;
        S.bOverride_AmbientOcclusionRadiusInWS=true;
        S.AmbientOcclusionRadiusInWS=true;
        S.bOverride_BloomIntensity=true;
        S.BloomIntensity=0.f;
        S.bOverride_ColorContrast=true;
        S.ColorContrast=FVector4(1.,1.,1.,1.045);
        S.bOverride_ColorSaturation=true;
        S.ColorSaturation=FVector4(1.,1.,1.,.96);
    }
    if (auto* Haze=World->SpawnActor<AExponentialHeightFog>())
    {
        Fog=Haze->GetComponent();
        Fog->SetMobility(EComponentMobility::Movable);
        Fog->SetFogInscatteringColor(FLinearColor(.51f,.68f,.82f));
        Fog->SetFogHeightFalloff(.001f);
        Fog->SetFogMaxOpacity(.86f);
    }
    SetSun(0);
}

void FCountyScene::SetSun(int32 Preset)
{
    if(!SunKey.IsValid()||!SkyFill.IsValid())return;
    const bool Morning=Preset==1, Late=Preset==2;
    SunKey->GetOwner()->SetActorRotation(Morning?FRotator(-20.,151.,0.):Late?FRotator(-14.,-12.,0.):FRotator(-42.,-50.,0.));
    SunKey->SetIntensity(Morning?4.3f:Late?4.65f:4.15f);
    SunKey->SetLightColor(Morning?FLinearColor(1.f,.78f,.52f):Late?FLinearColor(1.f,.585f,.29f):FLinearColor(1.f,.94f,.81f));
    SkyFill->SetLightColor(Morning?FLinearColor(.63f,.81f,1.f):Late?FLinearColor(.60f,.64f,1.f):FLinearColor(.68f,.80f,1.f));
    SkyFill->GetOwner()->SetActorRotation(Morning?FRotator(-36.,-29.,0.):FRotator(-43.,135.,0.));
    SkyFill->SetIntensity(Morning?1.28f:Late?.94f:1.04f);
    if(Fog.IsValid())
    {
        Fog->SetFogInscatteringColor(Morning?FLinearColor(.51f,.67f,.79f):Late?FLinearColor(.85f,.53f,.39f):FLinearColor(.46f,.625f,.765f));
        Fog->SetFogMaxOpacity(Late?.89f:.83f);
    }
    if(SkyLight.IsValid())SkyLight->RecaptureSky();
}

void FCountyScene::SetCoverage(uint64 Coverage)
{
    if(Covered==Coverage || !Ground.IsValid() || !Background.IsValid())return;
    const auto* Mesh=Ground->GetProcMeshSection(0);
    if(Coverage && (!Mesh||(Side!=505 && Side!=169)||Mesh->ProcVertexBuffer.Num()!=Side*Side))return;
    Covered=Coverage;
    Ground->SetVisibility(Coverage==0);
    Ground->SetCollisionEnabled(Coverage?ECollisionEnabled::NoCollision:ECollisionEnabled::QueryOnly);
    if(!Coverage || Coverage==MAX_uint64)
    {
        Background->ClearAllMeshSections();
        return;
    }

    // Far-away components still need a horizon when World Partition unloads
    // them. The simulation runs south to north, the Landscape north to south.
    // Each source edge is divided into 21 or 63 segments. The native grid
    // subdivides these same linear edges without shifting their endpoints.
    const int32 Quads=(Side-1)/8,Row=Quads+1;
    CountyLandscape::FGeometry Filler;
    for(int32 CY=0;CY<8;++CY)
    for(int32 CX=0;CX<8;++CX)
    {
        if(Coverage&(uint64(1)<<((7-CY)*8+CX)))continue;
        const int32 Start=Filler.Count();
        for(int32 Y=0;Y<=Quads;++Y)
        {
            const int32 At=(CY*Quads+Y)*Side+CX*Quads;
            Filler.Section.ProcVertexBuffer.Append(Mesh->ProcVertexBuffer.GetData()+At,Row);
            if(Y==0)continue;
            for(int32 X=1;X<=Quads;++X)
            {
                if(!Openings.IsEmpty() && Openings[At+X])continue;
                const int32 I=Start+Y*Row+X;
                Filler.Index(I-Row-1,I-Row,I);Filler.Index(I-Row-1,I,I-1);
            }
        }
    }
    Filler.Section.SectionLocalBox=Mesh->SectionLocalBox;
    Background->SetMaterial(0,Ground->GetMaterial(0));
    if(CutMask)
    {
        // The cut pieces must shade like the uncut Landscape on their borders.
        if(auto* Native=LoadObject<UMaterialInterface>(nullptr,TEXT("/Game/County/M_AlpinePass.M_AlpinePass"),nullptr,LOAD_NoWarn))
            Background->SetMaterial(0,Native);
    }
    Filler.Upload(Background.Get(),CutMask!=0);
}

void FCountyScene::SetDetail(int32 Size,const FCountyFrame& Frame)
{
    if(Size==Resolution)return;
    Resolution=Size;
    GroundKey=0;
    Apply(Frame);
}

double FCountyScene::Height(double X,double Y) const
{
    if (Side<2 || Span<=0.) return 0.;
    const double U=FMath::Clamp(((X-CentreX)/Span+.5)*(Side-1),0.,double(Side-1));
    const double V=FMath::Clamp(((Y-CentreY)/Span+.5)*(Side-1),0.,double(Side-1));
    const int32 I=FMath::Min(int32(U),Side-2), J=FMath::Min(int32(V),Side-2);
    const int32 K=J*Side+I;
    const double A=U-I,B=V-J;
    // Match the same southwest to northeast diagonal as BuildRelief.
    if (A>=B) return (1.-A)*Elevations[K]+(A-B)*Elevations[K+1]+B*Elevations[K+Side+1];
    return (1.-B)*Elevations[K]+(B-A)*Elevations[K+Side]+A*Elevations[K+Side+1];
}

void FCountyScene::Apply(const FCountyFrame& F)
{
    using namespace CountyLandscape;
    if (!Ground.IsValid() || F.Grid<2 || F.Grid>2049 || F.Heights.Num()!=F.Grid*F.Grid || F.Span<=0.) return;
    const bool Moved=F.Grid!=Side || F.Span!=Span || F.CX!=CentreX || F.CY!=CentreY;
    const uint32 SurfaceHash=HashBuffer(F.HorizonHeights,HashBuffer(F.Heights,ExcavationKey(F)));
    const uint32 LandHash=HashBuffer(F.HorizonGroves,HashBuffer(F.HorizonColors,HashBuffer(F.Colors,HashCombineFast(SurfaceHash,F.NaturalView?1u:0u))));
    const uint32 WaterHash=HashBuffer(F.HorizonWater,HashBuffer(F.Water,SurfaceHash));
    const bool Rebuild=Moved || LandHash!=GroundKey;
    const bool RefreshWater=Moved || WaterHash!=WaterKey;
    CountyLandscape::FGeometry FarLand,Sea,Groves;
    if(RefreshWater)BuildWater(F,Sea);
    if (Rebuild)
    {
        CentreX=F.CX;
        CentreY=F.CY;
        Span=F.Span;
        Side=F.Grid;
        Elevations=F.Heights;
        GroundKey=LandHash;
        CountyLandscape::FGeometry Land;
        CutMask=CutPortals(F,Openings);
        BuildRelief(F,Land,Openings);
        if(F.HorizonHeights.Num())
        {
            FarLand.Section.ProcVertexBuffer=Land.Section.ProcVertexBuffer;
            FarLand.Section.SectionLocalBox=Land.Section.SectionLocalBox;
        }
        BuildHorizon(F,FarLand,Sea,Groves,true,RefreshWater);
        bTextured=false;
        if(SurfaceMaterial.IsValid())
        {
            if(F.NaturalView && F.Span<=65000 && Resolution>0)
            {
                if(!TerrainBase.IsValid())TerrainBase=GroundMaterial();
                if(TerrainBase.IsValid())
                {
                    UMaterialInstanceDynamic* Mat=Cast<UMaterialInstanceDynamic>(Ground->GetMaterial(0));
                    if(!Mat)Mat=UMaterialInstanceDynamic::Create(TerrainBase.Get(),Ground.Get());
                    bTextured=GroundDetail::PaintTile(Mat,F,Land,FarLand,Resolution,TileDiffuse,TileRelief);
                    if(bTextured)Ground->SetMaterial(0,Mat);
                }
            }
            if(!bTextured)Ground->SetMaterial(0,SurfaceMaterial.Get());
            Horizon->SetMaterial(0,Ground->GetMaterial(0));
        }
        SetCoverage(0);
        Land.Upload(Ground.Get(),true);
        if (Fog.IsValid())
        {
            Fog->SetStartDistance(float(Span*52.));
            Fog->SetFogDensity(float(FMath::Clamp(5.2/Span,.000001,.032)));
        }
        if(SunKey.IsValid())SunKey->SetDynamicShadowDistanceMovableLight(float(FMath::Clamp(Span*80.,22000.,440000.)));
    }
    // A change to water levels alone should not restart ground collision cooking.
    if(Rebuild)
    {
        FarLand.Upload(Horizon.Get());
        Groves.Upload(FarForest.Get());
    }
    else if(RefreshWater)BuildHorizon(F,FarLand,Sea,Groves,false,true);
    if (RefreshWater)
    {
        WaterKey=WaterHash;
        Sea.Upload(Water.Get());
    }
    uint32 DetailHash=0,TreeHash=0;
    for (const auto& S : F.Shapes)
    {
        uint32& Hash=S.Type==TEXT("tree")?TreeHash:DetailHash;
        const double ShapeValues[]={S.X,S.Y,S.Z,S.X2,S.Y2,S.Z2,S.Width,S.Depth,S.Height,S.Yaw};
        Hash=FCrc::MemCrc32(ShapeValues,sizeof(ShapeValues),Hash);
        Hash=FCrc::MemCrc32(&S.Color,sizeof(S.Color),Hash);
        Hash=FCrc::MemCrc32(*S.Type,S.Type.Len()*sizeof(TCHAR),Hash);
    }
    if (Rebuild || DetailHash!=FeatureKey)
    {
        FeatureKey=DetailHash;
        CountyLandscape::FGeometry Lots,Hard,Loose,Tracks;
        CountyLandscape::FRoadCollision Collision;
        TArray<FVector> Lamps;
        FDetails Details{F,*this,Lots,Span/(Side-1),{}};
        Details.Lamps=&Lamps;
        Details.Collision=&Collision;
        if(bPavement){Details.Hard=&Hard;Details.Loose=&Loose;Details.Tracks=&Tracks;}
        Details.Build();
        Collision.Publish(Features->GetOwner(),RoadBody,F);
        if(Lamps.Num()>40)
        {
            Lamps.Sort([](const FVector& A,const FVector& B){return A.SizeSquared2D()<B.SizeSquared2D();});
            Lamps.SetNum(40);
        }
        // Pool the closest overhead fixtures and portal lights. Reuse the
        // components on camera moves and extinguish them on demolition.
        AActor* Scene=Features->GetOwner();
        while(PortalLights.Num()<Lamps.Num())
        {
            auto* Lamp=NewObject<UPointLightComponent>(Scene);
            Scene->AddInstanceComponent(Lamp);
            Lamp->SetupAttachment(Scene->GetRootComponent());
            Lamp->SetMobility(EComponentMobility::Movable);
            Lamp->SetCastShadows(false);
            Lamp->SetIntensityUnits(ELightUnits::Candelas);
            Lamp->SetIntensity(90.f);
            Lamp->SetAttenuationRadius(1240.f);
            Lamp->SetSourceRadius(15.f);
            Lamp->SetLightColor(FLinearColor(1.f,.56f,.19f));
            Lamp->RegisterComponent();
            PortalLights.Add(Lamp);
        }
        for(int32 I=0;I<PortalLights.Num();++I)
        {
            if(auto* Light=PortalLights[I].Get())
            {
                if(Lamps.IsValidIndex(I))Light->SetRelativeLocation(Lamps[I]*FVector(100.,-100.,100.));
                Light->SetVisibility(Lamps.IsValidIndex(I));
            }
        }
        SurfaceVertices=Hard.Count()+Loose.Count();
        Hard.Upload(Asphalt.Get());
        Loose.Upload(Gravel.Get());
        Tracks.Upload(WheelPaths.Get());
        Lots.Upload(Features.Get());
    }
    if(Rebuild || TreeHash!=ForestKey)
    {
        ForestKey=TreeHash;
        CountyLandscape::FGeometry Woods;
        FDetails Trees{F,*this,Woods,Span/(Side-1),{}};
        // Keep tree crowns clear of the portal and the projecting wing walls.
        // Vegetation on top of the tunnel remains in the forest.
        TArray<FVector> Entrances;
        for(const auto& S:F.Shapes)
        {
            if(S.Type!=TEXT("tunnel"))continue;
            const FVector2D D=FVector2D(S.X2-S.X,S.Y2-S.Y).GetSafeNormal()*FCountyBoreProfile::Extension;
            if(int32(S.Yaw)&16)Entrances.Emplace(S.X-D.X,S.Y-D.Y,S.Width*.5);
            if(int32(S.Yaw)&32)Entrances.Emplace(S.X2+D.X,S.Y2+D.Y,S.Width*.5);
        }
        for(const auto& S:F.Shapes)
        {
            if(Woods.Count()>=MaxFeatureVertices)break;
            if(S.Type!=TEXT("tree"))continue;
            if(Entrances.ContainsByPredicate([&](const FVector& P)
            {
                return FMath::Square(S.X-P.X)+FMath::Square(S.Y-P.Y)<FMath::Square(P.Z+S.Width*.84+3.);
            }))continue;
            Trees.Place(S);
        }
        Woods.Upload(Forest.Get());
    }
}

#include "CountyRoadCollisionTest.inl"
