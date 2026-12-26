// Signal's layout uses the same logical dimensions as the Unity workshop.
// Keep the source art in the packaged simulation, shared with the editor.
#include "ImageUtils.h"
#include "Misc/ConfigCacheIni.h"
#include "HAL/PlatformProcess.h"
void ACountyHUD::LoadArt()
{
#if WITH_EDITOR
    FString Base=FPaths::ProjectDir()/TEXT("Local/Simulation/Interface");
#else
    FString Base=FString(FPlatformProcess::BaseDir())/TEXT("Simulation/Interface");
#endif
    for(const TCHAR* Sub:{TEXT(""),TEXT("Coastline"),TEXT("Signal")})
    {
        const FString Folder=Base/Sub;
        TArray<FString> Files;
        IFileManager::Get().FindFiles(Files,*(Folder/TEXT("*.*")),true,false);
        for(const FString& File:Files)
        {
            if(!File.EndsWith(TEXT(".png"))&&!File.EndsWith(TEXT(".jpg")))continue;
            if(UTexture2D* Tex=FImageUtils::ImportFileAsTexture2D(Folder/File))
            {
                Tex->Filter=TF_Bilinear;
                Art.Add(FPaths::GetBaseFilename(File),Tex);
            }
        }
    }
}

void ACountyHUD::Image(FString Name,float X,float Y,float W,float H,FLinearColor Color)
{
    if(auto* Pic=Art.Find(Name))
        DrawTexture(Pic->Get(),X*Unit,Y*Unit,W*Unit,H*Unit,0,0,1,1,Color,BLEND_Translucent);
}

void ACountyHUD::Icon(FString Name,float X,float Y,float Size,FLinearColor Color)
{
    if(Name==TEXT("ruler"))
    {
        Box(X,Y+Size*.27,Size,Size*.48,Color);
        Box(X+1,Y+Size*.27+1,Size-2,Size*.48-2,Color==Ink?Gold:PanelBg);
        for(int I=1;I<5;++I)Box(X+I*Size/5,Y+Size*.27,1,I%2?3:5,Color);
        return;
    }
    Image(Name,X,Y,Size,Size,Color);
}

bool ACountyHUD::Segment(FString Text,FString Pic,float X,float Y,float W,float H,bool Active)
{
    const bool Hot=Hover(X,Y,W,H);
    Box(X,Y,W,H,Active?Gold:Hot?Focus:PanelBg);
    if(!Active)Box(X,Y,1,H,Line);
    const float Size=Pic.IsEmpty()?0:Text.IsEmpty()?FMath::Min(19.f,FMath::RoundToFloat(H*.54f)):16.f;
    const float Font=13;
    const bool Bold=Active||!Pic.IsEmpty();
    const float TW=TextWidth(Text,Font,Bold);
    const float Pad=Pic.IsEmpty()?0:Size+(Text.IsEmpty()?0:6);
    const float Left=X+FMath::Max(4.f,FMath::RoundToFloat((W-TW-Pad)*.5f));
    if(!Pic.IsEmpty())Icon(Pic,Left,Y+(H-Size)*.5f,Size,Active?Ink:Text.IsEmpty()?Paper:Quiet);
    if(!Text.IsEmpty())Label(Text,Left+Pad,Y+(H-Font)*.5f,Font,Active?Ink:Paper,W-Pad-5,Bold);
    bOver|=Hot;
    if(Hot&&bClick){bClick=false;return true;}
    return false;
}

void ACountyHUD::FitMap()
{
    Centre=FVector2D(County.Extent*.5,County.Extent*.5);Span=County.Extent;
    Tilt=89;Heading=-90;bExpandedMap=false;bView=true;
}

void ACountyHUD::ChooseTray(int32 Choice)
{
    if(bStroke){bStroke=false;Action(TEXT("finishbrush"));}
    if(!Overlay.IsEmpty()){Overlay.Empty();bView=true;}
    bInspector=bMenu=bExpandedMap=bDebug=bQuality=bNetworkOpen=false;
    SurveyPin.Reset();Sidebar=FCountySidebar();Directory.bOpen=false;
    bTray=Choice>=0;Tray=FMath::Max(0,Choice);
    static const int32 Panels[]={3,1,3,2,4,0};
    SwitchPanel(bTray?Panels[Tray]:0);
    if(Choice==1)Select(TEXT("road"),TEXT("5"));
    if(Choice==2)Select(TEXT("water"));
    if(Choice==5)Select(TEXT("measure"));
    ShowUntil=0;
}

