// Compiled by Make-Preview.ps1 with the matching package manifest embedded.
// Uses the Windows .NET Framework, independently of the bundled simulation runtime.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// Set the target before the CLR initializes System.IO's path compatibility switches.
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

internal static class Preview
{
    public sealed class Part
    {
        public string name { get; set; }
        public int bytes { get; set; }
        public string sha256 { get; set; }
    }

    public sealed class Manifest
    {
        public int format { get; set; }
        public string id { get; set; }
        public string sha256 { get; set; }
        public long bytes { get; set; }
        public int files { get; set; }
        public long installedBytes { get; set; }
        public string catalogHash { get; set; }
        public string material { get; set; }
        public Part[] parts { get; set; }
    }

    private const string Binary = @"ProjectCounty\Binaries\Win64\ProjectCounty-Win64-Shipping.exe";
    private static readonly string Payload = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "UnrealPlayer");
    private static string log;

    [STAThread]
    private static int Main(string[] args)
    {
        // Framework csc targets legacy MAX_PATH behavior by default. The player
        // contains nested plugin paths and can be installed below a long user name.
        AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
        AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
        bool localCheck = args.Length != 0 && args[0] == "--lan-test";
        bool interactiveCheck = args.Length == 1 && args[0] == "--lan-check";
        bool lab = args.Length == 1 && args[0] == "--worldbld";
        bool test = localCheck || (args.Length != 0 && args[0] == "--test");
        try
        {
            string root;
            if (test)
            {
                Require(args.Length == 2 && Regex.IsMatch(args[1], @"^[a-zA-Z]:[\\/]"),
                    "Usage: MilCaminos.exe " + args[0] + " <new absolute scratch directory>");
                root = Path.GetFullPath(args[1]);
                Require(!Directory.Exists(root) || Directory.GetFileSystemEntries(root).Length == 0,
                    "Test directory must be empty.");
                Directory.CreateDirectory(root);
                log = Path.Combine(root, "test.log");
            }
            else
            {
                Require(args.Length == 0 || interactiveCheck || lab, "Run MilCaminos.exe without arguments to play.");
                root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Mil Caminos");
            }
            string players = Directory.CreateDirectory(Path.Combine(root, "Players")).FullName;
            string user = Directory.CreateDirectory(Path.Combine(root, "Unreal")).FullName;
            Manifest manifest = ReadManifest();
            Report("Installing player " + manifest.id);
            // Keep saves single-writer across preview versions.
            using (new FileStream(Path.Combine(players, "preview.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                string player = Install(players, manifest);
                Report("Verified " + manifest.files + " player files.");
                if (localCheck || interactiveCheck) return CheckNetwork(Path.Combine(player, Binary), user, localCheck);
                Launch(Path.Combine(player, Binary), user, test, lab);
                if (test) CheckResult(Path.Combine(user, "Saved"), manifest.material);
            }
            return 0;
        }
        catch (Exception ex)
        {
            if (test)
            {
                try { Report("FAIL " + ex); } catch { }
            }
            else
            {
                MessageBox.Show(ex.Message, "Mil Caminos - Unreal preview", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            return 1;
        }
    }

    private static void Report(string text)
    {
        if (log != null) File.AppendAllText(log, text + Environment.NewLine);
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    private static Manifest ReadManifest()
    {
        string json;
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("package.json"))
        using (var reader = new StreamReader(stream)) json = reader.ReadToEnd();
        string external = File.ReadAllText(Path.Combine(Payload, "package.json"));
        Require(external.Replace("\r\n", "\n") == json.Replace("\r\n", "\n"),
            "The player files and launcher are from different releases. Download the complete package again.");
        var manifest = new JavaScriptSerializer().Deserialize<Manifest>(json);
        Require(manifest.format == 1 && manifest.id == manifest.sha256.Substring(0, 24)
            && manifest.parts.Length > 0 && manifest.files > 0, "Invalid player manifest.");
        return manifest;
    }

    private static string Hash(Stream input)
    {
        using (var hash = new SHA256CryptoServiceProvider())
            return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
    }

    private static string HashFile(string path)
    {
        using (var file = File.OpenRead(path)) return Hash(file);
    }

    private static string Destination(string root, string relative)
    {
        Require((relative == "player-files.tsv" || relative.StartsWith("Engine/", StringComparison.Ordinal)
            || relative.StartsWith("ProjectCounty/", StringComparison.Ordinal))
            && !relative.Contains(":") && !relative.Contains("\\"), "Invalid player filename.");
        string path = Path.GetFullPath(Path.Combine(root, relative));
        Require(path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase), "Invalid player path.");
        // Add the Windows long-path prefix only after canonicalization and
        // containment checks, and only for the local files that need it.
        if (path.Length >= 248 && path[1] == ':' && path[2] == '\\')
            return @"\\?\" + path;
        return path;
    }

    private static string Install(string players, Manifest manifest)
    {
        string final = Path.Combine(players, manifest.id);
        if (!Directory.Exists(final))
        {
            string stage = Path.Combine(players, ".install-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            string zip = stage + ".zip";
            Directory.CreateDirectory(stage);
            try
            {
                using (var output = new FileStream(zip, FileMode.CreateNew, FileAccess.ReadWrite))
                {
                    foreach (Part part in manifest.parts)
                    {
                        string file = Path.Combine(Payload, part.name);
                        string error = "Missing or damaged player part: " + part.name + ". Download the complete package again.";
                        Require(File.Exists(file) && new FileInfo(file).Length == part.bytes, error);
                        byte[] bytes = File.ReadAllBytes(file);
                        using (var input = new MemoryStream(bytes)) Require(Hash(input) == part.sha256, error);
                        output.Write(bytes, 0, bytes.Length);
                    }
                    output.Position = 0;
                    Require(output.Length == manifest.bytes && Hash(output) == manifest.sha256, "The player archive failed verification.");
                    output.Position = 0;
                    using (var archive = new ZipArchive(output, ZipArchiveMode.Read, true))
                    {
                        Require(archive.Entries.Count == manifest.files + 1, "Incomplete player archive.");
                        foreach (ZipArchiveEntry entry in archive.Entries)
                        {
                            string dest = Destination(stage, entry.FullName);
                            Directory.CreateDirectory(Path.GetDirectoryName(dest));
                            entry.ExtractToFile(dest, false);
                        }
                    }
                }
                Verify(stage, manifest);
                Directory.Move(stage, final);
            }
            finally
            {
                if (File.Exists(zip)) File.Delete(zip);
                if (Directory.Exists(stage)) Directory.Delete(stage, true);
            }
        }
        else
        {
            try { Verify(final, manifest); }
            catch (IOException ex)
            {
                throw new IOException("The cached player is damaged. Delete only this folder and start again:\n"
                    + final + "\nYour saved counties are kept separately.", ex);
            }
        }
        return final;
    }

    private static void Verify(string root, Manifest manifest)
    {
        string catalog = Path.Combine(root, "player-files.tsv");
        Require(HashFile(catalog) == manifest.catalogHash, "Invalid player file list.");
        long bytes = 0;
        int files = 0;
        foreach (string line in File.ReadLines(catalog))
        {
            string[] record = line.Split('\t');
            string file = Destination(root, record[2]);
            long length = new FileInfo(file).Length;
            Require(length == long.Parse(record[1]) && HashFile(file) == record[0], "Player file failed verification: " + record[2]);
            bytes += length;
            files++;
        }
        Require(files == manifest.files && bytes == manifest.installedBytes, "Incomplete player.");
    }

    private static ProcessStartInfo PlayerProcess(string exe, string user, bool test)
    {
        string bin = Path.GetDirectoryName(exe);
        string runtime = Path.Combine(bin, "Simulation", "runtime");
        Require(File.Exists(Path.Combine(bin, "Simulation", "CountyTerrainLab.dll")), "The terrain simulation library is missing.");
        Require(File.Exists(Path.Combine(runtime, "dotnet.exe")), "The private simulation runtime is missing.");
        var info = new ProcessStartInfo(exe, "-UserDir=\"" + user + "\"");
        info.WorkingDirectory = bin;
        info.UseShellExecute = false;
        info.EnvironmentVariables["DOTNET_ROOT"] = runtime;
        info.EnvironmentVariables["DOTNET_MULTILEVEL_LOOKUP"] = "0";
        info.EnvironmentVariables["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        if (test)
        {
            info.CreateNoWindow = true;
            info.WindowStyle = ProcessWindowStyle.Hidden;
            foreach (string key in new[] { "TEMP", "TMP", "APPDATA", "LOCALAPPDATA", "DOTNET_CLI_HOME" })
                info.EnvironmentVariables[key] = Directory.CreateDirectory(Path.Combine(user, key)).FullName;
        }
        return info;
    }

    private static int CheckNetwork(string exe, string user, bool local)
    {
        var info = PlayerProcess(exe, user, local);
        info.WorkingDirectory = Path.Combine(info.WorkingDirectory, "Simulation");
        info.FileName = Path.Combine(info.WorkingDirectory, "runtime", "dotnet.exe");
        info.Arguments = "CountyHost.dll " + (local ? "--lan-test" : "--lan-check");
        info.RedirectStandardOutput = info.RedirectStandardError = local;
        Report("Starting packaged multiplayer check.");
        using (var process = Process.Start(info))
        {
            if (!local)
            {
                process.WaitForExit();
                return process.ExitCode;
            }
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(240000))
            {
                process.Kill();
                process.WaitForExit();
                throw new TimeoutException("The local multiplayer check exceeded four minutes.");
            }
            Report(output.Result.Trim());
            if (error.Result.Length > 0) Report(error.Result.Trim());
            Require(process.ExitCode == 0 && output.Result.Contains("PASS   Host checks completed.")
                && output.Result.Contains("PASS   Guest checks completed."),
                "Packaged multiplayer check failed.");
            return 0;
        }
    }

    private static void Launch(string exe, string user, bool test, bool lab)
    {
        var info = PlayerProcess(exe, user, test);
        if (lab) info.Arguments += " -WorldBLDLab -windowed -ResX=1440 -ResY=810";
        if (test) info.Arguments += " -CountyTest -RenderOffscreen -d3d12 -unattended -nosound -nosplash -windowed -ResX=1600 -ResY=900 -ForceRes";
        Report("Starting " + exe);
        using (var process = Process.Start(info))
        {
            if (test && !process.WaitForExit(240000))
            {
                process.Kill();
                process.WaitForExit();
                throw new TimeoutException("The Unreal smoke test exceeded four minutes.");
            }
            process.WaitForExit();
            Report("Unreal exit code " + process.ExitCode);
            Require(process.ExitCode == 0, "Unreal exited with code " + process.ExitCode + ".");
        }
    }

    private static void CheckResult(string saved, string expectedMaterial)
    {
        string tests = Path.Combine(saved, "CountyTests");
        string material = File.ReadAllText(Path.Combine(tests, "material.txt")).Trim();
        Require(!string.IsNullOrEmpty(expectedMaterial) && material == expectedMaterial, "The installed surface does not match the verified build.");
        Report("Loaded " + material);
        string result = File.ReadAllText(Path.Combine(tests, "result.txt")).Trim();
        Require(Regex.IsMatch(result, @"^PASS grid=[1-9]\d+ roads=[1-9]\d* population=[1-9]\d* shapes=[1-9]\d*$"),
            "Unreal did not complete the county test: " + result);
        using (var frame = new Bitmap(Path.Combine(tests, "CedarWorks.png")))
        {
            Require(frame.Width == 1600 && frame.Height == 900, "Unexpected frame size.");
            var colors = new HashSet<int>();
            for (int x = 0; x < 48; x++)
                for (int y = 0; y < 32; y++)
                    colors.Add(frame.GetPixel(x * frame.Width / 48, y * frame.Height / 32).ToArgb());
            Require(colors.Count > 16, "The test screenshot is blank.");
            Report("CedarWorks.png 1600x900, " + colors.Count + " sampled colors.");
        }
        string[] saves = Directory.GetFiles(Path.Combine(saved, "TestCounties", "SaveGames"), "Smoke - *.county");
        Require(saves.Length == 1, "Missing test county.");
        using (var save = ZipFile.OpenRead(saves[0]))
            foreach (string name in new[] { "map.json", "water.bin", "info.json" })
                Require(save.GetEntry(name) != null, "Incomplete test county: " + name);
        Report(result);
    }
}
