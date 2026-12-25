#pragma once
#include "CoreMinimal.h"
#include "Commandlets/Commandlet.h"
#include "CountyLandscapeImport.generated.h"

// Imported tiles are standalone editor inspection maps. The game never loads them.
UCLASS()
class UCountyLandscapeImportCommandlet : public UCommandlet
{
    GENERATED_BODY()
public:
    UCountyLandscapeImportCommandlet();
    virtual int32 Main(const FString& Params) override;
};
