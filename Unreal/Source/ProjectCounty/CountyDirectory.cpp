#include "CountyDirectory.h"
#include "CountyGame.h"
#include "Dom/JsonObject.h"
#include "GameFramework/PlayerController.h"
#include "HAL/PlatformApplicationMisc.h"
#include "Serialization/JsonSerializer.h"

void FCountyDirectory::Receive(const FCountyFrame& Frame)
{
    if(!bOpen || !bPending)return;
    bPending=false;
    // The keyboard can move on to the next search while a page is in flight.
    if(bDirty)return;
    Rows.Reset();Links.Reset();Facts.Reset();Error.Reset();Width=0;
    if(!Frame.Ok){Error=Frame.Status;return;}
    TSharedPtr<FJsonObject> Data;
    if(!FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(Frame.Detail),Data)||!Data.IsValid())
    {
        Error=TEXT("Unable to read the directory. Select a tab to try again.");
        return;
    }
    const FString PreviousCity=Stats.FindRef(TEXT("cityId"));
    Stats.Reset();
    for(const auto& Pair:Data->GetObjectField(TEXT("stats"))->Values)Stats.Add(FString(Pair.Key.ToView()),Pair.Value->AsString());
    if(PreviousCity!=Stats.FindRef(TEXT("cityId")))
    {
        HouseholdGoal=Stats.FindRef(TEXT("householdTarget"));
        bEditGoal=bApplyingGoal=bGoalFailed=false;
        GoalStatus.Empty();
    }
    Title=Data->GetStringField(TEXT("title"));
    Tab=Data->GetStringField(TEXT("tab"));
    Layer=Data->GetStringField(TEXT("layer"));
    Group=Data->GetStringField(TEXT("group"));
    Column=Data->GetStringField(TEXT("column"));
    bDeveloped=Data->GetBoolField(TEXT("developed"));
    Pages=Data->GetIntegerField(TEXT("pages"));
    Current.Page=Data->GetIntegerField(TEXT("page"));
    Count=Data->GetIntegerField(TEXT("count"));
    Target=FVector2D(Frame.CX,Frame.CY);Width=Frame.Span;Pitch=Frame.Pitch;
    for(const auto& Entry:Data->GetArrayField(TEXT("facts")))Facts.Add(Entry->AsString());
    auto Decode=[&Data](const TCHAR* Field,TArray<FItem>& Dest)
    {
        for(const auto& Entry:Data->GetArrayField(Field))
        {
            const auto& Row=Entry->AsObject();
            auto& Item=Dest.AddDefaulted_GetRef();
            Item.Key=Row->GetStringField(TEXT("key"));
            Item.Name=Row->GetStringField(TEXT("name"));
            Item.Note=Row->GetStringField(TEXT("note"));
            Item.Value=Row->GetStringField(TEXT("value"));
            Item.Other=Row->GetStringField(TEXT("other"));
        }
    };
    Decode(TEXT("rows"),Rows);Decode(TEXT("links"),Links);
}

void ACountyHUD::OpenDirectory(FString Kind)
{
    if(!bReady||bReplay)return;
    Directory=FCountyDirectory{};
    Directory.bGovernment=Kind==TEXT("government")||Kind==TEXT("county")||Kind==TEXT("town")||
        Kind.StartsWith(TEXT("state/"))||Kind.StartsWith(TEXT("area/"))||Kind.StartsWith(TEXT("outside/"));
    if(Directory.bGovernment)
    {
        if(SurveyPin.IsSet()&&(bInspector||bTray))
        {
            Directory.BackPin=SurveyPin;
            Directory.BackCentre=Centre;Directory.BackSpan=Span;Directory.BackHeading=Heading;Directory.BackTilt=Tilt;
        }
        ChooseTray(-1);
    }
    Directory.bOpen=true;Directory.bDirty=true;
    Directory.Current.Key=MoveTemp(Kind);
    Directory.Pin=Point.IsNearlyZero()?Centre:Point;
    if((Directory.Current.Key==TEXT("local") || Directory.Current.Key==TEXT("farm")) && SurveyPin.IsSet())
        Directory.Pin=SurveyPin.GetValue();
    bExpandedMap=false;Editing=0;
}

