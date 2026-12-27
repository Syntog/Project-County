#include "CountyWorldSetup.h"
#include "CountyGame.h"
#include "Engine/Texture2D.h"
#include "HAL/PlatformApplicationMisc.h"
#include "UObject/StrongObjectPtr.h"

namespace
{
    const TCHAR* const Codes[]={TEXT("starter"),TEXT("classic"),TEXT("CO"),TEXT("PL"),TEXT("MT"),
        TEXT("RH"),TEXT("GL"),TEXT("RV"),TEXT("AR"),TEXT("MX"),TEXT("alpine"),TEXT("crossing")};
    const TCHAR* const Names[]={TEXT("Cedar Works"),TEXT("Classic"),TEXT("Coastal"),TEXT("Plains"),TEXT("Mountains"),
        TEXT("Rolling hills"),TEXT("Great Lakes"),TEXT("River valley"),TEXT("Archipelago"),TEXT("Mixed"),TEXT("Alpine Pass"),TEXT("Granite Narrows")};
    const TCHAR* const Tuners[]={TEXT("Rivers"),TEXT("Lakes"),TEXT("Hills"),TEXT("Ocean"),TEXT("Relief"),
        TEXT("Ruggedness"),TEXT("Erosion"),TEXT("Moisture"),TEXT("Forest cover"),TEXT("Wetlands"),TEXT("Coast complexity")};
    bool Digits(const FString& Value)
    {
        if(Value.IsEmpty())return false;
        for(TCHAR C:Value)if(C<'0'||C>'9')return false;
        return true;
    }
    FLinearColor Signal(uint8 R,uint8 G,uint8 B){return FLinearColor::FromSRGBColor(FColor(R,G,B));}
}

FString FCountyDraft::Code() const
{
    if(Preset<2 || Preset==11)return Codes[Preset];
    if(!Legacy.IsEmpty())return Legacy;
    FString Result=FString::Printf(TEXT("PCW%d-%s-%06d"),Version,Codes[Preset],FCString::Atoi(*Seed));
    auto Amount=[&](int32 Index){return (Index==3||Index==10)&&!Coastal()?50:Factors[Index];};
    for(int32 I=0;I<4;++I)Result+=FString::Printf(TEXT("-%02d"),Amount(I));
    FString Extra;
    bool Tuned=false;
    for(int32 I=4;I<11;++I)
    {
        Extra+=FString::Printf(TEXT("%03d"),Amount(I));
        Tuned|=Amount(I)!=50;
    }
    if(Tuned)Result+=TEXT("-A")+Extra;
    if(Unrestricted)Result+=TEXT("-U");
    if(Roads)Result+=TEXT("-R");
    return Result;
}

bool FCountyDraft::Read(const FString& Value)
{
    const FString Raw=Value.TrimStartAndEnd().ToUpper();
    for(int32 Fixed:{0,1,11})
    {
        if(!Raw.Equals(Codes[Fixed],ESearchCase::IgnoreCase))continue;
        *this=FCountyDraft();
        Preset=Fixed;
        return true;
    }
    if(Digits(Raw)&&Raw.Len()<=6)
    {
        Seed=FString::Printf(TEXT("%06d"),FCString::Atoi(*Raw));
        UseCurrent();
        if(Preset<2||Preset>=10)Preset=2;
        return true;
    }
    TArray<FString> Parts;
    Raw.ParseIntoArray(Parts,TEXT("-"),false);
    if(Parts.Num()<7||Raw.Len()>64||!Parts[0].StartsWith(TEXT("PCW"))||Parts[0].Len()>5||
        !Digits(Parts[0].Mid(3))||!Digits(Parts[2])||Parts[2].Len()!=6)return false;
    FCountyDraft Parsed;
    Parsed.Version=FCString::Atoi(*Parts[0].Mid(3));
    if(Parsed.Version<1||Parsed.Version>CurrentVersion||Parts[0][3]=='0')return false;
    Parsed.Seed=Parts[2];
    for(Parsed.Preset=2;Parsed.Preset<10 && Parts[1]!=Codes[Parsed.Preset];++Parsed.Preset){}
    if(Parsed.Preset==10)return false;
    Parsed.Roads=Parts.Last()==TEXT("R");
    if(Parsed.Roads)Parts.Pop();
    Parsed.Unrestricted=Parts.Last()==TEXT("U");
    if(Parsed.Unrestricted)Parts.Pop();
    if(Parts.Num()<7)return false;
    for(int32 I=0;I<4;++I)
    {
        const FString& Number=Parts[I+3];
        if(!Digits(Number)||Number.Len()>3||FCString::Atoi(*Number)>100)return false;
        Parsed.Factors[I]=FCString::Atoi(*Number);
    }
    if(Parsed.Version>=20)
    {
        if(Parts.Num()==8 && Parts[7].StartsWith(TEXT("A"))&&Parts[7].Len()==22&&Digits(Parts[7].Mid(1)))
            for(int32 I=0;I<7;++I)Parsed.Factors[4+I]=FCString::Atoi(*Parts[7].Mid(1+3*I,3));
        if(Parsed.Code()!=Raw)return false;
        for(int32 Factor:Parsed.Factors)if(Factor>100)return false;
    }
    else Parsed.Legacy=Raw; // The simulation validates historical survey fields.
    *this=Parsed;
    return true;
}

struct FCountyDraftAtlas
{
    struct FTile
    {
        TArray<int32> Land;
        TArray<float> Soil,Heights;
        TStrongObjectPtr<UTexture2D> Texture;
        int32 Mask=-1,N=0;
        double Zoom=1;
        FVector2D Min=FVector2D::ZeroVector;

        void Store(const FCountyFrame& Frame)
        {
            N=Frame.Grid;Land=Frame.Colors;Soil=Frame.Water;Heights=Frame.Heights;
            Mask=-1;Zoom=Frame.Extent/Frame.Span;
            Min=FVector2D(Frame.CameraX,Frame.CameraY)/Frame.Extent;
        }
        UTexture2D* Get(int32 Layers)
        {
            if(Mask==Layers&&Texture.IsValid())return Texture.Get();
            TArray<FColor> Pixels;
            Pixels.Reserve(Land.Num());
            for(int32 I=0;I<Land.Num();++I)
            {
                const int32 Border=Layers&(Land[I]>>24);
                int32 RGB=(Layers&8)?int32(Soil[I]):Land[I];
                if(Border&2)RGB=0xa3e2ff;
                else if(Border&1)RGB=0xf0c578;
                else if(Border&4)RGB=0x8de3c7;
                Pixels.Emplace((RGB>>16)&255,(RGB>>8)&255,RGB&255,255);
            }
            const TConstArrayView64<uint8> Bytes(reinterpret_cast<const uint8*>(Pixels.GetData()),Pixels.Num()*sizeof(FColor));
            Texture.Reset(UTexture2D::CreateTransient(N,N,PF_B8G8R8A8,NAME_None,Bytes));
            if(!Texture.IsValid())return nullptr;
            Texture->SRGB=true;
            Texture->Filter=TF_Bilinear;
            Texture->AddressX=Texture->AddressY=TA_Clamp;
            Texture->UpdateResource();
            Mask=Layers;
            return Texture.Get();
        }
    };
    FTile Whole,Detail;
    FCountyDraft Draft;
    FCountyShape Stats;
    TArray<FCountyShape> Sites;
    double Extent=0;
    int32 States=0,Counties=0,Cities=0;
    FVector2D Opening=FVector2D::ZeroVector;
    bool Cached(const FCountyWorldSetup& UI) const
    {
        return UI.Zoom==1||(Detail.Zoom==UI.Zoom&&Detail.Min.Equals(
            UI.Center-FVector2D(.5/UI.Zoom,.5/UI.Zoom),1.e-7));
    }
};

