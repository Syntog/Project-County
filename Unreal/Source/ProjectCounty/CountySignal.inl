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
    const float Size=FMath::Min(17.f,H-9);
    const float Font=H<32?12.f:13.f;
    float TW,TH;GetTextSize(TEXT("Ag"),TW,TH,GEngine->GetLargeFont());
    GetTextSize(Text,TW,TH,GEngine->GetLargeFont(),Font/FMath::Max(1.f,TH));
    float Pad=Pic.IsEmpty()?0:Size+(Text.IsEmpty()?0:6);
    float Left=X+FMath::Max(3.f,(W-TW-Pad)*.5f);
    const auto Col=Active?Ink:Paper;
    if(!Pic.IsEmpty())Icon(Pic,Left,Y+(H-Size)*.5f,Size,Col);
    if(!Text.IsEmpty())Label(Text,Left+Pad,Y+(H-Font)*.5f,Font,Col,W-Pad-5);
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
    bInspector=bMenu=bExpandedMap=bDebug=bQuality=false;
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
    float X=ScreenW-276,Y=49;
    const float W=260;
    auto Row=[&](const TCHAR* Pic,const TCHAR* Title,const TCHAR* Key=TEXT(""),bool Enabled=true)
    {
        const bool Hot=Hover(X,Y,W,32);
        Box(X,Y,W,32,Hot&&Enabled?Focus:PanelBg);Box(X,Y,W,1,Line);
        Icon(Pic,X+12,Y+8,16,Enabled?Quiet:Line);
        Label(Title,X+38,Y+8,14,Enabled?Paper:Quiet,166);
        Label(Key,X+192,Y+9,12,Enabled?Gold:Quiet,63);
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
        if(Row(TEXT("save"),TEXT("Capture report"),TEXT("F9")))BeginCapture(false);
        if(Row(TEXT("menu"),TEXT("Report options"),TEXT("Shift+F9"))){ChooseTray(-1);SwitchPanel(10);}
        if(Row(TEXT("expand"),TEXT("Split screenshot"),TEXT("F10")))BeginCapture(true);
        if(Row(TEXT("undo"),TEXT("Back to workshop"))){bDebug=false;bMenu=true;}
        return;
    }
    if(bQuality)
    {
        const TCHAR* QualityNames[]={TEXT("Light"),TEXT("High"),TEXT("Ultra")};
        for(int32 I=0;I<3;++I)
            if(Row(TEXT("layers"),QualityNames[I],I==DetailPreset?TEXT("Active"):TEXT("")))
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
    if(Row(TEXT("load"),TEXT("Load game"),TEXT("Ctrl+L"),County.Network.IsEmpty()))OpenSaves(false);
    if(Row(TEXT("target"),TEXT("Return to start")))
    {Centre=Origin;Span=InitialSpan;Heading=-90;Tilt=54;bView=true;}
    if(Row(TEXT("map"),TEXT("Full region"),TEXT("Home")))FitMap();
    if(Row(TEXT("undo"),TEXT("Undo terrain"),TEXT("Ctrl+Z"),!Guest))Action(TEXT("undo"));
    if(Row(TEXT("redo"),TEXT("Redo terrain"),TEXT("Ctrl+Y"),!Guest))Action(TEXT("redo"));
    if(Row(TEXT("sun"),TEXT("View & light"))){ChooseTray(0);bViewSettings=true;}
    if(Row(TEXT("layers"),TEXT("Graphics quality"),DetailPreset==0?TEXT("Light"):DetailPreset==1?TEXT("High"):TEXT("Ultra")))
        bMenu=bQuality=true;
    if(Row(TEXT("menu"),TEXT("Debug"),TEXT(">")))bMenu=bDebug=true;
    if(Row(TEXT("close"),TEXT("Exit game")))bExitConfirm=true;
}

