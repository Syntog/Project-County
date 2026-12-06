using System;
using UnityEditor;
using UnityEditor.Build.Reporting;

public static class CaptureSmokeBuild
{
    [MenuItem("Project County/Build Screenshot Test Player")]
    public static void Build()
    {
        var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{
            scenes=new[]{"Assets/Scenes/CedarCoast.unity"},
            locationPathName="Build/CaptureSmoke/ProjectCounty.exe",
            target=BuildTarget.StandaloneWindows64,
            extraScriptingDefines=new[]{"COUNTY_CAPTURE_SMOKE"}
        });
        if(report.summary.result!=BuildResult.Succeeded)throw new Exception(report.summary.result.ToString());
    }
}
