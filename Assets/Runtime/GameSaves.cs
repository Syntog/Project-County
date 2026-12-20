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
        const int Format=2,MaxMapBytes=512*1024*1024;
        internal const int WaterBytes=WaterFlow.Count*2*sizeof(float);
        public const int NameLimit=40;
        readonly string root;
        public string Folder {get;}
        string QuickPath=>Path.Combine(Folder,"Quicksave.county");

        [Serializable] sealed class Header
        {
            public int format,towns,roads,farms;
            public string name,sha256,waterSha256;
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
            PrepareWrite(map,game,name,target,quick).Write(writer=>{
                writer.Write(water?.Length??0);
                if(water==null)return;
                var bytes=new byte[WaterBytes];
                foreach(var frame in water)
                {
                    if(!Convert.TryFromBase64String(frame.samples,bytes,out int count)||count!=bytes.Length)
                        throw new InvalidDataException("Invalid water data.");
                    writer.Write(frame.x);writer.Write(frame.z);writer.Write(bytes);
                }
            });
        }

        internal PendingWrite PrepareWrite(TerrainMap map,GameState game,string name,Entry target,bool quick)
        {
            if(game==null)throw new ArgumentNullException(nameof(game));
            if(target!=null&&(!target.CanOverwrite||quick))
                throw new InvalidOperationException("Choose a named game to overwrite.");
            name=quick?"Quicksave":(target?.Name??name??"").Trim();
            if(!ValidName(name))throw new ArgumentException("Enter a save name.");
            Directory.CreateDirectory(Folder);
            string path=quick?QuickPath:target?.Path??NewPath(name);
            string temporary=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".tmp");
            byte[] data=Encoding.UTF8.GetBytes(map.CreateSave(null,game));
            if(data.Length>MaxMapBytes)throw new InvalidDataException("This map exceeds the save size limit.");
            return new PendingWrite(path,temporary,quick||target!=null,name,data,map.Towns.Towns.Count,
                map.Roads.Roads.Count,map.Farms.Farms.Count);
        }

        internal sealed class PendingWrite
        {
            readonly string path,temporary;
            readonly bool overwrite;
            readonly byte[] data;
            readonly Header header;

            internal PendingWrite(string path,string temporary,bool overwrite,string name,byte[] data,int towns,int roads,int farms)
            {
                this.path=path;this.temporary=temporary;this.overwrite=overwrite;this.data=data;
                header=new Header{format=Format,name=name,utcTicks=DateTime.UtcNow.Ticks,towns=towns,roads=roads,farms=farms};
            }

            internal void Write(Action<BinaryWriter> writeWater)
            {
                try
                {
                    using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    {
                        using(var zip=new ZipArchive(output,ZipArchiveMode.Create,true))
                        {
                            header.sha256=Checksum(data);
                            WriteEntry(zip,"map.json",data);
                            using(var hash=SHA256.Create())
                            using(var water=zip.CreateEntry("water.bin",CompressionLevel.Fastest).Open())
                            using(var stream=new CryptoStream(water,hash,CryptoStreamMode.Write,true))
                            {
                                using(var writer=new BinaryWriter(stream,Encoding.UTF8,true))writeWater(writer);
                                stream.FlushFinalBlock();
                                header.waterSha256=Convert.ToBase64String(hash.Hash);
                            }
                            WriteEntry(zip,"info.json",Encoding.UTF8.GetBytes(JsonUtility.ToJson(header)));
                        }
                        output.Flush(true);
                    }
                    if(overwrite&&File.Exists(path))File.Replace(temporary,path,path+".bak");
                    else File.Move(temporary,path);
                }
                finally {if(File.Exists(temporary))File.Delete(temporary);}
            }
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
            if(header.format==Format)
            {
                // The active map may be a different size from the incoming save.
                int tilesPerSide=WaterFlow.TileCount>>(file.validatedWorld?.Recipe.RootLevel??0);
                file.water=ReadWater(zip,header.waterSha256,tilesPerSide);
            }
            return file;
        }

        static WaterFrame[] ReadWater(ZipArchive zip,string checksum,int tilesPerSide)
        {
            var entry=zip.GetEntry("water.bin");
            if(entry==null||entry.Length<sizeof(int))throw new InvalidDataException("Missing saved water data.");
            using var hash=SHA256.Create();
            using var stream=new CryptoStream(entry.Open(),hash,CryptoStreamMode.Read);
            using var reader=new BinaryReader(stream);
            int count=reader.ReadInt32();
            if(count<0||count>(long)tilesPerSide*tilesPerSide||
                entry.Length!=sizeof(int)+(long)count*(2*sizeof(int)+WaterBytes))
                throw new InvalidDataException("Invalid saved water size.");
            var frames=new List<WaterFrame>();
            var keys=new HashSet<WaterFlow.TileKey>();
            var bytes=new byte[WaterBytes];
            var values=new float[WaterFlow.Count*2];
            for(int i=0;i<count;i++)
            {
                int x=reader.ReadInt32(),z=reader.ReadInt32();
                var key=new WaterFlow.TileKey(x,z);
                if(!key.InBounds(tilesPerSide)||!keys.Add(key))throw new InvalidDataException("Invalid saved water tile.");
                int offset=0;
                while(offset<bytes.Length)
                {
                    int read=reader.Read(bytes,offset,bytes.Length-offset);
                    if(read==0)throw new InvalidDataException("Incomplete saved water tile.");
                    offset+=read;
                }
                Buffer.BlockCopy(bytes,0,values,0,bytes.Length);
                for(int sample=0;sample<values.Length;sample++)
                    if(!float.IsFinite(values[sample])||(sample>=WaterFlow.Count&&values[sample]<0))
                        throw new InvalidDataException("Invalid saved water sample.");
                frames.Add(new WaterFrame{x=x,z=z,samples=Convert.ToBase64String(bytes)});
            }
            if(stream.ReadByte()!=-1||Convert.ToBase64String(hash.Hash)!=checksum)
                throw new InvalidDataException("Saved water is damaged. Try its previous copy.");
            return frames.ToArray();
        }

        static bool ValidName(string name)=>!string.IsNullOrWhiteSpace(name)&&name.Length<=NameLimit&&
            name.IndexOfAny(new[]{'\r','\n','\t','\0'})<0;

        static Header ReadHeader(ZipArchive zip)
        {
            var header=JsonUtility.FromJson<Header>(Encoding.UTF8.GetString(ReadEntry(zip,"info.json",4096)));
            if(header==null||header.format is not (1 or Format)||!ValidName(header.name)||header.utcTicks<=0||
                header.utcTicks>DateTime.MaxValue.Ticks||string.IsNullOrEmpty(header.sha256))
                throw new InvalidDataException("This save has an invalid or unsupported header.");
            if(header.format==Format&&string.IsNullOrEmpty(header.waterSha256))
                throw new InvalidDataException("This save is missing its water checksum.");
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
