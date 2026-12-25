#include "CountyGame.h"
#include "Camera/CameraActor.h"
#include "Engine/Canvas.h"
#include "Engine/Engine.h"
#include "Engine/Font.h"
#include "Engine/Texture2D.h"
#include "GameFramework/PlayerController.h"
#include "Kismet/KismetSystemLibrary.h"
#include "HAL/PlatformApplicationMisc.h"

namespace CountyStyle
{
    const FLinearColor Ink(.008f,.026f,.037f,.965f);
    const FLinearColor PanelBg(.019f,.052f,.065f,.95f);
    const FLinearColor Control(.035f,.088f,.093f,1);
    const FLinearColor Focus(.055f,.178f,.164f,1);
    const FLinearColor Gold(.91f,.56f,.16f,1);
    const FLinearColor Paper(.97f,.924f,.788f,1);
    const FLinearColor Quiet(.51f,.702f,.652f,1);
    const FLinearColor Alert(1.f,.36f,.22f,1);
    const TCHAR* Tabs[]={TEXT("Survey"),TEXT("Roads"),TEXT("Cities"),TEXT("Terrain"),TEXT("Farms"),TEXT("Council"),TEXT("Saves"),TEXT("New map"),TEXT("Network"),TEXT("Blocks"),TEXT("Tools")};
    const TCHAR* RegionIds[]={TEXT("starter"),TEXT("classic"),TEXT("CO"),TEXT("PL"),TEXT("MT"),TEXT("RH"),TEXT("GL"),TEXT("RV"),TEXT("AR"),TEXT("MX")};
    const TCHAR* Regions[]={TEXT("Cedar Works"),TEXT("Classic"),TEXT("Coastal"),TEXT("Plains"),TEXT("Mountains"),TEXT("Rolling hills"),TEXT("Great Lakes"),TEXT("River valley"),TEXT("Archipelago"),TEXT("Mixed")};
    const TCHAR* Routes[]={TEXT("Interstate"),TEXT("Regional"),TEXT("Arterial"),TEXT("Collector"),TEXT("Gravel"),TEXT("Local street"),TEXT("Narrow lane"),TEXT("County road"),TEXT("Divided")};
    const TCHAR* Styles[]={TEXT("Automatic"),TEXT("Curved"),TEXT("Bridge"),TEXT("Tunnel"),TEXT("Parallel"),TEXT("Custom bend")};
    const TCHAR* Modifiers[]={TEXT(""),TEXT("-curve"),TEXT("-bridge"),TEXT("-tunnel"),TEXT("-parallel"),TEXT("-bend")};
    const TCHAR* Actions[]={TEXT("Claim"),TEXT("Release"),TEXT("Restrict"),TEXT("Allow"),TEXT("Request"),TEXT("Defer"),TEXT("Reject"),TEXT("Approve")};
}
using namespace CountyStyle;
FString ACountyHUD::Recipe() const
{
    if(Code.StartsWith(TEXT("PCW")) || !Code.IsNumeric() || Code.Len()>6)return Code;
    bool Coastal=Profile==2 || Profile==8 || Profile==9;
    FString Out=FString::Printf(TEXT("PCW20-%s-%06d"),RegionIds[Profile],FCString::Atoi(*Code));
    for(int32 I=0;I<4;++I)Out+=FString::Printf(TEXT("-%02d"),I==3&&!Coastal?50:Generation[I]);
    FString Extra;
    bool bChanged=false;
    for(int32 I=4;I<11;++I)
    {
        int32 Amount=I==10&&!Coastal?50:Generation[I];
        Extra+=FString::Printf(TEXT("%03d"),Amount);
        bChanged|=Amount!=50;
    }
    if(bChanged) Out+=TEXT("-A")+Extra;
    if(bUnrestricted) Out+=TEXT("-U");
    if(bRegional) Out+=TEXT("-R");
    return Out;
}
void ACountyHUD::Box(float X,float Y,float W,float H,FLinearColor Color)
{
    DrawRect(Color,X*Unit,Y*Unit,W*Unit,H*Unit);
}
void ACountyHUD::Label(const FString& Text,float X,float Y,float Size,FLinearColor Color,float Limit)
{
    UFont* Face=GEngine->GetLargeFont();
    float W,H; GetTextSize(TEXT("Ag"),W,H,Face);
    float K=Unit*Size/FMath::Max(H,1.f);
    FString Display=Text;
    if(Limit>0)
    {
        GetTextSize(Text,W,H,Face,K);
        if(W>Limit*Unit)
        {
            int32 Count=FMath::Clamp(int32(Text.Len()*Limit*Unit/W)-2,1,Text.Len());
            do { Display=Text.Left(Count--)+TEXT("...");GetTextSize(Display,W,H,Face,K); } while(W>Limit*Unit && Count>0);
        }
    }
    DrawText(Display,Color,X*Unit,Y*Unit,Face,K,false);
}
void ACountyHUD::Paragraph(const FString& Text,float X,float Y,float MaxWidth,int32 Lines,float Size)
{
    TArray<FString> Words; Text.ParseIntoArrayWS(Words);
    FString Row;
    float Width,H;GetTextSize(TEXT("Ag"),Width,H,GEngine->GetLargeFont());
    float Scale=Size/FMath::Max(H,1.f);
    for(const auto& Word:Words)
    {
        FString Try=Row.IsEmpty()?Word:Row+TEXT(" ")+Word;
        GetTextSize(Try,Width,H,GEngine->GetLargeFont(),Scale);
        if(Width>MaxWidth && !Row.IsEmpty())
        {
            Label(Row,X,Y,Size,Paper,MaxWidth);
            if(--Lines<=0)return;
            Y+=Size+4; Row=Word;
        }
        else Row=Try;
    }
    if(!Row.IsEmpty()) Label(Row,X,Y,Size,Paper,MaxWidth);
}
bool ACountyHUD::Hover(float X,float Y,float W,float H) const
{
    return Mouse.X>=X && Mouse.X<X+W && Mouse.Y>=Y && Mouse.Y<Y+H;
}
bool ACountyHUD::Button(const FString& Text,float X,float Y,float W,float H,bool Active)
{
    const bool Hot=Hover(X,Y,W,H);
    Box(X,Y,W,H,Active?Gold:(Hot?Focus:Control));
    Label(Text,X+10,Y+(H-14)*.5f,14,Active?Ink:Paper,W-18);
    bOver|=Hot;
    if(Hot && bClick){bClick=false;return true;}
    return false;
}
void ACountyHUD::TextEntry()
{
    auto* PC=GetOwningPlayerController();
    FString& S=Editing==1?Code:Editing==2?Slot:Editing==3?Address:Editing==6?Note:Port;
    if(PC->WasInputKeyJustPressed(EKeys::Escape)||PC->WasInputKeyJustPressed(EKeys::Enter)) {Editing=0;return;}
    const bool Ctrl=PC->IsInputKeyDown(EKeys::LeftControl) || PC->IsInputKeyDown(EKeys::RightControl);
    if(Ctrl && PC->WasInputKeyJustPressed(EKeys::A)){ S.Reset();return; }
    if(PC->WasInputKeyJustPressed(EKeys::BackSpace) && !S.IsEmpty())S.LeftChopInline(1);
    auto Add=[this,&S](TCHAR Ch)
    {
        if(S.Len()>=(Editing==4?5:Editing==2?32:96))return;
        if(FChar::IsDigit(Ch) || (Editing==6&&Ch>=32&&Ch<127) || (Editing!=4 && (FChar::IsAlpha(Ch)||Ch=='-'||
           (Editing==2&&(Ch==' '||Ch=='_')) || (Editing==3&&(Ch=='.'||Ch==':'))))) S.AppendChar(Ch);
    };
    if(Ctrl && PC->WasInputKeyJustPressed(EKeys::V))
    {
        FString Clip; FPlatformApplicationMisc::ClipboardPaste(Clip);
        S.Empty();for(TCHAR Ch:Clip) Add(Ch);return;
    }
    const FKey Digits[]={EKeys::Zero,EKeys::One,EKeys::Two,EKeys::Three,EKeys::Four,EKeys::Five,EKeys::Six,EKeys::Seven,EKeys::Eight,EKeys::Nine};
    const FKey Nums[]={EKeys::NumPadZero,EKeys::NumPadOne,EKeys::NumPadTwo,EKeys::NumPadThree,EKeys::NumPadFour,EKeys::NumPadFive,EKeys::NumPadSix,EKeys::NumPadSeven,EKeys::NumPadEight,EKeys::NumPadNine};
    for(int32 I=0;I<10;++I)if(PC->WasInputKeyJustPressed(Digits[I])||PC->WasInputKeyJustPressed(Nums[I]))Add('0'+I);
    if(PC->WasInputKeyJustPressed(EKeys::Hyphen))Add('-');
    if(PC->WasInputKeyJustPressed(EKeys::Period))Add('.');
    if(PC->WasInputKeyJustPressed(EKeys::Comma))Add(',');
    if(PC->WasInputKeyJustPressed(EKeys::SpaceBar))Add(' ');
    for(TCHAR C='A';C<='Z';++C)
    {
        if(PC->WasInputKeyJustPressed(FKey(FName(*FString::Chr(C)))))
            Add(Editing==1||PC->IsInputKeyDown(EKeys::LeftShift)?C:FChar::ToLower(C));
    }
}

