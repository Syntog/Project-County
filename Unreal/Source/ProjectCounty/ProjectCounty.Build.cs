using UnrealBuildTool;
public class ProjectCounty : ModuleRules {
    public ProjectCounty(ReadOnlyTargetRules target) : base(target) {
        PCHUsage=PCHUsageMode.UseExplicitOrSharedPCHs;
        bUseUnity=false;
        PublicDependencyModuleNames.AddRange(new[]{"Core","CoreUObject","Engine","InputCore","ApplicationCore","Json","Slate","SlateCore","ProceduralMeshComponent","RHI","RenderCore"});
        PrivateDependencyModuleNames.AddRange(new[]{"ImageCore","Landscape","EngineSettings","Projects",
            "WorldBLDRuntime","MeshDescription","StaticMeshDescription","GeometryFramework","GeometryCore"});
        if(target.Platform==UnrealTargetPlatform.Win64)PublicSystemLibraries.Add("Gdi32.lib");
        if(target.bBuildEditor)PrivateDependencyModuleNames.AddRange(new[]{"UnrealEd","AssetRegistry","Foliage"});
    }
}