void FCountyWorldSetup::Open(bool bFreshStart)
{
    bOpen=true;bFromMenu=bFreshStart;bCreating=false;bConfirm=false;
    bInit=true;bAdvanced=bSoil=bPresets=bPicking=bRegional=bComplete=false;
    bCounties=bStates=bCities=true;Split=.5;Match=AdvancedIndex=0;NextProbe=0;
    Text=Draft.Seed;ProbeToken.Reset();ProbeLabel.Reset();Probe=FVector2D(-1,-1);
    Error.Empty();Pending.Empty();Notice.Empty();
    Zoom=1;Center=FVector2D(.5,.5);Due=0;Entry=Drag=0;Slider=-1;
}
void FCountyWorldSetup::Close()
{
    bOpen=false;bConfirm=false;
    Current.Reset();Pinned.Reset();Pending.Empty();Search.Empty();
    bStart=false;StartLabel.Empty();Entry=Drag=0;
}
void FCountyWorldSetup::Receive(const FCountyFrame& Frame)
{
    if(!bOpen)return;
    if(!ProbeToken.IsEmpty() && Frame.Name==ProbeToken)
    {
        ProbeToken.Reset();
        ProbeLabel=Frame.Detail;ProbeState=Frame.Status;ProbeSeat=Frame.Region;ProbeCity=Frame.Location;
        Seat=FVector2D(Frame.CameraX,Frame.CameraY);
        if(bPicking&&Frame.Ok&&!ProbeSeat.IsEmpty()&&Current)
        {
            Start=Seat;StartLabel=ProbeSeat;bStart=true;
            Zoom=16;Center=Seat/Current->Extent;
            Center.X=FMath::Clamp(Center.X,.5/Zoom,1-.5/Zoom);
            Center.Y=FMath::Clamp(Center.Y,.5/Zoom,1-.5/Zoom);
            Due=0;
        }
        bPicking=false;
        return;
    }
    if(Pending.IsEmpty()||Frame.Name!=Pending)return;
    Pending.Empty();
    if(bRegional)
    {
        if(!Frame.Ok){Error=Frame.Status;return;}
        bComplete=Frame.Jobs==1;Progress=FMath::Clamp(Frame.Seconds,0.,1.);ProgressText=Frame.Status;
        return;
    }
    if(!Frame.Ok||Frame.Grid!=512||Frame.Extent<=0||Frame.Span<=0)
    {
        Error=Frame.Status.IsEmpty()?TEXT("Unable to survey this map."):Frame.Status;
        return;
    }
    if(Frame.Span<Frame.Extent)
    {
        if(Current.IsValid())Current->Detail.Store(Frame);
        return;
    }
    Current=MakeShared<FCountyDraftAtlas>();
    Current->Whole.Store(Frame);
    Current->Extent=Frame.Extent;Current->Draft=Draft;
    Current->Opening=Draft.Preset==10?FVector2D(132000.,232000.):FVector2D(Frame.CX,Frame.CY);
    Current->States=Frame.Jobs;Current->Counties=Frame.Farms;Current->Cities=Frame.Towns;
    for(const FCountyShape& Site:Frame.Shapes)
        if(Site.Type==TEXT("survey"))Current->Stats=Site;
        else Current->Sites.Add(Site);
}