void ACountyHUD::Tools()
{
    constexpr float L=26, R=151, W=120, All=245;
    Box(12,78,273,478,PanelBg);
    bOver|=Hover(12,78,273,478);
    Box(12,78,4,50,Gold);
    Label(Tabs[Panel],L,91,23,Paper);
    Label(FString::Printf(TEXT("%02d  /  11"),Panel+1),209,98,12,Quiet);
    auto ToolButton=[this](const TCHAR* Name,const TCHAR* Id,float X,float Y,float Width=120.f,FString Kind=TEXT(""))
    {
        if(Button(Name,X,Y,Width,32,Tool==Id && ToolKind==Kind))Select(Id,Kind);
    };
    auto Edit=[this](int Num,const FString& Str,float Y)
    {
        if(Button(Str+(Editing==Num?TEXT("|"):TEXT("")),26,Y,245,32,Editing==Num))Editing=Editing==Num?0:Num;
    };
    switch(Panel)
    {
    case 0: SurveyTools(); break;
    case 1:
        Label(TEXT("ROAD CLASS"),L,138,12,Gold);
        for(int32 I=0;I<9;++I) ToolButton(Routes[I],TEXT("road"),I%2?R:L,159+37*(I/2),W,FString::FromInt(I));
        ToolButton(TEXT("Remove"),TEXT("demolish"),R,307);
        Label(TEXT("ALIGNMENT"),L,355,12,Gold);
        for(int32 I=0;I<6;++I)
            if(Button(Styles[I],I%2?R:L,376+(I/2)*37,W,32,RoadStyle==I))
            {
                RoadStyle=I;
                Select(TEXT("road"),Tool==TEXT("road")?ToolKind:FString(TEXT("5")));
            }
        if(RoadStyle==2 || RoadStyle==3)
        {
            auto& Height=RoadStyle==2?BridgeHeight:TunnelDepth;
            Label(FString::Printf(TEXT("%s   %.0f m"),RoadStyle==2?TEXT("Height"):TEXT("Depth"),Height),L,500,14,Paper);
            if(Button(TEXT("-"),166,493,48,30))Height=FMath::Max(RoadStyle==2?3.:8.,Height-1);
            if(Button(TEXT("+"),221,493,48,30))Height=FMath::Min(60.,Height+1);
            Label(TEXT("Page Up / Page Down to adjust"),L,527,12,Quiet);
        }
        else Paragraph(RoadStyle==4?TEXT("Click a road, then choose the side for a parallel road."):RoadStyle==5?TEXT("Select the start, bend and end of the road."):TEXT("Choose two points. Hold Shift to keep building."),L,497,All,3,12);
        break;
    case 2:
        ToolButton(TEXT("Found town"),TEXT("town"),L,140,All);
        ToolButton(TEXT("Processor"),TEXT("factory"),L,180);
        ToolButton(TEXT("Grocery"),TEXT("grocery"),R,180);
        ToolButton(TEXT("Factory plaza"),TEXT("plaza"),L,220,All);
        ToolButton(TEXT("One World Trade Center"),TEXT("tower"),L,260,All);
        if(Button(County.Rural?TEXT("Rural homes   On"):TEXT("Rural homes   Off"),L,310,All,32,County.Rural))Action(TEXT("rural"),TEXT(""),County.Rural?0:1);
        Label(TEXT("LOCAL ECONOMY"),L,364,12,Gold);
        Paragraph(TEXT("Place industry beside connected streets. Processing jobs attract households. A grocery needs customers to sustain jobs. A landmark adds no jobs."),L,390,All,7);
        break;
    case 3:
        if(bViewSettings){TerrainSettings();break;}
        ToolButton(TEXT("Raise"),TEXT("raise"),L,140);
        ToolButton(TEXT("Lower"),TEXT("lower"),R,140);
        ToolButton(TEXT("Flatten"),TEXT("flatten"),L,180);
        ToolButton(TEXT("Smooth"),TEXT("smooth"),R,180);
        ToolButton(TEXT("Pour water"),TEXT("water"),L,220);
        if(Button(TEXT("View & light"),R,220,W,32))
        {
            bViewSettings=true; Select(TEXT("inspect")); Overlay.Reset(); bView=true;
        }
        Label(FString::Printf(TEXT("BRUSH RADIUS   /   %.0f m"),Brush),L,282,13,Gold);
        if(Button(TEXT("Smaller   ["),L,309,W,32)) Brush=FMath::Max(24.,Brush*.8);
        if(Button(TEXT("Larger   ]"),R,309,W,32)) Brush=FMath::Min(1600.,Brush*1.25);
        if(Button(TEXT("Undo"),L,354,W,32))Action(TEXT("undo"));
        if(Button(TEXT("Redo"),R,354,W,32))Action(TEXT("redo"));
        Label(FString::Printf(TEXT("STRENGTH   /   %.0f%%"),BrushStrength*100),L,403,13,Gold);
        if(Hover(L,420,All,24)&&GetOwningPlayerController()->IsInputKeyDown(EKeys::LeftMouseButton))
            BrushStrength=FMath::Clamp((Mouse.X-L)/All,.05,1.);
        Box(L,429,All,6,Control);Box(L,429,All*BrushStrength,6,Gold);
        if(Button(bLevel?FString::Printf(TEXT("Unlock height    %.1f m"),FlattenLevel):TEXT("Sample flatten height"),L,451,All,31,bLevel))
        {
            if(bLevel){bLevel=false;Select(TEXT("flatten"));}
            else Select(TEXT("sample"));
        }
        Paragraph(Tool==TEXT("sample")?TEXT("Click the ground to lock a height and switch to Flatten."):TEXT("Hold to sculpt. Shift reverses raise and lower. One pour adds 10,000 cubic metres."),L,492,All,4,12);
        break;
    case 4:
        ToolButton(TEXT("Found farm"),TEXT("farm"),L,140,All);
        ToolButton(TEXT("Divide field"),TEXT("divide"),L,180,All);
        if(Button(County.AutoFarms?TEXT("Automatic farms   On"):TEXT("Automatic farms   Off"),L,232,All,32,County.AutoFarms))
            Action(TEXT("autofarms"),TEXT(""),County.AutoFarms?0:1);
        Label(FString::Printf(TEXT("FARM OPERATOR   /   %d"),OperatorId),L,290,12,Gold);
        if(Button(TEXT("Previous"),L,315,W,32))OperatorId=FMath::Max(0,OperatorId-1);
        if(Button(TEXT("Next"),R,315,W,32))OperatorId++;
        ToolButton(TEXT("Assign operator"),TEXT("operator"),L,357,All);
        Paragraph(TEXT("Choose open land near a rural road. Use survey to check access, slopes, soil and water before founding a farm."),L,416,All,6);
        break;
    case 5:
        Label(TEXT("MUNICIPAL POLICY"),L,138,12,Gold);
        for(int32 I=0;I<8;++I) ToolButton(Actions[I],TEXT("municipal"),I%2?R:L,162+(I/2)*38,W,Actions[I]);
        ToolButton(TEXT("Draw annexation"),TEXT("municipal"),L,323,All,TEXT("ManualExpansion"));
        if(ToolKind==TEXT("ManualExpansion"))
        {
            Paragraph(bTownPicked?TEXT("Mark the boundary in order. Include at least three points. Right click cancels."):TEXT("First, click inside the municipality that should acquire the land."),L,368,All,4);
            if(Button(TEXT("Undo point"),L,444,W,30)&&Boundary.Num())Boundary.Pop();
            if(Button(TEXT("Submit"),R,444,W,30)&&Boundary.Num()>=3)
            {
                Action(Tool,ToolKind); Boundary.Reset(); bTownPicked=false;
            }
        }
        else if(ToolKind==TEXT("Approve"))
        {
            Label(TEXT("SELECT PARCELS    /    NONE = ALL"),L,366,12,Gold);
            const TCHAR* Lots[]={TEXT("Cyan"),TEXT("Gold"),TEXT("Green"),TEXT("Red"),TEXT("Violet"),TEXT("Blue")};
            for(int32 N=0;N<6;++N)
                if(Button(Lots[N],L+(N%3)*83,389+(N/3)*36,79,30,(ParcelMask&(1<<N))!=0)) ParcelMask^=(1<<N);
            Label(TEXT("Click inside the town to approve."),L,465,13,Paper);
        }
        else Paragraph(TEXT("Choose a policy and click inside the town. Survey shows municipal details."),L,372,All,5);
        if(Button(TEXT("Show county boundaries"),L,496,All,32)) {Overlay=TEXT("county");bView=true;}
        break;
    case 6:
        if(County.Network.StartsWith(TEXT("Guest")))
        {
            Paragraph(TEXT("The host manages shared saves. Disconnect under Network to return to your local county and access its saves."),L,135,All,7);
            break;
        }
        Label(TEXT("SAVE NAME    /    CTRL+A TO CLEAR"),L,135,12,Gold);
        Edit(2,Slot,155);
        if(Button(TEXT("Save as"),L,194,W,32))
        {
            Editing=0;
            Slot.TrimStartAndEndInline();
            if(Slot.IsEmpty()){Editing=2;Message=TEXT("Enter a name for this county.");}
            else if(Slot.StartsWith(TEXT("Classic: ")) || Slot.StartsWith(TEXT("Unity: ")))
                Message=TEXT("Choose a new name for your Unreal copy.");
            else if(County.Saves.ContainsByPredicate([this](const FString& Name){return Name.Equals(Slot,ESearchCase::IgnoreCase);}))
                bOverwriteConfirm=bReplaceConfirm=true;
            else Action(TEXT("save"),TEXT(""),0,Slot);
        }
        if(Button(TEXT("Quick save"),R,194,W,32))Action(TEXT("save"));
        Label(TEXT("SAVED COUNTIES"),L,235,12,Gold);
        Page=FMath::Clamp(Page,0,FMath::Max(0,(County.Saves.Num()-1)/5));
        for(int32 I=0;I<5 && I+5*Page<County.Saves.Num();++I)
        {
            const FString& Entry=County.Saves[I+5*Page];
            if(Button(Entry,L,254+31*I,All,28,Entry==Slot)){Slot=Entry; bReplaceConfirm=true;Editing=0;}
        }
        if(!County.Saves.Num())Paragraph(TEXT("No Unreal saves yet. Choose Show Unity saves below to open an original county read-only."),L,276,All,5);
        if(Button(TEXT("Previous"),L,411,W,30))Page=FMath::Max(0,Page-1);
        if(Button(TEXT("Next"),R,411,W,30))Page++;
        if(Button(TEXT("Refresh"),L,446,W,30)) Action(TEXT("refresh"));
        if(Button(TEXT("Load"),R,446,W,30) && !Slot.IsEmpty())bReplaceConfirm=true;
        if(Button(TEXT("Show / hide Unity saves"),L,481,All,30)){Page=0;Action(TEXT("unitysaves"));}
        if(Button(TEXT("Open Unity import folder"),L,515,All,30))
        {
            const FString Folder=FPaths::ConvertRelativePathToFull(FPaths::ProjectSavedDir()/TEXT("Counties/Import"));
            IFileManager::Get().MakeDirectory(*Folder,true);
            FPlatformProcess::ExploreFolder(*Folder);
        }
        break;
    case 7:
        if(bSettings)
        {
            const TCHAR* Factors[]={TEXT("Rivers"),TEXT("Lakes"),TEXT("Hills"),TEXT("Ocean"),TEXT("Relief"),TEXT("Ruggedness"),TEXT("Erosion"),TEXT("Moisture"),TEXT("Forest"),TEXT("Wetlands"),TEXT("Coast")};
            Label(TEXT("LANDSCAPE GENERATOR"),L,134,12,Gold);
            for(int I=0;I<11;++I)
            {
                const float Y=158+I*29;
                const bool Enabled=(I!=3&&I!=10)||Profile==2||Profile==8||Profile==9;
                Label(Factors[I],L,Y,13,Enabled?Paper:Quiet);
                Box(127,Y+5,104,6,Control);
                if(Enabled)
                {
                    if(Hover(125,Y-4,110,23)&&GetOwningPlayerController()->IsInputKeyDown(EKeys::LeftMouseButton))
                        Generation[I]=FMath::Clamp(FMath::RoundToInt((Mouse.X-127.)/1.04),0,100);
                    Box(127,Y+5,Generation[I]*1.04f,6,Gold);
                    Label(FString::FromInt(Generation[I]),240,Y,12,Quiet);
                }
            }
            if(Button(TEXT("Defaults"),L,482,W,32))for(int32& Factor:Generation)Factor=50;
            if(Button(TEXT("Done"),R,482,W,32,true))bSettings=false;
            break;
        }
        for(int I=0;I<10;++I)if(Button(Regions[I],I%2?R:L,137+(I/2)*36,W,31,Profile==I))Profile=I;
        Label(TEXT("SEED OR PCW CODE"),L,328,12,Gold);
        Edit(1,Code,350);
        if(Button(TEXT("Random seed"),L,387,W,30))Code=FString::Printf(TEXT("%06d"),FMath::RandRange(0,999999));
        if(Button(TEXT("Land settings"),R,387,W,30)){bSettings=true; Editing=0;}
        if(Button(TEXT("Road network"),L,423,W,30,bRegional))bRegional=!bRegional;
        if(Button(TEXT("Free growth"),R,423,W,30,bUnrestricted))bUnrestricted=!bUnrestricted;
        Label(Profile<2?TEXT("Fixed map. Seed settings ignored."):Code.StartsWith(TEXT("PCW"))?TEXT("Full code overrides all settings."):TEXT("PCW20   /   500 x 500 miles"),L,462,12,Quiet,All);
        if(Button(TEXT("Create county"),L,488,W,34)){Editing=0;bAlpine=false;bReplaceConfirm=true;}
        if(Button(TEXT("Alpine pass"),R,488,W,34)){Editing=0;bAlpine=true;bReplaceConfirm=true;}
        break;
    case 8:
        Label(TEXT("DIRECT CONNECTION"),L,140,12,Gold);
        Label(TEXT("Host address"),L,172,14,Quiet); Edit(3,Address,195);
        Label(TEXT("Port"),L,238,14,Quiet); Edit(4,Port,260);
        if(County.Network.IsEmpty())
        {
            if(Button(TEXT("Host"),L,309,W,32))Action(TEXT("host"),TEXT(""),FCString::Atoi(*Port));
            if(Button(TEXT("Join"),R,309,W,32))Action(TEXT("join"),TEXT(""),FCString::Atoi(*Port),Address);
        }
        else if(Button(TEXT("Disconnect"),L,309,All,32))Action(TEXT("disconnect"));
        Paragraph(County.Network.IsEmpty()?TEXT("Offline. Host only on a trusted network. Save before joining another county."):County.Network,L,360,All,6);
        break;

    case 9: LabTools(); break;
    case 10: DiagnosticTools(); break;
    }
}

