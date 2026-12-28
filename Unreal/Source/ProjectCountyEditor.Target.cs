using UnrealBuildTool;
public class ProjectCountyEditorTarget : TargetRules {
    public ProjectCountyEditorTarget(TargetInfo target) : base(target) {
        Type = TargetType.Editor;
        DefaultBuildSettings = BuildSettingsVersion.V8;
        IncludeOrderVersion = EngineIncludeOrderVersion.Unreal5_9;
        // Isolate Windows macros between the launcher editor's translation units.
        DisableUnityBuildForModules = new[] { "WorldBLDEditor" };
        ExtraModuleNames.Add("ProjectCounty");
    }
}