void ACountyHUD::SignalHUD()
{
    if(Directory.bOpen){bOver=true;DirectoryTools();return;}
    const float W=ScreenW,H=ScreenH;
    const bool Guest=County.Network.StartsWith(TEXT("Guest"));
    Tip.Empty();
    Box(0,0,W,40,PanelBg);Box(0,39,W,1,Line);
    Image(TEXT("stripe"),0,0,16,40,Gold);
    Icon(TEXT("crest"),24,7,26,Gold);
    bOver|=Hover(0,0,W,40);
    if(Hover(15,0,41,40))
    {
        Tip=TEXT("Government directory    G");
        if(bClick){bClick=false;OpenDirectory(TEXT("government"));return;}
    }
    const float Stats=W-674;
    const auto Area=[&](FString Caption,FString Dest,float Left,float Width,FLinearColor Color)
    {
        Box(Left,12,1,16,Line);
        bool Hot=Hover(Left,0,Width,40);
        if(Hot)Box(Left,0,Width,39,Focus);
        Label(Caption,Left+11,12,14,Color,Width-19);
        if(Hot&&bClick){bClick=false;Point=Centre;OpenDirectory(Dest);}
    };
    TArray<FString> Parts;County.Location.ParseIntoArray(Parts,TEXT("|"),false);
    while(Parts.Num()<3)Parts.Add(TEXT(""));
    const float NameW=FMath::Min(165.f,(Stats-60)*.27f);
    Label(County.Name.ToUpper(),60,10,17,Paper,NameW-6);
    float Start=60+NameW;
    float Column=(Stats-Start)/(Parts[0].IsEmpty()?2:3);
    if(!Parts[0].IsEmpty()){Area(Parts[0],TEXT("government"),Start,Column,FLinearColor(.35,.76,1));Start+=Column;}
    Area(Parts[1].IsEmpty()?TEXT("Open territory"):Parts[1],TEXT("county"),Start,Column,Quiet);
    Start+=Column;
    Icon(TEXT("pin"),Start+6,12,16,Gold);
    Area(Parts[2].IsEmpty()?County.Region:Parts[2],TEXT("town"),Start+22,Column-22,Paper);
    Icon(TEXT("money"),Stats+12,12,16,Gold);Label(TEXT("Unlimited"),Stats+37,12,14,Paper);
    Box(Stats,0,1,40,Control);Box(Stats+118,0,1,40,Control);
    Icon(TEXT("people"),Stats+131,12,16,Gold);
    Label(FText::AsNumber(County.Population).ToString(),Stats+156,12,14,Paper,77);
    if(Hover(Stats,0,238,40))
        Tip=FString::Printf(TEXT("Jobs  %d     Towns  %d     Farms  %d     Roads  %d"),County.Jobs,County.Towns,County.Farms,County.Roads);
    const int Rates[]={0,1,3,5,10};
    if(bReplay||bLabPaused||Guest)Label(bReplay?TEXT("REPLAY   /   Paused"):Guest?TEXT("Host controls speed"):TEXT("BLOCK LAB   /   Paused"),W-423,12,14,Gold);
    else for(int I=0;I<5;++I)
    {
        float X=W-430+I*37;
        if(Segment(I?FString::FromInt(Rates[I])+TEXT("x"):FString(),I?TEXT(""):TEXT("pause"),X,6,34,28,Speed==Rates[I]))
            Speed=I?Rates[I]:Speed?0:ResumeSpeed;
        if(Hover(X,6,34,28))Tip=FString::Printf(TEXT("Pause or resume    Space     /     Session  %02d:%02d:%02d"),
            int(County.Seconds)/3600,int(County.Seconds/60)%60,int(County.Seconds)%60);
    }
    if(!bReplay)
    {
        const FString Count=Layers.Count()?FString::Printf(TEXT("  %d"),Layers.Count()):FString();
        if(Segment(TEXT("OVERLAYS")+Count,TEXT("layers"),W-241,0,145,39,Layers.bOpen))
        {Layers.bOpen=!Layers.bOpen;bMenu=bExpandedMap=false;}
        if(Segment(TEXT(""),TEXT("people"),W-96,0,48,39,Panel==8||!County.Network.IsEmpty()))
        {const bool Open=Panel!=8;ChooseTray(-1);if(Open)SwitchPanel(8);}
        if(Segment(TEXT(""),bMenu?TEXT("close"):TEXT("menu"),W-48,0,48,39,bMenu))
        {bMenu=!bMenu;bDebug=bQuality=Layers.bOpen=false;}
    }
    if(bInspector || bViewSettings || Panel==5 || Panel>=8)Tools();
    if(Panel==0 && bInspector && Segment(TEXT("Government directory"),TEXT("crest"),12,557,273,32))
        OpenDirectory(TEXT("local"));
    if(!bReplay)
    {
        if(!bMenu)DrawNavigation();
        if(Panel!=9)
        {
            const TCHAR* Names[]={TEXT("TERRAIN"),TEXT("ROADS"),TEXT("WATER"),TEXT("CITIES"),TEXT("FARMS"),TEXT("MEASURE")};
            const TCHAR* Icons[]={TEXT("terrain"),TEXT("roads"),TEXT("water"),TEXT("cities"),TEXT("farms"),TEXT("ruler")};
            const float X=(W-612)*.5f;
            for(int I=0;I<6;++I)
                if(Segment(Names[I],Icons[I],X+102*I,H-52,102,36,bTray&&Tray==I))
                    ChooseTray(bTray&&Tray==I?-1:I);
            if(bTray)ContextTray();
        }
        if(Layers.bOpen)OverlayTools();
        if(bMenu)MenuTools();
    }
    FString Status=Tip;
    if(Link.IsBusy() && Elapsed-LastRequest>.8)Status=TEXT("Working on ")+Link.Pending+TEXT("...");
    else if(Status.IsEmpty() && ShowUntil>Elapsed)Status=Message;
    if(!Status.IsEmpty()&&!bMenu)
    {
        const float Width=FMath::Min(610.f,30.f+7.f*Status.Len());
        const float Y=H-(bTray?(Tray==1?240.f:174.f):87.f);
        Box((W-Width)*.5f,Y,Width,27,PanelBg);
        Label(Status,(W-Width)*.5f+10,Y+6,13,bFail&&Tip.IsEmpty()?Alert:Paper,Width-20);
    }
    if(!Directory.bOpen&&!bSaveWindow&&!Setup.bOpen)HandleMap();
}

