#include "CountyLink.h"
#include "Dom/JsonObject.h"
#include "Serialization/JsonSerializer.h"
#include "Serialization/MemoryReader.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"
#include "HAL/FileManager.h"

namespace
{
    // Only accept a fully written response. Validate counts before allocation.
    bool Decode(TArray<uint8>& Bytes,FCountyFrame& Out)
    {
        FMemoryReader R(Bytes);
        int32 Magic=0;
        R<<Magic;
        if (Magic!=0x4D435507 && Magic!=0x4D435508) return false;
        auto Flag=[&R](){uint8 B=0; R<<B; return B!=0;};
        auto Str=[&R,&Bytes](FString& Text)
        {
            int32 N=0; R<<N;
            if(R.IsError() || N<0 || N>65536 || N>R.TotalSize()-R.Tell()){ R.SetError(); return; }
            if(!N){Text.Reset();return;}
            // Decode the validated range in place. A separate zero-filled
            // allocation per tree, road and river segment is unnecessary.
            const auto Utf=StringCast<TCHAR>(reinterpret_cast<const UTF8CHAR*>(Bytes.GetData()+R.Tell()),N);
            Text=FString(Utf.Length(),Utf.Get());
            R.Seek(R.Tell()+N);
        };
        Out.Ok=Flag(); Out.AutoFarms=Flag(); Out.Rural=Flag();
        Str(Out.Status); Str(Out.Detail); Str(Out.Seed); Str(Out.Name); Str(Out.Region);
        R<<Out.CX<<Out.CY<<Out.Span<<Out.Extent<<Out.Seconds<<Out.Yaw<<Out.Pitch;
        R<<Out.CameraX<<Out.CameraY<<Out.CameraSpan;
        if(R.IsError() || !FMath::IsFinite(Out.CameraX) || !FMath::IsFinite(Out.CameraY) ||
            !FMath::IsFinite(Out.CameraSpan) || Out.CameraSpan<0 || Out.CameraSpan>Out.Extent ||
            Out.CameraX<0 || Out.CameraX>Out.Extent || Out.CameraY<0 || Out.CameraY>Out.Extent)return false;
        Str(Out.Network);
        R<<Out.Population<<Out.Jobs<<Out.Towns<<Out.Farms<<Out.Roads;
        int32 Saves=0; R<<Saves;
        if(R.IsError() || Saves<0 || Saves>4096)return false;
        for(int32 I=0;I<Saves && !R.IsError();++I) Str(Out.Saves.AddDefaulted_GetRef());
        Str(Out.Location);Str(Out.Layers);
        R<<Out.Speed<<Out.ResumeSpeed;
        Str(Out.MapTitle); Out.CanUndo=Flag();Out.CanRedo=Flag();
        R<<Out.RoadId<<Out.RoadX<<Out.RoadY;
        int32 Details=0;R<<Details;
        if(R.IsError() || Details<0 || Details>4096)return false;
        for(int32 I=0;I<Details && !R.IsError();++I) Str(Out.SaveDetails.AddDefaulted_GetRef());
        if(Magic==0x4D435508)
        {
            R<<Out.LayerBase<<Out.LayerStart;
            Out.LayerOnly=Flag();Out.MoreLayers=Flag();
            if(Out.LayerStart<0 || Out.LayerStart>300000 || (Out.LayerOnly && !Out.LayerBase))return false;
        }
        R<<Out.Grid;
        if(R.IsError() || Out.Grid<0 || Out.Grid>513 || (Out.Ok && Out.Grid<3)) return false;
        const int32 N=Out.Grid*Out.Grid;
        if(N>0)
        {
            if(!FMath::IsFinite(Out.CX) || !FMath::IsFinite(Out.CY) || !FMath::IsFinite(Out.Span) ||
                Out.Span<1 || Out.Span>4000000 || !FMath::IsFinite(Out.Extent) || Out.Extent<1) return false;
            if(!Out.LayerOnly)
            {
                Out.Heights.SetNumUninitialized(N);Out.Water.SetNumUninitialized(N);Out.Colors.SetNumUninitialized(N);
                R.Serialize(Out.Heights.GetData(),N*4);
                R.Serialize(Out.Water.GetData(),N*4);
                R.Serialize(Out.Colors.GetData(),N*4);
            }
        }
        int32 Count=0; R<<Count;
        if(R.IsError() || Count<0 || Count>300000 || int64(Count)*88>R.TotalSize()-R.Tell()) return false;
        if(!Out.LayerOnly && Out.LayerStart>Count)return false;
        Out.Shapes.Reserve(Count);
        for(int32 I=0;I<Count && !R.IsError();++I)
        {
            auto& S=Out.Shapes.AddDefaulted_GetRef();
            Str(S.Type);
            R<<S.X<<S.Y<<S.Z<<S.X2<<S.Y2<<S.Z2<<S.Width<<S.Depth<<S.Height<<S.Yaw<<S.Color;
        }
        Out.NaturalView=Flag();
        int32 Samples=0;
        R<<Out.HorizonScale<<Samples;
        if(R.IsError() || (Samples!=0 && Samples!=4*Out.RingSides()*Out.RingCount()) ||
            R.TotalSize()-R.Tell()<int64(Samples)*12+4 || !FMath::IsFinite(Out.HorizonScale))return false;
        if(Samples)
        {
            if(Out.HorizonScale<=1. || Out.HorizonScale>16.)return false;
            Out.HorizonHeights.SetNumUninitialized(Samples);
            Out.HorizonWater.SetNumUninitialized(Samples);
            Out.HorizonColors.SetNumUninitialized(Samples);
            R.Serialize(Out.HorizonHeights.GetData(),Samples*4);
            R.Serialize(Out.HorizonWater.GetData(),Samples*4);
            R.Serialize(Out.HorizonColors.GetData(),Samples*4);
            for(int32 I=0;I<Samples;++I)
                if(!FMath::IsFinite(Out.HorizonHeights[I]) || !FMath::IsFinite(Out.HorizonWater[I]))return false;
        }
        int32 Groves=0;
        R<<Groves;
        if(R.IsError() || Groves<0 || Groves>12000 || Groves%2!=0 || (!Samples && Groves) ||
            R.TotalSize()-R.Tell()<int64(Groves)*4+1)return false;
        if(Groves)
        {
            Out.HorizonGroves.SetNumUninitialized(Groves);
            R.Serialize(Out.HorizonGroves.GetData(),Groves*4);
            for(float V:Out.HorizonGroves)
                if(!FMath::IsFinite(V) || V<0 || V>Out.Extent)return false;
        }
        int32 Side=0;
        R<<Side;
        if(R.IsError() || Side<0 || Side>1025 || R.TotalSize()-R.Tell()<int64(Side)*Side*4+1)return false;
        Out.Analysis.SetNumUninitialized(Side*Side);
        if(Side)R.Serialize(Out.Analysis.GetData(),Side*Side*4);
        if(Flag())
        {
            if(!Out.UsesLabTerrain() || R.TotalSize()-R.Tell()!=int64(N+Samples)*16)return false;
            Out.LabSurface.SetNumUninitialized(4*N);
            R.Serialize(Out.LabSurface.GetData(),16*N);
            if(Samples)
            {
                Out.LabHorizon.SetNumUninitialized(4*Samples);
                R.Serialize(Out.LabHorizon.GetData(),16*Samples);
            }
        }
        return !R.IsError() && R.AtEnd();
    }
}

