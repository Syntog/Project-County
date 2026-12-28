#include "Dom/JsonObject.h"
#include "GameFramework/PlayerController.h"
#include "Serialization/JsonSerializer.h"
#include "CountyGame.h"

namespace
{
    struct FCountySurveyLayer
    {
        const TCHAR* Label;
        const TCHAR* Id;
    };
    const FCountySurveyLayer SurveyLand[]={
        {TEXT("Natural"),TEXT("")},{TEXT("Fertility"),TEXT("fertility")},
        {TEXT("Elevation"),TEXT("elevation")},{TEXT("Slope"),TEXT("slope")},
        {TEXT("Water"),TEXT("water")},{TEXT("Forest"),TEXT("forest")}
    };
    const FCountySurveyLayer SurveyDiagnostics[]={
        {TEXT("Road classes"),TEXT("roadnet")},{TEXT("Structures"),TEXT("structures")},
        {TEXT("Farm parcels"),TEXT("parcels")},{TEXT("City phases"),TEXT("phases")},
        {TEXT("Water depth"),TEXT("depth")},{TEXT("Shorelines"),TEXT("shoreline")}
    };
    const FCountySurveyLayer SurveyUses[]={
        {TEXT("Agriculture"),TEXT("agriculture")},{TEXT("Housing"),TEXT("housing")},
        {TEXT("Commerce"),TEXT("commerce")},{TEXT("Industry"),TEXT("industry")},
        {TEXT("Settlement"),TEXT("settlement")},{TEXT("Transport"),TEXT("transportation")}
    };
    const FCountySurveyLayer SurveyGovernment[]={
        {TEXT("Authority"),TEXT("government")},{TEXT("Town limits"),TEXT("city")},
        {TEXT("County"),TEXT("county")},{TEXT("Rural areas"),TEXT("rural")},
        {TEXT("State"),TEXT("state")},{TEXT("Nation"),TEXT("nation")}
    };
    const FCountySurveyLayer SurveyGrowth[]={
        {TEXT("Pressure"),TEXT("pressure")},{TEXT("Districts"),TEXT("neighborhoods")},
        {TEXT("Subdivisions"),TEXT("subdivisions")},{TEXT("Street plans"),TEXT("streets")},
        {TEXT("Arterials"),TEXT("arterials")},{TEXT("Widening"),TEXT("widening")}
    };
}


void FCountySidebar::Receive(const FCountyFrame& Frame)
{
    if(Request.IsEmpty()||Request!=Frame.Name)return;
    Request.Reset();
    Error.Reset();
    if(!Frame.Ok){Error=Frame.Status;return;}
    TSharedPtr<FJsonObject> Data;
    if(!FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(Frame.Detail),Data)||!Data.IsValid())
    {Error=TEXT("Unable to read inspector.");return;}
    Current=Frame.Name;
    Values.Reset();Rows.Reset();
    for(const auto& Pair:Data->GetObjectField(TEXT("values"))->Values)Values.Add(FString(Pair.Key.ToView()),Pair.Value->AsString());
    for(const auto& Entry:Data->GetArrayField(TEXT("rows")))
    {
        auto& Row=Rows.AddDefaulted_GetRef();
        const auto& Item=Entry->AsObject();
        Row.Key=Item->GetStringField(TEXT("key"));
        Row.Name=Item->GetStringField(TEXT("name"));
        Row.Note=Item->GetStringField(TEXT("note"));
        Row.Value=Item->GetStringField(TEXT("value"));
        Row.Other=Item->GetStringField(TEXT("other"));
    }
    Page=Data->GetIntegerField(TEXT("page"));
    Pages=Data->GetIntegerField(TEXT("pages"));
    Target=FVector2D(Frame.CX,Frame.CY);Span=Frame.Span;
    bFocus=Current==TEXT("next")||Current==TEXT("remote");
    if(bFocus)Current=TEXT("farm");
}

