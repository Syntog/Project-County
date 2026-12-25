using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ProjectCounty.Launcher
{
    internal static class IncrementalCheck
    {
        static readonly string Previous = new string('a', 40);
        static readonly GameVersion Next = new GameVersion(new string('b', 40), "Updated game");
        const string Asset = "ProjectCounty_Data/resources.assets.resS";
        const string Changed = "ProjectCounty_Data/Managed/Assembly-CSharp.dll";
        const string Added = "ProjectCounty_Data/new texture #1.png";
        const string Missing = "ProjectCounty_Data/level0";
        const string Damaged = "UnityPlayer.dll";

        sealed class GitHub : HttpMessageHandler
        {
            const string Trees = "https://api.github.com/repos/Syntog/Project-County/git/trees/";
            static readonly string Package = new string('c', 40);
            public GameVersion Release = Next;
            public readonly Dictionary<string, string> Files = new Dictionary<string, string> {
                { "ProjectCounty.exe", "game" }, { "MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll", "runtime" },
                { "ProjectCounty_Data/globalgamemanagers", "settings" }, { Asset, "unchanged" },
                { Changed, "new" }, { Added, "image" }, { Missing, "scene" }, { Damaged, "fixed" }
            };
            public readonly ConcurrentBag<string> Downloads = new ConcurrentBag<string>();
            public bool Truncated, CorruptDownload;

            static string GitBlob(string data)
            {
                byte[] bytes = Encoding.UTF8.GetBytes("blob " + Encoding.UTF8.GetByteCount(data) + "\0" + data);
                using (var sha = SHA1.Create())
                    return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                string url = request.RequestUri.AbsoluteUri;
                var json = new JavaScriptSerializer();
                string data;
                if (url == Trees + Release.Sha)
                    data = json.Serialize(new { sha = new string('d', 40), truncated = false, tree = new[] {
                        new { path = "Play Windows", mode = "040000", type = "tree", sha = Package }
                    } });
                else if (url == Trees + Package + "?recursive=1")
                    data = json.Serialize(new { sha = Package, truncated = Truncated, tree = Files.Select(file => new {
                        path = file.Key, mode = "100644", type = "blob", sha = GitBlob(file.Value),
                        size = Encoding.UTF8.GetByteCount(file.Value)
                    }).ToArray() });
                else
                {
                    string raw = "https://raw.githubusercontent.com/Syntog/Project-County/" + Release.Sha + "/Play%20Windows/";
                    Require(url.StartsWith(raw, StringComparison.Ordinal), "Unexpected request to " + url);
                    string path = Uri.UnescapeDataString(url.Substring(raw.Length));
                    Downloads.Add(path);
                    data = CorruptDownload && path == Changed ? "bad" : Files[path];
                }
                return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(data)) });
            }
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static void ExpectFailure(BuildService service, string root)
        {
            try { service.Install(Next, new Progress<string>()).GetAwaiter().GetResult(); }
            catch (InvalidDataException)
            {
                Require(service.InstalledSha() == Previous, "A failed update replaced the active build.");
                Require(File.ReadAllText(Path.Combine(root, "Versions", Previous, Changed)) == "old", "Old file overwritten.");
                Require(!Directory.GetDirectories(root, "stage-*").Any(), "Failed update left staged files.");
                return;
            }
            throw new InvalidOperationException("Launcher accepted invalid build data.");
        }

        static void Run(string root)
        {
            var originalTime = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var github = new GitHub();
            using (var service = new BuildService(root, github))
            {
                // Existing ZIP installs have a version pointer and game files but no hash cache.
                string previous = Path.Combine(root, "Versions", Previous);
                foreach (var file in github.Files)
                {
                    if (file.Key == Added || file.Key == Missing) continue;
                    string path = Path.Combine(previous, file.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllText(path, file.Key == Changed ? "old" : file.Key == Damaged ? "wrong" : file.Value);
                }
                File.SetLastWriteTimeUtc(Path.Combine(previous, Asset), originalTime);
                File.WriteAllText(Path.Combine(previous, "obsolete.dll"), "obsolete");
                File.WriteAllText(Path.Combine(root, "current.txt"), Previous);
                Require(service.InstalledSha() == Previous, "Legacy installation was not recognized.");

                github.Truncated = true;
                ExpectFailure(service, root);
                github.Truncated = false;
                github.Files.Add("../outside.dll", "outside");
                ExpectFailure(service, root);
                github.Files.Remove("../outside.dll");
                github.Files.Add("unityplayer.dll", "case collision");
                ExpectFailure(service, root);
                github.Files.Remove("unityplayer.dll");
                Require(github.Downloads.IsEmpty, "Downloaded files before validating the tree.");

                github.CorruptDownload = true;
                ExpectFailure(service, root);
                Require(github.Downloads.Contains(Changed), "Wrong-hash download was never exercised.");
            }

            var retry = new GitHub();
            using (var service = new BuildService(root, retry))
            {
                service.Install(Next, new Progress<string>()).GetAwaiter().GetResult();
                string current = Path.Combine(root, "Versions", Next.Sha);
                Require(service.InstalledSha() == Next.Sha, "Updated build did not activate.");
                var expected = new[] { Changed, Added, Missing, Damaged };
                Require(retry.Downloads.OrderBy(x => x).SequenceEqual(expected.OrderBy(x => x)),
                    "Unexpected downloads: " + string.Join(", ", retry.Downloads));
                foreach (var file in retry.Files)
                    Require(File.ReadAllText(Path.Combine(current, file.Key)) == file.Value, "Wrong content in " + file.Key);
                Require(File.GetLastWriteTimeUtc(Path.Combine(current, Asset)) == originalTime, "Unchanged asset rewritten.");
                Require(!File.Exists(Path.Combine(current, "obsolete.dll")), "Removed file carried over.");

                File.Delete(Path.Combine(current, "ProjectCounty.exe"));
                service.Install(Next, new Progress<string>()).GetAwaiter().GetResult();
                Require(service.InstalledSha() == Next.Sha && retry.Downloads.Count == expected.Length + 1 &&
                    retry.Downloads.Contains("ProjectCounty.exe"), "Repair should fetch only the missing executable.");
            }

            var identical = new GitHub { Release = new GameVersion(new string('e', 40), "Same files") };
            using (var service = new BuildService(root, identical))
            {
                service.Install(identical.Release, new Progress<string>()).GetAwaiter().GetResult();
                Require(service.InstalledSha() == identical.Release.Sha, "Identical build did not activate.");
                Require(identical.Downloads.IsEmpty, "Downloaded game files for an identical build.");
            }

            var dual = new GitHub { Release = new GameVersion(new string('f', 40), "Unreal and Unity") };
            dual.Files.Add("MilCaminos.exe","player");
            dual.Files.Add("UnrealPlayer/package.json",
                "{\"format\":1,\"bytes\":6,\"parts\":[{\"name\":\"player-0001.part\",\"bytes\":3},{\"name\":\"player-0002.part\",\"bytes\":3}]}");
            dual.Files.Add("UnrealPlayer/player-0001.part","abc");
            using (var service = new BuildService(root, dual))
            {
                bool rejected = false;
                try { service.Install(dual.Release,new Progress<string>()).GetAwaiter().GetResult(); }
                catch (InvalidDataException) { rejected = true; }
                Require(rejected && service.InstalledSha() == identical.Release.Sha,
                    "An incomplete Unreal payload replaced the previous build.");
                dual.Files.Add("UnrealPlayer/player-0002.part","def");
                service.Install(dual.Release,new Progress<string>()).GetAwaiter().GetResult();
                Require(service.HasUnreal(dual.Release.Sha) && service.HasClassic(dual.Release.Sha),
                    "The dual-engine build did not expose both players.");
            }
            var unreal = new GitHub { Release = new GameVersion(new string('1',40), "Only Unreal") };
            unreal.Files.Clear();
            foreach (var file in dual.Files.Where(f => f.Key == "MilCaminos.exe" || f.Key.StartsWith("UnrealPlayer/")))
                unreal.Files.Add(file.Key,file.Value);
            using (var service = new BuildService(root,unreal))
            {
                service.Install(unreal.Release,new Progress<string>()).GetAwaiter().GetResult();
                Require(service.InstalledSha() == unreal.Release.Sha && service.HasUnreal(unreal.Release.Sha) &&
                    !service.HasClassic(unreal.Release.Sha), "The Unreal player still requires a Unity installation.");
                Require(unreal.Downloads.IsEmpty,"Unchanged Unreal package downloaded again.");
            }
        }

        static int Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "pc-" + Path.GetRandomFileName());
            Directory.CreateDirectory(root);
            try { Run(root); Console.WriteLine("Incremental update and rollback checks passed."); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
            finally { Directory.Delete(root, true); }
        }
    }
}
