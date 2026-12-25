#include "CountyLab.h"
#include "CountyGame.h"
#include "Dom/JsonObject.h"
#include "GameFramework/PlayerController.h"
#include "HAL/FileManager.h"
#include "HAL/PlatformApplicationMisc.h"
#include "Misc/CommandLine.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"
#include "Serialization/JsonSerializer.h"

namespace
{
    FString PresetPath(int32 Index)
    {
        const bool bTestRun=FParse::Param(FCommandLine::Get(),TEXT("CountyWorkshopTest"));
        return FPaths::Combine(FPaths::ProjectSavedDir(),bTestRun?TEXT("CountyTests/BlockLab"):TEXT("BlockLab"),
            FString::Printf(TEXT("Layout-%02d.json"),Index));
    }
}

FString FCountyLotRule::Encode() const
{
    FString Size=bAuto?TEXT("auto"):FString::Printf(TEXT("%.2f"),Acres*.01);
    FString Data=FString::Printf(TEXT("%d,%s,%d,%.2f,%d,%d,%d"),Seed,*Size,Variation,Aspect*.01,Setback,Spread,Rear);
    for(int32 RoadId:Excluded) Data+=FString::Printf(TEXT(",%d"),RoadId);
    return Data;
}

FString FCountyLotRule::PresetJson() const
{
    // Match Unity's BlockLabFiles.PresetJson v1. Road numbers belong to one
    // world, so only the portable settings go into the numbered files.
    auto Root=MakeShared<FJsonObject>();
    Root->SetStringField(TEXT("format"),TEXT("Project County Block Lab"));
    Root->SetStringField(TEXT("kind"),TEXT("preset"));
    Root->SetNumberField(TEXT("schemaVersion"),1);
    Root->SetStringField(TEXT("savedUtc"),FDateTime::UtcNow().ToIso8601());
    auto Config=MakeShared<FJsonObject>();
    Config->SetNumberField(TEXT("seed"),Seed);
    Config->SetBoolField(TEXT("autoAcres"),bAuto);
    Config->SetNumberField(TEXT("acres"),Acres*.01);
    Config->SetNumberField(TEXT("variation"),Variation*.01);
    Config->SetNumberField(TEXT("aspect"),Aspect*.01);
    Config->SetNumberField(TEXT("setback"),Setback);
    Config->SetNumberField(TEXT("setbackVariation"),Spread*.01);
    Config->SetNumberField(TEXT("rearChance"),Rear*.01);
    Config->SetArrayField(TEXT("excludedRoads"),TArray<TSharedPtr<FJsonValue>>{});
    Root->SetObjectField(TEXT("settings"),Config);
    FString Data;
    return FJsonSerializer::Serialize(Root,TJsonWriterFactory<>::Create(&Data))?Data:FString();
}

bool FCountyLotRule::Save(int32 Index) const
{
    if(Index<1 || Index>8)return false;
    const auto Data=PresetJson();
    if(Data.IsEmpty())return false;
    FString File=PresetPath(Index);
    IFileManager& Files=IFileManager::Get();
    if(!Files.MakeDirectory(*FPaths::GetPath(File),true))return false;
    FString Temp=File+TEXT(".")+FGuid::NewGuid().ToString()+TEXT(".tmp");
    if(FFileHelper::SaveStringToFile(Data,*Temp,FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM) &&
       Files.Move(*File,*Temp,true))return true;
    Files.Delete(*Temp);
    return false;
}

bool FCountyLotRule::Load(int32 Index)
{
    if(Index<1 || Index>8)return false;
    FString File=PresetPath(Index),Data;
    const int64 Bytes=IFileManager::Get().FileSize(*File);
    if(Bytes<=0 || Bytes>65536 || !FFileHelper::LoadFileToString(Data,*File))return false;
    return ReadPreset(Data);
}