void ACountyHUD::MenuTools()
{
    float X=ScreenW-271,Y=48;
    const float W=254;
    const TCHAR* QualityNames[]={TEXT("Very Low"),TEXT("Low"),TEXT("Medium"),TEXT("High"),TEXT("Very High"),TEXT("Ultra")};
    FrameBox(X-1,Y,256,36+(bQuality?7:bDebug?6:County.Seed.StartsWith(TEXT("PCW"))?12:11)*32);
    auto Row=[&](const TCHAR* Pic,const TCHAR* Title,const TCHAR* Key=TEXT(""),bool Enabled=true)
    {
        const bool Hot=Hover(X,Y,W,32);
        Box(X,Y,W,32,Hot&&Enabled?Focus:PanelBg);Box(X,Y,W,1,Line);
        Icon(Pic,X+12,Y+8,16,Enabled?Quiet:Line);
        Label(Title,X+37,Y+9,13,Enabled?Paper:Quiet,158);
        Label(Key,X+W-12-TextWidth(Key,12),Y+10,12,Quiet,72);
        Y+=32;bOver|=Hot;
        if(!Enabled||!bClick||!Hot)return false;
        bClick=bMenu=false;return true;
    };
    Box(X,Y,W,35,PanelBg);Label(bDebug?TEXT("DEBUG"):bQuality?TEXT("GRAPHICS   /   THIS PC"):TEXT("WORKSHOP"),X+11,Y+9,14,Gold);
    if(Segment(TEXT(""),TEXT("close"),X+226,Y+3,30,28)){bMenu=bQuality=bDebug=false;return;}
    bOver|=Hover(X,Y,W,35);Y+=35;
    if(bDebug)
    {
        if(Row(TEXT("layers"),TEXT("Block development lab"),TEXT("F8"))){ChooseTray(-1);SwitchPanel(9);}
        if(Row(TEXT("save"),TEXT("Capture report"),TEXT("F9"))){Note.Reset();bIncludeWorld=false;bMenu=bDebug=false;BeginCapture(false);}
        if(Row(TEXT("menu"),TEXT("Report options"),TEXT("Shift+F9")))OpenReportOptions();
        if(Row(TEXT("menu"),TEXT("Replay and files"),TEXT("F7"))){ChooseTray(-1);SwitchPanel(10);}
        if(Row(TEXT("expand"),TEXT("Split screenshot"),TEXT("F10"))){bMenu=bDebug=false;BeginCapture(true);}
        if(Row(TEXT("undo"),TEXT("Back to workshop"))){bDebug=false;bMenu=true;}
        return;
    }
    if(bQuality)
    {
        for(int32 I=0;I<6;++I)
            if(Row(TEXT("layers"),QualityNames[I],I==GraphicsLevel?TEXT("Active"):TEXT("")))
            {SetQuality(I);bQuality=false;}
        if(Row(TEXT("undo"),TEXT("Back to workshop"))){bQuality=false;bMenu=true;}
        return;
    }
    const bool Guest=County.Network.StartsWith(TEXT("Guest"));
    if(Row(TEXT("map"),TEXT("New world"),TEXT(""),County.Network.IsEmpty()))
    {ChooseTray(-1);PauseModal();Setup.Open();}
    if(County.Seed.StartsWith(TEXT("PCW")) && Row(TEXT("pin"),TEXT("Copy world code")))
    {
        FPlatformApplicationMisc::ClipboardCopy(*County.Seed);
        Message=TEXT("World code copied");ShowUntil=Elapsed+3;
    }
    if(Row(TEXT("save"),TEXT("Save game"),TEXT("Ctrl+S"),!Guest))OpenSaves(true);
    if(Row(TEXT("load"),TEXT("Load game"),TEXT("Ctrl+L"),!Guest))OpenSaves(false);
    if(Row(TEXT("target"),County.Seed.StartsWith(TEXT("PCW"))?TEXT("Return to start"):TEXT("Return to coast")))
    {if(InNarrows())CrossingVista(0);else {Centre=Origin;Span=InitialSpan;Heading=-90;Tilt=54;bView=true;}}
    if(Row(TEXT("map"),TEXT("Full region"),TEXT("Home")))FitMap();
    if(Row(TEXT("undo"),TEXT("Undo terrain"),TEXT("Ctrl+Z"),!Guest&&County.CanUndo))Action(TEXT("undo"));
    if(Row(TEXT("redo"),TEXT("Redo terrain"),TEXT("Ctrl+Y"),!Guest&&County.CanRedo))Action(TEXT("redo"));
    if(Row(TEXT("sun"),TEXT("View & light"))){ChooseTray(0);bViewSettings=true;}
    if(Row(TEXT("layers"),TEXT("Graphics quality"),QualityNames[GraphicsLevel]))
        bMenu=bQuality=true;
    if(Row(TEXT("menu"),TEXT("Debug"),TEXT(">")))bMenu=bDebug=true;
    if(Row(TEXT("close"),TEXT("Exit game")))bExitConfirm=true;
}