void ACountyHUD::WorldSetup()
{
    auto& UI=Setup;
    auto& D=UI.Draft;
    auto* PC=GetOwningPlayerController();
    const auto Surface=Signal(28,31,36),Well=Signal(38,42,49),Line=Signal(68,73,80);
    const auto Accent=Signal(255,190,64),Muted=Signal(185,194,204),Paper=FLinearColor::White;
    const auto Mint=Signal(135,227,190),Blue=Signal(163,226,255);
    const auto Warm=Signal(255,213,135),Ink=Signal(14,19,24),Border=Signal(83,88,97);
    const float MapSize=FMath::Min(ScreenH,ScreenW-580.f);
    const float MX=(ScreenW-MapSize)*.535f,MY=(ScreenH-MapSize)*.5f;
    const float Side=ScreenW-MX-MapSize;
    const float W=FMath::Min(398.f,MX-(MX<323?30:40)),RW=FMath::Min(340.f,Side-(Side<281?30:40));
    const float L=(MX-W)*.5f,R=ScreenW-(Side+RW)*.5f,Bottom=ScreenH-60;
    const float Gap=(ScreenH-750)/5;
    auto Center=[&](const FString& Text,float X,float Y,float Width,float Size,FLinearColor Tint,bool Bold=false)
    {
        Label(Text,X+FMath::Max(2.f,(Width-TextWidth(Text,Size,Bold))*.5f),Y,Size,Tint,Width-4,Bold);
    };
    auto RightText=[&](const FString& Text,float End,float Y,float Size,FLinearColor Tint,bool Bold=false)
    {Label(Text,End-TextWidth(Text,Size,Bold),Y,Size,Tint,0,Bold);};
    auto Hit=[&](float X,float Y,float Width,float H)
    {
        if(!bClick||!Hover(X,Y,Width,H))return false;
        bClick=false;return true;
    };
    auto Section=[&](const FString& Text,float X,float Y,float Width)
    {
        Label(Text,X,Y+5,13,Muted,Width,true);
        float Used=TextWidth(Text,13,true)+12;
        if(Used<Width)Box(X+Used,Y+11,Width-Used,1,Line);
    };
    auto LinkButton=[&](const FString& Text,float End,float Y,float Width)
    {
        RightText(Text,End,Y+5,14,Hover(End-Width,Y,Width,24)?Paper:Warm);
        return Hit(End-Width,Y,Width,24);
    };
    auto PressButton=[&](const FString& Text,float X,float Y,float Width,float H,bool Active=false,bool Enabled=true)
    {
        bool Hot=Enabled&&Hover(X,Y,Width,H);
        Box(X,Y,Width,H,!Enabled?Well:Active?Accent:Hot?Border:Line);
        Center(Text,X,Y+(H-14)*.5f,Width,14,!Enabled?Muted:Active?Ink:Paper,true);
        return Enabled&&Hit(X,Y,Width,H);
    };
    auto Choice=[&](const FString& Text,float X,float Y,float Width,float H,bool Active)
    {
        Box(X,Y,Width,H,Active?Line:Hover(X,Y,Width,H)?Border:Well);
        if(Active)Box(X,Y+H-2,Width,2,Accent);
        Center(Text,X,Y+(H-14)*.5f,Width,14,Active?Paper:Muted,Active);
        return Hit(X,Y,Width,H);
    };
    auto Marker=[&](float X,float Y,float Radius,bool Seat)
    {
        Box(X-Radius-2,Y-Radius-2,2*Radius+4,2*Radius+4,Ink);
        Box(X-Radius,Y-Radius,2*Radius,2*Radius,Mint);
        if(Seat)Box(X-Radius*.5f,Y-Radius*.5f,Radius,Radius,Ink);
    };
    auto Key=[&](const FKey& K){return PC->WasInputKeyJustPressed(K);};
    auto Held=[&](const FKey& K){return PC->IsInputKeyDown(K);};
    auto RecipeCode=[&]()->FString{return D.Preset==10?FString(AlpineRecipe()):D.Code();};
    auto Tell=[&](FString Value){UI.Notice=MoveTemp(Value);UI.NoticeUntil=Elapsed+3.;};
    auto Fit=[&](){UI.Center=FVector2D(.5,.5);UI.Zoom=1;};
    auto ClampView=[&]()
    {
        const double Edge=.5/UI.Zoom;
        UI.Center.X=FMath::Clamp(UI.Center.X,Edge,1.-Edge);
        UI.Center.Y=FMath::Clamp(UI.Center.Y,Edge,1.-Edge);
        UI.Due=Elapsed+.28;
    };
    auto FreshSeed=[&]()
    {
        FString Value;
        do Value=FString::Printf(TEXT("%06d"),FMath::RandRange(0,999999));while(Value==D.Seed);
        D.Read(Value);UI.Text=D.Seed;UI.Entry=0;
    };
    if(UI.bInit)
    {
        D=FCountyDraft{};
        if(!bTest){if(County.Seed.StartsWith(TEXT("PCW")))D.Read(County.Seed);FreshSeed();}
        UI.Text=D.Seed;UI.bInit=false;
    }
    auto Changed=[&](bool KeepStart=false)
    {
        if(!KeepStart){UI.bStart=false;UI.StartLabel.Empty();}
        UI.ProbeToken.Reset();UI.ProbeLabel.Reset();UI.Probe=FVector2D(-1,-1);UI.bPicking=false;
        UI.Current.Reset();UI.Pending.Empty();UI.Error.Empty();UI.Match=0;UI.Due=Elapsed+.38;
    };
    auto Retune=[&](bool KeepStart=false)
    {
        // PCW20 and PCW21 both support every tuner. Older survey codes
        // need a fresh recipe and a new starting point when edited.
        if(!D.Legacy.IsEmpty()){D.UseCurrent();KeepStart=false;}
        Changed(KeepStart);
    };
    auto Cancel=[&]()
    {
        // Discard the potentially large generated atlas in the simulation
        // process even if the player stays in the current county.
        FCountyOrder Release;
        Release.Action=TEXT("worldpreview");Release.Kind=TEXT("release");
        Queue.Add(MoveTemp(Release));
        UI.Close();
    };
    auto ApplyText=[&]()
    {
        if(!D.Read(UI.Text)){Tell(TEXT("Enter a seed or a PCW world code."));return;}
        UI.Text=D.Seed;UI.Entry=0;Changed();
    };
    auto Create=[&]()
    {
        if(!UI.Current.IsValid()||!Link.Ready()||!County.Network.IsEmpty())
        {
            Tell(TEXT("Disconnect before changing worlds."));return;
        }
        if(!UI.bRegional && D.Roads && D.Preset>=2 && D.Preset<10)
        {
            UI.bRegional=true;UI.bConfirm=UI.bComplete=UI.bPicking=false;
            UI.Pending.Reset();UI.ProbeToken.Reset();UI.Error.Reset();UI.Progress=0;UI.Due=0;
            UI.ProgressText=TEXT("Checking settlements and river crossings.");
            return;
        }
        const bool Custom=UI.bStart&&D.Preset!=0&&D.Preset!=11;
        Action(TEXT("new"),D.Preset==10&&Custom?TEXT("MT"):Codes[D.Preset]);
        if(Queue.IsEmpty()||Queue.Last().Action!=TEXT("new")){Tell(TEXT("Wait for the current request."));return;}
        auto& Request=Queue.Last();
        Request.Seed=RecipeCode();
        if(Custom){Request.X=UI.Start.X;Request.Y=UI.Start.Y;Request.Value=1;}
        UI.bCreating=true;UI.Close();
    };
    bOver=true;
    Box(0,0,ScreenW,ScreenH,Ink);
    if(UI.bRegional)
    {
        constexpr float Size=490;
        const float X=(ScreenW-1028)*.5f,Y=(ScreenH-522)*.5f,A=X+16,B=Y+16,TX=X+546,TY=Y+46;
        FrameBox(X,Y,1028,522);
        const int32 Mask=(UI.bCounties?1:0)|(UI.bStates?2:0);
        const auto& Atlas=*UI.Current;
        if(UTexture2D* Pic=UI.Current->Whole.Get(Mask))
            DrawTexture(Pic,A*Unit,B*Unit,Size*Unit,Size*Unit,0,0,1,1,Paper,BLEND_Opaque);
        if(UI.bCities)for(const auto& Site:Atlas.Sites)if(Site.Color==2)
            Marker(A+Site.X/Atlas.Extent*Size,B+Size-Site.Y/Atlas.Extent*Size,3,true);
        FVector2D P=(UI.bStart?UI.Start:Atlas.Opening)/Atlas.Extent;
        float SX=A+P.X*Size,SY=B+Size-P.Y*Size;
        Box(SX-10,SY-10,20,20,Ink);Box(SX-7,SY-7,14,14,Accent);Box(SX-3,SY-3,6,6,Ink);
        Icon(TEXT("crest"),TX,TY,32,Accent);
        Label(TEXT("NEW WORLD   /   ")+FString(Names[D.Preset]).ToUpper(),TX+44,TY+8,15,Accent,398,true);
        bool Busy=UI.Error.IsEmpty();
        Label(Busy?TEXT("Building roads and farms"):TEXT("Survey interrupted"),TX,TY+60,30,Paper,442,true);
        Label(RecipeCode(),TX,TY+110,14,Muted,442);
        Box(TX,TY+159,442,1,Line);
        if(Busy)
        {
            Label(UI.ProgressText,TX,TY+194,16,Paper,386);
            RightText(FString::Printf(TEXT("%d%%"),FMath::FloorToInt32(UI.Progress*100)),TX+442,TY+194,18,Accent,true);
            Box(TX,TY+229,442,7,Well);Box(TX,TY+229,442*UI.Progress,7,Accent);
            Label(FString::Printf(TEXT("%d settlement sites   /   %d county seats"),Atlas.Cities,Atlas.Counties),TX,TY+256,16,Muted);
            Label(TEXT("Gravel lanes link outlying farms to public roads."),TX,TY+320,16,Paper);
            Label(TEXT("Open Farms to visit a holding and inspect its fields."),TX,TY+347,15,Muted);
        }
        else
        {
            Paragraph(UI.Error,TX,TY+181,442,3,16);
            Label(TEXT("Go back to retry or choose No roads."),TX,TY+246,16,Paper);
            Label(TEXT("Your current world is unchanged."),TX,TY+275,16,Muted);
        }
        Label(UI.bStart?UI.StartLabel:TEXT("Starting view"),TX+200,TY+409,15,Warm,242);
        if(Key(EKeys::Escape)||PressButton(TEXT("Back to setup"),TX,TY+398,186,40))
        {
            FCountyOrder CancelPlan;CancelPlan.Action=TEXT("worldpreview");CancelPlan.Kind=TEXT("cancel");
            Queue.Add(MoveTemp(CancelPlan));
            UI.bComplete=UI.bRegional=false;UI.Pending.Empty();UI.Error.Empty();return;
        }
        if(UI.bComplete){Create();return;}
        if(Busy&&UI.Pending.IsEmpty()&&Elapsed>=UI.Due&&Link.Ready()&&!Link.IsBusy()&&Queue.IsEmpty())
        {
            FCountyOrder Plan;Plan.Action=TEXT("worldpreview");Plan.Kind=TEXT("regional");Plan.Seed=RecipeCode();
            Plan.Name=UI.Pending=FString::FromInt(++UI.Serial);UI.Due=Elapsed+.12;Queue.Add(MoveTemp(Plan));
        }
        return;
    }
    Box(0,0,MX,ScreenH,Surface);Box(MX+MapSize,0,Side,ScreenH,Surface);
    const bool Confirm=UI.bConfirm,ConfirmClick=bClick&&Confirm;
    if(Confirm){bClick=false;UI.Entry=0;}
    bool EnterSearch=false;
    if(!Confirm&&Key(EKeys::Escape))
    {
        if(UI.Entry){UI.Entry=0;UI.Text=D.Seed;}
        else Cancel();
        return;
    }
    if(UI.Entry)
    {
        FString& Input=UI.Entry==1?UI.Text:UI.Search;
        const bool Ctrl=Held(EKeys::LeftControl)||Held(EKeys::RightControl);
        const FString Old=Input;
        if(Ctrl&&Key(EKeys::V)){FPlatformApplicationMisc::ClipboardPaste(Input);Input=Input.TrimStartAndEnd().Left(64);}
        else if(Ctrl&&Key(EKeys::C))FPlatformApplicationMisc::ClipboardCopy(*Input);
        else if(Ctrl&&Key(EKeys::A))Input.Reset();
        else if(Key(EKeys::Enter))
        {
            if(UI.Entry==1)ApplyText();
            else {UI.Entry=0;EnterSearch=true;}
        }
        else if(Key(EKeys::BackSpace)&&!Input.IsEmpty())Input.LeftChopInline(1);
        else if(!Ctrl&&Input.Len()<64)
        {
            const FKey Keys[]={EKeys::Zero,EKeys::One,EKeys::Two,EKeys::Three,EKeys::Four,EKeys::Five,EKeys::Six,EKeys::Seven,EKeys::Eight,EKeys::Nine};
            const FKey Pad[]={EKeys::NumPadZero,EKeys::NumPadOne,EKeys::NumPadTwo,EKeys::NumPadThree,EKeys::NumPadFour,EKeys::NumPadFive,EKeys::NumPadSix,EKeys::NumPadSeven,EKeys::NumPadEight,EKeys::NumPadNine};
            for(int32 I=0;I<10;++I)if(Key(Keys[I])||Key(Pad[I]))Input.AppendChar('0'+I);
            for(TCHAR C='A';C<='Z';++C)if(Key(FKey(FName(*FString::Chr(C)))))Input.AppendChar(C);
            if(Key(EKeys::Hyphen))Input.AppendChar('-');
            if(UI.Entry==2&&Key(EKeys::SpaceBar))Input.AppendChar(' ');
        }
        if(UI.Entry==2&&Old!=Input)UI.Match=0;
    }
    auto Field=[&](int32 Id,const FString& Value,const TCHAR* Placeholder,float X,float Y,float Width)
    {
        Box(X,Y,Width,30,Well);
        if(Hover(X,Y,Width,30)&&bClick){UI.Entry=Id;bClick=false;}
        if(UI.Entry==Id)Box(X,Y+28,Width,2,Accent);
        const bool Active=UI.Entry==Id;
        FString Display=Active?Value.Right(int32(Width/8)-3)+TEXT("|"):Value;
        Label(Display.IsEmpty()?FString(Placeholder):Display,X+9,Y+7,14,Active?Accent:Muted,Width-16);
    };
    Icon(TEXT("crest"),L,19,38,Accent);
    Label(TEXT("New world"),L+50,16,24,Paper,W-50,true);
    const float Miles=UI.Current?UI.Current->Extent/1609.344:D.Miles();
    Label(FString::Printf(TEXT("%.0f x %.0f miles"),Miles,Miles),L+50,43,15,Muted);
    if(LinkButton(UI.bPresets?TEXT("Close"):TEXT("Presets"),L+W,17,64))UI.bPresets=!UI.bPresets;
    float Y=77+Gap;
    Section(TEXT("SEED OR WORLD CODE"),L,Y,W-88);
    if(LinkButton(TEXT("New seed"),L+W,Y,80)){FreshSeed();Changed();}
    Y+=29;
    Field(1,UI.Text,TEXT("Six-digit seed or PCW code"),L,Y,W-98);
    bool PendingSeed=UI.Text!=D.Seed;
    if(PendingSeed)
    {
        if(PressButton(TEXT("Apply"),L+W-91,Y,91,31,true))ApplyText();
    }
    else if(PressButton(TEXT("Copy code"),L+W-91,Y,91,31))
    {
        FPlatformApplicationMisc::ClipboardCopy(*RecipeCode());Tell(TEXT("World code copied"));
    }
    FString Hint=PendingSeed?UI.Text:RecipeCode();
    if(PendingSeed&&!Hint.StartsWith(TEXT("PCW")))Hint=FString::Printf(TEXT("Apply six digits or a PCW1-PCW%d code."),FCountyDraft::CurrentVersion);
    if(UI.NoticeUntil>Elapsed)Hint=UI.Notice;
    if(TextWidth(Hint,13)>W)
    {
        int32 Split=Hint.Find(TEXT("-A"));if(Split<12)Split=Hint.Len()/2;
        Label(Hint.Left(Split),L,Y+34,13,Muted,W);Label(Hint.Mid(Split),L,Y+50,13,Muted,W);
    }
    else Label(Hint,L,Y+37,13,Warm,W);
    Y+=69+Gap;
    const bool Editable=D.Preset>=2&&D.Preset<10;
    if(!Held(EKeys::LeftMouseButton))UI.Slider=-1;
    auto Tune=[&](const TCHAR* Text,int32 Index,float Row)
    {
        bool Available=Editable||D.Preset==10;
        Label(Text,L,Row+7,15,Available?Paper:Muted);
        if(!Editable||((Index==3||Index==10)&&!D.Coastal()))
        {
            RightText(Editable?TEXT("Inland landscape"):TEXT("Fixed landscape"),L+W,Row+8,14,Muted);return;
        }
        float X=L+72,Track=W-116;
        if(Hit(X-6,Row+3,Track+12,24)){UI.Slider=Index;UI.Entry=0;}
        int32& Value=D.Factors[Index];
        if(UI.Slider==Index)
        {
            const int32 Update=FMath::Clamp(FMath::RoundToInt32((Mouse.X-X)*100/Track),0,100);
            if(Update!=Value){Value=Update;Retune();}
        }
        float Fill=Track*Value/100;
        Box(X,Row+14,Track,3,Line);Box(X,Row+14,Fill,3,Accent);Box(X+Track*.5,Row+11,1,10,Muted);
        Box(X+Fill-5,Row+9,10,13,Paper);
        RightText(FString::FromInt(Value),L+W,Row+7,15,Paper);
    };
    if(UI.bPresets)
    {
        Section(TEXT("QUICK START"),L,Y,W);
        const int32 Presets[]={0,1,10,11};
        for(int32 I=0;I<UE_ARRAY_COUNT(Presets);++I)
        {
            const int32 Id=Presets[I];
            if(PressButton(Names[Id],L,Y+33+I*42,W,36,D.Preset==Id))
            {
                D=FCountyDraft{};if(Id==10)D.Read(AlpineRecipe());
                D.Preset=Id;UI.Text=D.Seed;UI.Entry=0;UI.bPresets=UI.bAdvanced=false;Changed();Fit();
            }
        }
        Paragraph(TEXT("Explore the bridge, twin tunnel entrances and mountain highway in Granite Narrows."),L,Y+211,W,5,14);
    }
    else
    {
        int32 Modified=0;
        for(int32 I=4;I<11;++I)if(D.Factors[I]!=50)++Modified;
        if(Choice(TEXT("Landscape"),L,Y,W*.5f,26,!UI.bAdvanced))UI.bAdvanced=false;
        if(Choice(Modified?FString::Printf(TEXT("Advanced  /  %d"),Modified):FString(TEXT("Advanced")),L+W*.5f,Y,W*.5f,26,UI.bAdvanced))UI.bAdvanced=true;
        if(!UI.bAdvanced)
        {
            float Col=(W+6)*.5f;
            for(int32 I=0;I<8;++I)
            {
                float PX=L+(I%2)*Col,PY=Y+28+(I/2)*30;
                bool Chosen=D.Preset==I+2;
                if(Chosen)Box(PX,PY,Col-6,28,Signal(50,45,37));
                if(!Chosen&&Hit(PX,PY,Col-6,28))
                {
                    D.Preset=I+2;D.UseCurrent();for(int32& Amount:D.Factors)Amount=50;
                    UI.Text=D.Seed;UI.Entry=0;Changed();
                }
                Box(PX+7,PY+8,12,12,Chosen?Accent:Border);Box(PX+9,PY+10,8,8,Surface);
                if(Chosen)Box(PX+11,PY+12,4,4,Accent);
                Label(Names[I+2],PX+27,PY+6,15,Chosen?Warm:Paper,Col-33,Chosen);
            }
            float TerrainY=Y+158+Gap;
            Section(TEXT("TERRAIN"),L,TerrainY,W-74);
            if(LinkButton(TEXT("Reset all"),L+W,TerrainY,70)&&Editable)
            {
                for(int32& Amount:D.Factors)Amount=50;
                Retune();
            }
            for(int32 I=0;I<4;++I)Tune(Tuners[I],I,TerrainY+27+I*30);
        }
        else
        {
            static const TCHAR* const Effects[]={TEXT("Raise hills and mountain peaks."),TEXT("Add smaller ridges and hollows."),
                TEXT("Widen valleys and soften steep banks."),TEXT("Darken grass and enrich the soil."),TEXT("Increase the area covered by trees."),
                TEXT("Spread marshes across low banks."),TEXT("Shape smaller bays and headlands.")};
            static const TCHAR* const Hints[]={TEXT("Watch peak elevation in the overview."),TEXT("Zoom in on a slope to see the detail."),
                TEXT("Zoom in on a river bend."),TEXT("Use the Fertility layer to compare."),TEXT("Look for darker patches on the map."),
                TEXT("Inspect a sheltered shore or floodplain."),TEXT("Follow the edges of islands and coasts.")};
            if(!D.Coastal()&&UI.AdvancedIndex==6)UI.AdvancedIndex=0;
            for(int32 I=0;I<7;++I)
            {
                float Row=Y+34+I*25;
                bool Available=I!=6||D.Coastal();
                if(Available&&Hit(L,Row,W,25))UI.AdvancedIndex=I;
                bool Active=UI.AdvancedIndex==I;
                if(Active){Box(L,Row,W,25,Signal(50,45,37));Box(L,Row,3,25,Accent);}
                Label(Tuners[4+I],L+10,Row+5,15,!Available?Muted:Active?Warm:Paper,W-105,Active);
                RightText(Available?FString::FromInt(D.Factors[4+I]):FString(TEXT("Inland map")),L+W-10,Row+5,14,Muted);
            }
            int32 Selected=UI.AdvancedIndex+4;
            float Row=Y+215+Gap;
            Section(FString(Tuners[Selected]).ToUpper(),L,Row,W-56);
            if(LinkButton(TEXT("Reset"),L+W,Row,48)&&Editable){D.Factors[Selected]=50;Retune();}
            Tune(TEXT("Strength"),Selected,Row+24);
            Label(Effects[UI.AdvancedIndex],L,Row+54,14,Paper,W);Label(Hints[UI.AdvancedIndex],L,Row+73,14,Muted,W);
        }
    }
    Y+=318+2*Gap;
    Section(TEXT("WORLD SETTINGS"),L,Y,W);
    if(Editable)
    {
        if(D.Version<FCountyDraft::CurrentVersion)
        {
            if(LinkButton(FString::Printf(TEXT("Use PCW%d"),FCountyDraft::CurrentVersion),L+W,Y+29,115))
            {
                D.UseCurrent();Changed();
            }
            Label(TEXT("Legacy landscape"),L,Y+34,14,Muted);
        }
        else Label(TEXT("Dry land sets state and county counts."),L,Y+34,14,Muted,W);
        auto Option=[&](const TCHAR* HeadingName,const TCHAR* A,const TCHAR* B,bool FirstActive,float Row)
        {
            Label(HeadingName,L,Row+7,15,Paper);
            float SpanW=FMath::Min(220.f,W-82),X=L+W-SpanW;
            bool Left=Choice(A,X,Row,SpanW*.45f,30,FirstActive);
            bool Right=Choice(B,X+SpanW*.45f,Row,SpanW*.55f,30,!FirstActive);
            return !PendingSeed&&(FirstActive?Right:Left);
        };
        if(Option(TEXT("Roads"),TEXT("Regional"),TEXT("No roads"),D.Roads,Y+68)){D.Roads=!D.Roads;Retune(true);}
        if(Option(TEXT("Farmland"),TEXT("Organic"),TEXT("Unrestricted"),!D.Unrestricted,Y+107)){D.Unrestricted=!D.Unrestricted;Retune(true);}
        Label(D.Unrestricted?TEXT("Soil has little effect on urban growth."):TEXT("Growth favors vacant lots and poorer soil."),L,Y+144,14,Muted,W);
    }
    else
    {
        Label(Names[D.Preset],L,Y+34,17,Warm,W,true);
        if(D.Preset==11)
            Paragraph(TEXT("Start above the bridge. Use Next overlook to visit the tunnel and winding roads."),L,Y+63,W,4,14);
        else Label(TEXT("Choose a landscape to edit its recipe."),L,Y+66,14,Muted,W);
    }
    Label(TEXT("World overview"),R,17,22,Paper,RW-36,true);
    Label(FText::AsNumber(FMath::RoundToInt(Miles*Miles)).ToString()+TEXT(" sq mi total"),R,43,15,Muted);
    Icon(TEXT("map"),R+RW-34,23,30,Accent);
    const float RG=(ScreenH-750)/4;
    Y=77+RG;
    const float FH=FMath::Min(23.f,21+RG/5);
    if(UI.Current)
    {
        const auto& Survey=UI.Current->Stats;
        const double Fresh=FMath::Max(0.,1.-Survey.X-Survey.Y);
        auto Land=Signal(150,191,113),Sea=Signal(68,134,184),Water=Signal(112,203,227);
        Box(R,Y,RW,7,Water);Box(R,Y,RW*(Survey.X+Survey.Y),7,Sea);Box(R,Y,RW*Survey.X,7,Land);
        Y+=16;
        auto Fact=[&](const TCHAR* Name,FString Value,FLinearColor Color)
        {
            bool Swatch=Color!=Paper;
            if(Swatch)Box(R,Y+7,7,7,Color);
            Label(Name,R+(Swatch?16:0),Y+3,14,Muted);
            RightText(Value,R+RW,Y+3,14,Paper,true);Y+=FH;
        };
        Fact(TEXT("Land"),FText::AsNumber(FMath::RoundToInt(Survey.Y2)).ToString()+FString::Printf(TEXT(" sq mi  /  %.1f%%"),100*Survey.X),Land);
        Fact(TEXT("Ocean"),FString::Printf(TEXT("%.1f%%"),100*Survey.Y),Sea);
        Fact(TEXT("Lakes and rivers"),FString::Printf(TEXT("%.1f%%"),100*Fresh),Water);
        Y+=5;
        Fact(TEXT("Highest peak"),FText::AsNumber(FMath::RoundToInt(Survey.Z)).ToString()+TEXT(" m"),Paper);
        Fact(TEXT("Mean fertility"),(D.Preset<2||D.Preset==11)?FString(TEXT("No survey")):FString::Printf(TEXT("%.0f / 100"),Survey.X2),Paper);
    }
    else {Box(R,Y,RW,7,Well);Label(UI.Error.IsEmpty()?TEXT("Surveying land and water."):TEXT("Survey unavailable"),R,Y+21,15,Muted);Y+=21+5*FH;}
    auto Total=[&](int32 Col,FString Name,int32 Count,FLinearColor Color)
    {
        const float Width=RW/3,X=R+Col*Width;
        if(Col>0)Box(X,Y+10,1,30,Line);
        Center(UI.Current?FText::AsNumber(Count).ToString():FString(TEXT("-")),X,Y+6,Width,18,Color,true);
        Center(Name,X,Y+26,Width,14,Muted);
    };
    Total(0,TEXT("States"),UI.Current?UI.Current->States:0,Blue);
    Total(1,TEXT("Counties"),UI.Current?UI.Current->Counties:0,Warm);
    Total(2,TEXT("Sites"),UI.Current?UI.Current->Cities:0,Mint);
    Y=253+2*RG;Section(TEXT("MAP LAYERS"),R,Y,RW);Y+=28;
    auto Layer=[&](const TCHAR* Text,const TCHAR* Glyph,bool& Enabled,FLinearColor Tint)
    {
        if(Hit(R,Y,RW,27))Enabled=!Enabled;
        Icon(Glyph,R,Y+4,19,Enabled?Tint:Muted);Label(Text,R+30,Y+6,15,Paper);
        Box(R+RW-18,Y+5,16,16,Enabled?Accent:Border);
        if(Enabled)Icon(TEXT("check"),R+RW-17,Y+6,14,Ink);else Box(R+RW-17,Y+6,14,14,Surface);
        Y+=27;
    };
    Layer(TEXT("Fertility"),TEXT("farms"),UI.bSoil,Warm);Layer(TEXT("State lines"),TEXT("map"),UI.bStates,Blue);
    Layer(TEXT("County lines"),TEXT("boundaries"),UI.bCounties,Warm);Layer(TEXT("Surveyed sites"),TEXT("cities"),UI.bCities,Warm);
    if(UI.bSoil)
    {
        const FLinearColor Ramp[]={Signal(158,67,38),Signal(222,146,72),Signal(248,220,129),Signal(166,194,91),Signal(66,150,86),Signal(13,86,71)};
        for(int32 I=0;I<50;++I)Box(R+I*RW/50,Y+10,RW/50+1,8,FMath::Lerp(Ramp[I/10],Ramp[I/10+1],(I%10)/10.f));
        Label(TEXT("0  Low"),R,Y+24,13,Muted);RightText(TEXT("Rich  100"),R+RW,Y+24,13,Muted);
    }
    else if(UI.bCities)
    {
        Marker(R+8,Y+16,6,true);Label(TEXT("County seat"),R+22,Y+9,14,Paper);
        Marker(R+RW*.54f,Y+16,4,false);Label(TEXT("Other sites"),R+RW*.54f+14,Y+9,14,Paper);
        Label(UI.bStates?TEXT("Hover for state land and water totals."):TEXT("Zoom in for villages and hamlets."),R,Y+30,14,Muted,RW);
    }
    Y=445+3*RG;
    auto Choose=[&](FVector2D Location,FString Description,bool Locate)
    {
        UI.Start=Location;UI.StartLabel=Description;UI.bStart=true;UI.Entry=0;
        if(Locate)
        {
            UI.Center=Location/UI.Current->Extent;UI.Zoom=16;
            if(UI.Pinned)UI.Split=.15;
            ClampView();
        }
    };
    if(!UI.Pinned && UI.Current && D.Preset>=2 && D.Preset!=11)
    {
        Section(TEXT("COUNTY FINDER"),R,Y,RW-70);
        if(LinkButton(TEXT("Pin map"),R+RW,Y,68)){UI.Pinned=UI.Current;UI.Split=.5;UI.Entry=0;}
        Y+=30;
        Field(2,UI.Search,TEXT("Search counties or seats"),R,Y,RW);
        TArray<const FCountyShape*> Found;
        if(!UI.Search.IsEmpty())for(const auto& Site:UI.Current->Sites)
            if(Site.Color==2&&Site.Type.Contains(UI.Search))Found.Add(&Site);
        if(!Found.IsEmpty())
        {
            Y+=34;
            const float Pad=Found.Num()>1?30:0;
            if(Pad&&PressButton(TEXT("<"),R,Y,26,42))--UI.Match;
            if(Pad&&PressButton(TEXT(">"),R+RW-26,Y,26,42))++UI.Match;
            UI.Match=(UI.Match+Found.Num())%Found.Num();
            const auto& Site=*Found[UI.Match];
            FString Seat,CountyName;
            Site.Type.Split(TEXT("\t"),&Seat,&CountyName);
            Box(R+Pad,Y,RW-Pad*2,42,Well);
            Center(CountyName,R+Pad,Y+3,RW-Pad*2,14,Paper,true);
            Center(Seat+(Pad?FString::Printf(TEXT("  %d / %d"),UI.Match+1,Found.Num()):FString()),R+Pad,Y+23,RW-Pad*2,13,Mint);
            if(Hit(R+Pad,Y,RW-Pad*2,42)||EnterSearch)Choose(FVector2D(Site.X,Site.Y),Seat,true);
        }
        else Label(UI.Search.IsEmpty()?TEXT("Choose a result to start at its seat."):TEXT("No matching counties or seats."),R,Y+38,14,Muted,RW);
    }
    else
    {
        Section(TEXT("COMPARE"),R,Y,RW);Y+=30;
        if(!UI.Pinned)
        {
            if(PressButton(TEXT("Pin current map"),R,Y,RW,33,false,UI.Current.IsValid())){UI.Pinned=UI.Current;UI.Split=.5;}
            Label(TEXT("Pin this view to compare seeds or"),R,Y+44,14,Muted);
            Label(TEXT("adjust terrain side by side."),R,Y+64,14,Muted);
        }
        else
        {
            if(PressButton(TEXT("Restore"),R,Y,(RW-8)/2,33))
            {
                D=UI.Pinned->Draft;UI.Text=D.Seed;Changed();UI.Entry=0;UI.Search.Empty();
            }
            if(PressButton(TEXT("Unpin"),R+(RW+8)/2,Y,(RW-8)/2,33))UI.Pinned.Reset();
            Label(TEXT("Drag the divider to compare."),R,Y+44,14,Muted);
            Label(TEXT("Create uses the right side."),R,Y+64,14,Muted);
        }
    }
    const bool OnMap=!Confirm&&Hover(MX,MY,MapSize,MapSize);
    const FVector2D UV((Mouse.X-MX)/MapSize,1.-(Mouse.Y-MY)/MapSize),Mid(.5,.5);
    auto ZoomAt=[&](double Factor,const FVector2D& Around)
    {
        const double Old=UI.Zoom;
        UI.Zoom=FMath::Clamp(UI.Zoom*Factor,1.,16.);
        UI.Center+=(Around-Mid)*(1./Old-1./UI.Zoom);
        ClampView();
    };
    if(OnMap&&Key(EKeys::MouseScrollUp))ZoomAt(1.25,UV);
    if(OnMap&&Key(EKeys::MouseScrollDown))ZoomAt(.8,UV);
    if(OnMap&&(bClick||Key(EKeys::RightMouseButton)||Key(EKeys::MiddleMouseButton)))
    {
        UI.Entry=0;UI.Pointer=UV;UI.Press=Mouse;
        UI.Drag=bClick?(UI.Pinned&&FMath::Abs(UV.X-UI.Split)*MapSize<17?1:3):2;
        bClick=false;
    }
    const bool Pick=OnMap&&UI.Drag==3&&PC->WasInputKeyJustReleased(EKeys::LeftMouseButton)&&FVector2D::Distance(UI.Press,Mouse)<4.;
    if(!Held(EKeys::LeftMouseButton)&&!Held(EKeys::RightMouseButton)&&!Held(EKeys::MiddleMouseButton))UI.Drag=0;
    if(UI.Drag==1)UI.Split=FMath::Clamp(UV.X,.08,.92);
    if(UI.Drag==3&&FVector2D::Distance(UI.Press,Mouse)>=4.)UI.Drag=2;
    if(UI.Drag==2&&UI.Pointer!=UV)
    {
        UI.Center+=(UI.Pointer-UV)/UI.Zoom;
        UI.Pointer=UV;ClampView();
    }
    Y=ScreenH-191;
    Section(TEXT("NAVIGATION"),R,Y,RW);Y+=29;
    if(PressButton(TEXT("-"),R,Y,34,30,false,UI.Zoom>1))ZoomAt(.5,Mid);
    Center(FString::SanitizeFloat(UI.Zoom,0).Left(4)+TEXT("x"),R+34,Y+7,60,15,Paper,true);
    if(PressButton(TEXT("+"),R+94,Y,34,30,false,UI.Zoom<16))ZoomAt(2,Mid);
    if(PressButton(TEXT("Fit map"),R+RW-92,Y,92,30))Fit();
    Label(TEXT("Scroll to zoom   /   Drag to pan"),R,Y+40,14,Muted,RW);
    if(UI.bStart)
    {
        Label(UI.StartLabel,R,Y+62,14,Warm,RW-54,true);
        if(LinkButton(TEXT("Reset"),R+RW,Y+57,52))UI.bStart=false;
    }
    else Label(D.Preset==11?TEXT("Starts at the highway bridge."):D.Preset>=2&&UI.bCounties&&!UI.Pinned?TEXT("Click land to start at its county seat."):TEXT("Click a site to start there."),R,Y+62,14,Muted,RW);
    Box(R,Bottom-16,RW,1,Line);
    if(PressButton(TEXT("Locate starting point"),R,Bottom,RW,40,false,UI.Current.IsValid()))
    {
        UI.Center=(UI.bStart?UI.Start:UI.Current->Opening)/UI.Current->Extent;UI.Zoom=8;
        if(UI.Pinned)UI.Split=.15;
        ClampView();
    }
    const int32 AtlasMask=(UI.bCounties?1:0)|(UI.bStates?2:0)|(UI.bCities&&UI.Zoom>=8?4:0)|(UI.bSoil?8:0);
    Box(MX-1,MY-1,MapSize+2,MapSize+2,Line);Box(MX,MY,MapSize,MapSize,Well);
    auto Slice=[&](FCountyDraftAtlas& Atlas,double Left,double Right,bool Active)
    {
        auto& Tile=UI.Zoom>1&&Atlas.Cached(UI)?Atlas.Detail:Atlas.Whole;
        const double Scale=Tile.Zoom/UI.Zoom;
        const double U=(UI.Center.X-.5/UI.Zoom-Tile.Min.X)*Tile.Zoom;
        const double V=1.-(UI.Center.Y+.5/UI.Zoom-Tile.Min.Y)*Tile.Zoom;
        if(UTexture2D* Raster=Tile.Get(AtlasMask))
            DrawTexture(Raster,(MX+MapSize*Left)*Unit,MY*Unit,MapSize*(Right-Left)*Unit,MapSize*Unit,
                U+Scale*Left,V,Scale*(Right-Left),Scale,FLinearColor::White,BLEND_Opaque);
        const FVector2D At=UI.Center+(UV-Mid)/UI.Zoom;
        auto Screen=[&](double East,double North)
        {
            const FVector2D Local=(FVector2D(East,North)/Atlas.Extent-UI.Center)*UI.Zoom;
            return FVector2D(MX+MapSize*(.5+Local.X),MY+MapSize*(.5-Local.Y));
        };
        auto Visible=[&](FVector2D P,double Margin)
        {
            return P.X>MX+Left*MapSize+Margin&&P.X<MX+Right*MapSize-Margin&&P.Y>MY+Margin&&P.Y<MY+MapSize-Margin;
        };
        const FCountyShape* Nearest=nullptr;
        double Distance=10;
        for(const auto& Site:Atlas.Sites)
        {
            bool State=Site.Color==3,Seat=Site.Color==2;
            if(State?!UI.bStates:(!UI.bCities||(!Seat&&UI.Zoom<2)))continue;
            auto Position=Screen(Site.X,Site.Y);
            if(!Visible(Position,State?34.:5.))continue;
            if(State)
            {
                Box(Position.X-36,Position.Y-9,72,18,Surface);Label(Site.Type,Position.X-32,Position.Y-7,12,Blue,65);
            }
            else
            {
                Marker(Position.X,Position.Y,Seat?4:3,Seat);
            }
            double Delta=FVector2D::Distance(Position,Mouse);
            if(Delta<Distance){Distance=Delta;Nearest=&Site;}
        }
        auto Opening=Active&&UI.bStart?UI.Start:Atlas.Opening;
        auto Mark=Screen(Opening.X,Opening.Y);
        if(Visible(Mark,12))
        {
            Box(Mark.X-10,Mark.Y-10,20,20,Ink);Box(Mark.X-7,Mark.Y-7,14,14,Accent);Box(Mark.X-3,Mark.Y-3,6,6,Ink);
        }
        if(OnMap&&UV.X>=Left&&UV.X<Right&&!UI.Drag)
        {
            FVector2D Location=At*Atlas.Extent;
            FString Description,Title,StateDetail;
            if(Nearest&&Nearest->Color!=3)
            {
                Location=FVector2D(Nearest->X,Nearest->Y);
                Nearest->Type.Split(TEXT("\t"),&Title,&Description);
                if(Nearest->Color==2)Title+=TEXT("   /   County seat");
                Description+=Active?TEXT("   /   Click to start here"):TEXT("   /   Pinned map");
                if(Pick)
                {
                    if(Active&&D.Preset!=0&&D.Preset!=11)Choose(Location,Title,false);
                    UI.Center=Location/Atlas.Extent;UI.Zoom=16;
                    if(UI.Pinned)UI.Split=Active?.15:.85;
                    ClampView();
                }
            }
            else if(Active&&D.Preset>=2&&D.Preset!=11)
            {
                const bool CustomStart=Pick&&(Held(EKeys::LeftShift)||Held(EKeys::RightShift));
                const bool RequestSeat=Pick&&!CustomStart&&!UI.Pinned&&UI.bCounties;
                const bool Moved=FVector2D::Distance(UI.Probe,Location)*MapSize*UI.Zoom/Atlas.Extent>1;
                if(RequestSeat||(!UI.bPicking&&UI.ProbeToken.IsEmpty()&&Elapsed>=UI.NextProbe&&Moved&&
                    UI.Pending.IsEmpty()&&Queue.IsEmpty()&&Link.Ready()&&!Link.IsBusy()))
                {
                    FCountyOrder Request;
                    Request.Action=TEXT("worldpreview");Request.Seed=RecipeCode();Request.Kind=TEXT("inspect");
                    Request.X=Location.X;Request.Y=Location.Y;
                    Request.Name=UI.ProbeToken=FString::FromInt(++UI.Serial);
                    UI.bPicking=RequestSeat;UI.Probe=Location;UI.NextProbe=Elapsed+.1;
                    Queue.Add(MoveTemp(Request));
                }
                Description=UI.ProbeLabel;
                if(UI.bCities)Title=!UI.ProbeCity.IsEmpty()?UI.ProbeCity:UI.ProbeSeat.IsEmpty()?FString():TEXT("County seat   /   ")+UI.ProbeSeat;
                if(UI.bStates)StateDetail=UI.ProbeState;
                if(CustomStart)Choose(Location,TEXT("Selected point"),false);
            }
            else
            {
                Description=FString::Printf(TEXT("%.2f km E   %.2f km N"),Location.X*.001,Location.Y*.001);
                if(Pick&&Active&&D.Preset==1)Choose(Location,Description,false);
            }
            if(!Description.IsEmpty())
            {
                const float CardWidth=410,CardH=36+(!Title.IsEmpty()?22:0)+(!StateDetail.IsEmpty()?22:0);
                const float TX=FMath::Clamp(float(Mouse.X-CardWidth*.5),MX+5,MX+MapSize-CardWidth-5);
                const float TY=Mouse.Y>MY+MapSize-CardH-23?Mouse.Y-CardH-17:Mouse.Y+17;
                Box(TX,TY,CardWidth,CardH,Surface);
                float Row=TY+9;
                if(!StateDetail.IsEmpty()){Center(StateDetail,TX,Row,CardWidth,14,Blue);Row+=22;}
                if(!Title.IsEmpty()){Center(Title,TX,Row,CardWidth,15,Mint,true);Row+=22;}
                Center(Description,TX,Row,CardWidth,14,Paper);
            }
        }
    };
    if(UI.Pinned)Slice(*UI.Pinned,0,UI.Split,false);
    if(UI.Current)Slice(*UI.Current,UI.Pinned?UI.Split:0,1,true);
    if(UI.Pinned)
    {
        const float Divider=MX+MapSize*UI.Split;
        Box(Divider-1,MY,3,MapSize,Paper);Box(Divider-16,MY+MapSize*.5-18,32,36,Ink);
        Center(TEXT("< >"),Divider-16,MY+MapSize*.5-10,32,18,Paper,true);
    }
    if(!UI.Current)
    {
        float BX=MX+MapSize*.5f-182,BY=MY+MapSize*.5f-29;
        Box(BX,BY,364,58,Surface);
        if(!UI.Error.IsEmpty())
        {
            Paragraph(UI.Error,BX+10,BY+6,255,3,13);
            if(PressButton(TEXT("Retry"),BX+272,BY+11,82,36))UI.Error.Reset();
        }
        else
        {
            Center(TEXT("Generating world..."),BX,BY+19,364,17,Paper,true);
            Box(BX+12+240*FMath::Abs(FMath::Fmod(Elapsed*.85,2.)-1),BY+52,100,3,Accent);
        }
    }
    else
    {
        float Across=(UI.Pinned&&UV.X<UI.Split?UI.Pinned->Extent:UI.Current->Extent)/1609.344/UI.Zoom;
        int32 Scale=Across>=750?100:Across>=300?50:Across>=140?20:Across>=65?10:5;
        float SW=MapSize*Scale/Across;
        const float Row=MY+MapSize-50;
        Box(MX+12,Row,SW+20,38,Surface);
        Box(MX+22,Row+27,SW,2,Paper);
        Center(FString::Printf(TEXT("%d mi"),Scale),MX+12,Row+6,SW+20,14,Paper,true);
        if(UI.Zoom>=4&&!UI.Pinned)
        {
            Box(MX+MapSize-151,Row,139,37,Surface);
            Center(UI.Current->Cached(UI)?FString::Printf(TEXT("%.0f m detail"),UI.Current->Extent/UI.Zoom/512):FString(TEXT("Refining...")),
                MX+MapSize-151,Row+11,139,14,Accent,true);
        }
    }
    if(UI.Pending.IsEmpty()&&UI.Error.IsEmpty()&&Elapsed>=UI.Due&&UI.Slider<0&&UI.Drag==0&&
        (!UI.Current||!UI.Current->Cached(UI))&&Link.Ready()&&!Link.IsBusy()&&Queue.IsEmpty())
    {
        FCountyOrder Request;
        Request.Action=TEXT("worldpreview");Request.Seed=RecipeCode();Request.Kind=D.Preset==10?TEXT("MT"):Codes[D.Preset];
        Request.Name=UI.Pending=FString::FromInt(++UI.Serial);
        Request.Value=UI.Current?UI.Zoom:1;Request.CX=UI.Center.X;Request.CY=UI.Center.Y;
        Queue.Add(MoveTemp(Request));
    }
    Box(L,Bottom-16,W,1,Line);
    if(PressButton(TEXT("Cancel"),L,Bottom,88,40)){Cancel();return;}
    const bool Available=UI.Current.IsValid()&&UI.Text==D.Seed&&!UI.bPicking;
    if(PressButton(TEXT("Create world"),L+98,Bottom,W-98,40,Available,Available))
    {
        if(UI.bFromMenu){Create();return;}
        UI.bConfirm=true;
    }
    if(UI.bConfirm)
    {
        bClick=ConfirmClick;
        Box(0,0,ScreenW,ScreenH,FLinearColor(.001f,.003f,.004f,.68f));
        const float X=ScreenW*.5f-239,Top=ScreenH*.5f-100;
        FrameBox(X,Top,478,200);
        Label(TEXT("Replace the current world?"),X+25,Top+22,23,Paper,432,true);
        Label(TEXT("Unsaved changes to the current world will be lost."),X+25,Top+62,16,Warm,432);
        Label(TEXT("Go back to save your progress before switching."),X+25,Top+88,15,Muted,432);
        if(PressButton(TEXT("Go back"),X+25,Top+132,192,42)||Key(EKeys::Escape))UI.bConfirm=false;
        if(PressButton(TEXT("Replace world"),X+228,Top+132,225,42,true))Create();
    }
}