void ACountyHUD::DirectoryTools()
{
    auto& D=Directory;
    auto& Route=D.Current;
    if(!D.bOpen)return;
    auto* PC=GetOwningPlayerController();
    float MX=0,MY=0;
    if(!bSignalTest&&PC->GetMousePosition(MX,MY))Mouse=FVector2D(MX,MY)/Unit;
    const bool Compact=D.bGovernment;
    if(!Compact)bOver=true;
    const auto Press=[PC](const FKey& Key){return PC->WasInputKeyJustPressed(Key);};
    const auto SRGB=[](uint8 R,uint8 G,uint8 B){return FLinearColor::FromSRGBColor(FColor(R,G,B));};
    const auto Surface=SRGB(28,31,36),Well=SRGB(38,42,49),Line=SRGB(68,73,80);
    const auto Accent=SRGB(255,190,64),Muted=SRGB(185,194,204),White=FLinearColor::White;
    constexpr float W=936,H=568;
    const float X=(ScreenW-W)*.5f,Y=(ScreenH-H)*.5f,L=X+20,R=X+388;
    constexpr float Left=344,Right=528;
    const float SX=16,SY=Layers.bOpen?90:56,SL=SX+12,SR=SX+344;
    const bool Search=!Route.Query.IsEmpty();
    const float SH=Search?538.f:343.f+39*FMath::Clamp(D.Rows.Num(),1,5);
    if(Compact)
    {
        FrameBox(SX,SY,356,SH);
        bOver|=Hover(SX,SY,356,SH);
        Box(SX+1,SY+1,354,33,Well);
        Icon(TEXT("crest"),SL,SY+8,18,Accent);Label(TEXT("GOVERNMENT"),SL+26,SY+9,13,Accent,152,true);
        if(D.BackPin.IsSet()&&Segment(TEXT("Back to pin"),TEXT("pin"),SX+199,SY+2,121,29))
        {
            D.bOpen=D.bGovernment=false;SurveyPin=D.BackPin;
            Centre=D.BackCentre;Span=D.BackSpan;Heading=D.BackHeading;Tilt=D.BackTilt;
            SurveyPage=2;bInspector=true;bView=true;return;
        }
    }
    else
    {
    Box(0,0,ScreenW,ScreenH,FLinearColor(0,0,0,.48f));
    Box(X-1,Y-1,W+2,H+2,Line);Box(X,Y,W,H,Surface);
    Box(X,Y,W,3,Accent);Box(X,Y+97,W,1,Line);
    Box(R-13,Y+112,1,435,Line);
    Icon(TEXT("crest"),L,Y+15,21,Accent);
    Label(TEXT("DIRECTORY"),L+29,Y+16,18,Accent);
    Label(County.Name,L+176,Y+18,15,Muted,480);
    }
    auto Load=[&D](FCountyDirectory::FRoute Next)
    {
        D.Current=MoveTemp(Next);D.bTyping=false;D.bDirty=true;D.bVisitFirst=false;D.Refresh=0;
        D.bEditGoal=false;D.Stats.Reset();
        D.Rows.Reset();D.Links.Reset();D.Facts.Reset();D.Error.Reset();D.Title.Reset();D.Width=0;
    };
    auto Visit=[&](FString Key)
    {
        if(Key.IsEmpty())return;
        if(D.History.Num()>=48)D.History.RemoveAt(0);
        D.History.Add(Route);
        D.bLocate=Compact;
        if(Compact&&(Key.StartsWith(TEXT("farm/"))||Key.StartsWith(TEXT("home/"))))D.bGovernment=false;
        Load({MoveTemp(Key),FString(),0});
    };
    auto Clear=[&]()
    {
        Route.Query.Reset();Route.Page=0;
        D.bDirty=true;D.bTyping=false;D.bVisitFirst=false;D.Refresh=0;
    };
    const bool Esc=Press(EKeys::Escape);
    if(Esc&&D.bEditGoal)
    {
        D.HouseholdGoal=D.Stats.FindRef(TEXT("householdTarget"));D.bEditGoal=false;D.GoalStatus.Empty();
        return;
    }
    if(Esc&&D.bTyping)Clear();
    else if(Esc||(!D.bTyping&&!D.Title.IsEmpty()&&Press(EKeys::G))||
        (Compact?Segment(TEXT(""),TEXT("close"),SX+324,SY+2,28,29):Button(TEXT("Close"),X+W-99,Y+10,79,31)))
    {
        D.bOpen=D.bGovernment=false;bClick=false;return;
    }
    if(!Compact&&D.History.Num()&&(Button(TEXT("Back"),X+W-180,Y+10,75,31)||Press(EKeys::RightMouseButton)))
        Load(D.History.Pop());
    const TCHAR* Tabs[]={TEXT("Government"),TEXT("Developed"),TEXT("County seats"),TEXT("Rural homes"),TEXT("Farms"),TEXT("Local address")};
    const TCHAR* Keys[]={TEXT("government"),TEXT("cities"),TEXT("seats"),TEXT("rural"),TEXT("farms"),TEXT("local")};
    if(!Compact)for(int32 I=0;I<6;++I)
    {
        const bool Active=Route.Key==Keys[I]||(Route.Key!=TEXT("local")&&!D.Title.IsEmpty()&&D.Tab==Keys[I]);
        if(Button(Tabs[I],L+I*150,Y+50,145,35,Active))Visit(Keys[I]);
    }
    const float SearchY=Compact?SY+42:Y+113,SearchX=Compact?SL:R,SearchW=Compact?332:Right-83;
    if(bClick&&!Hover(SearchX,SearchY,SearchW,34))D.bTyping=false;
    const TCHAR* Placeholder=Compact?TEXT("Find a state, county or settlement"):TEXT("Find by name or ID");
    if(Button(Route.Query.IsEmpty()&&!D.bTyping?FString(Placeholder):Route.Query+(D.bTyping?TEXT("|"):TEXT("")),
        SearchX,SearchY,SearchW,Compact?28:34,D.bTyping))D.bTyping=true;
    if(!Compact&&Button(TEXT("Clear"),R+Right-77,SearchY,77,34))Clear();
    if(D.bTyping)
    {
        FString Prior=Route.Query;
        const bool Ctrl=PC->IsInputKeyDown(EKeys::LeftControl)||PC->IsInputKeyDown(EKeys::RightControl);
        if(Ctrl&&Press(EKeys::A))Route.Query.Reset();
        else if(Ctrl&&Press(EKeys::V))
        {
            FString Clip;FPlatformApplicationMisc::ClipboardPaste(Clip);
            Route.Query=Clip.Left(64).TrimStartAndEnd();
        }
        else if(!Ctrl)
        {
            if(Press(EKeys::BackSpace)&&!Route.Query.IsEmpty())Route.Query.LeftChopInline(1);
            auto Add=[&Route](TCHAR C){if(Route.Query.Len()<64)Route.Query.AppendChar(C);};
            for(TCHAR C='A';C<='Z';++C)
                if(Press(FKey(FName(*FString::Chr(C)))))Add(FChar::ToLower(C));
            const FKey Digits[]={EKeys::Zero,EKeys::One,EKeys::Two,EKeys::Three,EKeys::Four,EKeys::Five,EKeys::Six,EKeys::Seven,EKeys::Eight,EKeys::Nine};
            const FKey Pad[]={EKeys::NumPadZero,EKeys::NumPadOne,EKeys::NumPadTwo,EKeys::NumPadThree,EKeys::NumPadFour,EKeys::NumPadFive,EKeys::NumPadSix,EKeys::NumPadSeven,EKeys::NumPadEight,EKeys::NumPadNine};
            for(int32 I=0;I<10;++I)if(Press(Digits[I])||Press(Pad[I]))Add('0'+I);
            if(Press(EKeys::Hyphen))Add('-');
            if(Press(EKeys::SpaceBar))Add(' ');
            if(Press(EKeys::Period))Add('.');
            if(Press(EKeys::Apostrophe))Add('\'');
        }
        if(Route.Query!=Prior){D.bDirty=true;Route.Page=0;D.Refresh=Elapsed+.18;}
        if(Press(EKeys::Enter)){D.bVisitFirst=true;D.bTyping=false;D.Refresh=0;}
    }
    if(D.bVisitFirst&&!D.bDirty&&!D.bPending)
    {
        D.bVisitFirst=false;
        if(!D.Rows.IsEmpty())Visit(D.Rows[0].Other.IsEmpty()?D.Rows[0].Key:D.Rows[0].Other);
    }
    if(!D.bPending&&!D.bApplyingGoal&&Elapsed>=D.Refresh&&(D.bDirty||(!D.bTyping&&!D.bEditGoal&&
        (Speed>0||!County.Network.IsEmpty())&&D.Error.IsEmpty()))&&
        Link.Pending!=TEXT("directory")&&Queue.Num()<10&&Link.Ready()&&
        !Queue.ContainsByPredicate([](const FCountyOrder& O){return O.Action==TEXT("directory");}))
    {
        const auto Old=Point;
        Point=D.Pin;
        Action(TEXT("directory"),D.bGovernment?TEXT("gov/")+Route.Key:Route.Key,Route.Page,Route.Query);
        Point=Old;
        D.bPending=true;D.bDirty=false;D.Refresh=Elapsed+3;
    }
    if(Compact)
    {
        if(!D.Error.IsEmpty())
        {
            Paragraph(D.Error,SL,SY+120,332,5);
            if(Button(TEXT("Try again"),SL,SY+240,332,32)){D.bDirty=true;D.Refresh=0;}
            return;
        }
        if(D.Title.IsEmpty()){Label(TEXT("Reading local records..."),SL,SY+116,15,Muted);return;}
        const auto Mint=SRGB(110,223,188),Warm=SRGB(247,159,102),Sky=SRGB(129,201,242);
        const bool Ready=!D.bDirty&&!D.bPending;
        auto RightText=[&](FString Text,float End,float Top,float Limit,float Size,FLinearColor Color,bool Bold=false)
        {Label(Text,End-FMath::Min(Limit,TextWidth(Text,Size,Bold)),Top,Size,Color,Limit,Bold);};
        auto Locate=[&]()
        {
            if(D.Width>1)
            {
                Centre=D.Target;Heading=-90;Tilt=D.Pitch;Span=D.Width;bView=true;
                SetView();
            }
        };
        if(D.bLocate&&Ready){D.bLocate=false;Locate();}
        if(!Search)
        {
            float A=SL;
            if(!D.Links.Num())Label(County.Name,A,SY+80,13,Muted,296);
            for(int32 I=0;I<D.Links.Num();++I)
            {
                const auto& Crumb=D.Links[I];
                const float Width=FMath::Min(TextWidth(Crumb.Name,13,true)+14,(SR-A)/(D.Links.Num()-I));
                Label(Crumb.Name,A,SY+80,13,I==0?Accent:I==1?Sky:Warm,Width-8,true);
                if(Hover(A,SY+75,Width,24)&&bClick&&Ready){bClick=false;Visit(Crumb.Key);return;}
                Box(A+Width-6,SY+81,1,12,Line);
                A+=Width;
            }
            Label(D.Title,SL,SY+106,TextWidth(D.Title,21,true)>296?17:21,White,296,true);
            if(Segment(TEXT(""),TEXT("target"),SX+315,SY+101,31,31))Locate();
            Box(SL-1,SY+142,334,117,Well);
            auto Stat=[&](const TCHAR* Key){return D.Stats.FindRef(Key);};
            Label(TEXT("RESIDENTS"),SL+10,SY+147,11,Muted,150,true);
            RightText(TEXT("PER SQ MI OF LAND"),SR-10,SY+147,153,11,Muted,true);
            Label(Stat(TEXT("residents")),SL+10,SY+164,20,White,168,true);
            RightText(Stat(TEXT("density")),SR-10,SY+164,136,18,White,true);
            Box(SL+10,SY+196,312,5,Stat(TEXT("residents"))==TEXT("0")?Line:Warm);
            Box(SL+10,SY+196,3.12f*FCString::Atoi(*Stat(TEXT("percent"))),5,Mint);
            Label(TEXT("In cities   ")+Stat(TEXT("incorporated")),SL+10,SY+208,13,Mint,140);
            RightText(TEXT("Unincorporated   ")+Stat(TEXT("rural")),SR-10,SY+208,170,13,Warm);
            Box(SL+10,SY+228,312,1,Line);
            Label(TEXT("Land   ")+Stat(TEXT("land")),SL+10,SY+235,13,White,155);
            RightText(TEXT("Water   ")+Stat(TEXT("water")),SR-10,SY+235,155,13,Sky);
        }
        const float Top=SY+(Search?112:294);
        Label(D.Group.ToUpper()+FString::Printf(TEXT("    %d"),D.Count),SL,Top-21,12,Accent,252,true);
        RightText(TEXT("RESIDENTS"),SR,Top-21,78,12,Muted,true);
        float End=SR;
        int32 Next=Route.Page;
        if(D.Pages>1)
        {
            End-=20;
            const float Height=SH-(Top-SY)-49;
            if(Segment(TEXT(""),TEXT("arrowUp"),End+2,Top,18,18))--Next;
            if(Segment(TEXT(""),TEXT("arrowDown"),End+2,Top+Height-18,18,18))++Next;
            if(Height>50)
            {
                Box(End+8,Top+20,5,Height-40,Line);
                Box(End+8,Top+20+(Height-50)*Route.Page/(D.Pages-1),5,10,Accent);
            }
            if(Hover(SX,SY,356,SH))
            {
                if(Press(EKeys::MouseScrollUp))--Next;
                if(Press(EKeys::MouseScrollDown))++Next;
            }
            if(Press(EKeys::PageUp))--Next;
            if(Press(EKeys::PageDown))++Next;
            if(Ready&&Next>=0&&Next<D.Pages&&Next!=Route.Page){Route.Page=Next;D.bDirty=true;D.Refresh=0;return;}
        }
        for(int32 I=0;I<D.Rows.Num();++I)
        {
            const auto& Row=D.Rows[I];
            const float T=Top+39*I;
            Box(SL,T,End-SL,1,Line);
            const bool Hot=Hover(SL,T,End-SL,39);
            if(Hot)Box(SL,T+1,End-SL,38,Well);
            Label(Row.Name,SL+3,T+3,14,White,End-SL-94,true);
            Label(Row.Note,SL+3,T+21,12,Row.Key.StartsWith(TEXT("state/"))?Sky:
                Row.Note.StartsWith(TEXT("Seat"))?Warm:Row.Note.StartsWith(TEXT("County seat"))?Accent:Muted,End-SL-93);
            RightText(Row.Value,End-24,T+11,68,14,White,true);
            Icon(TEXT("target"),End-15,T+13,13,Muted);
            if(Ready&&bClick&&Hot){bClick=false;Visit(Row.Key);return;}
        }
        if(D.Rows.IsEmpty())Label(Search?TEXT("No matches. Try a shorter name."):TEXT("No entries in this area."),SL,Top+7,14,Muted,332);
        const float Foot=SY+SH-40;
        Box(SX+1,Foot,354,1,Line);
        if(Search)
        {
            if(Segment(TEXT("Clear search"),TEXT(""),SL,Foot+4,332,31))Clear();
        }
        else if(D.Layer==TEXT("city"))
        {
            if(Segment(D.bDeveloped?TEXT("Growth target"):TEXT("Surveyed site details"),TEXT("cities"),SL,Foot+4,D.bDeveloped?164:332,31))
            {
                D.bGovernment=false;D.bDirty=true;D.Refresh=0;Route.Page=0;
            }
            if(D.bDeveloped&&Segment(TEXT("City council"),TEXT("crest"),SL+168,Foot+4,164,31)&&Ready)
            {
                const auto Target=D.Target;
                ChooseTray(-1);OpenCouncil(Target);
                Centre=Target;Span=D.Width;Tilt=D.Pitch;Heading=-90;bView=true;
                return;
            }
        }
        else Label(TEXT("Click the map to inspect local government"),SL+35,Foot+12,13,Muted,296);
        if(!bOver&&bClick&&bMapHit)
        {
            D.bOpen=D.bGovernment=false;bClick=false;
            SurveyPin=Point;SurveyPage=2;bInspector=true;
            Action(TEXT("inspect"));
        }
        return;
    }
    if(!D.Error.IsEmpty())
    {
        Paragraph(D.Error,L,Y+125,Left,6);
        if(Button(TEXT("Try again"),L,Y+275,Left,34)){D.bDirty=true;D.Refresh=0;}
        return;
    }
    if(D.Title.IsEmpty()){Label(TEXT("Reading local records..."),L,Y+122,16,Muted);return;}
    Label(D.Title,L,Y+114,22,White,Left);
    const bool Ready=!D.bDirty&&!D.bPending;
    for(int32 I=0;I<D.Facts.Num();++I)
    {
        const float FY=Y+158+I*22;
        if(I%2==0)Box(L,FY-3,Left,22,Well);
        Label(D.Facts[I],L+6,FY,14,I==0?Accent:White,Left-12);
    }
    for(int32 I=0;I<D.Links.Num();++I)
    {
        const float LinkWidth=D.Links.Num()>2?169.f:Left;
        const float LX=L+(D.Links.Num()>2?175*(I%2):0);
        const float LY=Y+430+33*(D.Links.Num()>2?I/2:I);
        if(Button(D.Links[I].Name,LX,LY,LinkWidth,30)&&Ready){Visit(D.Links[I].Key);return;}
    }
    if(D.Width>1)
    {
        const bool Town=D.bDeveloped;
        const bool Farm=D.Layer==TEXT("parcels");
        const bool Show=Button(TEXT("Show on map"),L,Y+510,Town||Farm?169:Left,36,true);
        const bool Manage=(Town||Farm)&&Button(Town?TEXT("City council"):TEXT("Farm tools"),L+175,Y+510,169,36);
        if((Show||Manage)&&Ready)
        {
            D.bOpen=false;
            ChooseTray(-1);
            if(Manage&&Farm)ChooseTray(4);
            else if(Manage&&Town)OpenCouncil(D.Target);
            else{SwitchPanel(0);bInspector=true;}
            Heading=-90;Tilt=D.Pitch;Span=D.Width;Centre=D.Target;Point=D.Target;
            bExpandedMap=false;Overlay=Manage?FString():D.Layer;
            SurveyPage=Farm?4:2;bView=true;
            if(!Manage||!Town)Action(TEXT("inspect"));
            return;
        }
    }
    Label(D.Group.ToUpper()+FString::Printf(TEXT("   /   %d"),D.Count),R,Y+162,13,Accent,Right-168);
    Label(D.Column,R+Right-(D.Tab==TEXT("seats")?254:102),Y+162,13,Muted,155);
    for(int32 I=0;I<D.Rows.Num();++I)
    {
        const auto& Row=D.Rows[I];
        const float Top=Y+185+I*44;
        const float Cut=Row.Other.IsEmpty()?Right-112:Right*.5f;
        const bool Over=Hover(R,Top,Right,42);
        Box(R,Top,Right,42,Over?Line:Well);
        Label(Row.Name,R+9,Top+3,15,White,Cut-18);
        Label(Row.Note,R+9,Top+22,12,Muted,Cut-18);
        if(!Row.Other.IsEmpty())Box(R+Cut,Top+4,1,34,Line);
        Label(Row.Value,R+Cut+10,Top+12,15,Accent,Right-Cut-16);
        if(Ready&&bClick&&Over)
        {
            bClick=false;
            Visit(Mouse.X>=R+Cut&&!Row.Other.IsEmpty()?Row.Other:Row.Key);
            return;
        }
    }
    if(!D.Count&&Ready)Label(Route.Query.IsEmpty()?TEXT("No entries here yet."):TEXT("No matches. Try a shorter name."),R,Y+201,15,Muted);
    if(D.Layer==TEXT("city")&&D.bDeveloped&&D.Stats.Contains(TEXT("cityId")))
    {
        const float Top=Y+376;
        Box(R,Top,Right,1,Line);
        Label(TEXT("HOUSEHOLD TARGET"),R,Top+12,13,Accent,Right,true);
        const FString Current=D.Stats.FindRef(TEXT("householdTarget"));
        Label(TEXT("Current target   ")+Current,R+Right-186,Top+12,13,White,186);
        if(D.Stats.FindRef(TEXT("canSetTarget"))==TEXT("1"))
        {
            const FString PriorGoal=D.HouseholdGoal;
            const bool Enter=D.bEditGoal&&Press(EKeys::Enter);
            HouseholdField(D.HouseholdGoal,D.bEditGoal,D.bReplaceGoal,R,Top+37,Right-127);
            if(PriorGoal!=D.HouseholdGoal)D.GoalStatus.Reset();
            const bool Valid=!D.HouseholdGoal.IsEmpty();
            const bool CanApply=Ready&&Valid&&!D.bApplyingGoal&&Queue.Num()<10&&Link.Ready();
            if((Button(D.bApplyingGoal?TEXT("Applying..."):TEXT("Set target"),R+Right-118,Top+37,118,30,CanApply)||Enter)&&CanApply)
            {
                Action(TEXT("households"),D.Stats.FindRef(TEXT("cityId")),FCString::Atoi(*D.HouseholdGoal));
                D.bApplyingGoal=true;D.bEditGoal=false;D.GoalStatus.Reset();
            }
            if(!D.GoalStatus.IsEmpty())
            {
                if(D.bGoalFailed)Box(R,Top+78,3,34,Accent);
                Paragraph(D.GoalStatus,R+8,Top+81,Right-8,2,14);
            }
            else Label(TEXT("Enter 0 to 99,999. Lower targets keep existing homes."),R,Top+81,14,Muted,Right);
        }
        else Label(TEXT("Only the host can change this city's target."),R,Top+49,15,Muted,Right);
    }
    const bool Wheel=Hover(R,Y+155,Right,345);
    int32 Next=Route.Page;
    if(Button(TEXT("Previous"),R,Y+510,115,36)||(Wheel&&Press(EKeys::MouseScrollUp))||Press(EKeys::PageUp))--Next;
    if(Button(TEXT("Next"),R+Right-115,Y+510,115,36)||(Wheel&&Press(EKeys::MouseScrollDown))||Press(EKeys::PageDown))++Next;
    Label(Ready?FString::Printf(TEXT("Page %d of %d"),Route.Page+1,D.Pages):FString(TEXT("Updating...")),R+214,Y+519,14,Muted);
    if(Ready&&Next!=Route.Page&&Next>=0&&Next<D.Pages){Route.Page=Next;D.bDirty=true;D.Refresh=0;}
}
