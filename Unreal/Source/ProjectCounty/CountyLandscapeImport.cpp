#include "CountyLandscapeImport.h"

#if WITH_EDITOR
#include "CountyGame.h"
#include "Components/DirectionalLightComponent.h"
#include "Components/SkyAtmosphereComponent.h"
#include "Dom/JsonObject.h"
#include "Engine/DirectionalLight.h"
#include "Engine/Level.h"
#include "Engine/World.h"
#include "GameFramework/GameModeBase.h"
#include "GameFramework/WorldSettings.h"
#include "HAL/PlatformFile.h"
#include "Landscape.h"
#include "LandscapeComponent.h"
#include "LandscapeDataAccess.h"
#include "LandscapeEdit.h"
#include "LandscapeEditLayer.h"
#include "LandscapeInfo.h"
#include "LandscapeStreamingProxy.h"
#include "LandscapeSubsystem.h"
#include "Materials/Material.h"
#include "Materials/MaterialExpressionComponentMask.h"
#include "Materials/MaterialExpressionConstant3Vector.h"
#include "Materials/MaterialExpressionLinearInterpolate.h"
#include "Materials/MaterialExpressionNoise.h"
#include "Materials/MaterialExpressionPixelNormalWS.h"
#include "Materials/MaterialExpressionPower.h"
#include "Materials/MaterialExpressionSmoothStep.h"
#include "Materials/MaterialExpressionWorldPosition.h"
#include "Misc/App.h"
#include "Misc/FileHelper.h"
#include "Misc/PackageName.h"
#include "Misc/ScopeExit.h"
#include "Serialization/JsonSerializer.h"
#include "UObject/SavePackage.h"
#include "UObject/UObjectHash.h"
#include "UObject/UnrealType.h"
#include "WorldPartition/RuntimeHashSet/RuntimePartitionLHGrid.h"
#include "WorldPartition/WorldPartition.h"
#include "WorldPartition/WorldPartitionRuntimeHash.h"
#if PLATFORM_WINDOWS
#include "Windows/WindowsHWrapper.h"
#endif

namespace CountyLandscapeImport
{
constexpr int32 Sections=8, Quads=63, Last=Sections*Quads, Side=Last+1;
constexpr int32 Samples=Side*Side;
constexpr int32 ProxySide=2, ProxyCount=(Sections/ProxySide)*(Sections/ProxySide);
constexpr uint32 CellSizeCm=250000;
constexpr int32 LoadingRangeCm=325000;
constexpr TCHAR ShippingMap[]=TEXT("/Game/County/AlpinePass");
constexpr TCHAR ShippingMaterial[]=TEXT("/Game/County/M_AlpinePass");

bool LocalPath(const FString& Path)
{
#if PLATFORM_WINDOWS
    // Reject network/device paths, alternate streams and reparse points, including
    // junctions in ancestors. Only inspect a volume after validating its prefix.
    if(Path.Len()<4 || Path.Len()>245 || !FChar::IsAlpha(Path[0]) ||
       Path.Mid(1,2)!=TEXT(":/") || Path.Mid(2).Contains(TEXT(":")) ||
       Path.Contains(TEXT("//")) || Path.Contains(TEXT("\\")) ||
       GetDriveTypeW(*Path.Left(3))!=DRIVE_FIXED)return false;
    FString Base=Path.Left(3);
    TArray<FString> Parts;
    Path.Mid(3).ParseIntoArray(Parts,TEXT("/"),false);
    for(const FString& Part:Parts)
    {
        if(Part.IsEmpty() || Part.EndsWith(TEXT(".")) || Part.EndsWith(TEXT(" ")) ||
           Part.Contains(TEXT("*")) || Part.Contains(TEXT("?")))return false;
        Base/=Part;
        if(IPlatformFile::GetPlatformPhysical().IsSymlink(*Base)!=ESymlinkResult::NonSymlink)return false;
    }
    return true;
#else
    return false;
#endif
}

bool ReadBounded(const FString& Path,int32 Limit,TArray<uint8>& Bytes)
{
    if(!LocalPath(Path))return false;
    TUniquePtr<IFileHandle> File(IPlatformFile::GetPlatformPhysical().OpenRead(*Path));
    if(!File)return false;
    const int64 Count=File->Size();
    if(Count<1 || Count>Limit)return false;
    Bytes.SetNumUninitialized(int32(Count));
    return File->Read(Bytes.GetData(),Count);
}

struct FTile
{
    double XY=0, Z=0, Offset=0;
    TArray<uint16> Data;

