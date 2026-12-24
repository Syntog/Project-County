using System;
using System.Collections.Generic;
using UnityEngine;
using Block=ProjectCounty.Foundation.TownSimulation.Block;
using Shape=ProjectCounty.Foundation.BlockDisplay.Shape;
using Timer=System.Diagnostics.Stopwatch;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        static readonly string[] PlanningTitles={"Block Identification","Planned Properties","Land Utilization",
            "Property Access","Geometry Validation (Debug)","Phase Compliance","Replanning History"};
        static readonly string[] PlanIcons={"layers","fields","map","roads","inspect","phases","growth"};
        static readonly Color Good=new(.33f,1,.61f),Bad=new(1,.29f,.29f),Large=new(.35f,.74f,1),Gold=new(1,.83f,.31f);
        static readonly Color AccessLimited=new(1,.52f,.17f);
        static readonly Color[] PlanColors={new(.53f,.90f,.77f),Large,Gold,new(.74f,.9f,1),Bad,new(.86f,.72f,1),new(1,.69f,.42f)};
        static readonly Color[] Pastels={new(1,.74f,.78f),new(.6f,.86f,1),new(.92f,.83f,1),new(1,.91f,.63f),
            new(.69f,.98f,.81f),new(1,.78f,.61f),new(.7f,.75f,1),new(.84f,.97f,.66f)};
        static readonly (Color tint,string label)[][] Keys={
            new[]{(Pastels[2],"Pastel areas  \u00b7  enclosed blocks"),(Good,"Connected junction"),(Gold,"Road ends almost meet")},
            new[]{(Large,"Dashed  \u00b7  available planned lot"),(new Color(.94f,.98f,.98f),"Solid  \u00b7  existing property")},
            new[]{(Good,"Developed or farmed"),(Large,"Planned property"),(Gold,"Unallocated near a road"),
                (AccessLimited,"Narrow or no direct frontage"),(Bad,"Invalid lot or missing access")},
            new[]{(Good,"Existing access"),(Large,"Planned access"),(Bad,"Missing or interrupted access")},
            new[]{(Bad,"Overlap or invalid property"),(Gold,"Isolated or narrow remnant")},
            new[]{(Good,"Within local acreage range"),(Large,"Oversized"),(Bad,"Undersized"),(new Color(.68f,.79f,.8f),"Outside city limits")},
            new[]{(Large,"First plan"),(Gold,"Replanned in the last game minute"),(new Color(.53f,.90f,.77f),"Older revision")}
        };
        const float PropertyDetailRange=12000;
        const int PropertyLayers=(1<<1)|(1<<2)|(1<<3)|(1<<4)|(1<<5);
        int planningMask,legendIndex,displayCursor;
        bool legendExpanded=true;
        MapPoint? selectedBlockPoint;
        readonly Dictionary<Block,BlockDisplay> displays=new();
        readonly Dictionary<Block,(BlockDisplay display,MeshFilter filter)> utilizationMeshes=new();
        readonly List<Block> visiblePlanningBlocks=new();
        Block preparingBlock;
        BlockDisplay preparingDisplay;
        IEnumerator<byte> displaySteps;
        MapPoint planningFocus,utilizationOrigin;
        float planningRange=-1;
        GameObject utilizationRoot;
        Material utilizationMaterial;
        RoadBlocks shownNetwork;
        // Include existing roadside properties even when the street has no closed block.
        readonly Dictionary<TownSimulation.Claim,BlockDisplay.Lot> roadside=new();
        readonly Dictionary<(double,double),float> planHeights=new();
        FarmBounds roadsideArea;
        float roadsideRange;
        bool roadsidesDirty=true;
        int roadsideCursor;
        readonly List<TownSimulation.Claim> roadsideQueue=new();

        void WatchPlanning()
        {
            map.Changed+=_=>planHeights.Clear();
            map.Towns.ParcelSurfaceChanged+=bounds=>{
                if(roadsideArea.Overlaps(bounds))roadsidesDirty=true;
            };
            map.Reloaded+=()=>{selectedBlockPoint=null;roadside.Clear();roadsidesDirty=true;CancelBlockDisplay();ClearUtilizationMeshes();};
        }

        void UpdateRoadsides(long until)
        {
            if(!ShowPropertyDetails||(planningMask&PropertyLayers)==0)return;
            var center=roadsideArea.Center;
            double moveThreshold=Math.Max(300,range*.1);
            if(roadsidesDirty||Math.Abs(range-roadsideRange)>roadsideRange*.08f||
                Math.Abs(focus.X-center.X)>moveThreshold||Math.Abs(focus.Z-center.Z)>moveThreshold)
            {
                roadsideRange=range;roadsidesDirty=false;
                roadsideCursor=0;roadsideQueue.Clear();
                double reach=Math.Max(2700,range*1.5+moveThreshold);
                var box=roadsideArea=new FarmBounds(focus.X-reach,focus.Z-reach,focus.X+reach,focus.Z+reach);
                var nearbyBlocks=map.Towns.Blocks.FindAll(b=>b.Face.Box.Overlaps(box));
                var retained=new HashSet<TownSimulation.Claim>();
                foreach(var claim in map.Towns.ClaimsIn(box))
                {
                    if(claim.Boundary==null)continue;
                    bool enclosed=false;
                    foreach(var block in nearbyBlocks)
                        if(block.Face.Contains(claim.Home.Point)){enclosed=true;break;}
                    if(enclosed)continue;
                    if(roadside.ContainsKey(claim))retained.Add(claim);
                    else roadsideQueue.Add(claim);
                }
                if(retained.Count!=roadside.Count)
                    foreach(var claim in new List<TownSimulation.Claim>(roadside.Keys))
                        if(!retained.Contains(claim))roadside.Remove(claim);
            }
            while(roadsideCursor<roadsideQueue.Count&&Timer.GetTimestamp()<until)
            {
                var claim=roadsideQueue[roadsideCursor++];
                var lot=new BlockDisplay.Lot(map,claim);
                foreach(var neighbor in map.Towns.ClaimsIn(claim.Bounds))
                    if(neighbor!=claim&&FarmPlotGeometry.Overlaps(neighbor.Shape,claim.Shape)){lot.PropertyOverlap=true;break;}
                roadside.Add(claim,lot);
            }
        }
        bool PlanningOn(int index)=>(planningMask&(1<<index))!=0;
        void TogglePlanning(int index)
        {
            planningMask^=1<<index;
            if(PlanningOn(index))legendIndex=index;
            else if(planningMask==0){selectedBlockPoint=null;CancelBlockDisplay();}
            else if(!PlanningOn(legendIndex))NextLegend();
        }
        void NextLegend()
        {
            if(planningMask==0)return;
            do legendIndex=(legendIndex+1)%PlanningTitles.Length;while(!PlanningOn(legendIndex));
        }

        void DrawPlanLegend(float x,float y)
        {
            Fill(new Rect(x+15,y,282,1),Line);
            if(planningMask==0)
            {
                Text(new Rect(x+18,y+3,280,31),"Enable a view, then click a block in Explore.",13,Muted);
                return;
            }
            var expand=new Rect(x+11,y+4,226,30);
            if(Hit(expand))legendExpanded=!legendExpanded;
            Glyph(new Rect(x+18,y+12,14,14),legendExpanded?"arrowUp":"arrowDown",Accent);
            Text(new Rect(x+39,y+4,199,30),PlanningTitles[legendIndex],13,Accent,bold:true);
            if((planningMask&(planningMask-1))!=0)
            {
                var next=new Rect(x+242,y+4,57,30);
                if(Hit(next))NextLegend();
                Text(next,"Next",13,Paper,TextAnchor.MiddleCenter,true);
            }
            if(!legendExpanded)return;
            y+=35;
            foreach(var key in Keys[legendIndex])
            {
                Fill(new Rect(x+19,y+5,11,11),key.tint,3);
                Text(new Rect(x+40,y,255,20),key.label,13,Paper);
                y+=20;
            }
            var sim=map.Towns;
            Text(new Rect(x+19,y+3,284,21),sim.CurrentBlocks?
                $"{sim.Blocks.Count} blocks  \u00b7  {sim.Network.Gaps.Count} near misses  \u00b7  Click to inspect":"Checking road connections...",12,Muted);
        }

        Block BlockAt(MapPoint p)
        {
            if(!map.Towns.CurrentBlocks)return null;
            foreach(var b in map.Towns.Blocks)if(b.Face.Contains(p))return b;
            return null;
        }
        Block SelectedBlock=>selectedBlockPoint is MapPoint p?BlockAt(p):null;
        bool ShowBlockDetails=>planningMask!=0&&SelectedBlock!=null;
        void DrawBlockDetails()
        {
            var b=SelectedBlock;
            Frame(areaPanel);
            float x=areaPanel.x+15,y=areaPanel.y+9;
            var close=new Rect(x+239,y,36,30);
            if(IconButton(close,"close","Close block details"))selectedBlockPoint=null;
            Text(new Rect(x,y,142,29),$"Block {b.Face.Key:X8}",15,Accent,bold:true);
            Text(new Rect(x+142,y,94,29),$"{b.Face.Area:N2} ac",14,Paper,TextAnchor.MiddleRight);
            y+=33;
            if(BlockDisplay.OutlineOnly(b.Face))
            {
                Row("Regional block  ·  Outline only");
                Row("Property details cover blocks up to");
                Row("5 km wide and 5 km deep.");
                return;
            }
            if(!displays.TryGetValue(b,out var view)||view.Revision!=b.Revision){Row("Surveying properties...");return;}
            if(!b.Ready)
            {
                Row("Surveying available land…");
                Row($"{view.Built} built  ·  {view.Used:N2} ac in use");
                return;
            }
            double total=b.Face.Area;
            double allocated=Math.Min(total,view.Used+view.Reserved);
            Text(new Rect(x,y,192,21),"Net land allocated",14,Paper,bold:true);
            Text(new Rect(x+190,y,80,21),$"{100*allocated/total:0.##}%",15,Accent,TextAnchor.MiddleRight,true);
            y+=24;
            float right=x;
            Bar(view.Used,Good);Bar(allocated,Large);Bar(allocated+view.Available,Gold);Bar(total,AccessLimited);
            y+=16;
            Stat(x,"Used",view.Used,Good);Stat(x+140,"Planned",view.Reserved,Large);
            y+=21;
            Stat(x,"Free",view.Available,Gold);Stat(x+140,"Limited",view.Blocked,AccessLimited);
            y+=26;
            Fill(new Rect(x,y-3,270,1),Line);
            string average=b.Lots.Count>0?$"  ·  {view.Reserved/b.Lots.Count:N2} ac avg":"";
            Row($"{view.Built} built  ·  {b.Lots.Count} planned{average}");
            Row($"{view.Issues} invalid  ·  {view.Missing} no access  ·  {view.OutsideTarget} off target",
                view.Issues+view.Missing>0?Bad:Muted);
            if(PlanningOn(6))
                foreach(var item in b.History)
                {
                    if(y+21>areaPanel.yMax)break;
                    Row($"{item.time:F0} s    {item.reason}");
                }
            else if(selectedBlockPoint is MapPoint point)
            {
                var city=map.Jurisdictions.CityAt(point);
                if(city!=null)
                {
                    var target=TownSimulation.AcreRange(city.SettlementPhase(point));
                    Row($"Local target    {target.x:F2} - {target.y:F2} ac");
                }
                foreach(var lot in view.Lots)if(FarmPlotGeometry.Contains(lot.Plot.Rings,point))
                {Row($"{(lot.Proposed?"Planned":"Existing")} property    {lot.Area:F2} ac");break;}
            }
            void Bar(double acres,Color color)
            {
                float end=x+Mathf.Round(270*(float)Math.Min(1,acres/total));
                if(end>right)Fill(new Rect(right,y,end-right,8),color);
                right=end;
            }
            void Stat(float left,string label,double acres,Color color)
            {
                Fill(new Rect(left,y+6,8,8),color,2);
                Text(new Rect(left+13,y,50,20),label,12,Muted);
                Text(new Rect(left+59,y,71,20),$"{acres:N2} ac",12,Paper,TextAnchor.MiddleRight,true);
            }
            void Row(string label,Color? color=null){Text(new Rect(x,y,274,20),label,13,color??Paper);y+=21;}
        }

        bool VisibleBlock(Block b)
        {
            var box=b.Face.Box;
            double reach=range*3.5;
            return box.Left<focus.X+reach&&box.Right>focus.X-reach&&box.Bottom<focus.Z+reach&&box.Top>focus.Z-reach;
        }

        void UpdatePlanning()
        {
            var sim=map.Towns;
            double budget=Time.unscaledDeltaTime<.018f?3:Time.unscaledDeltaTime<.028f?2:1;
            long until=Timer.GetTimestamp()+(long)(Timer.Frequency*budget/1000);
            while(!sim.StepNetwork())if(Timer.GetTimestamp()>=until)return;
            if(shownNetwork!=sim.Network)
            {
                CancelBlockDisplay();
                ClearUtilizationMeshes();
                displays.Clear();shownNetwork=sim.Network;displayCursor=0;
                roadside.Clear();roadsidesDirty=true;planHeights.Clear();
                planningRange=-1;
            }
            UpdateRoadsides(Math.Min(until,Timer.GetTimestamp()+Timer.Frequency/4000));
            if(planningRange<0||Math.Abs(range-planningRange)>planningRange*.08f||
                Math.Abs(focus.X-planningFocus.X)>range*.12f||Math.Abs(focus.Z-planningFocus.Z)>range*.12f)
            {
                planningFocus=focus;planningRange=range;displayCursor=0;
                visiblePlanningBlocks.Clear();
                foreach(var block in sim.Blocks)if(VisibleBlock(block))visiblePlanningBlocks.Add(block);
                visiblePlanningBlocks.Sort((a,b)=>BlockDistance(a).CompareTo(BlockDistance(b)));
                foreach(var block in new List<Block>(utilizationMeshes.Keys))
                    if(BlockDistance(block)>range*range*64)RemoveUtilizationMesh(block);
            }
            int count=visiblePlanningBlocks.Count;
            // Progress the inspected block first, leaving time for the rest of
            // the visible map and for incremental display/mesh preparation.
            var selected=SelectedBlock;
            if(selected!=null&&!selected.Ready&&VisibleBlock(selected))
            {
                long priorityUntil=Timer.GetTimestamp()+Math.Max(0,(until-Timer.GetTimestamp())/3);
                while(Timer.GetTimestamp()<priorityUntil&&!sim.StepPlan(selected,session.WaterCover)){}
            }
            int checkedBlocks=0;
            while(Timer.GetTimestamp()<until)
            {
                if(displaySteps!=null)
                {
                    if(VisibleBlock(preparingBlock)&&preparingDisplay.Revision==preparingBlock.Revision&&displaySteps.MoveNext())continue;
                    CancelBlockDisplay();
                }
                if(checkedBlocks++>=count)break;
                var b=visiblePlanningBlocks[displayCursor];
                displayCursor=(displayCursor+1)%count;
                if(!VisibleBlock(b))continue;
                if(utilizationMeshes.TryGetValue(b,out var old)&&old.display.Revision!=b.Revision)RemoveUtilizationMesh(b);
                // Show the built properties while their block's growth survey is still running.
                if(!sim.StepPlan(b,session.WaterCover))
                {
                    // Large surveys take many steps. Continue round-robin within
                    // this frame's budget until a full pass finds nothing pending.
                    checkedBlocks=0;
                    if(!UseUtilizationMeshes)continue;
                }
                bool surveyed=displays.TryGetValue(b,out var d)&&d.Revision==b.Revision;
                if(surveyed&&(!UseUtilizationMeshes||
                    utilizationMeshes.TryGetValue(b,out var mesh)&&mesh.display==d))continue;
                preparingBlock=b;
                preparingDisplay=surveyed?d:new BlockDisplay(b);
                displaySteps=PrepareDisplay(b,preparingDisplay,surveyed).GetEnumerator();
            }
        }

        double BlockDistance(Block block)
        {
            var box=block.Face.Box;
            double x=focus.X-Math.Clamp(focus.X,box.Left,box.Right);
            double z=focus.Z-Math.Clamp(focus.Z,box.Bottom,box.Top);
            return x*x+z*z;
        }

        IEnumerable<byte> PrepareDisplay(Block block,BlockDisplay display,bool surveyed)
        {
            if(!surveyed)
            {
                foreach(byte step in display.Build(map,block))yield return step;
                displays[block]=display;
            }
            if(UseUtilizationMeshes)
                foreach(byte step in PrepareUtilizationMesh(block,display))yield return step;
        }

        // The screen-space renderer still handles combinations that must blend
        // block identification or history below land utilization in GUI order.
        bool UseUtilizationMeshes=>PlanningOn(2)&&!PlanningOn(0)&&!PlanningOn(6)&&ShowPropertyDetails;
        bool ShowPropertyDetails=>range<PropertyDetailRange;

        static Color UtilizationColor(BlockDisplay.Lot lot)=>
            lot.Invalid||!lot.Access?Bad:lot.Proposed?Large:Good;

        IEnumerable<byte> PrepareUtilizationMesh(Block block,BlockDisplay display)
        {
            var center=block.Face.Box.Center;
            var points=new List<Vector3>();
            var colors=new List<Color32>();
            var indices=new List<int>();
            foreach(byte step in Add(display.Free,Gold,.52f))yield return step;
            foreach(byte step in Add(display.Farmed,Good,.55f))yield return step;
            foreach(var gap in display.Isolated)
                foreach(byte step in Add(gap,AccessLimited,.58f))yield return step;
            foreach(var lot in display.Lots)
                foreach(byte step in Add(lot.Plot,UtilizationColor(lot),.58f))yield return step;

            RemoveUtilizationMesh(block);
            if(points.Count==0)
            {
                utilizationMeshes.Add(block,(display,null));
                yield break;
            }
            if(!utilizationRoot)
            {
                utilizationRoot=new GameObject("Land utilization");
                utilizationRoot.transform.SetParent(transform,false);
                utilizationMaterial=new Material(Resources.Load<Shader>("CountyGuide"));
                utilizationMaterial.SetInt("_DepthTest",(int)UnityEngine.Rendering.CompareFunction.Always);
            }
            var item=new GameObject("Block utilization",typeof(MeshFilter),typeof(MeshRenderer));
            item.layer=WorkshopCapture.OverlayLayer;
            item.transform.SetParent(utilizationRoot.transform,false);
            item.transform.localPosition=center.RelativeTo(origin);
            var mesh=new Mesh{name="Land utilization fill",indexFormat=points.Count>65535?
                UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16};
            mesh.SetVertices(points);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices,0);
            mesh.UploadMeshData(true);
            var filter=item.GetComponent<MeshFilter>();
            filter.sharedMesh=mesh;
            var renderer=item.GetComponent<MeshRenderer>();
            renderer.sharedMaterial=utilizationMaterial;
            renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            utilizationMeshes.Add(block,(display,filter));

            IEnumerable<byte> Add(Shape shape,Color color,float opacity)
            {
                if(shape==null)yield break;
                color.a=opacity;
                Color32 tint=color;
                var v=shape.Fill;
                for(int i=0;i<v.Count;i+=4)
                {
                    if((points.Count&255)==0)yield return 0;
                    int first=points.Count;
                    for(int j=0;j<4;j++)
                    {
                        var point=v[i+j];
                        points.Add(point.RelativeTo(center,PlanningHeight(point)));
                        colors.Add(tint);
                    }
                    indices.Add(first);indices.Add(first+1);indices.Add(first+2);
                    if(v[i+2].X!=v[i+3].X||v[i+2].Z!=v[i+3].Z)
                    {indices.Add(first);indices.Add(first+2);indices.Add(first+3);}
                }
            }
        }

        void UpdateUtilizationMeshes()
        {
            if(!utilizationRoot)return;
            bool visible=!labOpen&&UseUtilizationMeshes&&map.Towns.CurrentBlocks&&shownNetwork==map.Towns.Network;
            if(utilizationRoot.activeSelf!=visible)utilizationRoot.SetActive(visible);
            if(!visible||(utilizationOrigin.X==origin.X&&utilizationOrigin.Z==origin.Z))return;
            utilizationOrigin=origin;
            foreach(var (block,mesh) in utilizationMeshes)
                if(mesh.filter)mesh.filter.transform.localPosition=block.Face.Box.Center.RelativeTo(origin);
        }

        void RemoveUtilizationMesh(Block block)
        {
            if(!utilizationMeshes.Remove(block,out var mesh)||!mesh.filter)return;
            mesh.filter.gameObject.SetActive(false);
            Destroy(mesh.filter.sharedMesh);
            Destroy(mesh.filter.gameObject);
        }

        void ClearUtilizationMeshes()
        {
            foreach(var block in new List<Block>(utilizationMeshes.Keys))RemoveUtilizationMesh(block);
        }

        void CancelBlockDisplay()
        {
            displaySteps?.Dispose();
            displaySteps=null;
            preparingBlock=null;
            preparingDisplay=null;
        }

        void DrawPlanning(bool annexation=false,bool growth=false)
        {
            var sim=map.Towns;
            if(!annexation&&!growth&&!sim.CurrentBlocks)return;
            bool detail=ShowPropertyDetails,meshUtilization=UseUtilizationMeshes;
            bool drawBlocks=!meshUtilization||planningMask!=(1<<2)||selectedBlockPoint.HasValue;
            if(!labOpen&&!annexation&&!growth&&!drawBlocks&&roadside.Count==0)return;
            GL.Begin(GL.QUADS);
            try
            {
                if(labOpen){DrawLabPlan(Project,Paint,DrawRings);return;}
                if(growth){DrawGrowthOverlay(Project,Paint,DrawRings);return;}
                if(annexation)
                {
                    if(DrawingExpansion){DrawExpansionOverlay(Project,Paint,DrawRings);return;}
                    for(int i=0;i<annexShapes.Length;i++)
                    {
                        bool included=(annexMask&(1<<i))!=0;
                        var shape=annexShapes[i];
                        if(included)Paint(shape,Accent,.38f);
                        Outline(shape,included?Accent:Paper,!included,included?3:2);
                    }
                    return;
                }
                var selected=SelectedBlock;
                if(drawBlocks)foreach(var b in visiblePlanningBlocks)
                {
                    if(!VisibleBlock(b)||!displays.TryGetValue(b,out var d)||d.Revision!=b.Revision)continue;
                    var pastel=Pastels[b.Face.Tint];
                    if(PlanningOn(0))Paint(d.Land,pastel,.46f);
                    if(PlanningOn(6))Paint(d.Land,b.History.Count<2?Large:sim.PlanTime-b.History[0].time<60?Gold:Mint,.44f);
                    if(PlanningOn(2)&&!meshUtilization)
                    {
                        Paint(d.Free,Gold,.52f);Paint(d.Farmed,Good,.55f);
                        foreach(var gap in d.Isolated)Paint(gap,AccessLimited,.58f);
                    }
                    if(detail&&PlanningOn(4))foreach(var gap in d.Isolated)Outline(gap,Gold,false,2);
                    int drawLayers=meshUtilization?PropertyLayers&~(1<<2):PropertyLayers;
                    if(detail&&(planningMask&drawLayers)!=0)foreach(var lot in d.Lots)DrawLot(lot,!meshUtilization);
                    if(PlanningOn(0)||b==selected)Outline(d.Land,b==selected?Paper:pastel,false,b==selected?3:1.5f);
                }
                if(detail&&(planningMask&PropertyLayers)!=0)
                    foreach(var lot in roadside.Values)DrawLot(lot,true);
                if(PlanningOn(0)&&detail)
                {
                    foreach(var p in sim.Network.Nodes)
                        if(Math.Abs(p.X-focus.X)<range*3.5&&Math.Abs(p.Z-focus.Z)<range*3.5)Dot(Project(p),Good,3);
                    foreach(var gap in sim.Network.Gaps)
                    {
                        var a=Project(gap.from);var b=Project(gap.to);
                        Stroke(a,b,Gold,3);Dot(a,Gold,5);
                    }
                }
            }
            finally{GL.End();}

            void DrawLot(BlockDisplay.Lot lot,bool paintUtilization)
            {
                var center=Project(lot.Home.Point);
                // A second home or the entrance strip can remain in view when the first house is off screen.
                if(lot.Rural==null&&(center.z<=0||center.x< -400||center.y< -400||center.x>Screen.width+400||center.y>Screen.height+400))return;
                if(paintUtilization&&PlanningOn(2))Paint(lot.Plot,UtilizationColor(lot),.58f);
                if(PlanningOn(5))Paint(lot.Plot,lot.Compliance switch{-1=>Bad,0=>Good,1=>Large,_=>Muted},.66f);
                if(PlanningOn(1))Outline(lot.Plot,lot.Proposed?Large:Paper,lot.Proposed,1.7f);
                if(PlanningOn(3)&&lot.Rural!=null)
                {
                    for(int i=0;i<lot.Rural.lanes.Length;i++)
                    {
                        var points=lot.Rural.lanes[i].points;
                        var c=lot.Connected(i)?Good:Bad;
                        var previous=Project(points[0].Point);
                        for(int j=1;j<points.Length;j++)
                        {
                            var next=Project(points[j].Point);
                            Stroke(previous,next,c,2.5f);
                            previous=next;
                        }
                        Dot(previous,c,3.5f);
                    }
                }
                else if(PlanningOn(3))
                {
                    var p=center;
                    var c=!lot.Access?Bad:lot.Proposed?Large:Good;
                    if(lot.Home.parcel?.roadId>0)Stroke(p,Project(lot.Home.parcel.Access),c,2.5f);
                    Dot(p,c,3.5f);
                }
                if(PlanningOn(4)&&lot.Invalid){Paint(lot.Plot,Bad,.63f);Outline(lot.Plot,Bad,false,3);}
            }

            Vector3 Project(MapPoint p)=>cameraView.WorldToScreenPoint(p.RelativeTo(origin,PlanningHeight(p)));
            void Paint(Shape shape,Color c,float opacity)
            {
                if(shape==null)return;
                c.a=opacity;GL.Color(c);
                var v=shape.Fill;
                for(int i=0;i<v.Count;i+=4)Quad(Project(v[i]),Project(v[i+1]),Project(v[i+2]),Project(v[i+3]));
            }
            void Outline(Shape shape,Color c,bool dash,float width)=>DrawRings(shape.Rings,c,dash,width);
            void DrawRings(Clipper2Lib.Paths64 rings,Color c,bool dash,float width)
            {
                foreach(var ring in rings)
                {
                    Vector3 previous=default;
                    for(int i=-1;i<ring.Count;i++)
                    {
                        var point=ring[i<0?ring.Count-1:i];
                        var next=Project(new MapPoint(point.X/FarmPlotGeometry.Units,point.Y/FarmPlotGeometry.Units));
                        if(i>=0)Stroke(previous,next,c,width,dash);
                        previous=next;
                    }
                }
            }
        }

        float PlanningHeight(MapPoint p)
        {
            var key=(p.X,p.Z);
            if(planHeights.TryGetValue(key,out float height))return height;
            if(planHeights.Count>150000)planHeights.Clear();
            return planHeights[key]=map.Height(p);
        }

        // Shared screen-space primitives for the map overlays. Call inside GL.QUADS.
        static void Dot(Vector3 p,Color c,float radius)
        {
            GL.Color(c);
            var x=Vector3.right*radius;var y=Vector3.up*radius;
            Quad(p-x,p+y,p+x,p-y);
        }
        static void Stroke(Vector3 a,Vector3 b,Color c,float width,bool dash=false)
        {
            if(a.z<=0||b.z<=0)return;
            var dir=b-a;dir.z=0;
            float length=dir.magnitude;
            if(length<.1f)return;
            var offset=new Vector3(-dir.y,dir.x,0)*(width*.5f/length);
            GL.Color(c);
            if(!dash){Quad(a-offset,a+offset,b+offset,b-offset);return;}
            for(int i=0;i<Math.Min(length,12000);i+=11)
            {
                var p=a+dir*(i/length);var q=a+dir*Mathf.Min(1,(i+6)/length);
                Quad(p-offset,p+offset,q+offset,q-offset);
            }
        }
        static void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d)
        {
            if(a.z<=0||b.z<=0||c.z<=0||d.z<=0)return;
            GL.Vertex3(a.x,a.y,0);GL.Vertex3(b.x,b.y,0);GL.Vertex3(c.x,c.y,0);GL.Vertex3(d.x,d.y,0);
        }
    }
}
