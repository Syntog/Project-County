#pragma once

#include "CoreMinimal.h"
#include "GameFramework/GameModeBase.h"
#include "GameFramework/HUD.h"
#include "CountyWorldBLDProbe.generated.h"

class FJsonObject;
class UTexture2D;

UCLASS()
class ACountyWorldBLDLabHUD : public AHUD
{
    GENERATED_BODY()
public:
    virtual void DrawHUD() override;
    void SelectLabView(int32 View);
    void ShowReadings(const FJsonObject& Checks, const FJsonObject& Observations);

private:
    UPROPERTY(Transient)
    TObjectPtr<UTexture2D> Readings;
};

// Only the WorldBLDLab level uses this mode. It never starts the county host.
UCLASS()
class ACountyWorldBLDProbeMode : public AGameModeBase
{
    GENERATED_BODY()
public:
    ACountyWorldBLDProbeMode();
    virtual void StartPlay() override;
};
