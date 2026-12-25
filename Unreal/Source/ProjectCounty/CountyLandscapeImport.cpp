#include "CountyLandscapeImport.h"

#if WITH_EDITOR
#include "Components/DirectionalLightComponent.h"
#include "Components/SkyAtmosphereComponent.h"
#include "Dom/JsonObject.h"
#include "Engine/DirectionalLight.h"
#include "Engine/World.h"
#include "GameFramework/GameModeBase.h"
#include "GameFramework/WorldSettings.h"
#include "HAL/PlatformFile.h"
#include "Landscape.h"
#include "LandscapeEdit.h"
#include "LandscapeEditLayer.h"
#include "LandscapeInfo.h"
#include "Materials/Material.h"
#include "Materials/MaterialExpressionComponentMask.h"
#include "Materials/MaterialExpressionConstant3Vector.h"
#include "Materials/MaterialExpressionLinearInterpolate.h"
#include "Materials/MaterialExpressionPixelNormalWS.h"
#include "Materials/MaterialExpressionPower.h"
#include "Misc/App.h"
#include "Misc/FileHelper.h"
#include "Misc/PackageName.h"
#include "Misc/ScopeExit.h"
#include "Serialization/JsonSerializer.h"
#include "UObject/SavePackage.h"
#if PLATFORM_WINDOWS
#include "Windows/WindowsHWrapper.h"
#endif

namespace CountyLandscapeImport
{
constexpr int32 Sections=8, Quads=63, Last=Sections*Quads, Side=Last+1;
constexpr int32 Samples=Side*Side;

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

// A self-contained slope visualization. No external materials, texture files
// or absolute paths from the workstation are stored in the generated level.
UMaterial* InspectionMaterial(ALandscape* Terrain)
{
    auto* Mat=NewObject<UMaterial>(Terrain,TEXT("CountySlope"),RF_Transactional);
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
    const FString Id=FPaths::GetCleanFilename(Source);
    FGuid ExportId;
    if(!LocalPath(Source)||Id.Len()!=39||!Id.StartsWith(TEXT("County_"),ESearchCase::CaseSensitive)||
       !FGuid::ParseExact(*Id.Mid(7),EGuidFormats::Digits,ExportId))
        return Fail(TEXT("Choose a local County_<32 hex digits> folder on a fixed disk."));
    FTile Tile;
    if(!Tile.Read(Source))return Fail(TEXT("Expected a matching 505 x 505 Terrain.r16 and Terrain.json export."));

    const FString MapName=TEXT("/Game/Generated/Landscapes/")+Id;
    const FString Filename=FPaths::ConvertRelativePathToFull(
        FPackageName::LongPackageNameToFilename(MapName,FPackageName::GetMapPackageExtension()));
    const FString Folder=FPaths::GetPath(Filename);
    auto& Files=IPlatformFile::GetPlatformPhysical();
    if(!LocalPath(Filename)||!FPaths::IsUnderDirectory(Filename,FPaths::ConvertRelativePathToFull(FPaths::ProjectContentDir()))||
       !Files.CreateDirectoryTree(*Folder)||Files.FileExists(*Filename)||FPackageName::DoesPackageExist(MapName)||
       FindPackage(nullptr,*MapName))
        return Fail(TEXT("The destination already exists or is unavailable. Export a new tile."));

    // Never load, rename or save the startup level. This world and its embedded
    // landscape data live in one new map package with no external actors.
    UPackage* Package=CreatePackage(*MapName);
    UWorld* World=UWorld::CreateWorld(EWorldType::Editor,false,FName(*Id),Package);
    if(!World)return Fail(TEXT("Could not create an isolated editor world."));
    ON_SCOPE_EXIT { World->DestroyWorld(false); };
    World->SetFlags(RF_Public|RF_Standalone);
    World->GetWorldSettings()->DefaultGameMode=AGameModeBase::StaticClass();
    const FVector Origin(-Last*.5*Tile.XY,-Last*.5*Tile.XY,Tile.Offset);
    auto* Terrain=World->SpawnActor<ALandscape>(Origin,FRotator::ZeroRotator);
    if(!Terrain)return Fail(TEXT("Could not create ALandscape."));
    Terrain->SetActorLabel(TEXT("County terrain"));
    Terrain->SetActorRelativeScale3D(FVector(Tile.XY,Tile.XY,Tile.Z));
    Terrain->LandscapeMaterial=InspectionMaterial(Terrain);
    TMap<FGuid,TArray<uint16>> Heights;
    Heights.Add(FGuid(),MoveTemp(Tile.Data));
    TMap<FGuid,TArray<FLandscapeImportLayerInfo>> Layers;
    Layers.Add(FGuid(),TArray<FLandscapeImportLayerInfo>());
    Terrain->Import(FGuid::NewGuid(),0,0,Last,Last,1,Quads,Heights,TEXT(""),Layers,
        ELandscapeImportAlphamapType::Additive,TArrayView<const FLandscapeLayer>());
    Terrain->ForceLayersFullUpdate();
    if(!Verify(Terrain,Heights.FindChecked(FGuid())))return Fail(TEXT("Landscape height readback differs from source."));

    auto* Sun=World->SpawnActor<ADirectionalLight>();
    if(Sun)
    {
        Sun->GetComponent()->SetMobility(EComponentMobility::Movable);
        Sun->SetActorRotation(FRotator(-36.,-42.,0.));
        Sun->GetComponent()->SetIntensity(4.f);
        Sun->GetComponent()->SetAtmosphereSunLight(true);
    }
    World->SpawnActor<ASkyAtmosphere>();
    // Physical MoveFile refuses to replace an existing destination even if a
    // concurrent import of the same tile finishes first.
    const FString Staging=Folder/(TEXT("Import_")+FGuid::NewGuid().ToString(EGuidFormats::Digits)+TEXT(".umap"));
    FSavePackageArgs Args;
    Args.TopLevelFlags=RF_Public|RF_Standalone;
    if(!UPackage::SavePackage(Package,World,*Staging,Args)||Files.FileSize(*Staging)<=0 ||
       !Files.MoveFile(*Filename,*Staging))
    {
        Files.DeleteFile(*Staging);
        return Fail(TEXT("Could not publish the new map locally. Check the destination folder and save log."));
    }
    UE_LOG(LogTemp,Display,TEXT("COUNTY_LANDSCAPE_SAVED %s 505x505 verified"),*MapName);
    return 0;
#else
    return 1;
#endif
}
