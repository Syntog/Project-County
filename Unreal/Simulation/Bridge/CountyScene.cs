using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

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
    LabTerrainField tileLab;
    LabTerrainPoint[] labPoints,labScratch;
    uint[] labSurface=[];

    void WriteLabLayers(uint[] plane,int i,MapPoint p,in LabTerrainPoint site)
    {
        // A cleared field retains its soil, sediment and floodplain.
        plane[4*i]=site.Banks;
        plane[4*i+1]=Map.ForestCleared(p)?site.Climate&0xffff0000u:site.Climate;
        static uint Velocity(float v)=>(ushort)(short)Math.Clamp(MathF.Round(v*8191),-32767f,32767f);
        plane[4*i+2]=Velocity(site.FlowX)|(Velocity(-site.FlowZ)<<16);
        // Keep the water datum on the dry side too. The crossing of a
        // shallow beach may be only millimetres above or below sea level.
        plane[4*i+3]=BitConverter.SingleToUInt32Bits(site.Stage);
    }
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
        // At eye level a narrow field of view still needs the surrounding
        // trees. Keep the full-density planting window through the closest
        // wheel steps, independently of the camera's actual view distance.
        if(Map.Atlas?.Lab!=null)width=Math.Min(extent,Math.Max(144,width));
        double stride=width*.25,half=width*.5;
        double Snap(double value)=>Math.Clamp(Math.Round(value/stride)*stride,half,extent-half);
        // A 169-point grid skips over kilometres of estuaries at map scale.
        // Use the full Landscape lattice for regional TL8 views at every preset.
        return (Snap(cx),Snap(cy),width,o.grid>200 || (Map.Atlas?.Lab!=null && width>=8192)?505:169);
    }

    // A base belongs to one displayed scene, not just a world seed. Even
    // another view of the same place must present its last accepted token.
    int layerBase,nextLayerBase;
    (double x,double y,double span,int grid,bool horizon) layerWindow;
    int layerStart;

    void PaintLayers(Snapshot output,Window window,string[] layers,string mode)
    {
        if(layers.Length!=0)ApplyOverlays(output,window,layers,mode);
        if(mode=="ownership")output.detail=OwnershipReport(inspection??game.Focus,output.span);
        AnalysisTile(output,window,mode=="fertility"||layers.Contains("fertility"),mode=="phases"||layers.Contains("phases"),
            mode=="ownership"||layers.Contains("ownership"));
    }

    void NativeLayers(Snapshot output,Window window,string[] layers)
    {
        // The road diagnostic reads existing road segments to build its
        // centerlines. Do not send those source segments a second time.
        if(output.layerOnly&&(layers.Contains("roadnet")||layers.Contains("structures")))
            output.shapes.AddRange(tileRoads);
        int start=output.shapes.Count;
        PaintLayers(output,window,layers,"");
        if(output.layerOnly&&start>0)output.shapes.RemoveRange(0,start);
        // Use the overlay mesh for analysis triangles. Farmland, yards,
        // buildings and all physical colliders stay on their original mesh.
        for(int i=output.layerOnly?0:start;i<output.shapes.Count;i++)
        {
            var shape=output.shapes[i];
            if(shape.type=="field"){shape.type="tint";shape.z=.78;}
        }
        output.layerBase=layerBase;
        output.layerStart=layerStart;
    }

    void Capture(Snapshot output,Order o)
    {
        string mode=string.IsNullOrEmpty(o.overlay)&&o.action=="view"?o.kind:o.overlay;
        mode=(mode??"").ToLowerInvariant();
        string[] layers=string.IsNullOrEmpty(o.layers)?[]:
            o.layers.Split(',',StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        output.incrementalLayers=o.layerUpdates;
        bool layered=layers.Length>0;
        bool natural=KeepsTerrain(mode,layers);
        bool scenery=mode is "" or "phases" or "ownership" && layers.All(k=>k is "counties" or "states" or "cities" or "contours" or "phases" or "ownership");
        // Analysis can change the color ramp, never the sampling lattice.
        // Otherwise streets, grades and river widths jump when a box is checked.
        var (cx,cy,span,grid)=DisplayWindow(o);
        double radius=span*.5;
        var window=new Window(cx-radius,cy-radius,cx+radius,cy+radius);
        bool native=o.layerUpdates&&output.ok&&natural&&mode==""&&sourceBlock==null&&!recording&&
            !Session.IsGuest&&!Session.IsHost;
        var requested=(cx,cy,span,grid,o.horizon);
        bool patch=native&&o.action=="view"&&layerBase!=0&&o.layerBase==layerBase&&
            layerWindow==requested&&tileRoads!=null&&tile.map==Map&&tile.revision==game.GroundRevision&&
            tile.roads==Map.Roads.Revision&&lastWater==game.WaterRevision;
        if(!patch)layerBase=0;
        if(native)scenery=true;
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
        if(patch)
        {
            output.layerOnly=output.naturalView=true;
            output.heights=heights;
            output.water=water;
            output.colors=colors;
            NativeLayers(output,window,layers);
            return;
        }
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
        if(!native)PaintLayers(output,window,layers,mode);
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
        if(native)
        {
            layerWindow=requested;
            layerBase=nextLayerBase=nextLayerBase==int.MaxValue?1:nextLayerBase+1;
            layerStart=output.shapes.Count;
            NativeLayers(output,window,layers);
        }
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

    // Pitch widens narrow reaches for an overview. Near the camera the bed
    // and waterline must use the same physical profile as construction.
    static LabTerrainPoint RenderLabPoint(LabTerrainField lab,double x,double z,double step)=>
        step>18?lab.Sample(x,z,step):lab.Sample(x,z);

    static float NaturalLabWater(in LabTerrainPoint point,float height)=>
        point.Water!=0 && point.Stage>height?point.Stage:DryHorizon;

    bool HasWaterPage(MapPoint p)
    {
        var pages=game.Water.Surfaces;
        return pages.Count>0 && pages.TryGetValue(WaterWorld.TileAt(p.X,p.Z,Map.SampleCount/WaterFlow.Side),
            out var page) && page.Depth!=null;
    }

    void Terrain(Snapshot s,Window area,string mode)
    {
        int n=s.grid;
        double step=s.span/(n-1);
        var lab=Map.Atlas?.Lab;
        bool market=!Map.IsProcedural && HasMarketAnchors();
        var key=(Map,game.GroundRevision,Map.Roads.Revision,s.cx,s.cy,s.span,n,market);
        bool renew=key!=tile || lab!=tileLab;
        bool recolor=colorMode!=mode;
        bool cache=n is 169 or 505;
        bool overlap=renew && cache && lab==tileLab && tile.map==Map && tile.revision==game.GroundRevision &&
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
            // Keep the immutable samples when a stroke or road changes the
            // final grade. Color and water-only updates read them in place.
            if(lab==null)labPoints=labScratch=null;
            else if(lab!=tileLab || tile.n!=n || tile.size!=s.span || tile.x!=s.cx || tile.z!=s.cy)
            {
                // Neither buffer escapes in a Snapshot. Alternate them to
                // avoid a fresh 10 MB allocation on every 505-grid pan.
                var next=labScratch?.Length==n*n?labScratch:new LabTerrainPoint[n*n];
                // Only the immutable native field runs in parallel. Terrain
                // edits, roads and active water remain on the controller.
                int workers=Math.Clamp(Environment.ProcessorCount-1,1,Math.Min(8,n));
                Parallel.For(0,workers,worker=>
                {
                    var row=new LabTerrainPoint[n];
                    for(int j=worker;j<n;j+=workers)
                    {
                        double z=area.South+j*step;
                        if(!overlap || rows[j]<0)
                        {
                            lab.SampleRow(area.West,z,step,step>18?step:0,row);
                            Array.Copy(row,0,next,j*n,n);
                            continue;
                        }
                        for(int i=0;i<n;i++)
                        {
                            int old=Previous(i,j);
                            next[j*n+i]=old>=0?labPoints[old]:RenderLabPoint(lab,area.West+i*step,z,step);
                        }
                    }
                });
                labScratch=labPoints;
                labPoints=next;
            }
            tileLab=lab;
            labSurface=lab==null?[]:new uint[4*n*n];
            // At regional zoom adjacent vertices share no source samples.
            // Avoid retaining a million one-use dictionary entries on Ultra.
            int sourceSide=Math.Min(n,2+(int)Math.Ceiling(s.span/TerrainMap.Spacing));
            var sampled=lab==null && step<2*TerrainMap.Spacing?new Dictionary<long,float>(sourceSide*sourceSide,TerrainMap.SampleKeys):null;
            for(int j=0;j<n;j++)
            for(int i=0;i<n;i++)
            {
                int at=j*n+i,old=Previous(i,j);
                var p=new MapPoint(area.West+i*step,area.South+j*step);
                if(lab!=null)WriteLabLayers(labSurface,at,p,labPoints[at]);
                if(old>=0){heights[at]=unrefined[old];continue;}
                heights[at]=lab==null?Map.Height(p,sampled):Map.LabHeight(p,labPoints[at].Ground);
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
                colors[at]=ColorAt(p,heights[at],slope,mode,labPoints?[at]);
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
                int at=j*n+i,old=lastWater==game.WaterRevision?Previous(i,j):-1;
                if(old>=0 && (lab==null || heights[at]==previousHeights[old]))
                {
                    water[at]=previousWater[old];
                    continue;
                }
                var p=new MapPoint(area.West+i*step,area.South+j*step);
                // A simulated page is authoritative even when it has dried
                // out. Elsewhere reuse the very same sample that cut the bed.
                if(lab!=null && !HasWaterPage(p))
                {
                    water[at]=NaturalLabWater(labPoints[at],heights[at]);
                    continue;
                }
                float level=TerrainSession.SurfaceAt(Map,game.Water.Surfaces,p,true);
                water[at]=float.IsFinite(level) && (lab==null || level>heights[at])?level:DryHorizon;
            }
            lastWater=game.WaterRevision;
        }
        tile=key;
        colorMode=mode;
        s.heights=heights;s.water=water;s.colors=colors;s.labSurface=labSurface;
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

    // Use the field that grew the canopy for the underlying ground too.
    // The same palette is used on the central tile and the horizon rings.
    int LabColor(MapPoint p,float height,double slope,in LabTerrainPoint point)
    {
        if(point.Water!=0 && height<=point.Stage)return point.Water==1?0xc6b58d:0x918466;
        bool cleared=Map.ForestCleared(p);
        double cover=cleared?0:point.Cover;
        int soil=Blend(0xbeaa73,0x829656,point.Moisture);
        soil=Blend(soil,0x729347,point.Fertility*.55);
        int stone=Blend(0xa6937d,0x777773,point.Moisture);
        soil=point.Biome switch
        {
            3=>Blend(soil,0x637946,.78),
            4=>Blend(soil,stone,.84),
            5=>Blend(soil,0xd0be91,.90),
            6=>Blend(soil,0x819847,.72),
            _=>soil
        };
        soil=Blend(soil,point.Biome==2?0x254e43:0x37643c,cover);
        if(cleared)soil=Blend(soil,0xa79063,.48);
        double grade=height==point.Ground?Math.Max(point.Slope,slope*.65):slope;
        soil=Blend(soil,stone,(grade-.29)*2.4);
        return Blend(soil,0xe2e9f1,(height-3502)/488);
    }

    int ColorAt(MapPoint p,float height,double slope,string mode,LabTerrainPoint? sample=null)
    {
        switch(mode)
        {
            case "fertility":
                float f=sample is {} site?(site.Water==0?site.Fertility*100:-1):Map.Fertility(p);
                return f<0?0x9b9684:Blend(0xb77442,0x358441,f*.01);
            case "slope":return Blend(0x71b27e,0xbc4239,slope*4);
            case "elevation":return height<0?0x367e98:height<500?Blend(0x348271,0xb6b868,height/500):Blend(0xb6b868,0xfaf6eb,(height-500)/1400);
            case "forest":return Blend(0xc6c689,0x155341,sample?.Cover??Map.Woodland(p.X,p.Z));
            case "water":return (sample?.Water??Map.WaterKind(p.X,p.Z))!=0?0x3377a6:0xb9bca3;
            case "county" or "government" or "city" or "rural" or "state" or "nation":
                return GovernmentColor(p,mode);
        }
        if(sample is {} point)return LabColor(p,height,slope,point);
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
        string policy="Automatic expansion";
        if(town.Proposal is {Length:>0} items)
            policy+=$" | Optional survey | {items.Length} parcels | {items.Sum(v=>v.Acres):N1} ac";
        string homes=$"{town.HouseholdCount}/{town.HouseholdTarget} households";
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
        if(road!=null)return $"Road {road.Road.id}  |  {road.Profile.Name}  |  {road.Length:N0} m  |  {road.GradePercent:F1}% grade"+
            TrafficDescription(road.Road.id);
        var town=Map.Towns.At(p);
        if(town!=null)return MunicipalReport(town);
        var survey=Map.Suitability.At(p.X,p.Z);
        var county=Map.Jurisdictions.CountyAt(p)?.Name??"Open land";
        var outlook=Map.Towns.EconomyAt(p);
        return $"{county} | {Map.GroundHeight(p):N1} m | {survey.Grade:F1}% slope | {survey.Fertility}/100 soil | "+
            $"Housing {survey.Housing} | Industry {survey.Industry} | Farming {survey.Agriculture} | Nearby jobs {outlook.Jobs} | Demand {outlook.Households} homes";
    }
}
