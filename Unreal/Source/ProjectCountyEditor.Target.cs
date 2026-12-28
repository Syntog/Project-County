using UnrealBuildTool;
public class ProjectCountyEditorTarget : TargetRules {
    public ProjectCountyEditorTarget(TargetInfo target) : base(target) {
        Type = TargetType.Editor;
        DefaultBuildSettings = BuildSettingsVersion.V8;
        IncludeOrderVersion = EngineIncludeOrderVersion.Unreal5_9;
        ExtraModuleNames.Add("ProjectCounty");
    }
}
