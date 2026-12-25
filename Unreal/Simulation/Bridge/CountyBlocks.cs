using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Clipper2Lib;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    readonly List<Shape> planningLayer=new();
    TownSimulation.Block sourceBlock;
    int blockRevision,roadRevision;
    string planSummary="";
    Func<string> blockReport;
    static readonly int[] ParcelColors={0x66bfd0,0xf7be61,0xa3d787,0xe98775,0xb7a0dc,0x467fdf};

    void ShowProposals(Window view,List<Shape> shapes)
    {
        // These polygons only exist while a claimed municipality awaits its decision.
        // Palette index follows the parcel bit in the approval mask.
        foreach(var town in Map.Towns.Towns.Values)
        {
            if(town.Proposal is not {Length:>0} parcels)continue;
            for(int i=0;i<parcels.Length;i++)
            {
                var points=parcels[i].points;
                if(!points.Any(v=>view.Contains(v.Point,200)))continue;
                DrawLand(new Paths64{FarmPlotGeometry.Path(points)},ParcelColors[i],shapes);
            }
        }
    }

    void ClearPlan()
    {
        planningLayer.Clear();
        sourceBlock=null;
        blockReport=null;
        planSummary="";
    }

    void PreviewLots(MapPoint point,Order order,Snapshot result)
    {
        ClearPlan();
        if(string.Equals(order.kind,"streets",StringComparison.OrdinalIgnoreCase))
        {
            InspectStreetPlan(point,result);
            return;
        }
        var parameters=Parameters(order);
        var sim=Map.Towns;
        long deadline=Environment.TickCount64+15000;
        while(!sim.StepNetwork())
            Require(Environment.TickCount64<=deadline,"Network survey still running. Select the block again.");
        var block=sim.Blocks.FirstOrDefault(b=>b.Face.Contains(point));
        Require(block!=null,"Click inside a closed block of roads.");
        Require(!BlockDisplay.OutlineOnly(block.Face),"Select a block smaller than 5 km across.");
        var plan=new TownSimulation.Block();
        var diagnostics=new BlockLabDiagnostics();
        foreach(var _ in sim.PreviewBlock(block,plan,parameters,diagnostics,Session.WaterCover))
            Require(Environment.TickCount64<=deadline,"This block is too large for a live preview.");
        Require(plan.Ready,diagnostics.message??"The parcel survey is incomplete.");

        // Use the same clipped areas, driveway and overlap tests as the workshop.
        // Keep the survey alive even with zero proposed lots so the player can
        // reopen an excluded street or relax an over-constrained layout.
        var display=new BlockDisplay(plan);
        foreach(var _ in display.Build(Map,plan))
            Require(Environment.TickCount64<=deadline,"This block is too large for a live preview.");
        // Only change how the detached preview is drawn. Switching between
        // Lots, Access and Houses must never place an actual home or lane.
        bool houses=order.continuation==2;
        if(!houses)
        {
            DrawLand(display.Free.Rings,0xffd44f,planningLayer);
            foreach(var part in display.Isolated)DrawLand(part.Rings,0xff9266,planningLayer);
            DrawLand(display.Farmed.Rings,0x54ff9c,planningLayer);
        }
        double total=0;
        var positions=new List<string>();
        int siteIndex=0;
        void Outline(int id,Path64 ring)
        {
            if(ring.Count<2)return;
            var line=new System.Text.StringBuilder("~").Append(id);
            foreach(var p in ring)
                line.Append(CultureInfo.InvariantCulture,$"|{p.X/FarmPlotGeometry.Units:F2}|{p.Y/FarmPlotGeometry.Units:F2}");
            positions.Add(line.ToString());
        }
        // Negative IDs reference parcel rows. Positive IDs are open street
        // centerlines so the Frontage tab can highlight a whole curved road.
        foreach(var edge in block.Face.Edges.Where(e=>TownSimulation.HasFrontage(e.Street)))
        {
            var path=new Path64();
            edge.Append(path);
            path.Add(new Point64(edge.End.Point.X*FarmPlotGeometry.Units,edge.End.Point.Z*FarmPlotGeometry.Units));
            Outline(edge.Street.Road.id,path);
        }
        foreach(var lot in display.Lots)
        {
            ++siteIndex;
            foreach(var ring in lot.Plot.Rings)Outline(-siteIndex,ring);
            var home=lot.Home;
            var parcel=home.parcel;
            var access=parcel?.Access??home.Point;
            if(lot.Proposed)total+=lot.Area;
            if(!houses)
                DrawLand(lot.Plot.Rings,lot.Invalid||!lot.Access?0xff4a4a:lot.Proposed?0x59bdff:0x54ff9c,planningLayer);
            else if(lot.Proposed)
            {
                int floors=parcel?.stories??1;
                planningLayer.Add(new Shape{type=floors<=2?"house":"building",x=home.x,y=home.z,z=Map.Height(home.Point),
                    width=parcel?.buildingWidth??10,depth=parcel?.buildingDepth??13,height=Math.Max(3,floors*2.85),
                    yaw=-home.heading,color=0xe6d8b9});
            }
            positions.Add(FormattableString.Invariant($"^{home.x:F2}|{home.z:F2}|{access.X:F2}|{access.Z:F2}|{lot.Area:F2}|{parcel?.roadId??0}|{(lot.Proposed?1:0)}|{(lot.Access?1:0)}"));
        }
        double full=block.Face.Area;
        int count=plan.Lots.Count;
        var lines=new List<string>
        {
            $"{count} lots   /   {(count>0?total/count:0):F2} ac average",
            $"{display.Reserved:F2} of {full:F2} ac proposed",
            $"Existing sites {display.Built}   /   {display.Used:F2} ac",
            $"Free {display.Available:F2} ac   /   Isolated {display.Blocked:F2} ac",
            $"Site issues {display.Issues}   /   No drive {display.Missing}",
            $"Shape {display.InvalidShapes}   /   Outside target {display.OutsideTarget}",
            $"Overlaps   {display.RoadOverlaps} road   {display.PropertyOverlaps} plot",
            $"Layout trials   {diagnostics.attempts}",
            $"Rejected   {diagnostics.failedAccess} access   {diagnostics.failedFit} fit",
            $"Rejected   {diagnostics.failedSite} site   {diagnostics.failedSize} size"
        };
        if(!string.IsNullOrWhiteSpace(diagnostics.message))lines.Add(diagnostics.message);
        var vertices=block.Face.Land.SelectMany(r=>r).ToArray();
        double minX=vertices.Min(v=>v.X)/FarmPlotGeometry.Units,maxX=vertices.Max(v=>v.X)/FarmPlotGeometry.Units;
        double minZ=vertices.Min(v=>v.Y)/FarmPlotGeometry.Units,maxZ=vertices.Max(v=>v.Y)/FarmPlotGeometry.Units;
        lines.Add(FormattableString.Invariant($"@{block.Face.Key:X8}|{full:F6}|{count}|{display.Used:F6}|{display.Reserved:F6}|{display.Available:F6}|{display.Blocked:F6}|{display.Issues}|{display.Missing}|{diagnostics.attempts}|{diagnostics.failedSite}|{diagnostics.failedSize}|{diagnostics.failedFit}|{diagnostics.failedAccess}|{(minX+maxX)*.5:F2}|{(minZ+maxZ)*.5:F2}|{Math.Max(maxX-minX,maxZ-minZ):F2}"));
        lines.AddRange(positions);
        // Road IDs are local to the selected block. Give the HUD an anchor on
        // each frontage for matching the controls to their physical locations.
        foreach(var group in block.Face.Edges.Where(e=>TownSimulation.HasFrontage(e.Street))
            .GroupBy(e=>e.Street.Road.id).OrderBy(g=>g.Key))
        {
            var edge=group.OrderByDescending(e=>Math.Abs(e.From-e.To)).First();
            var mid=edge.Street.At((edge.From+edge.To)*.5f).Point;
            lines.Add(FormattableString.Invariant($"#{group.Key}|{edge.Street.Profile.Name}|{mid.X:F2}|{mid.Z:F2}"));
        }
        sourceBlock=block;
        roadRevision=Map.Roads.Revision;
        blockRevision=block.Revision;
        planSummary=string.Join("\n",lines);
        blockReport=()=>BlockReportJson(parameters,diagnostics,display,plan);
        result.status=diagnostics.message??"Parcel preview only";
    }

    Snapshot LabReport(Order o)
    {
        var result=new Snapshot{grid=3,heights=new float[9],water=new float[9],colors=new int[9],span=1,extent=1};
        try
        {
            Require(blockReport!=null&&sourceBlock!=null&&sourceBlock.Revision==blockRevision&&
                Map.Roads.Revision==roadRevision&&Map.Towns.Blocks.Contains(sourceBlock)&&
                sourceBlock.Face.Key.ToString("X8")==o.kind,"Select the block again before exporting.");
            result.detail=blockReport();
            Require(System.Text.Encoding.UTF8.GetByteCount(result.detail)<=32*1024*1024,"Report exceeds 32 MB.");
        }
        catch(Exception e) when(e is not OutOfMemoryException)
        {
            result.ok=false;result.detail="";result.status=e.Message;
        }
        return result;
    }

    // Match BlockLabFiles' report header and geometry, but leave the actual
    // file operation to the desktop player. Diagnostics never enter the save.
    string BlockReportJson(BlockLabSettings settings,BlockLabDiagnostics diagnostics,BlockDisplay display,TownSimulation.Block plan)
    {
        var face=plan.Face;
        var report=new {
            format="Project County Block Lab",schemaVersion=1,kind="report",savedUtc=DateTime.UtcNow.ToString("o"),
            settings,blockKey=face.Key.ToString("X8"),world=Map.World?.Recipe.Code??Map.Jurisdictions.MapId,
            units="Map x/z, dimensions and access coordinates in metres. Heading in degrees. Settings setback in feet.",
            diagnostics,blockAcres=face.Area,occupiedAcres=display.Used,plannedAcres=display.Reserved,
            coveragePercent=100*(display.Used+display.Reserved)/Math.Max(.0001,face.Area),
            availableAcres=display.Available,isolatedAcres=display.Blocked,existingLots=display.Built,
            proposedLots=plan.Lots.Count,invalidLots=display.Issues,missingAccess=display.Missing,
            outsideLocalTarget=display.OutsideTarget,outline=FarmPlotGeometry.Rings(face.Outline),land=FarmPlotGeometry.Rings(face.Land),
            farmed=FarmPlotGeometry.Rings(display.Farmed.Rings),available=FarmPlotGeometry.Rings(display.Free.Rings),
            isolated=display.Isolated.SelectMany(s=>FarmPlotGeometry.Rings(s.Rings)),
            roads=face.Edges.Select(edge=>{
                var path=new Path64();
                edge.Append(path);
                var centerline=path.Select(v=>new FarmVertex(v.X/FarmPlotGeometry.Units,v.Y/FarmPlotGeometry.Units)).Append(new FarmVertex(edge.End.Point));
                return new {roadId=edge.Street.Road.id,type=edge.Street.Road.type.ToString(),
                    halfWidth=edge.Street.Profile.HalfWidth,from=edge.From,to=edge.To,centerline};
            }),
            lots=display.Lots.Select(l=>new {
                proposed=l.Proposed,access=l.Access,acres=l.Area,invalidShape=l.InvalidShape,
                roadOverlap=l.RoadOverlap,propertyOverlap=l.PropertyOverlap,
                localAcreage=l.Compliance switch{-1=>"below",0=>"within",1=>"above",_=>"outside city"},
                homes=l.Rural?.homes??new[]{l.Home},lanes=l.Rural?.lanes,
                existingLandInBlock=l.Proposed?null:FarmPlotGeometry.Rings(Clipper.Intersect(l.Plot.Rings,face.Land,FillRule.NonZero))
            })
        };
        return JsonSerializer.Serialize(report,new JsonSerializerOptions{IncludeFields=true});
    }

    static BlockLabSettings Parameters(Order o)
    {
        var v=new BlockLabSettings();
        switch((o.kind??"").ToLowerInvariant())
        {
            case "":case "auto":return v;
            case "compact":
                v.autoAcres=false;v.acres=.4f;v.setback=15;v.variation=.15f;v.rearChance=.07f;
                return v;
            case "suburban":
                v.autoAcres=false;v.acres=1.5f;v.setback=35;v.variation=.22f;
                return v;
            case "estate":
                v.autoAcres=false;v.acres=6;v.setback=90;v.variation=.30f;v.rearChance=.25f;
                return v;
            case "custom":break;
            default:throw new ArgumentException("Unknown parcel layout.");
        }
        string[] a=(o.name??"").Split(',',StringSplitOptions.TrimEntries);
        Require(a.Length is >=7 and <=103,"Expected seed, acres, variation %, aspect, setback ft, setback variation % and rear chance %.");
        int Integer(int index,int low)
        {
            Require(int.TryParse(a[index],NumberStyles.None,CultureInfo.InvariantCulture,out var number)&&number>=low,
                $"Entry {index+1} needs a whole number above {low-1}.");
            return number;
        }
        float Number(int index,float low,float high)
        {
            Require(float.TryParse(a[index],NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out float n)&&
                n>=low&&n<=high,$"Entry {index+1} must be between {low} and {high}.");
            return n;
        }
        v.seed=Integer(0,0);
        v.autoAcres=a[1].Equals("auto",StringComparison.OrdinalIgnoreCase);
        if(!v.autoAcres)v.acres=Number(1,.25f,40);
        else if(o.value!=0)
        {
            Require(o.value is >=.25 and <=40,"Fallback lot size must be between 0.25 and 40 acres.");
            v.acres=(float)o.value;
        }
        v.variation=Number(2,0,100)/100;
        v.aspect=Number(3,.5f,6);
        v.setback=Number(4,0,400);
        v.setbackVariation=Number(5,0,100)/100;
        v.rearChance=Number(6,0,100)/100;
        v.excludedRoads=Enumerable.Range(7,a.Length-7).Select(k=>Integer(k,1)).Distinct().ToArray();
        return v;
    }

    void DrawLand(Paths64 paths,int color,List<Shape> destination,string kind="field")
    {
        if(Clipper.Triangulate(paths,out var triangles,useDelaunay:false)!=TriangulateResult.success)return;
        const double u=FarmPlotGeometry.Units;
        foreach(var triangle in triangles)
        {
            var a=new MapPoint(triangle[0].X/u,triangle[0].Y/u);
            var b=new MapPoint(triangle[1].X/u,triangle[1].Y/u);
            var c=new MapPoint(triangle[2].X/u,triangle[2].Y/u);
            destination.Add(new Shape{type=kind,x=a.X,y=a.Z,z=Map.Height(a),x2=b.X,y2=b.Z,z2=Map.Height(b),
                width=c.X,depth=c.Z,height=Map.Height(c),color=color});
        }
    }
}
