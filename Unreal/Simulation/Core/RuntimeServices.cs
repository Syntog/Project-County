using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace UnityEngine
{
    public static class Application
    {
        public static bool isEditor => false;
        // Opt in before starting any game session. Automated peers use temporary
        // identities and cannot host or join beyond this machine.
        internal static string LoopbackProfile { get; private set; }
        internal static IPAddress CheckAddress { get; private set; }
        internal static string CheckBuild { get; private set; }
        public static bool PrivateAddress(IPAddress ip)
        {
            byte[] bytes=ip.GetAddressBytes();
            return bytes.Length==4&&(bytes[0]==10||bytes[0]==172&&bytes[1]>=16&&bytes[1]<=31||
                bytes[0]==192&&bytes[1]==168);
        }
        // Only the interactive check may select a private address. Its game version
        // and session profile are distinct from ordinary sessions and unit tests.
        public static void UseCheckProfile(string directory,IPAddress address,Guid hostModule)
        {
            if(!address.Equals(IPAddress.Loopback)&&!PrivateAddress(address))
                throw new ArgumentException("Choose a private IPv4 address.");
            UseLoopbackProfile(directory);
            CheckAddress=address;
            CheckBuild=hostModule.ToString("N")+typeof(Application).Module.ModuleVersionId.ToString("N");
        }
        public static void UseLoopbackProfile(string directory)
        {
            if (LoopbackProfile!=null || !Path.IsPathFullyQualified(directory))
                throw new InvalidOperationException("Choose one absolute test profile directory.");
            LoopbackProfile=Path.GetFullPath(directory);
        }
        // Portable saves have a distinct compatibility identifier. Leave the
        // original Unity slots untouched and reject mismatched build headers.
        public static string buildGUID => "county-ue5-01";
        public static string streamingAssetsPath => Path.Combine(AppContext.BaseDirectory,"StreamingAssets");
    }
    public static class Time
    {
        static readonly System.Diagnostics.Stopwatch Elapsed=System.Diagnostics.Stopwatch.StartNew();
        public static int frameCount { get; set; }
        public static float unscaledTime => (float)Elapsed.Elapsed.TotalSeconds;
    }
    public static class Debug
    {
        public static void Log(object message) => Console.Error.WriteLine(message);
        public static void LogError(object message) => Console.Error.WriteLine(message);
    }
    public static class PlayerPrefs
    {
        static PlayerPrefs() { } // Initialize only on first use, after the optional test profile is selected.
        static readonly string Folder=Application.LoopbackProfile ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MilCaminos","Unreal");
        static readonly string Filename=Path.Combine(Folder,"Player.json");
        static readonly Dictionary<string,string> Data=Read();
        static Dictionary<string,string> Read()
        {
            if (!File.Exists(Filename)) return new();
            try { return JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(Filename)) ?? new(); }
            catch(JsonException) { return new(); }
        }
        public static string GetString(string key,string fallback="") => Data.GetValueOrDefault(key,fallback);
        public static void SetString(string key,string value) => Data[key]=value;
        public static void Save()
        {
            Directory.CreateDirectory(Folder);
            string temp=Path.Combine(Folder,Path.GetRandomFileName());
            try
            {
                File.WriteAllText(temp,JsonSerializer.Serialize(Data));
                File.Move(temp,Filename,true);
            }
            finally { File.Delete(temp); }
        }
    }
    public sealed class TextAsset
    {
        public readonly string text;
        internal TextAsset(string text) => this.text=text;
        public static bool operator !(TextAsset asset) => asset is null;
    }
    public static class Resources
    {
        public static T Load<T>(string name) where T:class
        {
            if (typeof(T)!=typeof(TextAsset)) throw new NotSupportedException(typeof(T).Name);
            if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name)!=name) return null;
            var path=Path.Combine(AppContext.BaseDirectory,"Resources",name);
            foreach(var extension in new[]{".json",".txt"})
                if (File.Exists(path+extension)) return new TextAsset(File.ReadAllText(path+extension)) as T;
            return null;
        }
    }

    // Domain saves and session messages use plain field records. Properties
    // include derived values (some recursive) that are not part of the format.
    public static class JsonUtility
    {
        static readonly JsonSerializerOptions Compact=Options(false),Indented=Options(true);
        static JsonSerializerOptions Options(bool indent)
        {
            var resolver=new DefaultJsonTypeInfoResolver();
            resolver.Modifiers.Add(info=>{
                if (info.Kind!=JsonTypeInfoKind.Object) return;
                for (int i=info.Properties.Count-1;i>=0;i--)
                {
                    if (info.Properties[i].AttributeProvider is not FieldInfo f ||
                        f.IsInitOnly || f.IsDefined(typeof(NonSerializedAttribute)))
                        info.Properties.RemoveAt(i);
                }
            });
            return new JsonSerializerOptions {IncludeFields=true,WriteIndented=indent,TypeInfoResolver=resolver};
        }
        public static string ToJson(object data,bool prettyPrint=false) => JsonSerializer.Serialize(data,data?.GetType()??typeof(object),prettyPrint?Indented:Compact);
        public static T FromJson<T>(string json)
        {
            try { return JsonSerializer.Deserialize<T>(json,Compact); }
            catch(JsonException ex) { throw new ArgumentException("Invalid record in game data.",ex); }
        }
    }
}