    bool Read(const FString& Root)
    {
        TArray<uint8> Bytes;
        if(!ReadBounded(Root/TEXT("Terrain.json"),8192,Bytes))return false;
        FString Text;
        FFileHelper::BufferToString(Text,Bytes.GetData(),Bytes.Num());
        TSharedPtr<FJsonObject> Meta;
        if(!FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(Text),Meta)||!Meta.IsValid())return false;
        auto ReadNumber=[&](const TCHAR* Key,double& Value,double Low,double High)
        {
            return Meta->HasTypedField<EJson::Number>(Key)&&Meta->TryGetNumberField(Key,Value)&&
                FMath::IsFinite(Value)&&Value>=Low&&Value<=High;
        };
        FString Orientation,Order;
        double Width,Height,Span;
        if(!ReadNumber(TEXT("width"),Width,Side,Side)||!ReadNumber(TEXT("height"),Height,Side,Side)||
           !ReadNumber(TEXT("xyScale"),XY,5.5,800000.)||!ReadNumber(TEXT("zScale"),Z,12.8,5000.)||
           !ReadNumber(TEXT("zOffset"),Offset,-1000000.,1000000.)||
           !ReadNumber(TEXT("spanMetres"),Span,28.,4032000.)||FMath::Abs(Span-XY*Last*.01)>.001||
           !Meta->TryGetStringField(TEXT("orientation"),Orientation)||Orientation!=TEXT("North first")||
           !Meta->TryGetStringField(TEXT("byteOrder"),Order)||Order!=TEXT("little"))return false;
        if(!ReadBounded(Root/TEXT("Terrain.r16"),2*Samples,Bytes)||Bytes.Num()!=2*Samples)return false;
        Data.SetNumUninitialized(Samples);
        for(int32 I=0;I<Samples;++I)Data[I]=uint16(Bytes[2*I])|(uint16(Bytes[2*I+1])<<8);
        return true;
    }
};

