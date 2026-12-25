#include "CountyWorldSetup.h"
#include "CountyGame.h"
#include "Engine/Texture2D.h"
#include "HAL/PlatformApplicationMisc.h"
#include "UObject/StrongObjectPtr.h"

namespace
{
    const TCHAR* const Codes[]={TEXT("starter"),TEXT("classic"),TEXT("CO"),TEXT("PL"),TEXT("MT"),
        TEXT("RH"),TEXT("GL"),TEXT("RV"),TEXT("AR"),TEXT("MX"),TEXT("alpine")};
    const TCHAR* const Names[]={TEXT("Cedar Works"),TEXT("Classic"),TEXT("Coastal"),TEXT("Plains"),TEXT("Mountains"),
        TEXT("Rolling hills"),TEXT("Great Lakes"),TEXT("River valley"),TEXT("Archipelago"),TEXT("Mixed"),TEXT("Alpine Pass")};
    const TCHAR* const Tuners[]={TEXT("Rivers"),TEXT("Lakes"),TEXT("Hills"),TEXT("Ocean"),TEXT("Relief"),
        TEXT("Ruggedness"),TEXT("Erosion"),TEXT("Moisture"),TEXT("Forest"),TEXT("Wetlands"),TEXT("Coast")};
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
    if(Preset<2)return Codes[Preset];
    if(!Legacy.IsEmpty())return Legacy;
    FString Result=FString::Printf(TEXT("PCW20-%s-%06d"),Codes[Preset],FCString::Atoi(*Seed));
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
    if(Digits(Raw)&&Raw.Len()<=6)
    {
        Seed=FString::Printf(TEXT("%06d"),FCString::Atoi(*Raw));
        Legacy.Empty();
        if(Preset<2||Preset==10)Preset=2;
        return true;
    }
    TArray<FString> Parts;
    Raw.ParseIntoArray(Parts,TEXT("-"),false);
    if(Parts.Num()<7||Raw.Len()>64||!Parts[0].StartsWith(TEXT("PCW"))||
        !Digits(Parts[0].Mid(3))||!Digits(Parts[2])||Parts[2].Len()!=6)return false;
    FCountyDraft Parsed;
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
    if(Parts[0]==TEXT("PCW20"))
    {
        if(Parts.Num()==8 && Parts[7].StartsWith(TEXT("A"))&&Parts[7].Len()==22&&Digits(Parts[7].Mid(1)))
            for(int32 I=0;I<7;++I)Parsed.Factors[4+I]=FCString::Atoi(*Parts[7].Mid(1+3*I,3));
        if(Parsed.Code()!=Raw)return false;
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
    Text=Draft.Seed;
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
    if(!bOpen||Pending.IsEmpty()||Frame.Name!=Pending)return;
    Pending.Empty();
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
    const float L=18,W=266,R=ScreenW-264,RW=246,Bottom=ScreenH-58;
    const float MapSize=FMath::Min(R-340,ScreenH-161);
    const float MX=(302+R-18-MapSize)*.5f,MY=85+(ScreenH-161-MapSize)*.5f;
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
    auto Changed=[&](bool KeepStart=false)
    {
        if(!KeepStart){UI.bStart=false;UI.StartLabel.Empty();}
        UI.Current.Reset();UI.Pending.Empty();UI.Error.Empty();UI.Match=0;UI.Due=Elapsed+.38;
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
        const bool Custom=UI.bStart&&D.Preset!=0;
        Action(TEXT("new"),D.Preset==10&&Custom?TEXT("MT"):Codes[D.Preset]);
        if(Queue.IsEmpty()||Queue.Last().Action!=TEXT("new")){Tell(TEXT("Wait for the current request."));return;}
        auto& Request=Queue.Last();
        Request.Seed=RecipeCode();
        if(Custom){Request.X=UI.Start.X;Request.Y=UI.Start.Y;Request.Value=1;}
        UI.bCreating=true;UI.Close();
    };
    bOver=true;
    Box(0,0,ScreenW,ScreenH,Surface);
    if(UI.bConfirm)
    {
        const float X=(ScreenW-444)*.5f,Y=(ScreenH-174)*.5f;
        Box(X,Y,444,174,Well);Box(X,Y,444,3,Accent);
        Label(TEXT("Replace the current world?"),X+22,Y+22,23,Paper);
        Label(TEXT("Unsaved changes will be lost."),X+22,Y+62,16,Muted);
        if(Button(TEXT("Go back"),X+22,Y+110,182,40)||Key(EKeys::Escape))UI.bConfirm=false;
        if(Button(TEXT("Replace world"),X+216,Y+110,206,40,true))Create();
        return;
    }
    if(Key(EKeys::Escape))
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
            else UI.Entry=0;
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
    Box(301,0,1,Bottom,Line);Box(R-19,0,1,Bottom,Line);Box(0,Bottom,ScreenW,1,Line);
    Label(TEXT("New world"),L,15,25,Paper);
    Label(TEXT("SEED OR WORLD CODE"),L,55,12,Muted);
    Field(1,UI.Text,TEXT("Six-digit seed or PCW code"),L,75,W);
    if(Button(TEXT("Apply"),L,111,59,29))ApplyText();
    if(Button(TEXT("Paste"),L+63,111,60,29))
    {
        FPlatformApplicationMisc::ClipboardPaste(UI.Text);UI.Text=UI.Text.TrimStartAndEnd().Left(64);ApplyText();
    }
    if(Button(TEXT("Copy"),L+127,111,59,29))
    {
        FPlatformApplicationMisc::ClipboardCopy(*RecipeCode());Tell(TEXT("World code copied"));
    }
    if(Button(TEXT("Random"),L+190,111,76,29))
    {
        UI.Text=FString::Printf(TEXT("%06d"),FMath::RandRange(0,999999));ApplyText();
    }
    if(Button(TEXT("Landscape"),L,154,131,30,!UI.bAdvanced))UI.bAdvanced=false;
    if(Button(TEXT("Advanced"),L+135,154,131,30,UI.bAdvanced))UI.bAdvanced=true;
    if(!UI.bAdvanced)
    {
        for(int32 I=0;I<8;I++)
        {
            if(Button(Names[I+2],L+135*(I%2),193+32*(I/2),131,28,D.Preset==I+2))
            {
                D.Preset=I+2;D.Legacy.Empty();UI.Text=D.Seed;UI.Entry=0;Changed();
            }
        }
    }
    const bool Editable=D.Preset>=2&&D.Preset<10;
    if(!Held(EKeys::LeftMouseButton))UI.Slider=-1;
    for(int32 I=UI.bAdvanced?4:0;I<(UI.bAdvanced?11:4);++I)
    {
        const float Y=UI.bAdvanced?196+32*(I-4):328+28*I;
        Label(Tuners[I],L,Y,14,Muted);
        if(!Editable||((I==3||I==10)&&!D.Coastal()))
        {
            Label(Editable?TEXT("Inland landscape"):TEXT("Fixed landscape"),L+100,Y,13,Muted);
            continue;
        }
        const float X=L+100;
        if(Hover(X-6,Y-4,135,23)&&bClick){UI.Slider=I;UI.Entry=0;bClick=false;}
        if(UI.Slider==I)
        {
            int32 Value=FMath::Clamp(FMath::RoundToInt((Mouse.X-X)/1.23),0,100);
            if(Value!=D.Factors[I]){D.Factors[I]=Value;D.Legacy.Empty();Changed();}
        }
        Box(X,Y+7,123,3,Line);Box(X,Y+6,1.23f*D.Factors[I],4,Accent);
        Box(X+1.23f*D.Factors[I]-4,Y+1,8,14,Paper);
        Label(FString::FromInt(D.Factors[I]),L+236,Y,14,Paper);
    }
    if(UI.bAdvanced&&Editable&&Button(TEXT("Reset terrain settings"),L,416,W,26))
    {
        for(int32& Amount:D.Factors)Amount=50;
        D.Legacy.Empty();Changed();
    }
    Label(TEXT("WORLD SETTINGS"),L,453,12,Muted);
    if(Editable)
    {
        Label(TEXT("Roads"),L,484,14,Paper);Label(TEXT("Farmland"),L,519,14,Paper);
        const bool Regional=Button(TEXT("Regional"),L+74,476,93,30,D.Roads);
        const bool NoRoads=Button(TEXT("None"),L+171,476,95,30,!D.Roads);
        if((Regional&&!D.Roads)||(NoRoads&&D.Roads))
        {
            D.Roads=!D.Roads;D.Legacy.Empty();Changed(true);
        }
        const bool Organic=Button(TEXT("Organic"),L+74,511,89,30,!D.Unrestricted);
        const bool Free=Button(TEXT("Unrestricted"),L+167,511,99,30,D.Unrestricted);
        if((Organic&&D.Unrestricted)||(Free&&!D.Unrestricted))
        {
            D.Unrestricted=!D.Unrestricted;D.Legacy.Empty();Changed(true);
        }
        Label(D.Unrestricted?TEXT("Soil has little effect on growth."):TEXT("Growth favors vacant lots and poorer soil."),L,546,12,Muted,W);
    }
    else Label(TEXT("Select a landscape to edit its recipe."),L,481,14,Muted,W);
    Label(TEXT("QUICK START"),L,568,12,Muted);
    if(Button(TEXT("Cedar Works"),L,587,104,29,D.Preset==0)){D.Preset=0;UI.Text=D.Seed;UI.Entry=0;Changed();Fit();}
    if(Button(TEXT("Classic"),L+108,587,67,29,D.Preset==1)){D.Preset=1;UI.Text=D.Seed;UI.Entry=0;Changed();Fit();}
    if(Button(TEXT("Alpine Pass"),L+179,587,87,29,D.Preset==10))
    {
        D.Read(AlpineRecipe());D.Preset=10;UI.Entry=0;UI.Text=D.Seed;Changed();Fit();
    }
    Label(TEXT("World overview"),R,15,23,Paper);
    auto Fact=[&](const TCHAR* KeyName,const FString& Value,float Y)
    {
        Label(KeyName,R,Y,14,Muted,125);Label(Value,R+132,Y,14,Paper,114);
    };
    if(UI.Current)
    {
        const auto& Survey=UI.Current->Stats;
        const double Fresh=FMath::Max(0.,1.-Survey.X-Survey.Y);
        Label(FString::Printf(TEXT("%.0f sq mi total"),FMath::Square(UI.Current->Extent/1609.344)),R,45,14,Muted);
        Box(R,70,RW,6,Blue);Box(R,70,RW*(Survey.X+Survey.Y),6,Signal(68,134,184));Box(R,70,RW*Survey.X,6,Mint);
        Fact(TEXT("Land"),FString::Printf(TEXT("%.0f sq mi"),Survey.Y2),84);
        Fact(TEXT("Ocean"),FString::Printf(TEXT("%.1f%%"),100*Survey.Y),105);
        Fact(TEXT("Lakes and rivers"),FString::Printf(TEXT("%.1f%%"),100*Fresh),126);
        Fact(TEXT("Highest peak"),FString::Printf(TEXT("%.0f m"),Survey.Z),147);
        Fact(TEXT("Mean fertility"),D.Preset<2?FString(TEXT("No survey")):FString::Printf(TEXT("%.0f / 100"),Survey.X2),168);
        Label(FString::Printf(TEXT("%d states     %d counties     %d sites"),UI.Current->States,
            UI.Current->Counties,UI.Current->Cities),R,195,14,Accent,RW);
    }
    else Label(UI.Error.IsEmpty()?TEXT("Surveying land and water..."):TEXT("Survey unavailable"),R,57,14,Muted);
    Label(TEXT("MAP LAYERS"),R,232,12,Muted);
    if(Button(TEXT("Fertility"),R,253,121,29,UI.bSoil))UI.bSoil=!UI.bSoil;
    if(Button(TEXT("State lines"),R+125,253,121,29,UI.bStates))UI.bStates=!UI.bStates;
    if(Button(TEXT("County lines"),R,286,121,29,UI.bCounties))UI.bCounties=!UI.bCounties;
    if(Button(TEXT("Sites"),R+125,286,121,29,UI.bCities))UI.bCities=!UI.bCities;
    if(UI.bSoil)
    {
        Box(R,325,RW/3,5,Signal(189,94,48));Box(R+RW/3,325,RW/3,5,Signal(248,220,129));Box(R+RW*2/3,325,RW/3,5,Signal(35,120,76));
        Label(TEXT("Low fertility"),R,334,12,Muted);Label(TEXT("Rich soil"),R+194,334,12,Muted);
    }
    else
    {
        Box(R,330,8,8,Accent);Label(TEXT("County seat"),R+15,326,13,Muted);
        Box(R+130,331,6,6,Mint);Label(TEXT("Other sites"),R+145,326,13,Muted);
    }
    Label(TEXT("COUNTY FINDER"),R,359,12,Muted);
    Field(2,UI.Search,TEXT("Search counties or seats"),R,379,RW);
    auto Choose=[&](FVector2D Location,FString Description,bool Locate)
    {
        UI.Start=Location;UI.StartLabel=Description;UI.bStart=true;UI.Entry=0;
        if(Locate)
        {
            UI.Center=Location/UI.Current->Extent;UI.Zoom=8;
            if(UI.Pinned)UI.Split=.15;
            ClampView();
        }
    };
    if(UI.Current&&D.Preset!=0)
    {
        TArray<const FCountyShape*> Found;
        for(const auto& Site:UI.Current->Sites)
            if(Site.Color==2&&(UI.Search.IsEmpty()||Site.Type.Contains(UI.Search)))Found.Add(&Site);
        if(!Found.IsEmpty())
        {
            if(Button(TEXT("<"),R,416,30,30))--UI.Match;
            if(Button(TEXT(">"),R+216,416,30,30))++UI.Match;
            UI.Match=(UI.Match+Found.Num())%Found.Num();
            const auto& Site=*Found[UI.Match];
            FString Seat,CountyName;
            Site.Type.Split(TEXT("\t"),&Seat,&CountyName);
            if(Button(Seat,R+34,416,178,30))Choose(FVector2D(Site.X,Site.Y),Seat,true);
            Label(FString::Printf(TEXT("%d / %d    %s"),UI.Match+1,Found.Num(),*CountyName),R,450,13,Muted,RW);
        }
        else Label(TEXT("No matching county seats"),R,423,14,Muted);
    }
    Label(TEXT("COMPARE"),R,480,12,Muted);
    if(!UI.Pinned)
    {
        if(Button(TEXT("Pin current map"),R,500,RW,30)&&UI.Current)
        {
            UI.Pinned=UI.Current;UI.Split=.5;
        }
    }
    else
    {
        if(Button(TEXT("Restore"),R,500,121,30))
        {
            D=UI.Pinned->Draft;UI.Text=D.Seed;Changed();UI.Current=UI.Pinned;
            UI.Pinned.Reset();UI.Entry=0;UI.Search.Empty();
        }
        if(Button(TEXT("Unpin"),R+125,500,121,30))UI.Pinned.Reset();
    }
    Label(UI.bStart?UI.StartLabel:TEXT("Default starting point"),R,546,14,Mint,RW);
    if(Button(TEXT("Locate start"),R,576,148,34)&&UI.Current)
    {
        UI.Center=(UI.bStart?UI.Start:UI.Current->Opening)/UI.Current->Extent;UI.Zoom=8;
        if(UI.Pinned)UI.Split=.15;
        ClampView();
    }
    if(Button(TEXT("Reset"),R+152,576,94,34))UI.bStart=false;

    const bool OnMap=Hover(MX,MY,MapSize,MapSize);
    const FVector2D UV((Mouse.X-MX)/MapSize,1.-(Mouse.Y-MY)/MapSize);
    auto ZoomAt=[&](double Factor,const FVector2D& Around)
    {
        const double Old=UI.Zoom;
        UI.Zoom=FMath::Clamp(UI.Zoom*Factor,1.,16.);
        UI.Center+=(Around-FVector2D(.5,.5))*(1./Old-1./UI.Zoom);
        ClampView();
    };
    if(OnMap&&Key(EKeys::MouseScrollUp))ZoomAt(2,UV);
    if(OnMap&&Key(EKeys::MouseScrollDown))ZoomAt(.5,UV);
    if(OnMap&&bClick&&UI.Pinned&&FMath::Abs(UV.X-UI.Split)*MapSize<12){UI.Drag=1;bClick=false;}
    if(!Held(EKeys::LeftMouseButton)&&!Held(EKeys::RightMouseButton)&&!Held(EKeys::MiddleMouseButton))UI.Drag=0;
    if(OnMap&&(Key(EKeys::RightMouseButton)||Key(EKeys::MiddleMouseButton)))
    {
        UI.Drag=2;UI.Pointer=UV;
    }
    if(UI.Drag==1)UI.Split=FMath::Clamp(UV.X,.025,.975);
    if(UI.Drag==2)
    {
        UI.Center+=(UI.Pointer-UV)/UI.Zoom;
        UI.Pointer=UV;ClampView();
    }
    const FVector2D Mid(.5,.5);
    if(Button(TEXT("-"),MX,18,34,32))ZoomAt(.5,Mid);
    Label(FString::Printf(TEXT("%.0fx"),UI.Zoom),MX+44,25,15,Paper);
    if(Button(TEXT("+"),MX+82,18,34,32))ZoomAt(2,Mid);
    if(Button(TEXT("Fit map"),MX+120,18,77,32))Fit();
    Label(FString::Printf(TEXT("%s   /   %s"),Names[D.Preset],*D.Seed),MX+215,24,17,Paper,MapSize-216);
    Label(UI.Pinned?TEXT("Drag divider to compare    /    Right drag to pan"):TEXT("Click to choose a start    /    Wheel to zoom    /    Right drag to pan"),MX,58,13,Muted,MapSize);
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
            double X=Position.X,Y=Position.Y;
            if(State)
            {
                Box(X-36,Y-9,72,18,Surface);Label(Site.Type,X-32,Y-7,12,Blue,65);
            }
            else
            {
                const int32 Radius=Seat?3:2;
                Box(X-Radius-1,Y-Radius-1,2*Radius+2,2*Radius+2,Surface);
                Box(X-Radius,Y-Radius,2*Radius,2*Radius,Seat?Accent:Mint);
            }
            double Delta=FVector2D::Distance(Position,Mouse);
            if(Delta<Distance){Distance=Delta;Nearest=&Site;}
        }
        auto Opening=Active&&UI.bStart?UI.Start:Atlas.Opening;
        auto Mark=Screen(Opening.X,Opening.Y);
        if(Visible(Mark,12))
        {
            Box(Mark.X-10,Mark.Y-2,20,4,Surface);Box(Mark.X-2,Mark.Y-10,4,20,Surface);
            Box(Mark.X-9,Mark.Y-1,18,2,Paper);Box(Mark.X-1,Mark.Y-9,2,18,Paper);
        }
        if(OnMap&&UV.X>=Left&&UV.X<Right&&!UI.Drag)
        {
            FVector2D Location=At*Atlas.Extent;
            FString Description=FString::Printf(TEXT("%.2f km E   %.2f km N"),Location.X*.001,Location.Y*.001);
            if(Nearest)
            {
                if(Nearest->Color==3)Description=FString::Printf(TEXT("%s   %.0f sq mi land / %.0f water"),
                    *Nearest->Type,Nearest->X2,Nearest->Y2);
                else
                {
                    Location=FVector2D(Nearest->X,Nearest->Y);
                    Description=Nearest->Type.Replace(TEXT("\t"),TEXT("   /   "));
                }
            }
            if(bClick&&Active&&D.Preset!=0){Choose(Location,Description,false);bClick=false;}
            const float TX=FMath::Min(float(Mouse.X+12),MX+MapSize-267);
            const float TY=Mouse.Y>MY+MapSize-39?Mouse.Y-34:Mouse.Y+12;
            Box(TX,TY,265,25,Surface);Label(Description,TX+7,TY+5,13,Paper,251);
        }
    };
    if(UI.Pinned)Slice(*UI.Pinned,0,UI.Split,false);
    if(UI.Current)Slice(*UI.Current,UI.Pinned?UI.Split:0,1,true);
    if(UI.Pinned)
    {
        const float Divider=MX+MapSize*UI.Split;
        Box(Divider-1,MY,3,MapSize,Paper);Box(Divider-6,MY+MapSize*.5-18,13,36,Accent);
        Label(TEXT("Pinned   ")+UI.Pinned->Draft.Seed,MX,MY+MapSize+4,12,Muted,MapSize*.45f);
    }
    if(!UI.Current)
    {
        Label(UI.Error.IsEmpty()?TEXT("Surveying terrain..."):UI.Error,MX+MapSize*.2f,MY+MapSize*.48f,17,Paper,MapSize*.68f);
        if(!UI.Error.IsEmpty()&&Button(TEXT("Retry"),MX+MapSize*.43f,MY+MapSize*.55f,80,31))UI.Error.Empty();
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
    if(Button(TEXT("Cancel"),L,Bottom+10,90,38)){Cancel();return;}
    FString Foot=UI.NoticeUntil>Elapsed?UI.Notice:RecipeCode();
    if(!Link.Ready())Foot=Link.Issue;
    else if(!UI.Pending.IsEmpty())Foot=UI.Current?TEXT("Refining the local terrain..."):TEXT("Generating a preview. Your current world is unchanged.");
    Label(Foot,130,Bottom+20,15,Muted,ScreenW-368);
    if(UI.Current)
    {
        if(Button(TEXT("Create world"),ScreenW-208,Bottom+9,190,40,true))
        {
            if(UI.Text!=D.Seed){ApplyText();return;}
            if(UI.bFromMenu)Create();else UI.bConfirm=true;
        }
    }
    else Label(TEXT("Create world"),ScreenW-187,Bottom+19,16,Muted);
}
