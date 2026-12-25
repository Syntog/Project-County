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
    const auto Ink=FLinearColor::FromSRGBColor(FColor(25,26,30));
    const auto PanelBg=FLinearColor::FromSRGBColor(FColor(28,31,36,253));
    const auto Control=FLinearColor::FromSRGBColor(FColor(38,42,49));
    const auto Focus=FLinearColor::FromSRGBColor(FColor(57,62,72));
    const auto Line=FLinearColor::FromSRGBColor(FColor(68,73,80));
    const auto Gold=FLinearColor::FromSRGBColor(FColor(255,190,64));
    const auto Paper=FLinearColor::FromSRGBColor(FColor(242,243,245));
    const auto Quiet=FLinearColor::FromSRGBColor(FColor(185,194,204));
    const FLinearColor Alert(1.f,.36f,.22f,1);
    const TCHAR* Tabs[]={TEXT("Survey"),TEXT("Roads"),TEXT("Cities"),TEXT("Terrain"),TEXT("Farms"),TEXT("Council"),TEXT("Saves"),TEXT("New map"),TEXT("Network"),TEXT("Blocks"),TEXT("Tools")};
    const TCHAR* RegionIds[]={TEXT("starter"),TEXT("classic"),TEXT("CO"),TEXT("PL"),TEXT("MT"),TEXT("RH"),TEXT("GL"),TEXT("RV"),TEXT("AR"),TEXT("MX")};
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
    if(bSaveWindow&&PC->WasInputKeyJustPressed(EKeys::Escape)){CloseModal();return;}
    FString& S=Editing==1?Code:Editing==2?Slot:Editing==3?Address:Editing==6?Note:Editing==7?HeightText:Port;
    if(PC->WasInputKeyJustPressed(EKeys::Escape)||PC->WasInputKeyJustPressed(EKeys::Enter))
    {
        if(Editing==7 && HeightText.IsNumeric() && PC->WasInputKeyJustPressed(EKeys::Enter))
        {
            FlattenLevel=FMath::Clamp(FCString::Atod(*HeightText),-10000.,15000.);bLevel=true;
            Select(TEXT("flatten"));
        }
        Editing=0;return;
    }
    const bool Ctrl=PC->IsInputKeyDown(EKeys::LeftControl) || PC->IsInputKeyDown(EKeys::RightControl);
    if(Ctrl && PC->WasInputKeyJustPressed(EKeys::A)){ S.Reset();return; }
    if(PC->WasInputKeyJustPressed(EKeys::BackSpace) && !S.IsEmpty())S.LeftChopInline(1);
    auto Add=[this,&S](TCHAR Ch)
    {
        if(S.Len()>=(Editing==4?5:Editing==2?40:96))return;
        if((Editing==7 && (Ch=='.'||Ch=='-')) || FChar::IsDigit(Ch) || (Editing==6&&Ch>=32&&Ch<127) || (Editing!=4 && (FChar::IsAlpha(Ch)||Ch=='-'||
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
    Box(12,78,273,478,Line);Box(13,79,271,476,PanelBg);
    bOver|=Hover(12,78,273,478);
    Label(FString(Tabs[Panel]).ToUpper(),L,93,15,Gold);
    if(Segment(TEXT(""),TEXT("close"),247,85,30,30)){ChooseTray(-1);return;}
    Box(12,121,273,1,Line);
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
    case 3: TerrainSettings();break;
    case 5:
        Label(TEXT("MUNICIPAL POLICY"),L,138,12,Gold);
        for(int32 I=0;I<8;++I) ToolButton(Actions[I],TEXT("municipal"),I%2?R:L,162+(I/2)*38,W,Actions[I]);
        ToolButton(TEXT("Draw annexation"),TEXT("municipal"),L,323,All,TEXT("ManualExpansion"));
        if(ToolKind==TEXT("ManualExpansion"))
        {
            Paragraph(bTownPicked?TEXT("Mark the boundary in order. Include at least three points. Esc cancels."):TEXT("First, click inside the municipality that should acquire the land."),L,368,All,4);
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
    if(bFirst && Tool==TEXT("road"))RoadCursor();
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
    if(Tool==TEXT("water"))
    {
        if(PC->IsInputKeyDown(EKeys::LeftMouseButton) && Elapsed>=NextPour && Queue.IsEmpty())
        {
            if(!Speed && County.Network.IsEmpty()){Message=TEXT("Resume the simulation to pour water.");ShowUntil=Elapsed+2;return;}
            const double Dt=bClick?.1:FMath::Clamp(Elapsed-NextPour+.1,.1,.35);
            Action(TEXT("water"),TEXT(""),WaterRate*Dt*FMath::Max(1,Speed));NextPour=Elapsed+.1;
        }
        return;
    }
    if(!bClick && !Dragged && !(BrushTool && PC->IsInputKeyDown(EKeys::LeftMouseButton) && Elapsed-LastBrush>.1 && Queue.IsEmpty()))return;
    LastBrush=Elapsed;
    if(PC->IsInputKeyDown(EKeys::LeftControl)||PC->IsInputKeyDown(EKeys::RightControl))
    {
        Centre=Point; Zoom(.25); return;
    }
    if(BrushTool)bStroke=true;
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
        if(bAwaitRoad)return;
        Action(Tool,IsRoute?RouteKind():ToolKind);
        Guide=FCountyFrame();++GuideSequence;
        bBend=false;
        bFirst=IsRoute && RoadStyle!=4 && (PC->IsInputKeyDown(EKeys::LeftShift)||PC->IsInputKeyDown(EKeys::RightShift));
        bAwaitRoad=bFirst;
        if(!bFirst)FromRoad=0;
        First=Point;
    }
    else if(Tool==TEXT("block"))LabPick();
    else if(Tool==TEXT("divide") || Tool==TEXT("operator"))
    {
        // The user reviews the actual map selections before ownership changes.
        if(FarmReview.IsSet())return;
        Action(TEXT("inspect"));
        if(ToolKind==TEXT("join") && !bFirst){First=Point;bFirst=true;}
        else FarmReview=Point;
    }
    else if(Tool==TEXT("sample"))
    {
        FlattenLevel=Landscape.Height(Point.X,Point.Y); bLevel=true; Select(TEXT("flatten"));
        Message=FString::Printf(TEXT("Flatten locked at %.1f m."),FlattenLevel);
    }
    else if((Tool==TEXT("raise")||Tool==TEXT("lower")) && (PC->IsInputKeyDown(EKeys::LeftShift)||PC->IsInputKeyDown(EKeys::RightShift)))
        Action(Tool==TEXT("raise")?TEXT("lower"):TEXT("raise"));
    else
    {
        if(Tool==TEXT("inspect") && !bViewSettings && (Panel==0 || (bTray && Panel!=5)))
        {
            bInspector=true;
            if(Panel!=0 || Overlay.IsEmpty())SurveyPage=0;
            Panel=0;
        }
        Action(Tool,ToolKind,ToolKind==TEXT("Approve")?ParcelMask:0);
    }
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
    const float Width=bExpandedMap?456.f:164.f,Height=bExpandedMap?306.f:134.f;
    const float X=ScreenW-Width-16,Y=ScreenH-Height-(bExpandedMap?210:16);
    const float Left=X+4,Top=Y+4,Bottom=Top+Height-8,Size=Width-8,MapH=Height-8;
    bOver|=Hover(X-36,Y,Width+36,Height);
    Box(X-1,Y-1,Width+2,Height+2,Line);
    Box(X,Y,Width,Height,PanelBg);
    bool Hot=Hover(Left,Top,Size,MapH);
    if(Hover(X+Width-31,Y+4,27,26)||Hover(X+4,Y+4,27,26))Hot=false;
    if(MiniMap)
    {
        DrawTexture(MiniMap.Get(),Left*Unit,Top*Unit,Size*Unit,MapH*Unit,0,0,1,1,FLinearColor::White,BLEND_Opaque);
        auto Project=[&](double East,double North)
        {
            return FVector2D(Left+Size*East/County.Extent,Bottom-MapH*North/County.Extent);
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
            JumpToMap((Mouse.X-Left)/Size,(Mouse.Y-Top)/MapH);
        }
    }
    else
    {
        Box(Left,Top,Size,MapH,Control);
        Label(TEXT("Mapping the region..."),Left+15,Top+Size*.5f-8,14,Paper);
    }
    if(Segment(TEXT(""),TEXT("expand"),X+Width-31,Y+4,27,26))
    { bExpandedMap=!bExpandedMap;Layers.bOpen=false; }
    if(Segment(TEXT("N"),TEXT(""),X+4,Y+4,27,26))FitMap();
    if(Segment(TEXT(""),TEXT("plus"),X-35,Bottom-86,30,28))Zoom(.72);
    if(Segment(TEXT(""),TEXT("minus"),X-35,Bottom-57,30,28))Zoom(1.0/.72);
    if(Segment(TEXT(""),TEXT("target"),X-35,Bottom-28,30,28))
    {Centre=Origin;Span=InitialSpan;Tilt=54;Heading=-90;bExpandedMap=false;bView=true;}
    if(Hot)Tip=FString::Printf(TEXT("Click to travel    /    View %.2f km"),Span/1000.);
}

void ACountyHUD::DrawHUD()
{
    Super::DrawHUD();
    if(!Canvas||!GetOwningPlayerController())return;
    Unit=FMath::Min(FMath::Min(Canvas->SizeX/1200.f,Canvas->SizeY/720.f),
        FMath::Max(1.f,FMath::Min(Canvas->SizeX/1920.f,Canvas->SizeY/1080.f)));
    if(Unit<=0)return;
    ScreenW=Canvas->SizeX/Unit;ScreenH=Canvas->SizeY/Unit;
    const float H=ScreenH,W=ScreenW;
    if(CapturePhase==3)return;
    bClick=!CapturePhase && !bTest && GetOwningPlayerController()->WasInputKeyJustPressed(EKeys::LeftMouseButton);
    if(bSignalTest && SignalClick.IsSet())
    {
        Mouse=SignalClick.GetValue();
        SignalClick.Reset();
        bClick=true;
    }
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
    if(!bTest && !bSaveWindow && ChangingWorld())
    {
        bOver=true;
        Box(0,0,W,H,FLinearColor(0,0,0,.70f));
        Box(W*.5f-176,H*.5f-34,352,68,PanelBg);
        Box(W*.5f-176,H*.5f-34,352,3,Gold);
        Icon(TEXT("map"),W*.5f-151,H*.5f-12,24,Gold);
        Label(TEXT("Preparing your world..."),W*.5f-112,H*.5f-10,19,Paper);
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
    if(Setup.bOpen)
    {
        bOver=true;WorldSetup();
        if(!Setup.bOpen)
        {
            const bool Create=Setup.bCreating;
            if(Create)bBackToTitle=false;
            CloseModal();
            if(Create){bTitle=false;Speed=bTest?0:1;Message=TEXT("Generating world...");}
        }
        return;
    }
    if(bSaveWindow){bOver=true;SaveBrowser();return;}
    if(bTitle){bOver=true;TitleScreen();return;}
    DrawWake();DrawMeasure();
    if(bHidden && !CapturePhase){HandleMap();return;}
    SignalHUD();

}

#include "CountySignal.inl"