// The preview material belongs to the inspection actor. The playable map
// needs a public asset because each streaming proxy is a separate package.
UMaterial* TerrainMaterial(ALandscape* Terrain,UPackage* Shared,const FTile& Tile)
{
    auto* Mat=Shared
        ? NewObject<UMaterial>(Shared,TEXT("M_AlpinePass"),RF_Public|RF_Standalone|RF_Transactional)
        : NewObject<UMaterial>(Terrain,TEXT("CountySlope"),RF_Transactional);
    auto* Normal=NewObject<UMaterialExpressionPixelNormalWS>(Mat);
    auto* Vertical=NewObject<UMaterialExpressionComponentMask>(Mat);
    Vertical->R=false;Vertical->G=false;Vertical->B=true;Vertical->A=false;
    Vertical->Input.Connect(0,Normal);
    auto* Gradient=NewObject<UMaterialExpressionPower>(Mat);
    Gradient->Base.Connect(0,Vertical);
    Gradient->ConstExponent=12.f;
    auto* Rock=NewObject<UMaterialExpressionConstant3Vector>(Mat);
    auto* Grass=NewObject<UMaterialExpressionConstant3Vector>(Mat);
    Rock->Constant=FLinearColor(.29f,.24f,.17f);
    Grass->Constant=FLinearColor(.17f,.27f,.09f);
    auto* Blend=NewObject<UMaterialExpressionLinearInterpolate>(Mat);
    Blend->A.Connect(0,Rock);
    Blend->B.Connect(0,Grass);
    Blend->Alpha.Connect(0,Gradient);
    UMaterialExpression* Nodes[]={Normal,Vertical,Gradient,Rock,Grass,Blend};
    for(auto* Node:Nodes)Mat->GetExpressionCollection().AddExpression(Node);
    if(Shared)
    {
        // Use the imported elevation range, in Unreal world centimetres.
        // Continuous world-space noise keeps adjacent proxies in phase.
        uint16 Low=65535,High=0;
        for(uint16 Value:Tile.Data)
        {
            Low=FMath::Min(Low,Value);
            High=FMath::Max(High,Value);
        }
        const float BaseZ=float(Tile.Offset+(int32(Low)-32768)*Tile.Z/128.);
        const float Relief=FMath::Max(100.f,float((High-Low)*Tile.Z/128.));
        auto* Position=NewObject<UMaterialExpressionWorldPosition>(Mat);
        Position->WorldPositionShaderOffset=WPT_ExcludeAllShaderOffsets;
        auto* Altitude=NewObject<UMaterialExpressionComponentMask>(Mat);
        Altitude->R=false;Altitude->G=false;Altitude->B=true;Altitude->A=false;
        Altitude->Input.Connect(0,Position);
        auto* SnowLine=NewObject<UMaterialExpressionSmoothStep>(Mat);
        SnowLine->ConstMin=BaseZ+.68f*Relief;
        SnowLine->ConstMax=BaseZ+.85f*Relief;
        SnowLine->Value.Connect(0,Altitude);
        auto* Noise=NewObject<UMaterialExpressionNoise>(Mat);
        Noise->Position.Connect(0,Position);
        Noise->NoiseFunction=NOISEFUNCTION_GradientTex3D;
        Noise->Scale=1.f/18000.f;
        Noise->Levels=4;
        Noise->LevelScale=2.3f;
        Noise->bTurbulence=false;
        Noise->OutputMin=0.f;
        Noise->OutputMax=1.f;
        auto* Meadow=NewObject<UMaterialExpressionConstant3Vector>(Mat);
        auto* Snow=NewObject<UMaterialExpressionConstant3Vector>(Mat);
        Grass->Constant=FLinearColor(.052f,.115f,.052f);
        Meadow->Constant=FLinearColor(.295f,.335f,.11f);
        Rock->Constant=FLinearColor(.215f,.192f,.159f);
        Snow->Constant=FLinearColor(.76f,.82f,.88f);
        auto* Ground=NewObject<UMaterialExpressionLinearInterpolate>(Mat);
        Ground->A.Connect(0,Grass);
        Ground->B.Connect(0,Meadow);
        Ground->Alpha.Connect(0,Noise);
        auto* Cover=NewObject<UMaterialExpressionLinearInterpolate>(Mat);
        Cover->A.Connect(0,Ground);
        Cover->B.Connect(0,Snow);
        Cover->Alpha.Connect(0,SnowLine);
        Blend->B.Connect(0,Cover);
        UMaterialExpression* AlpineNodes[]={Position,Altitude,SnowLine,Noise,Meadow,Snow,Ground,Cover};
        for(auto* Node:AlpineNodes)Mat->GetExpressionCollection().AddExpression(Node);
    }
    Mat->GetEditorOnlyData()->BaseColor.Connect(0,Blend);
    Mat->GetEditorOnlyData()->Roughness.UseConstant=true;
    Mat->GetEditorOnlyData()->Roughness.Constant=.9f;
    Mat->PostEditChange();
    return Mat;
}

bool Verify(ALandscape* Terrain,const TArray<uint16>& Expected)
{
    ULandscapeInfo* Info=Terrain->GetLandscapeInfo();
    const ULandscapeEditLayerBase* Layer=Terrain->GetEditLayerConst(0);
    int32 X0,Y0,X1,Y1;
    if(!Info || !Layer || !Info->GetLandscapeExtent(X0,Y0,X1,Y1) ||
       X0!=0 || Y0!=0 || X1!=Last || Y1!=Last)return false;
    TArray<uint16> Readback;
    Readback.SetNumZeroed(Samples);
    FLandscapeEditDataInterface Edit(Info,Layer->GetGuid(),false);
    Edit.GetHeightDataFast(0,0,Last,Last,Readback.GetData(),Side);
    return Readback==Expected;
}

bool ConfigurePartition(UWorld* World)
{
    UWorldPartition* Partition=World->GetWorldPartition();
    if(!Partition || !World->PersistentLevel->IsUsingExternalActors())return false;
    if(!Partition->IsInitialized())Partition->Initialize(World,FTransform::Identity);
    if(!Partition->IsStreamingEnabled() || !Partition->RuntimeHash)return false;

    // The default UE 5.7 runtime hash creates a main LH grid and optional
    // HLOD grids. Only the main grid controls the actual Landscape proxies.
    URuntimePartitionLHGrid* Main=nullptr;
    ForEachObjectWithOuter(Partition->RuntimeHash.Get(),[&](UObject* Object)
    {
        auto* Grid=Cast<URuntimePartitionLHGrid>(Object);
        if(Grid && Grid->HLODIndex==INDEX_NONE)Main=Grid;
    },EGetObjectsFlags::None);
    if(!Main)return false;
    // These two editor properties have no setter in 5.7. Use the same
    // typed property descriptors as World Settings and verify both writes.
    auto* Size=FindFProperty<FUInt32Property>(Main->GetClass(),TEXT("CellSize"));
    auto* Planar=FindFProperty<FBoolProperty>(Main->GetClass(),TEXT("bIs2D"));
    if(!Size || !Planar)return false;
    Size->SetPropertyValue_InContainer(Main,CellSizeCm);
    Planar->SetPropertyValue_InContainer(Main,true);
    Main->LoadingRange=LoadingRangeCm;
    return Main->GetCellSize()==CellSizeCm && Planar->GetPropertyValue_InContainer(Main);
}

