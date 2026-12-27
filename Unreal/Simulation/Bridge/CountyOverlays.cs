using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // The bit positions in a GameState are part of the original save format.
    // The last enabled option in each group selects the visible legend.
    static readonly string[] PlanKeys=["blocks","properties","utilization","access","validation","compliance","history"];
    static readonly string[] GrowthKeys=["arterials","neighborhoods","subdivisions","localplans","pressure","widening"];

    // Only layers that actually supply a ground raster need a tinted surface.
    // Boundaries, plans and route diagnostics are draped geometry.
    static bool KeepsTerrain(string mode,string[] layers)
    {
        if(mode is not ("" or "pressure" or "neighborhoods" or "subdivisions" or "arterials" or
            "widening" or "streets" or "roadnet" or "structures" or "parcels"))return false;
        return !layers.Any(k=>k is "fertility" or "phases" or "depth" or "shoreline");
    }

    static void SaveLayers(GameState state,string layers)
    {
        var keys=(layers??"").Split(',',StringSplitOptions.RemoveEmptyEntries);
        state.roadOverlay=keys.Contains("roadnet");
        state.structureOverlay=keys.Contains("structures");
        state.streetPlanOverlay=keys.Contains("streets");
        state.farmOverlay=keys.Contains("parcels");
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
        if(On("fertility")||On("phases")||On("depth")||On("shoreline"))
            LayerColors(s,view,On("fertility"),On("phases"),On("depth"),On("shoreline"));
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

    (int[] source,float[] level,bool soil,bool phases,bool depth,bool shore,int phaseRevision) layerKey;
    int[] layerColors;
    void LayerColors(Snapshot s,Window view,bool soil,bool phases,bool depth,bool shore)
    {
        var key=(s.colors,water,soil,phases,depth,shore,Map.Towns.PhaseRevision);
        if(key==layerKey){s.colors=layerColors;return;}
        int n=s.grid;
        double step=s.span/(n-1);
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
            var p=Bound(new(view.West+i*step,view.South+j*step));
            if(soil)pixels[at]=ColorAt(p,heights[at],0,"fertility",labPoints?[at]);
            if(phases&&Map.Jurisdictions.CityAt(p) is {} city)
            {
                float t=Math.Clamp(city.SettlementPhase(p),0,1)*4;
                int k=Math.Min(3,(int)t);
                pixels[at]=Blend(pixels[at],Blend(ScoreRamp[k],ScoreRamp[k+1],t-k),.65);
            }
            if(depth)pixels[at]=Blend(pixels[at],0x858d80,.45);
            if(shore&&(i>0&&Wet(at-1)||i<n-1&&Wet(at+1)||j>0&&Wet(at-n)||j<n-1&&Wet(at+n)))
                pixels[at]=0xffdb68;
        }
        layerKey=key;
        s.colors=layerColors=pixels;
    }

    // Overlay strips are draped by Field() on the Unreal side. There is no
    // need to re-sample the procedural world at the corners of every stroke.
    static void OverlayStroke(List<Shape> shapes,MapPoint a,MapPoint b,double width,int color,double lift=0)
    {
        double dx=b.X-a.X,dz=b.Z-a.Z,length=Math.Sqrt(dx*dx+dz*dz);
        if(length<.001)return;
        double x=-dz*width*.5/length,z=dx*width*.5/length;
        shapes.Add(new Shape{type="field",x=a.X-x,y=a.Z-z,x2=b.X-x,y2=b.Z-z,width=b.X+x,depth=b.Z+z,color=color,yaw=lift});
        shapes.Add(new Shape{type="field",x=a.X-x,y=a.Z-z,x2=b.X+x,y2=b.Z+z,width=a.X+x,depth=a.Z+z,color=color,yaw=lift});
    }

    // Neighborhood schemes include completed subdivision streets. The separate
    // roads panel shows citywide, as-yet-unbuilt routes and their reservations.
    void NeighborhoodRoutes(Snapshot s,Window view)
    {
        if(s.span>25000)return;
        int limit=s.shapes.Count+12000;
        double width=Math.Max(.8,s.span*.0016);
        foreach(var town in Map.Towns.Towns.Values)
        {
            if(town.Development is not {} city)continue;
            foreach(var district in city.districts)
            foreach(var line in district.streets)
                Route(line,line.type==RoadType.Collector?0x63e1ee:0xffd44f,true,width);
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
        int limit=s.shapes.Count+16000;
        if(states&&regional!=null)foreach(int id in regional.BorderIds)Trace(id,0xa3e2ff,.0035);
        foreach(var area in catalog.Areas)
        {
            if(area.IsCity?!cities:!counties)continue;
            foreach(int edge in area.Ring)
                Trace(Math.Abs(edge)-1,area.IsCity?0x8cfadb:0xfccc7a,area.IsCity?.0018:.0026);
        }
        void Trace(int id,int color,double thickness)
        {
            if(s.shapes.Count>=limit||!borders.Add(id))return;
            var points=catalog.BorderPoints(id);
            var a=points[0].Point;
            double width=Math.Max(.3,s.span*thickness);
            for(int i=1;i<points.Count&&s.shapes.Count<limit;i++)
            {
                var b=points[i].Point;
                if(i+1<points.Count&&Math.Abs(a.X-b.X)+Math.Abs(a.Z-b.Z)<width*.65)continue;
                if(view.Crosses(a,b))OverlayStroke(s.shapes,a,b,width,color);
                a=b;
            }
        }
    }

    // Use the simulator's incremental surveys and its original lot validation.
    // Polling a visible block must never place a home or reserve land.
    readonly Dictionary<TownSimulation.Block,BlockDisplay> planningDisplays=new();
    RoadBlocks planningNetwork;
    static readonly int[] BlockTints=[0xffbdc7,0x99dbff,0xebd4ff,0xffe8a1,0xb0face,0xffc79c,0xb3bfff,0xd6f7a8];
    string PlanningOverlay(Snapshot s,Window view,MapPoint pin,Func<string,bool> on)
    {
        const int good=0x54ff9c,bad=0xff4a4a,large=0x59bdff,gold=0xffd44f,limited=0xff852b;
        var sim=Map.Towns;
        long until=Environment.TickCount64+12;
        while(!sim.StepNetwork())if(Environment.TickCount64>=until)return "Checking road connections...";
        if(planningNetwork!=sim.Network)
        {
            planningNetwork=sim.Network;
            planningDisplays.Clear();
        }
        bool identity=on("blocks"),plots=on("properties"),use=on("utilization"),access=on("access");
        bool errors=on("validation"),compliance=on("compliance"),history=on("history");
        bool detail=(plots||use||access||errors||compliance)&&s.span<=12000;
        var bounds=new FarmBounds(view.West,view.South,view.East,view.North);
        var visible=sim.Blocks.Where(b=>b.Face.Box.Overlaps(bounds)).OrderBy(b=>
            Math.Abs(pin.X-b.Face.Box.Center.X)+Math.Abs(pin.Z-b.Face.Box.Center.Z)).Take(256).ToArray();
        if(planningDisplays.Count>300)
            foreach(var b in planningDisplays.Keys.Where(b=>!visible.Contains(b)).ToArray())planningDisplays.Remove(b);
        string note=$"{sim.Blocks.Count:N0} blocks | {sim.Network.Gaps.Count:N0} near misses";
        if(!detail&&s.span>12000)note+=" | Zoom to 12 km for properties";
        int limit=s.shapes.Count+16000;
        double width=Math.Max(.24,s.span*.0015);
        foreach(var block in visible)
        {
            if(s.shapes.Count>=limit)break;
            var face=block.Face;
            bool selected=face.Contains(pin);
            if(selected)note=$"Block {face.Key:X8} | {face.Area:N2} ac";
            int tint=history?(block.History.Count<2?large:sim.PlanTime-block.History[0].time<60?gold:0x87e6c4):
                BlockTints[(int)(face.Key%BlockTints.Length)];
            if(identity||history)
            {
                if(BlockDisplay.OutlineOnly(face))Outline(face.Land,tint,2.5);
                else Fill(new BlockDisplay.Shape(face.Land),tint,2.5);
            }
            if(selected&&history&&block.History.Count>0)
                note+=$" | {block.History.Count} revisions | {block.History[0].reason}";
            if(!detail||BlockDisplay.OutlineOnly(face))continue;
            if(!block.Ready&&Environment.TickCount64<until)
                while(!sim.StepPlan(block,Session.WaterCover)&&Environment.TickCount64<until){}
            if(!planningDisplays.TryGetValue(block,out var d)||d.Revision!=block.Revision)
            {
                if(Environment.TickCount64>=until)
                {
                    if(selected)note+=" | Surveying properties...";
                    continue;
                }
                d=new BlockDisplay(block);
                foreach(var _ in d.Build(Map,block)){}
                planningDisplays[block]=d;
            }
            if(selected)note+=$" | {d.Built} built | {block.Lots.Count} planned | {d.Used:N1} ac used | "+
                (block.Ready?$"{d.Available:N1} ac free | {d.Missing} missing access | {d.Issues} invalid":"Surveying land...");
            if(use){Fill(d.Farmed,good,3);Fill(d.Free,gold,3);}
            foreach(var gap in d.Isolated)
            {
                if(use)Fill(gap,limited,3);
                if(errors)Outline(gap.Rings,gold,4.5);
            }
            foreach(var lot in d.Lots)DrawLot(lot);
        }
        if(detail&&Environment.TickCount64<until)
        foreach(var claim in sim.ClaimsIn(bounds))
        {
            if(Environment.TickCount64>=until||s.shapes.Count>=limit)break;
            if(claim.Boundary==null||visible.Any(b=>b.Face.Contains(claim.Home.Point)))continue;
            var lot=new BlockDisplay.Lot(Map,claim);
            foreach(var neighbor in sim.ClaimsIn(claim.Bounds))
                if(neighbor!=claim&&FarmPlotGeometry.Overlaps(claim.Shape,neighbor.Shape)){lot.PropertyOverlap=true;break;}
            DrawLot(lot);
        }
        if(identity)
        {
            foreach(var p in sim.Network.Nodes)
            {
                if(s.shapes.Count>=limit)break;
                if(view.Contains(p))OverlayStroke(s.shapes,new(p.X-width*2,p.Z),new(p.X+width*2,p.Z),width*4,good,10);
            }
            foreach(var gap in sim.Network.Gaps)
            {
                if(s.shapes.Count>=limit)break;
                if(view.Crosses(gap.from,gap.to))OverlayStroke(s.shapes,gap.from,gap.to,width*2,gold,10);
            }
        }
        return note;

        void DrawLot(BlockDisplay.Lot lot)
        {
            if(!lot.Box.Overlaps(bounds)||s.shapes.Count>=limit)return;
            int tint=compliance?lot.Compliance switch {-1=>bad,0=>good,1=>large,_=>0xadc9cc}:
                lot.Invalid||!lot.Access?bad:lot.Proposed?large:good;
            if(use||compliance)Fill(lot.Plot,tint,3.5);
            if(plots)Outline(lot.Plot.Rings,lot.Proposed?large:0xf0fafa,4);
            if(errors&&lot.Invalid)Outline(lot.Plot.Rings,bad,4.5);
            if(!access)return;
            int color=lot.Proposed?large:good;
            if(!lot.Access)Outline(lot.Plot.Rings,bad,4.5);
            if(lot.Rural!=null)
            {
                for(int i=0;i<lot.Rural.lanes.Length;i++)
                {
                    var points=lot.Rural.lanes[i].points;
                    for(int j=1;j<points.Length;j++)
                        OverlayStroke(s.shapes,points[j-1].Point,points[j].Point,width,lot.Connected(i)?color:bad,5);
                }
            }
            else if(lot.Home.parcel!=null)
                OverlayStroke(s.shapes,lot.Home.parcel.Access,lot.Home.Point,width,lot.Access?color:bad,5);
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
        void Fill(BlockDisplay.Shape shape,int color,double lift)
        {
            if(shape==null)return;
            var vertices=shape.Fill;
            for(int i=0;i+3<vertices.Count&&s.shapes.Count<limit;i+=4)
            {
                var a=vertices[i];var b=vertices[i+1];var c=vertices[i+2];var d=vertices[i+3];
                Face(a,b,c);
                if(d.X!=c.X||d.Z!=c.Z)Face(a,c,d);
            }
            void Face(MapPoint a,MapPoint b,MapPoint c)=>s.shapes.Add(new Shape{
                type="field",x=a.X,y=a.Z,x2=b.X,y2=b.Z,width=c.X,depth=c.Z,color=color,yaw=lift});
        }
    }

    (float[] ground,float[] surface) contourKey;
    readonly List<Shape> contourShapes=new();
    // Trace the contour crossing of each terrain triangle. A half-open height
    // range avoids duplicate lines and keeps flat riverbeds free of stripes.
    void ContourLines(Snapshot s,Window view)
    {
        if(contourKey==(heights,water)){s.shapes.AddRange(contourShapes);return;}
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
        contourKey=(heights,water);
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
                OverlayStroke(s.shapes,start,end,s.span*(major?.00145:.0009),major?0x354036:0x515f44);
            }
        }
    }
}
