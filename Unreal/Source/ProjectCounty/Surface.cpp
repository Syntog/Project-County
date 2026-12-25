#include "Surface.h"
#if WITH_EDITOR
#include "Materials/Material.h"
#include "Materials/MaterialExpressionVertexColor.h"
#include "AssetRegistry/AssetRegistryModule.h"
#include "UObject/SavePackage.h"
#include "Misc/PackageName.h"
#endif
UCountySurfaceCommandlet::UCountySurfaceCommandlet()
{
    IsClient=true; IsEditor=true; IsServer=false; LogToConsole=true;
}

int32 UCountySurfaceCommandlet::Main(const FString& Params)
{
#if WITH_EDITOR
    UPackage* Pkg=CreatePackage(TEXT("/Game/CountySurface"));
    auto* Mat=NewObject<UMaterial>(Pkg,TEXT("CountySurface"),RF_Public|RF_Standalone);
    Mat->TwoSided=true;
    auto* VertexColor=NewObject<UMaterialExpressionVertexColor>(Mat);
    Mat->GetExpressionCollection().AddExpression(VertexColor);
    Mat->GetEditorOnlyData()->BaseColor.Connect(0,VertexColor);
    Mat->PostEditChange();
    FAssetRegistryModule::AssetCreated(Mat);
    const FString Path=FPackageName::LongPackageNameToFilename(Pkg->GetName(),FPackageName::GetAssetPackageExtension());
    IFileManager::Get().MakeDirectory(*FPaths::GetPath(Path),true);
    FSavePackageArgs Args; Args.TopLevelFlags=RF_Public|RF_Standalone;
    if (!UPackage::SavePackage(Pkg,Mat,*Path,Args)) return 1;
    UE_LOG(LogTemp,Display,TEXT("COUNTY_MATERIAL_SAVED"));
    return 0;
#else
    return 1;
#endif
}