bool FCountyLink::Start(bool bTesting)
{
    FString Base=FPaths::ConvertRelativePathToFull(FPlatformProcess::BaseDir());
#if WITH_EDITOR
    FString HostDir=FPaths::ConvertRelativePathToFull(FPaths::ProjectDir()/TEXT("Local/Simulation"));
#else
    FString HostDir=Base/TEXT("Simulation");
#endif
    FString Exe=HostDir/TEXT("CountyHost.exe");
    if(IFileManager::Get().FileExists(*(HostDir/TEXT("runtime/dotnet.exe"))))
        Exe=HostDir/TEXT("runtime/dotnet.exe");
    const FString Data=FPaths::ConvertRelativePathToFull(FPaths::ProjectSavedDir());
    Directory=Data/TEXT("Sessions")/FGuid::NewGuid().ToString(EGuidFormats::Digits);
    const FString Saves=Data/(bTesting?TEXT("TestCounties"):TEXT("Counties"));
    if(!IFileManager::Get().MakeDirectory(*Directory,true) || !IFileManager::Get().FileExists(*Exe))
    {
        Issue=TEXT("Simulation is missing. Build and stage the simulation before starting the game.");
        return false;
    }
    FString Args=FString::Printf(TEXT("\"%s\" %u \"%s\""),*Directory,FPlatformProcess::GetCurrentProcessId(),*Saves);
    if(Exe.EndsWith(TEXT("dotnet.exe"))) Args=TEXT("\"")+(HostDir/TEXT("CountyHost.dll"))+TEXT("\" ")+Args;
    Host=FPlatformProcess::CreateProc(*Exe,*Args,false,true,true,nullptr,0,*HostDir,nullptr);
    if(!Host.IsValid())Issue=TEXT("Could not start the simulation. Check the Windows installation.");
    return Ready();
}
void FCountyLink::Stop()
{
    if(Host.IsValid())
    {
        // The host removes this session directory on exit. Close the file
        // first. Normal gameplay only ever polls this task.
        if(Reading.IsValid()){Reading.Wait();Reading={};}
        FFileHelper::SaveStringToFile(TEXT("stop"),*(Directory/TEXT("stop")));
        FPlatformProcess::CloseProc(Host);
        Host.Reset();
    }
}
bool FCountyLink::Dispatch(const FCountyOrder& O)
{
    if(!Ready()||IsBusy())return false;
    auto J=MakeShared<FJsonObject>();
    J->SetStringField(TEXT("action"),O.Action); J->SetStringField(TEXT("kind"),O.Kind);
    J->SetStringField(TEXT("name"),O.Name); J->SetStringField(TEXT("seed"),O.Seed);
    J->SetStringField(TEXT("overlay"),O.Overlay);
    J->SetStringField(TEXT("layers"),O.Layers);
    J->SetBoolField(TEXT("layerUpdates"),true);
    J->SetNumberField(TEXT("layerBase"),O.LayerBase);
    J->SetNumberField(TEXT("speed"),O.Speed);J->SetNumberField(TEXT("resumeSpeed"),O.ResumeSpeed);
    J->SetNumberField(TEXT("lift"),O.Lift);J->SetNumberField(TEXT("spacing"),O.Spacing);
    J->SetNumberField(TEXT("continuation"),O.Continuation);J->SetBoolField(TEXT("dragging"),O.Dragging);
    J->SetNumberField(TEXT("townId"),O.TownId);J->SetNumberField(TEXT("municipalRevision"),O.MunicipalRevision);
    J->SetNumberField(TEXT("startingHouseholds"),O.StartingHouseholds);
    J->SetBoolField(TEXT("horizon"),O.Action!=TEXT("overview"));
    J->SetBoolField(TEXT("partition"),O.Partition);
    J->SetNumberField(TEXT("grid"),O.Grid); J->SetNumberField(TEXT("span"),O.Span);
    J->SetNumberField(TEXT("yaw"),O.Yaw); J->SetNumberField(TEXT("pitch"),O.Pitch);
    J->SetNumberField(TEXT("cx"),O.CX); J->SetNumberField(TEXT("cy"),O.CY);
    J->SetNumberField(TEXT("x"),O.X); J->SetNumberField(TEXT("y"),O.Y);
    J->SetNumberField(TEXT("x2"),O.X2); J->SetNumberField(TEXT("y2"),O.Y2);
    J->SetNumberField(TEXT("radius"),O.Radius); J->SetNumberField(TEXT("value"),O.Value);
    J->SetNumberField(TEXT("dt"),O.Dt);
    FString Content;
    FJsonSerializer::Serialize(J,TJsonWriterFactory<>::Create(&Content));
    FString Tmp=Directory/TEXT("order.tmp");
    if(!FFileHelper::SaveStringToFile(Content,*Tmp,FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM)
        || !IFileManager::Get().Move(*(Directory/TEXT("order.json")),*Tmp,false))
    {
        Issue=TEXT("Could not send the order. Check write access to the game save folder.");
        return false;
    }
    Pending=O.Action;
    SentAt=FPlatformTime::Seconds();
    return true;
}
bool FCountyLink::ReadReply(FCountyFrame& Result)
{
    if(!Ready()) return false;
    if(!FPlatformProcess::IsProcRunning(Host))
    {
        Issue=TEXT("The simulation stopped. Check the session log and the installed .NET runtime.");
        return false;
    }
    if(!IsBusy())return false;
    FReadResult Reply;
    if(Reading.IsValid())
    {
        if(!Reading.IsCompleted())return false;
        Reply=MoveTemp(Reading.GetResult());
        Reading={};
    }
    else
    {
        const FString Path=Directory/TEXT("frame.bin");
        const int64 Len=IFileManager::Get().FileSize(*Path);
        if(Len<0)
        {
            if(FPlatformTime::Seconds()-SentAt>300.)Issue=TEXT("The simulation did not respond within five minutes.");
            return false;
        }
        if(Len>64*1024*1024)
        {
            Issue=TEXT("Invalid simulation response. Restart the game before continuing.");
            return false;
        }
        auto Read=[Path]()
        {
            const double Started=FPlatformTime::Seconds();
            FReadResult Response;
            TArray<uint8> Bytes;
            if(FFileHelper::LoadFileToArray(Bytes,*Path) && IFileManager::Get().Delete(*Path))
                Response.State=Decode(Bytes,Response.Frame)?FReadResult::EState::Decoded:FReadResult::EState::Invalid;
            Response.DecodeMs=float(1000.*(FPlatformTime::Seconds()-Started));
            return Response;
        };
        // Keep small pointer and menu replies immediate. File I/O, array
        // decoding and thousands of shape strings for map views run off-thread.
        if(Len>=128*1024)
        {
            Reading=UE::Tasks::Launch(UE_SOURCE_LOCATION,MoveTemp(Read));
            return false;
        }
        Reply=Read();
    }
    if(Reply.State==FReadResult::EState::Retry)
    {
        // Windows can briefly report the frame name while the rename handle
        // is still open. Retry this same reply next tick, never replay a command.
        if(FPlatformTime::Seconds()-SentAt>300.)Issue=TEXT("Unable to read the simulation response. Check access to the game save folder.");
        return false;
    }
    if(Reply.State!=FReadResult::EState::Decoded)
    {
        Issue=TEXT("Invalid simulation response. Restart the game before continuing.");
        return false;
    }
    Result=MoveTemp(Reply.Frame);
    DecodeMs=Reply.DecodeMs;
    return true;
}