void ACountyHUD::SurveyTools()
{
    auto& S=Sidebar;
    const auto Ink=FLinearColor::FromSRGBColor(FColor(25,26,30));
    const auto Well=FLinearColor::FromSRGBColor(FColor(38,42,49));
    const auto Dark=FLinearColor::FromSRGBColor(FColor(57,62,72));
    const auto Border=FLinearColor::FromSRGBColor(FColor(68,73,80));
    const auto Gold=FLinearColor::FromSRGBColor(FColor(255,190,64));
    const auto Mint=FLinearColor::FromSRGBColor(FColor(110,223,188));
    const auto Sky=FLinearColor::FromSRGBColor(FColor(129,201,242));
    const auto Warm=FLinearColor::FromSRGBColor(FColor(247,159,102));
    const auto Paper=FLinearColor::FromSRGBColor(FColor(242,243,245));
    const auto Quiet=FLinearColor::FromSRGBColor(FColor(185,194,204));
    const float X=16,Y=Layers.bOpen?90:56,L=X+12;
    auto Right=[&](FString Text,float End,float Top,float Width,float Size,FLinearColor Color,bool Bold=false)
    {
        Label(Text,End-FMath::Min(Width,TextWidth(Text,Size,Bold)),Top,Size,Color,Width,Bold);
    };
    auto Center=[&](FString Text,float Start,float Top,float Width,float Size,FLinearColor Color,bool Bold=false)
    {
        Label(Text,Start+FMath::Max(0.f,(Width-TextWidth(Text,Size,Bold))*.5f),Top,Size,Color,Width,Bold);
    };
    auto Hit=[&](float Left,float Top,float Width,float Height)
    {
        if(!Hover(Left,Top,Width,Height))return false;
        bOver=true;
        if(!bClick)return false;
        bClick=false;
        return true;
    };
    auto Read=[&](const FString& Key,FString Missing=TEXT("-"))
    {
        if(const auto* Value=S.Values.Find(Key))return *Value;
        return Missing;
    };
    auto Number=[&](const FString& Key){return FCString::Atoi(*Read(Key));};
    auto Request=[&](FString Kind,FVector2D At,double Value=0,bool Priority=false)
    {
        if(!Link.Ready()||!S.Request.IsEmpty()||Link.Pending==TEXT("sidebar")||
            Queue.ContainsByPredicate([](const FCountyOrder& Order){return Order.Action==TEXT("sidebar");}))return false;
        if(!Priority&&(Link.IsBusy()||Queue.Num()||bView)&&!bTest)return false;
        const FVector2D Cursor=Point;Point=At;
        const int32 Prior=Queue.Num();
        Action(TEXT("sidebar"),Kind,Value);
        Point=Cursor;
        if(Prior==Queue.Num())return false;
        S.Request=Kind;S.LastPoint=At;S.Refresh=Elapsed+.12;
        return true;
    };
    auto Poll=[&](const FString& Kind,FVector2D At,double Value=0)
    {
        const bool Moved=FVector2D::Distance(At,S.LastPoint)>.5;
        if(Kind!=S.Current || S.Refresh==0 || (!bTest&&Elapsed>=S.Refresh&&(Moved || Elapsed>S.Refresh+.38)))
            Request(Kind,At,Value);
    };
    auto* PC=GetOwningPlayerController();
    auto Pages=[&](float Top,float Height,float End)
    {
        if(S.Pages<2)return;
        int32 Page=S.Page;
        if(Hover(X,Top,End-X,Height))
        {
            if(PC->WasInputKeyJustPressed(EKeys::MouseScrollUp))--Page;
            if(PC->WasInputKeyJustPressed(EKeys::MouseScrollDown))++Page;
        }
        if(Segment(TEXT(""),TEXT("arrowUp"),End-19,Top,18,20))--Page;
        if(Segment(TEXT(""),TEXT("arrowDown"),End-19,Top+Height-20,18,20))++Page;
        Box(End-13,Top+21,5,Height-42,Border);
        Box(End-13,Top+21+(Height-52)*S.Page/(S.Pages-1),5,10,Gold);
        if(Page!=S.Page&&Page>=0&&Page<S.Pages&&S.Request.IsEmpty()){S.Page=Page;S.Refresh=0;}
    };
    const bool Farms=bTray&&Tray==4,Cities=bTray&&Tray==3;
    if(S.bClosed&&(Farms||Cities)&&Tool!=TEXT("town"))return;
    if(!S.Error.IsEmpty()){Message=S.Error;S.Error.Reset();bFail=true;ShowUntil=Elapsed+3;}
    if(SurveyPin.IsSet()&&!Cities)
    {
        FVector2D Position;
        if(PC->ProjectWorldLocationToScreen(GamePosition(SurveyPin.GetValue(),2),Position))
        {
            Position/=Unit;
            if(Position.Y>51)
            {
                auto Disc=[&](int32 Radius,FLinearColor Color)
                {
                    for(int32 K=-Radius;K<=Radius;++K)
                    {
                        float DX=FMath::Sqrt(float(Radius*Radius-K*K));
                        Box(Position.X-DX,Position.Y+K,2*DX,1.2f,Color);
                    }
                };
                Disc(10,Ink);Disc(8,Gold);Disc(4,Ink);
            }
        }
    }
    if(Cities)
    {
        if(Tool==TEXT("town"))
        {
            const bool Guest=County.Network.StartsWith(TEXT("Guest"));
            const float Height=Guest?70.f:153.f;
            FrameBox(X,Y,300,Height);
            bOver|=Hover(X,Y,300,Height);
            if(Segment(TEXT(""),TEXT("close"),X+266,Y+4,28,27)){ChooseTray(-1);return;}
            Label(TEXT("HOUSEHOLD TARGET"),L,Y+12,13,Gold,235,true);
            if(Guest){Label(TEXT("Only the host can place a city."),L,Y+40,14,Quiet,276);return;}
            HouseholdField(PlacementGoal,bEditingHomes,bReplaceHomes,L,Y+38,276);
            const int32 Count=FCString::Atoi(*PlacementGoal);
            const bool Valid=!PlacementGoal.IsEmpty()&&Count>=0&&Count<=99999;
            Label(TEXT("Enter 0 to 99,999 or choose a preset."),L,Y+79,13,Valid?Quiet:Warm,276);
            if(Valid)
            {
                Label(Count?TEXT("Starts empty and grows as time passes."):TEXT("Starts empty until you raise the target."),L,Y+102,13,Paper,276);
                Label(TEXT("Change the target in the city directory."),L,Y+126,13,Mint,276);
            }
            return;
        }
        const bool DirectoryTool=Tool==TEXT("inspect");
        if(!DirectoryTool&&S.bSeats){S.bSeats=false;S.Page=0;}
        const FString Kind=S.bSeats?TEXT("seats"):TEXT("cities");
        const float H=DirectoryTool?362:326,End=X+288;
        FrameBox(X,Y,300,H);
        bOver|=Hover(X,Y,300,H);
        Poll(Kind,bMapHit&&!bOver?Point:Centre,S.Page);
        if(Segment(TEXT(""),TEXT("close"),X+266,Y+4,28,27)){ChooseTray(-1);return;}
        if(DirectoryTool&&Number(TEXT("hasSeats"))==1)
        {
            if(Segment(TEXT("Developed"),TEXT(""),L,Y+4,118,27,!S.bSeats)&&S.bSeats)
            {S.bSeats=false;S.Page=0;S.Refresh=0;return;}
            if(Segment(TEXT("County seats"),TEXT(""),L+118,Y+4,126,27,S.bSeats)&&!S.bSeats)
            {S.bSeats=true;S.Page=0;S.Refresh=0;return;}
        }
        else Label(TEXT("CITY DIRECTORY"),L,Y+12,13,Gold,222,true);
        if(Kind!=S.Current)return;
        if(!S.bSeats)
        {
            Label(TEXT("Economic desirability"),L,Y+39,14,Paper);
            Right(Read(TEXT("score"))+TEXT(" / 100"),End,Y+39,80,14,Mint,true);
            Box(L,Y+61,276,5,Border);Box(L,Y+61,2.76f*Number(TEXT("score")),5,Mint);
            const TCHAR* Subjects[]={TEXT("Farms"),TEXT("Processors"),TEXT("Groceries")};
            for(int32 I=0;I<3;I++)
            {
                const float A=L+92*I;
                if(I)Box(A,Y+75,1,32,Border);
                Center(Read(FString(Subjects[I]).ToLower()),A,Y+73,92,15,Paper,true);
                Center(Subjects[I],A,Y+95,92,13,Quiet);
            }
            Label(TEXT("Supported homes"),L,Y+117,13,Paper);
            Right(Read(TEXT("homes")),End,Y+117,144,13,Paper);
            Label(Read(TEXT("sales")),L,Y+139,12,Quiet,276);
            if(Hover(L,Y+135,276,20))Tip=Read(TEXT("trade"));
            Box(L,Y+158,276,1,Border);
        }
        const float Top=Y+(S.bSeats?60:184),Height=S.bSeats?254:126;
        const float R=End-(S.Pages>1?20:0);
        Label(S.bSeats?TEXT("County"):TEXT("Settlement"),L,Top-20,12,Quiet);
        if(!S.bSeats)Right(TEXT("Stage"),R-74,Top-20,65,12,Quiet);
        Right(S.bSeats?TEXT("County seat"):TEXT("Residents"),R,Top-20,110,12,Quiet);
        Pages(Top,Height,End);
        if(S.Rows.IsEmpty())
        {
            Icon(TEXT("cities"),L+123,Top+3,30,Quiet);
            Center(TEXT("No developed settlements yet"),L,Top+40,276,15,Paper,true);
            Center(TEXT("Choose Place city to start a settlement."),L,Top+65,276,13,Quiet);
        }
        for(int32 I=0;I<S.Rows.Num();++I)
        {
            const auto& Row=S.Rows[I];
            const float T=Top+28*I;
            Box(L,T,R-L,1,Border);
            if(Hover(L,T,R-L,28))Box(L,T+1,R-L,27,Dark);
            if(!S.bSeats)
            {
                if(Row.Other==TEXT("!"))Label(TEXT("!"),L+4,T+6,14,Gold);
                else Icon(TEXT("pin"),L+1,T+7,14,Gold);
                Label(Row.Name,L+19,T+6,13,Paper,R-L-161);
                Right(Row.Note,R-74,T+6,64,13,Quiet);
            }
            else Label(Row.Name,L,T+6,13,Paper,122);
            Right(Row.Value,R,T+6,S.bSeats?123:69,13,Paper);
            if(Hit(L,T,R-L,28))
            {
                OpenDirectory(S.bSeats&&Mouse.X>L+126?Row.Other:Row.Key);
                Directory.bLocate=true;return;
            }
        }
        if(DirectoryTool&&Segment(TEXT("Government directory    G"),TEXT("crest"),X+1,Y+326,298,35))
            OpenDirectory(TEXT("government"));
        return;
    }
    if(Farms)
    {
        auto Focus=[&]()
        {
            Centre=S.Target;Span=FMath::Clamp(S.Span,64.,County.Extent);
            Tilt=74;Heading=-102;bView=true;
        };
        if(S.bFocus)
        {
            S.bFocus=false;
            SurveyPin=S.Target;
            if(bFirst&&Tool==TEXT("operator"))FarmReview=S.Target;
            Focus();
        }
        const bool Fixed=SurveyPin.IsSet();
        const bool Selected=Fixed&&Number(TEXT("farm"))>0;
        const float H=Selected?445:253;
        FrameBox(X,Y,300,H);bOver|=Hover(X,Y,300,H);
        if(Fixed||(!bOver&&bMapHit))Poll(TEXT("farm"),SurveyPin.Get(Point));
        else Poll(TEXT("summary"),Centre);
        if(Segment(TEXT(""),TEXT("close"),X+269,Y+2,28,28))
        {Select(TEXT("inspect"));SurveyPin.Reset();S.bClosed=true;return;}
        if(Fixed)
        {
            if(Selected&&Segment(TEXT(""),TEXT("pin"),X+238,Y+2,28,28))Focus();
            if(Segment(TEXT("Unpin"),TEXT(""),X+166,Y+2,70,28))
            {Select(TEXT("inspect"));SurveyPin.Reset();S=FCountySidebar();return;}
        }
        Label(Number(TEXT("farm"))?TEXT("FARM ")+Read(TEXT("farm")):TEXT("REGIONAL FARMS"),L,Y+9,14,Gold,150,true);
        auto Visit=[&](bool Remote)
        {
            if(!Request(Remote?TEXT("remote"):TEXT("next"),Centre,Selected?Number(TEXT("farm")):0,true))
                Tip=TEXT("Finishing the current request. Try again.");
        };
        if(Segment(Selected?TEXT("Next farm"):TEXT("Visit farm"),TEXT("farms"),X+1,Y+34,149,33)){Visit(false);return;}
        if(Segment(TEXT("Remote farm"),TEXT(""),X+150,Y+34,149,33)){Visit(true);return;}
        for(int32 I=0;I<FMath::Min(Selected?9:6,S.Rows.Num());++I)
        {
            const auto& Row=S.Rows[I];
            float T=Y+68+25*I;
            Box(X+1,T,298,1,Border);
            Label(Row.Name,L,T+6,13,Paper,133);
            Right(Row.Value,X+288,T+6,145,13,I==0||Row.Key==TEXT("selected")?Gold:
                Row.Key==TEXT("limited")?Warm:Row.Key==TEXT("ok")?Mint:Quiet);
        }
        const bool Guest=County.Network.StartsWith(TEXT("Guest"));
        if(!Selected)
        {
            Label(TEXT("Pin a farm or field"),L,Y+225,13,Quiet);
            if(!Guest&&Segment(TEXT("Found farm"),TEXT("farms"),X+161,Y+218,132,30,Tool==TEXT("farm")))
                Select(Tool==TEXT("farm")?TEXT("inspect"):TEXT("farm"));
            return;
        }
        const float T=Y+293;
        auto Submit=[&](const TCHAR* Task,const TCHAR* Mode)
        {
            const FVector2D Cursor=Point;
            Point=FarmReview.Get(SurveyPin.GetValue());Action(Task,Mode);Point=Cursor;
            Select(TEXT("inspect"));S.Refresh=0;
        };
        if(Guest)Center(TEXT("The host manages farms"),L,T+10,276,13,Quiet);
        else if(Tool==TEXT("operator")||Tool==TEXT("divide"))
        {
            const bool Divide=Tool==TEXT("divide");
            if(FarmReview.IsSet())
            {
                const FString Confirm=Divide?TEXT("Confirm division"):TEXT("Join operator ")+Read(TEXT("operator"));
                if(Segment(Confirm,TEXT(""),X+1,T,164,33,true))
                    Submit(Divide?TEXT("divide"):TEXT("operator"),Divide?TEXT(""):TEXT("join"));
            }
            else Center(TEXT("Choose another farm"),X+1,T+8,164,13,Quiet);
            if(Segment(TEXT("Cancel"),TEXT(""),X+165,T,134,33))Select(TEXT("inspect"));
            Label(Divide?TEXT("Move the pinned field to a new farm?"):TEXT("Use Next farm or click another farm."),L,T+46,13,Quiet,276);
            Label(Divide?TEXT("It needs room for a yard and road access."):TEXT("Both farms retain their yards and fields."),L,T+68,13,Quiet,276);
        }
        else
        {
            if(Segment(TEXT("Manage together"),TEXT(""),X+1,T,164,33))
            {
                Select(TEXT("operator"),TEXT("join"));First=SurveyPin.GetValue();bFirst=true;
            }
            if(Number(TEXT("size"))>1)
            {
                if(Segment(TEXT("Separate"),TEXT(""),X+165,T,134,33))Submit(TEXT("operator"),TEXT("split"));
            }
            else Center(TEXT("Independent"),X+165,T+9,134,13,Quiet);
            if(S.Values.Contains(TEXT("field")))
            {
                if(Segment(TEXT("Divide into a new farm"),TEXT(""),L,T+41,276,32))
                {Select(TEXT("divide"));FarmReview=SurveyPin.GetValue();}
            }
            else Center(TEXT("Pin a field to divide it into a new farm."),L,T+48,276,13,Quiet);
            if(Segment(TEXT("Farm details"),TEXT(""),L,T+77,135,28))OpenDirectory(TEXT("farm"));
            if(Segment(TEXT("Found farm"),TEXT(""),L+140,T+77,136,28,Tool==TEXT("farm")))
                Select(Tool==TEXT("farm")?TEXT("inspect"):TEXT("farm"));
        }
        Box(X+1,Y+409,298,35,Well);
        Label(TEXT("Government"),L,Y+419,13,Quiet);
        Right(Read(TEXT("authority")),X+288,Y+419,184,13,Gold,true);
        if(Hit(X+1,Y+409,298,35))
        {
            FVector2D Pin=S.Target;ChooseTray(-1);
            SurveyPin=Pin;bInspector=true;SurveyPage=2;
        }
        return;
    }
    if(SurveyPage==1||SurveyPage==2)
    {
        const bool Local=SurveyPage==2;
        const FString Kind=Local?TEXT("address"):TEXT("land");
        const float End=X+286;
        const TCHAR* const Sites[]={TEXT("Agriculture"),TEXT("Housing"),TEXT("Commerce"),TEXT("Industry"),TEXT("Settlement"),TEXT("Transportation")};
        auto MapTint=[&]()
        {
            const TCHAR* const Suffix[]={TEXT("-area"),TEXT("-site"),TEXT("")};
            if(S.bTint&&SurveyPage==1)
            {
                Layers.Active.Remove(TEXT("phases"));Layers.Active.Remove(TEXT("fertility"));
                Overlay=FString(Sites[S.Use]).ToLower()+Suffix[S.Mode];
            }
            else Overlay.Reset();
            bView=true;
        };
        if(S.Current.IsEmpty()&&S.Request.IsEmpty()&&!Overlay.IsEmpty()&&!Local)
        {
            for(int32 I=0;I<6;++I)if(Overlay.StartsWith(Sites[I],ESearchCase::IgnoreCase))S.Use=I;
            S.Mode=Overlay.EndsWith(TEXT("-area"))?0:Overlay.EndsWith(TEXT("-site"))?1:2;
        }
        FrameBox(X,Y,298,530);bOver|=Hover(X,Y,298,530);
        const bool Pinned=SurveyPin.IsSet();
        const bool Visible=Pinned||(bMapHit&&!bOver);
        if(Visible)Poll(Kind,SurveyPin.Get(Point),S.Use);
        Box(X+1,Y+1,296,32,Dark);
        if(Segment(TEXT("Land survey"),TEXT(""),X+1,Y+1,90,31,!Local)&&Local)
        {SurveyPage=1;MapTint();S.Refresh=0;return;}
        if(Segment(TEXT("Government"),TEXT(""),X+91,Y+1,101,31,Local)&&!Local)
        {SurveyPage=2;MapTint();S.Refresh=0;return;}
        if(Pinned&&Segment(TEXT("Unpin"),TEXT(""),X+192,Y+1,73,31))
        {SurveyPin.Reset();S.Refresh=0;}
        if(Segment(TEXT(""),TEXT("close"),X+267,Y+2,28,28)){ChooseTray(-1);return;}
        Center(Pinned?TEXT("Pinned    Click to move the pin"):TEXT("Click the map to pin a site"),L,Y+499,274,13,Pinned?Gold:Paper,true);
        // Keep the last hover visible while the pointer is over its own inspector.
        const bool Ready=S.Current==Kind&&(Visible||Hover(X,Y,298,530));
        auto Value=[&](const FString& Key,FString Fallback=TEXT("-")){return Ready?Read(Key,Fallback):Fallback;};
        auto Hint=[&](FString Text)
        {
            FrameBox(X,Y+536,298,28);
            Center(Text,L,Y+542,274,12,Paper);
            bOver|=Hover(X,Y+536,298,28);
        };
        if(Local)
        {
            Label(TEXT("LOCAL GOVERNMENT"),L,Y+44,12,Gold,143,true);
            Right(Value(TEXT("place"),TEXT("")),End,Y+44,132,13,Mint);
            Label(Value(TEXT("authority"),TEXT("Point to land on the map")),L,Y+65,19,Paper,274,true);
            Label(TEXT("COUNTYWIDE SERVICES"),L,Y+101,12,Quiet,274,true);
            Label(Value(TEXT("provider")),L,Y+122,15,Paper,274,true);
            Box(X+1,Y+151,296,29,Dark);Label(TEXT("LOCATION"),L,Y+158,12,Gold,274,true);
            const TCHAR* const Names[]={TEXT("State"),TEXT("County"),TEXT("County seat"),TEXT("City")};
            for(int32 I=0;I<4;++I)
            {
                float T=Y+184+I*32;
                if(Ready&&S.Rows.IsValidIndex(I))
                {
                    const auto& Row=S.Rows[I];
                    const bool Linkable=!Row.Key.IsEmpty();
                    if(Linkable&&Hover(L,T,274,32))Box(L,T,274,32,Well);
                    Label(Row.Name,L,T+8,13,Quiet,89);
                    Right(Row.Value+(Linkable?TEXT("   >"):TEXT("")),End,T+8,185,13,!Linkable?Quiet:I==0?Sky:I==1?Warm:Mint,true);
                    if(Linkable&&Hit(L,T,274,32)){OpenDirectory(Row.Key);return;}
                }
                else Label(Names[I],L,T+8,13,Quiet);
            }
            Box(X+1,Y+319,296,29,Dark);
            Label(Value(TEXT("scope"),TEXT("LOCAL"))+TEXT(" TOTALS"),L,Y+326,12,Gold,274,true);
            const TCHAR* const Titles[]={TEXT("Residents"),TEXT("Residents / land sq mi"),TEXT("Land"),TEXT("Water")};
            const TCHAR* const Keys[]={TEXT("residents"),TEXT("density"),TEXT("land"),TEXT("water")};
            for(int32 I=0;I<4;++I)
            {
                float A=L+144*(I%2),T=Y+355+50*(I/2);
                Label(Titles[I],A,T,12,Quiet,132);
                Label(Value(Keys[I]),A,T+19,16,Paper,132,true);
            }
            if(Segment(TEXT("Government directory"),TEXT("crest"),L,Y+458,Pinned?185:274,32))
            {OpenDirectory(TEXT("government"));return;}
            if(Pinned && Segment(TEXT("Details"),TEXT(""),L+186,Y+458,88,32))
            {
                SurveyPage=0;
                Overlay.Reset();bView=true;
                const auto Cursor=Point;
                Point=SurveyPin.GetValue();Action(TEXT("inspect"));Point=Cursor;
            }
            return;
        }
        Label(Value(TEXT("status"),TEXT("Point to a site on the map")),L,Y+37,17,Paper,274,true);
        Label(Value(TEXT("policy"),TEXT("")),L,Y+58,13,Quiet,147);
        Right(Value(TEXT("place"),TEXT("")),End,Y+58,127,13,Mint);
        Label(TEXT("Governed by"),L,Y+81,13,Quiet);
        Right(Value(TEXT("authority"))+TEXT("   >"),End,Y+81,180,13,Gold,true);
        if(Hit(L,Y+76,274,24)){SurveyPage=2;MapTint();S.Refresh=0;return;}
        if(Hover(L,Y+76,274,24))Hint(TEXT("See local government and county services"));
        Box(L,Y+101,274,1,Border);
        const TCHAR* const Facts[]={TEXT("Grade"),TEXT("Fertility"),TEXT("Drainage"),TEXT("Connected"),TEXT("Road access"),TEXT("Job access")};
        const TCHAR* const Fields[]={TEXT("grade"),TEXT("soil"),TEXT("drainage"),TEXT("connected"),TEXT("road"),TEXT("jobs")};
        const TCHAR* const Notes[]={TEXT("Lower grades favor roads and buildings"),TEXT("Higher fertility favors crop production"),
            TEXT("Dry ground on low banks can still flood"),TEXT("Connected land in the 7.3-acre survey area"),
            TEXT("Proximity to a road with a dry approach"),TEXT("Road access to towns, farms and factories")};
        for(int32 I=0;I<6;++I)
        {
            float A=L+144*(I%2),T=Y+104+21*(I/2);
            Label(Facts[I],A,T+3,13,Quiet);
            Right(Value(Fields[I]),A+130,T+3,58,13,Paper,true);
            if(Hover(A,T,130,21))Hint(Notes[I]);
        }
        Box(X+1,Y+171,296,31,Dark);Label(TEXT("PROPERTY SCORES"),L,Y+179,12,Gold,130,true);
        Right(S.bTint?TEXT("Heatmap   50%"):TEXT("Heatmap    Off"),End-20,Y+179,122,12,Quiet);
        Box(End-14,Y+180,14,14,S.bTint?Gold:Border);
        if(S.bTint)Icon(TEXT("check"),End-14,Y+180,14,Ink);
        if(Hit(X,Y+171,298,31)){S.bTint=!S.bTint;MapTint();}
        if(Hover(X,Y+171,298,31))Hint(TEXT("Show or hide the suitability heatmap"));
        auto ScoreColor=[](int32 Score)
        {
            const FColor Ramp[]={FColor(221,48,79),FColor(255,127,38),FColor(255,222,75),FColor(101,239,139),FColor(0,202,226)};
            float T=FMath::Clamp(Score*.04f,0.f,4.f);int32 I=FMath::Min(3,int32(T));
            return FMath::Lerp(FLinearColor::FromSRGBColor(Ramp[I]),FLinearColor::FromSRGBColor(Ramp[I+1]),T-I);
        };
        for(int32 I=0;I<6;++I)
        {
            float T=Y+202+29*I;
            const bool Active=S.bTint&&S.Use==I;
            if(Active)
            {
                Box(X+1,T,296,29,FLinearColor::FromSRGBColor(FColor(81,64,40)));
                Box(X+1,T,3,29,Gold);
            }
            Label(Sites[I],L,T+7,13,Active?Gold:Paper,106,Active);
            auto Score=Value(TEXT("score")+FString::FromInt(I));
            int32 N=FCString::Atoi(*Score);
            Box(L+107,T+11,132,7,Border);
            if(N>0)Box(L+107,T+11,1.32f*N,7,ScoreColor(N));
            Right(Score,End,T+7,34,14,Paper,true);
            if(Hover(X,T,298,29))Hint(FString(TEXT("Show "))+Sites[I]+TEXT(" suitability on the map"));
            if(Hit(X,T,298,29)){S.Use=I;S.bTint=true;S.Refresh=0;MapTint();}
        }
        Box(L,Y+380,274,1,Border);
        Label(TEXT("MAP VIEW"),L,Y+390,12,Gold,120,true);
        Right(Sites[S.Use],End,Y+390,180,13,Paper,true);
        const TCHAR* const Modes[]={TEXT("Area"),TEXT("Property"),TEXT("Combined")};
        const TCHAR* const Tips[]={TEXT("Desirability of the surrounding area"),TEXT("Suitability of this specific site"),TEXT("65% area desirability + 35% property suitability")};
        for(int32 I=0;I<3;++I)
        {
            float A=L+92*I;
            const bool Active=I==S.Mode;
            Box(A,Y+414,90,48,Active?Gold:Well);
            Center(Modes[I],A,Y+418,90,13,Active?Ink:Paper,Active);
            const FString Score=Number(TEXT("use"))==S.Use?Value(FString(Modes[I]).ToLower()):FString(TEXT("-"));
            Center(Score,A,Y+437,90,16,Active?Ink:Paper,true);
            if(Hover(A,Y+414,90,48))Hint(Tips[I]);
            if(Hit(A,Y+414,90,48)){S.Mode=I;S.bTint=true;MapTint();}
        }
        Label(TEXT("0   Low"),L,Y+472,12,Quiet);
        for(int32 I=0;I<=50;++I)Box(L+56+3*I,Y+476,3,8,ScoreColor(2*I));
        Right(TEXT("High  100"),End,Y+472,64,12,Quiet);
        return;
    }
    FrameBox(12,78,273,478);bOver|=Hover(12,78,273,478);
    Label(TEXT("SURVEY"),26,93,15,Gold,180,true);
    if(Segment(TEXT(""),TEXT("close"),247,85,30,30)){ChooseTray(-1);return;}
    if(Segment(TEXT("Government directory"),TEXT("crest"),12,557,273,32)){OpenDirectory(TEXT("government"));return;}
    static const FLinearColor Accent(.91f,.56f,.16f,1);
    static const FLinearColor Muted(.62f,.72f,.73f,1);
    static const TCHAR* SurveyTabs[]={TEXT("Land"),TEXT("Use"),TEXT("Gov"),TEXT("Growth")};
    static const TCHAR* DefaultLayers[]={TEXT(""),TEXT("housing"),TEXT("government"),TEXT("pressure")};
    static const TCHAR* Titles[]={TEXT("TERRAIN"),TEXT("LAND SUITABILITY"),TEXT("GOVERNMENT"),TEXT("CITY GROWTH"),TEXT("MAP DIAGNOSTICS")};
    auto Activate=[this](const FString& Id)
    {
        Select(TEXT("inspect"));
        Overlay=Id;
        bView=true;
    };
    float PageX=26;
    for(int32 I=0;I<4;I++)
    {
        const float Width=I==3?71.f:54.f;
        if(Button(SurveyTabs[I],PageX,131,Width,29,SurveyPage==I || (I==0 && SurveyPage==4)))
        {
            SurveyPage=I;
            Activate(DefaultLayers[I]);
        }
        PageX+=Width+4;
    }
    Label(Titles[SurveyPage],26,171,12,Accent);
    const FCountySurveyLayer* SurveyChoices=SurveyPage==0?SurveyLand:SurveyPage==1?SurveyUses:
        SurveyPage==2?SurveyGovernment:SurveyPage==3?SurveyGrowth:SurveyDiagnostics;
    const FString Suffix=Overlay.EndsWith(TEXT("-area"))?TEXT("-area"):
        Overlay.EndsWith(TEXT("-site"))?TEXT("-site"):TEXT("");
    for(int32 I=0;I<6;I++)
    {
        FString Id=SurveyChoices[I].Id;
        if(SurveyPage==1)Id+=Suffix;
        if(Button(SurveyChoices[I].Label,I%2?151:26,190+(I/2)*34,120,29,Overlay==Id))Activate(Id);
    }
    float ReadingY=304;
    if(SurveyPage==0)
    {
        if(Button(TEXT("More layers"),26,292,120,29))
        {
            SurveyPage=4;
            Activate(TEXT("roadnet"));
        }
        if(Button(TEXT("Inspect"),151,292,120,29,Tool==TEXT("inspect")))Select(TEXT("inspect"));
        if(Button(TEXT("Distance"),26,326,120,29,Tool==TEXT("measure")))
        {
            Overlay.Empty(); bView=true; Select(TEXT("measure"));
        }
        if(Button(TEXT("Area"),151,326,120,29,Tool==TEXT("area")))
        {
            Overlay.Empty(); bView=true; Select(TEXT("area"));
        }
        ReadingY=368;
    }
    else if(SurveyPage==1)
    {
        const TCHAR* ViewNames[]={TEXT("Blend"),TEXT("Area"),TEXT("Site")};
        const TCHAR* Endings[]={TEXT(""),TEXT("-area"),TEXT("-site")};
        for(int32 I=0;I<3;I++)
        {
            if(Button(ViewNames[I],26+83*I,292,79,29,Suffix==Endings[I]))
                Activate(Overlay.LeftChop(Suffix.Len())+Endings[I]);
        }
        const FColor Ramp[]={FColor(221,48,79),FColor(255,127,38),FColor(255,222,75),FColor(101,239,139),FColor(0,202,226)};
        for(int32 I=0;I<5;I++)Box(26+49*I,332,49,6,FLinearColor::FromSRGBColor(Ramp[I]));
        Label(TEXT("0    Low"),26,343,12,Muted);
        Label(TEXT("High   100"),213,343,12,Muted);
        Label(TEXT("Blend uses 65% area and 35% site."),26,363,12,Muted,245);
        ReadingY=385;
    }
    else
    {
        const TCHAR* Hint=TEXT("Click the map to pin an address and see the responsible authorities.");
        if(Overlay==TEXT("pressure"))Hint=TEXT("Lots needed by district. Blue covers demand, green needs 1-3, gold 4-8 and red 9 or more.");
        if(Overlay==TEXT("neighborhoods"))Hint=TEXT("Colors separate districts. Click one to see households, streets and vacant lots.");
        if(Overlay==TEXT("subdivisions"))Hint=TEXT("Purple is planned, blue approved, gold building, green open and teal filled. Zoom in for individual lots.");
        if(Overlay==TEXT("streets"))Hint=TEXT("Click a subdivision to inspect its street plan and lots.");
        if(Overlay==TEXT("arterials"))Hint=TEXT("Red arterials, cyan collectors. Dashed routes are planned. Click a route to inspect its stage.");
        if(Overlay==TEXT("widening"))Hint=TEXT("Blue roads are within capacity. Gold marks traffic concerns and white marks added width.");
        if(Overlay==TEXT("rural"))Hint=TEXT("Totals cover land outside incorporated towns in the selected county. Gray marks incorporated areas.");
        if(Overlay==TEXT("state"))Hint=TEXT("State boundaries follow county lines on generated maps.");
        if(Overlay==TEXT("nation"))Hint=TEXT("National totals include every county and homes beyond county limits.");
        if(Overlay==TEXT("roadnet"))Hint=TEXT("Red highways, yellow county roads, orange arterials, blue collectors, tan gravel and white local streets.");
        if(Overlay==TEXT("structures"))Hint=TEXT("Blue marks bridges. Orange marks tunnels. Click a road for details.");
        if(Overlay==TEXT("parcels"))Hint=TEXT("Each color groups parcels on the same farm. Click a field for its use and acreage.");
        if(Overlay==TEXT("phases"))Hint=TEXT("Local development runs from red to cyan. Click a town for its current lot sizes.");
        if(Overlay==TEXT("depth"))Hint=TEXT("Darker blues show deeper water. Depth bands begin at 1, 3 and 15 meters.");
        if(Overlay==TEXT("shoreline"))Hint=TEXT("Gold marks the dry edge of surface water at this zoom. Click the water to measure depth.");
        Paragraph(Hint,26,ReadingY,245,4,12);
        ReadingY+=70;
    }
    Label(Tool==TEXT("measure")?TEXT("DISTANCE AND GRADE"):Tool==TEXT("area")?TEXT("AREA"):TEXT("SURVEY READING"),26,ReadingY,12,Accent);
    const TCHAR* Prompt=Tool==TEXT("area")?TEXT("Mark opposite corners of a rectangle."):
        Tool==TEXT("measure")?TEXT("Mark two points for distance, elevation change and grade."):
        TEXT("Click a site for land and development details.");
    const bool AwaitingPoints=(Tool==TEXT("area") || Tool==TEXT("measure")) && !bMeasured;
    Paragraph(AwaitingPoints || County.Detail.IsEmpty()?FString(Prompt):County.Detail,26,ReadingY+21,245,8,13);
}
