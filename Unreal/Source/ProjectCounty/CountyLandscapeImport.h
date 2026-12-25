#pragma once
#include "CoreMinimal.h"
#include "Commandlets/Commandlet.h"
#include "CountyLandscapeImport.generated.h"

// -CountySource imports a standalone inspection map. Add -CountyShipping to
// generate the playable, World Partition enabled AlpinePass map instead.
UCLASS()
class UCountyLandscapeImportCommandlet : public UCommandlet
{
    GENERATED_BODY()
public:
    UCountyLandscapeImportCommandlet();
    virtual int32 Main(const FString& Params) override;
};
