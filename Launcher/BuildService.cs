using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ProjectCounty.Launcher
{
    internal sealed class GameVersion
    {
        public string Sha { get; private set; }
        public string Notes { get; private set; }
        public string ReleasedAt { get; private set; }
        public string ShortSha { get { return Sha.Substring(0, 7); } }

        public GameVersion(string sha, string notes, string releasedAt = null)
        {
            if (!IsValidSha(sha)) throw new InvalidDataException("GitHub did not provide a valid build version.");
            Sha = sha;
            Notes = string.IsNullOrWhiteSpace(notes) ? "Project County Windows build" : notes.Trim();
            ReleasedAt = releasedAt;
        }

        public static bool IsValidSha(string sha)
        {
            return sha != null && Regex.IsMatch(sha, @"\A[0-9a-f]{40}\z");
        }
    }

    internal sealed partial class BuildService : IDisposable
    {
        const string GameExe = "ProjectCounty.exe";
        const string ReleaseFile = "project-county-release.json";
        const string Api = "https://api.github.com/repos/Syntog/Project-County/";
        const string LatestUrl = Api + "commits?sha=main&path=Play%20Windows&per_page=1";
        static readonly string[] Required = {
            GameExe, "UnityPlayer.dll", "MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll",
            "ProjectCounty_Data/Managed/Assembly-CSharp.dll", "ProjectCounty_Data/globalgamemanagers"
        };
        static readonly string[] UnrealRequired = {
            "MilCaminos.exe", "UnrealPlayer/package.json", "UnrealPlayer/player-0001.part"
        };

        sealed class PackageIndex
        {
            public int format { get; set; }
            public long bytes { get; set; }
            public PackagePart[] parts { get; set; }
        }
        sealed class PackagePart
        {
            public string name { get; set; }
            public long bytes { get; set; }
        }

        readonly HttpClient http;
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        readonly string root, versions, current;

        public BuildService(string store, HttpMessageHandler handler = null)
        {
            root = Path.GetFullPath(store);
            versions = Path.Combine(root, "Versions");
            current = Path.Combine(root, "current.txt");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            http = new HttpClient(handler ?? new HttpClientHandler()) {
                Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = json.MaxJsonLength
            };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ProjectCountyLauncher/1.1");
        }

        public static string DefaultStore
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Project County", "Launcher"); }
        }

        public string InstalledSha()
        {
            string sha = CurrentSha();
            return sha != null && IsPlayable(Path.Combine(versions, sha)) ? sha : null;
        }

        // A partial install can still supply good files even if it cannot be played.
        string CurrentSha()
        {
            EnsureRegular(root);
            EnsureRegular(versions);
            EnsureRegular(current);
            if (!File.Exists(current)) return null;
            string sha = File.ReadAllText(current).Trim();
            if (!GameVersion.IsValidSha(sha)) return null;
            EnsureRegular(Path.Combine(versions, sha));
            return sha;
        }

        static bool HasUnityFiles(string folder)
        {
            return Required.All(file => File.Exists(Path.Combine(folder, file)));
        }

        // Check every numbered part before activation. The bootstrap verifies the
        // embedded manifest, archive digest and extracted files before launch.
        static bool HasUnrealFiles(string folder)
        {
            if (!UnrealRequired.All(file => File.Exists(Path.Combine(folder,file)))) return false;
            try
            {
                string payload = Path.Combine(folder,"UnrealPlayer");
                string index = Path.Combine(payload,"package.json");
                if (new FileInfo(index).Length > 1024 * 1024) return false;
                PackageIndex info = new JavaScriptSerializer().Deserialize<PackageIndex>(File.ReadAllText(index));
                if (info == null || info.format != 1 || info.parts == null || info.parts.Length < 1 ||
                    info.parts.Length > 9999 || info.bytes <= 0 || info.bytes > BuildLimit) return false;
                long total = 0;
                for (int i = 0; i < info.parts.Length; i++)
                {
                    PackagePart part = info.parts[i];
                    string name = "player-" + (i + 1).ToString("D4",System.Globalization.CultureInfo.InvariantCulture) + ".part";
                    if (part == null || part.name != name || part.bytes < 1 || part.bytes > info.bytes - total ||
                        new FileInfo(Path.Combine(payload,name)).Length != part.bytes) return false;
                    total += part.bytes;
                }
                return total == info.bytes;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        static bool IsPlayable(string folder)
        {
            return HasUnityFiles(folder) || HasUnrealFiles(folder);
        }

        static bool IsComplete(string folder)
        {
            bool unreal = File.Exists(Path.Combine(folder,"MilCaminos.exe")) || Directory.Exists(Path.Combine(folder,"UnrealPlayer"));
            bool classic = File.Exists(Path.Combine(folder,GameExe)) || Directory.Exists(Path.Combine(folder,"ProjectCounty_Data"));
            return (unreal || classic) && (!unreal || HasUnrealFiles(folder)) && (!classic || HasUnityFiles(folder));
        }

        public async Task<GameVersion> Latest()
        {
            string payload = await http.GetStringAsync(LatestUrl).ConfigureAwait(false);
            object[] results = json.DeserializeObject(payload) as object[];
            if (results == null || results.Length == 0) throw new InvalidDataException("GitHub has no Windows build.");
            var row = (Dictionary<string, object>)results[0];
            var commit = (Dictionary<string, object>)row["commit"];
            object value, date;
            var committer = commit.TryGetValue("committer", out value) ? value as Dictionary<string, object> : null;
            return new GameVersion(row["sha"] as string, commit["message"] as string,
                committer != null && committer.TryGetValue("date", out date) ? date as string : null);
        }

        public bool IsPlaying()
        {
            // The Unreal bootstrap waits for its Shipping process, which runs
            // from a versioned local cache outside the launcher installation.
            foreach (Process process in Process.GetProcessesByName("ProjectCounty").Concat(Process.GetProcessesByName("MilCaminos")))
            {
                using (process)
                {
                    try
                    {
                        if (process.MainModule.FileName.StartsWith(versions + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    catch (System.ComponentModel.Win32Exception) { return true; }
                    catch (InvalidOperationException) { }
                }
            }
            return false;
        }

        public bool HasUnreal(string sha)
        {
            return GameVersion.IsValidSha(sha) && HasUnrealFiles(Path.Combine(versions,sha));
        }

        public bool HasClassic(string sha)
        {
            return GameVersion.IsValidSha(sha) && HasUnityFiles(Path.Combine(versions,sha));
        }

        public void Play(bool classic = false)
        {
            string sha = InstalledSha();
            if (sha == null) throw new InvalidOperationException("Install Project County first.");
            if (classic && !HasClassic(sha)) throw new InvalidOperationException("Unity Classic is unavailable for this build.");
            string folder = Path.Combine(versions, sha);
            string executable = Path.Combine(folder, !classic && HasUnreal(sha) ? "MilCaminos.exe" : GameExe);
            EnsureRegular(executable);
            Process.Start(new ProcessStartInfo(executable) {
                UseShellExecute = false, WorkingDirectory = folder
            });
        }

        public async Task Install(GameVersion version, IProgress<string> progress)
        {
            if (IsPlaying()) throw new InvalidOperationException("Close Project County before updating.");
            PrepareStore();
            string previous = CurrentSha();
            string target = Path.Combine(versions, version.Sha);
            EnsureRegular(target);
            if (previous == version.Sha && IsComplete(target))
            {
                WriteReleaseInfo(target,version);
                return;
            }
            string stage = Path.Combine(root, "stage-" + Guid.NewGuid().ToString("N"));
            string payload = Path.Combine(stage, "game");
            Directory.CreateDirectory(payload);
            try
            {
                string source = previous == null ? null : Path.Combine(versions, previous);
                await StageFiles(version, source, payload, progress).ConfigureAwait(false);
                if (!IsComplete(payload)) throw new InvalidDataException("The downloaded Windows build is incomplete.");
                progress.Report("Finishing the installation…");
                WriteReleaseInfo(payload,version);
                if (IsPlaying()) throw new InvalidOperationException("Close Project County before updating.");
                if (Directory.Exists(target)) DeleteManagedFolder(target);
                Directory.Move(payload, target);
                Activate(version.Sha);
            }
            finally
            {
                try { DeleteManagedFolder(stage); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        public void RememberInstalledRelease(GameVersion version)
        {
            if (InstalledSha() != version.Sha) return;
            WriteReleaseInfo(Path.Combine(versions,version.Sha),version);
        }

        void WriteReleaseInfo(string folder,GameVersion version)
        {
            string file = Path.Combine(folder,ReleaseFile);
            EnsureRegular(folder);
            EnsureRegular(file);
            string title = version.Notes.Split('\r','\n')[0].Trim();
            if (title.Length > 220) title = title.Substring(0,220);
            string content = json.Serialize(new { id = version.Sha, title = title, releasedAt = version.ReleasedAt });
            if (File.Exists(file) && new FileInfo(file).Length < 8192 && File.ReadAllText(file) == content) return;
            string temporary = Path.Combine(folder,"release-"+Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                File.WriteAllText(temporary,content);
                if (File.Exists(file)) File.Replace(temporary,file,null);
                else File.Move(temporary,file);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        void PrepareStore()
        {
            EnsureRegular(root);
            EnsureRegular(versions);
            Directory.CreateDirectory(versions);
        }

        void Activate(string sha)
        {
            EnsureRegular(current);
            string next = Path.Combine(root, "current-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(next, sha);
                if (File.Exists(current)) File.Replace(next, current, null);
                else File.Move(next, current);
            }
            finally { if (File.Exists(next)) File.Delete(next); }
            foreach (string folder in Directory.GetDirectories(versions))
            {
                string version = Path.GetFileName(folder);
                if (!GameVersion.IsValidSha(version) || version == sha) continue;
                try { DeleteManagedFolder(folder); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        public void Uninstall()
        {
            if (IsPlaying()) throw new InvalidOperationException("Close Project County before uninstalling.");
            EnsureRegular(root);
            EnsureRegular(current);
            EnsureRegular(versions);
            if (Directory.Exists(versions))
            {
                foreach (string folder in Directory.GetDirectories(versions))
                    if (GameVersion.IsValidSha(Path.GetFileName(folder))) DeleteManagedFolder(folder);
            }
            if (File.Exists(current)) File.Delete(current);
        }

        static void EnsureRegular(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("The launcher’s install location contains a linked path.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        static void CheckTree(string folder)
        {
            EnsureRegular(folder);
            foreach (string child in Directory.GetDirectories(folder)) CheckTree(child);
        }

        void DeleteManagedFolder(string folder)
        {
            string full = Path.GetFullPath(folder);
            string parent = Path.GetDirectoryName(full);
            string name = Path.GetFileName(full);
            bool version = string.Equals(parent, versions, StringComparison.OrdinalIgnoreCase) && GameVersion.IsValidSha(name);
            bool staging = string.Equals(parent, root, StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(name, @"\Astage-[0-9a-f]{32}\z");
            if (!version && !staging) throw new IOException("Refusing to remove an unmanaged folder.");
            EnsureRegular(root);
            EnsureRegular(versions);
            if (!Directory.Exists(full)) return;
            CheckTree(full);
            Directory.Delete(full, true);
        }

        public void Dispose() { http.Dispose(); }
    }
}