void ACountyHUD::Dashboard()
{
    const float W=ScreenW,Stats=W-674;
    const bool Guest=County.Network.StartsWith(TEXT("Guest"));
    Box(0,0,W,40,PanelBg);Box(0,39,W,1,Line);
    Image(TEXT("stripe"),0,0,16,40,Gold);
    const bool Header=Hover(0,0,W,40);
    bOver|=Header;
    const bool HoverGov=Hover(15,0,43,40);
    if(HoverGov || (Directory.bOpen && Directory.bGovernment))Box(15,0,43,40,Focus);
    Icon(TEXT("crest"),24,7,26,Gold);
    if(HoverGov)
    {
        Tip=TEXT("Government directory  \u00b7  G");
        if(bClick)
        {
            bClick=false;
            if(Directory.bOpen)Directory.bOpen=false;
            else OpenDirectory(TEXT("government"));
        }
    }
    // Resolve names against the actual pointer. The inspector keeps its own pin.
    if(!bTest && !bReplay && bMapHit && !bOver && !bView && !bMenu && Elapsed>=NextAddress &&
        Queue.IsEmpty() && !Link.IsBusy() && !Directory.bOpen && !bFirst && !bStroke &&
        (AddressLabel.IsEmpty() || FVector2D::Distance(Point,HoverAddress)>FMath::Max(3.,Span*.002)))
    {
        NextAddress=Elapsed+.17;
        Action(TEXT("location"));
    }
    const bool AtPointer=!AddressLabel.IsEmpty() && bMapHit && !Header &&
        FVector2D::Distance(Point,HoverAddress)<=FMath::Max(3.,Span*.02);
    TArray<FString> Parts;
    (AtPointer?AddressLabel:County.Location).ParseIntoArray(Parts,TEXT("|"),false);
    while(Parts.Num()<5)Parts.Add(TEXT(""));
    float X=60;
    const FString Title=County.MapTitle.ToUpper();
    const float TitleW=TextWidth(Title,17,true)+15;
    const float StateW=Parts[0].IsEmpty()?0:TextWidth(Parts[0],13,true)+24;
    if(TitleW+StateW+260<=Stats-X)
    {
        Label(Title,X,11,17,Paper,TitleW-6,true);
        X+=TitleW;
    }
    const auto Area=[&](const FString& Caption,FString Dest,float Width,FLinearColor Color,bool Bold,bool Pin)
    {
        bool Hot=Hover(X,0,Width,40);
        if(!Pin)Box(X,12,1,16,Line);
        if(Hot)
        {
            Box(X+2,0,Width-4,39,Focus);
            Tip=Pin?TEXT("Open city details"):Bold?TEXT("Open state government"):TEXT("Open county details");
        }
        if(Pin)Icon(TEXT("pin"),X,12,16,Gold);
        const float Pad=Pin?21:10;
        Label(Caption,X+Pad,13,13,Color,Width-Pad-4,Bold);
        if(Hot && bClick && !Dest.IsEmpty())
        {
            bClick=false;
            const auto Old=Point;Point=Centre;OpenDirectory(Dest);Point=Old;
        }
        X+=Width;
    };
    if(StateW>0)Area(Parts[0],Parts[3].IsEmpty()?TEXT("government"):TEXT("state/")+Parts[3],StateW,FLinearColor(.35,.76,1),true,false);
    const FString Name=Parts[1].IsEmpty()?TEXT("Outside county limits"):Parts[1];
    Area(Name,Parts[1].IsEmpty()?TEXT(""):TEXT("county"),FMath::Min(TextWidth(Name,13)+28,(Stats-X)*.5f),Quiet,false,false);
    if(!Parts[2].IsEmpty())Area(Parts[2],TEXT("town"),FMath::Min(Stats-X,204.f),Paper,false,true);
    for(float Left:{Stats,Stats+120,Stats+238,W-241,W-96,W-48})Box(Left,0,1,40,Line);
    Icon(TEXT("money"),Stats+13,11,18,Gold);Label(TEXT("Unlimited"),Stats+39,13,14,Paper,78,true);
    Icon(TEXT("people"),Stats+133,11,18,Gold);
    Label(FText::AsNumber(County.Population).ToString(),Stats+159,13,14,Paper,77,true);
    if(Hover(Stats,0,120,40))Tip=TEXT("Treasury  \u00b7  No spending limit in the workshop");
    if(Hover(Stats+120,0,118,40))Tip=TEXT("Estimated residents  \u00b7  House or farm 3  \u00b7  Duplex 6  \u00b7  Apartment 24  \u00b7  Tower 120");
    const int Rates[]={0,1,3,5,10};
    if(bReplay||bLabPaused)Label(bReplay?TEXT("REPLAY   /   Paused"):TEXT("BLOCK LAB   /   Paused"),W-423,12,14,Gold);
    else for(int I=0;I<5;++I)
    {
        const float SX=W-429+I*37;
        const bool Hot=Hover(SX,6,34,28);
        const bool Selected=(Guest?County.Speed:Speed)==Rates[I];
        if(Selected||Hot)Box(SX,6,34,28,Selected?Gold:Focus);
        if(!I)Icon(TEXT("pause"),SX+10,13,14,Selected?Ink:Paper);
        else
        {
            const FString Rate=FString::FromInt(Rates[I])+TEXT("\u00d7");
            Label(Rate,SX+(34-TextWidth(Rate,13,true))*.5f,13,13,Selected?Ink:Paper,32,true);
        }
        if(Hot)
        {
            Tip=Guest?TEXT("Host controls speed"):I?FString::FromInt(Rates[I])+TEXT("\u00d7 speed"):TEXT("Pause or resume  \u00b7  Space");
            Tip+=FString::Printf(TEXT("  \u00b7  Session  %02d:%02d:%02d"),int(County.Seconds)/3600,int(County.Seconds/60)%60,int(County.Seconds)%60);
            if(bClick&&!Guest)
            {
                bClick=false;
                if(bStroke){bStroke=false;Action(TEXT("finishbrush"));}
                Speed=I?Rates[I]:Speed?0:ResumeSpeed;
            }
        }
    }
    if(bReplay)return;
    const float Left=W-241;
    if(Layers.bOpen)
    {
        Box(Left,0,145,40,FLinearColor::FromSRGBColor(FColor(81,64,40)));
        Box(Left,37,145,3,Gold);
    }
    if(Hover(Left,0,145,40))
    {
        Tip=TEXT("Map overlays  \u00b7  O");
        if(bClick)
        {
            bClick=false;Layers.bOpen=!Layers.bOpen;Layers.Category=-1;
            bMenu=bExpandedMap=bNetworkOpen=false;Editing=0;
        }
    }
    Icon(TEXT("layers"),Left+11,11,18,Gold);
    Label(TEXT("OVERLAYS"),Left+36,13,13,Layers.bOpen?Gold:Paper,75,true);
    const int32 ActiveCount=Layers.Count()+int32(bInspector && (SurveyPage==1 || SurveyPage==2));
    if(ActiveCount)Label(FString::FromInt(ActiveCount),Left+110,14,12,Gold,20,true);
    Icon(Layers.bOpen?TEXT("arrowUp"):TEXT("arrowDown"),Left+125,13,14,Paper);
    if(Segment(TEXT(""),TEXT("people"),W-96,0,48,40,bNetworkOpen||!County.Network.IsEmpty()))
    {
        if(bStroke){bStroke=false;Action(TEXT("finishbrush"));}
        bNetworkOpen=!bNetworkOpen;bMenu=bExpandedMap=Layers.bOpen=false;Editing=0;
    }
    if(Segment(TEXT(""),bMenu?TEXT("close"):TEXT("menu"),W-48,0,48,40,bMenu))
    {bMenu=!bMenu;bDebug=bQuality=Layers.bOpen=bExpandedMap=bNetworkOpen=false;Editing=0;}
    if(Hover(W-96,0,48,40))Tip=TEXT("Multiplayer");
    if(Hover(W-48,0,48,40))Tip=TEXT("Workshop menu");
}

