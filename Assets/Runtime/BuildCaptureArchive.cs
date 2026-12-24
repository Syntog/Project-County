using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using CompressionLevel=System.IO.Compression.CompressionLevel;

namespace ProjectCounty.Foundation
{
    [Serializable]
    public sealed class CaptureBuild
    {
        public const string ReleaseFile="project-county-release.json";
        public const string PackageFile="project-county-build.json";
        public string id,title,releasedAt;

        public static CaptureBuild Current()
        {
            string install=Path.GetDirectoryName(Application.dataPath);
            var release=Read(Path.Combine(install,ReleaseFile));
            if(release!=null)return release;
            var package=Read(Path.Combine(install,PackageFile));
            string directory=Path.GetFileName(install);
            // Older launchers still install in a folder named after the Git commit.
            if(Regex.IsMatch(directory??"","^[0-9a-fA-F]{40}$"))
                return new CaptureBuild{id=directory,title=package?.title??"Windows build",releasedAt=package?.releasedAt};
            return package??new CaptureBuild{
                id=ValidId(Application.buildGUID)?Application.buildGUID:"editor",
                title=Application.isEditor?"Unity editor":"Windows build"
            };
        }

        public string ShortId
        {
            get
            {
                string key=ValidId(id)?id.ToLowerInvariant():"editor";
                return key.Substring(0,Math.Min(7,key.Length));
            }
        }

        internal static bool ValidId(string value)=>!string.IsNullOrEmpty(value)&&
            Regex.IsMatch(value,"\\A[0-9A-Fa-f]{7,40}\\z");

        internal static CaptureBuild Read(string path)
        {
            try
            {
                if(!File.Exists(path)||new FileInfo(path).Length>8192)return null;
                var data=JsonUtility.FromJson<CaptureBuild>(File.ReadAllText(path));
                return data!=null&&ValidId(data.id)?data:null;
            }
            catch(IOException){return null;}
            catch(UnauthorizedAccessException){return null;}
            catch(ArgumentException){return null;}
        }
    }

    public static class BuildCaptureArchive
    {
        public const int DebugSchemaVersion=1;
        static readonly HashSet<string> DebugEntries=new(StringComparer.Ordinal){
            "screenshot.png","diagnostic.png","report.json","city-roads.json","city-development.json","recent-events.txt","player-log.txt",
            "frames.csv","block-planning.csv","block-lab.json","map-save.json","note.txt","render-state.json","system.json","network.json"
        };
        static readonly object folderLock=new();

        [Serializable] sealed class DebugReportHeader
        {
            public int schemaVersion=0;
        }

        public static string ResolveDocumentsPath(string documents=null)
        {
            documents??=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if(string.IsNullOrWhiteSpace(documents))documents=Application.persistentDataPath;
            return Path.GetFullPath(documents);
        }

        public static string Save(CaptureBuild build,bool debug,byte[] png,string documents=null)
        {
            string path=CapturePath(build,debug,".png",documents);
            string temporary=path+".tmp";
            try
            {
                File.WriteAllBytes(temporary,png);
                File.Move(temporary,path);
            }
            finally { if(File.Exists(temporary))File.Delete(temporary); }
            return path;
        }

        // Pass a resolved Documents path when writing from a worker. Entries belong to the caller until this returns.
        public static string SaveDebug(CaptureBuild build,IReadOnlyDictionary<string,byte[]> entries,string documents=null)
        {
            if(entries==null)throw new ArgumentNullException(nameof(entries));
            foreach(var entry in entries)
            {
                if(!DebugEntries.Contains(entry.Key)||entry.Value==null||entry.Value.Length==0)
                    throw new InvalidDataException("Invalid debug report entry: "+entry.Key);
            }
            if(!entries.ContainsKey("screenshot.png")||!entries.TryGetValue("report.json",out byte[] report))
                throw new InvalidDataException("A debug report requires a screenshot and metadata.");
            DebugReportHeader header;
            try {header=JsonUtility.FromJson<DebugReportHeader>(Encoding.UTF8.GetString(report));}
            catch(ArgumentException error){throw new InvalidDataException("Invalid debug report metadata.",error);}
            if(header?.schemaVersion!=DebugSchemaVersion)
                throw new InvalidDataException("Unsupported debug report schema version.");

            string path=CapturePath(build,true,".zip",documents);
            string temporary=path+".tmp";
            try
            {
                using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write))
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Create))
                {
                    foreach(var entry in entries)
                    {
                        var compression=entry.Key.EndsWith(".png",StringComparison.Ordinal)
                            ? CompressionLevel.NoCompression : CompressionLevel.Fastest;
                        using var destination=zip.CreateEntry(entry.Key,compression).Open();
                        destination.Write(entry.Value,0,entry.Value.Length);
                    }
                }
                File.Move(temporary,path);
            }
            finally {if(File.Exists(temporary))File.Delete(temporary);}
            return path;
        }

        static string CapturePath(CaptureBuild build,bool debug,string extension,string documents)
        {
            string root=Path.Combine(ResolveDocumentsPath(documents),debug?"Project County Debug Captures":"Project County ScreenCaps");
            string buildFolder;
            lock(folderLock)buildFolder=Folder(root,build);
            string time=DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss.fff",CultureInfo.InvariantCulture);
            return Path.Combine(buildFolder,time+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+extension);
        }

        static string Folder(string root,CaptureBuild build)
        {
            Directory.CreateDirectory(root);
            string id=build.ShortId;
            // Keep using a folder even if the launcher later supplies a more descriptive title.
            foreach(string folder in Directory.EnumerateDirectories(root,id+" - *"))
            {
                var recorded=CaptureBuild.Read(Path.Combine(folder,"build-info.json"));
                if(recorded!=null&&string.Equals(recorded.id,build.id,StringComparison.OrdinalIgnoreCase))return folder;
            }
            string title=SafeTitle(build.title);
            string path=Path.Combine(root,id+" - "+title);
            var existing=CaptureBuild.Read(Path.Combine(path,"build-info.json"));
            if(existing!=null&&!string.Equals(existing.id,build.id,StringComparison.OrdinalIgnoreCase))
                path=Path.Combine(root,id+" - "+title+" ("+build.id+")");
            Directory.CreateDirectory(path);
            string metadata=Path.Combine(path,"build-info.json");
            if(!File.Exists(metadata))
            {
                string temporary=metadata+"-"+Guid.NewGuid().ToString("N")+".tmp";
                try
                {
                    File.WriteAllText(temporary,JsonUtility.ToJson(build,true));
                    try {File.Move(temporary,metadata);}
                    catch(IOException) when(File.Exists(metadata)){}
                }
                finally {if(File.Exists(temporary))File.Delete(temporary);}
            }
            return path;
        }

        static string SafeTitle(string value)
        {
            string first=(value??"").Split('\r','\n')[0].Trim();
            var clean=new StringBuilder();
            const string invalid="<>:\"/\\|?*";
            foreach(char c in first)
            {
                if(clean.Length>=90)break;
                if(!char.IsControl(c))clean.Append(invalid.IndexOf(c)>=0?' ':c);
            }
            string title=Regex.Replace(clean.ToString(),"\\s+"," ").Trim(' ','.');
            return string.IsNullOrWhiteSpace(title)?"Windows build":title;
        }
    }
}
