using System;
using System.IO;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ProjectCounty.Launcher
{
    internal static class InstallCheck
    {
        sealed class VerifyProgress : IProgress<string>
        {
            public readonly string Log = Path.Combine(Path.GetTempPath(), "ProjectCountyLauncher.verify.log");
            public void Report(string value) { File.AppendAllText(Log, value + Environment.NewLine); }
        }

        public static async Task Run()
        {
            string root = Path.Combine(Path.GetTempPath(), "pc-" + Path.GetRandomFileName());
            Directory.CreateDirectory(root);
            try
            {
                var progress = new VerifyProgress();
                File.WriteAllText(progress.Log, "");
                using (var service = new BuildService(root))
                {
                    GameVersion latest = await service.Latest().ConfigureAwait(false);
                    var previous = new GameVersion("bdc1992ef5bdeb4ae403fe528265eab5e874df6a", "Previous Windows build");
                    progress.Report("Installing " + previous.Sha);
                    await service.Install(previous,progress).ConfigureAwait(false);
                    Require(service.InstalledSha() == previous.Sha,"Previous build installation failed.");
                    progress.Report("Updating to " + latest.Sha);
                    await service.Install(latest,progress).ConfigureAwait(false);
                    Require(service.InstalledSha() == latest.Sha,"Update did not activate the latest build.");
                    string releasePath = Path.Combine(root,"Versions",latest.Sha,"project-county-release.json");
                    var release = new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(releasePath));
                    Require(release["id"] == latest.Sha && latest.Notes.StartsWith(release["title"],StringComparison.Ordinal) &&
                        release["releasedAt"] == latest.ReleasedAt,"The installed build lost its screenshot release metadata.");
                    if (latest.Sha != previous.Sha)
                        Require(!Directory.Exists(Path.Combine(root,"Versions",previous.Sha)),"Update left the previous build.");
                    File.WriteAllText(Path.Combine(root,"keep.txt"),"Unrelated local file");
                    service.Uninstall();
                    Require(service.InstalledSha() == null,"Uninstall left an active executable.");
                    Require(File.Exists(Path.Combine(root,"keep.txt")),"Uninstall removed an unrelated local file.");
                    progress.Report("Passed GitHub version check, install, update, and uninstall against " + latest.Sha);
                }
            }
            finally { Directory.Delete(root,true); }
        }

        static void Require(bool success,string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }
    }
}
