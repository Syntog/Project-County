#include "CountyNativeCollision.h"

#include "LandscapeDataAccess.h"
#include "LandscapeHeightfieldCollisionComponent.h"
#include "LandscapeStreamingProxy.h"
#include "PhysicalMaterials/PhysicalMaterial.h"

bool CountyNativeCollision::Update(ALandscapeStreamingProxy* Proxy,TArrayView<const uint16> Heights)
{
    constexpr int32 Quads=63, Width=Quads+1, Side=8*Quads+1;
    using FCollider=ULandscapeHeightfieldCollisionComponent;
    if(!IsInGameThread() || !IsValid(Proxy) || Heights.Num()!=Side*Side ||
       Proxy->CollisionComponents.Num()!=4 || !Proxy->GetActorEnableCollision())return false;

    // World Partition may still be registering the proxy. Wait until every
    // component is ready before replacing any of its physics shapes.
    for(const FCollider* C:Proxy->CollisionComponents)
    {
        if(!IsValid(C) || !C->IsRegistered() || C->IsAsyncCreatePhysicsStateRunning() ||
           C->IsAsyncDestroyPhysicsStateRunning() || C->CollisionSizeQuads!=Quads ||
           C->SimpleCollisionSizeQuads!=0)return false;
        const FIntPoint Base=C->GetSectionBase();
        if(Base.X<0 || Base.Y<0 || Base.X>Side-Width || Base.Y>Side-Width ||
           Base.X%Quads || Base.Y%Quads)return false;
    }

    uint16 Patch[Width*Width];
    for(FCollider* C:Proxy->CollisionComponents)
    {
        const FIntPoint Base=C->GetSectionBase();
        // Neighbours share their end samples. Each collision shape still
        // needs both edges, so copy 64 samples at a stride of 63 quads.
        for(int32 Y=0;Y<Width;++Y)
            FMemory::Memcpy(Patch+Y*Width,Heights.GetData()+(Base.Y+Y)*Side+Base.X,Width*sizeof(uint16));
        uint16 Low=MAX_uint16,High=0;
        for(const uint16 H:Patch){Low=FMath::Min(Low,H);High=FMath::Max(High,H);}

#if WITH_EDITOR
        // Editor physics regenerates from source data on RecreateCollision.
        C->CollisionHeightData.Lock(LOCK_READ_WRITE);
        FMemory::Memcpy(C->CollisionHeightData.Realloc(Width*Width),Patch,sizeof(Patch));
        C->CollisionHeightData.Unlock();
#else
        // The cooked player strips CollisionHeightData. Build the Chaos
        // heightfield using Landscape's runtime serializer, then let the
        // component retire its previous physics geometry on the solver.
        FCollider::FWriteRuntimeDataParams Params;
        Params.Heights=MakeArrayView(Patch);
        Params.bProcessRenderIndices=false;
        Params.bProcessVisibilityLayer=false;
        TArray<uint8> Cooked;
        TArray<UPhysicalMaterial*> Materials;
        if(!C->WriteRuntimeData(Params,Cooked,Materials) || Cooked.IsEmpty())return false;
        C->CookedCollisionData=MoveTemp(Cooked);
        C->CookedPhysicalMaterials.Reset();
        for(auto* Material:Materials)C->CookedPhysicalMaterials.Add(Material);
#endif
        C->CachedLocalBox.Min.Z=LandscapeDataAccess::GetLocalHeight(Low)-LANDSCAPE_ZSCALE;
        C->CachedLocalBox.Max.Z=LandscapeDataAccess::GetLocalHeight(High)+LANDSCAPE_ZSCALE;
        C->UpdateBounds();
        C->RecreateCollision();
        if(!C->IsPhysicsStateCreated() || !C->HeightfieldRef.IsValid())return false;
    }
    return true;
}
