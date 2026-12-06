using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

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
        public static string Save(CaptureBuild build,bool debug,byte[] png,string documents=null)
        {
            documents??=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if(string.IsNullOrWhiteSpace(documents))documents=Application.persistentDataPath;
            string root=Path.Combine(documents,debug?"Project County Debug Captures":"Project County ScreenCaps");
            string buildFolder=Folder(root,build);
            string time=DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss.fff",CultureInfo.InvariantCulture);
            string path=Path.Combine(buildFolder,time+"-"+Guid.NewGuid().ToString("N").Substring(0,6)+".png");
            string temporary=path+".tmp";
            try
            {
                File.WriteAllBytes(temporary,png);
                File.Move(temporary,path);
            }
            finally { if(File.Exists(temporary))File.Delete(temporary); }
            return path;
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
