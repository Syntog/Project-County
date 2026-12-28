#pragma once
#include "CoreMinimal.h"
#include "GameFramework/HUD.h"
#include "GameFramework/GameModeBase.h"
#include "GameFramework/PlayerController.h"
#include "CountyScene.h"
#include "CountyLink.h"
#include "CountyLab.h"
#include "CountyDirectory.h"
#include "CountyCouncil.h"
#include "CountyWorldSetup.h"
#include "CountyOverlays.h"
#include "CountyGame.generated.h"

class ACameraActor;
class UTexture2D;
class ALandscapeStreamingProxy;

// Timings only. Capture no save names, file paths, player identifiers or
// commands. Frame and wall deltas belong to the tick that did the work.
struct FCountyFrameSample
{
    float FrameMs=0,WallMs=0,PumpMs=0,DecodeMs=0,PrepareMs=0,ApplyMs=0,PartitionMs=0,ReplyMs=0;
    float Requested=0,Visible=0,Tile=0;
    int32 Grid=0,Shapes=0,Proxies=0,Layers=0;
    bool Reading=false,Preparing=false,Rebuilt=false,Natural=false;
};

UCLASS()
class ACountyPlayerController : public APlayerController
{
    GENERATED_BODY()
public:
    FVector FocusLocation=FVector::ZeroVector;
    float FocusRadius=0;
    virtual bool IsStreamingSourceEnabled() const override {return FocusRadius>0;}
    virtual bool GetStreamingSourcesInternal(TArray<FWorldPartitionStreamingSource>& Sources) const override;
};

UCLASS()
class ACountyMode : public AGameModeBase
{
    GENERATED_BODY()
public:
    ACountyMode();
};

