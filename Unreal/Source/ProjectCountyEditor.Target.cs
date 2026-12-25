using UnrealBuildTool;
public class ProjectCountyEditorTarget : TargetRules {
    public ProjectCountyEditorTarget(TargetInfo target) : base(target) {
        Type = TargetType.Editor;
        DefaultBuildSettings = BuildSettingsVersion.V6;
        IncludeOrderVersion = EngineIncludeOrderVersion.Unreal5_7;
        ExtraModuleNames.Add("ProjectCounty");
    }
}