bool FCountyLotRule::ReadPreset(const FString& Data)
{
    if(Data.IsEmpty() || Data.Len()>65536)return false;
    TSharedPtr<FJsonObject> Root;
    if(!FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(Data),Root) || !Root.IsValid())return false;
    FString Format,Kind;
    double Version=0;
    const TSharedPtr<FJsonObject>* Config=nullptr;
    if(!Root->TryGetStringField(TEXT("format"),Format) || Format!=TEXT("Project County Block Lab") ||
       !Root->TryGetStringField(TEXT("kind"),Kind) || Kind!=TEXT("preset") ||
       !Root->TryGetNumberField(TEXT("schemaVersion"),Version) || Version!=1 ||
       !Root->TryGetObjectField(TEXT("settings"),Config) || !Config || !Config->IsValid())return false;

    // Validate the entire preset before touching the active preview. Any
    // block-specific IDs in older presets remain local to the original map.
    auto Read=[&](const TCHAR* Key,int32& Target,double Low,double High,int32 Scale)
    {
        double Number=0;
        if(!(*Config)->HasTypedField<EJson::Number>(Key) || !(*Config)->TryGetNumberField(Key,Number) ||
           !FMath::IsFinite(Number) || Number<Low || Number>High)return false;
        Target=FMath::RoundToInt(Number*Scale);
        return true;
    };
    FCountyLotRule Loaded;
    if(!(*Config)->HasTypedField<EJson::Boolean>(TEXT("autoAcres")) ||
       !(*Config)->TryGetBoolField(TEXT("autoAcres"),Loaded.bAuto) ||
       !Read(TEXT("seed"),Loaded.Seed,0,MAX_int32,1) ||
       !Read(TEXT("acres"),Loaded.Acres,.25,40,100) ||
       !Read(TEXT("variation"),Loaded.Variation,0,1,100) ||
       !Read(TEXT("aspect"),Loaded.Aspect,.5,6,100) ||
       !Read(TEXT("setback"),Loaded.Setback,0,400,1) ||
       !Read(TEXT("setbackVariation"),Loaded.Spread,0,1,100) ||
       !Read(TEXT("rearChance"),Loaded.Rear,0,1,100))return false;
    *this=MoveTemp(Loaded);
    return true;
}

void ACountyHUD::LabPick()
{
    if(ToolKind==TEXT("streets"))
    {
        Action(TEXT("block"),TEXT("streets"));
        return;
    }
    if(!Lab.bHasPoint || Lab.Anchor!=Point) Lab.ResetSelection();
    Lab.Anchor=Point;
    Lab.bHasPoint=true;
    // Rapid adjustments only need the newest pending survey. Never reorder
    // other actions or alter an order the host is already processing.
    if(!Queue.IsEmpty() && Queue.Last().Action==TEXT("block") && Queue.Last().Kind==TEXT("custom"))Queue.Pop();
    Action(TEXT("block"),TEXT("custom"),Lab.Active().Acres*.01,Lab.Settings());
}