void ACountyHUD::NetworkPanel()
{
    const float X=ScreenW-324,Y=56;
    FrameBox(X-10,Y-8,318,166);
    Label(TEXT("MULTIPLAYER"),X,Y+4,13,Gold,255,true);
    if(Segment(TEXT(""),TEXT("close"),X+272,Y-3,28,28)){bNetworkOpen=false;Editing=0;return;}
    Label(TEXT("Host address"),X,Y+26,13,Quiet);
    Label(TEXT("Port"),X+221,Y+26,13,Quiet);
    if(Button(Address+(Editing==3?TEXT("|"):TEXT("")),X,Y+44,212,24,Editing==3))Editing=3;
    if(Button(Port+(Editing==4?TEXT("|"):TEXT("")),X+221,Y+44,72,24,Editing==4))Editing=4;
    if(!County.Network.IsEmpty())
    {
        if(Button(County.Network.StartsWith(TEXT("Guest"))?TEXT("Disconnect"):TEXT("Stop hosting"),X,Y+79,293,28))
        {Editing=0;Action(TEXT("disconnect"));}
    }
    else
    {
        const bool Host=Button(TEXT("Host map"),X,Y+79,141,28),Join=Button(TEXT("Join map"),X+151,Y+79,142,28);
        if(Host||Join)
        {
            Editing=0;
            const int Number=FCString::Atoi(*Port);
            if(!Port.IsNumeric() || Number<1 || Number>65535 || (Join&&Address.TrimStartAndEnd().IsEmpty()))
            {Message=TEXT("Enter the host address and a port from 1 to 65535.");ShowUntil=Elapsed+5;bFail=true;}
            else Action(Host?TEXT("host"):TEXT("join"),TEXT(""),Number,Join?Address:FString());
        }
    }
    Paragraph(bFail&&ShowUntil>Elapsed?Message:County.Network.IsEmpty()?FString(TEXT("Offline. Save before joining a shared map.")):County.Network,
        X,Y+115,293,2,12);
}

void ACountyHUD::SignalHUD()
{
    const float W=ScreenW,H=ScreenH;
    Tip.Empty();
    if(Panel==9){LabTools();return;}
    if(Directory.bOpen&&!Directory.bGovernment){bOver=true;DirectoryTools();return;}
    Dashboard();
    if(!Directory.bOpen)
    {
        if((bInspector && Panel==0)||(bTray && (Tray==4 || (Tray==3 && Panel!=5 && Tool!=TEXT("countryhome") && Tool!=TEXT("tower")))))SurveyTools();
        else if(bViewSettings || Panel==5 || Panel>=8)Tools();
    }
    if(!bReplay)
    {
        if(!bMenu && Panel!=9)DrawNavigation();
        if(!bMenu && !bTray && Panel==0 && !bInspector && !Layers.bOpen &&
            !bExpandedMap && !bNetworkOpen && !Directory.bOpen)
        {
            float X=16;
            auto Inspect=[&](const TCHAR* Caption,const TCHAR* Pic)
            {
                FrameBox(X,56,170,35);
                X+=176;
                return Segment(Caption,Pic,X-175,57,168,33);
            };
            if(InNarrows() && Inspect(TEXT("Next overlook"),TEXT("target")))CrossingVista(VistaIndex+1);
            if(Span<=2200. && !TunnelShapes.IsEmpty() && Inspect(TEXT("Inspect tunnel"),TEXT("roads")))StartRoadView(true);
            if(Span<=2200. && !BridgeShapes.IsEmpty() && Inspect(TEXT("Inspect bridge"),TEXT("roads")))StartRoadView(false);
            if(!bReplay && Inspect(TEXT("Local markets"),TEXT("cities")))
            {
                bMarket=true;Market.Reset();MarketPage=0;
                NextMarket=Elapsed+2.;
                Action(TEXT("market"));
            }
        }
        if(Panel!=9)
        {
            const TCHAR* Names[]={TEXT("TERRAIN"),TEXT("ROADS"),TEXT("WATER"),TEXT("CITIES"),TEXT("FARMS"),TEXT("MEASURE")};
            const TCHAR* Icons[]={TEXT("terrain"),TEXT("roads"),TEXT("water"),TEXT("cities"),TEXT("farms"),TEXT("ruler")};
            const float X=FMath::RoundToFloat((W-600)*.5f);
            FrameBox(X,H-52,600,36);
            for(int I=0;I<6;++I)
                if(Segment(Names[I],Icons[I],X+100*I,H-52,100,36,bTray&&Tray==I))
                    ChooseTray(bTray&&Tray==I?-1:I);
            if(bTray)ContextTray();
        }
        if(Layers.bOpen)OverlayTools();
        if(bMenu)MenuTools();
        if(bNetworkOpen)NetworkPanel();
    }
    if(Directory.bOpen && Directory.bGovernment)DirectoryTools();
    FString Status=Tip;
    if(Link.IsBusy() && Elapsed-LastRequest>.8)Status=TEXT("Working on ")+Link.Pending+TEXT("...");
    else if(Status.IsEmpty() && ShowUntil>Elapsed)Status=Message;
    if(Status.IsEmpty()&&!Directory.bOpen)Status=ToolHelp();
    if(!Status.IsEmpty()&&!bMenu && Panel!=9)
    {
        const float Width=FMath::Min(530.f,28.f+TextWidth(Status,13));
        const float Y=TrayTop()-33;
        const bool Over=bOver;
        FrameBox((W-Width)*.5f,Y,Width,28);
        if(Tray==4 || !bTray)bOver=Over;
        Label(Status,(W-Width)*.5f+14,Y+7,13,bFail&&Status==Message?Alert:Paper,Width-24);
    }
    if(!Directory.bOpen&&!bSaveWindow&&!Setup.bOpen&&!bMenu&&!bNetworkOpen)HandleMap();
}