void ACountyHUD::ContextTray()
{
    const float W=ScreenW,Y=ScreenH-93;
    auto Slider=[&](float X,float Row,float Width,double Value,double Min,double Max)
    {
        bool Hot=Hover(X,Row,Width,32);bOver|=Hot;
        if(Hot && GetOwningPlayerController()->IsInputKeyDown(EKeys::LeftMouseButton))
            Value=Min+(Max-Min)*FMath::Clamp((Mouse.X-X)/Width,0.,1.);
        const float Percent=float((Value-Min)/(Max-Min));
        Box(X,Row+15,Width,3,Line);Box(X,Row+15,Width*Percent,3,Gold);
        Box(X+Width*Percent-3,Row+9,6,15,Hot?Paper:Gold);
        return Value;
    };
    auto Cell=[&](FString Text,FString Id,float X,float Width,FString Kind=TEXT(""))
    {
        if(Segment(Text,TEXT(""),X,Y,Width,34,Tool==Id&&ToolKind==Kind))
        {
            if(bInspector && Panel==0 && Tray!=5)ChooseTray(Tray);
            Select(Id,Kind);bInspector=false;
        }
    };
    if(Tray==0)
    {
        const float X=(W-626)*.5f;
        const TCHAR* ActionsT[]={TEXT("Explore"),TEXT("Raise"),TEXT("Lower"),TEXT("Smooth"),TEXT("Flatten")};
        const TCHAR* ToolsT[]={TEXT("inspect"),TEXT("raise"),TEXT("lower"),TEXT("smooth"),TEXT("flatten")};
        for(int I=0;I<5;++I)Cell(ActionsT[I],ToolsT[I],X+I*84,84);
        if(Segment(TEXT(""),TEXT("undo"),X+420,Y,40,34))Action(TEXT("undo"));
        if(Segment(TEXT(""),TEXT("redo"),X+460,Y,40,34))Action(TEXT("redo"));
        if(Segment(TEXT("View & light"),TEXT("sun"),X+500,Y,126,34,bViewSettings))
        {Panel=3;bViewSettings=!bViewSettings;Select(TEXT("inspect"));bInspector=false;}
        if(Tool!=TEXT("inspect"))
        {
            const float T=Y-39;
            Box(X,T,626,34,PanelBg);bOver|=Hover(X,T,626,34);
            Label(TEXT("Radius"),X+10,T+9,13,Quiet);
            Brush=Slider(X+61,T,93,Brush,24,1600);
            Label(FString::Printf(TEXT("%.0f m"),Brush),X+162,T+9,13,Gold,55);
            Label(TEXT("Strength"),X+218,T+9,13,Quiet);
            BrushStrength=Slider(X+283,T,76,BrushStrength,.05,1);
            Label(FString::Printf(TEXT("%.0f%%"),BrushStrength*100),X+368,T+9,13,Gold);
            if(Tool==TEXT("flatten")||Tool==TEXT("sample"))
            {
                if(Button(Editing==7?HeightText+TEXT("|"):bLevel?FString::Printf(TEXT("%.1f m"),FlattenLevel):TEXT("Set height"),X+419,T+2,105,30))
                {HeightText=TEXT("");Editing=7;}
                if(Segment(bLevel?TEXT("Unlock"):TEXT("Sample"),TEXT(""),X+526,T,100,34,Tool==TEXT("sample")))
                {if(bLevel){bLevel=false;Select(TEXT("flatten"));}else Select(TEXT("sample"));}
            }
            else Label(TEXT("Hold to sculpt    /    Shift reverses"),X+417,T+9,12,Quiet,203);
        }
    }
    if(Tray==1)
    {
        const TCHAR* RoadNames[]={TEXT("LOCAL STREET"),TEXT("ARTERIAL"),TEXT("COLLECTOR"),TEXT("NARROW LANE"),TEXT("RURAL GRAVEL"),TEXT("HIGHWAY"),TEXT("INTERSTATE")};
        const int32 Order[]={5,2,3,6,4,1,0};
        const float CellW=FMath::Clamp((W-430.f)/7.f,104.f,116.f);
        const float X=(W-7*CellW)*.5f,B=Y-58,T=B-40;
        Box(X-4,B-4,7*CellW+8,99,PanelBg);bOver|=Hover(X-4,B-4,7*CellW+8,99);
        for(int I=0;I<7;++I)
        {
            float A=X+I*CellW;const FString Id=FString::FromInt(Order[I]);
            bool Active=Tool==TEXT("road")&&ToolKind==Id,Hot=Hover(A,B,CellW,91);
            Box(A,B,CellW-2,91,Active?FLinearColor::FromSRGBColor(FColor(81,64,40)):Hot?Focus:Control);
            Image(FString::Printf(TEXT("surface%d"),I),A+2,B+3,CellW-6,60,FLinearColor::White);
            Label(RoadNames[I],A+7,B+69,12,Active?Gold:Paper,CellW-10);
            if(Active)Box(A,B+89,CellW-2,2,Gold);
            if(Hot&&bClick){bClick=false;Select(TEXT("road"),Id);}
        }
        const TCHAR* Modes[]={TEXT("Auto"),TEXT("Surface"),TEXT("Bridge"),TEXT("Tunnel")};
        for(int I=0;I<4;++I)if(Segment(Modes[I],TEXT(""),X+I*61,T,61,34,StructMode==I))
        {StructMode=I;Guide=FCountyFrame();GuideEnd=FVector2D::ZeroVector;}
        if(StructMode>=2)
        {
            double& Value=StructMode==2?BridgeHeight:TunnelDepth;
            if(Segment(TEXT("-"),TEXT(""),X+249,T,30,34))Value=FMath::Max(StructMode==2?3.:8.,Value-1.);
            Box(X+279,T,62,34,PanelBg);Label(FString::Printf(TEXT("%.0f m"),Value),X+289,T+9,13,Gold);
            if(Segment(TEXT("+"),TEXT(""),X+341,T,30,34))Value=FMath::Min(60.,Value+1.);
        }
        float R=X+CellW*7;
        if(RoadStyle==4)
        {
            Box(R-347,T,160,34,PanelBg);
            RoadSpacing=Slider(R-335,T,82,RoadSpacing,5,220);
            Label(FString::Printf(TEXT("%.0f m"),RoadSpacing),R-242,T+9,13,Gold);
        }
        if(Segment(TEXT(""),TEXT("demolish"),R-182,T,40,34,Tool==TEXT("demolish")))Select(TEXT("demolish"));
        const TCHAR* Pic[]={TEXT("straight"),TEXT("curved"),TEXT("parallel")};
        const TCHAR* Hint[]={TEXT("Straight  /  Select the start and end"),TEXT("Curved  /  Select start, bend and end"),TEXT("Parallel  /  Select a road and side")};
        const int ModesIndex[]={0,5,4};
        for(int I=0;I<3;++I)
        {
            const float SX=R-135+I*45;
            if(Hover(SX,T,45,34))Tip=Hint[I];
            if(Segment(TEXT(""),Pic[I],SX,T,45,34,RoadStyle==ModesIndex[I]&&Tool!=TEXT("demolish")))
            {
                RoadStyle=ModesIndex[I];
                Select(TEXT("road"),Tool==TEXT("road")?ToolKind:TEXT("5"));
            }
        }
    }
    if(Tray==2)
    {
        const float X=(W-535)*.5f;
        Cell(TEXT("Explore"),TEXT("inspect"),X,94);
        Cell(TEXT("Add water"),TEXT("water"),X+94,94);
        if(Segment(TEXT("Test wake"),TEXT(""),X+188,Y,94,34))Action(TEXT("wake"));
        Box(X+282,Y,253,34,PanelBg);
        Label(TEXT("Flow"),X+294,Y+9,13,Paper);
        WaterRate=Slider(X+333,Y,93,WaterRate,300,15000);
        Label(FString::Printf(TEXT("%.0f m3/s"),WaterRate),X+438,Y+9,13,Gold,92);
        bOver|=Hover(X+282,Y,253,34);
    }
    if(Tray==3)
    {
        const float X=(W-784)*.5f;
        if(Segment(TEXT("City directory"),TEXT(""),X,Y,106,34))OpenDirectory(TEXT("cities"));
        Cell(TEXT("Place city"),TEXT("town"),X+106,86);
        Cell(TEXT("Food processor"),TEXT("factory"),X+192,116);
        Cell(TEXT("Processing hub"),TEXT("plaza"),X+308,116);
        Cell(TEXT("Grocery store"),TEXT("grocery"),X+424,103);
        if(Segment(TEXT("Rural homes"),TEXT(""),X+527,Y,99,34,Tool==TEXT("countryhome")))
            Select(TEXT("countryhome"),TEXT("Deep"));
        Cell(TEXT("One World Trade Center"),TEXT("tower"),X+626,158);
        if(Tool==TEXT("countryhome"))
        {
            const TCHAR* LotNames[]={TEXT("Roadside"),TEXT("Deep lot"),TEXT("Rear lot"),TEXT("Two homes")};
            const TCHAR* LotTypes[]={TEXT("Roadside"),TEXT("Deep"),TEXT("Rear"),TEXT("Pair")};
            for(int I=0;I<4;++I)if(Segment(LotNames[I],TEXT(""),X+80+114*I,Y-39,114,34,ToolKind==LotTypes[I]))
                Select(TEXT("countryhome"),LotTypes[I]);
            if(Segment(TEXT("Automatic homes"),TEXT(""),X+536,Y-39,169,34,County.Rural))Action(TEXT("rural"),TEXT(""),County.Rural?0:1);
        }
        else
        {
            if(Segment(TEXT("County seats"),TEXT("pin"),X+154,Y-39,148,34))OpenDirectory(TEXT("seats"));
            if(Segment(TEXT("Government directory"),TEXT("crest"),X+302,Y-39,182,34))OpenDirectory(TEXT("government"));
            if(Segment(TEXT("Council"),TEXT("cities"),X+484,Y-39,145,34,Panel==5))
            {const bool Open=Panel!=5;SwitchPanel(Open?5:2);}
        }
    }
    if(Tray==4)
    {
        const float X=(W-738)*.5f;
        Cell(TEXT("Inspect"),TEXT("inspect"),X,85);
        if(Segment(TEXT("Farm parcels"),TEXT(""),X+85,Y,119,34,Layers.Active.Contains(TEXT("parcels"))))
        {
            if(!Layers.Active.Remove(TEXT("parcels")))Layers.Active.Add(TEXT("parcels"));bView=true;
        }
        if(County.Network.StartsWith(TEXT("Guest")))
        {
            Box(X+204,Y,534,34,PanelBg);
            Label(TEXT("The host manages farms"),X+224,Y+9,13,Quiet);
            bOver|=Hover(X+204,Y,534,34);
        }
        else
        {
            if(Segment(TEXT("Automatic farms"),TEXT(""),X+204,Y,134,34,County.AutoFarms))Action(TEXT("autofarms"),TEXT(""),County.AutoFarms?0:1);
            Cell(TEXT("Found farm"),TEXT("farm"),X+338,99);
            Cell(TEXT("Divide field"),TEXT("divide"),X+437,91);
            Cell(TEXT("Manage together"),TEXT("operator"),X+528,130,TEXT("join"));
            Cell(TEXT("Separate"),TEXT("operator"),X+658,80,TEXT("split"));
        }
        if(Segment(TEXT("Visit farm"),TEXT("farms"),X,Y-39,126,34))OpenDirectory(TEXT("farms"));
        if(Segment(TEXT("Remote farm"),TEXT(""),X+126,Y-39,126,34))OpenDirectory(TEXT("remote"));
        if(Segment(TEXT("Farm details"),TEXT(""),X+252,Y-39,126,34))OpenDirectory(TEXT("farm"));
        if(FarmReview.IsSet())
        {
            const TCHAR* Confirm=Tool==TEXT("divide")?TEXT("Confirm division"):
                ToolKind==TEXT("join")?TEXT("Confirm joint management"):TEXT("Confirm separation");
            if(Segment(Confirm,TEXT(""),X+385,Y-39,230,34,true))
            {
                const FVector2D Cursor=Point;
                Point=FarmReview.GetValue();
                Action(Tool,ToolKind);
                Point=Cursor;
                Select(TEXT("inspect"));
            }
            if(Segment(TEXT("Cancel"),TEXT(""),X+615,Y-39,123,34))Select(TEXT("inspect"));
            if(!County.Detail.IsEmpty())Tip=County.Detail;
        }
        else if(Tool==TEXT("operator") || Tool==TEXT("divide"))
            Tip=Tool==TEXT("divide")?TEXT("Choose a field to divide into a new farm."):
                ToolKind==TEXT("split")?TEXT("Select the farm that will operate independently."):
                bFirst?TEXT("Choose the farm whose operator will manage both holdings."):TEXT("Choose the first farm to manage.");
    }
    if(Tray==5)
    {
        const float X=(W-350)*.5f;
        Cell(TEXT("Distance"),TEXT("measure"),X,120);Cell(TEXT("Area"),TEXT("area"),X+120,120);
        if(Segment(TEXT("Clear"),TEXT(""),X+240,Y,110,34)){bFirst=bMeasured=false;Message.Empty();}
        if(bMeasured&&!County.Detail.IsEmpty())Tip=County.Detail;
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
