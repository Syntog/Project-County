#include "CountyLab.h"
#include "CountyGame.h"
#include "Dom/JsonObject.h"
#include "GameFramework/PlayerController.h"
#include "HAL/FileManager.h"
#include "HAL/PlatformProcess.h"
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

    FString LabFolder()
    {
        return FPaths::ConvertRelativePathToFull(FPaths::GetPath(PresetPath(1)));
    }

    bool WriteLabFile(const FString& Prefix,const FString& UserName,const FString& Data)
    {
        if(Data.IsEmpty()||Data.Len()>32*1024*1024)return false;
        FString Base=UserName.TrimStartAndEnd();
        if(Base.IsEmpty())Base=FDateTime::Now().ToString(TEXT("%Y-%m-%d %H-%M-%S"));
        if(Base.Len()>40||FPaths::MakeValidFileName(Base)!=Base)return false;
        const FString Folder=LabFolder();
        auto& Files=IFileManager::Get();
        if(!Files.MakeDirectory(*Folder,true))return false;
        const FString Temp=Folder/(FGuid::NewGuid().ToString()+TEXT(".tmp"));
        if(!FFileHelper::SaveStringToFile(Data,*Temp,FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM))
        {
            Files.Delete(*Temp);
            return false;
        }
        for(int32 I=1;I<=999;++I)
        {
            FString Suffix=I==1?FString():FString::Printf(TEXT(" (%d)"),I);
            const FString Path=Folder/(Prefix+TEXT(" - ")+Base+Suffix+TEXT(".json"));
            if(Files.FileExists(*Path))continue;
            if(Files.Move(*Path,*Temp,false))return true;
            break;
        }
        Files.Delete(*Temp);
        return false;
    }
}

void FCountyLab::ListFiles()
{
    Files.Reset();
    FilePage=0;
    auto& Manager=IFileManager::Get();
    const FString Folder=LabFolder();
    Manager.FindFiles(Files,*(Folder/TEXT("*.json")),true,false);
    Files.Sort([&](const FString& A,const FString& B)
    {
        return Manager.GetTimeStamp(*(Folder/A))>Manager.GetTimeStamp(*(Folder/B));
    });
}

bool FCountyLab::SaveReport(const FString& Data)
{
    if(!WriteLabFile(TEXT("Report"),ReportName,Data))return false;
    ListFiles();
    return true;
}

void FCountyLab::ReadDetail(const FString& Data)
{
    if(Detail==Data)return;
    Detail=Data;
    Report.Reset();Metrics.Reset();Sites.Reset();Roads.Reset();Paths.Reset();
    TArray<FString> Lines;
    Data.ParseIntoArrayLines(Lines);
    for(const FString& Entry:Lines)
    {
        if(Entry.StartsWith(TEXT("#")))Roads.Add(Entry);
        else if(Entry.StartsWith(TEXT("@")))Entry.Mid(1).ParseIntoArray(Metrics,TEXT("|"),false);
        else if(Entry.StartsWith(TEXT("~")))
        {
            TArray<FString> Fields;
            Entry.Mid(1).ParseIntoArray(Fields,TEXT("|"),false);
            if(Fields.Num()<5)continue;
            auto& Ring=Paths.AddDefaulted_GetRef();
            Ring.Id=FCString::Atoi(*Fields[0]);
            for(int32 I=1;I+1<Fields.Num();I+=2)
                Ring.Points.Emplace(FCString::Atod(*Fields[I]),FCString::Atod(*Fields[I+1]));
        }
        else if(Entry.StartsWith(TEXT("^")))
        {
            TArray<FString> Fields;
            Entry.Mid(1).ParseIntoArray(Fields,TEXT("|"),false);
            if(Fields.Num()!=8)continue;
            Sites.Add(FCountyLabSite{FVector2D(FCString::Atod(*Fields[0]),FCString::Atod(*Fields[1])),
                FVector2D(FCString::Atod(*Fields[2]),FCString::Atod(*Fields[3])),FCString::Atod(*Fields[4]),
                FCString::Atoi(*Fields[5]),Fields[6]==TEXT("1"),Fields[7]==TEXT("1")});
        }
        else Report.Add(Entry);
    }
}

FString FCountyLotRule::Encode() const
{
    FString Size=bAuto?TEXT("auto"):FString::Printf(TEXT("%.2f"),Acres*.01);
    FString Data=FString::Printf(TEXT("%d,%s,%d,%.2f,%d,%d,%d"),Seed,*Size,Variation,Aspect*.01,Setback,Spread,Rear);
    for(int32 RoadId:Excluded) Data+=FString::Printf(TEXT(",%d"),RoadId);
    return Data;
}

FString FCountyLotRule::PresetJson(const FString& BlockKey) const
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
    TArray<TSharedPtr<FJsonValue>> Ids;
    if(!BlockKey.IsEmpty())
    {
        Root->SetStringField(TEXT("blockKey"),BlockKey);
        for(int32 Id:Excluded)Ids.Add(MakeShared<FJsonValueNumber>(Id));
    }
    Config->SetArrayField(TEXT("excludedRoads"),Ids);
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