float ACountyHUD::MiniWidth() const
{
    return FMath::Clamp(FMath::RoundToFloat(ScreenW*.11f),146.f,186.f);
}
float ACountyHUD::TrayTop() const
{
    if(!bTray)return ScreenH-52;
    if(Tray==1)return ScreenH-132-FMath::RoundToFloat(FMath::Clamp(FMath::RoundToFloat(ScreenW*.071f),104.f,116.f)/1.55f);
    if((Tray==0&&Tool!=TEXT("inspect")) || (Tray==3&&Tool==TEXT("countryhome")))return ScreenH-126;
    return ScreenH-89;
}
FString ACountyHUD::ToolHelp() const
{
    if(!bTray || bReplay || Panel==5)return FString();
    if(Tray==0 && Tool!=TEXT("inspect"))return Tool==TEXT("sample")?TEXT("Click the ground to sample elevation"):
        TEXT("Drag to sculpt  \u00b7  Shift reverses raise and lower  \u00b7  Ctrl+Z undoes a stroke");
    if(Tray==1)
    {
        if(Tool==TEXT("demolish"))return TEXT("Click a road to remove it  \u00b7  Esc cancels");
        if(RoadStyle==4)return bFirst?TEXT("Choose a side for the parallel road"):TEXT("Select a road to follow");
        if(!bFirst)return TEXT("Click a starting point  \u00b7  Hold Shift to continue the road");
        if(RoadStyle==5&&!bBend)return TEXT("Click to set the bend  \u00b7  Esc cancels");
        return TEXT("Click the endpoint to build  \u00b7  Esc cancels");
    }
    if(Tool==TEXT("water"))return Speed?TEXT("Hold left mouse to pour water"):TEXT("Resume the simulation to pour water");
    if(Tray==3)
    {
        if(Tool==TEXT("inspect"))return TEXT("Move over the map to compare desirability  \u00b7  Select a settlement to visit it");
        if(Tool==TEXT("town"))return TEXT("Click dry ground to start a city  \u00b7  A street is added if needed");
        if(Tool==TEXT("countryhome"))return TEXT("Click beside a rural road or on the outskirts of town");
        if(Tool==TEXT("tower"))return TEXT("Find a level 84 \u00d7 84 m site beside a local road  \u00b7  Esc cancels");
        return TEXT("Click beside a street on the side you want to build  \u00b7  Esc cancels");
    }
    if(Tray==4)return Tool==TEXT("operator")?TEXT("Select another farm on the map or use Next farm"):
        SurveyPin.IsSet()?TEXT("Click a field to inspect it  \u00b7  Esc clears the pin"):TEXT("Click a farm to pin it or use Visit farm");
    if(Tray==5)
    {
        if(bMeasured)return Tool==TEXT("area")?TEXT("Drag a new area  \u00b7  Esc clears"):TEXT("Click to start a new line  \u00b7  Esc clears");
        if(Tool==TEXT("area"))return TEXT("Drag between opposite corners  \u00b7  Sides run east-west and north-south");
        return bFirst?TEXT("Click again to pin the reading  \u00b7  Esc cancels"):TEXT("Click a starting point, then move the mouse to measure");
    }
    return FString();
}

