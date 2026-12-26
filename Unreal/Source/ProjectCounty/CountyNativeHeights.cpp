#include "CountyNativeHeights.h"
#include "CountyFrame.h"
#include "Misc/Crc.h"

#include "Engine/Texture2D.h"
#include "LandscapeComponent.h"
#include "LandscapeStreamingProxy.h"
#include "TextureResource.h"

namespace CountyNativeHeights
{
namespace
{
    constexpr int32 Quads=63, Side=Quads+1, Last=Quads*8, Grid=Last+1;

    // Components share both the boundary sample and its normal, including
    // across World Partition cells. Only the outer frame uses a one-sided
    // difference. Landscape decodes R:G as height and B:A as world normal XY.
    FColor Texel(TArrayView<const uint16> Data,int32 X,int32 Y,const FVector& Scale)
    {
        const int32 L=FMath::Max(0,X-1), R=FMath::Min(Last,X+1);
        const int32 T=FMath::Max(0,Y-1), B=FMath::Min(Last,Y+1);
        const int32 DX=Data[Y*Grid+R]-Data[Y*Grid+L];
        const int32 DY=Data[B*Grid+X]-Data[T*Grid+X];
        const FVector N=FVector(-DX*Scale.Z/(128.*(R-L)*Scale.X),
                                -DY*Scale.Z/(128.*(B-T)*Scale.Y),1.).GetSafeNormal();
        const uint16 H=Data[Y*Grid+X];
        return FColor(uint8(H>>8),uint8(H),uint8(FMath::RoundToInt((N.X+1.)*127.5)),
                      uint8(FMath::RoundToInt((N.Y+1.)*127.5)));
    }