bool FCountyLotRule::ReadPreset(const FString& Data,const FString& BlockKey)
{
    if(Data.IsEmpty() || Data.Len()>32*1024*1024)return false;
    TSharedPtr<FJsonObject> Root;
    if(!FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(Data),Root) || !Root.IsValid())return false;
    FString Format,Kind;
    double Version=0;
    const TSharedPtr<FJsonObject>* Config=nullptr;
    if(!Root->TryGetStringField(TEXT("format"),Format) || Format!=TEXT("Project County Block Lab") ||
       !Root->TryGetStringField(TEXT("kind"),Kind) || (Kind!=TEXT("preset") && Kind!=TEXT("report")) ||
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
    FString Key;
    Root->TryGetStringField(TEXT("blockKey"),Key);
    if(Kind==TEXT("report") && Key.Len()!=8)return false;
    if(!BlockKey.IsEmpty() && BlockKey==Key)
    {
        const TArray<TSharedPtr<FJsonValue>>* Ids=nullptr;
        if((*Config)->TryGetArrayField(TEXT("excludedRoads"),Ids))
        {
            if(Ids->Num()>96)return false;
            for(const auto& Id:*Ids)
            {
                int32 V=0;
                if(!Id.IsValid() || !Id->TryGetNumber(V) || V<1)return false;
                Loaded.Excluded.AddUnique(V);
            }
        }
    }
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
    if(!Queue.IsEmpty() && Queue.Last().Action==TEXT("block"))Queue.Last().Continuation=Lab.View;
}