void ACountyHUD::ContextTray()
{
    const float W=ScreenW,Y=ScreenH-89;
    const bool Guest=County.Network.StartsWith(TEXT("Guest"));
    auto Slider=[&](float X,float Row,float Width,double Value,double Min,double Max)
    {
        bool Hot=Hover(X,Row,Width,32);bOver|=Hot;
        if(Hot && GetOwningPlayerController()->IsInputKeyDown(EKeys::LeftMouseButton))
            Value=Min+(Max-Min)*FMath::Clamp((Mouse.X-X-5)/(Width-10),0.,1.);
        const float Offset=float((Value-Min)/(Max-Min))*(Width-10);
        Box(X+5,Row+14,Width-10,4,Line);Box(X+5,Row+14,Offset,4,Gold);
        Box(X+Offset,Row+10,10,12,Hot?Paper:Gold);
        return Value;
    };
    auto Cell=[&](FString Text,FString Id,float X,float Width,FString Kind=TEXT(""))
    {
        if(Segment(Text,TEXT(""),X,Y,Width,32,Tool==Id&&ToolKind==Kind))
        {
            if(Panel==5 || bInspector)ChooseTray(Tray);
            Select(Id,Kind);bInspector=bViewSettings=Sidebar.bClosed=false;
        }
    };
    if(Tray==0)
    {
        const float X=(W-500)*.5f;
        FrameBox(X,Y,500,32);
        const TCHAR* ActionsT[]={TEXT("Explore"),TEXT("Raise"),TEXT("Lower"),TEXT("Smooth"),TEXT("Flatten")};
        const TCHAR* ToolsT[]={TEXT("inspect"),TEXT("raise"),TEXT("lower"),TEXT("smooth"),TEXT("flatten")};
        for(int I=0;I<5;++I)Cell(ActionsT[I],ToolsT[I],X+I*84,84);
        if(Hover(X+420,Y,40,32))Tip=TEXT("Undo terrain  \u00b7  Ctrl+Z");
        if(Hover(X+460,Y,40,32))Tip=TEXT("Redo terrain  \u00b7  Ctrl+Y");
        if(Segment(TEXT(""),TEXT("undo"),X+420,Y,40,32)&&!Guest&&County.CanUndo)Action(TEXT("undo"));
        if(Segment(TEXT(""),TEXT("redo"),X+460,Y,40,32)&&!Guest&&County.CanRedo)Action(TEXT("redo"));
        // Keep the Unreal-specific Landscape and lighting controls reachable without changing the six tabs.
        if(Hover(X+505,Y,34,32))Tip=TEXT("View & light  \u00b7  Native Landscape and overlooks");
        if(Segment(TEXT(""),TEXT("sun"),X+505,Y,34,32,bViewSettings))
        {Panel=3;bViewSettings=!bViewSettings;Select(TEXT("inspect"));bInspector=false;}
        if(Tool!=TEXT("inspect"))
        {
            const bool Target=Tool==TEXT("flatten")||Tool==TEXT("sample");
            const float T=Y-37,Width=Target?632:412,L=(W-Width)*.5f;
            FrameBox(L,T,Width,32);
            Label(TEXT("Radius"),L+11,T+9,13,Paper);
            Brush=Slider(L+60,T,87,Brush,24,1600);
            Label(FString::Printf(TEXT("%.0f m"),Brush),L+153,T+10,12,Gold,51,true);
            Box(L+205,T+1,1,30,Line);
            Label(TEXT("Strength"),L+216,T+9,13,Paper);
            BrushStrength=Slider(L+275,T,84,BrushStrength,.05,1);
            Label(FString::Printf(TEXT("%.0f%%"),BrushStrength*100),L+365,T+10,12,Gold,45,true);
            if(Target)
            {
                Box(L+411,T+1,1,30,Line);Label(TEXT("Target"),L+422,T+9,13,Paper);
                if(Button(Editing==7?HeightText+TEXT("|"):bLevel?FString::Printf(TEXT("%.1f"),FlattenLevel):TEXT("Auto"),L+470,T+4,66,24))
                {HeightText=TEXT("");Editing=7;}
                Label(TEXT("m"),L+540,T+10,12,Quiet);
                if(Segment(TEXT("Sample"),TEXT(""),L+557,T,75,32,Tool==TEXT("sample")))
                    Select(Tool==TEXT("sample")?TEXT("flatten"):TEXT("sample"));
            }
        }
    }
    if(Tray==1)
    {
        const TCHAR* RoadNames[]={TEXT("LOCAL STREET"),TEXT("ARTERIAL"),TEXT("COLLECTOR"),TEXT("NARROW LANE"),TEXT("RURAL GRAVEL"),TEXT("HIGHWAY"),TEXT("INTERSTATE")};
        const int32 Order[]={5,2,3,6,4,1,0};
        const double Feet[]={28,66,30,12,24,32,76+12/.3048};
        const float CellW=FMath::Clamp(FMath::RoundToFloat(W*.071f),104.f,116.f);
        const float T=TrayTop(),B=T+40,Width=7*(CellW+3)+7,X=FMath::RoundToFloat((W-Width)*.5f),H=ScreenH-58-B;
        FrameBox(X,B,Width,H);
        for(int I=0;I<7;++I)
        {
            const float A=X+5+I*(CellW+3);
            const FString Id=FString::FromInt(Order[I]);
            bool Active=Tool==TEXT("road")&&ToolKind==Id,Hot=Hover(A,B+5,CellW,H-10);
            float Pad=Active?1:0;
            Box(A-Pad,B+5-Pad,CellW+2*Pad,H-10+2*Pad,Active?Gold:Line);
            Box(A+1,B+6,CellW-2,H-36,Active?FLinearColor::FromSRGBColor(FColor(81,64,40)):Hot?Focus:PanelBg);
            Image(FString::Printf(TEXT("surface%d"),I),A+1,B+6,CellW-2,H-36,FLinearColor::White);
            if(!Active)Box(A+1,B+H-29,CellW-2,23,PanelBg);
            Label(RoadNames[I],A+(CellW-TextWidth(RoadNames[I],12,true))*.5f,B+H-23,12,Active?Ink:Paper,CellW-3,true);
            if(Active){Box(A,B+5,17,17,Gold);Icon(TEXT("check"),A,B+5,17,Ink);}
            if(Hot)Tip=FString::Printf(TEXT("%s  \u00b7  %.1f m wide  \u00b7  %.0f ft"),RoadNames[I],Feet[I]*.3048,Feet[I]);
            if(Hot&&bClick){bClick=false;Select(TEXT("road"),Id);}
        }
        const TCHAR* Modes[]={TEXT("Auto"),TEXT("Surface"),TEXT("Bridge"),TEXT("Tunnel")};
        FrameBox(X,T,244,35);
        for(int I=0;I<4;++I)if(Segment(Modes[I],TEXT(""),X+I*61,T,61,35,StructMode==I))
        {StructMode=I;Guide=FCountyFrame();GuideEnd=FVector2D::ZeroVector;++GuideSequence;}
        if(StructMode>=2)
        {
            double& Value=StructMode==2?BridgeHeight:TunnelDepth;
            FrameBox(X+249,T,145,35);
            if(Segment(TEXT(""),TEXT("minus"),X+249,T,29,35))Value=FMath::Max(StructMode==2?3.:8.,Value-1.);
            Label(FString::Printf(TEXT("%+.0f m"),StructMode==2?Value:-Value),X+299,T+11,13,Gold,65,true);
            if(Segment(TEXT(""),TEXT("plus"),X+365,T,29,35))Value=FMath::Min(60.,Value+1.);
        }
        const float R=X+Width;
        if(RoadStyle==4)
        {
            FrameBox(R-351,T,166,35);
            Label(TEXT("Spacing"),R-344,T+11,12,Paper);
            RoadSpacing=FMath::RoundToFloat(Slider(R-292,T+1,53,RoadSpacing,5,220));
            Label(FString::Printf(TEXT("%.0f m"),RoadSpacing),R-236,T+11,12,Gold,51,true);
        }
        if(Segment(TEXT(""),TEXT("demolish"),R-180,T,40,35,Tool==TEXT("demolish")))Select(TEXT("demolish"));
        const TCHAR* Pic[]={TEXT("straight"),TEXT("curved"),TEXT("parallel")};
        const TCHAR* Hint[]={TEXT("Straight  \u00b7  Select the start and end"),TEXT("Curved  \u00b7  Select start, bend and end"),TEXT("Parallel  \u00b7  Select a road and side")};
        const int ModesIndex[]={0,5,4};
        for(int I=0;I<3;++I)
        {
            const float SX=R-135+I*45;
            if(Hover(SX,T,45,35))Tip=Hint[I];
            if(Segment(TEXT(""),Pic[I],SX,T,45,35,RoadStyle==ModesIndex[I]&&Tool!=TEXT("demolish")))
            {
                RoadStyle=ModesIndex[I];
                Select(TEXT("road"),Tool==TEXT("road")?ToolKind:TEXT("5"));
            }
        }
    }
    if(Tray==2)
    {
        const bool Pour=Tool==TEXT("water");
        const float Width=Pour?524:282,X=(W-Width)*.5f;
        FrameBox(X,Y,Width,32);
        Cell(TEXT("Explore"),TEXT("inspect"),X,94);
        Cell(TEXT("Add water"),TEXT("water"),X+94,94);
        if(Segment(TEXT("Test wake"),TEXT(""),X+188,Y,94,32))Action(TEXT("wake"));
        if(Pour)
        {
            Box(X+282,Y+1,1,30,Line);
            Label(TEXT("Flow"),X+293,Y+9,13,Paper);
            WaterRate=Slider(X+332,Y,93,WaterRate,300,15000);
            Label(FText::AsNumber(FMath::RoundToInt(WaterRate)).ToString()+TEXT(" m\u00b3/s"),X+433,Y+10,12,Gold,89,true);
        }
    }
    if(Tray==3)
    {
        const float X=FMath::Min((W-918)*.5f,W-16-MiniWidth()-35-6-918);
        FrameBox(X,Y,918,32);
        if(Segment(TEXT("City directory"),TEXT(""),X,Y,125,32,Tool==TEXT("inspect")&&Panel==2))
        {ChooseTray(3);Sidebar.bClosed=false;}
        Cell(TEXT("Place city"),TEXT("town"),X+125,125);
        Cell(TEXT("Food processor"),TEXT("factory"),X+250,125);
        Cell(TEXT("Processing hub"),TEXT("plaza"),X+375,125);
        Cell(TEXT("Grocery store"),TEXT("grocery"),X+500,125);
        if(Segment(TEXT("Rural homes"),TEXT(""),X+625,Y,125,32,Tool==TEXT("countryhome")))
        {if(Panel==5)ChooseTray(3);Select(TEXT("countryhome"),TEXT("Deep"));}
        Cell(TEXT("One World Trade Center"),TEXT("tower"),X+750,168);
        if(Tool==TEXT("countryhome"))
        {
            const float L=(W-625)*.5f;
            FrameBox(L,Y-37,625,32);
            const TCHAR* LotNames[]={TEXT("Roadside"),TEXT("Deep lot"),TEXT("Rear lot"),TEXT("Two homes")};
            const TCHAR* LotTypes[]={TEXT("Roadside"),TEXT("Deep"),TEXT("Rear"),TEXT("Pair")};
            for(int I=0;I<4;++I)if(Segment(LotNames[I],TEXT(""),L+114*I,Y-37,114,32,ToolKind==LotTypes[I]))
                Select(TEXT("countryhome"),LotTypes[I]);
            if(Segment(TEXT("Automatic homes"),County.Rural?TEXT("check"):TEXT(""),L+456,Y-37,169,32,County.Rural)&&!Guest)
                Action(TEXT("rural"),TEXT(""),County.Rural?0:1);
        }
    }
    if(Tray==4)
    {
        const float X=(W-388)*.5f;
        FrameBox(X,Y,388,32);
        if(Segment(TEXT("Inspect"),TEXT(""),X,Y,100,32,!Sidebar.bClosed))
        {Sidebar=FCountySidebar();SurveyPin.Reset();Select(TEXT("inspect"));}
        const bool Parcels=Layers.Active.Contains(TEXT("parcels"));
        if(Segment(TEXT("Farm parcels"),Parcels?TEXT("check"):TEXT(""),X+100,Y,128,32,Parcels))
        {
            if(!Layers.Active.Remove(TEXT("parcels")))Layers.Active.Add(TEXT("parcels"));
            bView=true;
        }
        if(Segment(TEXT("Automatic farms"),County.AutoFarms?TEXT("check"):TEXT(""),X+228,Y,160,32,County.AutoFarms)&&!Guest)
            Action(TEXT("autofarms"),TEXT(""),County.AutoFarms?0:1);
    }
    if(Tray==5)
    {
        const float X=(W-280)*.5f;
        FrameBox(X,Y,280,32);
        if(Segment(TEXT("Distance"),TEXT(""),X,Y,100,32,Tool==TEXT("measure")) && Tool!=TEXT("measure"))Select(TEXT("measure"));
        if(Segment(TEXT("Area"),TEXT(""),X+100,Y,100,32,Tool==TEXT("area")) && Tool!=TEXT("area"))Select(TEXT("area"));
        if(Segment(TEXT("Clear"),TEXT(""),X+200,Y,80,32)){bFirst=bMeasured=false;Message.Empty();ShowUntil=0;}
    }
}

