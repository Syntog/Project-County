#include "CountyGame.h"
#include "Engine/Texture2D.h"
#include "GameFramework/GameUserSettings.h"
#include "Misc/ConfigCacheIni.h"

namespace
{
    void ApplyGraphics(int32 Index,bool Save)
    {
        // Preserve the window mode and monitor resolution.
        if(auto* Settings=UGameUserSettings::GetGameUserSettings())
        {
            // Unity offers six steps. Keep Low cheaper than Medium within UE's
            // second preset, and reserve the cinematic preset for Ultra.
            static constexpr int32 Levels[]={0,1,1,2,3,4};
            Settings->SetOverallScalabilityLevel(Levels[Index]);
            if(Index==1){Settings->SetShadowQuality(0);Settings->SetFoliageQuality(0);}
            Settings->ApplyNonResolutionSettings();
            if(Save)Settings->SaveSettings();
        }
    }
}

void ACountyHUD::SetQuality(int32 Preset)
{
    GraphicsLevel=FMath::Clamp(Preset,0,5);
    DetailPreset=GraphicsLevel/2;
    ApplyGraphics(GraphicsLevel,!bTest);
    if(!bTest)
    {
        GConfig->SetInt(TEXT("County"),TEXT("GraphicsLevel"),GraphicsLevel,GGameUserSettingsIni);
        GConfig->Flush(false,GGameUserSettingsIni);
    }
    if(bReady)
    {
        Landscape.SetDetail(DetailPreset==0?1024:2048,County);
        bView=true;
    }
}

void ACountyHUD::TitleScreen()
{
    bOver=true;
    if(!bTitleQualityLoaded&&bReady&&!bTest)
    {
        bTitleQualityLoaded=true;
        ApplyGraphics(GraphicsLevel,false);
        Landscape.SetDetail(DetailPreset==0?1024:2048,County);
    }
    const auto White=FLinearColor::White;
    const auto Ink=FLinearColor::FromSRGBColor(FColor(20,23,28));
    const auto Line=FLinearColor::FromSRGBColor(FColor(68,73,80));
    const auto Gold=FLinearColor::FromSRGBColor(FColor(255,190,64));
    Box(0,0,ScreenW,ScreenH,Ink);
    // Match Unity ScaleAndCrop with a centered, aspect-preserving skyline.
    if(const auto* ArtEntry=Art.Find(TEXT("CedarCoastSkyline"));ArtEntry&&ArtEntry->Get())
    {
        const auto* Sky=ArtEntry->Get();
        const float Fill=FMath::Max(ScreenW/Sky->GetSizeX(),ScreenH/Sky->GetSizeY());
        const float Width=Sky->GetSizeX()*Fill,Height=Sky->GetSizeY()*Fill;
        Image(TEXT("CedarCoastSkyline"),(ScreenW-Width)*.5f,(ScreenH-Height)*.5f,Width,Height,White);
    }
    for(int32 I=0;I<128;++I)
    {
        float X=FMath::RoundToFloat(ScreenW*Unit*I/128.f);
        float End=FMath::RoundToFloat(ScreenW*Unit*(I+1)/128.f);
        Box(X/Unit,0,(End-X)/Unit,ScreenH,FLinearColor(.035f,.065f,.08f,.74f*FMath::Pow(1-I/127.f,2.2f)));
    }
    const float Scale=FMath::Clamp(FMath::Min(ScreenW*Unit/1250.f,ScreenH*Unit/700.f),.45f,1.6f)/Unit;
    const float Left=FMath::Clamp(ScreenW*Unit*.067f,20.f,125.f)/Unit;
    const float Top=FMath::Max(12.f/Unit,ScreenH-173*Scale);
    const float Y=Top+91*Scale;
    Image(TEXT("ProjectCountyLogo"),Left-4/Unit,Top+7*Scale,69*Scale,69*Scale,White);
    if(Art.Contains(TEXT("CountyWordmark")))
        Image(TEXT("CountyWordmark"),Left+76*Scale-4/Unit,Top,636*Scale,85*Scale,White);
    else Label(TEXT("PROJECT COUNTY"),Left+76*Scale-4/Unit,Top+7*Scale,65*Scale,White);
    auto Choice=[&](const FString& Caption,float Offset,float Width,bool Selected=false)
    {
        const float X=Left+Offset*Scale,W=Width*Scale,H=43*Scale;
        const bool Hot=Hover(X,Y,W,H)&&!bExitConfirm;
        Box(X,Y,W,H,Hot||Selected?Gold:Line);
        const float Size=FMath::Min(13/Unit,17*Scale);
        const float TW=TextWidth(Caption,Size,true);
        Label(Caption,X+FMath::Max(3*Scale,(W-TW)*.5f),Y+(H-Size)*.5f,Size,Hot||Selected?Ink:White,W-6*Scale,true);
        if(!Hot||!bClick)return false;
        bClick=false;
        return true;
    };
    static const TCHAR* const Levels[]={TEXT("Very Low"),TEXT("Low"),TEXT("Medium"),TEXT("High"),TEXT("Very High"),TEXT("Ultra")};
    if(bQuality)
    {
        constexpr float Step=750.f/7;
        for(int32 I=0;I<6;++I)
            if(Choice(Levels[I],Step*I,Step-5,I==GraphicsLevel))
            {
                SetQuality(I);
                bQuality=false;
            }
        if(Choice(TEXT("Back"),6*Step,Step-5))bQuality=false;
        return;
    }
    auto Launch=[&](const TCHAR* Kind)
    {
        if(!Link.Ready()||Link.Pending==TEXT("new")||Link.Pending==TEXT("load"))return;
        Action(TEXT("new"),Kind);
        if(Queue.IsEmpty()||Queue.Last().Action!=TEXT("new"))return;
        bTitle=bBackToTitle=false;
        Speed=1;TicksDue=0;
    };
    if(Choice(TEXT("New world"),0,180,true))
    {
        bTitle=false;bBackToTitle=true;PauseModal();Setup.Open(true);
    }
    if(Choice(TEXT("Cedar Coast"),190,180))Launch(TEXT("classic"));
    if(Choice(TEXT("Load game"),380,180))
    {
        bBackToTitle=true;
        OpenSaves(false);
    }
    if(Choice(FString(TEXT("Graphics  \u00b7  "))+Levels[GraphicsLevel],570,180))bQuality=true;
    if(!Link.Ready() || !bReady)
        Label(Link.Issue.IsEmpty()?TEXT("Preparing Cedar Works..."):Link.Issue,Left,Y+49*Scale,
            14*Scale,Gold,ScreenW-2*Left);
}