void ACountyHUD::LabTools()
{
    const FLinearColor Accent(.91f,.56f,.16f,1),TextInk(.97f,.924f,.788f,1),Subtle(.51f,.702f,.652f,1);
    const FLinearColor Track(.055f,.178f,.164f,1),Mint(.18f,.74f,.50f,1);
    FCountyLotRule& Rule=Lab.Current;
    bool bRefresh=false;
    auto PickBlock=[this]()
    {
        if(Overlay==TEXT("streets")){Overlay.Reset(); bView=true;}
        Select(TEXT("block"),TEXT("custom"));
        Message=TEXT("Click inside a closed road block to survey lots.");
    };
    const TCHAR* Tabs[]={TEXT("Lots"),TEXT("Roads"),TEXT("Checks"),TEXT("Files")};
    const float Edges[]={26,81,145,215,275};
    for(int32 I=0;I<4;++I)
    {
        if(Button(Tabs[I],Edges[I],135,Edges[I+1]-Edges[I]-4,28,Lab.Tab==I))
        {
            Lab.Tab=I;
            Lab.bConfirmSave=false;
            if(Lab.bShowPin && I!=2)bRefresh=true;
            if(Overlay==TEXT("streets") && I!=1)
            {
                PickBlock();
                bRefresh=Lab.bHasPoint;
            }
        }
    }
    TArray<FString> Report,Roads,Lines;
    County.Detail.ParseIntoArrayLines(Lines);
    for(const auto& Line:Lines)
    {
        if(Line.StartsWith(TEXT("#")))Roads.Add(Line);
        else Report.Add(Line);
    }
    bool bStreets=Lab.Tab==1 && Overlay==TEXT("streets");
    bool bReadyPlan=Lab.bHasPoint && !bStreets && Report.Num()>=10 && Report[0].Contains(TEXT(" lots"));
    Box(26,169,245,39,FLinearColor(.009f,.036f,.043f,1));
    if(bStreets)
    {
        Label(TEXT("STREET PLANS"),34,171,14,Accent);
        Label(TEXT("Click a route to inspect its purpose."),34,189,12,TextInk,230);
    }
    else if(bReadyPlan)
    {
        Label((Lab.bShowPin?TEXT("A    "):TEXT("B    "))+Report[0],34,171,15,Accent,229);
        Label(Report[1],34,189,13,TextInk,229);
    }
    else
    {
        Label(TEXT("PARCEL PREVIEW"),34,171,14,Accent);
        Label(TEXT("Pick a site enclosed by roads."),34,189,13,TextInk);
    }

    if(Lab.Tab==0)
    {
        // Clicking the scale makes large changes. The buttons make precise ones.
        auto Adjust=[&](float Y,const TCHAR* Caption,int32& Value,int32 Low,int32 High,int32 Step,const FString& Reading)
        {
            Label(Caption,26,Y,13,TextInk,102);
            Label(Reading,131,Y,13,Accent,71);
            int32 Next=Value;
            if(Button(TEXT("-"),207,Y,30,26)) Next-=Step;
            if(Button(TEXT("+"),241,Y,30,26)) Next+=Step;
            const float Ratio=float(Value-Low)/(High-Low);
            Box(26,Y+20,172,4,Track);
            Box(26,Y+20,172*Ratio,4,Mint);
            Box(26+168*Ratio,Y+18,4,8,TextInk);
            if(Hover(26,Y+15,172,14) && bClick)
            {
                bClick=false;
                Next=Low+Step*FMath::RoundToInt((Mouse.X-26)/172*(High-Low)/Step);
            }
            Next=FMath::Clamp(Next,Low,High);
            if(Next!=Value){Value=Next; bRefresh=true;}
        };
        if(Button(Rule.bAuto?TEXT("Auto acres"):TEXT("Fixed acres"),26,215,111,26,Rule.bAuto))
        {
            Rule.bAuto=!Rule.bAuto;
            bRefresh=true;
        }
        if(Button(FString::Printf(TEXT("Seed   %d  +"),Rule.Seed),141,215,130,26))
        {
            Rule.Seed=Rule.Seed==MAX_int32?0:Rule.Seed+1;
            bRefresh=true;
        }
        Adjust(249,Rule.bAuto?TEXT("Fallback"):TEXT("Lot size"),Rule.Acres,25,4000,25,FString::Printf(TEXT("%.2f ac"),Rule.Acres*.01));
        Adjust(283,TEXT("Size variation"),Rule.Variation,0,100,5,FString::Printf(TEXT("%d%%"),Rule.Variation));
        Adjust(317,TEXT("Depth / width"),Rule.Aspect,50,600,5,FString::Printf(TEXT("%.2f"),Rule.Aspect*.01));
        Adjust(351,TEXT("Setback"),Rule.Setback,0,400,5,FString::Printf(TEXT("%d ft"),Rule.Setback));
        Adjust(385,TEXT("Setback range"),Rule.Spread,0,100,5,FString::Printf(TEXT("%d%%"),Rule.Spread));
        Adjust(419,TEXT("Rear lots"),Rule.Rear,0,100,5,FString::Printf(TEXT("%d%%"),Rule.Rear));
    }
    else if(Lab.Tab==1)
    {
        if(Button(TEXT("Frontage"),26,215,112,27,!bStreets) && bStreets)
        {
            PickBlock();
            bRefresh=Lab.bHasPoint;
        }
        if(Button(TEXT("Street plans"),142,215,129,27,bStreets) && !bStreets)
        {
            Overlay=TEXT("streets");
            Select(TEXT("block"),TEXT("streets"));
            Action(TEXT("clearblock"));
            bView=true;
        }
        if(bStreets)
        {
            const int32 Colors[]={0x66e5ac,0x336e93,0xf5735d,0xe9a94e,0xd6d6ab};
            const TCHAR* Roles[]={TEXT("Next candidate"),TEXT("Reserved right of way"),TEXT("Arterial"),TEXT("Collector"),TEXT("Local street")};
            for(int32 I=0;I<5;++I)
            {
                Box(28,255+21*I,25,6,FLinearColor::FromSRGBColor(FColor(Colors[I]>>16,(Colors[I]>>8)&255,Colors[I]&255)));
                Label(Roles[I],63,251+21*I,14,TextInk);
            }
            if(Span>25000) Paragraph(TEXT("Zoom in to a span of 25 km or less to see street plans."),26,363,245,4);
            else Paragraph(County.Detail.IsEmpty()?TEXT("Proposals appear as towns grow. Click a planned or existing street to inspect it."):County.Detail,26,363,245,7);
            if(Button(TEXT("Return to parcel preview"),26,510,245,30)){PickBlock(); bRefresh=Lab.bHasPoint;}
            if(!bRefresh)return;
        }
        else if(Roads.IsEmpty() || !bReadyPlan)
        {
            Paragraph(TEXT("Choose a block on the map. Its eligible streets will appear here. Switch off a street to prevent new driveways on that frontage."),26,258,245,7);
        }
        else
        {
            Label(TEXT("Highlighted roads allow access"),26,250,13,Subtle);
            Lab.RoadPage=FMath::Clamp(Lab.RoadPage,0,(Roads.Num()-1)/5);
            for(int32 I=0;I<5;++I)
            {
                int32 N=Lab.RoadPage*5+I;
                if(!Roads.IsValidIndex(N))break;
                TArray<FString> Parts;
                Roads[N].ParseIntoArray(Parts,TEXT("|"));
                if(Parts.Num()!=4)continue;
                int32 Id=FCString::Atoi(*Parts[0].Mid(1));
                bool bBlocked=Rule.Excluded.Contains(Id);
                float Y=270+29*I;
                if(Button(Parts[0]+TEXT("   ")+Parts[1],26,Y,245,25,!bBlocked))
                {
                    if(bBlocked)Rule.Excluded.Remove(Id);
                    else if(Rule.Excluded.Num()<96)Rule.Excluded.Add(Id);
                    else {Message=TEXT("At most 96 roads can be excluded.");continue;}
                    bRefresh=true;
                }
                if(Hover(26,Y,245,25))
                {
                    FVector2D Pixel;
                    FVector2D Mid(FCString::Atod(*Parts[2]),FCString::Atod(*Parts[3]));
                    if(GetOwningPlayerController()->ProjectWorldLocationToScreen(GamePosition(Mid,1),Pixel))
                    {
                        Pixel/=Unit;
                        if(Pixel.X>303 && Pixel.Y>96)
                        {
                            Box(Pixel.X-25,Pixel.Y-12,50,24,Track);
                            Label(Parts[0],Pixel.X-20,Pixel.Y-7,14,TextInk,42);
                        }
                    }
                }
            }
            if(Button(TEXT("<"),26,419,33,25))Lab.RoadPage=FMath::Max(0,Lab.RoadPage-1);
            Label(FString::Printf(TEXT("%d / %d"),Lab.RoadPage+1,(Roads.Num()+4)/5),71,424,13,TextInk);
            if(Button(TEXT(">"),125,419,33,25))Lab.RoadPage=FMath::Min((Roads.Num()-1)/5,Lab.RoadPage+1);
            if(Button(TEXT("Allow all"),162,419,109,25)){Rule.Excluded.Reset(); bRefresh=true;}
        }
    }
    else if(Lab.Tab==2)
    {
        if(bReadyPlan)
        {
            for(int32 I=2;I<10;++I)
            {
                if(I%2==0)Box(26,214+23*(I-2),245,23,Track);
                Label(Report[I],32,218+23*(I-2),13,I==7?Accent:TextInk,233);
            }
            Paragraph(Report.IsValidIndex(10)?Report[10]:TEXT("Green marks reachable land. Red marks isolated land or a lot with a failed check."),26,405,245,3,12);
        }
        else Paragraph(TEXT("Pick a closed block to check lot sizes, available land, driveways and overlaps. The preview leaves ownership and construction unchanged."),26,224,245,7);
    }
    else
    {
        Label(TEXT("STARTING LAYOUTS"),26,218,13,Subtle);
        const TCHAR* Types[]={TEXT("Automatic"),TEXT("Compact"),TEXT("Suburban"),TEXT("Estate")};
        for(int32 I=0;I<4;++I)
        {
            if(!Button(Types[I],26+125*(I%2),240+32*(I/2),120,28))continue;
            Rule=FCountyLotRule{};
            Rule.bAuto=I==0;
            if(I==1){Rule.Acres=40; Rule.Setback=15; Rule.Variation=15; Rule.Rear=7;}
            if(I==2){Rule.Acres=150; Rule.Setback=35; Rule.Variation=22;}
            if(I==3){Rule.Acres=600; Rule.Setback=90; Rule.Variation=30; Rule.Rear=25;}
            bRefresh=true;
        }
        Label(TEXT("MY LAYOUTS"),26,313,13,Subtle);
        if(Button(TEXT("<"),26,336,34,28)){Lab.Preset=Lab.Preset==1?8:Lab.Preset-1; Lab.bConfirmSave=false;}
        if(Button(TEXT(">"),237,336,34,28)){Lab.Preset=Lab.Preset%8+1; Lab.bConfirmSave=false;}
        bool bExists=IFileManager::Get().FileExists(*PresetPath(Lab.Preset));
        Label(FString::Printf(TEXT("Slot %d    /    %s"),Lab.Preset,bExists?TEXT("saved"):TEXT("empty")),79,342,14,TextInk);
        if(Button(Lab.bConfirmSave?TEXT("Replace?"):TEXT("Save"),26,370,120,28,Lab.bConfirmSave))
        {
            if(bExists && !Lab.bConfirmSave)Lab.bConfirmSave=true;
            else
            {
                Lab.bConfirmSave=false;
                bFail=bTest || !Rule.Save(Lab.Preset);
                Message=bFail?TEXT("Could not save this layout."):TEXT("Layout saved.");
            }
        }
        if(Button(TEXT("Load"),151,370,120,28))
        {
            Lab.bConfirmSave=false;
            bRefresh=Rule.Load(Lab.Preset);
            if(!bRefresh){Message=TEXT("Layout missing or invalid. Settings unchanged.");bFail=true;}
        }
        if(Button(TEXT("Copy JSON"),26,404,120,28))
        {
            const FString Data=Rule.PresetJson();
            if(!Data.IsEmpty())FPlatformApplicationMisc::ClipboardCopy(*Data);
            bFail=Data.IsEmpty();
            Message=bFail?TEXT("Cannot export this layout."):TEXT("Layout copied. Road exclusions stay with this block.");
        }
        if(Button(TEXT("Paste JSON"),151,404,120,28))
        {
            FString Data;
            FPlatformApplicationMisc::ClipboardPaste(Data);
            bRefresh=Rule.ReadPreset(Data);
            bFail=!bRefresh;
            Message=bFail?TEXT("Invalid preset. Settings unchanged."):TEXT("Layout imported. Road exclusions reset.");
        }
    }

    Label(Lab.bHasPin?TEXT("A   /   ")+Lab.PinSummary:TEXT("Pin A to compare a second layout."),26,454,13,Subtle,245);
    if(Button(Lab.bHasPin?TEXT("Re-pin A"):TEXT("Pin A"),26,476,103,27))
    {
        if(bReadyPlan && !Lab.bShowPin && Link.Pending!=TEXT("block") &&
           !Queue.ContainsByPredicate([](const FCountyOrder& Order){return Order.Action==TEXT("block");}))
        {
            Lab.Pinned=Rule;
            Lab.PinSummary=Report[0];
            Lab.bHasPin=true;
        }
        else Message=TEXT("Preview layout B first, then pin it as A.");
    }
    if(Button(TEXT("A"),133,476,66,27,Lab.bShowPin))
    {
        if(Lab.bHasPin)
        {
            Lab.bShowPin=true;
            Lab.Tab=2;
            PickBlock();
            TGuardValue<FVector2D> UseAnchor(Point,Lab.Anchor);
            LabPick();
        }
        else Message=TEXT("Pin a layout before comparing.");
    }
    if(Button(TEXT("B"),203,476,68,27,!Lab.bShowPin))bRefresh=true;
    if(Button(TEXT("Choose block"),26,510,142,30))PickBlock();
    if(Button(TEXT("Clear"),172,510,99,30))
    {
        Lab.ResetSelection();
        PickBlock();
        Action(TEXT("clearblock"));
    }
    if(bRefresh)
    {
        Lab.bShowPin=false;
        Lab.bConfirmSave=false;
        PickBlock();
        if(Lab.bHasPoint)
        {
            TGuardValue<FVector2D> UseAnchor(Point,Lab.Anchor);
            LabPick();
        }
    }
}