void ACountyHUD::LabTools()
{
    const auto RGB=[](uint8 R,uint8 G,uint8 B){return FLinearColor::FromSRGBColor(FColor(R,G,B));};
    const auto Surface=RGB(28,31,36),Well=RGB(38,42,49),Hot=RGB(57,62,72),Border=RGB(68,73,80);
    const auto Paper=RGB(242,243,245),Muted=RGB(185,194,204),Accent=RGB(255,190,64);
    const auto Good=RGB(84,255,156),Planned=RGB(89,189,255),Gold=RGB(255,212,79),Isolated=RGB(255,146,102),Bad=RGB(255,74,74);
    const float X=ScreenW-372,Y=56,W=340,H=FMath::Min(698.f,ScreenH-72),Bottom=Y+H;
    const float Top=Y+172,LegendY=ScreenH-54,LegendW=X-48;
    auto* PC=GetOwningPlayerController();
    Lab.ReadDetail(County.Detail);
    const bool Streets=Overlay==TEXT("streets");
    const bool Ready=Lab.bHasPoint && !Streets && Lab.Metrics.Num()==17;
    const bool Busy=Link.Pending==TEXT("block") || Queue.ContainsByPredicate([](const FCountyOrder& O){return O.Action==TEXT("block");});
    const bool Locked=Lab.bShowPin;
    const FString Key=Ready?Lab.Metrics[0]:FString();
    auto Metric=[&](int32 Index){return Ready?FCString::Atod(*Lab.Metrics[Index]):0.;};
    const double Full=FMath::Max(.0001,Metric(1));
    const int32 Count=int32(Metric(2));
    bool Refresh=false;
    auto Notify=[this](FString Text,bool Failed=false)
    {
        Message=MoveTemp(Text);bFail=Failed;ShowUntil=Elapsed+4;
    };
    auto PickBlock=[this]()
    {
        if(!Overlay.IsEmpty()){Overlay.Reset(); bView=true;}
        if(Tool!=TEXT("block") || ToolKind!=TEXT("custom"))Select(TEXT("block"),TEXT("custom"));
    };
    auto RightText=[this](const FString& Text,float End,float Row,float Size,FLinearColor Tint,float Max=135.f,bool Bold=true)
    {
        Label(Text,End-FMath::Min(Max,TextWidth(Text,Size,Bold)),Row,Size,Tint,Max,Bold);
    };
    auto LabButton=[&](const FString& Text,float Left,float Row,float Width,float Height,bool Active=false,bool Enabled=true,FString Pic=FString())
    {
        if(Enabled)return Segment(Text,Pic,Left,Row,Width,Height,Active);
        Box(Left,Row,Width,Height,Well);
        Label(Text,Left+FMath::Max(3.f,(Width-TextWidth(Text,13))*.5f),Row+(Height-13)*.5f,13,Muted,Width-5);
        Box(Left,Row,Width,Height,FLinearColor(.01f,.012f,.016f,.36f));
        return false;
    };
    auto Paginate=[&](float Left,float Row,int32& Index,int32 Total)
    {
        if(Total<=1)return;
        if(LabButton(TEXT("Prev"),Left,Row,61,31,false,Index>0))--Index;
        if(LabButton(TEXT("Next"),Left+145,Row,61,31,false,Index+1<Total))++Index;
        const FString PageText=FString::Printf(TEXT("%d / %d"),Index+1,Total);
        Label(PageText,Left+103-TextWidth(PageText,13)*.5f,Row+9,13,Muted,84);
    };

    // Draw the vectors before the interface, so lines never cross the panel.
    FString HoverSite;
    if(Ready)
    {
        int32 HotRoad=0;
        const int32 VisibleRows=FMath::Max(1,FMath::FloorToInt((Bottom-146-Top-93)/36));
        if(Lab.Tab==1 && Hover(X,Top+93,W,VisibleRows*36))
        {
            const int32 N=Lab.RoadPage*VisibleRows+int32((Mouse.Y-Top-93)/36);
            if(Lab.Roads.IsValidIndex(N))HotRoad=FCString::Atoi(*Lab.Roads[N].Mid(1));
        }
        int32 HotSite=INDEX_NONE;
        for(const auto& Path:Lab.Paths)
        {
            const bool Road=Path.Id>0;
            if(Road && Lab.Tab!=1)continue;
            const int32 Index=-Path.Id-1;
            if(!Road && !Lab.Sites.IsValidIndex(Index))continue;
            bool Inside=false;
            if(!Road && bMapHit && Mouse.X<X-16 && Mouse.Y>40 && Mouse.Y<LegendY)
            {
                FVector2D A=Path.Points.Last();
                for(const auto& B:Path.Points)
                {
                    if((A.Y>Point.Y)!=(B.Y>Point.Y) && Point.X<A.X+(B.X-A.X)*(Point.Y-A.Y)/(B.Y-A.Y))Inside=!Inside;
                    A=B;
                }
            }
            if(Inside)HotSite=Index;
            if(!Inside && !Road && Lab.View==2)continue;
            const bool Highlight=Road?HotRoad==Path.Id:Inside;
            const FLinearColor Tint=Highlight?Paper:Road?(Lab.Active().Excluded.Contains(Path.Id)?Bad:Good):
                Lab.Sites[Index].bConnected?RGB(209,240,252):Bad;
            const float Thickness=Road?(Highlight?6.f:3.f):(Highlight?2.6f:1.2f);
            FVector2D Prev=FVector2D::ZeroVector;
            bool HavePrev=false;
            for(int32 I=0;I<Path.Points.Num()+(Road?0:1);++I)
            {
                FVector2D Next;
                const bool Visible=PC->ProjectWorldLocationToScreen(GamePosition(Path.Points[I%Path.Points.Num()],1),Next);
                if(HavePrev && Visible)DrawLine(Prev.X,Prev.Y,Next.X,Next.Y,Tint,Thickness*Unit);
                if(Visible)Prev=Next;
                HavePrev=Visible;
            }
        }
        double Distance=17*17;
        for(const auto& Site:Lab.Sites)
        {
            FVector2D Home,Access;
            if(!PC->ProjectWorldLocationToScreen(GamePosition(Site.Home,1),Home))continue;
            const FVector2D P=Home/Unit;
            if(P.X<-100 || P.X>ScreenW+100 || P.Y<-100 || P.Y>ScreenH+100)continue;
            const double D=FVector2D::DistSquared(Mouse,P);
            if(HotSite!=INDEX_NONE?&Site==&Lab.Sites[HotSite]:D<Distance)
            {
                Distance=D;
                HoverSite=FString::Printf(TEXT("%s   \u00b7   %.2f ac"),Site.bProposed?TEXT("Proposed"):TEXT("Existing"),Site.Acres);
                if(Site.Road>0)HoverSite+=FString::Printf(TEXT("   \u00b7   Road #%d"),Site.Road);
                if(Site.bProposed)HoverSite+=FString::Printf(TEXT("   \u00b7   %.0f ft to road"),FVector2D::Distance(Site.Home,Site.Access)/.3048);
            }
            if(!Site.bProposed || Lab.View==2 || !PC->ProjectWorldLocationToScreen(GamePosition(Site.Access,1),Access))continue;
            DrawLine(Home.X,Home.Y,Access.X,Access.Y,Site.bConnected?Paper:Bad,(Lab.View==1?3:1.6f)*Unit);
            if(Lab.View==1)Box(Access.X/Unit-4,Access.Y/Unit-4,8,8,Site.bConnected?Good:Bad);
            const float Radius=Lab.View==1?6.f:4.f;
            Box(P.X-Radius,P.Y-Radius,Radius*2,Radius*2,Surface);
            Box(P.X-Radius*.5f,P.Y-Radius*.5f,Radius,Radius,Paper);
        }
    }
    bOver|=Hover(0,0,ScreenW,40)||Hover(X-16,Y,372,H)||Hover(16,LegendY,LegendW,38);
    if(bClick && Editing==8 && !Hover(X,Top+29,W,33))Editing=0;
    Box(0,0,ScreenW,40,Surface);
    Image(TEXT("stripe"),0,0,16,40,Accent);
    Label(TEXT("DEBUG"),25,13,14,Accent,58,true);Box(88,11,1,18,Border);
    Label(TEXT("BLOCK DEVELOPMENT LAB"),102,12,16,Paper,245,true);
    if(LabButton(TEXT("Choose block"),348,0,130,40))
    {
        PickBlock();Notify(TEXT("Click inside a closed road block to survey lots."));
    }
    if(LabButton(TEXT("Clear"),478,0,84,40))
    {
        Lab.ResetSelection();PickBlock();Action(TEXT("clearblock"));
    }
    const float Start=ScreenW-622;
    const TCHAR* Views[]={TEXT("Lots"),TEXT("Access"),TEXT("Houses")};
    for(int32 I=0;I<3;++I)
    {
        if(LabButton(Views[I],Start+I*88,0,88,40,Lab.View==I) && (Lab.View!=I || Streets))
        {
            Lab.View=I;PickBlock();Refresh=true;
        }
    }
    if(LabButton(TEXT("Fit block"),Start+264,0,110,40,false,true,TEXT("target")))
    {
        if(!Ready)Notify(TEXT("Select a block to fit it in view."));
        else
        {
            Span=FMath::Clamp(Metric(16)*3.8,140.,County.Extent);
            Centre=FVector2D(Metric(14),Metric(15));
            Heading=-90;Tilt=83;bView=true;SetView();
        }
    }
    if(LabButton(TEXT("F9   Capture"),Start+374,0,143,40,false,true,TEXT("save")) && !CapturePhase)
    {
        Note.Reset();bIncludeWorld=false;BeginCapture(false);
    }
    if(LabButton(TEXT("Exit"),Start+517,0,105,40,false,true,TEXT("close"))){ChooseTray(-1);return;}
    Box(0,39,ScreenW,1,Border);
    FrameBox(X-16,Y,372,H);
    Label(Streets?FString(TEXT("Street plans")):Ready?TEXT("Block ")+Key:FString(TEXT("Select a block")),X,Y+12,15,Paper,180,true);
    if(Ready)RightText(FString::Printf(TEXT("%.2f ac"),Full),X+W,Y+12,15,Accent);
    Box(X,Y+37,W,1,Border);
    auto Reading=[&](float Offset,const TCHAR* Caption,const FString& Value,FLinearColor Tint)
    {
        Label(Caption,X+Offset,Y+50,11,Muted,108,true);
        Label(Ready?Value:FString(TEXT("-")),X+Offset,Y+71,19,Tint,108,true);
    };
    Reading(0,TEXT("PROPOSED"),FString::Printf(TEXT("%d lots"),Count),Planned);
    Reading(122,TEXT("COVERED"),FString::Printf(TEXT("%.1f%%"),100*(Metric(3)+Metric(4))/Full),Paper);
    Reading(236,TEXT("UNUSED"),FString::Printf(TEXT("%.2f ac"),Metric(5)+Metric(6)),Gold);
    Box(X,Y+105,W,6,Border);
    const FLinearColor Tints[]={Good,Planned,Gold,Isolated};
    float Used=0;
    for(int32 I=0;I<4;++I)
    {
        const float Portion=FMath::Clamp(float(W*Metric(I+3)/Full),0.f,W-Used);
        if(Portion>0)Box(X+Used,Y+105,Portion,6,Tints[I]);
        Used+=Portion;
    }
    const TCHAR* Tabs[]={TEXT("Layout"),TEXT("Roads"),TEXT("Checks"),TEXT("Files")};
    for(int32 I=0;I<4;++I)
    {
        if(LabButton(Tabs[I],X+I*85,Y+126,85,32,Lab.Tab==I) && Lab.Tab!=I)
        {
            Lab.Tab=I;Lab.Drag=-1;Lab.bConfirmSave=false;
            if(I==3)Lab.ListFiles();
            if(Streets && I!=1){PickBlock();Refresh=true;}
        }
    }

    auto& Rule=Locked?Lab.Pinned:Lab.Current;
    if(Lab.Tab==0)
    {
        Label(TEXT("Acreage target"),X,Top+8,14,Paper,134,true);
        if(LabButton(TEXT("Local phase"),X+140,Top,100,30,Rule.bAuto,!Locked) && !Rule.bAuto){Rule.bAuto=true;Refresh=true;}
        if(LabButton(TEXT("Manual"),X+240,Top,100,30,!Rule.bAuto,!Locked) && Rule.bAuto){Rule.bAuto=false;Refresh=true;}
        Label(Rule.bAuto?TEXT("Use the fallback outside city limits."):TEXT("Aim for this acreage wherever the lot fits."),X,Top+40,13,Muted,W);
        // On shorter screens compress just the row spacing so comparison stays clear.
        const float StepY=FMath::Clamp((H-172-92-136)/6,30.f,36.f);
        auto Slider=[&](int32 ID,const TCHAR* Caption,int32& Value,int32 Low,int32 High,int32 Step,const FString& ReadingText,bool Log=false)
        {
            const float Mid=Top+59+(ID+.5f)*StepY,Left=X+129;
            const bool Over=Hover(Left-5,Mid-11,145,22);
            if(Over && !Locked && bClick){Lab.Drag=ID;bClick=false;}
            if(Lab.Drag==ID)
            {
                bOver=true;
                const float Position=FMath::Clamp(float((Mouse.X-Left)/135.),0.f,1.f);
                const float Raw=Log?Low*FMath::Pow(float(High)/Low,Position):Low+Position*(High-Low);
                const int32 Next=FMath::Clamp(FMath::RoundToInt(Raw/Step)*Step,Low,High);
                if(Value!=Next){Value=Next;Refresh=true;}
                if(!PC->IsInputKeyDown(EKeys::LeftMouseButton))Lab.Drag=-1;
            }
            const float Ratio=Log?FMath::Loge(float(Value)/Low)/FMath::Loge(float(High)/Low):float(Value-Low)/(High-Low);
            Label(Caption,X,Mid-6,13,Locked?Muted:Paper,122);
            Box(Left,Mid-2,135,4,Border);
            Box(Left,Mid-2,Ratio*135,4,Locked?Muted:Accent);
            Box(Left+135*Ratio-5,Mid-8,10,16,Over&&!Locked?Accent:Paper);
            RightText(ReadingText,X+W,Mid-6,13,Accent,73);
        };
        Slider(0,Rule.bAuto?TEXT("Fallback area"):TEXT("Target area"),Rule.Acres,25,4000,25,FString::Printf(TEXT("%.2f ac"),Rule.Acres*.01),true);
        Slider(1,TEXT("Size variation"),Rule.Variation,0,100,1,FString::Printf(TEXT("%d%%"),Rule.Variation));
        Slider(2,TEXT("Depth / width"),Rule.Aspect,50,600,5,FString::Printf(TEXT("%.2fx"),Rule.Aspect*.01));
        Slider(3,TEXT("Setback"),Rule.Setback,0,400,1,FString::Printf(TEXT("%d ft"),Rule.Setback));
        Slider(4,TEXT("Setback variation"),Rule.Spread,0,100,1,FString::Printf(TEXT("%d%%"),Rule.Spread));
        Slider(5,TEXT("Rear lot chance"),Rule.Rear,0,100,1,FString::Printf(TEXT("%d%%"),Rule.Rear));
        const float Rear=Top+59+6*StepY;
        Label(TEXT("Rear lots are tried only where a driveway fits."),X,Rear+4,13,Muted,W);
        Box(X,Rear+30,W,1,Border);
        Label(FString::Printf(TEXT("Seed   %d"),Rule.Seed),X,Rear+49,14,Paper,142,true);
        if(LabButton(TEXT("New seed"),X+146,Rear+40,103,32,false,!Locked))
        {
            Rule.Seed=Rule.Seed==MAX_int32?0:Rule.Seed+1;Refresh=true;
        }
        if(LabButton(TEXT("Reset"),X+257,Rear+40,83,32,false,!Locked)){Rule=FCountyLotRule{};Refresh=true;}
    }
    else if(Lab.Tab==1)
    {
        if(LabButton(TEXT("Frontage"),X,Top,165,30,!Streets) && Streets){PickBlock();Refresh=true;}
        if(LabButton(TEXT("Street plans"),X+174,Top,166,30,Streets,!Locked) && !Streets)
        {
            Overlay=TEXT("streets");Select(TEXT("block"),TEXT("streets"));Action(TEXT("clearblock"));bView=true;
        }
        if(Streets)
        {
            const FLinearColor Colors[]={RGB(102,229,172),RGB(51,110,147),RGB(245,115,93),RGB(233,169,78),RGB(214,214,171)};
            const TCHAR* Roles[]={TEXT("Next candidate"),TEXT("Reserved right of way"),TEXT("Arterial"),TEXT("Collector"),TEXT("Local street")};
            for(int32 I=0;I<5;++I)
            {
                Box(X,Top+54+I*24,25,6,Colors[I]);
                Label(Roles[I],X+36,Top+50+I*24,14,Paper);
            }
            const FString Help=TEXT("Proposals appear as towns grow. Click a planned or existing street to inspect it.");
            Paragraph(Span>25000?FString(TEXT("Zoom in to 25 km or less to see street plans.")):County.Detail.IsEmpty()||!Lab.Metrics.IsEmpty()?Help:County.Detail,X,Top+184,W,7);
            if(LabButton(TEXT("Return to parcel preview"),X,Bottom-140,W,31)){PickBlock();Refresh=true;}
        }
        else
        {
            Label(TEXT("NEW DRIVEWAY ACCESS"),X,Top+42,13,Accent,W,true);
            Label(TEXT("Hover to locate a road. Click to allow or exclude it."),X,Top+66,13,Muted,W);
            const int32 Rows=FMath::Max(1,FMath::FloorToInt((Bottom-146-Top-93)/36));
            const int32 Total=FMath::Max(1,(Lab.Roads.Num()+Rows-1)/Rows);
            Lab.RoadPage=FMath::Clamp(Lab.RoadPage,0,Total-1);
            if(!Ready || Lab.Roads.IsEmpty())
                Label(!Ready?TEXT("Select an enclosed block."):TEXT("No roads can serve new lots here."),X,Top+99,14,Paper,W);
            for(int32 I=0;Ready && I<Rows;++I)
            {
                const int32 N=Lab.RoadPage*Rows+I;
                if(!Lab.Roads.IsValidIndex(N))break;
                TArray<FString> Parts;
                Lab.Roads[N].ParseIntoArray(Parts,TEXT("|"));
                if(Parts.Num()!=4)continue;
                const int32 Id=FCString::Atoi(*Parts[0].Mid(1));
                const bool Blocked=Rule.Excluded.Contains(Id);
                const float Row=Top+93+I*36;
                const bool Over=Hover(X,Row,W,34);
                Box(X,Row,W,34,Over?Hot:Well);
                Box(X+8,Row+9,16,16,Blocked?Border:Good);
                Box(X+10,Row+11,12,12,Well);
                if(!Blocked)Box(X+12,Row+13,8,8,Good);
                Label(Parts[0]+TEXT("    ")+Parts[1],X+36,Row+11,13,Paper,194);
                RightText(Blocked?TEXT("Excluded"):TEXT("Allowed"),X+W-10,Row+11,13,Blocked?Bad:Good,90,false);
                if(!Over)continue;
                if(bClick && !Locked)
                {
                    bClick=false;
                    if(Blocked)Rule.Excluded.Remove(Id);
                    else if(Rule.Excluded.Num()<96)Rule.Excluded.Add(Id);
                    else {Notify(TEXT("At most 96 roads can be excluded."),true);continue;}
                    Refresh=true;
                }
                FVector2D Pixel;
                FVector2D Mid(FCString::Atod(*Parts[2]),FCString::Atod(*Parts[3]));
                if(PC->ProjectWorldLocationToScreen(GamePosition(Mid,1),Pixel))
                {
                    Pixel/=Unit;
                    if(Pixel.X<X-52 && Pixel.Y>56 && Pixel.Y<LegendY-12)
                    {
                        Box(Pixel.X-33,Pixel.Y-13,66,26,Surface);
                        Label(Parts[0],Pixel.X-24,Pixel.Y-7,14,Accent,50,true);
                    }
                }
            }
            if(LabButton(TEXT("Allow all"),X,Bottom-140,111,31,false,Ready&&!Locked)){Rule.Excluded.Reset();Refresh=true;}
            Paginate(X+134,Bottom-140,Lab.RoadPage,Total);
        }
    }
    else if(Lab.Tab==2)
    {
        if(!Ready)Paragraph(bFail?Message:FString(TEXT("Select a block to check the results.")),X,Top,W,4,14);
        else
        {
            float Row=Top;
            const float Pitch=FMath::Min(25.f,(Bottom-92-Top-102)/11);
            auto Group=[&](const TCHAR* Text)
            {
                Label(Text,X,Row+4,13,Accent,W,true);Row+=25;
            };
            auto Result=[&](const TCHAR* Text,int32 Index,FLinearColor Tint)
            {
                Label(Text,X,Row+4,14,Paper,204);
                RightText(Index<=6?FString::Printf(TEXT("%.2f ac"),Metric(Index)):Lab.Metrics[Index],X+W,Row+4,14,Tint);
                Row+=Pitch;
            };
            Group(TEXT("LAND USE"));
            Result(TEXT("Existing homes and farms"),3,Good);
            Result(TEXT("Proposed lots"),4,Planned);
            Result(TEXT("Unused near roads"),5,Gold);
            Result(TEXT("Narrow or isolated"),6,Isolated);
            Result(TEXT("Invalid geometry"),7,Metric(7)>0?Bad:Good);
            Result(TEXT("Missing access"),8,Metric(8)>0?Bad:Good);
            Box(X,Row+6,W,1,Border);Row+=15;
            Group(TEXT("ALL FITTING ATTEMPTS"));
            Result(TEXT("Sites or groups tested"),9,Paper);
            Result(TEXT("Unavailable site"),10,Paper);
            Result(TEXT("Insufficient dimensions"),11,Paper);
            Result(TEXT("Fit or terrain"),12,Paper);
            Result(TEXT("Failed rear group"),13,Paper);
            Label(Lab.Report.IsValidIndex(10)?Lab.Report[10]:FString(TEXT("Attempts include alternate road orders.")),X,Row+4,13,Muted,W);
            if(Lab.Report.IsValidIndex(6) && (Hover(X,Top+24+4*Pitch,W,Pitch) || Metric(7)>0))
                HoverSite=Lab.Report[5]+TEXT("   /   ")+Lab.Report[6];
        }
    }
    else
    {
        auto Import=[&](const FString& Data)
        {
            if(!Lab.Current.ReadPreset(Data,Key)){Notify(TEXT("Invalid preset or report. Settings unchanged."),true);return;}
            Lab.Current.Excluded.RemoveAll([&](int32 Id)
            {
                const FString Prefix=FString::Printf(TEXT("#%d|"),Id);
                return !Lab.Roads.ContainsByPredicate([&](const FString& Road){return Road.StartsWith(Prefix);});
            });
            Lab.Tab=0;Lab.bShowPin=false;Editing=0;Refresh=true;
            Notify(TEXT("Settings loaded. Road choices apply only to the matching block."));
        };
        Label(Locked?TEXT("SAVE OR SHARE   /   A   PINNED"):TEXT("SAVE OR SHARE"),X,Top+4,13,Accent,218,true);
        if(LabButton(Lab.bSlots?TEXT("Files"):TEXT("Slots"),X+246,Top-4,94,27,Lab.bSlots))
        {
            Lab.bSlots=!Lab.bSlots;Lab.bConfirmSave=false;Editing=0;if(!Lab.bSlots)Lab.ListFiles();
        }
        if(!Lab.bSlots)
        {
            Box(X,Top+29,W,33,Editing==8?Accent:Border);Box(X+1,Top+30,W-2,31,Well);
            if(bClick && Hover(X,Top+29,W,33)){Editing=8;bClick=false;}
            const bool Empty=Lab.FileName.IsEmpty() && Editing!=8;
            Label(Empty?FString(TEXT("File name  \u00b7  defaults to date and time")):Lab.FileName+(Editing==8?TEXT("|"):TEXT("")),X+9,Top+38,14,Empty?Muted:Paper,W-16);
            if(LabButton(TEXT("Save preset"),X,Top+71,165,33,false,!bTest,TEXT("save")))
            {
                const bool Saved=WriteLabFile(TEXT("Preset"),Lab.FileName,Rule.PresetJson(Key));
                Notify(Saved?TEXT("Preset saved."):TEXT("Could not save this preset."),!Saved);Lab.ListFiles();
            }
            if(LabButton(TEXT("Export report"),X+174,Top+71,166,33,false,Ready&&!Busy&&!bTest&&Link.Pending!=TEXT("labreport"),TEXT("expand")))
            {
                Lab.ReportName=Lab.FileName;Action(TEXT("labreport"),Key);
            }
            Label(TEXT("Presets save settings. Reports add the block,"),X,Top+114,13,Muted,W);
            Label(TEXT("roads, lot boundaries, homes and checks."),X,Top+134,13,Muted,W);
            Box(X,Top+164,W,1,Border);
            Label(TEXT("IMPORT SETTINGS"),X,Top+182,13,Accent,190,true);
            if(LabButton(TEXT("Refresh"),X+246,Top+175,94,27))Lab.ListFiles();
            Label(TEXT("Click a file to load its settings on this block."),X,Top+212,13,Muted,W);
            const int32 Rows=FMath::Max(1,FMath::FloorToInt((Bottom-107-Top-236)/32));
            const int32 Total=FMath::Max(1,(Lab.Files.Num()+Rows-1)/Rows);
            Lab.FilePage=FMath::Clamp(Lab.FilePage,0,Total-1);
            if(Lab.Files.IsEmpty())Label(TEXT("No JSON files in the Block Lab folder yet."),X,Top+243,13,Paper,W);
            for(int32 I=0;I<Rows;++I)
            {
                const int32 N=Lab.FilePage*Rows+I;
                if(!Lab.Files.IsValidIndex(N))break;
                const float Row=Top+236+I*32;
                const bool Over=Hover(X,Row,W,30);
                Box(X,Row,W,30,Over?Hot:Well);
                Label(FPaths::GetBaseFilename(Lab.Files[N]),X+9,Row+8,13,Paper,W-18);
                if(!Over || !bClick)continue;
                bClick=false;
                const FString Path=LabFolder()/Lab.Files[N];
                FString Data;
                const int64 Bytes=IFileManager::Get().FileSize(*Path);
                if(Bytes<=0 || Bytes>32*1024*1024 || !FFileHelper::LoadFileToString(Data,*Path))
                    Notify(TEXT("Cannot read this file. Choose a JSON file under 32 MB."),true);
                else Import(Data);
            }
            if(LabButton(TEXT("Open folder"),X,Bottom-103,123,31,false,!bTest,TEXT("load")))
            {
                const FString Folder=LabFolder();
                if(IFileManager::Get().MakeDirectory(*Folder,true))FPlatformProcess::ExploreFolder(*Folder);
                else Notify(TEXT("Could not open the Block Lab folder."),true);
            }
            Paginate(X+134,Bottom-103,Lab.FilePage,Total);
        }
        else
        {
            Label(TEXT("STARTING LAYOUTS"),X,Top+48,13,Muted,W,true);
            const TCHAR* Types[]={TEXT("Automatic"),TEXT("Compact"),TEXT("Suburban"),TEXT("Estate")};
            for(int32 I=0;I<4;++I)
            {
                if(!LabButton(Types[I],X+174*(I%2),Top+75+38*(I/2),165,32,false,!Locked))continue;
                Rule=FCountyLotRule{};
                Rule.bAuto=I==0;
                if(I==1){Rule.Acres=40;Rule.Setback=15;Rule.Variation=15;Rule.Rear=7;}
                if(I==2){Rule.Acres=150;Rule.Setback=35;Rule.Variation=22;}
                if(I==3){Rule.Acres=600;Rule.Setback=90;Rule.Variation=30;Rule.Rear=25;}
                Refresh=true;
            }
            Label(TEXT("MY LAYOUTS"),X,Top+179,13,Muted,W,true);
            if(LabButton(TEXT("Prev"),X,Top+208,65,32)){Lab.Preset=Lab.Preset==1?8:Lab.Preset-1;Lab.bConfirmSave=false;}
            if(LabButton(TEXT("Next"),X+275,Top+208,65,32)){Lab.Preset=Lab.Preset%8+1;Lab.bConfirmSave=false;}
            const bool Exists=IFileManager::Get().FileExists(*PresetPath(Lab.Preset));
            Label(FString::Printf(TEXT("Slot %d    /    %s"),Lab.Preset,Exists?TEXT("saved"):TEXT("empty")),X+113,Top+217,14,Paper,145);
            if(LabButton(Lab.bConfirmSave?TEXT("Replace?"):TEXT("Save"),X,Top+248,165,32,Lab.bConfirmSave,!bTest))
            {
                if(Exists && !Lab.bConfirmSave)Lab.bConfirmSave=true;
                else
                {
                    Lab.bConfirmSave=false;
                    bool Saved=Rule.Save(Lab.Preset);
                    Notify(Saved?TEXT("Layout saved."):TEXT("Could not save this layout."),!Saved);
                }
            }
            if(LabButton(TEXT("Load"),X+174,Top+248,166,32,false,Exists))
            {
                Lab.bConfirmSave=false;Refresh=Lab.Current.Load(Lab.Preset);
                if(Refresh){Lab.bShowPin=false;Notify(TEXT("Layout loaded."));}
                else Notify(TEXT("Layout missing or invalid. Settings unchanged."),true);
            }
        }
        Box(X,Bottom-60,W,1,Border);
        if(LabButton(TEXT("Copy preset"),X,Bottom-47,165,31))
        {
            const FString Data=Rule.PresetJson(Key);
            if(!Data.IsEmpty())FPlatformApplicationMisc::ClipboardCopy(*Data);
            Notify(Data.IsEmpty()?TEXT("Cannot export this layout."):TEXT("Copied settings as JSON."),Data.IsEmpty());
        }
        if(LabButton(TEXT("Paste JSON"),X+174,Bottom-47,166,31))
        {
            FString Data;
            FPlatformApplicationMisc::ClipboardPaste(Data);
            Import(Data);
        }
    }

    if(Lab.Tab!=3)
    {
        const float Row=Bottom-80;
        Box(X,Row-12,W,1,Border);
        if(LabButton(Lab.bHasPin?TEXT("Replace A"):TEXT("Pin as A"),X,Row,116,32,false,Ready&&!Locked&&!Busy))
        {
            Lab.Pinned=Rule;Lab.PinLots=Count;Lab.PinAcres=Metric(4);Lab.bHasPin=true;
            Notify(TEXT("A pinned. Change a setting to compare."));
        }
        if(LabButton(TEXT("A   Pinned"),X+126,Row,100,32,Locked,Lab.bHasPin&&!Streets) && !Locked)
        {
            Lab.bShowPin=true;Refresh=true;
        }
        if(LabButton(TEXT("B   Current"),X+226,Row,114,32,!Locked) && Locked)
        {
            Lab.bShowPin=false;Refresh=true;
        }
        FString Summary=TEXT("Pin this result to compare another layout.");
        if(Busy || Refresh)Summary=TEXT("Calculating layout.");
        else if(Locked)Summary=TEXT("A is locked. Select B to edit.");
        else if(Ready && Lab.bHasPin)
            Summary=FString::Printf(TEXT("B vs A     %+d lots     %+.2f planned ac"),Count-Lab.PinLots,Metric(4)-Lab.PinAcres);
        Label(Summary,X+(W-TextWidth(Summary,13))*.5f,Row+45,13,Lab.bHasPin?Accent:Muted,W);
    }
    if(Refresh)
    {
        Lab.bConfirmSave=false;
        PickBlock();
        if(Lab.bHasPoint)
        {
            TGuardValue<FVector2D> UseAnchor(Point,Lab.Anchor);
            LabPick();
        }
    }

    FrameBox(16,LegendY,LegendW,38);
    const FString Session=bLabPaused?TEXT("PREVIEW ONLY    /    PAUSED"):TEXT("PREVIEW ONLY    /    LIVE SESSION");
    RightText(Session,LegendW+2,LegendY+13,12,Accent,226);
    if(Streets)HoverSite=TEXT("Click a route to inspect its purpose.");
    else if(!Ready)HoverSite=Busy?TEXT("Fitting properties."):TEXT("Click inside a road loop to preview its properties.");
    else if(HoverSite.IsEmpty() && Lab.View==2)
        HoverSite=FString::Printf(TEXT("%d preview homes     \u00b7     Terrain unchanged"),Count);
    if(!HoverSite.IsEmpty())Label(HoverSite,30,LegendY+12,14,Paper,LegendW-254,!Ready);
    else
    {
        const TCHAR* Captions[]={TEXT("Proposed"),TEXT("Existing"),TEXT("Unused"),TEXT("Isolated"),TEXT("Invalid")};
        const FLinearColor Keys[]={Planned,Good,Gold,Isolated,Bad};
        for(int32 I=0;I<5;++I)
        {
            Box(30+I*94,LegendY+14,10,10,Keys[I]);
            Label(Captions[I],46+I*94,LegendY+12,13,Paper,77);
        }
    }
    const FString Hint=Elapsed<ShowUntil||bFail?Message:Busy?FString(TEXT("Fitting properties.")):
        Ready&&Lab.Report.IsValidIndex(10)?Lab.Report[10]:FString();
    if(!Hint.IsEmpty())
    {
        const float Width=FMath::Min(LegendW,TextWidth(Hint,14)+30);
        FrameBox(16,LegendY-38,Width,30);
        Label(Hint,29,LegendY-30,14,bFail?Bad:Paper,Width-24);
    }
    HandleMap();
}