void ACountyHUD::HandleMap()
{
    if(bOver || !bMapHit || Editing || !bReady || bTest || bExitConfirm || bReplaceConfirm || CapturePhase || bReplay)return;
    auto* PC=GetOwningPlayerController();
    const bool BrushTool=Tool==TEXT("raise")||Tool==TEXT("lower")||Tool==TEXT("smooth")||Tool==TEXT("flatten");
    if(BrushTool)
    {
        FVector2D Prev=FVector2D::ZeroVector;
        bool HavePrevious=false;
        for(int I=0;I<=56;++I)
        {
            double A=I*(2*UE_DOUBLE_PI/56.);
            FVector2D Next;
            if(PC->ProjectWorldLocationToScreen(GamePosition(Point+FVector2D(cos(A),sin(A))*Brush,1),Next))
            {
                if(HavePrevious)DrawLine(Prev.X,Prev.Y,Next.X,Next.Y,Gold,2*Unit);
                Prev=Next; HavePrevious=true;
            }
            else HavePrevious=false;
        }
    }
    if(bFirst && Tool==TEXT("road"))
    {
        FVector2D Start;
        if(PC->ProjectWorldLocationToScreen(GamePosition(First,2),Start))
            DrawLine(Start.X,Start.Y,Mouse.X*Unit,Mouse.Y*Unit,Gold,3*Unit);
        Label(FString::Printf(TEXT("%.0f m"),FVector2D::Distance(First,Point)),Mouse.X+15,Mouse.Y+12,16,Gold);
    }
    if(bTownPicked && Boundary.Num())
    {
        FVector2D From,To;
        for(int I=0;I<Boundary.Num();++I)
        {
            FVector2D End=I+1<Boundary.Num()?Boundary[I+1]:Point;
            if(PC->ProjectWorldLocationToScreen(GamePosition(Boundary[I],1),From)&&PC->ProjectWorldLocationToScreen(GamePosition(End,1),To))
                DrawLine(From.X,From.Y,To.X,To.Y,Gold,2*Unit);
        }
    }
    bool bSurvey=Tool==TEXT("measure") || Tool==TEXT("area");
    const bool Dragged=bSurvey && bFirst && PC->WasInputKeyJustReleased(EKeys::LeftMouseButton) &&
        FVector2D::Distance(PressAt,Mouse)>4.;
    if(!bClick && !Dragged && !(BrushTool && PC->IsInputKeyDown(EKeys::LeftMouseButton) && Elapsed-LastBrush>.1 && Queue.IsEmpty()))return;
    LastBrush=Elapsed;
    if(PC->IsInputKeyDown(EKeys::LeftControl)||PC->IsInputKeyDown(EKeys::RightControl))
    {
        Centre=Point; Zoom(.25); return;
    }
    if(ToolKind==TEXT("ManualExpansion"))
    {
        if(!bTownPicked){Municipality=Point;bTownPicked=true;}
        else if(Boundary.Num()<64)Boundary.Add(Point);
        return;
    }
    if(Tool==TEXT("road") || bSurvey)
    {
        if(!bFirst){First=Point;bFirst=true;PressAt=Mouse;bMeasured=false;return;}
        const bool IsRoute=Tool==TEXT("road");
        if(bSurvey){MeasureStart=First; MeasureEnd=Point; bMeasured=true;}
        if(IsRoute && RoadStyle==5 && !bBend){Bend=Point; bBend=true; Message=TEXT("Select the endpoint.");return;}
        Action(Tool,IsRoute?ToolKind+Modifiers[RoadStyle]:ToolKind);
        bBend=false;
        bFirst=IsRoute && PC->IsInputKeyDown(EKeys::LeftShift);
        First=Point;
    }
    else if(Tool==TEXT("block"))LabPick();
    else if(Tool==TEXT("sample"))
    {
        FlattenLevel=Landscape.Height(Point.X,Point.Y); bLevel=true; Select(TEXT("flatten"));
        Message=FString::Printf(TEXT("Flatten locked at %.1f m."),FlattenLevel);
    }
    else if((Tool==TEXT("raise")||Tool==TEXT("lower")) && (PC->IsInputKeyDown(EKeys::LeftShift)||PC->IsInputKeyDown(EKeys::RightShift)))
        Action(Tool==TEXT("raise")?TEXT("lower"):TEXT("raise"));
    else Action(Tool,ToolKind,Tool==TEXT("operator")?OperatorId:ToolKind==TEXT("Approve")?ParcelMask:0);
}