bool VerifyProxies(ALandscape* Terrain,const TArray<uint16>& Expected)
{
    const auto& Proxies=Terrain->GetLandscapeInfo()->GetSortedStreamingProxies();
    if(Proxies.Num()!=ProxyCount || !Terrain->LandscapeComponents.IsEmpty())return false;
    TSet<FIntPoint> Seen;
    for(const auto& Weak:Proxies)
    {
        ALandscapeStreamingProxy* Proxy=Weak.Get();
        if(!Proxy || !Proxy->GetIsSpatiallyLoaded() || !Proxy->GetExternalPackage() ||
           Proxy->LandscapeComponents.Num()!=ProxySide*ProxySide)return false;
        for(ULandscapeComponent* Component:Proxy->LandscapeComponents)
        {
            if(!Component || Component->GetLandscapeProxy()!=Proxy ||
               Component->GetLandscapeMaterial()!=Terrain->LandscapeMaterial.Get() ||
               !Component->GetHeightmap(false) || Component->ComponentSizeQuads!=Quads)return false;
            const FIntPoint Origin=Component->GetSectionBase();
            if(Origin.X<0 || Origin.Y<0 || Origin.X>Last-Quads || Origin.Y>Last-Quads ||
               Origin.X%Quads || Origin.Y%Quads || Seen.Contains(Origin))return false;
            Seen.Add(Origin);
            // Read the final merged mip, including *both* copies of every
            // shared edge. A single full-extent read can miss a bad seam.
            FLandscapeComponentDataInterface Data(Component,0,false);
            if(!Data.GetRawHeightData())return false;
            for(int32 Y=0;Y<=Quads;++Y)
            for(int32 X=0;X<=Quads;++X)
            {
                if(Data.GetHeight(X,Y)!=Expected[(Origin.Y+Y)*Side+Origin.X+X])
                {
                    UE_LOG(LogTemp,Error,TEXT("Landscape proxy %s height mismatch at (%d,%d)."),
                        *Proxy->GetName(),Origin.X+X,Origin.Y+Y);
                    return false;
                }
            }
        }
    }
    return Seen.Num()==Sections*Sections;
}

FString PackagePath(const FString& Name,const FString& Extension=FString())
{
    return FPaths::ConvertRelativePathToFull(FPackageName::LongPackageNameToFilename(Name,Extension));
}

bool ShippingDestinationFree()
{
    auto& Files=IPlatformFile::GetPlatformPhysical();
    if(FPackageName::DoesPackageExist(ShippingMaterial) || FindPackage(nullptr,ShippingMaterial))return false;
    // A deleted map with old external actors is still an occupied world.
    // Refuse to let World Partition discover stale proxies on initialization.
    for(const FString& Name:ULevel::GetExternalObjectsPaths(ShippingMap))
    {
        if(!Name.StartsWith(TEXT("/Game/")))return false;
        const FString Directory=PackagePath(Name);
        if(!LocalPath(Directory) || Files.DirectoryExists(*Directory))return false;
    }
    return true;
}

