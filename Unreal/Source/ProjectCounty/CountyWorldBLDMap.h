#pragma once

#include "CoreMinimal.h"
#include "Commandlets/Commandlet.h"
#include "CountyWorldBLDMap.generated.h"

// Run in UnrealEditor-Cmd with -run=CountyWorldBLDMap to author the lab once.
UCLASS()
class UCountyWorldBLDMapCommandlet : public UCommandlet
{
    GENERATED_BODY()
public:
    UCountyWorldBLDMapCommandlet();
    virtual int32 Main(const FString& Params) override;
};
