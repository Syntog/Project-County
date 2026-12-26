using System;
using System.Collections.Generic;
using System.Linq;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    Snapshot LocationAt(Order o)
    {
        var p=Bound(new(o.x,o.y));
        return new Snapshot{grid=3,heights=new float[9],water=new float[9],colors=new int[9],
            cx=p.X,cy=p.Z,span=1,extent=Map.ExtentMetres,location=LocationNames(p)};
    }

    // Tile samples are reused across simulation ticks. Terrain and water have independent
    // revisions so an active wave doesn't force resampling the soil and road grades.
    (TerrainMap map,int revision,int roads,double x,double z,double size,int n,bool market) tile;
    string colorMode;
    int lastWater;
    float[] heights=[],water=[],unrefined=[];
    int[] colors=[];
    List<Shape> tileRoads,treeSites,dryTrees;
    readonly record struct Window(double West,double South,double East,double North)
    {
        public bool Contains(MapPoint p,double pad=0)=>p.X>=West-pad&&p.Z>=South-pad&&p.X<=East+pad&&p.Z<=North+pad;
        public bool Crosses(MapPoint a,MapPoint b,double pad=0)=>Math.Min(a.X,b.X)<=East+pad&&Math.Max(a.X,b.X)>=West-pad&&
            Math.Min(a.Z,b.Z)<=North+pad&&Math.Max(a.Z,b.Z)>=South-pad;
    }

    // The camera remains in the player's coordinates. Only the sampled frame
    // is snapped, so a save, export or network update never inherits its origin.
    (double x,double z,double width,int grid) DisplayWindow(Order o)
    {
        var extent=Map.ExtentMetres;
        var span=Math.Clamp(game.Span,28,extent);
        double radius=span*.5;
        var cx=Math.Clamp(game.Focus.X,radius,extent-radius);
        var cy=Math.Clamp(game.Focus.Z,radius,extent-radius);
        if(!o.partition || o.action is "new" or "load" or "disconnect")
            return (cx,cy,span,Math.Clamp(o.grid>0?o.grid:129,2,513));

        // Keep the original Alpine overlook and both corner cameras on the
        // baked lattice. Terrain() still samples live grades and brush edits.
        if(span is >=1000 and <=10000 &&
           Map.World?.Recipe.Code=="PCW20-MT-360183-50-50-50-50-A085067050050050050050" &&
           Math.Max(Math.Abs(cx-132000),Math.Abs(cy-232000))+radius<=5000.01)
            return (132000,232000,10000,505);

        // Four zoom bands per octave. A quarter-frame step shifts the
        // lattice by exactly two of the eight Landscape components. Even
        // halfway between centers the camera fits inside the sampled area.
        double quantum=Math.ScaleB(1,Math.ILogB(span)-2);
        double width=Math.Min(extent,1.5*Math.Ceiling(span/quantum)*quantum);
        double stride=width*.25,half=width*.5;
        double Snap(double value)=>Math.Clamp(Math.Round(value/stride)*stride,half,extent-half);
        return (Snap(cx),Snap(cy),width,o.grid>200?505:169);
    }

    void Capture(Snapshot output,Order o)
    {
        string mode=string.IsNullOrEmpty(o.overlay)&&o.action=="view"?o.kind:o.overlay;
        mode=(mode??"").ToLowerInvariant();
        string[] layers=string.IsNullOrEmpty(o.layers)?[]:
            o.layers.Split(',',StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        bool layered=layers.Length>0;
        bool natural=KeepsTerrain(mode,layers);
        bool scenery=mode=="" && (!layered || layers.All(k=>k is "counties" or "states" or "cities" or "contours"));
        // Analysis can change the color ramp, never the sampling lattice.
        // Otherwise streets, grades and river widths jump when a box is checked.
        var (cx,cy,span,grid)=DisplayWindow(o);
        double radius=span*.5;
        var window=new Window(cx-radius,cy-radius,cx+radius,cy+radius);
        output.cx=cx;output.cy=cy;output.span=span;output.extent=Map.ExtentMetres;
        output.cameraSpan=Math.Clamp(game.Span,28,output.extent);
        double margin=output.cameraSpan*.5;
        output.cameraX=Math.Clamp(game.Focus.X,margin,output.extent-margin);
        output.cameraY=Math.Clamp(game.Focus.Z,margin,output.extent-margin);
        output.yaw=game.Yaw;output.pitch=game.Pitch;
        output.network=Session.IsHost?$"Host | {Session.Port} | {Session.Players}/8":
            Session.IsGuest?"Guest | "+Session.Status:"";
        output.grid=grid;
        output.seconds=game.Seconds;
        output.towns=Map.Towns.Towns.Count;
        output.farms=Map.Farms.Farms.Count;
        output.roads=Map.Roads.Roads.Count;
        output.seed=Map.World?.Recipe.Code??"Cedar Coast";
        output.region=Map.Jurisdictions.CityAt(game.Focus)?.Name??Map.Jurisdictions.CountyAt(game.Focus)?.Name??"Open territory";
        output.name=game.Name;
        output.saves=saveNames;
        output.saveDetails=saveDetails;
        output.location=LocationNames(game.Focus);
        output.mapTitle=Map.World?.Recipe.TypeName??(game.Starter?"Cedar Works":IsCrossing()?"Granite Narrows":"Cedar Coast");
        output.undo=Map.CanUndo;
        output.redo=Map.CanRedo;
        output.rural=Map.Towns.RuralEnabled;
        output.autofarms=Session.AutomaticFarmsEnabled;
        // Each household counts once even when an outlying property has been incorporated.
        output.population=3*(Map.Towns.Towns.Values.Sum(t=>t.StreetHouseholds)+Map.Towns.RuralHomes+output.farms);
        Map.Towns.RefreshEconomy();
        output.jobs=Map.Towns.Workplaces.Sum(w=>Map.Towns.WorkplaceEconomy(w).Jobs);
        if(inspection is MapPoint target&&Math.Abs(game.Seconds-surveyedAt)>=1)
        {
            lastDetail=Inspect(target);
            surveyedAt=game.Seconds;
        }
        output.detail=lastDetail;
        Terrain(output,window,natural?"":mode);
        output.naturalView=natural;
        if(o.horizon)Horizon(output);
        bool analysis=SurveyLayer(output,window,mode);
        Buildings(output.shapes,window,scenery && sourceBlock==null && span<=26000);
        if(tileRoads==null)
        {
            var roads=new List<Shape>();
            Roads(roads,window,span);
            tileRoads=roads;
        }
        output.shapes.AddRange(tileRoads);
        if(mode is "roadnet" or "structures")RoadDiagnostic(output,window,mode);
        if(mode=="county")ShowProposals(window,output.shapes);
        if(mode=="streets")ShowStreetPlans(window,output.shapes);
        if(layered)ApplyOverlays(output,window,layers,mode);
        // Give line overlays first use of the draped mesh budget. Preserve
        // crops and trees underneath them, including the settlement outlines.
        if((!layered||scenery)&&!analysis)Farmland(output.shapes,window,span);
        if(sourceBlock!=null)
        {
            if(sourceBlock.Revision!=blockRevision||Map.Roads.Revision!=roadRevision||!Map.Towns.Blocks.Contains(sourceBlock))ClearPlan();
            else
            {
                output.shapes.AddRange(planningLayer);
                output.detail=planSummary;
            }
        }
        if((!layered||scenery)&&!analysis&&span<=(o.partition?26000:16000))Forest(output.shapes,window,span);
        RegionalRivers(output,window);
    }

    // Match each coordinate exactly. Clamping at the map edge can shift a window
    // by a fractional cell, and even a one-ulp difference can cross a shore.
    static int[] SharedAxis(double start,double previous,double step,int n)
    {
        int shift=(int)Math.Round((start-previous)/step);
        var indices=new int[n];
        for(int i=0;i<n;i++)
        {
            int old=i+shift;
            indices[i]=(uint)old<n && start+i*step==previous+old*step?old:-1;
        }
        return indices;
    }

    void Terrain(Snapshot s,Window area,string mode)
    {
        int n=s.grid;
        double step=s.span/(n-1);
        bool market=!Map.IsProcedural && HasMarketAnchors();
        var key=(Map,game.GroundRevision,Map.Roads.Revision,s.cx,s.cy,s.span,n,market);
        bool renew=key!=tile;
        bool recolor=colorMode!=mode;
        bool cache=n is 169 or 505;
        bool overlap=renew && cache && tile.map==Map && tile.revision==game.GroundRevision &&
            tile.roads==Map.Roads.Revision && tile.market==market && tile.n==n &&
            tile.size==s.span && Math.Abs(tile.x-s.cx)<s.span && Math.Abs(tile.z-s.cy)<s.span;
        int[] cols=overlap?SharedAxis(area.West,tile.x-tile.size*.5,step,n):null;
        int[] rows=overlap?SharedAxis(area.South,tile.z-tile.size*.5,step,n):null;
        int Previous(int i,int j)=>overlap && cols[i]>=0 && rows[j]>=0 ? rows[j]*n+cols[i] : -1;
        var previousHeights=heights;
        if(renew)
        {
            // These lists depend on exactly the tile inputs above, including
            // road revision, grades, world identity and starter vegetation.
            tileRoads=treeSites=null;
            heights=new float[n*n];
            // At regional zoom adjacent vertices share no source samples.
            // Avoid retaining a million one-use dictionary entries on Ultra.
            int sourceSide=Math.Min(n,2+(int)Math.Ceiling(s.span/TerrainMap.Spacing));
            var sampled=step<2*TerrainMap.Spacing?new Dictionary<long,float>(sourceSide*sourceSide,TerrainMap.SampleKeys):null;
            for(int j=0;j<n;j++)
            for(int i=0;i<n;i++)
            {
                int old=Previous(i,j);
                heights[j*n+i]=old>=0?unrefined[old]:Map.Height(new MapPoint(area.West+i*step,area.South+j*step),sampled);
            }
            // The road pass blends with the source. Reapplying it to a finished
            // tile would deepen every verge on each trip across the same street.
            unrefined=cache && NeedsRoadGrades(n,step)?(float[])heights.Clone():heights;
            RefineRoadGrades(heights,n,area,step);
        }
        // Changing a survey ramp needs new colors, but the same immutable
        // geometry, road grades, water levels and plant locations.
        if(renew||recolor)
        {
            var previousColors=colors;
            colors=new int[n*n];
            for(int j=0;j<n;j++)
            for(int i=0;i<n;i++)
            {
                int at=j*n+i;
                int old=recolor?-1:Previous(i,j);
                // Color depends on both backwards differences. Recompute the new
                // edges and any pixel whose road grade or neighbors changed.
                if(old>=0 && i>0 && j>0 && cols[i]>0 && rows[j]>0 &&
                    heights[at]==previousHeights[old] && heights[at-1]==previousHeights[old-1] &&
                    heights[at-n]==previousHeights[old-n])
                {
                    colors[at]=previousColors[old];
                    continue;
                }
                var p=new MapPoint(area.West+i*step,area.South+j*step);
                var slope=Math.Max(Math.Abs(heights[at]-heights[i==0?at+1:at-1]),
                    Math.Abs(heights[at]-heights[j==0?at+n:at-n]))/step;
                colors[at]=ColorAt(p,heights[at],slope,mode);
            }
        }
        if(renew||lastWater!=game.WaterRevision)
        {
            dryTrees=null;
            var previousWater=water;
            water=new float[n*n];
            for(int j=0;j<n;j++)
            for(int i=0;i<n;i++)
            {
                int old=lastWater==game.WaterRevision?Previous(i,j):-1;
                if(old>=0){water[j*n+i]=previousWater[old];continue;}
                var p=new MapPoint(area.West+i*step,area.South+j*step);
                float level=TerrainSession.SurfaceAt(Map,game.Water.Surfaces,p,true);
                water[j*n+i]=float.IsFinite(level)?level:-9999f;
            }
            lastWater=game.WaterRevision;
        }
        tile=key;
        colorMode=mode;
        s.heights=heights;s.water=water;s.colors=colors;
    }

    static int Blend(int a,int b,double t)
    {
        t=Math.Clamp(t,0,1);
        int Channel(int shift)=>(int)Math.Round(((a>>shift)&255)*(1-t)+((b>>shift)&255)*t);
        return Channel(16)<<16|Channel(8)<<8|Channel(0);
    }

    static uint Hash(int x,int y)
    {
        unchecked
        {
            uint v=(uint)x*0x7feb352d^(uint)y*0x846ca68b;
            v^=v>>16;v*=0x7feb352d;v^=v>>15;v*=0x846ca68b;return v^(v>>16);
        }
    }

    int ColorAt(MapPoint p,float height,double slope,string mode)
    {
        switch(mode)
        {
            case "fertility":
                float f=Map.Fertility(p);
                return f<0?0x9b9684:Blend(0xb77442,0x358441,f*.01);
            case "slope":return Blend(0x71b27e,0xbc4239,slope*4);
            case "elevation":return height<0?0x367e98:height<500?Blend(0x348271,0xb6b868,height/500):Blend(0xb6b868,0xfaf6eb,(height-500)/1400);
            case "forest":return Blend(0xc6c689,0x155341,Map.Woodland(p.X,p.Z));
            case "water":return Map.WaterKind(p.X,p.Z)!=0?0x3377a6:0xb9bca3;
            case "county" or "government" or "city" or "rural" or "state" or "nation":
                return GovernmentColor(p,mode);
        }
        if(height<1.5)return 0xc5b996;
        float cover=Map.Woodland(p.X,p.Z);
        double climate=Math.Sin(p.X*.003+Math.Cos(p.Z*.0035))*.15+Math.Cos(p.Z*.006+p.X*.0041)*.10+.50;
        int meadow=Blend(0xb4ad6a,0x799858,climate);
        bool cultivated=MarketGroves(p,height,out var restored);
        if(cultivated)cover=restored;
        int soil=Blend(meadow,0x356749,cover*.95);
        if(!cultivated&&Map.ForestCleared(p))soil=Blend(soil,0xa79063,.38);
        soil=Blend(soil,0x868278,(slope-.22)*2.4);
        return Blend(soil,0xe7ece7,(height-1700)/750);
    }

    static string MunicipalReport(TownSimulation.Town town)
    {
        string policy=town.Restricted?"Expansion restricted":town.Claimed?"Council review":"Automatic expansion";
        if(town.Proposal is {Length:>0} items)
            policy=$"{(town.Deferred?"Deferred":"Pending")} | {items.Length} parcels | {items.Sum(v=>v.Acres):N1} ac";
        string homes=town.EconomicGrowth?$"{town.HouseholdCount}/{town.HouseholdTarget} homes":$"{town.HouseholdCount} homes";
        return $"{town.Name} | {town.Stage} | {town.Residents:N0} residents | {homes} | {policy}";
    }

    string Inspect(MapPoint p)
    {
        var farm=Map.Farms.At(p);
        if(farm!=null)return InspectAgriculture(farm,p);
        foreach(var w in Map.Towns.Workplaces)
        {
            var site=w.site;
            if(Math.Abs(site.x-p.X)>65||Math.Abs(site.z-p.Z)>65||
               !FarmPlotGeometry.Contains(FarmPlotGeometry.Paths(site.parcel.boundary),p))continue;
            if(w.kind==IndustryKind.OneWorldTradeCenter)return "One World Trade Center  |  541.3 m  |  Landmark";
            var econ=Map.Towns.WorkplaceEconomy(w);
            string label=w.kind switch {IndustryKind.Grocery=>"Grocery",IndustryKind.Plaza=>"Processor campus",_=>"Food processor"};
            string trade=w.kind==IndustryKind.Grocery?$"{econ.ImportedGoods:N0} imported":$"{econ.ExportedGoods:N0} exported";
            return $"{label} | {econ.Jobs} jobs | {econ.Households} homes supported | {econ.Goods:N0} goods/month | "+
                $"{econ.LocalGoods:N0} local | {trade} | Monthly sales {econ.Sales:N0} USD | Payroll {econ.Payroll:N0} | Profit {econ.Profit:N0}";
        }
        var road=Map.Roads.Pick(p,4,out _);
        if(road!=null)return $"Road {road.Road.id}  |  {road.Profile.Name}  |  {road.Length:N0} m  |  {road.GradePercent:F1}% grade";
        var town=Map.Towns.At(p);
        if(town!=null)return MunicipalReport(town);
        var survey=Map.Suitability.At(p.X,p.Z);
        var county=Map.Jurisdictions.CountyAt(p)?.Name??"Open land";
        var outlook=Map.Towns.EconomyAt(p);
        return $"{county} | {Map.GroundHeight(p):N1} m | {survey.Grade:F1}% slope | {survey.Fertility}/100 soil | "+
            $"Housing {survey.Housing} | Industry {survey.Industry} | Farming {survey.Agriculture} | Nearby jobs {outlook.Jobs} | Demand {outlook.Households} homes";
    }
}