FString ACountyHUD::RouteKind() const
{
    const TCHAR* Structure[]={TEXT("auto"),TEXT("surface"),TEXT("bridge"),TEXT("tunnel")};
    FString Mode=ToolKind+TEXT("-")+Structure[StructMode];
    if(RoadStyle==4)Mode+=TEXT("-parallel");
    if(RoadStyle==5 && bBend)Mode+=TEXT("-bend");
    return Mode;
}

void ACountyHUD::RoadCursor()
{
    if(!bAwaitRoad && Elapsed-LastGuide>.115 && Queue.IsEmpty() && !Link.IsBusy() &&
        (FVector2D::Distance(Point,GuideEnd)>.15 || Guide.Name.IsEmpty()))
    {
        GuideEnd=Point;LastGuide=Elapsed;
        Action(TEXT("roadguide"),RouteKind(),0,FString::FromInt(++GuideSequence));
    }
    auto* PC=GetOwningPlayerController();
    FVector2D PreviousPoint=FVector2D::ZeroVector,Current;
    bool Has=false;
    const auto Color=Guide.Ok?Gold:Alert;
    for(const auto& Station:Guide.Shapes)
    {
        const FVector Pos((Station.X-County.CX)*100,(County.CY-Station.Y)*100,(Station.Z+1)*100);
        if(!PC->ProjectWorldLocationToScreen(Pos,Current)){Has=false;continue;}
        if(Has){DrawLine(PreviousPoint.X,PreviousPoint.Y,Current.X,Current.Y,Ink,5*Unit);
            DrawLine(PreviousPoint.X,PreviousPoint.Y,Current.X,Current.Y,Color,3*Unit);}
        PreviousPoint=Current;Has=true;
    }
    if(!Has&&PC->ProjectWorldLocationToScreen(GamePosition(First,2),Current))
        DrawLine(Current.X,Current.Y,Mouse.X*Unit,Mouse.Y*Unit,Color,2*Unit);
    const float X=FMath::Clamp(float(Mouse.X+16),6.f,ScreenW-341),Y=FMath::Clamp(float(Mouse.Y+16),46.f,ScreenH-96);
    Box(X,Y,334,Guide.Status.IsEmpty()?30:72,PanelBg);
    Label(Guide.Detail.IsEmpty()?FString::Printf(TEXT("%.1f m"),FVector2D::Distance(First,Point)):Guide.Detail,X+9,Y+7,14,Color,316);
    if(!Guide.Status.IsEmpty())Paragraph(Guide.Status,X+9,Y+28,316,2,13);
}

