using UnrealBuildTool;
public class ProjectCountyTarget : TargetRules {
    public ProjectCountyTarget(TargetInfo target) : base(target) {
        Type = TargetType.Game;
        DefaultBuildSettings = BuildSettingsVersion.V6;
        IncludeOrderVersion = EngineIncludeOrderVersion.Unreal5_7;
        ExtraModuleNames.Add("ProjectCounty");
    }
}
