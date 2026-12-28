using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Clipper2Lib;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // The bit positions in a GameState are part of the original save format.
    // The last enabled option in each group selects the visible legend.
    static readonly string[] PlanKeys=["blocks","properties","utilization","access","validation","compliance","history"];
    static readonly string[] GrowthKeys=["arterials","neighborhoods","subdivisions","localplans","pressure","widening"];

    // Analysis textures and geometry are drawn independently of the ground.
    static bool KeepsTerrain(string mode,string[] layers)
    {
        if(mode is not ("" or "pressure" or "neighborhoods" or "subdivisions" or "arterials" or
            "widening" or "streets" or "roadnet" or "structures" or "parcels" or "fertility" or "phases" or "ownership") &&
            !Enum.TryParse<LandUse>(mode.Split('-')[0],true,out _))return false;
        return !layers.Any(k=>k is "depth" or "shoreline");
    }

    static void SaveLayers(GameState state,string layers)
    {
        var keys=(layers??"").Split(',',StringSplitOptions.RemoveEmptyEntries);
        state.roadOverlay=keys.Contains("roadnet");
        state.structureOverlay=keys.Contains("structures");
        state.streetPlanOverlay=keys.Contains("streets");
        state.farmOverlay=keys.Contains("parcels");
        state.ownershipOverlay=keys.Contains("ownership");
        state.boundaries=keys.Contains("counties");
        state.stateLines=keys.Contains("states");
        state.settlementLines=keys.Contains("cities");
        state.cityPhases=keys.Contains("phases");
        state.contours=keys.Contains("contours");
        state.showFertility=keys.Contains("fertility");
        state.waterDepthOverlay=keys.Contains("depth");
        state.shorelineOverlay=keys.Contains("shoreline");
        state.planningMask=state.legendIndex=state.growthMask=state.growthLegend=0;
        foreach(string key in keys)
        {
            int i=Array.IndexOf(PlanKeys,key);
            if(i>=0){state.planningMask|=1<<i;state.legendIndex=i;}
            i=Array.IndexOf(GrowthKeys,key);
            if(i>=0){state.growthMask|=1<<i;state.growthLegend=i;}
        }
    }

    static string LoadLayers(GameState state)
    {
        if(state==null)return "";
        var keys=new List<string>();
        if(state.roadOverlay)keys.Add("roadnet");
        if(state.structureOverlay)keys.Add("structures");
        if(state.streetPlanOverlay)keys.Add("streets");
        if(state.farmOverlay)keys.Add("parcels");
        if(state.ownershipOverlay)keys.Add("ownership");
        if(state.boundaries)keys.Add("counties");
        if(state.stateLines)keys.Add("states");
        if(state.settlementLines)keys.Add("cities");
        if(state.cityPhases)keys.Add("phases");
        if(state.contours)keys.Add("contours");
        if(state.showFertility)keys.Add("fertility");
        if(state.waterDepthOverlay)keys.Add("depth");
        if(state.shorelineOverlay)keys.Add("shoreline");
        Add(PlanKeys,state.planningMask,state.legendIndex);
        Add(GrowthKeys,state.growthMask,state.growthLegend);
        return string.Join(',',keys);

        void Add(string[] ids,int mask,int legend)
        {
            for(int i=0;i<ids.Length;i++)if(i!=legend&&(mask&(1<<i))!=0)keys.Add(ids[i]);
            if(mask!=0&&legend>=0&&legend<ids.Length)keys.Add(ids[legend]);
        }
    }

    // Analysis is superimposed on the current survey. Keep all cached terrain
    // and heat map arrays immutable so toggling off a layer restores the view.
    void ApplyOverlays(Snapshot s,Window view,string[] keys,string mode)
    {
        if(keys.Length==0)return;
        var point=inspection??game.Focus;
        var shapes=s.shapes;
        bool On(string id)=>keys.Contains(id);
        var reports=new Dictionary<string,string>();
        int first=shapes.Count;
        // Field triangles follow the renderer's live terrain mesh. The field-only
        // yaw slot selects a small depth offset so strokes sit above fills.
        void Lift(double offset)
        {
            for(;first<shapes.Count;first++)shapes[first].yaw=offset;
        }
        if(On("depth")||On("shoreline"))LayerColors(s,On("depth"),On("shoreline"));
        if(On("parcels")&&mode!="parcels")
        {
            reports["parcels"]=DiagnosticReport(s,view,point,"parcels");
            Lift(.5);
        }
        foreach(string id in new[]{"neighborhoods","pressure","subdivisions","arterials","widening"})
        {
            if(!On(id)||id==mode)continue;
            reports[id]=GrowthSurvey(s,view,point,id);
            Lift(id switch {"neighborhoods"=>1,"pressure"=>1.5,"subdivisions"=>2,"arterials"=>7,_=>8});
        }
        if(PlanKeys.Any(On))
        {
            string summary=PlanningOverlay(s,view,point,On);
            foreach(string id in PlanKeys)reports[id]=summary;
            first=shapes.Count;
        }
        if(On("contours"))
        {
            ContourLines(s,view);
            Lift(5);
        }
        if(On("counties")||On("states")||On("cities"))
        {
            BorderLines(s,view,On("counties"),On("states"),On("cities"));
            Lift(6);
        }
        if(On("roadnet")&&mode!="roadnet"){RoadDiagnostic(s,view,"roadnet");Lift(7);}
        if(On("structures")&&mode!="structures"){RoadDiagnostic(s,view,"structures");Lift(8);}
        if(On("streets")&&mode!="streets")
        {
            ShowStreetPlans(view,shapes);
            Lift(9);
        }
        if(On("localplans"))
        {
            NeighborhoodRoutes(s,view);
            Lift(9.5);
        }
        if(mode.Length>0)return;
        string focus=keys[^1];
        if(focus=="ownership")reports[focus]=OwnershipReport(point,s.span);
        if(focus is "roadnet" or "structures" or "depth" or "shoreline" or "phases")
            reports[focus]=DiagnosticReport(s,view,point,focus);
        if(focus is "streets" or "localplans")
            reports[focus]=GrowthSurvey(s,view,point,"streets");
        if(focus is "survey" or "fertility" or "contours")
        {
            var land=Map.Suitability.At(point.X,point.Z);
            reports[focus]=$"{Map.GroundHeight(point):N1} m elevation | Grade {land.Grade:N1}% | Soil {land.Fertility}/100 | Drainage {land.Drainage:P0}";
        }
        if(focus is "counties" or "states" or "cities")
            reports[focus]=CensusReport(point,focus=="counties"?"county":focus=="states"?"state":"city");
        if(reports.TryGetValue(focus,out string report))
            s.detail=(inspection.HasValue?"Pin":"Map center")+" | "+report;
    }

    (int[] source,float[] level,bool depth,bool shore) layerKey;
    int[] layerColors;
    void LayerColors(Snapshot s,bool depth,bool shore)
    {
        var key=(s.colors,water,depth,shore);
        if(key==layerKey){s.colors=layerColors;return;}
        int n=s.grid;
        var pixels=(int[])s.colors.Clone();
        bool Wet(int k)=>water[k]>heights[k];
        for(int j=0;j<n;j++)
        for(int i=0;i<n;i++)
        {
            int at=j*n+i;
            if(Wet(at))
            {
                if(depth)pixels[at]=Blend(0x65a59b,0x26546a,(water[at]-heights[at])/15);
                continue;
            }
            if(depth)pixels[at]=Blend(pixels[at],0x858d80,.45);
            if(shore&&(i>0&&Wet(at-1)||i<n-1&&Wet(at+1)||j>0&&Wet(at-n)||j<n-1&&Wet(at+n)))
                pixels[at]=0xffdb68;
        }
        layerKey=key;
        s.colors=layerColors=pixels;
    }

    readonly record struct AnalysisKey(float[] Ground,float[] Level,int[] Survey,bool Soil,bool Phases,int Revision,int Limits,
        (int turn,int registry,int population,int roads,int fields,int changes)? Titles,bool SampledSoil);
    readonly List<(AnalysisKey key,int[] colors)> analysisCache=new(4);
    TerrainMap overlayMap;
    int landChanges,limitChanges;
    void WatchOverlayLand()
    {
        if(overlayMap==Map)return;
        if(overlayMap!=null)
        {
            ResetPlanning();
            overlayMap.Towns.ParcelSurfaceChanged-=ParcelEdited;
            overlayMap.Farms.LandChanged-=FieldsEdited;
            overlayMap.Towns.BoundaryChanged-=LimitsEdited;
        }
        overlayMap=Map;
        overlayMap.Towns.ParcelSurfaceChanged+=ParcelEdited;
        overlayMap.Farms.LandChanged+=FieldsEdited;
        overlayMap.Towns.BoundaryChanged+=LimitsEdited;
    }
    void ParcelEdited(FarmBounds area)
    {
        landChanges++;
        // Live blocks are invalidated by the planner. Detached surveys do
        // not receive those callbacks, so remember edits under their lots.
        if(planningDisplays.Count==0&&roadside.Count==0)return;
        if(parcelEdits.Count<128)parcelEdits.Add(area);
        else ResetPlanning();
    }
    void FieldsEdited(TerrainMap.SampleArea area)=>landChanges++;
    void LimitsEdited(){landChanges++;limitChanges++;roadside.Clear();}
    static readonly int[] PhaseRamp=[0xdd304f,0xff8126,0xffdb41,0xa1e571,0x25ce68];

    // Store the overlay separately so that even the transparent area outside
    // a town keeps its original surface, vegetation, normals and shadows.
    void AnalysisTile(Snapshot s,Window view,bool soil,bool phases,bool ownership)
    {
        if(overlayMap!=null&&overlayMap!=Map)WatchOverlayLand();
        // Keep a few combinations on this tile. Never pin a prior world's
        // survey or terrain buffers after moving, reloading or editing.
        if(analysisCache.Count>0&&(analysisCache[0].key.Ground!=heights||analysisCache[0].key.Level!=water))
            analysisCache.Clear();
        ownership&=s.span<=OwnershipSpan;
        if(!soil&&!phases&&!ownership)return;
        if(ownership||phases)WatchOverlayLand();
        bool sampledSoil=soil&&s.incrementalLayers&&labPoints!=null;
        var key=new AnalysisKey(heights,water,s.analysis,soil,phases,phases?Map.Towns.PhaseRevision:0,phases?limitChanges:0,
            ownership?(Map.Towns.countyTurn,Map.Towns.OwnershipRevision,s.population,Map.Roads.Revision,
                Map.Farms.Farms.Values.Sum(f=>f.Fields.Count),landChanges):null,sampledSoil);
        for(int i=0;i<analysisCache.Count;i++)
        {
            var cached=analysisCache[i];
            if(cached.key!=key)continue;
            if(i>0){analysisCache.RemoveAt(i);analysisCache.Insert(0,cached);}
            s.analysis=cached.colors;
            return;
        }
        int n=s.grid;
        int side=ownership?1009:phases?(s.incrementalLayers?505:1009):tileLab!=null&&soil&&!sampledSoil?(s.span>=8192?1009:505):n;
        double pitch=s.span/(side-1),scale=(n-1.0)/(side-1);
        var pixels=new int[side*side];
        var samples=new int[side];
        for(int i=0;i<side;i++)samples[i]=(int)Math.Round(i*scale);
        int Index(int i,int j)=>samples[j]*n+samples[i];
        if(soil||s.analysis.Length>0)
        {
            var survey=s.analysis;
            int surveySide=(int)Math.Sqrt(survey.Length);
            double surveyScale=(surveySide-1.0)/(side-1);
            int SurveyAt(int i,int j)
            {
                if(surveySide==0)return 0;
                if(surveySide==side)return survey[j*side+i];
                double x=i*surveyScale,z=j*surveyScale;
                int u=Math.Min((int)x,surveySide-2),v=Math.Min((int)z,surveySide-2);
                int at=v*surveySide+u;
                int Row(int k)=>Blend(survey[k],survey[k+1],x-u);
                return (117<<24)|Blend(Row(at),Row(at+surveySide),z-v);
            }
            // The interactive client already has a complete terrain survey.
            // When stacking soil with a finer overlay, interpolate that survey
            // instead of making a second pass through the native terrain field.
            float SampledFertility(int i,int j)
            {
                if(n==side)return labPoints[j*n+i].Fertility;
                double x=i*scale,z=j*scale;
                int u=Math.Min((int)x,n-2),v=Math.Min((int)z,n-2);
                int k=v*n+u;
                float dx=(float)(x-u),dz=(float)(z-v);
                float Row(int at)=>labPoints[at].Fertility*(1-dx)+labPoints[at+1].Fertility*dx;
                return Row(k)*(1-dz)+Row(k+n)*dz;
            }
            // Only the controller thread may access a classic editable map.
            int workers=tileLab!=null?Math.Clamp(Environment.ProcessorCount-1,1,8):1;
            void Rows(int worker)
            {
                var row=soil&&!sampledSoil&&tileLab!=null&&n!=side?new LabTerrainPoint[side]:null;
                for(int j=worker;j<side;j+=workers)
                {
                    double z=view.South+j*pitch;
                    if(row!=null)tileLab.SampleRow(view.West,z,pitch,pitch>18?pitch:0,row);
                    for(int i=0;i<side;i++)
                    {
                        int at=Index(i,j);
                        if(water[at]>heights[at])continue;
                        int value=SurveyAt(i,j);
                        if(soil)
                        {
                            float f=sampledSoil?SampledFertility(i,j):
                                (row?[i]??labPoints?[at])?.Fertility??Map.Fertility(Bound(new(view.West+i*pitch,z)))*.01f;
                            int tint=Blend(0xbb6131,0x189343,f);
                            value=unchecked((int)0x99000000)|(value==0?tint:Blend(value,tint,.45));
                        }
                        pixels[j*side+i]=value;
                    }
                }
            }
            if(workers==1)Rows(0);else Parallel.For(0,workers,Rows);
        }
        if(ownership)OwnershipTile(view,pixels,side,pitch,samples,n);
        if(phases)
        foreach(var city in Map.Jurisdictions.Areas)
        {
            if(!city.IsCity||city.maxX<view.West||city.minX>view.East||city.maxZ<view.South||city.minZ>view.North)continue;
            int x0=Math.Max(0,(int)Math.Floor((city.minX-view.West)/pitch));
            int x1=Math.Min(side-1,(int)Math.Ceiling((city.maxX-view.West)/pitch));
            int y0=Math.Max(0,(int)Math.Floor((city.minZ-view.South)/pitch));
            int y1=Math.Min(side-1,(int)Math.Ceiling((city.maxZ-view.South)/pitch));
            void Paint(int j)
            {
                // Integrate the actual municipal perimeter across each texel.
                // A center-only test leaves one visible step per row at bends.
                var cuts=new List<double>();
                Span<double> cover=stackalloc double[x1-x0+1];
                cover.Clear();
                for(int sub=0;sub<4;sub++)
                {
                    double z=view.South+(j+(sub-1.5)*.25)*pitch;
                    cuts.Clear();
                    for(int edge=1;edge<city.Perimeter.Count;edge++)
                    {
                        var a=city.Perimeter[edge-1];var b=city.Perimeter[edge];
                        if((a.Z>z)==(b.Z>z))continue;
                        cuts.Add((a.X+(z-a.Z)*(b.X-a.X)/(b.Z-a.Z)-view.West)/pitch+.5);
                    }
                    cuts.Sort();
                    for(int r=1;r<cuts.Count;r+=2)
                    {
                        double left=cuts[r-1],right=cuts[r];
                        for(int i=Math.Max(x0,(int)Math.Floor(left));i<=x1&&i<right;i++)
                            cover[i-x0]+=.25*(Math.Min(i+1,right)-Math.Max(i,left));
                    }
                }
                for(int i=x0;i<=x1;i++)
                {
                    int opacity=(int)Math.Round(150*cover[i-x0]);
                    if(opacity==0)continue;
                    int at=Index(i,j);
                    if(water[at]>heights[at])continue;
                    var p=new MapPoint(view.West+i*pitch,view.South+j*pitch);
                    float t=Math.Clamp(city.SettlementPhase(p),0,1)*4;
                    int k=Math.Min(3,(int)t);
                    int color=Blend(PhaseRamp[k],PhaseRamp[k+1],t-k);
                    if(ownership)color=Blend(color,pixels[j*side+i],.4);
                    pixels[j*side+i]=(opacity<<24)|color;
                }
            }
            if((x1-x0)*(y1-y0)>4096)Parallel.For(y0,y1+1,Paint);
            else for(int j=y0;j<=y1;j++)Paint(j);
        }
        if(analysisCache.Count==4)analysisCache.RemoveAt(3);
        analysisCache.Insert(0,(key,pixels));
        s.analysis=pixels;
    }

    // Metres per pixel at the focus on a 1080p display. Match the orbit in
    // FCountyZoom, including the pullback near Fit map. The streamed window
    // has a variable margin and is a poor measure of the visible distance.
    static double OverlayPixel(Snapshot s)
    {
        double fraction=s.cameraSpan/s.extent;
        return .000261*s.cameraSpan/(1-.826*fraction*fraction);
    }

    // Send a shared centerline to Unreal. The renderer rounds the ends
    // where adjacent pieces meet, including the seam of a closed ring.
    static void OverlayStroke(List<Shape> shapes,MapPoint a,MapPoint b,double width,int color,double lift=0)
    {
        shapes.Add(new Shape{type="stroke",x=a.X,y=a.Z,x2=b.X,y2=b.Z,width=width,color=color,yaw=lift});
    }

    // Neighborhood schemes include completed subdivision streets. The separate
    // roads panel shows citywide, as-yet-unbuilt routes and their reservations.
    void NeighborhoodRoutes(Snapshot s,Window view)
    {
        if(s.span>25000)return;
        int limit=s.shapes.Count+12000;
        double width=OverlayPixel(s)*1.9;
        foreach(var town in Map.Towns.Towns.Values)
        {
            if(town.Development is not {} city)continue;
            foreach(var district in city.districts)
            foreach(var line in district.streets)
            {
                if(line.builtId>0&&!Map.Roads.Roads.ContainsKey(line.builtId))continue;
                bool complete=line.builtId>0;
                Route(line,complete?0x5aee9d:line.type==RoadType.Collector?0x63e1ee:0xffd44f,!complete,width);
            }
            foreach(var project in city.subdivisions)
            {
                if(project.stage==SubdivisionStage.Deferred)continue;
                foreach(var line in project.streets)
                    Route(line,ProjectInk[(int)project.stage],!project.Built,width*1.7);
            }
        }

        void Route(PlannedStreet line,int color,bool dashed,double thickness)
        {
            if(s.shapes.Count>=limit)return;
            foreach(var (a,b) in StreetLegs(line))
            {
                if(!view.Crosses(a,b))continue;
                if(!dashed){OverlayStroke(s.shapes,a,b,thickness,color);continue;}
                double dx=b.X-a.X,dz=b.Z-a.Z;
                int segments=Math.Clamp((int)(Math.Sqrt(dx*dx+dz*dz)/(width*6)),1,24);
                MapPoint At(double t)=>new(a.X+dx*t/segments,a.Z+dz*t/segments);
                for(int i=0;i<segments&&s.shapes.Count<limit;i++)
                    OverlayStroke(s.shapes,At(i),At(i+.62),thickness,color);
            }
        }
    }

    void BorderLines(Snapshot s,Window view,bool counties,bool states,bool cities)
    {
        var borders=new HashSet<int>();
        var regional=Map.World?.States;
        var catalog=Map.Jurisdictions;
        double pixel=OverlayPixel(s);
        var runs=new Stack<(int from,int to)>();
        if(states&&regional!=null)foreach(int id in regional.BorderIds)Trace(id,0xa3e2ff,3.35);
        foreach(var area in catalog.Areas)
        {
            if(area.IsCity?!cities:!counties)continue;
            foreach(int edge in area.Ring)
                Trace(Math.Abs(edge)-1,area.IsCity?0x8cfadb:0xfccc7a,area.IsCity?2.65:2.8);
        }
        void Trace(int id,int color,double thickness)
        {
            if(!borders.Add(id))return;
            var points=catalog.BorderPoints(id);
            if(points.Count<2)return;
            double width=pixel*thickness;
            // Simplify each shared survey arc to a quarter pixel of error.
            // Retain both ends so state/county junctions and ring closures
            // coincide. A fixed segment cutoff used to drop whole towns.
            runs.Push((0,points.Count-1));
            while(runs.TryPop(out var run))
            {
                var a=points[run.from].Point;
                var b=points[run.to].Point;
                double dx=b.X-a.X,dz=b.Z-a.Z,squared=dx*dx+dz*dz;
                double worst=pixel*pixel/16;
                int split=-1;
                for(int i=run.from+1;i<run.to;i++)
                {
                    double x=points[i].x-a.X,z=points[i].z-a.Z;
                    double t=squared>0?Math.Clamp((x*dx+z*dz)/squared,0,1):0;
                    x-=dx*t;z-=dz*t;
                    double error=x*x+z*z;
                    if(error>worst){split=i;worst=error;}
                }
                if(split<0)
                {
                    if(view.Crosses(a,b,width*.5))OverlayStroke(s.shapes,a,b,width,color);
                    continue;
                }
                runs.Push((split,run.to));
                runs.Push((run.from,split));
            }
        }
    }

    // A paused town can have an unfinished survey owned by its growth
    // scheduler. Never step or dispose it from a display request.
    sealed class BlockPreview : IDisposable
    {
        internal readonly Paths64 Land;
        internal readonly int Revision;
        internal BlockDisplay.Shape Outline;
        internal BlockDisplay Display;
        internal BlockDisplay.Shape[] Proposed;
        TownSimulation.Block detached;
        IEnumerator<byte> steps;
        internal BlockPreview(TownSimulation.Block source)
        {
            Land=source.Face.Land;
            Revision=source.Revision;
        }
        internal bool Current(TownSimulation.Block source)=>Revision==source.Revision&&Land==source.Face.Land;

        // Publish only complete geometry. Both stages yield between parcels
        // and can resume on a later view, even after toggling the layer off.
        internal bool Advance(CountyController controller,TownSimulation.Block source,long until,bool plotsOnly)
        {
            if(Display!=null||plotsOnly&&Proposed!=null)return true;
            var survey=source;
            if(!source.Ready)
            {
                survey=detached??=new TownSimulation.Block{Face=source.Face};
                while(!controller.Map.Towns.StepPlan(survey,controller.Session.WaterCover))
                    if(Stopwatch.GetTimestamp()>=until)return false;
            }
            // An unselected lot fill needs just its rings. Defer driveway,
            // setback, overlap and free acreage checks to the relevant layers.
            if(plotsOnly)
            {
                Proposed=survey.Lots.Select(l=>new BlockDisplay.Shape(FarmPlotGeometry.Paths(l.home.parcel.boundary))).ToArray();
                return true;
            }
            steps??=Build(controller,source,survey).GetEnumerator();
            while(steps.MoveNext())
                if(Stopwatch.GetTimestamp()>=until)return false;
            Dispose();
            return true;
        }
        IEnumerable<byte> Build(CountyController controller,TownSimulation.Block source,TownSimulation.Block survey)
        {
            var display=new BlockDisplay(source);
            foreach(var step in display.Build(controller.Map,survey))yield return step;
            Outline=display.Land;
            Display=display;
        }
        public void Dispose()
        {
            steps?.Dispose();steps=null;
            detached?.Survey?.Dispose();detached=null;
        }
    }
    readonly Dictionary<TownSimulation.Block,BlockPreview> planningDisplays=new();
    readonly Dictionary<TownSimulation.Claim,BlockDisplay.Lot> roadside=new();
    readonly List<FarmBounds> parcelEdits=new();
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Paths64,BlockDisplay.Shape> occupiedPlots=new();
    (Window window,int mask)? pendingView;

    // The host calls this on the simulation thread between orders. Leave
    // the live planner alone and discard queued work before any new order.
    Func<long,bool> idleSurvey;
    public bool ContinuePreview()
    {
        if(idleSurvey==null)return false;
        var work=idleSurvey;
        idleSurvey=null;
        if(!work(Stopwatch.GetTimestamp()+Stopwatch.Frequency/100))return false;
        idleSurvey=work;
        return true;
    }
    RoadBlocks planningNetwork;
    int roadsidePhase;
    void ResetPlanning()
    {
        foreach(var item in planningDisplays.Values)item.Dispose();
        planningDisplays.Clear();parcelEdits.Clear();roadside.Clear();
        planningNetwork=null;
        lastPlan=null;
    }
    void RefreshPlanning(TownSimulation sim,FarmBounds bounds)
    {
        // RoadBlocks retains the identical land rings only when its directed
        // edges and every nearby road survived the edit. A remote road edit
        // can therefore reuse completed displays and pending detached work.
        bool retraced=planningNetwork!=sim.Network;
        if(retraced||roadsidePhase!=sim.PhaseRevision)
        {
            roadside.Clear();
            roadsidePhase=sim.PhaseRevision;
        }
        if(retraced||parcelEdits.Count>0||planningDisplays.Count>300)
        {
            var current=retraced?sim.Blocks.ToHashSet():null;
            foreach(var (block,preview) in planningDisplays)
            {
                var area=block.Face.Box;
                if((current==null||current.Contains(block))&&preview.Current(block)&&
                    (planningDisplays.Count<=300||area.Overlaps(bounds))&&
                    (parcelEdits.Count==0||!parcelEdits.Exists(edit=>edit.Overlaps(area))))continue;
                preview.Dispose();
                planningDisplays.Remove(block);
            }
            planningNetwork=sim.Network;
        }
        if(roadside.Count>1024||parcelEdits.Count>0)
            foreach(var claim in roadside.Keys)
                if(!claim.Bounds.Overlaps(bounds)||parcelEdits.Exists(edit=>edit.Overlaps(claim.Bounds)))
                    roadside.Remove(claim);
        parcelEdits.Clear();
    }

    readonly record struct PlanView(RoadBlocks Graph,Window Bounds,double X,double Z,double Pixel,
        int Mask,int Changes,int Phases,double HistoryTime);
    (PlanView view,Shape[] shapes,string note,TownSimulation.Block[] blocks)? lastPlan;
    static readonly int[] BlockTints=[0xffbdc7,0x99dbff,0xebd4ff,0xffe8a1,0xb0face,0xffc79c,0xb3bfff,0xd6f7a8];
    string PlanningOverlay(Snapshot s,Window view,MapPoint pin,Func<string,bool> on)
    {
        const int good=0x54ff9c,bad=0xff4a4a,large=0x59bdff,gold=0xffd44f,limited=0xff852b;
        WatchOverlayLand();
        var sim=Map.Towns;
        bool identity=on("blocks"),plots=on("properties"),use=on("utilization"),access=on("access");
        bool errors=on("validation"),compliance=on("compliance"),history=on("history");
        bool properties=plots||use||access||errors||compliance;
        bool close=s.cameraSpan<=12000,detail=properties&&close;
        var bounds=new FarmBounds(view.West,view.South,view.East,view.North);
        double pixel=OverlayPixel(s),width=pixel*3.25;
        int mask=0;
        for(int i=0;i<PlanKeys.Length;i++)if(on(PlanKeys[i]))mask|=1<<i;
        int start=s.shapes.Count,limit=start+32000;
        bool simple=detail&&s.incrementalLayers&&plots&&!use&&!errors&&!access&&!compliance;
        long until=s.incrementalLayers?Stopwatch.GetTimestamp()+Stopwatch.Frequency/(pendingView==(view,mask)?9:30):long.MaxValue;
        pendingView=null;
        // Occupied lots are already surveyed. Show those even while the
        // road graph is being traced or new block previews are incomplete.
        void Occupied()
        {
            foreach(var claim in sim.ClaimsIn(bounds))
            {
                if(s.shapes.Count>=limit)break;
                if(claim.Boundary!=null)Fill(occupiedPlots.GetValue(claim.Shape,static p=>new BlockDisplay.Shape(p)),0x949494,3.5,.4);
            }
        }
        while(!sim.StepNetwork())
        {
            if(Stopwatch.GetTimestamp()<until)continue;
            s.moreLayers=true;
            pendingView=(view,mask);
            idleSurvey=deadline=>
            {
                while(!sim.StepNetwork())
                    if(Stopwatch.GetTimestamp()>=deadline)return true;
                return false;
            };
            if(simple)Occupied();
            return "Tracing road blocks…";
        }
        var plan=new PlanView(sim.Network,view,pin.X,pin.Z,pixel,mask,landChanges,sim.PhaseRevision,history?sim.PlanTime:0);
        if(lastPlan is {} saved&&saved.view==plan&&saved.blocks.All(block=>
            planningDisplays.TryGetValue(block,out var entry)&&entry.Current(block)))
        {
            s.shapes.AddRange(saved.shapes);
            return saved.note;
        }
        lastPlan=null;
        RefreshPlanning(sim,bounds);
        // County-scale road loops are not buildable city blocks. Their lots
        // still participate in the roadside pass below.
        var visible=sim.Blocks.Where(b=>b.Face.Box.Overlaps(bounds)&&!BlockDisplay.OutlineOnly(b.Face))
            .OrderByDescending(b=>detail&&b.Ready)
            .ThenBy(b=>Math.Abs(pin.X-b.Face.Box.Center.X)+Math.Abs(pin.Z-b.Face.Box.Center.Z)).ToArray();
        var painted=new HashSet<TownParcel>();
        string note=$"{visible.Length:N0} blocks in view | {sim.Network.Gaps.Count(g=>view.Crosses(g.from,g.to)):N0} near misses";
        if(simple)Occupied();
        bool surveyed=false,pending=false;
        foreach(var block in visible)
        {
            if(s.shapes.Count>=limit)break;
            var face=block.Face;
            if(!planningDisplays.TryGetValue(block,out var entry)||!entry.Current(block))
            {
                entry?.Dispose();
                planningDisplays[block]=entry=new BlockPreview(block);
            }
            bool selected=face.Contains(pin);
            if(selected)note=$"Block {face.Key:X8} | {face.Area:N2} ac";
            if(identity||history)
            {
                // The tracer avoids reusing a neighboring block's tint. A
                // second hash of the face key would defeat that distinction.
                int tint=history?(block.History.Count<2?large:sim.PlanTime-block.History[0].time<60?gold:0x87e6c4):
                    BlockTints[face.Tint];
                entry.Outline??=new BlockDisplay.Shape(face.Land);
                Fill(entry.Outline,tint,2.5,detail&&(plots||use||compliance) ? .22 : .4);
            }
            if(selected&&history&&block.History.Count>0)
                note+=$" | {block.History.Count} revisions | {block.History[0].reason}";
            if(!detail)continue;
            bool lightweight=simple&&!selected;
            if(entry.Display==null&&(!lightweight||entry.Proposed==null))
            {
                // Advance at least one survey step, even in a very busy frame.
                if(surveyed&&Stopwatch.GetTimestamp()>=until||!entry.Advance(this,block,until,lightweight))
                {
                    surveyed=pending=true;
                    continue;
                }
                surveyed=true;
            }
            if(lightweight&&entry.Display==null)
            {
                foreach(var shape in entry.Proposed)Fill(shape,0xd0d0d0,3.5,.4);
                continue;
            }
            var d=entry.Display;
            if(selected&&!block.Ready)note+=" | Preview";
            if(selected)note+=$" | {d.Built} built | {d.Lots.Count(l=>l.Proposed)} planned | {d.Used:N1} ac used | "+
                $"{d.Available:N1} ac free | {d.Missing} missing access | {d.Issues} invalid";
            if(use){Fill(d.Farmed,good,3);Fill(d.Free,gold,3);}
            foreach(var gap in d.Isolated)
            {
                if(use)Fill(gap,limited,3);
                if(errors)Outline(gap.Rings,gold,4.5);
            }
            // The survey includes clipped fragments from neighboring blocks
            // for acreage calculations. Paint the complete parcel only once.
            foreach(var lot in d.Lots)
                if(lot.Proposed||(!simple&&face.Contains(lot.Home.Point)&&painted.Add(lot.Home.parcel)))DrawLot(lot);
        }
        bool inspectedRoadside=false;
        if(detail&&!simple)
        foreach(var claim in sim.ClaimsIn(bounds))
        {
            if(s.shapes.Count>=limit)break;
            if(claim.Boundary==null||painted.Contains(claim.Home.parcel))continue;
            if(!roadside.TryGetValue(claim,out var lot))
            {
                if(inspectedRoadside&&Stopwatch.GetTimestamp()>=until){pending=true;continue;}
                inspectedRoadside=true;
                lot=new BlockDisplay.Lot(Map,claim);
                foreach(var neighbor in sim.ClaimsIn(claim.Bounds))
                    if(neighbor!=claim&&FarmPlotGeometry.Overlaps(claim.Shape,neighbor.Shape)){lot.PropertyOverlap=true;break;}
                roadside[claim]=lot;
            }
            DrawLot(lot);
        }
        if(identity&&close)
        {
            // The face walk omits isolated T and X intersections and includes
            // straight through-seams. Use registered junctions once each.
            foreach(var road in Map.Roads.PathsNear(bounds.Center,s.span*.5))
            foreach(var node in road.Junctions)
            {
                if(s.shapes.Count>=limit)break;
                if(node.Primary==road&&node.Paved&&view.Contains(node.Point)&&
                    node.Roads.Keys.Count(r=>!r.Structured&&!r.Road.farmConnector)>=2)Dot(node.Point,good);
            }
            foreach(var gap in sim.Network.Gaps)
            {
                if(s.shapes.Count>=limit)break;
                if(!view.Crosses(gap.from,gap.to))continue;
                OverlayStroke(s.shapes,gap.from,gap.to,width,gold,10);
                Dot(gap.from,gold);
            }
        }
        if(properties&&!close)note+=" | Zoom to 12 km for properties";
        if(pending)
        {
            pendingView=(view,mask);
            s.moreLayers=true;
            note+=" | Surveying lots…";
            int next=0;
            idleSurvey=deadline=>
            {
                while(next<visible.Length)
                {
                    var block=visible[next];
                    if(!planningDisplays.TryGetValue(block,out var entry))return false;
                    if(!entry.Advance(this,block,deadline,simple&&!block.Face.Contains(pin)))return true;
                    next++;
                    if(Stopwatch.GetTimestamp()>=deadline)return true;
                }
                return false;
            };
        }
        else
        {
            var drawing=new Shape[s.shapes.Count-start];
            s.shapes.CopyTo(start,drawing,0,drawing.Length);
            lastPlan=(plan,drawing,note,visible);
        }
        return note;

        void Dot(MapPoint p,int color)=>OverlayStroke(s.shapes,p,p,7.5*pixel,color,10);

        void DrawLot(BlockDisplay.Lot lot)
        {
            if(!lot.Box.Overlaps(bounds)||s.shapes.Count>=limit)return;
            // Only one fill per parcel, even when a status layer is stacked
            // on top of Planned properties.
            if(compliance)Fill(lot.Plot,lot.Compliance switch {-1=>bad,0=>good,1=>large,_=>0xadc9cc},3.5);
            else if(use)Fill(lot.Plot,lot.Invalid||!lot.Access?bad:lot.Proposed?large:good,3.5);
            else if(plots)Fill(lot.Plot,lot.Proposed?0xd0d0d0:0x949494,3.5,.4);
            if(errors&&lot.Invalid)Outline(lot.Plot.Rings,bad,4.5);
            if(!access)return;
            int color=lot.Proposed?large:good;
            if(lot.Rural!=null)
            {
                for(int i=0;i<lot.Rural.lanes.Length;i++)
                {
                    var points=lot.Rural.lanes[i].points;
                    for(int j=1;j<points.Length;j++)
                        OverlayStroke(s.shapes,points[j-1].Point,points[j].Point,width,lot.Connected(i)?color:bad,5);
                }
            }
            else if(lot.Home.parcel?.roadId>0)
                OverlayStroke(s.shapes,lot.Home.parcel.Access,lot.Home.Point,width,lot.Access?color:bad,5);
            else Dot(lot.Home.Point,bad);
        }
        void Outline(Paths64 rings,int tint,double lift)
        {
            const double units=FarmPlotGeometry.Units;
            foreach(var path in rings)
            for(int i=0;i<path.Count&&s.shapes.Count<limit;i++)
            {
                var v=path[i];var w=path[(i+1)%path.Count];
                var a=new MapPoint(v.X/units,v.Y/units);var b=new MapPoint(w.X/units,w.Y/units);
                if(view.Crosses(a,b))OverlayStroke(s.shapes,a,b,width,tint,lift);
            }
        }
        void Fill(BlockDisplay.Shape shape,int color,double lift,double opacity=.36)
        {
            if(shape==null)return;
            var vertices=shape.Fill;
            if(s.shapes.Count+vertices.Count/2>limit)return;
            for(int i=0;i+3<vertices.Count;i+=4)
            {
                var a=vertices[i];var b=vertices[i+1];var c=vertices[i+2];var d=vertices[i+3];
                Face(a,b,c);
                if(d.X!=c.X||d.Z!=c.Z)Face(a,c,d);
            }
            void Face(MapPoint a,MapPoint b,MapPoint c)=>s.shapes.Add(new Shape{
                type="tint",x=a.X,y=a.Z,x2=b.X,y2=b.Z,width=c.X,depth=c.Z,color=color,yaw=lift,z=opacity});
        }
    }

    (float[] ground,float[] surface,double pixel) contourKey;
    readonly List<Shape> contourShapes=new();
    // Trace the contour crossing of each terrain triangle. A half-open height
    // range avoids duplicate lines and keeps flat riverbeds free of stripes.
    void ContourLines(Snapshot s,Window view)
    {
        double pixel=OverlayPixel(s);
        if(contourKey==(heights,water,pixel)){s.shapes.AddRange(contourShapes);return;}
        int interval=s.span>23000?200:s.span>5000?50:10;
        int n=s.grid,stride=Math.Max(1,(n-1+127)/128);
        double step=s.span/(n-1);
        int startIndex=s.shapes.Count,limit=startIndex+18000;
        // Mountain relief can produce far more crossings than a coastal map.
        // Coarsen uniformly rather than losing the north end of a busy frame.
        for(;;stride++)
        {
            for(int j=0;j<n-1&&s.shapes.Count<limit;j+=stride)
            for(int i=0;i<n-1&&s.shapes.Count<limit;i+=stride)
            {
                int a=j*n+i,b=j*n+Math.Min(n-1,i+stride);
                int c=Math.Min(n-1,j+stride)*n+i,d=c+b-a;
                Trace(a,b,d);Trace(a,d,c);
            }
            if(s.shapes.Count<limit)break;
            s.shapes.RemoveRange(startIndex,s.shapes.Count-startIndex);
        }
        contourShapes.Clear();
        for(int i=startIndex;i<s.shapes.Count;i++)contourShapes.Add(s.shapes[i]);
        contourKey=(heights,water,pixel);
        MapPoint At(int a,int b,double h)
        {
            double t=(h-heights[a])/(heights[b]-heights[a]);
            return new MapPoint(view.West+step*(a%n+(b%n-a%n)*t),view.South+step*(a/n+(b/n-a/n)*t));
        }
        void Trace(int a,int b,int c)
        {
            if(heights[a]>heights[b])(a,b)=(b,a);
            if(heights[b]>heights[c])(b,c)=(c,b);
            if(heights[a]>heights[b])(a,b)=(b,a);
            if(heights[c]==heights[a]||heights[c]-heights[a]>interval*4)return;
            if(water[a]>heights[a]&&water[b]>heights[b]&&water[c]>heights[c])return;
            int k=(int)Math.Floor(heights[a]/interval)+1;
            for(;k*interval<=heights[c];k++)
            {
                double h=k*interval;
                var start=At(a,c,h);
                var end=h<=heights[b]?At(a,b,h):At(b,c,h);
                bool major=k%5==0;
                if(start.X!=end.X||start.Z!=end.Z)
                    OverlayStroke(s.shapes,start,end,pixel*(major?1.75:1.1),major?0x354036:0x515f44);
            }
        }
    }
}
