#include "Surface.h"
#if WITH_EDITOR
#include "Materials/Material.h"
#include "Materials/MaterialExpressionVertexColor.h"
#include "Materials/MaterialExpressionMultiply.h"
#include "Materials/MaterialExpressionTextureSampleParameter2D.h"
#include "Engine/Texture2D.h"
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
    const bool Roads=FParse::Param(*Params,TEXT("RoadSurface"));
    const FString Name=Roads?TEXT("CountyPavement"):TEXT("CountySurface");
    UPackage* Pkg=CreatePackage(*(TEXT("/Game/")+Name));
    auto* Mat=NewObject<UMaterial>(Pkg,FName(*Name),RF_Public|RF_Standalone);
    Mat->TwoSided=true;
    auto* VertexColor=NewObject<UMaterialExpressionVertexColor>(Mat);
    Mat->GetExpressionCollection().AddExpression(VertexColor);
    if(Roads)
    {
        // Aggregate and polished wheel paths share a packed albedo/roughness
        // texture. The per-vertex tint is independent of the shared grain.
        auto* Albedo=NewObject<UMaterialExpressionTextureSampleParameter2D>(Mat);
        auto* Bump=NewObject<UMaterialExpressionTextureSampleParameter2D>(Mat);
        Albedo->Texture=LoadObject<UTexture2D>(nullptr,TEXT("/Engine/EngineResources/WhiteSquareTexture.WhiteSquareTexture"));
        Bump->Texture=LoadObject<UTexture2D>(nullptr,TEXT("/Engine/EngineMaterials/DefaultNormal.DefaultNormal"));
        if(!Albedo->Texture || !Bump->Texture)return 2;
        Albedo->ParameterName=TEXT("BaseColorTexture");
        Bump->ParameterName=TEXT("NormalTexture");
        Albedo->AutoSetSampleType();
        Bump->AutoSetSampleType();
        auto* Tint=NewObject<UMaterialExpressionMultiply>(Mat);
        Tint->A.Connect(0,Albedo);
        Tint->B.Connect(0,VertexColor);
        for(UMaterialExpression* Node:TArray<UMaterialExpression*>{Albedo,Bump,Tint})
            Mat->GetExpressionCollection().AddExpression(Node);
        Albedo->MaterialExpressionEditorX=-700;
        VertexColor->MaterialExpressionEditorX=-680;VertexColor->MaterialExpressionEditorY=-210;
        Bump->MaterialExpressionEditorX=-480;Bump->MaterialExpressionEditorY=350;
        Tint->MaterialExpressionEditorX=-270;
        auto* Data=Mat->GetEditorOnlyData();
        Data->BaseColor.Connect(0,Tint);
        Data->Roughness.Connect(4,Albedo);
        Data->Normal.Connect(0,Bump);
    }
    else Mat->GetEditorOnlyData()->BaseColor.Connect(0,VertexColor);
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
