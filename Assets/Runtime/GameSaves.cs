using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using JsonUtility=UnityEngine.JsonUtility;

namespace ProjectCounty.Foundation
{
    // A slot is one portable archive. Browsing reads only the small header, even on large maps.
    internal sealed class GameSaves
    {
        const int Format=1,MaxMapBytes=512*1024*1024;
        public const int NameLimit=40;
        readonly string root;
        public string Folder {get;}
        string QuickPath=>Path.Combine(Folder,"Quicksave.county");

        [Serializable] sealed class Header
        {
            public int format,towns,roads,farms;
            public string name,sha256;
            public long utcTicks;
        }

        internal sealed class Entry
        {
            public string Path,Name,Details;
            public DateTime Saved;
            public bool Legacy,Backup,Quick,Unreadable;
            public bool CanOverwrite=>!Legacy&&!Backup&&!Quick&&!Unreadable;
        }

        public GameSaves(string root)
        {
            this.root=root;
            Folder=Path.Combine(root,"SaveGames");
        }

        public List<Entry> List()
        {
            var entries=new List<Entry>();
            AddLegacy("FoundationMap.json","Workshop map");
            AddLegacy("BoundaryDemo.json","Boundary demo");
            AddLegacy("EconomyMap.json","Economy preview");
            if(Directory.Exists(Folder))
            {
                foreach(string path in Directory.EnumerateFiles(Folder,"*.county*"))
                {
                    bool backup=path.EndsWith(".county.bak",StringComparison.OrdinalIgnoreCase);
                    if(!backup&&!path.EndsWith(".county",StringComparison.OrdinalIgnoreCase))continue;
                    var row=new Entry{Path=path,Backup=backup,
                        Quick=string.Equals(path,QuickPath,StringComparison.OrdinalIgnoreCase)};
                    try
                    {
                        using var zip=ZipFile.OpenRead(path);
                        Header header=ReadHeader(zip);
                        row.Name=header.name;
                        row.Saved=new DateTime(header.utcTicks,DateTimeKind.Utc);
                        row.Details=Count(header.towns,"town")+"   /   "+Count(header.roads,"road")+
                            "   /   "+Count(header.farms,"farm");
                    }
                    catch(Exception error) when(error is IOException or InvalidDataException or
                                               ArgumentException or UnauthorizedAccessException)
                    {
                        row.Name=Path.GetFileName(path);
                        row.Details="Cannot read this save";
                        row.Unreadable=true;
                    }
                    entries.Add(row);
                }
            }
            entries.Sort((a,b)=>b.Saved.CompareTo(a.Saved));
            return entries;

            static string Count(int n,string label)=>n.ToString("N0")+" "+label+(n==1?"":"s");

            void AddLegacy(string file,string name)
            {
                string path=Path.Combine(root,file);
                if(File.Exists(path))
                    entries.Add(new Entry{Path=path,Name=name,Legacy=true,
                        Saved=File.GetLastWriteTimeUtc(path),Details="Legacy map"});
            }
        }

        public void Write(TerrainMap map,WaterFrame[] water,GameState game,string name,Entry target=null,bool quick=false)
        {
            if(game==null)throw new ArgumentNullException(nameof(game));
            if(target!=null&&(!target.CanOverwrite||quick))
                throw new InvalidOperationException("Choose a named game to overwrite.");
            name=quick?"Quicksave":(target?.Name??name??"").Trim();
            if(!ValidName(name))throw new ArgumentException("Enter a save name.");
            Directory.CreateDirectory(Folder);
            string path=quick?QuickPath:target?.Path??NewPath(name);
            string temporary=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".tmp");
            byte[] data=Encoding.UTF8.GetBytes(map.CreateSave(water,game));
            if(data.Length>MaxMapBytes)throw new InvalidDataException("This map exceeds the save size limit.");
            var header=new Header{format=Format,name=name,utcTicks=DateTime.UtcNow.Ticks,sha256=Checksum(data),
                towns=map.Towns.Towns.Count,roads=map.Roads.Roads.Count,farms=map.Farms.Farms.Count};
            try
            {
                using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    using(var zip=new ZipArchive(output,ZipArchiveMode.Create,true))
                    {
                        WriteEntry(zip,"info.json",Encoding.UTF8.GetBytes(JsonUtility.ToJson(header)));
                        WriteEntry(zip,"map.json",data);
                    }
                    output.Flush(true);
                }
                if((quick||target!=null)&&File.Exists(path))File.Replace(temporary,path,path+".bak");
                else File.Move(temporary,path);
            }
            finally {if(File.Exists(temporary))File.Delete(temporary);}
        }

        string NewPath(string name)
        {
            // Make saves easy to identify in Explorer. Keep path separators and device names out.
            var label=new StringBuilder();
            foreach(char c in name)
                label.Append(char.IsLetterOrDigit(c)||c=='-'||c==' '?c:'_');
            string suffix=Guid.NewGuid().ToString("N").Substring(0,8);
            return Path.Combine(Folder,label+" - "+suffix+".county");
        }

        public TerrainMap.SaveFile Read(Entry entry,TerrainMap current=null)
        {
            if(entry.Legacy)return TerrainMap.ParseSave(File.ReadAllText(entry.Path),current);
            using var zip=ZipFile.OpenRead(entry.Path);
            Header header=ReadHeader(zip);
            var data=ReadEntry(zip,"map.json",MaxMapBytes);
            if(Checksum(data)!=header.sha256)
                throw new InvalidDataException("This save is damaged. Try its previous copy.");
            var file=TerrainMap.ParseSave(Encoding.UTF8.GetString(data),current);
            if(file.game==null)throw new InvalidDataException("This save is missing its game state.");
            return file;
        }

        static bool ValidName(string name)=>!string.IsNullOrWhiteSpace(name)&&name.Length<=NameLimit&&
            name.IndexOfAny(new[]{'\r','\n','\t','\0'})<0;

        static Header ReadHeader(ZipArchive zip)
        {
            var header=JsonUtility.FromJson<Header>(Encoding.UTF8.GetString(ReadEntry(zip,"info.json",4096)));
            if(header==null||header.format!=Format||!ValidName(header.name)||header.utcTicks<=0||
                header.utcTicks>DateTime.MaxValue.Ticks||string.IsNullOrEmpty(header.sha256))
                throw new InvalidDataException("This save has an invalid or unsupported header.");
            return header;
        }

        static string Checksum(byte[] data)
        {
            using var hash=SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(data));
        }

        static void WriteEntry(ZipArchive zip,string key,byte[] data)
        {
            using var stream=zip.CreateEntry(key,CompressionLevel.Fastest).Open();
            stream.Write(data,0,data.Length);
        }

        static byte[] ReadEntry(ZipArchive zip,string key,int limit)
        {
            var entry=zip.GetEntry(key);
            if(entry==null||entry.Length<=0||entry.Length>limit)
                throw new InvalidDataException("Missing or invalid "+key+" in this save.");
            using var reader=new BinaryReader(entry.Open());
            var bytes=reader.ReadBytes((int)entry.Length);
            if(bytes.Length!=entry.Length||reader.BaseStream.ReadByte()!=-1)
                throw new InvalidDataException("Incomplete save data.");
            return bytes;
        }
    }
}