void ACountyHUD::JumpToMap(double U,double V)
{
    // Minimap rows are north first. Clamp the visible tile near world edges.
    Span=FMath::Min(Span,25000.);
    const double Radius=Span*.5;
    Centre=FVector2D(FMath::Clamp(U*County.Extent,Radius,County.Extent-Radius),
        FMath::Clamp((1.-V)*County.Extent,Radius,County.Extent-Radius));
    if(Panel==9)SwitchPanel(0);
    else Select(TEXT("inspect"));
    Message=TEXT("Moved to the selected area.");
    Tilt=57.; bView=true; bExpandedMap=false;
}

void ACountyHUD::DrawNavigation()
{
    const float Size=bExpandedMap?FMath::Min(560.f,FMath::Min(ScreenH-305,ScreenW-605)):210.f;
    const float Width=Size+20,Height=Size+124;
    const float X=bExpandedMap?(ScreenW-Width)*.5f:ScreenW-244;
    const float Y=ScreenH-93-Height;
    const float Left=X+10,Top=Y+39,Bottom=Top+Size;
    bOver|=Hover(X,Y,Width,Height);
    Box(X,Y,Width,Height,Ink);
    Label(bExpandedMap?TEXT("WORLD MAP    /    Click to travel"):TEXT("WORLD MAP"),Left,Y+12,13,Gold);
    if(Button(bExpandedMap?TEXT("Close"):TEXT("Expand"),Left+Size-78,Y+6,78,27))
    {
        bExpandedMap=!bExpandedMap;
        if(bExpandedMap)OverviewRoads=-1;
    }
    const bool Hot=Hover(Left,Top,Size,Size);
    if(MiniMap)
    {
        DrawTexture(MiniMap.Get(),Left*Unit,Top*Unit,Size*Unit,Size*Unit,0,0,1,1,FLinearColor::White,BLEND_Opaque);
        auto Project=[&](double East,double North)
        {
            return FVector2D(Left+Size*East/County.Extent,Bottom-Size*North/County.Extent);
        };
        const FVector2D Dot=Project(Centre.X,Centre.Y);
        // Project the four view rays onto the focus plane. A minimum footprint
        // keeps the cursor visible even when a whole town fits in one pixel.
        FVector2D Lo=Dot-FVector2D(10,7),Hi=Dot+FVector2D(10,7);
        const double Plane=GamePosition(Centre).Z;
        auto* PC=GetOwningPlayerController();
        for(int I=0;I<4;++I)
        {
            FVector Eye,Ray;
            if(!PC->DeprojectScreenPositionToWorld((I&1)?Canvas->SizeX:0,(I&2)?Canvas->SizeY:0,Eye,Ray))continue;
            const double MaxRange=County.Extent*150.;
            const double Distance=Ray.Z<-.0001?FMath::Clamp((Plane-Eye.Z)/Ray.Z,0.,MaxRange):MaxRange;
            const FVector Ground=Eye+Ray*Distance;
            const auto Corner=Project(County.CX+Ground.X*.01,County.CY-Ground.Y*.01);
            Lo.X=FMath::Min(Lo.X,Corner.X); Lo.Y=FMath::Min(Lo.Y,Corner.Y);
            Hi.X=FMath::Max(Hi.X,Corner.X); Hi.Y=FMath::Max(Hi.Y,Corner.Y);
        }
        const float A=FMath::Max(Left+2,float(Lo.X)),B=FMath::Max(Top+2,float(Lo.Y));
        const float C=FMath::Min(Left+Size-2,float(Hi.X)),D=FMath::Min(Bottom-2,float(Hi.Y));
        auto Outline=[&](float T,FLinearColor Color)
        {
            Box(A-T*.5f,B-T*.5f,C-A+T,T,Color); Box(A-T*.5f,D-T*.5f,C-A+T,T,Color);
            Box(A-T*.5f,B,T,D-B,Color); Box(C-T*.5f,B,T,D-B,Color);
        };
        Outline(3,Ink); Outline(1.25f,Paper);
        const float MX=FMath::Clamp(float(Dot.X),Left+5,Left+Size-5);
        const float MY=FMath::Clamp(float(Dot.Y),Top+5,Bottom-5);
        Box(MX-5,MY-5,10,10,Ink); Box(MX-3,MY-3,6,6,Gold);
        if(Hot && bClick)
        {
            bClick=false;
            JumpToMap((Mouse.X-Left)/Size,(Mouse.Y-Top)/Size);
        }
    }
    else
    {
        Box(Left,Top,Size,Size,Control);
        Label(TEXT("Mapping the region..."),Left+15,Top+Size*.5f-8,14,Paper);
    }
    const float Row=Bottom+7;
    if(Button(TEXT("Full / End"),Left,Row,Size-131,29))
    {
        Zoom(County.Extent/Span); Centre=FVector2D(Span*.5,Span*.5); Tilt=89; Heading=-90;
        bExpandedMap=false;
    }
    if(Button(TEXT("-"),Left+Size-127,Row,30,29))Zoom(1.5);
    if(Button(TEXT("+"),Left+Size-93,Row,30,29))Zoom(1./1.5);
    if(Button(TEXT("Home"),Left+Size-59,Row,59,29))
    {
        Centre=Origin; Span=InitialSpan; Tilt=54; Heading=-90; bView=true; bExpandedMap=false;
    }
    const FString Readout=Hot?TEXT("Click to travel"):
        FString::Printf(TEXT("View  %.2f km"),Span/1000.);
    Label(Readout,Left,Bottom+42,13,Gold,Size-66);
    Label(TEXT("North up"),Left+Size-55,Bottom+42,12,Quiet);
    Label(County.Seed,Left,Bottom+61,12,Quiet,Size);
}

