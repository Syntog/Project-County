#include "CountyGame.h"
#include "DynamicRHI.h"
#include "Engine/Engine.h"
#include "Engine/GameViewportClient.h"
#include "Engine/World.h"
#include "HAL/IConsoleManager.h"
#include "HAL/PlatformMemory.h"
#include "Misc/CommandLine.h"
#include "Misc/EngineVersion.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"
#include "WorldPartition/WorldPartitionSubsystem.h"

// -CountyBenchmark uses the real simulation host and scene. Add
// -CountyBenchmarkScreens for a separate pictures-only run at the same cameras.
struct FCountyBenchmark
{
    enum class EPhase { Starter, Generate, Grow, AwaitView, Warmup, Measure, Screenshot, Done };
    EPhase Phase=EPhase::Starter;
    static constexpr int32 FirstMove=4;
    int32 Shot=-1,GrowthTicks=0;
    double Start=0.,Requested=0.,Ready=0.,MeasureStart=0.,GenerationMs=0.;
    bool Screens=false;
    FVector2D Grove=FVector2D::ZeroVector;
    const FString Dir=FPaths::ProjectSavedDir()/TEXT("CountyTests");
    FString Views=TEXT("scenario,step,ready_ms,seed,extent_m,x_m,y_m,span_m,yaw,pitch,tile_x_m,tile_y_m,tile_m,grid,shapes,proxies,roads,towns,population\n");
    struct FInterval
    {
        const TCHAR* Scenario;
        int32 Step;
        FCountyFrameSample Sample;
    };
    TArray<FInterval> Intervals;

    bool Streaming() const { return Shot>=FirstMove; }
    int32 Step() const { return Streaming()?Shot-FirstMove+1:0; }
    const TCHAR* Scenario() const
    {
        static const TCHAR* const Scenes[]={TEXT("overview"),TEXT("town"),TEXT("scout"),TEXT("grove")};
        return Streaming()?TEXT("stream"):Scenes[Shot];
    }
    bool Save(const FString& Text,const TCHAR* Filename) const
    {
        return FFileHelper::SaveStringToFile(Text,*(Dir/Filename),FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM);
    }
    bool WriteSamples() const
    {
        if(!Save(Views,TEXT("benchmark-views.csv")))return false;
        if(Screens)return true;
        FString Csv=TEXT("scenario,step,wall_ms,pump_ms,decode_ms,prepare_ms,apply_ms,partition_ms,reply_ms,grid,shapes,proxies,rebuilt\n");
        for(const auto& Interval:Intervals)
        {
            const auto& S=Interval.Sample;
            Csv.Appendf(TEXT("%s,%d,%.6f,%.4f,%.4f,%.4f,%.4f,%.4f,%.4f,%d,%d,%d,%d\n"),
                Interval.Scenario,Interval.Step,S.WallMs,S.PumpMs,S.DecodeMs,S.PrepareMs,S.ApplyMs,
                S.PartitionMs,S.ReplyMs,S.Grid,S.Shapes,S.Proxies,int32(S.Rebuilt));
        }
        return Save(Csv,TEXT("benchmark-frames.csv"));
    }
};

void ACountyHUD::BeginBenchmark()
{
    Benchmark=MakeShared<FCountyBenchmark>();
    Benchmark->Screens=FParse::Param(FCommandLine::Get(),TEXT("CountyBenchmarkScreens"));
    Benchmark->Intervals.Reserve(16384);
    IFileManager::Get().MakeDirectory(*Benchmark->Dir,true);
    Benchmark->Save(TEXT("RUNNING\n"),TEXT("benchmark.txt"));
    bHidden=true;
    SetQuality(3); // High, as on first launch. Tests never save these settings.
    GEngine->bForceDisableFrameRateSmoothing=true;
    auto Set=[](const TCHAR* Key,int32 Value)
    {
        if(auto* Var=IConsoleManager::Get().FindConsoleVariable(Key))Var->Set(Value,ECVF_SetByCode);
    };
    Set(TEXT("t.MaxFPS"),0);
    Set(TEXT("r.VSync"),0);
    Set(TEXT("r.ScreenPercentage"),100);
    Set(TEXT("r.DynamicRes.OperationMode"),0);
    Benchmark->Start=FPlatformTime::Seconds();
}

