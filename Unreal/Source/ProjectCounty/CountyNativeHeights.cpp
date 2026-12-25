#include "CountyNativeHeights.h"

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

    bool Fill(ULandscapeComponent* C,TArrayView<const uint16> Data,const FVector& Scale)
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
        FColor Pixels[Side*Side];
        for(int32 Y=0;Y<Side;++Y)
        for(int32 X=0;X<Side;++X)
        {
            const int32 H=Data[(Base.Y+Y)*Grid+Base.X+X];
            Low=FMath::Min(Low,H);
            High=FMath::Max(High,H);
            Pixels[Y*Side+X]=Texel(Data,Base.X+X,Base.Y+Y,Scale);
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
            if(Level==0)FMemory::Memcpy(Dest,Pixels,Bytes);
            else
            {
                auto Coord=[Size](int32 P)
                {
                    return Size==1?Side/2:(P*Quads+(Size-1)/2)/(Size-1);
                };
                for(int32 Y=0;Y<Size;++Y)
                for(int32 X=0;X<Size;++X)Dest[Y*Size+X]=Pixels[Coord(Y)*Side+Coord(X)];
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

bool Update(ALandscapeStreamingProxy* Proxy,TArrayView<const uint16> Heights)
{
    if(!IsInGameThread() || !Proxy || Heights.Num()!=Grid*Grid || Proxy->LandscapeComponents.Num()!=4)return false;
    const FVector Scale=Proxy->GetActorScale3D();
    if(Scale.ContainsNaN() || Scale.GetMin()<=0.)return false;
    for(const ULandscapeComponent* C:Proxy->LandscapeComponents)
    {
        if(!C || !C->IsRegistered() || C->ComponentSizeQuads!=Quads || C->NumSubsections!=1)return false;
        const FIntPoint Base=C->GetSectionBase();
        if(Base.X<0 || Base.Y<0 || Base.X>Last-Quads || Base.Y>Last-Quads || Base.X%Quads || Base.Y%Quads)return false;
    }
    for(ULandscapeComponent* C:Proxy->LandscapeComponents)
        if(!Fill(C,Heights,Scale))return false;
    return true;
}
}