void ACountyHUD::DrawWake()
{
    const double Time=Elapsed-WakeStart;
    if(Time<0||Time>=16)return;
    auto* PC=GetOwningPlayerController();
    auto Project=[&](double A,double B,FVector2D& P)
    {
        return PC->ProjectWorldLocationToScreen(FVector((WakePoint.X-County.CX+A)*100,
            (County.CY-WakePoint.Y-B)*100,65),P);
    };
    for(int Side:{-1,1})
    for(int N=0;N<7;++N)
    {
        const double T=Time*18-144.,Run=FMath::Min(122.,Time*18);
        FVector2D P,Q;
        for(int I=1;I<=36;++I)
        {
            auto At=[&](int Index,FVector2D& Pixel)
            {
                const double D=Run*Index/36.;
                return Project(Side*(1.4+D*(.30-.018*N)+.55*FMath::Sin(D*.42-Time*5+N)),T-D-N*1.9,Pixel);
            };
            if(At(I-1,P)&&At(I,Q))
                DrawLine(P.X,P.Y,Q.X,Q.Y,FLinearColor(.79,.95,1,(1.-I/37.)*(1.-N/7.)*.87),1.4f*Unit);
        }
        if(Project(Side*2,T-5,P)&&Project(0,T+5,Q))DrawLine(P.X,P.Y,Q.X,Q.Y,Paper,3*Unit);
    }
}