bool SaveImportedWorld(UWorld* World,UMaterial* SharedMaterial)
{
    auto& Files=IPlatformFile::GetPlatformPhysical();
    UPackage* Map=World->GetPackage();
    const FString Content=FPaths::ConvertRelativePathToFull(FPaths::ProjectContentDir());
    const FString Scratch=FPaths::ConvertRelativePathToFull(FPaths::ProjectDir()/TEXT("Saved")/
        (TEXT("CountyImport_")+FGuid::NewGuid().ToString(EGuidFormats::Digits)));
    TArray<FPackageSaveInfo> Jobs;
    if(SharedMaterial)
    {
        Jobs.Add({SharedMaterial->GetPackage(),SharedMaterial,{}});
        TSet<UPackage*> External;
        for(UPackage* Package:Map->GetExternalPackages())External.Add(Package);
        if(External.Num()<ProxyCount+1)return false;
        for(UPackage* Package:External)Jobs.Add({Package,nullptr,{}});
        UE_LOG(LogTemp,Display,TEXT("County Landscape: saving %d external packages."),External.Num());
    }
    // Publish the map last. Roll back only files moved by this invocation
    // if another process has won the race to a destination.
    Jobs.Add({Map,World,{}});
    if(!LocalPath(Scratch) || !Files.CreateDirectoryTree(*Scratch))return false;
    TArray<FString> Staged;
    int32 Published=0;
    ON_SCOPE_EXIT
    {
        if(Published!=Jobs.Num())
            for(int32 I=0;I<Published;++I)Files.DeleteFile(*Jobs[I].Filename);
        for(const FString& File:Staged)Files.DeleteFile(*File);
        Files.DeleteDirectory(*Scratch);
    };
    for(FPackageSaveInfo& Job:Jobs)
    {
        const FString Extension=Job.Package==Map?FPackageName::GetMapPackageExtension():FPackageName::GetAssetPackageExtension();
        Job.Filename=PackagePath(Job.Package->GetName(),Extension);
        if(!LocalPath(Job.Filename) || !FPaths::IsUnderDirectory(Job.Filename,Content) ||
           Files.FileExists(*Job.Filename))return false;
        const FString Temp=Scratch/FPaths::GetCleanFilename(Job.Filename);
        Staged.Add(Temp);
        FSavePackageArgs Args;
        Args.TopLevelFlags=Job.Asset ? RF_Public|RF_Standalone : RF_Standalone;
        if(!UPackage::SavePackage(Job.Package,Job.Asset,*Temp,Args) || Files.FileSize(*Temp)<=0)
        {
            UE_LOG(LogTemp,Error,TEXT("Failed to save %s."),*Job.Package->GetName());
            return false;
        }
    }
    for(;Published<Jobs.Num();++Published)
    {
        const FString& To=Jobs[Published].Filename;
        if(!Files.CreateDirectoryTree(*FPaths::GetPath(To)) ||
           !Files.MoveFile(*To,*Staged[Published]))return false;
    }
    return true;
}
}
#endif

UCountyLandscapeImportCommandlet::UCountyLandscapeImportCommandlet()
{
    IsClient=true;IsEditor=true;IsServer=false;LogToConsole=true;
}

