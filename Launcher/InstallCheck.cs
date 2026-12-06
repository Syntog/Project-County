using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ProjectCounty.Launcher
{
    internal static class InstallCheck
    {
        sealed class QuietProgress : IProgress<string>
        {
            public void Report(string value) { }
        }

        public static async Task Run()
        {
            string root = Path.Combine(Path.GetTempPath(), "CountyLauncherCheck-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                CheckArchivePaths(root);
                using (var service = new BuildService(root))
                {
                    GameVersion latest = await service.Latest().ConfigureAwait(false);
                    var previous = new GameVersion("999cd64975e227c000a0a729a795b46f6dcf478a", "Previous Windows build");
                    var progress = new QuietProgress();
                    await service.Install(previous,progress).ConfigureAwait(false);
                    Require(service.InstalledSha() == previous.Sha,"Previous build installation failed.");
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
                    File.WriteAllText(Path.Combine(Path.GetTempPath(),"ProjectCountyLauncher.verify.log"),
                        "Passed GitHub version check, install, update, uninstall, and archive path validation against " + latest.Sha);
                }
            }
            finally { Directory.Delete(root,true); }
        }

        static void CheckArchivePaths(string root)
        {
            string zip = Path.Combine(root,"bad.zip");
            string output = Path.Combine(root,"check");
            Directory.CreateDirectory(output);
            using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("Project-County-main/Play Windows/../outside.txt").Open()))
                    writer.Write("outside");
            }
            bool rejected = false;
            try { BuildService.Extract(zip,output); }
            catch (InvalidDataException) { rejected = true; }
            Require(rejected && !File.Exists(Path.Combine(root,"outside.txt")),"Unsafe ZIP path was accepted.");
        }

        static void Require(bool success,string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }
    }
}
