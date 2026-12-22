using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed class JurisdictionMap
    {
        [Serializable] public struct Vertex
        {
            public double x,z;
            public MapPoint Point=>new(x,z);
        }

        [Serializable] public sealed class Border { public Vertex[] points; }

        [Serializable] public sealed class AreaDefinition
        {
            public string id,name;
            public bool city;
            public bool countySeat;
            public string countyId,settlementType,siteReason;
            public Vertex label;
            // Rings reference a border by one-based index. Negative indices reverse it.
            public int[] ring;
        }

        [Serializable] public sealed class Definition
        {
            public string mapId;
            public float zoomScale=1;
            public Border[] borders;
            public AreaDefinition[] areas;
        }

        public sealed class Area
        {
            public readonly string Id,Name;
            public readonly bool IsCity;
            // Survey roles belong to the jurisdiction. Live population and
            // development stages belong to the town occupying its land.
            public readonly bool IsCountySeat;
            public readonly string CountyId,SettlementType,SiteReason;
            public readonly MapPoint Label;
            public readonly IReadOnlyList<int> Ring;
            public readonly IReadOnlyList<MapPoint> Perimeter;
            public readonly double SquareMiles;
            internal const float PhaseLobe2=.27f,PhaseLobe3=.17f;
            internal const float PhaseCoreBoost=1.8f,PhaseTransitionEnd=.5f;
            internal const float PhaseCoreStart=.075f,PhaseCoreEnd=.15f;
            internal readonly float PhaseAngle;
            // The survey can be shared by several games. Only a private copy of
            // a developed city ever receives a live, per-simulation phase field.
            internal sealed class Activity
            {
                internal volatile TownSimulation.PhaseField Field;
            }
            internal Activity LocalActivity;
            internal Area WithActivity()
            {
                var copy=(Area)MemberwiseClone();
                copy.LocalActivity=new Activity();
                return copy;
            }
            internal readonly double minX,minZ,maxX,maxZ;
            internal TerrainMap.SampleArea SampleBounds=>new(
                (int)Math.Floor(minX/TerrainMap.Spacing),(int)Math.Floor(minZ/TerrainMap.Spacing),
                (int)Math.Ceiling(maxX/TerrainMap.Spacing),(int)Math.Ceiling(maxZ/TerrainMap.Spacing));

            internal Area(AreaDefinition definition,MapPoint[] perimeter)
            {
                Id=definition.id;Name=definition.name;IsCity=definition.city;Label=definition.label.Point;
                IsCountySeat=definition.countySeat;
                CountyId=definition.countyId;
                SettlementType=definition.settlementType;
                SiteReason=definition.siteReason;
                if(IsCity)
                {
                    uint key=2166136261u;
                    foreach(char c in Id)key=unchecked((key^c)*16777619u);
                    PhaseAngle=FarmPlotGeometry.Roll(key)*Mathf.PI*2;
                }
                Ring=Array.AsReadOnly(definition.ring);
                Perimeter=Array.AsReadOnly(perimeter);
                minX=maxX=perimeter[0].X;minZ=maxZ=perimeter[0].Z;
                double area=0;
                for(int i=1;i<perimeter.Length;i++)
                {
                    var a=perimeter[i-1];var b=perimeter[i];
                    area+=(a.X-perimeter[0].X)*(b.Z-perimeter[0].Z)-(b.X-perimeter[0].X)*(a.Z-perimeter[0].Z);
                    minX=Math.Min(minX,b.X);minZ=Math.Min(minZ,b.Z);
                    maxX=Math.Max(maxX,b.X);maxZ=Math.Max(maxZ,b.Z);
                }
                SquareMiles=Math.Abs(area)*.5/(1609.344*1609.344);
            }

            internal AreaDefinition Describe(int border)=>new(){id=Id,name=Name,city=true,
                countyId=CountyId,countySeat=IsCountySeat,settlementType=SettlementType,siteReason=SiteReason,
                label=new Vertex{x=Label.X,z=Label.Z},ring=new[]{border}};

            // A new outline never mutates the seed catalog or its shared county edges.
            internal Area WithOutline(FarmVertex[] outline)
            {
                if(outline==null||outline.Length==0)return this;
                var points=new MapPoint[outline.Length+1];
                for(int i=0;i<outline.Length;i++)points[i]=outline[i].Point;
                points[^1]=points[0];
                return new Area(Describe(1),points);
            }

            public bool Contains(MapPoint point,bool includeEdge=true)
            {
                if(point.X<minX||point.X>maxX||point.Z<minZ||point.Z>maxZ)return false;
                return Contains(Perimeter,point,includeEdge);
            }

            // State and county edges share this exact point-on-edge convention.
            internal static bool Contains(IReadOnlyList<MapPoint> perimeter,MapPoint point,bool includeEdge)
            {
                bool inside=false;
                for(int i=1;i<perimeter.Count;i++)
                {
                    var a=perimeter[i-1];var b=perimeter[i];
                    if(OnEdge(a,b,point))return includeEdge;
                    if((a.Z>point.Z)!=(b.Z>point.Z)&&point.X<(b.X-a.X)*(point.Z-a.Z)/(b.Z-a.Z)+a.X)
                        inside=!inside;
                }
                return inside;
            }

            internal bool ContainsSegment(MapPoint a,MapPoint b)
            {
                if(!Contains(a)||!Contains(b)||!Contains(new MapPoint((a.X+b.X)*.5,(a.Z+b.Z)*.5)))return false;
                for(int i=1;i<Perimeter.Count;i++)
                {
                    var c=Perimeter[i-1];var d=Perimeter[i];
                    if(Cross(a,b,c)*Cross(a,b,d)<0&&Cross(c,d,a)*Cross(c,d,b)<0)return false;
                }
                return true;
            }

            static double EdgeDistanceSquared(MapPoint p,MapPoint a,MapPoint b)
            {
                double x=b.X-a.X,z=b.Z-a.Z,length=x*x+z*z;
                double t=length>0?Math.Clamp(((p.X-a.X)*x+(p.Z-a.Z)*z)/length,0,1):0;
                double dx=p.X-a.X-x*t,dz=p.Z-a.Z-z*t;
                return dx*dx+dz*dz;
            }

            internal bool NearEdge(MapPoint point,float radius)
            {
                double limit=radius*radius;
                for(int i=1;i<Perimeter.Count;i++)
                    if(EdgeDistanceSquared(point,Perimeter[i-1],Perimeter[i])<=limit)return true;
                return false;
            }

            // Sample inside municipal limits at the frontage on the proposed side of the street.
            // The overlay uses the same edge distance, angular coefficients and city seed.
            internal float SettlementPhase(MapPoint point)
            {
                double nearest=double.PositiveInfinity;
                for(int i=1;i<Perimeter.Count;i++)
                    nearest=Math.Min(nearest,EdgeDistanceSquared(point,Perimeter[i-1],Perimeter[i]));
                double x=point.X-Label.X,z=point.Z-Label.Z,angle=Math.Atan2(z,x);
                double reach=1+PhaseLobe2*Math.Sin(2*angle+PhaseAngle)+PhaseLobe3*Math.Sin(3*angle-PhaseAngle);
                double radius=Math.Sqrt(x*x+z*z);
                float phase=(float)(radius/Math.Max(.0001,radius+Math.Sqrt(nearest)*reach));
                // Keep neighboring lots at the very center close in size. Shift
                // to suburban lots at roughly half the old radius, then ease
                // back to the original curve by the midpoint.
                float inner=Mathf.Max(0,1-phase/PhaseTransitionEnd);
                float ramp=Mathf.SmoothStep(0,1,Mathf.InverseLerp(PhaseCoreStart,PhaseCoreEnd,phase));
                phase*=1+PhaseCoreBoost*ramp*inner*inner;
                var field=LocalActivity?.Field;
                return field==null?phase:phase/(1+field.Sample(point));
            }

            internal bool Overlaps(Area other)
            {
                if(minX>=other.maxX||maxX<=other.minX||minZ>=other.maxZ||maxZ<=other.minZ)return false;
                if(Contains(other.Label,false)||other.Contains(Label,false))return true;
                for(int i=1;i<Perimeter.Count;i++)
                {
                    var a=Perimeter[i-1];var b=Perimeter[i];
                    if(other.Contains(a,false))return true;
                    for(int j=1;j<other.Perimeter.Count;j++)
                    {
                        var c=other.Perimeter[j-1];var d=other.Perimeter[j];
                        if(Cross(a,b,c)*Cross(a,b,d)<0&&Cross(c,d,a)*Cross(c,d,b)<0)return true;
                    }
                }
                foreach(var point in other.Perimeter)if(Contains(point,false))return true;
                return false;
            }
        }

        static JurisdictionMap cedarCoast,legacyCedarCoast;
        readonly Definition definition;
        readonly double extent;
        readonly Dictionary<string,Area> byId=new(StringComparer.Ordinal);
        readonly Dictionary<string,Area> seats=new(StringComparer.Ordinal);
        readonly Dictionary<string,IReadOnlyList<Area>> neighbors=new(StringComparer.Ordinal);
        public readonly IReadOnlyList<Area> Areas;
        readonly IReadOnlyList<Area> surveyCounties;
        public string MapId=>definition.mapId;
        public float ZoomScale=>definition.zoomScale;

        public static JurisdictionMap CedarCoast()=>cedarCoast??=Load("CedarCoastBoundaryDemo");

        internal static JurisdictionMap UpgradeCedarCoast(Definition definition)
        {
            var saved=new JurisdictionMap(definition);
            if(saved.MapId!="cedar-coast"||saved.Areas.Count is <2 or >3||saved.ZoomScale!=1)return saved;
            var previous=legacyCedarCoast??=Load("CedarCoastBoundaries");
            var current=CedarCoast();
            foreach(var area in saved.Areas)
            {
                var original=area.IsCity?current.Find("rosewood"):previous.Find(area.Id);
                if(original==null||area.Id!=original.Id||area.Name!=original.Name||
                    area.Perimeter.Count!=original.Perimeter.Count||!Same(area.Label,original.Label))return saved;
                for(int i=0;i<area.Perimeter.Count;i++)
                    if(!Same(area.Perimeter[i],original.Perimeter[i]))return saved;
            }
            return current;
        }

        static JurisdictionMap Load(string name)
        {
            var resource=Resources.Load<TextAsset>(name);
            if(!resource)throw new InvalidOperationException("Missing jurisdiction map resource: "+name);
            return new JurisdictionMap(JsonUtility.FromJson<Definition>(resource.text));
        }

        internal Definition Export()=>definition;
        internal Area TownLimits(int id,MapPoint center,double halfSize=200)
        {
            var existing=CityAt(center);
            if(existing!=null)return existing;
            double west=Math.Max(0,center.X-halfSize),east=Math.Min(extent,center.X+halfSize);
            double south=Math.Max(0,center.Z-halfSize),north=Math.Min(extent,center.Z+halfSize);
            var label=new Vertex{x=(west+east)*.5,z=(south+north)*.5};
            return new Area(new AreaDefinition{id="town-"+id,name="Town "+id,city=true,label=label,ring=Array.Empty<int>()},
                new[]{new MapPoint(west,south),new MapPoint(east,south),new MapPoint(east,north),
                    new MapPoint(west,north),new MapPoint(west,south)});
        }

        internal JurisdictionMap WithFoundedTowns(IEnumerable<TownSimulation.Town> towns)
        {
            List<Border> borders=null;
            List<AreaDefinition> areas=null;
            foreach(var town in towns)
            {
                var area=town.Limits;
                var original=Find(area.Id);
                if(original==area)continue;
                borders??=new List<Border>(definition.borders);
                areas??=new List<AreaDefinition>(definition.areas);
                var points=new Vertex[area.Perimeter.Count];
                for(int i=0;i<points.Length;i++)points[i]=new Vertex{x=area.Perimeter[i].X,z=area.Perimeter[i].Z};
                borders.Add(new Border{points=points});
                if(original==null)areas.Add(area.Describe(borders.Count));
                else areas[areas.FindIndex(item=>item.id==area.Id)]=area.Describe(borders.Count);
            }
            if(areas==null)return this;
            var result=new JurisdictionMap(new Definition{mapId=MapId,zoomScale=ZoomScale,
                borders=borders.ToArray(),areas=areas.ToArray()},derived:true);
            foreach(var town in towns)result.Find(town.Limits.Id).LocalActivity=town.Limits.LocalActivity;
            return result;
        }
        public string ToJson()=>JsonUtility.ToJson(definition);

        internal JurisdictionMap(Definition definition,bool derived=false)
        {
            if(definition==null||string.IsNullOrWhiteSpace(definition.mapId)||definition.mapId.Length>80||
                !float.IsFinite(definition.zoomScale)||definition.zoomScale<=0||definition.borders==null||
                definition.areas==null||!derived&&(definition.borders.Length>4096||definition.areas.Length>512))
                throw new ArgumentException("Invalid jurisdiction map.");
            this.definition=definition;
            extent=WorldRecipe.TryParse(definition.mapId,out var recipe)?recipe.ExtentMetres:TerrainMap.Extent;
            foreach(var border in definition.borders)
            {
                if(border?.points==null||border.points.Length<2||border.points.Length>8192)
                    throw new ArgumentException("Invalid border geometry.");
                foreach(var point in border.points)if(!InMap(point.Point))throw new ArgumentException("Invalid border point.");
            }

            var areas=new List<Area>(definition.areas.Length);
            foreach(var item in definition.areas)
            {
                if(item==null||string.IsNullOrWhiteSpace(item.id)||item.id.Length>80||
                    string.IsNullOrWhiteSpace(item.name)||item.name.Length>80||
                    !InMap(item.label.Point)||item.ring==null||item.ring.Length==0||item.ring.Length>4096)
                    throw new ArgumentException("Invalid jurisdiction.");
                var points=new List<MapPoint>();
                foreach(int index in item.ring)
                {
                    if(index==0||index < -definition.borders.Length||index>definition.borders.Length)
                        throw new ArgumentException("A jurisdiction references an unknown border.");
                    var border=definition.borders[Math.Abs(index)-1].points;
                    var first=border[index>0?0:border.Length-1].Point;
                    if(points.Count>0&&!Same(points[^1],first))throw new ArgumentException("A border ring has a gap.");
                    int start=points.Count==0?0:1;
                    for(int i=start;i<border.Length;i++)points.Add(border[index>0?i:border.Length-1-i].Point);
                    if(points.Count>16000)throw new ArgumentException("A jurisdiction has too many boundary points.");
                }
                if(points.Count<4||!Same(points[0],points[^1]))throw new ArgumentException("A jurisdiction ring is open.");
                var area=new Area(item,points.ToArray());
                if(area.SquareMiles<=0||!area.Contains(area.Label,false)||!byId.TryAdd(area.Id,area))
                    throw new ArgumentException("Invalid jurisdiction perimeter, label or duplicate ID.");
                areas.Add(area);
            }
            foreach(var area in areas)
            {
                if(!area.IsCountySeat)continue;
                if(!area.IsCity||Find(area.CountyId) is not {IsCity:false} county||
                    !county.Contains(area.Label,false)||!seats.TryAdd(county.Id,area))
                    throw new ArgumentException("Invalid or duplicate county seat.");
            }
            // For PCW8, resolve an exact boundary hit in the same order as
            // the state survey. Keep the public catalog and legacy picks unchanged.
            if(recipe?.version>=8)surveyCounties=areas.FindAll(area=>!area.IsCity);
            areas.Sort((a,b)=>string.CompareOrdinal(a.Id,b.Id));
            Areas=areas.AsReadOnly();
        }

        public IReadOnlyList<Vertex> BorderPoints(int index)=>definition.borders[index].points;
        public Area Find(string id)=>id!=null&&byId.TryGetValue(id,out var area)?area:null;
        public Area SeatOf(Area county)=>county!=null&&seats.TryGetValue(county.Id,out var seat)?seat:null;
        public Area CountyAt(MapPoint point)=>At(point,false);
        public Area CityAt(MapPoint point)=>At(point,true);

        Area At(MapPoint point,bool city)
        {
            foreach(var area in city?Areas:surveyCounties??Areas)
                if(area.IsCity==city&&area.Contains(point))return area;
            return null;
        }

        public IReadOnlyList<Area> RelatedAreas(Area area)
        {
            if(neighbors.TryGetValue(area.Id,out var cached))return cached;
            var related=new List<Area>();
            foreach(var other in Areas)if(area.IsCity!=other.IsCity&&area.Overlaps(other))related.Add(other);
            if(!area.IsCity&&seats.Count>0)related.Sort((a,b)=>string.CompareOrdinal(a.Name,b.Name));
            return neighbors[area.Id]=related.AsReadOnly();
        }

        static bool Same(MapPoint a,MapPoint b)=>a.X==b.X&&a.Z==b.Z;
        bool InMap(MapPoint p)=>double.IsFinite(p.X)&&double.IsFinite(p.Z)&&
            p.X>=0&&p.Z>=0&&p.X<=extent&&p.Z<=extent;
        internal static bool OnEdge(MapPoint a,MapPoint b,MapPoint point)=>
            Math.Abs(Cross(a,b,point))<.00001&&
            point.X>=Math.Min(a.X,b.X)&&point.X<=Math.Max(a.X,b.X)&&
            point.Z>=Math.Min(a.Z,b.Z)&&point.Z<=Math.Max(a.Z,b.Z);

        static double Cross(MapPoint a,MapPoint b,MapPoint c)=>(b.X-a.X)*(c.Z-a.Z)-(b.Z-a.Z)*(c.X-a.X);
    }
}
