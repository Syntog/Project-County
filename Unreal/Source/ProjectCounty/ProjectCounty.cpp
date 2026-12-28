#include "CoreMinimal.h"
#include "GameMapsSettings.h"
#include "Modules/ModuleManager.h"
#if WITH_EDITOR
#include "Engine/Texture.h"
#endif

class FProjectCountyModule : public FDefaultGameModuleImpl
{
public:
    void StartupModule() override
    {
        FDefaultGameModuleImpl::StartupModule();
#if WITH_EDITOR
        // A single unbounded sample texture cooks to 1.2 GB. Limit only kit
        // textures in the cooker, keeping the editable originals untouched.
        if (IsRunningCookCommandlet())
        {
            FCoreUObjectDelegates::OnAssetLoaded.AddRaw(this, &FProjectCountyModule::LimitLabTextures);
        }
#endif
        // Shipping ignores general map overrides. Only opt into the bundled lab.
        if (FParse::Param(FCommandLine::Get(), TEXT("WorldBLDLab")) && !GIsEditor)
            UGameMapsSettings::SetGameDefaultMap(TEXT("/Game/Lab/WorldBLDLab"));
    }
#if WITH_EDITOR
    void ShutdownModule() override
    {
        FCoreUObjectDelegates::OnAssetLoaded.RemoveAll(this);
        FDefaultGameModuleImpl::ShutdownModule();
    }
private:
    void LimitLabTextures(UObject* Asset)
    {
        auto* Texture = Cast<UTexture>(Asset);
        if (!Texture || (Texture->MaxTextureSize > 0 && Texture->MaxTextureSize <= 1024)) return;
        const FString Path = Texture->GetOutermost()->GetName();
        if (Path.StartsWith(TEXT("/CityBLD/")) || Path.StartsWith(TEXT("/WorldBLD/")) ||
            Path.StartsWith(TEXT("/RoadBLD/")))
        {
            Texture->MaxTextureSize = 1024;
            UE_LOG(LogTemp, Display, TEXT("WorldBLD lab cook limit 1024: %s"), *Path);
        }
    }
#endif
};
IMPLEMENT_PRIMARY_GAME_MODULE(FProjectCountyModule,ProjectCounty,"ProjectCounty");