int32 UCountyLandscapeImportCommandlet::Main(const FString& Params)
{
#if WITH_EDITOR
    using namespace CountyLandscapeImport;
    auto Fail=[](const TCHAR* Reason)
    {
        UE_LOG(LogTemp,Error,TEXT("County Landscape import failed. %s"),Reason);
        return 1;
    };
    if(!IsRunningCommandlet()||!FApp::CanEverRender())
        return Fail(TEXT("Run the editor commandlet with -AllowCommandletRendering."));
    FString Source;
    if(!FParse::Value(*Params,TEXT("CountySource="),Source,false))
        return Fail(TEXT("Provide -CountySource with the absolute tile folder."));
    Source.ReplaceInline(TEXT("\\"),TEXT("/"));
    Source.RemoveFromEnd(TEXT("/"));
    const bool Shipping=FParse::Param(*Params,TEXT("CountyShipping"));
    const FString Id=FPaths::GetCleanFilename(Source);
    FGuid ExportId;
    if(!LocalPath(Source))return Fail(TEXT("Choose an absolute local folder on a fixed disk."));
    if(!Shipping && (Id.Len()!=39||!Id.StartsWith(TEXT("County_"),ESearchCase::CaseSensitive)||
       !FGuid::ParseExact(*Id.Mid(7),EGuidFormats::Digits,ExportId)))
        return Fail(TEXT("Choose a local County_<32 hex digits> folder on a fixed disk."));
    FTile Tile;
    if(!Tile.Read(Source))return Fail(TEXT("Expected a matching 505 x 505 Terrain.r16 and Terrain.json export."));

    const FString MapName=Shipping ? FString(ShippingMap) : TEXT("/Game/Generated/Landscapes/")+Id;
    const FString Filename=PackagePath(MapName,FPackageName::GetMapPackageExtension());
    auto& Files=IPlatformFile::GetPlatformPhysical();
    if(!LocalPath(Filename)||!FPaths::IsUnderDirectory(Filename,FPaths::ConvertRelativePathToFull(FPaths::ProjectContentDir()))||
       Files.FileExists(*Filename)||FPackageName::DoesPackageExist(MapName)||
       FindPackage(nullptr,*MapName)||(Shipping && !ShippingDestinationFree()))
        return Fail(TEXT("The map destination or its supporting assets already exist or are unavailable."));

    // Set partitioning before world initialization so the engine sets up
    // external actors and the grid-based actor partition subsystem itself.
    UPackage* Package=CreatePackage(*MapName);
    UWorld::InitializationValues Settings;
    Settings.CreateWorldPartition(Shipping).EnableWorldPartitionStreaming(Shipping)
        .ShouldSimulatePhysics(false).CreatePhysicsScene(true).EnableTraceCollision(true)
        .CreateNavigation(false).CreateAISystem(false).AllowAudioPlayback(false);
    UWorld* World=UWorld::CreateWorld(EWorldType::Editor,false,FPackageName::GetShortFName(Package->GetFName()),
        Package,true,ERHIFeatureLevel::Num,&Settings);
    if(!World)return Fail(TEXT("Could not create an isolated editor world."));
    ON_SCOPE_EXIT { World->DestroyWorld(false); };
    World->SetFlags(RF_Public|RF_Standalone);
    World->GetWorldSettings()->DefaultGameMode=Shipping ? ACountyMode::StaticClass() : AGameModeBase::StaticClass();
    if(Shipping && !ConfigurePartition(World))
        return Fail(TEXT("Could not initialize the 2D World Partition runtime grid."));
    const FVector Origin(-Last*.5*Tile.XY,-Last*.5*Tile.XY,Tile.Offset);
    auto* Terrain=World->SpawnActor<ALandscape>(Origin,FRotator::ZeroRotator);
    if(!Terrain)return Fail(TEXT("Could not create ALandscape."));
    Terrain->SetActorLabel(TEXT("County terrain"));
    Terrain->SetActorRelativeScale3D(FVector(Tile.XY,Tile.XY,Tile.Z));
    UMaterial* Material=TerrainMaterial(Terrain,Shipping?CreatePackage(ShippingMaterial):nullptr,Tile);
    Terrain->LandscapeMaterial=Material;
    TMap<FGuid,TArray<uint16>> Heights;
    Heights.Add(FGuid(),MoveTemp(Tile.Data));
    TMap<FGuid,TArray<FLandscapeImportLayerInfo>> Layers;
    Layers.Add(FGuid(),TArray<FLandscapeImportLayerInfo>());
    Terrain->Import(FGuid::NewGuid(),0,0,Last,Last,1,Quads,Heights,TEXT(""),Layers,
        ELandscapeImportAlphamapType::Additive,TArrayView<const FLandscapeLayer>());
    Terrain->ForceLayersFullUpdate();
    if(Shipping)
    {
        auto* Subsystem=World->GetSubsystem<ULandscapeSubsystem>();
        if(!Subsystem || !Terrain->GetLandscapeInfo())return Fail(TEXT("Landscape subsystem is unavailable."));
        Subsystem->ChangeGridSize(Terrain->GetLandscapeInfo(),ProxySide);
        Terrain->ForceLayersFullUpdate();
        if(!VerifyProxies(Terrain,Heights.FindChecked(FGuid())))
            return Fail(TEXT("Invalid streaming proxies or merged landscape heights."));
        UE_LOG(LogTemp,Display,TEXT("COUNTY_WORLD_PARTITION proxies=%d components=%d cellCm=%u rangeCm=%d grid=2D"),
            ProxyCount,Sections*Sections,CellSizeCm,LoadingRangeCm);
    }
    else
    {
        auto* Sun=World->SpawnActor<ADirectionalLight>();
        if(Sun)
        {
            Sun->GetComponent()->SetMobility(EComponentMobility::Movable);
            Sun->SetActorRotation(FRotator(-36.,-42.,0.));
            Sun->GetComponent()->SetIntensity(4.f);
            Sun->GetComponent()->SetAtmosphereSunLight(true);
        }
        World->SpawnActor<ASkyAtmosphere>();
    }
    if(!Verify(Terrain,Heights.FindChecked(FGuid())))return Fail(TEXT("Landscape height readback differs from source."));
    if(!SaveImportedWorld(World,Shipping?Material:nullptr))
        return Fail(TEXT("Could not save the map and all of its supporting packages."));
    UE_LOG(LogTemp,Display,TEXT("COUNTY_LANDSCAPE_SAVED %s 505x505 verified"),*MapName);
    return 0;
#else
    return 1;
#endif
}