void ACountyHUD::TickBenchmark(double Now)
{
    using EPhase=FCountyBenchmark::EPhase;
    auto& B=*Benchmark;
    if(B.Phase==EPhase::Done)return;
    auto Finish=[&](const FString& Status)
    {
        B.Phase=EPhase::Done;
        B.Save(Status+TEXT("\n"),TEXT("benchmark.txt"));
        FPlatformMisc::RequestExit(false);
    };
    if(!Link.Issue.IsEmpty() || TestPhase<0 || bFail || Now-B.Start>180.)
    {
        Finish(FString::Printf(TEXT("FAIL phase=%d shot=%d elapsed=%.2f %s %s"),
            int32(B.Phase),B.Shot,Now-B.Start,*Message,*Link.Issue));
        return;
    }
    // StreamSample describes the interval ending now. Include the entire
    // request, wait, decode, terrain rebuild and draw in each moving step.
    if(B.Phase==EPhase::Measure || B.Streaming())
        B.Intervals.Add({B.Scenario(),B.Step(),StreamSample});

    if(!bReady || !bFresh || Link.IsBusy() || !Queue.IsEmpty() || Landscape.IsPreparing() || !MiniMap)return;
    if(County.MoreLayers){Action(TEXT("view"));return;}
    if(bPartitionAvailable && B.Phase!=EPhase::Measure && B.Phase!=EPhase::Warmup)
    {
        auto* Partition=GetWorld()->GetSubsystem<UWorldPartitionSubsystem>();
        if(!Partition || !Partition->IsAllStreamingCompleted() ||
            !Partition->IsStreamingCompleted(GetOwningPlayerController()))return;
    }
    switch(B.Phase)
    {
    case EPhase::Starter:
        if(Now-B.Start<3.)return;
        Profile=2;Code=TEXT("360183");bRegional=true;
        B.Requested=Now;B.Phase=EPhase::Generate;
        Action(TEXT("new"),TEXT("CO"));return;
    case EPhase::Generate:
        if(County.Seed!=TEXT("PCW21-CO-360183-50-50-50-50-R") || County.Extent!=402336. || !County.Roads)
        {
            Finish(TEXT("FAIL expected 250-mile Coastal map with regional roads"));return;
        }
        B.GenerationMs=1000.*(Now-B.Requested);
        // Reproduce the occupied settlement from the overlay regression.
        Span=1100.;Tilt=79.;Point=Centre;PlacementGoal=TEXT("125");
        B.Phase=EPhase::Grow;Action(TEXT("town"));return;
    case EPhase::Grow:
        if(B.GrowthTicks<3){++B.GrowthTicks;Action(TEXT("tick"),TEXT(""),180.);return;}
        break;
    case EPhase::AwaitView:
        if(!County.NaturalView || !Landscape.HasLabScenery() || County.Grid<3 ||
            County.Heights.Num()!=County.Grid*County.Grid || County.CameraSpan!=Span ||
            County.CameraX!=Centre.X || County.CameraY!=Centre.Y || County.Yaw!=Heading || County.Pitch!=Tilt)
        {
            Finish(FString::Printf(TEXT("FAIL incomplete or mismatched camera at shot %d"),B.Shot));return;
        }
        if(B.Shot==2)
        {
            // Select a planted 128 m square from the live 9 km survey. Ties
            // follow the host's deterministic planting order.
            TMap<FIntPoint,int32> Counts;
            int32 Best=0;
            for(const auto& S:County.Shapes)
            {
                if(S.Type!=TEXT("tree"))continue;
                const FIntPoint Cell(FMath::FloorToInt(S.X/128.),FMath::FloorToInt(S.Y/128.));
                const int32 Count=++Counts.FindOrAdd(Cell);
                if(Count>Best){Best=Count;B.Grove=FVector2D(Cell.X*128.+64.,Cell.Y*128.+64.);}
            }
            if(!Best){Finish(TEXT("FAIL no trees in survey"));return;}
            break;
        }
        if(B.Shot==1 && (!County.Towns || !County.Shapes.ContainsByPredicate([](const FCountyShape& S)
            {return S.Type==TEXT("house") || S.Type==TEXT("building");})))
        {
            Finish(TEXT("FAIL missing settlement"));return;
        }
        if(B.Shot==3 && !County.Shapes.ContainsByPredicate([](const FCountyShape& S){return S.Type==TEXT("tree");}))
        {
            Finish(TEXT("FAIL missing grove"));return;
        }
        B.Ready=Now;
        B.Views.Appendf(TEXT("%s,%d,%.4f,%s,%.0f,%.6f,%.6f,%.2f,%.2f,%.2f,%.6f,%.6f,%.2f,%d,%d,%d,%d,%d,%d\n"),
            B.Scenario(),B.Step(),1000.*(Now-B.Requested),*County.Seed,County.Extent,Centre.X,Centre.Y,Span,
            Heading,Tilt,County.CX,County.CY,County.Span,County.Grid,County.Shapes.Num(),ProxyCount,County.Roads,
            County.Towns,County.Population);
        B.Phase=EPhase::Warmup;return;
    case EPhase::Warmup:
        if(B.Streaming())
        {
            if(Now-B.Ready<.25)return;
            break;
        }
        if(Now-B.Ready<2.)return;
        if(B.Screens)
        {
            FScreenshotRequest::RequestScreenshot(B.Dir/(FString(B.Scenario())+TEXT(".png")),false,false);
            B.Phase=EPhase::Screenshot;return;
        }
        B.MeasureStart=Now;B.Phase=EPhase::Measure;return;
    case EPhase::Measure:
        if(Now-B.MeasureStart<6.)return;
        break;
    case EPhase::Screenshot:
        if(FScreenshotRequest::IsScreenshotRequested())return;
        if(IFileManager::Get().FileSize(*(B.Dir/(FString(B.Scenario())+TEXT(".png"))))<=0)
        {
            Finish(TEXT("FAIL missing screenshot"));return;
        }
        break;
    case EPhase::Done:return;
    }

    // Two identical laps, each starting and ending at the grove. Issue each
    // view once and let it finish even on machines with slower terrain loads.
    struct FStop { double East,North,Width,Pitch; };
    static constexpr FStop Route[]={
        {120,35,440,26},{300,110,720,36},{650,240,1150,42},{1300,650,2700,48},
        {3200,1400,8200,54},{0,0,23000,64},{0,0,1800,42},{0,0,275,23}
    };
    ++B.Shot;
    if(B.Streaming() && (B.Screens || B.Step()>2*UE_ARRAY_COUNT(Route)))
    {
        const auto Memory=FPlatformMemory::GetStats();
        int32 W=0,H=0;
        GetOwningPlayerController()->GetViewportSize(W,H);
        auto Value=[](const TCHAR* Key)
        {
            const auto* Var=IConsoleManager::Get().FindConsoleVariable(Key);
            return Var?Var->GetFloat():-1.f;
        };
        if(!B.WriteSamples()){Finish(TEXT("FAIL writing benchmark CSV"));return;}
        Finish(FString::Printf(TEXT("PASS mode=%s engine=%s rhi=%s width=%d height=%d graphics=%d screen_pct=%.2f ")
            TEXT("max_fps=%.2f vsync=%.0f dynamic_res=%.0f partition=%d seed=%s generation_ms=%.4f ")
            TEXT("peak_working_set_mib=%.2f elapsed_s=%.3f"),
            B.Screens?TEXT("screens"):TEXT("timed"),*FEngineVersion::Current().ToString(),
            GDynamicRHI?GDynamicRHI->GetName():TEXT("none"),W,H,GraphicsLevel,Value(TEXT("r.ScreenPercentage")),
            Value(TEXT("t.MaxFPS")),Value(TEXT("r.VSync")),Value(TEXT("r.DynamicRes.OperationMode")),
            int32(bPartitionAvailable),*County.Seed,B.GenerationMs,Memory.PeakUsedPhysical/1048576.,Now-B.Start));
        return;
    }
    Heading=-90.;
    if(B.Shot==0){Centre=FVector2D(County.Extent*.5,County.Extent*.5);Span=County.Extent;Tilt=90.;}
    else if(B.Shot==1){Centre=Origin;Span=1100.;Tilt=79.;}
    else if(B.Shot==2){Centre=Origin;Span=9000.;Tilt=54.;}
    else if(B.Shot==3){Centre=B.Grove;Span=275.;Tilt=23.;}
    else
    {
        const auto& Stop=Route[(B.Step()-1)%UE_ARRAY_COUNT(Route)];
        Centre=B.Grove+FVector2D(Stop.East,Stop.North);Span=Stop.Width;Tilt=Stop.Pitch;
    }
    Centre.X=FMath::Clamp(Centre.X,Span*.5,County.Extent-Span*.5);
    Centre.Y=FMath::Clamp(Centre.Y,Span*.5,County.Extent-Span*.5);
    B.Phase=EPhase::AwaitView;B.Requested=Now;
    Action(TEXT("view"));
}
