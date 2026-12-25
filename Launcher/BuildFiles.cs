using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ProjectCounty.Launcher
{
    internal sealed partial class BuildService
    {
        const long BuildLimit = 1024L * 1024 * 1024;
        const string Raw = "https://raw.githubusercontent.com/Syntog/Project-County/";

        // GitHub's Trees API identifies each file by content, even across skipped builds.
        sealed class GitTree
        {
            public string Sha { get; set; }
            public bool? Truncated { get; set; }
            public Entry[] Tree { get; set; }
        }

        sealed class Entry
        {
            public string Path { get; set; }
            public string Type { get; set; }
            public string Mode { get; set; }
            public string Sha { get; set; }
            public long? Size { get; set; }
        }

        async Task<Entry[]> ReadTree(string sha, bool recursive)
        {
            string url = Api + "git/trees/" + sha + (recursive ? "?recursive=1" : "");
            var result = json.Deserialize<GitTree>(await http.GetStringAsync(url).ConfigureAwait(false));
            if (result == null || result.Truncated != false || result.Tree == null || result.Tree.Any(e => e == null))
                throw new InvalidDataException("GitHub returned an incomplete file list.");
            // The root lookup uses a commit ID. The subtree lookup uses its exact tree ID.
            if (recursive && result.Sha != sha)
                throw new InvalidDataException("GitHub returned the wrong Windows file list.");
            return result.Tree;
        }

        async Task<List<Entry>> WindowsFiles(GameVersion version)
        {
            var rootEntries = await ReadTree(version.Sha, false).ConfigureAwait(false);
            var windows = rootEntries.SingleOrDefault(e => e.Path == "Play Windows" && e.Type == "tree");
            if (windows == null || !GameVersion.IsValidSha(windows.Sha))
                throw new InvalidDataException("GitHub has no Windows package for this build.");

            var entries = await ReadTree(windows.Sha, true).ConfigureAwait(false);
            var files = new List<Entry>();
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long bytes = 0;
            foreach (Entry entry in entries)
            {
                string path = entry.Path;
                if (string.IsNullOrEmpty(path) || path.Contains("\\") || path.Split('/').Any(InvalidPart) ||
                    string.Equals(path, ReleaseFile, StringComparison.OrdinalIgnoreCase) || !paths.Add(path))
                    throw new InvalidDataException("The build contains an unsafe or duplicate path.");
                if (entry.Type == "tree" && entry.Mode == "040000") continue;
                if (entry.Type != "blob" || (entry.Mode != "100644" && entry.Mode != "100755") ||
                    !GameVersion.IsValidSha(entry.Sha) || !entry.Size.HasValue || entry.Size.Value < 0)
                    throw new InvalidDataException("The build contains an invalid file entry.");
                if (files.Count >= 20000 || entry.Size.Value > BuildLimit - bytes)
                    throw new InvalidDataException("The Windows build exceeds the size limit.");
                bytes += entry.Size.Value;
                files.Add(entry);
            }
            if (!Required.All(path => files.Any(e => e.Path == path)) &&
                !UnrealRequired.All(path => files.Any(e => e.Path == path)))
                throw new InvalidDataException("The Windows package is missing required player files.");
            return files;
        }

        static bool InvalidPart(string part)
        {
            return part.Length == 0 || part.EndsWith(".", StringComparison.Ordinal) ||
                part.EndsWith(" ", StringComparison.Ordinal) || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9]) *(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        static bool Matches(string path, Entry entry)
        {
            if (!File.Exists(path)) return false;
            using (var file = File.OpenRead(path))
            {
                if (file.Length != entry.Size) return false;
                // Git hashes the object type and decimal byte length before the file contents.
                byte[] header = Encoding.ASCII.GetBytes("blob " + file.Length.ToString(CultureInfo.InvariantCulture) + "\0");
                using (var hash = SHA1.Create())
                {
                    hash.TransformBlock(header, 0, header.Length, header, 0);
                    string digest = BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "");
                    return string.Equals(digest, entry.Sha, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool CreateHardLink(string newName, string existingName, IntPtr securityAttributes);

        static bool Reuse(string source, string destination, Entry entry)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            if (source == null) return false;
            string path = source;
            foreach (string part in entry.Path.Split('/'))
            {
                path = Path.Combine(path, part);
                EnsureRegular(path);
            }
            if (!Matches(path, entry)) return false;
            // The active version stays intact until activation. Removing its name later
            // leaves the same bytes in the new version without rewriting large assets.
            if (!CreateHardLink(destination, path, IntPtr.Zero)) File.Copy(path, destination);
            return true;
        }

        async Task StageFiles(GameVersion version, string source, string payload, IProgress<string> progress)
        {
            progress.Report("Getting the Windows file list…");
            List<Entry> files = await WindowsFiles(version).ConfigureAwait(false);
            if (source != null) progress.Report("Checking installed game files…");
            var pending = new List<Entry>();
            await Task.Run(() => {
                foreach (Entry file in files)
                    if (!Reuse(source, Path.Combine(payload, file.Path), file)) pending.Add(file);
            }).ConfigureAwait(false);
            if (pending.Count == 0) return;

            long total = pending.Sum(file => file.Size.Value);
            long transferred = 0;
            string label = string.Format("Downloading {0} of {1} files ({2:0.0} MB)",
                pending.Count, files.Count, total / 1000000d);
            progress.Report(label + "…");
            var report = Stopwatch.StartNew();
            Action<int> advance = count => {
                lock (report)
                {
                    transferred += count;
                    if (report.ElapsedMilliseconds < 180 && transferred < total) return;
                    progress.Report(label + "… " + (100 * transferred / total) + "%");
                    report.Restart();
                }
            };

            // Limit concurrent transfers and wait for all writers before cleaning up a failed stage.
            var queue = new ConcurrentQueue<Entry>(pending);
            using (var stop = new CancellationTokenSource())
            {
                await Task.WhenAll(Enumerable.Range(0, Math.Min(4, pending.Count)).Select(async worker => {
                    try
                    {
                        Entry file;
                        while (!stop.IsCancellationRequested && queue.TryDequeue(out file))
                            await DownloadFile(version, file, payload, advance, stop.Token).ConfigureAwait(false);
                    }
                    catch { stop.Cancel(); throw; }
                })).ConfigureAwait(false);
            }
        }

        async Task DownloadFile(GameVersion version, Entry file, string payload, Action<int> advance, CancellationToken stop)
        {
            string relative = string.Join("/", file.Path.Split('/').Select(Uri.EscapeDataString));
            string url = Raw + version.Sha + "/Play%20Windows/" + relative;
            string path = Path.Combine(payload, file.Path);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(5));
                using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    long? length = response.Content.Headers.ContentLength;
                    if (length.HasValue && length != file.Size)
                        throw new InvalidDataException("Unexpected download size for " + file.Path);
                    using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        var buffer = new byte[65536];
                        int count;
                        while ((count = await input.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(false)) > 0)
                        {
                            if (output.Position + count > file.Size)
                                throw new InvalidDataException("Download exceeded the expected size for " + file.Path);
                            await output.WriteAsync(buffer, 0, count, timeout.Token).ConfigureAwait(false);
                            advance(count);
                        }
                    }
                }
            }
            if (!Matches(path, file))
                throw new InvalidDataException("The download did not match GitHub’s copy of " + file.Path);
        }
    }
}