    bool Fill(ULandscapeComponent* C,const FGrid& Data)
    {
        const FIntPoint Base=C->GetSectionBase();
        UTexture2D* Map=C->GetHeightmap();
        // Never modify a cooked texture. Its streaming and edge fixups are
        // owned by the original map and may run again on a later cell load.
        const bool Reuse=Map && Map->HasAnyFlags(RF_Transient) && Map->NeverStream &&
            Map->GetSizeX()==Side && Map->GetSizeY()==Side && Map->GetNumMips()==7 &&
            Map->GetPixelFormat()==PF_B8G8R8A8 && !Map->IsCurrentlyVirtualTextured() &&
            Map->GetResource() && Map->GetResource()->GetTexture2DResource();
        if(!Reuse)
        {
            Map=UTexture2D::CreateTransient(Side,Side,PF_B8G8R8A8);
            if(!Map)return false;
            Map->SRGB=false;
            Map->NeverStream=true;
            Map->LODGroup=TEXTUREGROUP_Terrain_Heightmap;
            Map->AddressX=TA_Clamp;
            Map->AddressY=TA_Clamp;
        }

        int32 Low=65535,High=0;
        for(int32 Y=0;Y<Side;++Y)
        for(int32 X=0;X<Side;++X)
        {
            const int32 H=Data.Samples[(Base.Y+Y)*Grid+Base.X+X];
            Low=FMath::Min(Low,H);
            High=FMath::Max(High,H);
        }

        for(int32 Size=Side,Level=0;Size>0;Size/=2,++Level)
        {
            const int32 Bytes=Size*Size*sizeof(FColor);
            FColor* Dest=nullptr;
            if(Reuse)
            {
                Dest=static_cast<FColor*>(FMemory::Malloc(Bytes));
            }
            else
            {
                auto& Mips=Map->GetPlatformData()->Mips;
                if(Level>0)Mips.Add(new FTexture2DMipMap(Size,Size,1));
                Mips.Last().BulkData.Lock(LOCK_READ_WRITE);
                Dest=reinterpret_cast<FColor*>(Mips.Last().BulkData.Realloc(Bytes));
            }
            // Preserve endpoints on every drawable mip. Filtering packed
            // height bytes independently would introduce errors at carries.
            if(Level==0)
            {
                for(int32 Y=0;Y<Side;++Y)
                    FMemory::Memcpy(Dest+Y*Side,Data.Pixels.GetData()+(Base.Y+Y)*Grid+Base.X,Side*sizeof(FColor));
            }
            else
            {
                auto Coord=[Size](int32 P)
                {
                    return Size==1?Side/2:(P*Quads+(Size-1)/2)/(Size-1);
                };
                for(int32 Y=0;Y<Size;++Y)
                for(int32 X=0;X<Size;++X)Dest[Y*Size+X]=Data.Pixels[(Base.Y+Coord(Y))*Grid+Base.X+Coord(X)];
            }
            if(Reuse)
            {
                auto* Region=new FUpdateTextureRegion2D(0,0,0,0,Size,Size);
                Map->UpdateTextureRegions(Level,1,Region,Size*sizeof(FColor),sizeof(FColor),
                    reinterpret_cast<uint8*>(Dest),[](uint8* Src,const FUpdateTextureRegion2D* Rect)
                    {FMemory::Free(Src);delete Rect;});
            }
            else Map->GetPlatformData()->Mips.Last().BulkData.Unlock();
        }
        if(!Reuse)
        {
            Map->UpdateResource();
            C->SetHeightmap(Map);
            C->HeightmapScaleBias=FVector4(1./Side,1./Side,0.,0.);
        }
        // The editable mesh at the edge of the active cells uses the full
        // grid. Keep those boundaries coincident even at the widest zoom.
        C->ForcedLOD=0;
        C->CachedLocalBox=FBox(FVector(0.,0.,(Low-32768)/128.-1.),
                               FVector(Quads,Quads,(High-32768)/128.+1.));
        C->UpdateBounds();
        C->MarkRenderStateDirty();
        return true;
    }
}

void FGrid::Prepare(const FCountyFrame& Frame)
{
    if(!Frame.NaturalView || (Frame.Grid!=169 && Frame.Grid!=505) || Frame.Span<=0 ||
        Frame.Heights.Num()!=Frame.Grid*Frame.Grid)return;
    Hash=FCrc::MemCrc32(Frame.Heights.GetData(),Frame.Heights.Num()*sizeof(float));
    Spacing=Frame.Span*100./504.;
    double Low=DBL_MAX,High=-DBL_MAX;
    for(float H:Frame.Heights)
    {
        if(!FMath::IsFinite(H))return;
        Low=FMath::Min(Low,double(H));
        High=FMath::Max(High,double(H));
    }
    OriginZ=(High+Low)*50.;
    Unit=FMath::Max(.1,(High-Low)*100./62000.);
    Samples.SetNumUninitialized(505*505);
    // The 3x subdivision must stay on the same planes as the source
    // triangles, including on a saddle where opposite diagonals disagree.
    const int32 N=Frame.Grid,Step=504/(N-1);
    for(int32 Y=0;Y<=504;++Y)
    for(int32 X=0;X<=504;++X)
    {
        const int32 I=FMath::Min(X/Step,N-2),J=FMath::Min(Y/Step,N-2);
        const int32 Index=J*N+I;
        const double A=double(X-I*Step)/Step,B=double(Y-J*Step)/Step;
        const float* P=Frame.Heights.GetData()+Index;
        const double H=TriangleHeight(P,N,A,B);
        Samples[(504-Y)*505+X]=uint16(FMath::Clamp(
            FMath::RoundToInt((H*100.-OriginZ)/Unit)+32768,0,65535));
    }
    // Build normals once across the whole window, including shared borders.
    const FVector Scale(Spacing,Spacing,Unit*128.);
    Pixels.SetNumUninitialized(Grid*Grid);
    for(int32 Y=0;Y<Grid;++Y)
    for(int32 X=0;X<Grid;++X)Pixels[Y*Grid+X]=Texel(Samples,X,Y,Scale);
}

bool Update(ALandscapeStreamingProxy* Proxy,const FGrid& Data)
{
    if(!IsInGameThread() || !Proxy || Data.Samples.Num()!=Grid*Grid || Data.Pixels.Num()!=Grid*Grid ||
       Proxy->LandscapeComponents.Num()!=4)return false;
    const FVector Scale=Proxy->GetActorScale3D();
    if(Scale.ContainsNaN() || Scale.GetMin()<=0.)return false;
    for(const ULandscapeComponent* C:Proxy->LandscapeComponents)
    {
        if(!C || !C->IsRegistered() || C->ComponentSizeQuads!=Quads || C->NumSubsections!=1)return false;
        const FIntPoint Base=C->GetSectionBase();
        if(Base.X<0 || Base.Y<0 || Base.X>Last-Quads || Base.Y>Last-Quads || Base.X%Quads || Base.Y%Quads)return false;
    }
    for(ULandscapeComponent* C:Proxy->LandscapeComponents)
        if(!Fill(C,Data))return false;
    return true;
}
}
