using UnrealBuildTool;
public class ProjectCounty : ModuleRules {
    public ProjectCounty(ReadOnlyTargetRules target) : base(target) {
        PCHUsage=PCHUsageMode.UseExplicitOrSharedPCHs;
        bUseUnity=false;
        PublicDependencyModuleNames.AddRange(new[]{"Core","CoreUObject","Engine","InputCore","ApplicationCore","Json","Slate","SlateCore","ProceduralMeshComponent","RHI","RenderCore"});
        PrivateDependencyModuleNames.AddRange(new[]{"ImageCore","Landscape"});
        if(target.Platform==UnrealTargetPlatform.Win64)PublicSystemLibraries.Add("Gdi32.lib");
        if(target.bBuildEditor)PrivateDependencyModuleNames.AddRange(new[]{"UnrealEd","AssetRegistry","Foliage"});
        // Prebuilt UE 5.7 game modules reference STL helpers newer than the
        // installed VS 2022 14.38 import library. Use the installed x64 CRT
        // library for the game link without changing the engine compiler.
        if(target.Platform==UnrealTargetPlatform.Win64 && target.Type==TargetType.Game){
            var crt=@"C:\Program Files\Microsoft Visual Studio\18\Community\VC\Tools\MSVC\14.51.36231\lib\x64\msvcprt.lib";
            if(System.IO.File.Exists(crt))PublicAdditionalLibraries.Add(crt);
        }
    }
}