UCLASS()
class ACountyHUD : public AHUD
{
    GENERATED_BODY()
public:
    virtual void BeginPlay() override;
    virtual void Tick(float DeltaSeconds) override;
    virtual void DrawHUD() override;
    virtual void EndPlay(const EEndPlayReason::Type Reason) override;
private:
    FCountyFrame County;
    FCountyLink Link;
    FCountyScene Landscape;
    FCountyWorldSetup Setup;
    FCountyDirectory Directory;
    FCountySidebar Sidebar;
    FCountyOverlays Layers;
    void WorldSetup();
    void HouseholdField(FString& Text,bool& Active,bool& Replace,float X,float Y,float Width);
    void DirectoryTools();
    void OpenDirectory(FString Kind);
    void OverlayTools();
    UPROPERTY(Transient)
    TMap<FString,TObjectPtr<UTexture2D>> Art;
    UPROPERTY(Transient)
    TMap<int32,TObjectPtr<UTexture2D>> LetterSheets;
    TMap<int32,TArray<int32>> LetterWidths;
    int32 PrepareLetters(float Size,bool Bold);
    bool bTitle=false,bTray=false,bMenu=false,bSaving=false,bSaveWindow=false,bQuality=false,bDebug=false;
    bool bTitleQualityLoaded=false;
    float SaveScroll=0,SaveGrab=-1;
    int32 GraphicsLevel=3;
    bool bNetworkOpen=false;
    void NetworkPanel();
    FVector2D HoverAddress=FVector2D::ZeroVector;
    FString AddressLabel;
    double NextAddress=0;
    float TrayTop() const;
    float MiniWidth() const;
    void Dashboard();
    FString ToolHelp() const;
    bool bInspector=false,bStroke=false,bBackToTitle=false,bSignalTest=false,bAwaitRoad=false;
    int32 Tray=0,StructMode=0,FromRoad=0,ModalSpeed=-1,GuideSequence=0;
    float WaterRate=3000,RoadSpacing=35;
    double LastGuide=0,WakeStart=-100,ShowUntil=0,NextPour=0;
    FString HeightText,Tip;
    FVector2D GuideEnd=FVector2D::ZeroVector,WakePoint=FVector2D::ZeroVector;
    TOptional<FVector2D> SurveyPin;
    TOptional<FVector2D> FarmReview;
    TOptional<FVector2D> SignalClick;
    FVector2D PhasePoint=FVector2D::ZeroVector;
    FString PhaseReading,PhaseReadingKind;
    double NextPhaseRead=0;
    bool ChangingWorld() const;
    FCountyFrame Guide;
    void LoadArt();
    void Icon(FString Name,float X,float Y,float Size,FLinearColor Color);
    void Image(FString Name,float X,float Y,float W,float H,FLinearColor Color);
    bool Segment(FString Text,FString Pic,float X,float Y,float W,float H,bool Active=false);
    void SignalHUD();
    void TitleScreen();
    void MenuTools();
    void OpenSaves(bool Save);
    void CloseModal();
    void SaveBrowser();
    void ChooseTray(int32 Choice);
    void ContextTray();
    void FitMap();
    void TestSignal();
    void RoadCursor();
    FString RouteKind() const;
    void PauseModal();
    void SetQuality(int32 Preset);
    void DrawWake();
    TWeakObjectPtr<ACameraActor> Viewer;
    TArray<FCountyOrder> Queue;
    FString Message, Tool=TEXT("inspect"), ToolKind, Overlay, Code=TEXT("360183"), Slot=TEXT("My county");
    FVector2D Centre=FVector2D::ZeroVector, Origin=FVector2D::ZeroVector, First=FVector2D::ZeroVector;
    FVector2D Mouse=FVector2D::ZeroVector, Previous=FVector2D::ZeroVector, Point=FVector2D::ZeroVector;
    double Span=1450, InitialSpan=1450, Brush=80, Heading=-90, Tilt=54, Elapsed=0, LastRequest=0, TicksDue=0;
    double ZoomGoal=0,ZoomWidth=0;
    float Unit=1, ScreenW=0, ScreenH=0;
    int32 Panel=0, Speed=1, Profile=0, RoadStyle=0, Editing=0, Page=0, TestPhase=0;
    bool bClick=false,bOver=false,bFirst=false,bFresh=false,bReady=false,bFail=false,bTest=false,bHidden=false;
    FString PlacementGoal=TEXT("0");
    bool bEditingHomes=false,bReplaceHomes=false;
    bool bExitConfirm=false,bReplaceConfirm=false,bView=false,bMapHit=false;
    FString Address=TEXT("127.0.0.1"), Port=TEXT("7777");
    double LastBrush=0;
    int32 LastSpeed=1;
    FVector2D Bend=FVector2D::ZeroVector;
    bool bBend=false;
    int32 Generation[11]={50,50,50,50,50,50,50,50,50,50,50};
    bool bRegional=true, bUnrestricted=false, bSettings=false;
    int32 SurveyPage=0, ResumeSpeed=1, LabSpeed=0;
    double LastTick=0, BrushStrength=1, BridgeHeight=9, TunnelDepth=11, FlattenLevel=0;
    bool bLevel=false,bMeasured=false,bLabPaused=false;
    FVector2D MeasureStart=FVector2D::ZeroVector, MeasureEnd=FVector2D::ZeroVector, PressAt=FVector2D::ZeroVector;
    FCountyLab Lab;
    void LabTools();
    void LabPick();
    void SurveyTools();
    void SwitchPanel(int32 Index);
    void DrawMeasure();
    bool bReportOpen=false;
    void OpenReportOptions();
    void ReportOptions();
    void DiagnosticTools();
    void BeginCapture(bool bPair);
    void UpdateCapture();
    void TestTools();
    int32 CapturePhase=0;
    bool bToolsTest=false,bIncludeWorld=false,bPairOnly=false,bRecording=false,bReplay=false;
    FString Note,CaptureFolder,ReportId;
    double CaptureStart=0;
    TArray<FCountyFrameSample> FrameTimes;
    FCountyFrameSample StreamSample;
    double SampleStart=0;
    int32 FrameIndex=0;
    TSharedPtr<struct FCountyBenchmark> Benchmark;
    void BeginBenchmark();
    void TickBenchmark(double Now);
    FString Recipe() const;
    FCountyCouncil Council;
    int32 CouncilSequence=0;
    void OpenCouncil(FVector2D Pin);
    void CouncilTools();
    void CouncilMap();
    void CouncilPick();
    void UpdateSketch();
    UPROPERTY(Transient)
    TObjectPtr<UTexture2D> MiniMap;
    bool bExpandedMap=false;
    bool bOverwriteConfirm=false;
    bool bMigrationTest=false;
    int32 ImportedRoads=0, ImportedFarms=0, ImportedResidents=0;
    double ImportedYaw=0,ImportedPitch=0;
    int32 OverviewRoads=-1;
    double NextOverview=0;
    bool CacheOverview(const FCountyFrame& Frame);
    void DrawNavigation();
    void JumpToMap(double U,double V);
    bool bTour=false;
    bool bTerrainTest=false,bViewSettings=false;
    int32 LightPreset=0, DetailPreset=1;
    void TerrainSettings();
    static const TCHAR* AlpineRecipe();
    void AlpineVista(int32 Index);
    int32 VistaIndex=0;
    bool bAlpine=false,bOpeningAlpine=false;
    void TestTerrain();
    bool bRoadTest=false;
    bool bSettlementTest=false,bMarket=false;
    TSharedPtr<class FJsonObject> Market;
    double NextMarket=0;
    int32 MarketPage=0;
    void DrawMarket();
    void ReadMarket(const FCountyFrame& Incoming);
    void TestSettlements();
    TArray<int32> BridgeShapes;
    TArray<int32> TunnelShapes;
    // Road inspection follows surveyed distances, including over streamed edges.
    struct FRoadView
    {
        int32 Road=INDEX_NONE,Direction=1;
        double Station=0,First=0,Last=0,PreviousSpan=0;
        FVector2D PreviousCentre=FVector2D::ZeroVector;
        bool Moving=false,Tunnel=true;
        TArray<int32> Sections;
        bool Active() const {return Road!=INDEX_NONE;}
    } Ride;
    bool StartRoadView(bool Tunnel);
    bool RefreshRoadView();
    void ExitRoadView();
    FVector RoadEye(double Station) const;
    void MoveRoadView(double Dt);
    void DrawRoadView();
    void TestCrossing();
    void CrossingVista(int32 Index);
    bool InNarrows() const {return County.MapTitle==TEXT("Granite Narrows");}
    double SightHeight(const FVector2D& P) const;
    bool bPartitionAvailable=false,bPartitionCounty=false,bPartitionTest=false,bNativeEnabled=true;
    bool bNativeActive=false;
    int32 ProxyCount=0;
    uint64 NativeCoverage=0,FirstCoverage=0;
    FVector2D LastCameraRequest=FVector2D::ZeroVector;
    TSet<TWeakObjectPtr<ALandscapeStreamingProxy>> NativeProxies;
    double NativeSpacing=0;
    uint32 NativeHash=0;
    double TestGround=0;
    void PreparePartition();
    void UpdatePartition();
    void TestPartition();
    bool PartitionReady() const;
    FString PartitionStatus() const;
    double TestWait=0;
    void Action(FString ActionName,FString Kind=TEXT(""),double Value=0,const FString& Name=TEXT(""));
    void Select(FString Id,FString Kind=TEXT(""));
    void MoveView(double Dt);
    void SetView();
    void Orbit(double YawDelta,double TiltDelta);
    double SurfaceHeight(const FVector2D& P) const;
    bool PickTerrain(const FVector& Eye,const FVector& Dir,FVector2D& Hit) const;
    double VisibleSpan() const;
    void AdvanceZoom(double Dt);
    void Zoom(double Ratio);
    void Pump(float Dt);
    void RunTest();
    void Tools();
    void HandleMap();
    void TextEntry();
    void Box(float X,float Y,float W,float H,FLinearColor Color);
    void Label(const FString& Text,float X,float Y,float Size,FLinearColor Color,float Limit=0,bool Bold=false);
    float TextWidth(const FString& Text,float Size,bool Bold=false);
    void FrameBox(float X,float Y,float W,float H);
    void Paragraph(const FString& Text,float X,float Y,float MaxWidth,int32 Lines,float Size=13);
    bool Button(const FString& Text,float X,float Y,float W,float H,bool Active=false);
    bool Hover(float X,float Y,float W,float H) const;
    FVector GamePosition(const FVector2D& P,double Up=0) const;
};
