#pragma once
#include "CoreMinimal.h"
#include "Commandlets/Commandlet.h"
#include "Surface.generated.h"

UCLASS()
class UCountySurfaceCommandlet : public UCommandlet
{
    GENERATED_BODY()
public:
    UCountySurfaceCommandlet();
    virtual int32 Main(const FString& Params) override;
};
