using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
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

    internal sealed class BuildService : IDisposable
    {
        const string GameExe = "ProjectCounty.exe";
        const string ReleaseFile = "project-county-release.json";
        const long ArchiveLimit = 512L * 1024 * 1024;
        const long UnpackedLimit = 1024L * 1024 * 1024;
        const string LatestUrl = "https://api.github.com/repos/Syntog/Project-County/commits?sha=main&path=Play%20Windows&per_page=1";
        static readonly string[] Required = {
            GameExe, "UnityPlayer.dll", "MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll",
            "ProjectCounty_Data/Managed/Assembly-CSharp.dll", "ProjectCounty_Data/globalgamemanagers"
        };

        readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        readonly string root, versions, current;

        public BuildService(string store)
        {
            root = Path.GetFullPath(store);
            versions = Path.Combine(root, "Versions");
            current = Path.Combine(root, "current.txt");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ProjectCountyLauncher/1.0");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        }

        public static string DefaultStore
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Project County", "Launcher"); }
        }

        public string InstalledSha()
        {
            EnsureRegular(root);
            EnsureRegular(versions);
            EnsureRegular(current);
            if (!File.Exists(current)) return null;
            string sha = File.ReadAllText(current).Trim();
            if (!GameVersion.IsValidSha(sha)) return null;
            string folder = Path.Combine(versions, sha);
            EnsureRegular(folder);
            return IsPlayable(folder) ? sha : null;
        }

        static bool IsPlayable(string folder)
        {
            return Required.All(file => File.Exists(Path.Combine(folder, file)));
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
            foreach (Process process in Process.GetProcessesByName("ProjectCounty"))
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

        public void Play()
        {
            string sha = InstalledSha();
            if (sha == null) throw new InvalidOperationException("Install Project County first.");
            string folder = Path.Combine(versions, sha);
            string executable = Path.Combine(folder, GameExe);
            EnsureRegular(executable);
            Process.Start(new ProcessStartInfo(executable) {
                UseShellExecute = false, WorkingDirectory = folder
            });
        }

        public async Task Install(GameVersion version, IProgress<string> progress)
        {
            if (IsPlaying()) throw new InvalidOperationException("Close Project County before updating.");
            PrepareStore();
            string target = Path.Combine(versions, version.Sha);
            EnsureRegular(target);
            if (IsPlayable(target))
            {
                WriteReleaseInfo(target,version);
                Activate(version.Sha);
                return;
            }
            string stage = Path.Combine(root, "stage-" + Guid.NewGuid().ToString("N"));
            string archive = Path.Combine(stage, "download.zip");
            string payload = Path.Combine(stage, "game");
            Directory.CreateDirectory(payload);
            try
            {
                await Download(version, archive, progress).ConfigureAwait(false);
                progress.Report("Installing the Windows build…");
                await Task.Run(() => Extract(archive, payload)).ConfigureAwait(false);
                if (!IsPlayable(payload)) throw new InvalidDataException("The downloaded build is missing required Unity files.");
                WriteReleaseInfo(payload,version);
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

        async Task Download(GameVersion version, string archive, IProgress<string> progress)
        {
            string url = "https://codeload.github.com/Syntog/Project-County/zip/" + version.Sha;
            using (var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5)))
            using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                long? size = response.Content.Headers.ContentLength;
                if (size > ArchiveLimit) throw new InvalidDataException("The GitHub download exceeds the build size limit.");
                using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var output = File.Create(archive))
                {
                    var buffer = new byte[65536];
                    long total = 0;
                    var report = Stopwatch.StartNew();
                    progress.Report("Downloading build " + version.ShortSha + "…");
                    for (int count; (count = await input.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(false)) > 0;)
                    {
                        total += count;
                        if (total > ArchiveLimit) throw new InvalidDataException("The GitHub download exceeds the build size limit.");
                        await output.WriteAsync(buffer, 0, count, timeout.Token).ConfigureAwait(false);
                        if (report.ElapsedMilliseconds < 180) continue;
                        progress.Report(size > 0 ? "Downloading… " + Math.Min(100, (100 * total / size.Value)) + "%" :
                            "Downloading… " + (total / 1048576d).ToString("0.0") + " MB");
                        report.Restart();
                    }
                }
            }
        }

        internal static void Extract(string archive, string payload)
        {
            string outputRoot = Path.GetFullPath(payload) + Path.DirectorySeparatorChar;
            long bytes = 0;
            int count = 0;
            using (ZipArchive zip = ZipFile.OpenRead(archive))
            {
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    string name = entry.FullName;
                    int separator = name.IndexOf('/');
                    if (separator < 0 || !name.Substring(separator + 1).StartsWith("Play Windows/", StringComparison.Ordinal)) continue;
                    string relative = name.Substring(separator + 1 + "Play Windows/".Length);
                    if (relative.Length == 0 || relative.EndsWith("/", StringComparison.Ordinal)) continue;
                    if (relative.Contains("\\") || relative.Split('/').Any(part =>
                        part.Length == 0 || part == "." || part == ".." || part.EndsWith(" ", StringComparison.Ordinal) ||
                        part.EndsWith(".", StringComparison.Ordinal) || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                        throw new InvalidDataException("The ZIP contains an invalid game file path.");
                    if (++count > 20000 || (bytes += entry.Length) > UnpackedLimit)
                        throw new InvalidDataException("The extracted build exceeds the size limit.");
                    string path = Path.GetFullPath(Path.Combine(payload, relative.Replace('/', Path.DirectorySeparatorChar)));
                    if (!path.StartsWith(outputRoot, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The ZIP contains a path outside the game folder.");
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    entry.ExtractToFile(path, false);
                }
            }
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
