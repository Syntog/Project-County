using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public enum BrushMode { Raise, Lower, Smooth, Flatten }

    public readonly struct MapPoint
    {
        public readonly double X, Z;
        public MapPoint(double x, double z) { X = x; Z = z; }
        public Vector3 RelativeTo(MapPoint origin, float elevation = 0) =>
            new((float)(X - origin.X), elevation, (float)(Z - origin.Z));
    }

    [Serializable]
    public sealed class GameState
    {
        public double seconds,focusX,focusZ;
        public int speed,resumeSpeed=1;
#if COUNTY_UNREAL
        public bool starterMarket,graniteNarrows,ownershipOverlay;
        internal const int MinimumPitch=-89;
#else
        internal const int MinimumPitch=18;
#endif
        public float range,heading,pitch;
        public bool contours,boundaries,framingRegion,roadOverlay,farmOverlay,cityPhases;
        public bool showFertility,structureOverlay,streetPlanOverlay,waterDepthOverlay,shorelineOverlay;
        public bool stateLines,settlementLines;
        public int planningMask,legendIndex,growthMask,growthLegend;

        internal bool Valid(double extent)=>seconds>=0&&seconds<=TimeSpan.MaxValue.TotalSeconds&&speed is 0 or 1 or 3 or 5 or 10&&
            resumeSpeed is 1 or 3 or 5 or 10&&
            planningMask is >=0 and <128&&legendIndex is >=0 and <7&&
            (planningMask==0||(planningMask&(1<<legendIndex))!=0)&&
            growthMask is >=0 and <64&&growthLegend is >=0 and <6&&
            (growthMask==0||(growthMask&(1<<growthLegend))!=0)&&
            focusX>=0&&focusX<=extent&&focusZ>=0&&focusZ<=extent&&
            range>=28&&range<=extent*128&&float.IsFinite(heading)&&pitch>=MinimumPitch&&pitch<=90;
    }

    public sealed class TerrainMap
    {
        public const int GeneratorVersion = 1;
        // Cedar Coast and PCW1-6 use the full grid. These constants define its
        // dimensions, not the bounds of the currently loaded world.
        public const double Extent = 1609344;
        public int RootLevel=>World?.Recipe.RootLevel??0;
        public int SampleCount=>Samples>>RootLevel;
        public double ExtentMetres=>World?.ExtentMetres??Extent;
        public const int Depth = 12;
        public const int TileResolution = 32;
        public const int Samples = (1 << Depth) * TileResolution;
        public const double Spacing = Extent / Samples;
        public const float MinHeight = -900, MaxHeight = 38000, LakeHeight = 56;
        const int ClassicMapVersion = 6, SeededMapVersion = 7, EconomyMapVersion = 9;
        const int RuralMapVersion = 10, SaveVersion = RuralMapVersion;
        const int SeededGenerator = 2;
        static readonly double Mid = Extent / 2;
        public static MapPoint Start {get;} = new(ShoreX(Mid) + 1680, Mid - 870);
        public static MapPoint LakeCenter {get;} = new(ShoreX(Mid) + 4500, Mid + 3700);

        public readonly struct SampleArea
        {
            public readonly int MinX, MinZ, MaxX, MaxZ;
            public SampleArea(int minX,int minZ,int maxX,int maxZ)
            { MinX=minX; MinZ=minZ; MaxX=maxX; MaxZ=maxZ; }
            public bool Overlaps(int x,int z,int size) =>
                MinX<=x+size && MinZ<=z+size && MaxX>=x && MaxZ>=z;
        }

        [Serializable] public struct SavedSample { public int x,z; public float height; }
        [Serializable] internal sealed class SaveFile
        {
            public string build;
            public int version, generator;
            public string worldCode;
#if COUNTY_UNREAL
            // Absent from early Unreal archives. Unity imports always use
            // the original settlement arithmetic, regardless of this field.
            public bool unitySettlementScores;
#endif
            public SavedSample[] samples;
            public WaterFrame[] water;
            public RoadRecord[] roads;
            public TownRecord[] towns;
#if COUNTY_ROAD_PLANNER
            public OwnershipRecord ownership;
#endif
            public RuralState rural;
            public Workplace[] workplaces;
            public int foundingCursor;
            public double foundingWait;
            public bool mapOnly;
            public FarmRecord[] farms;
            public JurisdictionMap.Definition jurisdictions;
            public bool automaticFarmsOff,starterRoadsInitialized;
            public GameState game;
            public bool manualRoadsOnly;
            public int nextRoadId,nextTownTurn;
            public FarmSimulation.SavedSchedule farmSchedule;
            [NonSerialized] internal JurisdictionMap validatedJurisdictions;
            [NonSerialized] internal GeneratedWorld validatedWorld;
        }

        sealed class Stroke
        {
            public readonly Dictionary<long,(float before,float after)> Samples = new();
            public SampleArea Bounds;
        }

        readonly Dictionary<long,float> edits = new();
        // The default long hash XORs X with Z, putting thousands of aligned
        // terrain samples in the same buckets. Mix each axis independently.
        sealed class GridKeys : IEqualityComparer<long>
        {
            public bool Equals(long a,long b)=>a==b;
            public int GetHashCode(long key)=>unchecked(X(key)*73856093^Z(key)*19349663);
        }
        internal static readonly IEqualityComparer<long> SampleKeys=new GridKeys();
        const int HeightPageSize=131072;
        Dictionary<long,float> baseSamples=new(SampleKeys),olderSamples=new(SampleKeys);
        readonly List<Stroke> undo = new(), redo = new();
        readonly List<(int x,int z,float height)> brush = new();
        Stroke active;
        public RoadNetwork Roads {get;}=new();
        public TownSimulation Towns {get;}
        public FarmSimulation Farms {get;}
        public LandSuitability Suitability {get;}
        public LandConversion ConversionPolicy=>World?.Recipe.conversion??LandConversion.Organic;
        public bool AutomaticFarmsEnabled {get;internal set;}
        internal bool ManualRoadsOnly {get;set;}
#if COUNTY_UNREAL
        // Identifies the sculpted Cedar Coast preset independently of the slot
        // name, including after the player removes all eight starting roads.
        internal bool GraniteNarrows {get;set;}
#endif
        internal bool StarterRoadsInitialized {get;set;}
        public JurisdictionMap Jurisdictions {get;private set;}
        internal JurisdictionMap BaseJurisdictions {get;private set;}
        public event Action<SampleArea> Changed;
        public event Action<SavedSample[]> Committed;
        public event Action Reloaded;
        public event Action WorldChanged;
        public GeneratedWorld World {get;private set;}
        public WorldAtlas Atlas=>World?.Atlas;
        public bool IsProcedural=>World!=null;
        public MapPoint StartingPoint=>World?.Start??Start;
        public float NaturalHeight(double x,double z)=>World?.Height(x,z)??BaseHeight(x,z);
        public float Woodland(double x,double z)=>World?.Woodland(x,z)??TreeDensity(x,z);
        public float Fertility(MapPoint point)=>World?.Fertility(point.X,point.Z)??-1;
        public byte WaterKind(double x,double z)=>WaterAt(x,z,out _);
        public float WaterLevel(double x,double z)
        {
            WaterAt(x,z,out float level);
            return level;
        }
        internal byte WaterAt(double x,double z,out float level)
        {
            if(World!=null)return World.WaterAt(x,z,out level);
            byte source=InitialWater(x,z);
            level=source==1?LakeHeight:WaterFlow.SeaLevel;
            return source==0?(byte)0:source==1?(byte)2:(byte)1;
        }

        // The code selects the generator before edits, roads or water are applied.
        // Reuse the preview verbatim when starting, and rebuild it on load or join.
#if COUNTY_UNREAL
        internal GeneratedWorld ResolveWorld(string code,bool legacy=false)=>ResolveWorld(code,World,legacy);
        static GeneratedWorld ResolveWorld(string code,GeneratedWorld current,bool legacy)
#else
        internal GeneratedWorld ResolveWorld(string code)=>ResolveWorld(code,World);
        static GeneratedWorld ResolveWorld(string code,GeneratedWorld current)
#endif
        {
            if(string.IsNullOrEmpty(code))return null;
#if COUNTY_UNREAL
            if(current!=null&&current.Recipe.LegacyUnrealSurvey!=legacy)current=null;
#endif
            if(current!=null&&current.Recipe.Code==code)return current;
            if(!WorldRecipe.TryParse(code,out var recipe)||recipe.Code!=code)
                throw new ArgumentException("Unsupported world seed.");
#if COUNTY_UNREAL
            recipe.LegacyUnrealSurvey=legacy;
#endif
            return GeneratedWorld.Generate(recipe);
        }

        void SetWorld(GeneratedWorld world)
        {
            if(World==world)return;
            World=world;
            Roads.ExtentMetres=ExtentMetres;
            Roads.RegionalAccess=world?.Recipe.regionalRoads==true;
            baseSamples.Clear();olderSamples.Clear();
            WorldChanged?.Invoke();
        }
        public int EditCount => edits.Count;
        public bool CanUndo => undo.Count > 0;
        public bool CanRedo => redo.Count > 0;

        public TerrainMap(JurisdictionMap jurisdictions=null,bool manualRoadsOnly=false,GeneratedWorld world=null)
        {
            ManualRoadsOnly=manualRoadsOnly;
            World=world;
            Roads.ExtentMetres=ExtentMetres;
            Roads.RegionalAccess=world?.Recipe.regionalRoads==true;
            Jurisdictions=BaseJurisdictions=jurisdictions??world?.Counties??JurisdictionMap.CedarCoast();
            Towns=new TownSimulation(this);
            Farms=new FarmSimulation(this);
            Suitability=new LandSuitability(this);
            Towns.WatchBlocks();
            Farms.LandChanged+=Towns.InvalidateReview;
            Towns.Changed+=town=>{if(Jurisdictions.Find(town.Limits.Id)==null)RebuildTownLimits();};
            Towns.BoundaryChanged+=RebuildTownLimits;
            Towns.Reset+=RebuildTownLimits;
            Roads.Changed+=(path,_)=>Changed?.Invoke(path.Area);
        }

        void RebuildTownLimits()=>Jurisdictions=BaseJurisdictions.WithFoundedTowns(Towns.Towns.Values);

        // Attach the completed spatial index before play. Saved and network maps
        // restore their actual roads, including any removals, through Replace.
        public void InstallRegionalRoads(RoadNetwork network)
        {
            if(network==null||network==Roads||Roads.Roads.Count!=0||StarterRoadsInitialized||
                World?.Recipe.regionalRoads!=true)throw new InvalidOperationException("Expected a fresh regional map.");
            StarterRoadsInitialized=true;
            Roads.Accept(network);
        }

        public static double ShoreX(double z)
        {
            double d=z-Mid;
            return 702000 + 67500*Math.Sin(d/212000) + 26000*Math.Sin(d/56000+.7) +
                7350*Math.Sin(d/8250) - 2950*Math.Sin(d/2940) + 370*Math.Sin(d/690);
        }

        static float Noise(double x,double z,double scale,double salt=0) =>
            Mathf.PerlinNoise((float)(x/scale+salt),(float)(z/scale+salt*.371));

        static float Hill(double x,double z,double cx,double cz,double rx,double rz,float height)
        {
            double dx=(x-cx)/rx, dz=(z-cz)/rz;
            return height*(float)Math.Exp(-(dx*dx+dz*dz));
        }

        public static float BaseHeight(double x,double z)
        {
            double shore=CoastDistance(x,z);
            if(shore < 0)
                return Mathf.Max(-780, (float)shore*.086f) + Mathf.Clamp01((float)(-shore/2000))*32*Noise(x,z,3100,8);
            float land = Mathf.SmoothStep(0,1,(float)(shore/2300));
            float inland = Mathf.SmoothStep(0,1,(float)((shore-13000)/190000));
            // PerlinNoise can dip below zero. A negative base raised to a fractional power creates a missing vertex.
            float uplands = 610*Mathf.Pow(Mathf.Max(0,Noise(x,z,42000,2)),2.5f) +
                950*Mathf.Pow(Mathf.Max(0,Noise(x,z,146000,28)),3.8f);
            float detail = Noise(x,z,4200,4)*48 + Noise(x,z,1000,14)*30 + Noise(x,z,180,22)*9;
            MapPoint lake=LakeCenter;
            float showcase=Hill(x,z,lake.X-1800,lake.Z+2800,1800,2100,260) +
                Hill(x,z,lake.X+1650,lake.Z-3250,1850,1380,360) +
                Hill(x,z,lake.X+5100,lake.Z+4500,3400,2300,510);
            float h=land*(detail+showcase+inland*uplands)+(float)Math.Min(shore*.033,22);
            double lakeDistance=LakeDistance(x,z);
            float bed=LakeHeight-12f-Mathf.Clamp01((float)(1-lakeDistance))*31;
            return Mathf.Lerp(bed,h,Mathf.SmoothStep(0,1,(float)((lakeDistance-.87)/.30)));
        }

        public static double CoastDistance(double x,double z) =>
            x-ShoreX(z)+(Noise(x,z,800,32)-.5)*196+(Noise(x,z,170,5)-.5)*34;

        public byte InitialWater(double x,double z)
        {
            if(World!=null)
            {
#if COUNTY_UNREAL
                if(Atlas.Lab is {} lab)
                {
                    // WaterFlow indexes sources differently from the atlas.
                    // Lakes and rivers both initialize at their sampled stage.
                    byte water=lab.WaterAt(x,z,out _,out float bed);
                    if(water==0)return 0;
                    if(water!=1)return 1;
                    return bed<WaterFlow.SeaLevel-10?(byte)2:(byte)3;
                }
#endif
                byte kind=WaterKind(x,z);
                if(kind==0)return 0;
                if(kind!=1)return 1;
                return NaturalHeight(x,z)<-10?(byte)2:(byte)3;
            }
            double distance=x-ShoreX(z);
            if(Math.Abs(distance)<250)
                distance+=(Noise(x,z,800,32)-.5)*196+(Noise(x,z,170,5)-.5)*34;
            if(distance<0)return distance < -125?(byte)2:(byte)3;
            if(Math.Abs(x-LakeCenter.X)>2100||Math.Abs(z-LakeCenter.Z)>1400||LakeDistance(x,z)>1.18)return 0;
            return BaseHeight(x,z)<LakeHeight?(byte)1:(byte)0;
        }

        public static double LakeDistance(double x,double z)
        {
            MapPoint lake=LakeCenter;
            double dx=(x-lake.X)/1550, dz=(z-lake.Z)/965;
            return Math.Sqrt(dx*dx+dz*dz)+(Noise(x,z,690,22)-.5)*.19;
        }

        public static float TreeDensity(double x,double z)
        {
            return Mathf.SmoothStep(0,1,(Noise(x,z,1370,42)-.36f)*3.3f) *
                Mathf.SmoothStep(0,1,(Noise(x,z,6900,16)-.26f)*4);
        }

        static long Key(int x,int z) => ((long)x << 32) | (uint)z;
        static int X(long key) => (int)(key >> 32);
        static int Z(long key) => (int)key;
        int ClampSample(int value) => Mathf.Clamp(value,0,SampleCount);
        public float Sample(int x,int z)
        {
            x=ClampSample(x); z=ClampSample(z);
            return Roads.Grade(x*Spacing,z*Spacing,GroundSample(x,z));
        }

        float GroundSample(int x,int z)
        {
            x=ClampSample(x);z=ClampSample(z);
            long key=Key(x,z);
            return edits.TryGetValue(key,out float h) ? h : BaseSample(key,x,z);
        }

        float BaseSample(long key,int x,int z)
        {
            if(baseSamples.TryGetValue(key,out float height))return height;
            // Keep the previous page warm when panning across a boundary.
            // Only untouched samples from this exact GeneratedWorld qualify.
            if(!olderSamples.TryGetValue(key,out height))height=NaturalHeight(x*Spacing,z*Spacing);
            if(baseSamples.Count>=HeightPageSize)
            {
                olderSamples.Clear();
                (baseSamples,olderSamples)=(olderSamples,baseSamples);
            }
            return baseSamples[key]=height;
        }

        internal float UneditedSample(int x,int z)=>BaseSample(Key(x,z),x,z);

        internal bool EditedAt(MapPoint point)
        {
            if(edits.Count==0)return false;
            int x=ClampSample((int)(point.X/Spacing)),z=ClampSample((int)(point.Z/Spacing));
            int nextX=ClampSample(x+1),nextZ=ClampSample(z+1);
            return edits.ContainsKey(Key(x,z))||edits.ContainsKey(Key(nextX,z))||
                edits.ContainsKey(Key(x,nextZ))||edits.ContainsKey(Key(nextX,nextZ));
        }

        // The same four survey samples follow a wild tree through every tile
        // level, save and guest replay. A cut beside a fill must not cancel it.
        // Roads, buildings and planted fields have their own saved footprints.
        internal bool ForestCleared(MapPoint point)
        {
            if(edits.Count==0)return false;
            double sx=point.X/Spacing,sz=point.Z/Spacing;
            int x=(int)sx,z=(int)sz;
            float tx=(float)(sx-x),tz=(float)(sz-z);
            const float disturbedDepth=.35f;
            return Mathf.Lerp(Mathf.Lerp(Change(x,z),Change(x+1,z),tx),
                Mathf.Lerp(Change(x,z+1),Change(x+1,z+1),tx),tz)>=disturbedDepth;

            float Change(int i,int j)
            {
                long key=Key(i,j);
                return edits.TryGetValue(key,out float height)?Math.Abs(height-BaseSample(key,i,j)):0;
            }
        }

        public float Height(MapPoint point)=>Height(point,true);
        internal float Height(MapPoint point,Dictionary<long,float> samples)=>Height(point,true,samples);
        internal float GroundHeight(MapPoint point)=>Height(point,false);

#if COUNTY_UNREAL
        // Bridge tiles can supply an already sampled TL8 bed. Interpolate
        // only the player's changes, so a channel narrower than the edit
        // grid still has its original depth between survey points.
        internal float LabHeight(MapPoint point,float ground,bool graded=true)
        {
            if(edits.Count!=0)
            {
                double sx=point.X/Spacing,sz=point.Z/Spacing;
                int x=(int)sx,z=(int)sz;
                float u=(float)(sx-x),v=(float)(sz-z);
                if(u==0&&v==0)
                {
                    if(edits.TryGetValue(Key(x,z),out float edited))ground=edited;
                }
                else
                {
                    float delta=Mathf.Lerp(Mathf.Lerp(Change(x,z),Change(x+1,z),u),
                        Mathf.Lerp(Change(x,z+1),Change(x+1,z+1),u),v);
                    ground=Math.Clamp(ground+delta,MinHeight,MaxHeight);
                }
            }
            return graded?Roads.Grade(point.X,point.Z,ground):ground;

            float Change(int i,int j)
            {
                long key=Key(i,j);
                return edits.TryGetValue(key,out float height)?height-BaseSample(key,i,j):0;
            }
        }

#endif
        float Height(MapPoint point,bool graded,Dictionary<long,float> samples=null)
        {
#if COUNTY_UNREAL
            if(Atlas?.Lab is {} lab)
            {
                var p=new MapPoint(Math.Clamp(point.X,0,ExtentMetres),Math.Clamp(point.Z,0,ExtentMetres));
                return LabHeight(p,lab.Height(p.X,p.Z),graded);
            }
#endif
            double sx=Math.Max(0,Math.Min(SampleCount,point.X/Spacing)), sz=Math.Max(0,Math.Min(SampleCount,point.Z/Spacing));
            int x=(int)sx,z=(int)sz;
            float tx=(float)(sx-x),tz=(float)(sz-z);
            if(!graded)
                return Mathf.Lerp(Mathf.Lerp(GroundSample(x,z),GroundSample(x+1,z),tx),
                    Mathf.Lerp(GroundSample(x,z+1),GroundSample(x+1,z+1),tx),tz);
            if(samples!=null)
                return Mathf.Lerp(Mathf.Lerp(Cached(x,z),Cached(x+1,z),tx),Mathf.Lerp(Cached(x,z+1),Cached(x+1,z+1),tx),tz);
            return Mathf.Lerp(Mathf.Lerp(Sample(x,z),Sample(x+1,z),tx),Mathf.Lerp(Sample(x,z+1),Sample(x+1,z+1),tx),tz);

            float Cached(int sx,int sz)
            {
                long key=Key(sx,sz);
                if(!samples.TryGetValue(key,out float height))samples.Add(key,height=Sample(sx,sz));
                return height;
            }
        }

        public Vector2 Gradient(MapPoint point)=>Gradient(point,Spacing,true);
        internal Vector2 GroundGradient(MapPoint point,double radius)=>Gradient(point,radius,false);

        Vector2 Gradient(MapPoint point,double radius,bool graded)
        {
            return new Vector2(
                Height(new MapPoint(point.X+radius,point.Z),graded)-Height(new MapPoint(point.X-radius,point.Z),graded),
                Height(new MapPoint(point.X,point.Z+radius),graded)-Height(new MapPoint(point.X,point.Z-radius),graded)
            ) / (float)(2*radius);
        }

        public void BeginStroke()
        {
            if(active!=null) EndStroke();
            active=new Stroke();
        }

        void Write(int x,int z,float value)
        {
            long key=Key(x,z);
            if(value==BaseSample(key,x,z)) edits.Remove(key);
            else edits[key]=value;
        }

        public void Dab(MapPoint center,float radius,float strength,float seconds,BrushMode mode,float target) =>
            ApplyDab(center,radius,strength,seconds,mode,target,true);

        internal void ReplayDab(MapPoint center,float radius,float strength,float seconds,BrushMode mode,float target) =>
            ApplyDab(center,radius,strength,seconds,mode,target,false);

        void ApplyDab(MapPoint center,float radius,float strength,float seconds,BrushMode mode,float target,bool record)
        {
            if(record&&active==null) throw new InvalidOperationException("Begin the terrain stroke before applying a brush.");
            int x0=ClampSample((int)Math.Ceiling((center.X-radius)/Spacing));
            int x1=ClampSample((int)Math.Floor((center.X+radius)/Spacing));
            int z0=ClampSample((int)Math.Ceiling((center.Z-radius)/Spacing));
            int z1=ClampSample((int)Math.Floor((center.Z+radius)/Spacing));
            double radiusSquared=radius*radius;
            int span=Mathf.Max(1,Mathf.RoundToInt(radius*.12f/(float)Spacing));
            brush.Clear();
            for(int z=z0;z<=z1;z++)
            for(int x=x0;x<=x1;x++)
            {
                double dx=x*Spacing-center.X,dz=z*Spacing-center.Z;
                double squared=dx*dx+dz*dz;
                if(squared>=radiusSquared)continue;
                float weight=Mathf.SmoothStep(1,0,(float)Math.Sqrt(squared/radiusSquared));
                float original=GroundSample(x,z);
                float change;
                if(mode==BrushMode.Smooth)
                {
                    float average=(GroundSample(x-span,z)+GroundSample(x+span,z)+GroundSample(x,z-span)+GroundSample(x,z+span))*.25f;
                    change=Mathf.Lerp(original,average,1-Mathf.Exp(-strength*seconds*8*weight));
                }
                else if(mode==BrushMode.Flatten)
                    change=Mathf.Lerp(original,target,1-Mathf.Exp(-strength*seconds*7*weight));
                else
                    change=original+strength*seconds*weight*(mode==BrushMode.Raise?1:-1)*Mathf.Max(45,radius*.82f);
                change=Mathf.Clamp(change,MinHeight,MaxHeight);
                if(change==original)continue;
                if(record)
                {
                    long key=Key(x,z);
                    if(active.Samples.TryGetValue(key,out var history))original=history.before;
                    active.Samples[key]=(original,change);
                }
                brush.Add((x,z,change));
            }
            if(brush.Count==0)return;
            foreach(var sample in brush)Write(sample.x,sample.z,sample.height);
            var area=new SampleArea(x0,z0,x1,z1);
            if(record)
            {
                var prior=active.Bounds;
                active.Bounds=active.Samples.Count==brush.Count?area:new SampleArea(
                    Math.Min(x0,prior.MinX),Math.Min(z0,prior.MinZ),Math.Max(x1,prior.MaxX),Math.Max(z1,prior.MaxZ));
            }
            Changed?.Invoke(area);
        }

        public void EndStroke() => EndStroke(true);

        internal void EndStroke(bool publish)
        {
            if(active==null)return;
            if(active.Samples.Count>0)
            {
                undo.Add(active);
                if(undo.Count>48)undo.RemoveAt(0);
                redo.Clear();
                if(publish)Publish(active,false);
            }
            active=null;
        }

        public bool Undo() => ApplyHistory(undo,redo,true);
        public bool Redo() => ApplyHistory(redo,undo,false);
        bool ApplyHistory(List<Stroke> from,List<Stroke> to,bool backward)
        {
            EndStroke();
            if(from.Count==0)return false;
            Stroke stroke=from[^1];
            from.RemoveAt(from.Count-1);
            foreach(var (key,value) in stroke.Samples)
                Write(X(key),Z(key),backward?value.before:value.after);
            to.Add(stroke);
            Changed?.Invoke(stroke.Bounds);
            Publish(stroke,backward);
            return true;
        }

        void Publish(Stroke stroke,bool backward)
        {
            if(Committed==null)return;
            var samples=new SavedSample[stroke.Samples.Count];
            int i=0;
            foreach(var (key,change) in stroke.Samples)
                samples[i++]=new SavedSample{x=X(key),z=Z(key),height=backward?change.before:change.after};
            Committed(samples);
        }

        internal SavedSample[] LocalEdits(SampleArea area)
        {
            if(edits.Count==0)return Array.Empty<SavedSample>();
            var samples=new List<SavedSample>();
            int left=ClampSample(area.MinX-3),right=ClampSample(area.MaxX+3);
            int bottom=ClampSample(area.MinZ-3),top=ClampSample(area.MaxZ+3);
            if(edits.Count<(long)(right-left+1)*(top-bottom+1))
            {
                foreach(var (key,h) in edits)
                {
                    int x=X(key),z=Z(key);
                    if(x>=left&&x<=right&&z>=bottom&&z<=top)samples.Add(new SavedSample{x=x,z=z,height=h});
                }
            }
            else
                for(int z=bottom;z<=top;z++)
                for(int x=left;x<=right;x++)
                    if(edits.TryGetValue(Key(x,z),out float h))samples.Add(new SavedSample{x=x,z=z,height=h});
            return samples.ToArray();
        }

        public SavedSample[] Export()
        {
            var samples=new SavedSample[edits.Count];
            int i=0;
            foreach(var (key,height) in edits)samples[i++]=new SavedSample{x=X(key),z=Z(key),height=height};
            return samples;
        }

        internal void ReplaceRemote(JurisdictionMap jurisdictions,bool automaticFarmsOff=true,
            bool starterRoadsInitialized=false,GeneratedWorld world=null,double seconds=0,int foundingCursor=0,double foundingWait=0,
            RuralState rural=null)
        {
            SetWorld(world);
            Jurisdictions=BaseJurisdictions=jurisdictions;
            AutomaticFarmsEnabled=!automaticFarmsOff;
            StarterRoadsInitialized=starterRoadsInitialized;
            active=null;
            undo.Clear();redo.Clear();edits.Clear();
            Roads.Replace(null);
            Towns.Replace(null,seconds,0,null,foundingCursor,foundingWait,rural);
            Farms.Replace(null);
            Changed?.Invoke(new SampleArea(0,0,SampleCount,SampleCount));
        }

        internal void ApplyRemote(SavedSample[] samples)
        {
            if(samples.Length==0)return;
            int minX=SampleCount,minZ=SampleCount,maxX=0,maxZ=0;
            foreach(var sample in samples)
            {
                if(sample.x<0||sample.z<0||sample.x>SampleCount||sample.z>SampleCount||
                    !float.IsFinite(sample.height)||sample.height<MinHeight||sample.height>MaxHeight)
                    throw new ArgumentException("Invalid remote elevation.");
                Write(sample.x,sample.z,sample.height);
                minX=Math.Min(minX,sample.x);minZ=Math.Min(minZ,sample.z);
                maxX=Math.Max(maxX,sample.x);maxZ=Math.Max(maxZ,sample.z);
            }
            Changed?.Invoke(new SampleArea(minX,minZ,maxX,maxZ));
        }

        public void Save(string path,WaterFrame[] water=null)
        {
            EndStroke();
            string temporary=path+".tmp";
            File.WriteAllText(temporary,CreateSave(water));
            if(File.Exists(path))File.Replace(temporary,path,null);
            else File.Move(temporary,path);
        }

        internal string CreateSave(WaterFrame[] water,GameState game=null)
        {
            if(game!=null&&!game.Valid(ExtentMetres))throw new InvalidDataException("Cannot save an invalid camera or simulation clock.");
            // Reserve the older terrain-only formats for maps without simulation data.
            var towns=Towns.Export();
            var rural=Towns.ExportRural();
            bool needsRural=rural.properties.Length>0||!rural.enabled||rural.cursor!=0;
            bool needsEconomy=Towns.Workplaces.Count!=0||Array.Exists(towns,t=>t.automatic);
            var file=new SaveFile { version=game!=null||needsEconomy||needsRural?SaveVersion:IsProcedural?SeededMapVersion:ClassicMapVersion,
                generator=IsProcedural?SeededGenerator:GeneratorVersion,worldCode=World?.Recipe.Code,
#if COUNTY_UNREAL
                unitySettlementScores=World?.Recipe.LegacyUnrealSurvey==false,
#endif
                samples=Export(),water=water,roads=Roads.Export(),
                jurisdictions=IsProcedural?null:BaseJurisdictions.Export(),towns=towns,farms=Farms.Export(),
#if COUNTY_ROAD_PLANNER
                ownership=Towns.ExportOwnership(),
#endif
                mapOnly=game==null,workplaces=Towns.ExportWorkplaces(),rural=rural,
                foundingCursor=Towns.FoundingCursor,foundingWait=Towns.FoundingWait,
                automaticFarmsOff=!AutomaticFarmsEnabled,starterRoadsInitialized=StarterRoadsInitialized };
            if(game!=null)
            {
                file.build=GameSaves.Build;
                file.game=game;
                file.manualRoadsOnly=ManualRoadsOnly;
                file.nextRoadId=Roads.NextId;
                file.nextTownTurn=Towns.NextTurn;
                file.farmSchedule=Farms.ExportSchedule();
            }
            return JsonUtility.ToJson(file);
        }

        public WaterFrame[] Load(string path)=>LoadSave(ParseSave(File.ReadAllText(path),this));

#if COUNTY_UNREAL
        internal static SaveFile ParseSave(string json,TerrainMap current=null,bool importingUnity=false,string archiveBuild=null)
#else
        internal static SaveFile ParseSave(string json,TerrainMap current=null)
#endif
        {
            SaveFile file=JsonUtility.FromJson<SaveFile>(json);
            if(file==null||file.version<1||file.version>SaveVersion||file.samples==null)
                throw new InvalidDataException("This map save uses an unsupported format or landscape version.");
            bool seeded=!string.IsNullOrEmpty(file.worldCode);
#if COUNTY_UNREAL
            if(importingUnity)
            {
                if(!seeded||file.version!=SaveVersion||file.mapOnly||file.game==null)
                    throw new InvalidDataException("Import requires a complete seeded PCW game from a supported Unity build.");
                if(file.game.pitch<18)
                    throw new InvalidDataException("The Unity save contains an invalid camera angle.");
                if(file.build!=archiveBuild)
                    throw new InvalidDataException("The Unity map and archive build IDs do not match.");
            }
#endif
            if(seeded ? file.generator!=SeededGenerator||file.version<SeededMapVersion : file.generator!=GeneratorVersion)
                throw new InvalidDataException("This save uses an unsupported world generator.");
            // Validate against the incoming recipe, even when switching to a larger map.
            WorldRecipe recipe=null;
            if(seeded&&(!WorldRecipe.TryParse(file.worldCode,out recipe)||recipe.Code!=file.worldCode))
                throw new InvalidDataException("Unsupported world seed.");
#if COUNTY_UNREAL
            if(importingUnity&&recipe?.version>20)
                throw new InvalidDataException("Unity saves support up to PCW20.");
            if(importingUnity&&archiveBuild==null&&recipe?.version!=6)
                throw new InvalidDataException("Only PCW6 worlds are supported for Unity format 2.");
#endif
            double extent=recipe?.ExtentMetres??Extent;
            int sampleCount=Samples>>(recipe?.RootLevel??0);
            // Version 7 denotes seeded terrain exports and early Cedar Coast full games.
            // The Cedar Coast economy preview also used v8 for standalone maps. It
            // wrote workplaces but had no next-road counter or game state.
            bool preview=file.version==8&&!seeded&&file.nextRoadId==0&&file.workplaces!=null;
            if(file.version<=ClassicMapVersion||file.version==SeededMapVersion&&seeded||
                preview||file.version>=EconomyMapVersion&&file.mapOnly)
            {
                file.game=null;
                file.nextRoadId=1;
                file.nextTownTurn=0;
                file.farmSchedule=null;
            }
            else
            {
#if COUNTY_UNREAL
                if(!importingUnity)
#endif
                if(file.version!=SaveVersion||file.build!=GameSaves.Build)
                    throw new InvalidDataException(GameSaves.Incompatible);
                if(file.game==null||!file.game.Valid(extent))
                    throw new InvalidDataException("The save contains an invalid camera or simulation clock.");
                if(file.roads==null||file.towns==null||file.farms==null||
                    file.nextRoadId<1||file.nextTownTurn<0||file.nextTownTurn>=Math.Max(1,file.towns.Length)||
                    file.farmSchedule==null||!file.farmSchedule.Valid(file.nextRoadId,file.farms.Length,extent))
                    throw new InvalidDataException("The save contains invalid simulation progress.");
            }
            var keys=new HashSet<long>();
            foreach(SavedSample sample in file.samples)
            {
                if(sample.x<0 || sample.x>sampleCount || sample.z<0 || sample.z>sampleCount ||
                    !float.IsFinite(sample.height) || sample.height<MinHeight || sample.height>MaxHeight||
                    !keys.Add(Key(sample.x,sample.z)))
                    throw new InvalidDataException("The map save contains an invalid elevation sample.");
            }
            var roadIds=new HashSet<int>();
            if(file.roads!=null)foreach(RoadRecord road in file.roads)
                if(!RoadNetwork.ValidRecord(road,extent)||!roadIds.Add(road.id)||file.game!=null&&road.id>=file.nextRoadId)
                    throw new InvalidDataException("The map save contains an invalid road segment.");
#if COUNTY_ROAD_PLANNER
            if(!TownSimulation.ValidOwnership(file.ownership,extent))throw new InvalidDataException("Invalid land ownership records.");
#endif
            if(!TownSimulation.ValidSnapshot(file.towns,extent))throw new InvalidDataException("The map save contains an invalid town.");
            if(!FarmSimulation.ValidSnapshot(file.farms,extent))throw new InvalidDataException("The map save contains invalid farm properties.");
            // Unity can instantiate a missing reference with every field zeroed.
            // Older maps should start with the normal rural growth defaults.
            if(file.version<RuralMapVersion)file.rural=null;
            else if(file.rural==null||!TownSimulation.ValidRural(file.rural,roadIds,extent))
                throw new InvalidDataException("The map save contains invalid rural properties or growth progress.");
            if(!ValidFounding(file.foundingCursor,file.foundingWait)||
                !TownSimulation.ValidWorkplaces(file.workplaces,roadIds,file.towns,file.farms,extent))
                throw new InvalidDataException("The map save contains invalid workplaces or settlement progress.");
            if(!TownSimulation.RuralClaimsFit(file.rural,file.towns,file.workplaces,file.farms))
                throw new InvalidDataException("A rural property overlaps other occupied land.");
            if(!WaterFrame.ValidSnapshot(file.water,sampleCount/WaterFlow.Side))throw new InvalidDataException("The map save contains invalid water data.");
#if COUNTY_UNREAL
            file.validatedWorld=ResolveWorld(file.worldCode,current?.World,!importingUnity&&!file.unitySettlementScores);
#else
            file.validatedWorld=ResolveWorld(file.worldCode,current?.World);
#endif
            file.validatedJurisdictions=file.validatedWorld?.Counties??
                (file.version==1?JurisdictionMap.CedarCoast():JurisdictionMap.UpgradeCedarCoast(file.jurisdictions));
            if(!TownSimulation.ValidBoundaries(file.validatedJurisdictions,file.towns))
                throw new InvalidDataException("The save contains conflicting municipal boundaries.");
            return file;
        }

        internal static bool ValidFounding(int cursor,double wait)=>
            cursor>=0&&double.IsFinite(wait)&&wait is >=0 and <=3600;

        internal WaterFrame[] LoadSave(SaveFile file,Action beforeReloaded=null)
        {
            if(file?.validatedJurisdictions==null)throw new InvalidDataException("The map save was not validated.");
            SetWorld(file.validatedWorld);
#if COUNTY_UNREAL
            GraniteNarrows=!IsProcedural&&file.game?.graniteNarrows==true;
#endif
            active=null;
            undo.Clear();redo.Clear();edits.Clear();
            foreach(var sample in file.samples)edits.Add(Key(sample.x,sample.z),sample.height);
            Jurisdictions=BaseJurisdictions=file.validatedJurisdictions;
            AutomaticFarmsEnabled=!file.automaticFarmsOff;
            StarterRoadsInitialized=file.starterRoadsInitialized;
            if(file.game!=null)ManualRoadsOnly=file.manualRoadsOnly;
            Roads.Replace(file.roads,file.nextRoadId);
            double seconds=file.game?.seconds??0;
            Towns.Replace(file.towns,seconds,file.nextTownTurn,file.workplaces,file.foundingCursor,file.foundingWait,file.rural);
#if COUNTY_ROAD_PLANNER
            Towns.RestoreOwnership(file.ownership);
#endif
            Farms.Replace(file.farms,seconds,file.farmSchedule);
            Towns.RefreshEconomy();
            Changed?.Invoke(new SampleArea(0,0,SampleCount,SampleCount));
            // This redraw is not a player edit. Resume each saved survey on
            // the same review, including completed surveys with no candidates.
            if(file.towns!=null)foreach(var record in file.towns)
                Towns.Towns[record.id].PlanDirty=!record.planSurveyed;
            beforeReloaded?.Invoke();
            Reloaded?.Invoke();
            return file.water;
        }
    }
}
