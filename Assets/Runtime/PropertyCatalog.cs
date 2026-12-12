using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // Text assets keep new objects data-only. Parse once, bake only the models actually used.
    internal sealed class PropertyCatalog
    {
        internal enum Zone
        {
            front,side,rear,large,farm,shared,garden,patio,drive,trade,pool,water,rim,
            spring,summer,autumn,winter
        }

        internal sealed class Model
        {
            internal readonly string Name;
            internal readonly Zone Location;
            internal readonly Vector3 Size;
            internal readonly string Parts;
            internal readonly string Collection;
            PropertyGeometry geometry;
            internal PropertyGeometry Geometry=>geometry??=new PropertyGeometry(Size,Parts);

            internal Model(Zone zone,string name,Vector3 size,string parts,string collection)
            {
                Name=name;Location=zone;Size=size;Parts=parts;Collection=collection;
            }
        }

        static PropertyCatalog instance;
        internal static PropertyCatalog Current=>instance??=new PropertyCatalog();
        internal readonly List<Model> All=new();
        readonly Dictionary<Zone,List<Model>> groups=new();
        internal IReadOnlyList<Model> In(Zone zone)=>groups[zone];

        internal PropertyCatalog():this(ReadAsset){}

        static string ReadAsset(string source)
        {
            var asset=Resources.Load<TextAsset>(source);
            if(!asset)throw new InvalidOperationException("Missing property catalog "+source);
            return asset.text;
        }

        internal PropertyCatalog(Func<string,string> read)
        {
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(Zone zone in Enum.GetValues(typeof(Zone)))groups.Add(zone,new List<Model>());
            foreach(string source in new[]{"PropsHome","PropsOutdoor","PropsGarden","PropsFarm"})
            {
                int lineNumber=0;
                foreach(string raw in read(source).Split('\n'))
                {
                    lineNumber++;
                    string line=raw.Trim();
                    if(line.Length==0||line[0]=='#')continue;
                    string[] fields=line.Split('|');
                    if(fields.Length!=4||!Enum.TryParse(fields[0],out Zone zone)||!groups.ContainsKey(zone)||
                        string.IsNullOrWhiteSpace(fields[1])||!names.Add(fields[1])||string.IsNullOrWhiteSpace(fields[3]))
                        throw new FormatException($"Invalid or duplicate property entry in {source} line {lineNumber}");
                    var size=fields[2].Split(' ',StringSplitOptions.RemoveEmptyEntries);
                    if(size.Length!=3)throw new FormatException("Expected width depth height for "+fields[1]);
                    float Metres(string value)
                    {
                        if(float.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out float n)&&n>0&&n<=60)return n;
                        throw new FormatException("Invalid size for "+fields[1]);
                    }
                    var model=new Model(zone,fields[1],new Vector3(Metres(size[0]),Metres(size[2]),Metres(size[1])),fields[3],source);
                    groups[zone].Add(model);
                    All.Add(model);
                }
            }
        }

#if UNITY_EDITOR
        [UnityEditor.MenuItem("Project County/Verify Property Catalog")]
        public static void Verify()
        {
            var catalog=new PropertyCatalog();
            var shapes=new Dictionary<string,string>();
            foreach(Zone zone in Enum.GetValues(typeof(Zone)))
                if(catalog.In(zone).Count==0)throw new InvalidOperationException($"No props for {zone}");
            foreach(var model in catalog.All)
            {
                // Reordering parts or changing just the palette is not a new design.
                var parts=model.Parts.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                for(int i=0;i<parts.Length;i++)
                    parts[i]=parts[i].Remove(char.IsLower(parts[i][0])?1:0,1);
                Array.Sort(parts,StringComparer.Ordinal);
                string key=string.Join(" ",parts);
                if(shapes.TryGetValue(key,out string previous))
                    throw new InvalidOperationException($"Same geometry for {previous} and {model.Name}");
                shapes.Add(key,model.Name);
                var mesh=model.Geometry;
                float lowest=float.PositiveInfinity;
                foreach(var point in mesh.Points)
                {
                    if(!float.IsFinite(point.sqrMagnitude)||Mathf.Abs(point.x)>model.Size.x*.5f+.001f||
                        Mathf.Abs(point.z)>model.Size.z*.5f+.001f||point.y>model.Size.y+.001f)
                        throw new InvalidOperationException("Out of bounds vertex in "+model.Name);
                    lowest=Mathf.Min(lowest,point.y);
                }
                if(Mathf.Abs(lowest)>.001f)throw new InvalidOperationException("Incorrect ground level in "+model.Name);
                for(int i=0;i<mesh.Indices.Length;i+=3)
                {
                    Vector3 a=mesh.Points[mesh.Indices[i]],b=mesh.Points[mesh.Indices[i+1]],c=mesh.Points[mesh.Indices[i+2]];
                    if(Vector3.Cross(b-a,c-a).sqrMagnitude==0)
                        throw new InvalidOperationException("Degenerate face in "+model.Name);
                }
            }
            Debug.Log($"Verified {catalog.All.Count} property models.");
        }
#endif
    }
}