void ACountyHUD::DrawHUD()
{
    Super::DrawHUD();
    if(!Canvas||!GetOwningPlayerController())return;
    Unit=FMath::Max(.4f,FMath::Min(Canvas->SizeX/1200.f,Canvas->SizeY/720.f));
    ScreenW=Canvas->SizeX/Unit;ScreenH=Canvas->SizeY/Unit;
    const float H=ScreenH,W=ScreenW;
    if(CapturePhase==3)return;
    bClick=!CapturePhase && !bTest && GetOwningPlayerController()->WasInputKeyJustPressed(EKeys::LeftMouseButton);
    bOver=false;
    if(!bReady||!Link.Issue.IsEmpty())
    {
        float MX=0,MY=0;
        if(GetOwningPlayerController()->GetMousePosition(MX,MY))Mouse=FVector2D(MX,MY)/Unit;
        Box(0,0,W,H,Ink);
        Label(TEXT("MIL CAMINOS"),W*.5f-141,H*.42f,43,Paper);
        Box(W*.5f-140,H*.42f+59,280,2,Gold);
        Paragraph(Link.Issue.IsEmpty()?Message:Link.Issue,W*.5f-140,H*.42f+84,305,7,15);
        if(!Link.Issue.IsEmpty() && Button(TEXT("Quit"),W*.5f-60,H*.42f+202,120,36))UKismetSystemLibrary::QuitGame(this,GetOwningPlayerController(),EQuitPreference::Quit,false);
        return;
    }
    if(bExitConfirm || bReplaceConfirm)
    {
        Box(0,0,W,H,FLinearColor(0,0,0,.6f));
        float X=W*.5f-208,Y=H*.5f-98;
        Box(X,Y,416,196,Ink); Box(X,Y,416,3,Gold);
        const bool Import=Panel==6 && !bExitConfirm && (Slot.StartsWith(TEXT("Unity: ")) || Slot.StartsWith(TEXT("Classic: ")));
        Label(bExitConfirm?TEXT("Exit Mil Caminos?"):bOverwriteConfirm?TEXT("Replace this save?"):Import?TEXT("Open Unity county?"):Panel==6?TEXT("Load saved county?"):TEXT("Create a new county?"),X+22,Y+19,22,Paper);
        if(Panel==6 && !bExitConfirm)Label(Slot,X+22,Y+49,14,Gold,370);
        if(Panel==7 && bAlpine && !bExitConfirm)Label(TEXT("Alpine pass  /  Preset map and mountain view"),X+22,Y+49,14,Gold,370);
        Paragraph(bOverwriteConfirm?TEXT("The current county will replace the named Unreal save."):Import?TEXT("Your Unity file will stay unchanged. Unsaved progress in the current county will be lost."):TEXT("Unsaved changes will be lost. Cancel to return to your county and save it first."),X+22,Y+74,370,3,15);
        if(Button(TEXT("Cancel"),X+22,Y+137,179,36)){bExitConfirm=bReplaceConfirm=bOverwriteConfirm=false;}
        if(Button(bExitConfirm?TEXT("Exit"):bOverwriteConfirm?TEXT("Replace"):TEXT("Continue"),X+213,Y+137,179,36,true))
        {
            if(bExitConfirm)UKismetSystemLibrary::QuitGame(this,GetOwningPlayerController(),EQuitPreference::Quit,false);
            else if(bOverwriteConfirm)Action(TEXT("save"),TEXT(""),0,Slot);
            else if(Panel==6)Action(TEXT("load"),TEXT(""),0,Slot);
            else if(Panel==7 && bAlpine)Action(TEXT("new"),TEXT("alpine"));
            else Action(TEXT("new"),RegionIds[Profile]);
            bExitConfirm=bReplaceConfirm=bOverwriteConfirm=false;
        }
        bOver=true;return;
    }
    DrawMeasure();
    if(bHidden && !CapturePhase){HandleMap();return;}
    Box(0,0,W,62,Ink); Box(0,61,W,1,Gold);
    Label(TEXT("MIL CAMINOS"),22,10,23,Paper);
    Label(TEXT("A THOUSAND ROADS"),24,38,11,Gold);
    bOver=Mouse.Y<63 || Mouse.Y>H-81;
    const float Step=(W-282)/UE_ARRAY_COUNT(Tabs);
    for(int I=0;I<UE_ARRAY_COUNT(Tabs);++I)
        if(Button(Tabs[I],185+Step*I,15,Step-4,32,Panel==I))SwitchPanel(I);
    if(Button(TEXT("Exit"),W-90,15,70,32))bExitConfirm=true;
    if(bClick && Editing && !Hover(26,Editing==1?350:Editing==2?155:Editing==3?195:Editing==6?169:260,245,32)){ Editing=0;bClick=false; }
    Tools();
    Box(W-244,78,230,197,Ink);
    Label(County.Name,W-229,92,19,Paper,196);
    Label(County.Region,W-229,119,13,Gold,196);
    const TCHAR* Stats[]={TEXT("Population"),TEXT("Jobs"),TEXT("Towns"),TEXT("Farms"),TEXT("Roads")};
    int Values[]={County.Population,County.Jobs,County.Towns,County.Farms,County.Roads};
    for(int I=0;I<5;++I)
    {
        Label(Stats[I],W-229,147+23*I,14,Quiet);
        Label(FText::AsNumber(Values[I]).ToString(),W-112,147+23*I,14,Paper,90);
    }
    bOver|=Hover(W-244,78,230,197);
    if(!bReplay)DrawNavigation();
    Box(0,H-80,W,80,Ink);
    const bool Guest=County.Network.StartsWith(TEXT("Guest"));
    if(bReplay)Label(TEXT("REPLAY    /    Live county paused"),18,H-55,15,Gold);
    else if(bLabPaused)Label(TEXT("Block Lab    /    Paused"),18,H-55,15,Gold);
    else if(Guest)Label(TEXT("Host controls simulation speed"),18,H-55,15,Gold);
    else
    {
        const int Rates[]={0,1,3,5,10};
        for(int I=0;I<5;++I)if(Button(I?FString::FromInt(Rates[I])+TEXT("x"):FString(TEXT("Pause")),18+61*I,H-63,57,33,Speed==Rates[I]))Speed=Rates[I];
    }
    Label(FString::Printf(TEXT("Simulation   %.0f s"),County.Seconds),18,H-23,12,Quiet);
    FString Line=Link.IsBusy()&&Elapsed-LastRequest>.75?TEXT("Working on ")+Link.Pending+TEXT("..."):Message;
    Label(Line,342,H-64,15,bFail?Alert:Paper,W-365);
    const TCHAR* Hints=Guest?TEXT("WASD move     Wheel zoom     Ctrl+click focus     Middle drag orbit     Tab HUD     Network to disconnect"):
        TEXT("WASD move     Wheel zoom     Ctrl+click focus     Middle drag orbit     Space pause     Tab HUD     F5 save     F9 load");
    Label(Editing?TEXT("Enter to finish    /    Ctrl+A clear    /    Ctrl+V paste"):Hints,342,H-34,12,Quiet,W-365);
    HandleMap();
}
