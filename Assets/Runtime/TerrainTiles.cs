using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    public sealed class TerrainTiles : IDisposable
    {
        readonly struct Tile : IEquatable<Tile>
        {
            public readonly int X, Z, Level;
            public int Step => 1 << (TerrainMap.Depth-Level);
            public int Size => Step*TerrainMap.TileResolution;
            public Tile(int x,int z,int level) { X=x; Z=z; Level=level; }
            public bool Equals(Tile other) => X==other.X && Z==other.Z && Level==other.Level;
            public override bool Equals(object obj) => obj is Tile other && Equals(other);
            public override int GetHashCode() => (X*397^Z)*397^Level;
        }

        sealed class Surface
        {
            public GameObject Root;
            public MeshFilter Land, Water;
            public bool Coast, Ocean, Lake;
            public (int south,int east,int north,int west) Seams;
            public (float sw,float se,float nw,float ne,(int,int,int,int) strides) Corners;
            public bool Dirty;
            public int LastUsed;
            public int LastMeshBuildFrame;
            public bool CropsDirty=true;
            public Texture2D Crops,CropEdges,CityParcels;
            public bool CityParcelsDirty=true;
            public Vector4 CityGrid;
            public Vector4 CropGrid;
            public float CropSegmentRange;
            public int Revision;
            public bool RoadCoverageDirty=true,HasRoad;
            public GroundScatter.Patch Details;
        }

        sealed class TileBuild
        {
            public Tile Tile;
            public (int south,int east,int north,int west) Seams;
            public (float sw,float se,float nw,float ne,(int,int,int,int) strides) Corners;
            public Mesh Land,Water;
            public int Revision;
        }

        readonly Transform root;
        readonly TerrainMap map;
        readonly Material ground, water;
        readonly Texture2D surfaceDetail;
        Texture2D worldCover,shoreDistance,waterCoverage;
        StreamTextures streamTextures;
        GroundScatter scatter;
        readonly ForestRenderer forest;
        internal bool HideForest {get;set;}
        internal int ForestCount=>forest?.Count??0;
        internal int CanopyCount=>forest?.CanopyCount??0;
        internal int ForestGroups=>forest?.Groups??0;
        internal int ForestTriangles=>forest?.Triangles??0;
        internal int ForestDraws=>forest?.Draws??0;
        internal int ForestShadows=>forest?.Shadows??0;
        internal int ForestCasters=>forest?.Casters??0;
        internal int ForestShadowTriangles=>forest?.SunTriangles??0;
        int AtlasStride=>map.SampleCount/WorldAtlas.Size;
        const int LastShoreStep=8;
        readonly MaterialPropertyBlock tileProperties=new();
        readonly Dictionary<Tile,Surface> tiles = new();
        readonly HashSet<Tile> displayed = new(), next = new();
        readonly HashSet<Tile> refined = new(), refining = new();
        bool progressive;
        readonly List<Tile> stale = new();
        readonly List<(Tile tile,double priority)> splits=new();
        readonly Queue<TileBuild> pending=new();
        readonly List<TileBuild> prepared=new();
        readonly Dictionary<long,int> joinSteps=new(TerrainMap.SampleKeys);
        readonly Dictionary<long,float> heightStencil=new(TerrainMap.SampleKeys);
        readonly Plane[] viewPlanes=new Plane[6];
        readonly Stack<Mesh> freeMeshes=new();
        const int MeshReserve=16,InactiveTiles=192;
        MapPoint plannedFocus;
        float plannedDistance;
        bool hasView;
        readonly Func<int,int,float> readCover;
        const int SheetPitch=TerrainMap.TileResolution+3;
        readonly Vector2[] sheetLevels=new Vector2[SheetPitch*SheetPitch];
        const int GridCount=(TerrainMap.TileResolution+1)*(TerrainMap.TileResolution+1);
        readonly Vector3[] sheetVertices=new Vector3[GridCount];
        readonly Color[] sheetColors=new Color[GridCount];
        readonly List<int> sheetTriangles=new(6*TerrainMap.TileResolution*TerrainMap.TileResolution);
        readonly List<Vector3> planeVertices=new();
        readonly List<Color> planeColors=new();

        // Generate runs serially. Mesh setters copy the data, so prepared
        // tiles only need to retain their meshes between frames.
        sealed class LandBuffers
        {
            public readonly Vector3[] Points,Normals,Work;
            public readonly Vector4[] Masks;
            public readonly Vector2[] Blend;
            public readonly Color32[] Cover;
            public readonly int[] Triangles;
            public LandBuffers(bool centres)
            {
                const int n=TerrainMap.TileResolution;
                int size=GridCount+4*n+(centres?n*n:0);
                Points=new Vector3[size];Normals=new Vector3[size];Work=new Vector3[size];
                Masks=new Vector4[size];Blend=new Vector2[size];Cover=new Color32[size];
                Triangles=new int[((centres?2:1)*n*n+4*n)*6];
            }
        }
        readonly LandBuffers regularGrid=new(false),fineGrid=new(true);
        MapPoint origin;
        int frame;
        bool staging;
        int nearbyRefreshes;
        // Topology may stream continuously. Give freshly cut approaches a
        // chance to appear before distant tiles, still at one mesh per frame.
        bool RefreshNearby(MapPoint focus)
        {
            Tile closest=default;
            double best=1200*1200;
            foreach(var tile in displayed)
            {
                if(!tiles[tile].Dirty)continue;
                double span=tile.Size*TerrainMap.Spacing;
                double dx=AxisDistance(focus.X,tile.X*TerrainMap.Spacing,span);
                double dz=AxisDistance(focus.Z,tile.Z*TerrainMap.Spacing,span);
                if(dx*dx+dz*dz>=best)continue;
                best=dx*dx+dz*dz;
                closest=tile;
            }
            if(best>=1200*1200)return false;
            var build=Plan(closest);
            Generate(build);
            Apply(build);
            return true;
        }
        public int VisibleCount => displayed.Count;
        public int LastMeshBuildCount {get;private set;}
        public bool Contours { set => ground.SetFloat("_Contours",value?1:0); }
        public bool Fertility { set => ground.SetFloat("_Fertility",value?1:0); }
        internal readonly SuitabilityOverlay SurveyOverlay;
        internal Material Ground=>ground;
        internal int GroundInstances=>scatter?.Count??0;
        internal int GroundTriangles=>scatter?.Triangles??0;

        public TerrainTiles(Transform root,TerrainMap map,WaterWorld liveWater=null)
        {
            this.root=root;this.map=map;
            if(Application.isPlaying&&SystemInfo.supportsInstancing)forest=new ForestRenderer(map,liveWater);
            readCover=MeshSample;
            ground=new Material(Resources.Load<Shader>("CountyLand"));
            SurveyOverlay=new SuitabilityOverlay(map,ground);
            surfaceDetail=MakeSurfaceDetail();
            ground.SetTexture("_Detail",surfaceDetail);
            ground.SetFloat("_SeaLevel",WaterFlow.SeaLevel);
            water=new Material(Resources.Load<Shader>("CountyWater"));
            map.WorldChanged+=ResetWorld;
            ResetWorld();
            map.Changed+=Invalidate;
            map.Roads.Changed+=RoadChanged;
            map.Roads.Reset+=RoadsReset;
            map.Towns.ParcelSurfaceChanged+=RefreshCityParcels;
            map.Towns.Reset+=ResetCityParcels;
            map.Farms.LandChanged+=RefreshFarm;
            map.Farms.Reset+=ResetFarms;
        }

        void ResetWorld()
        {
            // Loading a save and joining a host may reuse the TerrainMap.
            // Never publish a previously prepared tile into the new world.
            CancelPlan();
            foreach(var surface in tiles.Values)DestroySurface(surface);
            tiles.Clear();displayed.Clear();next.Clear();
            joinSteps.Clear();heightStencil.Clear();
            refined.Clear();refining.Clear();
            progressive=map.World?.Recipe.version>=15;
            ground.SetFloat("_Progressive",progressive?1:0);
            ground.SetFloat("_Valleys",map.World?.Shores?.Valleys!=null?1:0);
            int seed=progressive?map.World.Recipe.seed:0;
            ground.SetVector("_ReliefOffset",new Vector4(seed%251,seed/251%251,0,0));
            DestroyGeometry(worldCover);
            DestroyGeometry(shoreDistance);
            DestroyGeometry(waterCoverage);
            worldCover=map.IsProcedural?MakeWorldCover(map.Atlas):null;
            ground.SetFloat("_MapExtent",(float)map.ExtentMetres);
            forest?.Reset();
            water.SetFloat("_MapExtent",(float)map.ExtentMetres);
            var shores=map.World?.Shores;
            streamTextures?.Dispose();
            streamTextures=StreamTextures.Bind(shores?.Streams,ground,water);
            ground.SetFloat("_Alpine",map.Atlas?.Alpine==true?1:0);
            shoreDistance=shores!=null?MakeShoreDistance(shores):null;
            waterCoverage=shores!=null?MakeWaterCoverage(map.World):null;
            // Share one shelf texture with the simulated pages and the
            // background sheet, just like the water origin and page mask.
            bool shelf=map.World?.Coasts!=null;
            Shader.SetGlobalFloat("_CountyShelfScale",shelf?1/(float)map.ExtentMetres:0);
            Shader.SetGlobalTexture("_CountyShelf",shelf?waterCoverage:null);
            ground.SetTexture("_ShoreDistance",shoreDistance);
            ground.SetTexture("_WaterCoverage",waterCoverage);
            ground.SetFloat("_SmoothShores",shoreDistance?1:0);
            water.SetTexture("_ShoreDistance",shoreDistance);
            water.SetFloat("_SmoothShores",shoreDistance?1:0);
            ground.SetTexture("_WorldCover",worldCover);
            ground.SetFloat("_Procedural",map.IsProcedural?1:0);
            ground.SetFloat("_HighPeaks",map.Atlas?.HighPeaks==true?1:0);
        }

        // Match ShoreSample, including the texel centres. Averaging signed
        // distances into mips would erase channels narrower than a pixel.
        static Texture2D MakeShoreDistance(WorldShorelines shores)
        {
            const int n=WorldShorelines.Resolution;
            var texture=new Texture2D(n,n,TextureFormat.R8,false,true){
                name="Shore distance",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            texture.SetPixelData(shores.Distance,0);
            texture.Apply(false,true);
            return texture;
        }

        // At world scale filter wet area from the same field as the preview.
        static Texture2D MakeWaterCoverage(GeneratedWorld world)
        {
            const int n=WorldAtlas.Size;
            var shores=world.Shores;
            var coasts=world.Coasts;
            var texture=new Texture2D(n,n,coasts==null?TextureFormat.R8:TextureFormat.RGBA32,true,true){
                name="Regional water coverage",filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp};
            if(coasts==null)
            {
                var pixels=texture.GetPixelData<byte>(0);
                for(int i=0;i<n*n;i++)pixels[i]=shores.Coverage(i);
            }
            else
            {
                // Preserve red exactly. Green identifies the bank and rock
                // fraction, blue is marsh. Filter shelf depth by wet area.
                var pixels=texture.GetPixelData<Color32>(0);
                var a=world.Atlas;
                for(int i=0;i<n*n;i++)
                {
                    byte area=shores.Coverage(i);
                    var bank=coasts.At(i);
                    float depth=a.Water[i]==1||a.Water[i]==2?Math.Max(0,a.Surface[i]-a.Ground[i]):0;
                    pixels[i]=new Color32(area,(byte)(64*bank.Weight+191*bank.Rock+.5f),
                        (byte)(255*bank.Marsh+.5f),(byte)(area*depth/(depth+42)+.5f));
                }
            }
            texture.Apply(true,true);
            return texture;
        }

        // Render the whole watershed from the atlas when the terrain mesh
        // is too sparse to contain a river or a small island. Near the camera
        // geometry and the simulation take over from this texture.
        static Texture2D MakeWorldCover(WorldAtlas atlas)
        {
            const int n=WorldAtlas.Size;
            var texture=new Texture2D(n,n,TextureFormat.RGBA32,true,true){
                name="Regional hydrology and soils",filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp};
            var pixels=texture.GetRawTextureData<Color32>();
            var h=atlas.Surface;
            for(int z=0,i=0;z<n;z++)
            for(int x=0;x<n;x++,i++)
            {
                if(atlas.Water[i]!=0)
                {
                    pixels[i]=new Color32(255,0,0,(byte)Math.Clamp((int)((h[i]-atlas.Ground[i])*7),0,255));
                    continue;
                }
                float light=atlas.MapTone(h[x==0?i:i-1])-atlas.MapTone(h[x==n-1?i:i+1])
                    +atlas.MapTone(h[z==n-1?i:i+n])-atlas.MapTone(h[z==0?i:i-n]);
                pixels[i]=new Color32(0,(byte)(atlas.Fertility[i]*255/100),
                    (byte)Math.Clamp((int)(atlas.MapTone(h[i])*(255f/3200)),0,255),
                    (byte)Math.Clamp((int)(146+light*.35f-atlas.Forest[i]*.65f),0,255));
            }
            texture.Apply(true,true);
            return texture;
        }

        static double AxisDistance(double coordinate,double minimum,double span) =>
            Math.Max(0,Math.Max(minimum-coordinate,coordinate-(minimum+span)));

        public static float MapViewBlend(float range,float pitch)=>
            Mathf.SmoothStep(0,1,Mathf.InverseLerp(65000,180000,range))*
            Mathf.SmoothStep(0,1,Mathf.InverseLerp(38,72,pitch));

        public void Update(MapPoint focus,MapPoint renderOrigin,float distance,float pitch=90,Camera camera=null)
        {
            frame++;
            if(map.IsProcedural)ground.SetFloat("_MapView",MapViewBlend(distance,pitch));
            if(progressive)ground.SetFloat("_TerrainRange",distance);
            bool fine=QualitySettings.GetQualityLevel()>=3;
            if(progressive)ground.SetFloat("_FineSurface",fine?1:0);
            LastMeshBuildCount=0;
            long deadline=Stopwatch.GetTimestamp()+Stopwatch.Frequency/240;
            bool moved=origin.X!=renderOrigin.X||origin.Z!=renderOrigin.Z;
            origin=renderOrigin;
            if(moved||frame==1)
            {
                Shader.SetGlobalVector("_CountyLandOrigin",new Vector4(
                    (float)origin.X,(float)origin.Z,(float)(origin.X%256),(float)(origin.Z%256)));
                foreach(var (tile,surface) in tiles)surface.Root.transform.localPosition=Anchor(tile);
            }
            // Keep a complete published mesh under the camera while the next
            // level streams. A teleport or large zoom makes the old queue
            // irrelevant. Small pans must still let a split finish.
            if(staging&&Obsolete(focus,distance))
            {
                CancelPlan();
                Prepare(focus,distance,camera);
            }
            else if(!staging)
            {
                if(nearbyRefreshes<2&&RefreshNearby(focus))nearbyRefreshes++;
                else {nearbyRefreshes=0;Prepare(focus,distance,camera);}
            }
            if(staging&&pending.Count>0)
            {
                var build=pending.Dequeue();
                Generate(build);
                prepared.Add(build);
            }
            // Publishing a split also reprojects the trees on its new surfaces.
            // Leave planting to the next frame. Preparing multiple meshes always
            // takes multiple frames, so continuous zooming still makes progress.
            bool batchSwap=staging&&pending.Count==0&&prepared.Count>1;
            if(staging&&pending.Count==0)Publish();

            int remaining=2;
            bool updatedCityParcels=false;
            foreach(var tile in displayed)
            {
                if(remaining==0||Stopwatch.GetTimestamp()>=deadline)break;
                Surface surface=tiles[tile];
                if(surface.CropsDirty)
                {
                    UpdateCrops(tile,surface);
                    remaining--;
                    continue;
                }
                if(!staging&&surface.Dirty&&LastMeshBuildCount==0)
                {
                    var build=Plan(tile);
                    Generate(build);
                    Apply(build);
                    break;
                }
                if(surface.CityParcelsDirty&&!updatedCityParcels)
                {
                    updatedCityParcels=UpdateCityParcels(tile,surface);
                    if(updatedCityParcels){remaining--;continue;}
                }
            }
            if(!HideForest&&camera&&distance<12000&&forest!=null)
            {
                forest.Begin(camera,origin,focus,distance,fine);
                foreach(var tile in displayed)
                {
                    if(tile.Step>16)continue;
                    var surface=tiles[tile];
                    forest.Submit(tile.X,tile.Z,tile.Step,surface.Land.sharedMesh,surface.LastMeshBuildFrame);
                }
                forest.Draw();
            }
            else forest?.Pause();
            if(progressive&&camera&&distance<1600&&SystemInfo.supportsInstancing)
            {
                scatter??=new GroundScatter(map);
                scatter.Begin(camera,origin,fine);
                // One topology change can expose several unplanted surfaces.
                // Draw every ready patch and plant just the closest missing one.
                // Recheck visibility next frame instead of retaining stale work.
                Tile nearest=default;
                Vector3 nearestAnchor=default;
                float best=float.PositiveInfinity;
                foreach(var tile in displayed)
                {
                    if(tile.Step!=1)continue;
                    var surface=tiles[tile];
                    if(surface.Dirty||!scatter.InView(tile.X,tile.Z,surface.Land.sharedMesh,
                        out var anchor,out float square))continue;
                    if(surface.Details!=null)scatter.Submit(anchor,surface.Details);
                    else if(square<best)
                    {
                        best=square;
                        nearest=tile;
                        nearestAnchor=anchor;
                    }
                }
                if(!batchSwap&&best<float.PositiveInfinity)
                {
                    var surface=tiles[nearest];
                    surface.Details=scatter.Plant(nearest.X,nearest.Z,surface.Land.sharedMesh);
                    scatter.Submit(nearestAnchor,surface.Details);
                }
                scatter.Draw();
            }
        }

        bool Obsolete(MapPoint focus,float distance)
        {
            double x=focus.X-plannedFocus.X,z=focus.Z-plannedFocus.Z;
            double reach=Math.Max(1600,plannedDistance*.75);
            return x*x+z*z>reach*reach||distance>plannedDistance*2.5f||distance*2.5f<plannedDistance;
        }

        void CancelPlan()
        {
            foreach(var build in prepared){Release(build.Land);Release(build.Water);}
            prepared.Clear();pending.Clear();joinSteps.Clear();
            staging=false;
        }

        void TrimTiles()
        {
            // One branch for every three additional leaves in the selected
            // quadtree. Protect all its ancestors and the previous complete
            // display until Publish switches both land and water together.
            int selected=next.Count+(next.Count-1)/3;
            bool pressure=tiles.Count>selected+InactiveTiles;
            if(!pressure&&frame%15!=0)return;
            stale.Clear();
            foreach(var (tile,surface) in tiles)
                if(surface.LastUsed!=frame&&!displayed.Contains(tile)&&(pressure||frame-surface.LastUsed>150))
                {
                    stale.Add(tile);
                    if(stale.Count==8)break;
                }
            foreach(Tile tile in stale)
            {
                DestroySurface(tiles[tile]);
                tiles.Remove(tile);
            }
        }

        void Prepare(MapPoint focus,float distance,Camera camera)
        {
            hasView=camera;
            if(hasView)GeometryUtility.CalculateFrustumPlanes(camera,viewPlanes);
            var rootTile=new Tile(0,0,map.RootLevel);
            Ensure(rootTile);
            next.Clear();splits.Clear();refining.Clear();
            Select(rootTile,focus,distance);
            if(splits.Count>0&&displayed.Count>0)
            {
                int best=0;
                for(int i=1;i<splits.Count;i++)if(splits[i].priority<splits[best].priority)best=i;
                Children(splits[best].tile,out var a,out var b,out var c,out var d);
                Ensure(a);Ensure(b);Ensure(c);Ensure(d);
                next.Clear();splits.Clear();refining.Clear();
                Select(rootTile,focus,distance);
            }
            TrimTiles();
            if(next.SetEquals(displayed))return;
            plannedFocus=focus;plannedDistance=distance;
            joinSteps.Clear();
            foreach(var tile in next)
            {
                var surface=tiles[tile];
                var seams=NeighborSteps(tile);
                var corners=CornerState(tile);
                if(!surface.Land.sharedMesh||surface.Dirty||surface.Seams!=seams||surface.Corners!=corners)
                    pending.Enqueue(new TileBuild{Tile=tile,Seams=seams,Corners=corners});
            }
            staging=true;
        }

        TileBuild Plan(Tile tile)=>new(){Tile=tile,Seams=NeighborSteps(tile),Corners=CornerState(tile)};

        void Generate(TileBuild build)
        {
            var surface=tiles[build.Tile];
            build.Revision=surface.Revision;
            build.Corners=CornerState(build.Tile);
            heightStencil.Clear();
            build.Land=Land(build.Tile,build.Seams,out var vertices);
            // Prepare the fields alongside each incoming terrain tile. Otherwise
            // publishing a new level exposes patches of bare ground for many frames.
            if(surface.CropsDirty&&!surface.Land.sharedMesh)UpdateCrops(build.Tile,surface);
            if(surface.Water)build.Water=map.IsProcedural?
                GeneratedWater(build.Tile,build.Seams,vertices):Water(build.Tile,surface,vertices);
            LastMeshBuildCount++;
        }

        void Apply(TileBuild build)
        {
            var surface=tiles[build.Tile];
            Replace(surface.Land,build.Land);
            surface.Details=null;
            if(surface.Water)Replace(surface.Water,build.Water);
            surface.Seams=build.Seams;
            surface.Corners=build.Corners;
            surface.Dirty=surface.Revision!=build.Revision;
            surface.LastMeshBuildFrame=frame;
        }

        void Publish()
        {
            foreach(var build in prepared)Apply(build);
            prepared.Clear();
            foreach(Tile tile in displayed)if(!next.Contains(tile))tiles[tile].Root.SetActive(false);
            foreach(Tile tile in next)if(!displayed.Contains(tile))tiles[tile].Root.SetActive(true);
            displayed.Clear();
            displayed.UnionWith(next);
            refined.Clear();
            refined.UnionWith(refining);
            staging=false;
        }

        void Ensure(Tile tile)
        {
            if(tiles.TryGetValue(tile,out Surface existing)){existing.LastUsed=frame;return;}
            var surface=new Surface {LastUsed=frame};
            Build(tile,surface);
            tiles.Add(tile,surface);
        }

        void Select(Tile tile,MapPoint focus,float distance)
        {
            Ensure(tile);
            double span=tile.Size*TerrainMap.Spacing;
            double dx=AxisDistance(focus.X,tile.X*TerrainMap.Spacing,span), dz=AxisDistance(focus.Z,tile.Z*TerrainMap.Spacing,span);
            double away=Math.Sqrt(dx*dx+dz*dz);
            double threshold=Math.Max(distance*.44,away*.68);
            var surface=tiles[tile];
            if(progressive)
            {
                // Ease from field to county to regional coverage. A change of
                // scale should not replace an entire ring of tiles at once.
                double county=Math.Clamp(Math.Max((distance-20000)/18000,(away-24000)/20000),0,1);
                double region=Math.Clamp(Math.Max((distance-90000)/40000,(away-72000)/30000),0,1);
                double local=Math.Max(distance*(.25-.01*county),away*(.48-.14*county));
                threshold=local+(threshold-local)*region;
            }
            else if(map.IsProcedural&&distance<32000&&away<40000)
                threshold=Math.Min(threshold,Math.Max(distance*.25,away*.48));
            else if(map.Atlas?.Alpine==true&&distance<120000&&away<90000)
                threshold=Math.Min(threshold,Math.Max(distance*.24,away*.34));
            if(surface.Coast)threshold=Math.Min(threshold,Math.Max(distance*.032,away*.15));
            if(surface.Lake)threshold=Math.Min(threshold,Math.Max(1600,away*.018));
            if(distance<18000&&away<Math.Max(3800,distance*1.6))
            {
                if(HasRoad(tile,surface))threshold=Math.Min(threshold,Math.Max(390,Math.Max(distance*.06,away*.13)));
            }
            // Use the last published hierarchy, never partially prepared tiles.
            // Crossing back over a split by a few pixels keeps the children.
            if(progressive&&refined.Contains(tile))threshold*=.85;
            if(tile.Level==TerrainMap.Depth || span<=threshold)
            { next.Add(tile);return; }
            Children(tile,out var a,out var b,out var c,out var d);
            if(!tiles.ContainsKey(a)||!tiles.ContainsKey(b)||!tiles.ContainsKey(c)||!tiles.ContainsKey(d))
            {
                double priority=away/Math.Max(400,distance*.4)+tile.Level*.45;
                if(hasView&&surface.Land.sharedMesh)
                {
                    var bounds=surface.Land.sharedMesh.bounds;
                    bounds.center+=Anchor(tile);
                    if(!GeometryUtility.TestPlanesAABB(viewPlanes,bounds))priority+=2;
                }
                splits.Add((tile,priority));
                next.Add(tile);
                return;
            }
            if(progressive)refining.Add(tile);
            Select(a,focus,distance);Select(b,focus,distance);
            Select(c,focus,distance);Select(d,focus,distance);
        }

        bool HasRoad(Tile tile,Surface surface)
        {
            if(surface.RoadCoverageDirty)
            {
                surface.HasRoad=map.Roads.Overlaps(tile.X,tile.Z,tile.Size);
                surface.RoadCoverageDirty=false;
            }
            return surface.HasRoad;
        }

        static void Children(Tile tile,out Tile a,out Tile b,out Tile c,out Tile d)
        {
            int h=tile.Size/2,level=tile.Level+1;
            a=new Tile(tile.X,tile.Z,level);
            b=new Tile(tile.X+h,tile.Z,level);
            c=new Tile(tile.X,tile.Z+h,level);
            d=new Tile(tile.X+h,tile.Z+h,level);
        }

        internal WorkshopRenderDiagnostics.TerrainState DiagnosticState(Plane[] frustum)
        {
            var visible=new List<WorkshopRenderDiagnostics.LandTile>();
            int visibleCount=0;
            foreach(var tile in displayed)
            {
                Surface surface=tiles[tile];
                if(!GeometryUtility.TestPlanesAABB(frustum,surface.Land.GetComponent<MeshRenderer>().bounds))continue;
                visibleCount++;
                if(visible.Count>=256)continue;
                Mesh waterMesh=surface.Water?surface.Water.sharedMesh:null;
                visible.Add(new WorkshopRenderDiagnostics.LandTile {
                    sampleX=tile.X,sampleZ=tile.Z,level=tile.Level,step=tile.Step,
                    sizeMeters=tile.Size*TerrainMap.Spacing,pendingHeightRebuild=surface.Dirty,
                    rebuiltThisFrame=surface.LastMeshBuildFrame==frame,pendingTreeRebuild=forest?.PendingPatches>0,
                    coast=surface.Coast,lake=surface.Lake,staticWaterVertices=waterMesh?waterMesh.vertexCount:0,
                    southStep=surface.Seams.south,eastStep=surface.Seams.east,
                    northStep=surface.Seams.north,westStep=surface.Seams.west
                });
            }
            return new WorkshopRenderDiagnostics.TerrainState {
                shader=ground.shader.name,staticWaterShader=water.shader.name,
                sampleSpacingMeters=TerrainMap.Spacing,maximumLevel=TerrainMap.Depth,
                activeTiles=displayed.Count,tilesInFrustum=visibleCount,meshesBuiltThisFrame=LastMeshBuildCount,
                pendingTopologyMeshes=pending.Count,tiles=visible.ToArray(),
                cachedForestPatches=forest?.CachedPatches??0,pendingForestPatches=forest?.PendingPatches??0,
                treeInstances=ForestCount,canopyCrowns=CanopyCount,
                forestShadowCasters=ForestCasters,forestShadowTriangles=ForestShadowTriangles,
                forestTriangles=ForestTriangles,forestDraws=ForestDraws
            };
        }

        internal void SetDiagnosticTints(bool enabled)
        {
            foreach(var tile in displayed)
                SetLandProperties(tile,tiles[tile],enabled);
        }

        void SetLandProperties(Tile tile,Surface surface,bool diagnostic=false)
        {
            var renderer=surface.Land.GetComponent<MeshRenderer>();
            if(!surface.Crops&&!surface.CityParcels&&!diagnostic){renderer.SetPropertyBlock(null);return;}
            tileProperties.Clear();
            if(surface.Crops)
            {
                tileProperties.SetTexture("_CountyFarmMask",surface.Crops);
                tileProperties.SetTexture("_CountyFarmEdges",surface.CropEdges);
                tileProperties.SetVector("_CountyFarmGrid",surface.CropGrid);
                tileProperties.SetFloat("_CountyFarmSegmentRange",surface.CropSegmentRange);
            }
            if(surface.CityParcels)
            {
                tileProperties.SetTexture("_CountyCityMask",surface.CityParcels);
                tileProperties.SetVector("_CountyCityGrid",surface.CityGrid);
            }
            if(diagnostic)tileProperties.SetVector("_CountyDiagnosticTile",new Vector4((float)(tile.Size*TerrainMap.Spacing),
                tile.Level,surface.Dirty?1:0,surface.LastMeshBuildFrame==frame?1:0));
            renderer.SetPropertyBlock(tileProperties);
        }

        void UpdateCrops(Tile tile,Surface surface)
        {
            surface.CropsDirty=false;
            if(tile.Level<8||!map.Farms.HasPlots)
            {
                ClearCrops();
                return;
            }
            const int resolution=128;
            const int width=resolution+2;
            double span=tile.Size*TerrainMap.Spacing;
            double left=tile.X*TerrainMap.Spacing,bottom=tile.Z*TerrainMap.Spacing;
            var pixels=FarmFieldMask.Bake(map.Farms,left,bottom,span,resolution,out var edges);
            if(pixels==null){ClearCrops();return;}
            if(!surface.Crops)surface.Crops=new Texture2D(width,width,TextureFormat.RGBA32,false,true){
                name="Farm field mask",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            if(!surface.CropEdges)surface.CropEdges=new Texture2D(width,width,TextureFormat.RGBA32,false,true){
                name="Farm field boundaries",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            surface.Crops.SetPixels32(pixels);
            surface.Crops.Apply(false);
            surface.CropEdges.SetPixels32(edges);
            surface.CropEdges.Apply(false);
            surface.CropGrid=new Vector4((float)(resolution/(span*width)),1f/width,(float)(span/resolution),
                FarmFieldMask.DistanceRange(span,resolution));
            surface.CropSegmentRange=FarmFieldMask.SegmentRange(span,resolution);
            SetLandProperties(tile,surface);

            void ClearCrops()
            {
                if(!surface.Crops)return;
                DestroyGeometry(surface.Crops);
                DestroyGeometry(surface.CropEdges);
                surface.Crops=null;
                surface.CropEdges=null;
                SetLandProperties(tile,surface);
            }
        }

        bool UpdateCityParcels(Tile tile,Surface surface)
        {
            surface.CityParcelsDirty=false;
            if(tile.Level<9)return false;
            const int resolution=128,width=resolution+2;
            double span=tile.Size*TerrainMap.Spacing;
            var pixels=FarmFieldMask.BakeCity(map.Towns,tile.X*TerrainMap.Spacing,tile.Z*TerrainMap.Spacing,span,resolution);
            if(pixels==null)
            {
                if(!surface.CityParcels)return false;
                DestroyGeometry(surface.CityParcels);
                surface.CityParcels=null;
                SetLandProperties(tile,surface);
                return true;
            }
            if(!surface.CityParcels)surface.CityParcels=new Texture2D(width,width,TextureFormat.RGBA32,false,true){
                name="City parcel surfaces",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            surface.CityParcels.SetPixels32(pixels);
            surface.CityParcels.Apply(false);
            surface.CityGrid=new Vector4((float)(resolution/(span*width)),1f/width,(float)(span/resolution),
                FarmFieldMask.DistanceRange(span,resolution));
            SetLandProperties(tile,surface);
            return true;
        }

        void RefreshCover(Tile tile,Surface surface)
        {
            if(!progressive||tile.Step>4)return;
            surface.Dirty=true;
            surface.Details=null;
            surface.Revision++;
        }

        void RefreshCityParcels(FarmBounds bounds)
        {
            forest?.Invalidate(bounds.Expanded(10).Samples);
            foreach(var (tile,surface) in tiles)
            {
                if(tile.Level<9)continue;
                var area=bounds.Expanded(Math.Max(8,tile.Step*TerrainMap.Spacing*.6)).Samples;
                if(!area.Overlaps(tile.X,tile.Z,tile.Size))continue;
                surface.CityParcelsDirty=true;
                RefreshCover(tile,surface);
            }
        }

        void ResetCityParcels()
        {
            forest?.Reset();
            foreach(var (tile,surface) in tiles)
            {
                surface.CityParcelsDirty=true;
                RefreshCover(tile,surface);
            }
        }

        void RefreshFarm(TerrainMap.SampleArea area)
        {
            forest?.Invalidate(area);
            foreach(var (tile,surface) in tiles)
            {
                if(!area.Overlaps(tile.X,tile.Z,tile.Size))continue;
                surface.CropsDirty=true;
                RefreshCover(tile,surface);
            }
        }

        void ResetFarms()
        {
            forest?.Reset();
            foreach(var (tile,surface) in tiles)
            {
                surface.CropsDirty=true;
                RefreshCover(tile,surface);
            }
        }

        internal void SetDiagnosticWaterDepthTest(int comparison)=>water.SetInt("_DepthTest",comparison);

        (int south,int east,int north,int west) NeighborSteps(Tile tile)
        {
            int x=tile.X,z=tile.Z,span=tile.Size,mid=span/2,step=tile.Step;
            return (Math.Max(step,StepAt(x+mid,z-1)),Math.Max(step,StepAt(x+span,z+mid)),
                Math.Max(step,StepAt(x+mid,z+span)),Math.Max(step,StepAt(x-1,z+mid)));
        }

        (float sw,float se,float nw,float ne,(int,int,int,int) strides) CornerState(Tile tile)
        {
            int x=tile.X,z=tile.Z,span=tile.Size;
            // A diagonal neighbor can change the normal stencil without
            // moving the shared corner or changing either edge length.
            var strides=progressive?(EdgeStride(x,z),EdgeStride(x+span,z),
                EdgeStride(x,z+span),EdgeStride(x+span,z+span)):default;
            return (JoinHeight(x,z,tile.Step),JoinHeight(x+span,z,tile.Step),
                JoinHeight(x,z+span,tile.Step),JoinHeight(x+span,z+span,tile.Step),strides);
        }

        int EdgeStride(int x,int z)=>Math.Max(Math.Max(StepAt(x-1,z-1),StepAt(x,z-1)),Math.Max(StepAt(x-1,z),StepAt(x,z)));

        float JoinHeight(int x,int z,int step)
        {
            int largest=EdgeStride(x,z);
            if(largest<=step)return map.Sample(x,z);
            int dx=x%largest,dz=z%largest;
            if(dx==0&&dz==0)return map.Sample(x,z);
            // A corner can lie inside a coarser edge. Its two endpoints may themselves meet a coarser tile.
            if(dx!=0)return Mathf.Lerp(JoinHeight(x-dx,z,largest),JoinHeight(x-dx+largest,z,largest),dx/(float)largest);
            return Mathf.Lerp(JoinHeight(x,z-dz,largest),JoinHeight(x,z-dz+largest,largest),dz/(float)largest);
        }

        int StepAt(int x,int z)
        {
            if(x<0||z<0||x>=map.SampleCount||z>=map.SampleCount)return 0;
            long key=((long)x<<32)|(uint)z;
            if(joinSteps.TryGetValue(key,out int found))return found;
            for(int level=map.RootLevel;level<=TerrainMap.Depth;level++)
            {
                int size=TerrainMap.Samples>>level;
                var candidate=new Tile(x/size*size,z/size*size,level);
                if(!next.Contains(candidate))continue;
                joinSteps.Add(key,candidate.Step);
                return candidate.Step;
            }
            return 0;
        }

        Vector3 Anchor(Tile tile) =>
            new MapPoint(tile.X*TerrainMap.Spacing,tile.Z*TerrainMap.Spacing).RelativeTo(origin);

        void Build(Tile tile,Surface surface)
        {
            var node=new GameObject("Terrain "+tile.Level+" / "+tile.X+" / "+tile.Z);
            node.SetActive(false);
            node.transform.SetParent(root,false);
            node.transform.localPosition=Anchor(tile);
            surface.Root=node;
            surface.Dirty=false;
            if(!map.IsProcedural)
            {
                double x=tile.X*TerrainMap.Spacing,z=tile.Z*TerrainMap.Spacing,span=tile.Size*TerrainMap.Spacing;
                double minShore=double.PositiveInfinity,maxShore=double.NegativeInfinity;
                for(int i=0;i<=8;i++)
                {
                    double shore=TerrainMap.ShoreX(z+i*span/8);
                    minShore=Math.Min(minShore,shore);
                    maxShore=Math.Max(maxShore,shore);
                }
                // Bound the coastline between samples using its largest possible slope.
                double margin=320+span*3.3/16;
                surface.Ocean=x<=maxShore+margin;
                surface.Coast=surface.Ocean&&x+span>=minShore-margin;
                MapPoint lake=TerrainMap.LakeCenter;
                surface.Lake=AxisDistance(lake.X,x,span)<=2000&&AxisDistance(lake.Z,z,span)<=1400;
            }
            surface.Land=AddMesh(node,null,ground,"Land");
            int waterStep=shoreDistance?LastShoreStep:AtlasStride-1;
            if(surface.Ocean||surface.Lake||map.IsProcedural&&tile.Step<=waterStep&&NearWater(tile))
                surface.Water=AddMesh(node,null,water,"Water");
        }

        bool NearWater(Tile tile)
        {
            const int n=WorldAtlas.Size;
            int x0=Math.Max(0,tile.X/AtlasStride-2),x1=Math.Min(n-1,(tile.X+tile.Size)/AtlasStride+2);
            int z0=Math.Max(0,tile.Z/AtlasStride-2),z1=Math.Min(n-1,(tile.Z+tile.Size)/AtlasStride+2);
            var network=map.World.Shores?.Streams;
            var kinds=map.Atlas.Water;
            for(int z=z0;z<=z1;z++)
            for(int x=x0;x<=x1;x++)
            {
                int i=z*n+x;
                if(kinds[i]!=0||network!=null&&network.Offsets[i]!=network.Offsets[i+1])return true;
            }
            return false;
        }

        static MeshFilter AddMesh(GameObject parent,Mesh mesh,Material material,string name)
        {
            var child=new GameObject(name,typeof(MeshFilter),typeof(MeshRenderer));
            child.transform.SetParent(parent.transform,false);
            child.GetComponent<MeshFilter>().sharedMesh=mesh;
            child.GetComponent<MeshRenderer>().sharedMaterial=material;
            return child.GetComponent<MeshFilter>();
        }

        Mesh Acquire(string name)
        {
            if(freeMeshes.Count==0)return new Mesh{name=name};
            var mesh=freeMeshes.Pop();
            // Mask, blend and water channels vary across levels and worlds.
            mesh.Clear(false);
            mesh.name=name;
            return mesh;
        }

        void Release(Mesh mesh)
        {
            if(!mesh)return;
            if(freeMeshes.Count<MeshReserve)freeMeshes.Push(mesh);
            else DestroyGeometry(mesh);
        }

        void Replace(MeshFilter filter,Mesh mesh)
        {
            var old=filter.sharedMesh;
            filter.sharedMesh=mesh;
            Release(old);
        }

        void DestroySurface(Surface surface)
        {
            surface.Root.SetActive(false);
            Replace(surface.Land,null);
            if(surface.Water)Replace(surface.Water,null);
            DestroyGeometry(surface.Crops);
            DestroyGeometry(surface.CropEdges);
            DestroyGeometry(surface.CityParcels);
            DestroyGeometry(surface.Root);
        }

        static void DestroyGeometry(Object resource)
        {
            if(!resource)return;
            if(Application.isPlaying)Object.Destroy(resource);
            else Object.DestroyImmediate(resource);
        }

        void Invalidate(TerrainMap.SampleArea area)
        {
            forest?.Invalidate(area);
            foreach(var (tile,surface) in tiles)
            {
                var seams=surface.Seams;
                int border=Math.Max(tile.Step,Math.Max(Math.Max(seams.south,seams.north),Math.Max(seams.east,seams.west)));
                if(progressive)border=Math.Max(4,border);
                if(!area.Overlaps(tile.X-border,tile.Z-border,tile.Size+2*border))continue;
                surface.Dirty=true;
                surface.Revision++;
            }
        }

        void RoadChanged(RoadNetwork.Path path,bool added)
        {
            var area=path.Area;
            foreach(var (tile,surface) in tiles)
                if(area.Overlaps(tile.X,tile.Z,tile.Size))surface.RoadCoverageDirty=true;
        }

        void RoadsReset()
        {
            forest?.Reset();
            foreach(var surface in tiles.Values)surface.RoadCoverageDirty=true;
        }

        Mesh Land(Tile tile,(int south,int east,int north,int west) seams,out Vector3[] vertices)
        {
            int n=TerrainMap.TileResolution,k=n+1,step=tile.Step;
            float meters=(float)(step*TerrainMap.Spacing);
            int topCount=k*k;
            int rimCount=4*n;
            bool centres=progressive&&step==1;
            var scratch=centres?fineGrid:regularGrid;
            vertices=scratch.Points;
            var normals=scratch.Normals;
            var cover=map.IsProcedural?scratch.Cover:null;
            var masks=progressive&&step<=8?scratch.Masks:null;
            var works=progressive&&step<=4?scratch.Work:null;
            var grading=new GroundWork(map,step);
            var triangles=scratch.Triangles;
            int at=0;
            for(int z=0;z<k;z++)
            for(int x=0;x<k;x++)
            {
                int sx=tile.X+x*step,sz=tile.Z+z*step, index=z*k+x;
                int horizontal=z==0?seams.south:z==n?seams.north:0;
                int vertical=x==0?seams.west:x==n?seams.east:0;
                // Fine edge vertices lie on the exact coarse edge segment, even across several LODs.
                int stride=Math.Max(step,Math.Max(horizontal,vertical));
                bool alongX=horizontal>=vertical;
                int remainder=(alongX?sx:sz)%stride;
                float height;
                if(progressive&&(horizontal!=0||vertical!=0))
                {
                    EdgeSample(sx,sz,step,out height,out normals[index]);
                }
                else if(remainder==0||stride==step)
                    SampleLand(sx,sz,stride,out height,out normals[index]);
                else
                {
                    int ax=alongX?sx-remainder:sx,az=alongX?sz:sz-remainder;
                    int bx=alongX?ax+stride:ax,bz=alongX?az:az+stride;
                    SampleLand(ax,az,stride,out _,out Vector3 an);
                    SampleLand(bx,bz,stride,out _,out Vector3 bn);
                    float a=JoinHeight(ax,az,stride),b=JoinHeight(bx,bz,stride);
                    float t=remainder/(float)stride;
                    height=Mathf.Lerp(a,b,t);
                    normals[index]=Vector3.Lerp(an,bn,t);
                }
                if(!progressive&&(x==0||x==n)&&(z==0||z==n))height=JoinHeight(sx,sz,step);
                if(progressive&&horizontal==0&&vertical==0)
                {
                    // Ease the lighting into the coarser slope over two rows.
                    // Leave actual elevations (including survey edits) alone.
                    int border=Math.Max(x<=2?seams.west:x>=n-2?seams.east:0,
                        z<=2?seams.south:z>=n-2?seams.north:0);
                    if(border>step)
                    {
                        SampleLand(sx,sz,border,out _,out var coarse);
                        int rows=Math.Min(Math.Min(x,n-x),Math.Min(z,n-z));
                        normals[index]=Vector3.Lerp(coarse,normals[index],rows==1?.32f:.76f).normalized;
                    }
                }
                vertices[index]=new Vector3(x*meters,height,z*meters);
                if(cover!=null)
                {
                    if(step>=AtlasStride)
                    {
                        int xCell=Math.Min(sx/AtlasStride,WorldAtlas.Size-1);
                        int zCell=Math.Min(sz/AtlasStride,WorldAtlas.Size-1);
                        byte forest=map.Atlas.Forest[zCell*WorldAtlas.Size+xCell];
                        cover[index]=new Color32(0,(byte)(forest*255/100),255,0);
                    }
                    else
                    {
                        double px=sx*TerrainMap.Spacing,pz=sz*TerrainMap.Spacing;
                        float score=map.Fertility(new MapPoint(px,pz));
                        float woods=progressive?map.World.ForestCover(px,pz):map.Woodland(px,pz);
                        if(progressive)
                        {
                            float outline=ForestHabitat.Coverage(map.Atlas.DetailKey,px,pz,woods);
                            woods=Mathf.Lerp(outline,woods,Math.Clamp((step-4)/12f,0,1));
                            if(step<=8&&map.ForestCleared(new MapPoint(px,pz)))woods=0;
                        }
                        cover[index]=new Color32((byte)(Mathf.Clamp(score,0,100)*2.55f+.5f),
                            (byte)(Mathf.Clamp01(woods)*255),(byte)(step*255/AtlasStride),
                            score<0?(byte)0:(byte)255);
                        if(masks!=null)
                        {
                            if(horizontal!=0||vertical!=0)
                            {
                                CoverEdge(sx,sz,step,out masks[index],out var work);
                                if(works!=null)works[index]=work;
                            }
                            else
                            {
                                masks[index]=GroundCover.Sample(map,sx,sz,height,normals[index],score,readCover);
                                if(works!=null)works[index]=grading.Sample(sx,sz,height);
                            }
                        }
                    }
                }
                if(x<n&&z<n&&!centres)Quad(triangles,ref at,index,index+k,index+1,index+k+1);
            }
            // A single diagonal can cut through a graded saddle. Match the
            // bilinear gameplay query at each finest cell centre. Reuse all
            // four edges, including the original grid indexed by the water.
            if(centres)
            for(int z=0;z<n;z++)
            for(int x=0;x<n;x++)
            {
                int a=z*k+x,b=a+k,c=a+1,d=b+1,m=topCount+rimCount+z*n+x;
                vertices[m]=(vertices[a]+vertices[b]+vertices[c]+vertices[d])*.25f;
                normals[m]=(normals[a]+normals[b]+normals[c]+normals[d]).normalized;
                cover[m]=((Color)cover[a]+cover[b]+cover[c]+cover[d])*.25f;
                masks[m]=(masks[a]+masks[b]+masks[c]+masks[d])*.25f;
                works[m]=(works[a]+works[b]+works[c]+works[d])*.25f;
                triangles[at++]=a;triangles[at++]=b;triangles[at++]=m;
                triangles[at++]=b;triangles[at++]=d;triangles[at++]=m;
                triangles[at++]=d;triangles[at++]=c;triangles[at++]=m;
                triangles[at++]=c;triangles[at++]=a;triangles[at++]=m;
            }
            // A shallow overlap closes sub-pixel raster gaps where one long edge meets several short edges.
            // Its top edge is shared with the terrain. It never defines the waterline.
            float overlap=Mathf.Clamp(meters*.006f,.20f,5f);
            float drop=Mathf.Clamp(meters*.00018f,.003f,.45f);
            for(int i=0;i<rimCount;i++)
            {
                int inner=PerimeterVertex(i),outer=topCount+i;
                int x=inner%k,z=inner/k;
                vertices[outer]=vertices[inner]+new Vector3(x==0?-overlap:x==n?overlap:0,-drop,z==0?-overlap:z==n?overlap:0);
                normals[outer]=normals[inner];
                if(cover!=null)cover[outer]=cover[inner];
                if(masks!=null)masks[outer]=masks[inner];
                if(works!=null)works[outer]=works[inner];
                int nextIndex=(i+1)%rimCount;
                Quad(triangles,ref at,inner,PerimeterVertex(nextIndex),outer,topCount+nextIndex);
            }
            var mesh=Acquire("Elevation tile");
            mesh.vertices=vertices;mesh.normals=normals;mesh.triangles=triangles;
            if(cover!=null)mesh.colors32=cover;
            if(masks!=null)mesh.SetUVs(2,masks);
            if(works!=null)mesh.SetUVs(3,works);
            if(progressive&&step<=16&&!tiles[tile].Water&&!HasRoad(tile,tiles[tile]))
                BlendInterior(mesh,vertices,tile,meters,scratch.Blend);
            return mesh;

            int PerimeterVertex(int i)
            {
                int offset=i%n;
                return (i/n) switch {0=>offset,1=>offset*k+n,2=>n*k+n-offset,_=>(n-offset)*k};
            }
        }

        // As a dry tile approaches its parent's split distance, move only
        // the new interior vertices toward the old triangle. Never move a
        // common edge, an existing survey vertex or a graded/edited tile.
        void BlendInterior(Mesh mesh,Vector3[] vertices,Tile tile,float metres,Vector2[] blend)
        {
            const int n=TerrainMap.TileResolution,k=n+1;
            Array.Clear(blend,0,blend.Length);
            float inverseRange=.25f/(2*n*metres);
            for(int z=1;z<n;z++)
            for(int x=1;x<n;x++)
            {
                int index=z*k+x;
                if(map.EditCount>0&&vertices[index].y!=map.UneditedSample(tile.X+x*tile.Step,tile.Z+z*tile.Step))return;
                // Both coordinates odd means the midpoint of the b-c
                // diagonal in Quad. Even-even vertices are shared already.
                int d=(z&1)*k-(x&1);
                if(d==0)continue;
                float parent=.5f*(vertices[index+d].y+vertices[index-d].y);
                float weight=Math.Min(Math.Min(x,n-x),Math.Min(z,n-z))==1?.5f:1;
                blend[index]=new Vector2((parent-vertices[index].y)*weight,inverseRange);
            }
            if(tile.Step==1)
            for(int z=0;z<n;z++)
            for(int x=0;x<n;x++)
            {
                int a=z*k+x,b=a+k,c=a+1,m=k*k+4*n+z*n+x;
                float middle=.5f*(vertices[b].y+blend[b].x+vertices[c].y+blend[c].x);
                blend[m]=new Vector2(middle-vertices[m].y,inverseRange);
            }
            mesh.uv2=blend;
        }

        // Use the same two coarse endpoints for both position and shading.
        // At a T junction either endpoint may itself meet a larger neighbor.
        void EdgeSample(int x,int z,int step,out float height,out Vector3 normal)
        {
            int stride=Math.Max(step,EdgeStride(x,z));
            int dx=x%stride,dz=z%stride;
            if(dx==0&&dz==0)
            {
                SampleLand(x,z,stride,out height,out normal);
                return;
            }
            int ax=x-dx,az=z-dz;
            EdgeSample(ax,az,stride,out var a,out var an);
            EdgeSample(dx==0?ax:ax+stride,dz==0?az:az+stride,stride,out var b,out var bn);
            float t=(dx+dz)/(float)stride;
            height=Mathf.Lerp(a,b,t);
            normal=Vector3.Lerp(an,bn,t);
        }

        // Interpolate the same two survey samples as EdgeSample. At an LOD
        // change the fine tile must inherit its coarse neighbour's masks.
        void CoverEdge(int x,int z,int step,out Vector4 natural,out Vector3 work)
        {
            int stride=Math.Max(step,EdgeStride(x,z));
            if(stride>8){natural=default;work=default;return;}
            int dx=x%stride,dz=z%stride;
            if(dx==0&&dz==0)
            {
                SampleLand(x,z,stride,out var h,out var n);
                natural=GroundCover.Sample(map,x,z,h,n,map.Fertility(new MapPoint(x*TerrainMap.Spacing,z*TerrainMap.Spacing)),readCover);
                work=new GroundWork(map,stride).Sample(x,z,h);
                return;
            }
            int ax=x-dx,az=z-dz;
            CoverEdge(ax,az,stride,out var a,out var wa);
            CoverEdge(dx==0?ax:ax+stride,dz==0?az:az+stride,stride,out var b,out var wb);
            float t=(dx+dz)/(float)stride;
            natural=Vector4.Lerp(a,b,t);
            work=Vector3.Lerp(wa,wb,t);
        }

        void SampleLand(int x,int z,int stride,out float height,out Vector3 normal)
        {
            height=MeshSample(x,z);
            float distance=(float)(2*stride*TerrainMap.Spacing);
            float dx=(MeshSample(x+stride,z)-MeshSample(x-stride,z))/distance;
            float dz=(MeshSample(x,z+stride)-MeshSample(x,z-stride))/distance;
            normal=new Vector3(-dx,1,-dz).normalized;
        }

        float MeshSample(int x,int z)
        {
            long key=((long)x<<32)|(uint)z;
            if(heightStencil.TryGetValue(key,out float height))return height;
            height=map.Sample(x,z);
            heightStencil.Add(key,height);
            return height;
        }

        static void Quad(int[] indices,ref int at,int a,int b,int c,int d)
        {
            indices[at++]=a;indices[at++]=b;indices[at++]=c;
            indices[at++]=c;indices[at++]=b;indices[at++]=d;
        }

        // A one-sample halo gives both banks the same elevation even at tile
        // boundaries. Dry vertices extend the nearest local sheet only as far
        // as the bank. The water shader clips against bed depth and coverage.
        Mesh GeneratedWater(Tile tile,(int south,int east,int north,int west) seams,Vector3[] land)
        {
            const int n=TerrainMap.TileResolution,k=n+1;
            int step=tile.Step;
            bool smooth=shoreDistance;
            bool wet=false;
            for(int z=-1,i=0;z<=k;z++)
            for(int x=-1;x<=k;x++,i++)
            {
                var sample=ReadLevel(tile.X+x*step,tile.Z+z*step);
                sheetLevels[i]=sample;
                wet|=sample.y>=0&&float.IsFinite(sample.x);
            }
            if(!wet)return null;
            var vertices=sheetVertices;
            var colors=sheetColors;
            var triangles=sheetTriangles;
            triangles.Clear();
            for(int z=0,i=0;z<=n;z++)
            for(int x=0;x<=n;x++,i++)
            {
                int sx=tile.X+x*step,sz=tile.Z+z*step;
                int edge=Math.Max(z==0?seams.south:z==n?seams.north:0,x==0?seams.west:x==n?seams.east:0);
                Vector2 sample=edge==0?Sheet(sx,sz,step):Join(sx,sz,edge);
                vertices[i]=new Vector3(land[i].x,sample.x,land[i].z);
                colors[i]=new Color(0,sample.x-land[i].y,sample.y,1);
                if(x==0||z==0)continue;
                Triangle(i-k-1,i-1,i-k);
                Triangle(i-k,i-1,i);
            }
            if(triangles.Count==0)return null;
            var mesh=Acquire("Generated water");
            mesh.vertices=vertices;mesh.colors=colors;
            mesh.SetTriangles(triangles,0);
            return mesh;

            Vector2 ReadLevel(int x,int z)
            {
                if(x<0||z<0||x>map.SampleCount||z>map.SampleCount)
                    return new Vector2(float.PositiveInfinity,-.5f);
                // Interpolate distance to the same shore that carved the terrain.
                // A binary mask here gives stair steps along diagonals.
                float distance=map.World.ShoreSample(x*TerrainMap.Spacing,z*TerrainMap.Spacing,out float level);
                if(smooth&&distance<0&&distance>-.5f)
                {
                    // Extend the edge just below the natural bank so the bed
                    // cannot cut a serrated line ahead of the signed shoreline.
                    // Keep steep banks bounded and let roads and edits occlude it.
                    float bank=Math.Min(level+.75f,map.UneditedSample(x,z)-.002f);
                    return new Vector2(bank,distance);
                }
                return new Vector2(distance>=0?level:float.PositiveInfinity,distance);
            }

            Vector2 Level(int x,int z)
            {
                int col=(x-tile.X)/step+1,row=(z-tile.Z)/step+1;
                return col>=0&&row>=0&&col<SheetPitch&&row<SheetPitch?
                    sheetLevels[row*SheetPitch+col]:ReadLevel(x,z);
            }

            Vector2 Sheet(int x,int z,int stride)
            {
                var sample=Level(x,z);
                if(float.IsFinite(sample.x))return sample;
                float level=sample.x;
                for(int j=-1;j<=1;j++)
                for(int i=-1;i<=1;i++)
                    if(i!=0||j!=0)level=Math.Min(level,Level(x+i*stride,z+j*stride).x);
                return new Vector2(Math.Min(level,MeshSample(x,z)-.002f),sample.y);
            }

            Vector2 Join(int x,int z,int stride)
            {
                // Match the coarsest edge's interpolated waterline just as the
                // land mesh matches its neighbors' elevation samples.
                int largest=Math.Max(Math.Max(StepAt(x-1,z-1),StepAt(x,z-1)),Math.Max(StepAt(x-1,z),StepAt(x,z)));
                stride=Math.Max(stride,largest);
                int dx=x%stride,dz=z%stride;
                if(dx!=0)return Vector2.Lerp(Join(x-dx,z,stride),Join(x-dx+stride,z,stride),dx/(float)stride);
                if(dz!=0)return Vector2.Lerp(Join(x,z-dz,stride),Join(x,z-dz+stride,stride),dz/(float)stride);
                return Sheet(x,z,stride);
            }

            void Triangle(int a,int b,int c)
            {
                Color p=colors[a],q=colors[b],r=colors[c];
                if(Math.Max(p.g,Math.Max(q.g,r.g))<=0||Math.Max(p.b,Math.Max(q.b,r.b))<=0)return;
                triangles.Add(a);triangles.Add(b);triangles.Add(c);
            }
        }

        Mesh Water(Tile tile,Surface surface,Vector3[] land)
        {
            int n=TerrainMap.TileResolution,k=n+1;
            var verts=planeVertices;
            var tris=sheetTriangles;
            var colors=planeColors;
            verts.Clear();tris.Clear();colors.Clear();
            double x0=tile.X*TerrainMap.Spacing,z0=tile.Z*TerrainMap.Spacing;
            if(surface.Ocean)AddPlane(WaterFlow.SeaLevel,true);
            if(surface.Lake)AddPlane(TerrainMap.LakeHeight,false);
            if(tris.Count==0)return null;
            var mesh=Acquire("Water clipped to terrain");
            mesh.SetVertices(verts);mesh.SetColors(colors);mesh.SetTriangles(tris,0);
            return mesh;

            void AddPlane(float level,bool ocean)
            {
                int offset=verts.Count;
                for(int z=0;z<=n;z++)
                {
                    double row=z0+land[z*k].z;
                    double seaEdge=ocean?TerrainMap.ShoreX(row)+320:0;
                    for(int x=0;x<=n;x++)
                    {
                        Vector3 corner=land[z*k+x];
                        double column=x0+corner.x;
                        float depth=level-corner.y;
                        float area=ocean?(float)(seaEdge-column):(float)(1.18-TerrainMap.LakeDistance(column,row));
                        colors.Add(new Color(0,depth,area,1));
                        verts.Add(new Vector3(corner.x,level,corner.z));
                    }
                }
                for(int z=0;z<n;z++)
                for(int x=0;x<n;x++)
                {
                    int a=offset+z*k+x,b=a+k,c=a+1,d=b+1;
                    AddTriangle(a,b,c);
                    AddTriangle(c,b,d);
                }
            }

            void AddTriangle(int a,int b,int c)
            {
                Color p=colors[a],q=colors[b],r=colors[c];
                if(Mathf.Max(p.g,Mathf.Max(q.g,r.g))<=0||Mathf.Max(p.b,Mathf.Max(q.b,r.b))<=0)return;
                tris.Add(a);tris.Add(b);tris.Add(c);
            }
        }

        static float Roll(int x,int z)
        {
            uint h=unchecked((uint)x*374761393u+(uint)z*668265263u+461u);
            h=unchecked((h^(h>>13))*1274126177u);
            return (h>>8)/16777216f;
        }

        static float SurfaceNoise(float u,float v,int frequency,int seed)
        {
            float x=u*frequency,z=v*frequency;
            int ix=(int)x,iz=(int)z;
            float sx=x-ix,sz=z-iz;
            sx=sx*sx*(3-2*sx);sz=sz*sz*(3-2*sz);
            int right=(ix+1)%frequency, top=(iz+1)%frequency;
            return Mathf.Lerp(Mathf.Lerp(Roll(ix+seed,iz),Roll(right+seed,iz),sx),
                Mathf.Lerp(Roll(ix+seed,top),Roll(right+seed,top),sx),sz);
        }

        static Texture2D MakeSurfaceDetail()
        {
            const int size=1024;
            var detail=new Texture2D(size,size,TextureFormat.RGBA32,true,true) {
                name="Meadow and rock surface variation",wrapMode=TextureWrapMode.Repeat,
                filterMode=FilterMode.Trilinear,anisoLevel=8
            };
            var pixels=new Color32[size*size];
            for(int z=0;z<size;z++)
            for(int x=0;x<size;x++)
            {
                float u=(float)x/size,v=(float)z/size;
                float grass=.47f*SurfaceNoise(u,v,13,4)+.36f*SurfaceNoise(u,v,41,21)+.17f*Roll(x,z);
                float rock=.62f*SurfaceNoise(u,v,23,58)+.25f*SurfaceNoise(u,v,67,19)+.13f*Roll(z,x+99);
                float grit=.65f*SurfaceNoise(u,v,100,43)+.35f*Roll(x+240,z);
                pixels[z*size+x]=new Color32((byte)(255*grass),(byte)(255*rock),(byte)(255*grit),128);
            }
            GroundGrain(pixels,size);
            detail.SetPixels32(pixels);
            detail.Apply(true,true);
            return detail;
        }

        // A seamless relief stamp in the unused alpha channel. Skewed chips
        // and tapered strokes pick up light on one edge and shade the other.
        // Wrapping at the texel edge keeps all the filtered mips continuous.
        static void GroundGrain(Color32[] pixels,int size)
        {
            for(int i=0;i<16000;i++)
            {
                int x=(int)(Roll(i,27)*size),z=(int)(Roll(i,77)*size);
                float angle=Roll(i,701)*Mathf.PI;
                float u=Mathf.Cos(angle),v=Mathf.Sin(angle);
                float radius=1.8f+6.7f*Roll(i,82);
                float width=radius*(.25f+.61f*Roll(i,249));
                float shade=Roll(i,281)*68-34;
                int range=(int)radius+1;
                for(int j=-range;j<=range;j++)
                for(int k=-range;k<=range;k++)
                {
                    float a=(k*u+j*v)/radius,b=(j*u-k*v)/width;
                    float d=a*a+b*b;
                    if(d>1)continue;
                    float value=147+shade+(j-k)*57/radius-73*d*d;
                    pixels[((z+j)&(size-1))*size+((x+k)&(size-1))].a=(byte)Math.Clamp(value,0,255);
                }
            }
        }

        public void Dispose()
        {
            SurveyOverlay.Dispose();
            map.WorldChanged-=ResetWorld;
            map.Changed-=Invalidate;
            map.Roads.Changed-=RoadChanged;
            map.Roads.Reset-=RoadsReset;
            map.Towns.ParcelSurfaceChanged-=RefreshCityParcels;
            map.Towns.Reset-=ResetCityParcels;
            map.Farms.LandChanged-=RefreshFarm;
            map.Farms.Reset-=ResetFarms;
            CancelPlan();
            foreach(Surface surface in tiles.Values)DestroySurface(surface);
            while(freeMeshes.Count>0)DestroyGeometry(freeMeshes.Pop());
            forest?.Dispose();
            DestroyGeometry(ground);DestroyGeometry(water);
            DestroyGeometry(surfaceDetail);
            if(scatter!=null)DestroyGeometry(scatter.Footprint);
            streamTextures?.Dispose();
            Shader.SetGlobalFloat("_CountyShelfScale",0);
            Shader.SetGlobalTexture("_CountyShelf",null);
            DestroyGeometry(worldCover);
            DestroyGeometry(shoreDistance);
            DestroyGeometry(waterCoverage);
        }
    }
}
