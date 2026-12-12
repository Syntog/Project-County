using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        static readonly string[] TabNames={"Terrain","Roads","Water","Cities","Farms"};
        static readonly string[] TabIcons={"terrain","roads","water","cities","farms"};
        static readonly string[] BrushIcons={"raise","lower","smooth","flatten"};
        static readonly string[] ModeNames={"Straight","Curved","Parallel","Remove"};
        static readonly string[] ModeIcons={"straight","curved","parallel","remove"};
        static readonly RoadType[] RoadOrder={RoadType.NarrowLane,RoadType.LocalStreet,RoadType.Collector,
            RoadType.Arterial,RoadType.RegionalHighway,RoadType.RuralGravel,RoadType.Interstate};
        int activeTab;
        bool collapsed;

        void ChooseTab(int index)
        {
            FinishStroke();
            ResetRoadPlacement();
            if(Event.current!=null)GUI.FocusControl(null);
            activeTab=index;
            collapsed=editing=picking=editingHeightText=false;
            roadTool=index==1;
            waterTool=index==2;
            cityTool=false;
            if(roadMode==RoadMode.Remove)roadMode=RoadMode.Straight;
            session.RecordDebugAction("Tool selected: "+CaptureTool());
        }

        void ChooseBrush(BrushMode mode)
        {
            ChooseTab(0);
            editing=true;
            brushMode=mode;
            session.RecordDebugAction("Brush: "+mode);
        }

        void DrawTools()
        {
            Frame(toolbar);
            float x=toolbar.x+12,y=toolbar.y;
            for(int i=0;i<TabNames.Length;i++)
            {
                var tab=new Rect(x+131*i,y+2,131,52);
                if(Hit(tab))
                {
                    if(activeTab==i)collapsed=!collapsed;
                    else ChooseTab(i);
                }
                bool active=activeTab==i;
                var color=active?Mint:Muted;
                if(active)Fill(new Rect(tab.x+16,y,99,3),Mint,2);
                float left=tab.x+(i==0?23:28);
                Glyph(new Rect(left,y+17,22,22),TabIcons[i],color);
                Text(new Rect(left+31,y,76,56),TabNames[i],16,color,bold:true);
            }
            if(IconButton(new Rect(toolbar.xMax-45,y+11,33,34),collapsed?"arrowUp":"arrowDown",
                collapsed?"Expand tools":"Collapse tools"))collapsed=!collapsed;
            if(!collapsed)
            {
                switch(activeTab)
                {
                    case 0:TerrainTools();break;
                    case 1:RoadTools();break;
                    case 2:WaterTools();break;
                    case 3:CityTools();break;
                    case 4:FarmTools();break;
                }
            }
            if(inspector.height<=0)return;
            Frame(inspector);
            float ix=inspector.x+15,iy=inspector.y+10,iw=inspector.width-30;
            if(roadTool)RoadSettings(ix,iy,iw);
            else if(editing)BrushSettings(ix,iy,iw);
            else if(waterTool)WaterSettings(ix,iy,iw);
            else if(activeTab==3)DrawTownInspector(ix,iy,iw);
        }

        Rect Cell(int index,int count)
        {
            float step=(toolbar.width-17)/count;
            return new Rect(toolbar.x+12+index*step,toolbar.y+56,step-7,94);
        }

        bool Tile(Rect r,string icon,string name,bool active=false,string tip=null)
        {
            Fill(r,active?Mint:Line,10);
            Fill(new Rect(r.x+1.5f,r.y+1.5f,r.width-3,r.height-3),
                active?new Color(.15f,.30f,.3f):new Color(.13f,.21f,.23f),9);
            bool click=Hit(r,tip);
            bool tight=r.width<100;
            Glyph(new Rect(r.center.x-36,r.y+(tight?3:8),72,52),icon,Color.white);
            Text(new Rect(r.x+2,r.y+(tight?54:59),r.width-4,tight?36:29),name,tight?13:14,
                active?Mint:Paper,TextAnchor.MiddleCenter,true);
            return click;
        }

        void TerrainTools()
        {
            if(Tile(Cell(0,6),"explore","Explore",!editing,
                "Right drag to orbit  ·  Middle drag or WASD to pan  ·  Scroll to zoom"))ChooseTab(0);
            for(int i=0;i<BrushIcons.Length;i++)
            {
                var mode=(BrushMode)i;
                if(Tile(Cell(i+1,6),BrushIcons[i],mode.ToString(),editing&&brushMode==mode))ChooseBrush(mode);
            }
            var box=Cell(5,6);
            bool enabled=GUI.enabled;
            for(int i=0;i<2;i++)
            {
                GUI.enabled=enabled&&!session.IsGuest&&(i==0?map.CanUndo:map.CanRedo);
                var r=new Rect(box.x,box.y+50*i,box.width,44);
                Fill(r,Hover,8);
                if(Hit(r,i==0?"Undo terrain stroke  ·  Ctrl+Z":"Redo terrain stroke  ·  Ctrl+Y"))History(i==1);
                Glyph(new Rect(r.x+19,r.y+13,18,18),i==0?"undo":"redo",Muted);
                Text(new Rect(r.x+45,r.y,60,r.height),i==0?"Undo":"Redo",14,Paper,bold:true);
            }
            GUI.enabled=enabled;
        }

        void RoadTools()
        {
            for(int i=0;i<RoadOrder.Length;i++)
            {
                var type=RoadOrder[i];
                var profile=RoadProfile.For(type);
                string name=type==RoadType.RegionalHighway?"Regional\nHighway":profile.Name;
                if(!Tile(Cell(i,7),"road"+i,name,roadMode!=RoadMode.Remove&&roadType==type))continue;
                if(roadMode==RoadMode.Remove)roadMode=RoadMode.Straight;
                roadType=type;
                if(roadMode==RoadMode.Parallel)HideRoadPreview();
                else ResetRoadPlacement();
            }
            for(int i=0;i<ModeNames.Length;i++)
            {
                var r=new Rect(toolbar.x+12+i*175,toolbar.y+159,168,38);
                bool on=(int)roadMode==i;
                Fill(r,on?Mint:Hover,8);
                if(Hit(r)){roadMode=(RoadMode)i;ResetRoadPlacement();}
                Glyph(new Rect(r.x+30,r.y+9,20,20),ModeIcons[i],on?Ink:Paper);
                Text(new Rect(r.x+60,r.y,90,38),ModeNames[i],14,on?Ink:Paper,bold:true);
            }
        }

        void WaterTools()
        {
            if(Tile(Cell(0,4),"explore","Explore",!waterTool))
            {FinishStroke();waterTool=false;}
            if(Tile(Cell(1,4),"source","Add water",waterTool))ChooseTab(2);
            if(Tile(Cell(2,4),"lake","Test boat wake"))
            {waterTool=false;ShowWake();}
            if(Tile(Cell(3,4),"channel","Contour lines",contours))ToggleLayer(4);
        }

        void CityTools()
        {
            if(Tile(Cell(0,4),"inspect","City directory",!cityTool))cityTool=false;
            if(Tile(Cell(1,4),"place","Place city",cityTool))cityTool=true;
            if(Tile(Cell(2,4),"limits","Boundaries",boundaries.Visible))ToggleLayer(0);
            if(Tile(Cell(3,4),"growth","City phases",cityPhases.enabled))ToggleLayer(3);
        }

        void FarmTools()
        {
            if(Tile(Cell(0,4),"barn","Inspect farms",!farmOverlay,"Hover over a farmhouse or parcel to inspect it."))
                farmOverlay=false;
            if(Tile(Cell(1,4),"fields","Farm parcels",farmOverlay))ToggleLayer(2);
            var r=Cell(2,4);
            bool enabled=GUI.enabled;
            GUI.enabled=enabled&&!session.IsGuest;
            bool automatic=session.AutomaticFarmsEnabled;
            if(Tile(r,"auto","Automatic farms",automatic,"Allow farm growth outside city limits"))
                session.SetAutomaticFarms(!automatic);
            Switch(new Rect(r.xMax-42,r.y+6,36,21),automatic);
            GUI.enabled=enabled;
            r=Cell(3,4);
            double acres=0;
            foreach(var farm in map.Farms.Farms.Values)acres+=farm.Acres;
            Text(new Rect(r.x,r.y+15,r.width,32),$"{map.Farms.Farms.Count:N0} farms",18,Paper,TextAnchor.MiddleCenter,true);
            Text(new Rect(r.x,r.y+48,r.width,24),$"{acres:N0} acres",15,Mint,TextAnchor.MiddleCenter);
        }

        void RoadSettings(float x,float y,float width)
        {
            var selected=RoadProfile.For(roadType);
            Text(new Rect(x,y,width,22),roadMode==RoadMode.Remove?"REMOVE ROAD":selected.Name.ToUpperInvariant(),13,Mint,bold:true);
            string dimensions=$"{selected.HalfWidth*2:F1} m wide  ·  {selected.HalfWidth*2/.3048f:F0} ft";
            if(roadPreviewVisible&&roadPreview.Path!=null)dimensions+=$"  ·  {roadPreview.Path.Length:N0} m long";
            Text(new Rect(x,y+24,width,24),roadMode==RoadMode.Remove?"Click a segment to remove it":dimensions,14,Paper);
            if(roadMode==RoadMode.Remove)
            {
                Text(new Rect(x,y+52,width,22),"Terrain grading will be released",13,Muted);
                return;
            }
            for(int i=0;i<BuildModes.Length;i++)
            {
                var mode=BuildModes[i];
                var r=new Rect(x+i*68,y+53,65,31);
                bool on=mode==roadStructure;
                Fill(r,on?Mint:Well,6);
                if(Hit(r)){roadStructure=mode;HideRoadPreview();}
                Text(r,mode.ToString(),14,on?Ink:Paper,TextAnchor.MiddleCenter,on);
            }
            if(roadStructure is RoadStructure.Bridge or RoadStructure.Tunnel)
            {
                bool up=roadStructure==RoadStructure.Bridge;
                float value=up?bridgeRise:tunnelDepth;
                var minus=new Rect(x,y+92,34,29);var plus=new Rect(x+width-34,y+92,34,29);
                if(IconButton(minus,"minus","Reduce offset"))AdjustElevation(up?-1:1);
                if(IconButton(plus,"plus","Increase offset"))AdjustElevation(up?1:-1);
                Text(new Rect(x+36,y+92,width-72,29),$"{(up?"Deck rise":"Bore depth")}   {value:0} m",15,up?DeckTint:BoreTint,TextAnchor.MiddleCenter,true);
                Text(new Rect(x,y+124,width,20),"PgUp / PgDn   3 m     Shift   1 m",13,Muted,TextAnchor.MiddleCenter);
            }
            else
            {
                Text(new Rect(x,y+92,width,23),roadStructure==RoadStructure.Auto?"Cross water and steep terrain":"Grade the land along the road",14,Paper);
                Text(new Rect(x,y+116,width,21),"PgUp / PgDn for manual elevation",13,Muted);
            }
            var design=roadPreviewVisible?roadPreview.Path:null;
            string label=design==null?"Start and end on dry ground":
                $"{design.Road.structure}    {design.Length:N0} m    Peak grade {design.GradePercent:F1}%";
            Text(new Rect(x,y+145,width,22),label,13,Mint,bold:true);
            if(roadMode!=RoadMode.Parallel)return;
            var guide=map.Roads.Roads.TryGetValue(parallelRoad,out var source)?source.Profile:selected;
            float minimum=RoadNetwork.ParallelMinimum(guide,selected);
            float current=Mathf.Max(minimum,roadSpacing);
            Text(new Rect(x,y+174,width,24),$"Centerline spacing   {current:0} m",14,Paper);
            float spacing=Mathf.Round(GUI.HorizontalSlider(new Rect(x,y+208,width,17),current,minimum,RoadNetwork.MaximumSpacing));
            if(spacing!=current){roadSpacing=spacing;HideRoadPreview();}
        }

        static readonly RoadStructure[] BuildModes={RoadStructure.Auto,RoadStructure.Surface,RoadStructure.Bridge,RoadStructure.Tunnel};
        static readonly Color DeckTint=new(.22f,.89f,1),BoreTint=new(.79f,.59f,1);
        void AdjustElevation(int delta)
        {
            if(roadStructure==RoadStructure.Bridge)bridgeRise=Mathf.Clamp(bridgeRise+delta,3,RoadNetwork.MaxLift);
            else if(roadStructure==RoadStructure.Tunnel)tunnelDepth=Mathf.Clamp(tunnelDepth-delta,8,RoadNetwork.MaxLift);
            else roadStructure=delta>0?RoadStructure.Bridge:RoadStructure.Tunnel;
            HideRoadPreview();
        }

        void BrushSettings(float x,float y,float width)
        {
            Text(new Rect(x,y,width,22),brushMode.ToString().ToUpperInvariant()+"  ·  TERRAIN BRUSH",13,Mint,bold:true);
            Text(new Rect(x,y+26,width,22),$"Radius   {radius:0} m",15,Paper);
            radius=GUI.HorizontalSlider(new Rect(x,y+53,width,16),radius,24,1600);
            Text(new Rect(x,y+72,width,22),$"Strength   {Mathf.RoundToInt(strength*100)}%",15,Paper);
            strength=GUI.HorizontalSlider(new Rect(x,y+99,width,16),strength,.05f,1);
            if(brushMode==BrushMode.Flatten)
            {
                Text(new Rect(x,y+119,100,26),"Target (m)",14,Paper);
                GUI.SetNextControlName("height");
                string value=GUI.TextField(new Rect(x+88,y+119,83,26),targetText,10,field);
                if(value!=targetText)
                {
                    targetText=value;
                    if(float.TryParse(value,out float entered)&&float.IsFinite(entered))
                        targetHeight=Mathf.Clamp(entered,TerrainMap.MinHeight,TerrainMap.MaxHeight);
                }
                if(GUI.Button(new Rect(x+178,y+119,width-178,26),"Sample",picking?activeAction:action))picking=!picking;
                y+=39;
            }
            Text(new Rect(x,y+116,width,21),$"{map.EditCount:N0} edited elevation samples",13,Muted);
        }

        void WaterSettings(float x,float y,float width)
        {
            Text(new Rect(x,y,width,22),"WATER SOURCE",13,Mint,bold:true);
            Text(new Rect(x,y+25,width,22),$"Flow rate   {waterRate:N0} m³/s",15,Paper);
            waterRate=GUI.HorizontalSlider(new Rect(x,y+51,width,16),waterRate,300,15000);
            string flow=session.IsGuest?"Water simulated by host":water.ActiveCount==0?"Flow solver idle":
                water.ActiveCount+" active water tiles";
            Text(new Rect(x,y+72,width,21),flow,14,Muted);
            Text(new Rect(x,y+94,width,21),$"Surface updates   {waterView.UploadMilliseconds:0.00} ms",13,Muted);
        }

        void DrawHudStatus()
        {
            if(Event.current.type!=EventType.Repaint||debugOptions)return;
            string warning=roadTool&&roadPreviewVisible?roadPreview.Error??roadPreview.Warning:null;
            string message=Time.unscaledTime<noticeUntil?notice:
                !string.IsNullOrEmpty(GUI.tooltip)?GUI.tooltip:
                !string.IsNullOrEmpty(warning)?warning:
                hoveredFarm!=null?$"Farm {hoveredFarm.Id}  ·  {hoveredFarm.Acres:N0} acres  ·  {hoveredFarm.WheatCount:N0} wheat  ·  {hoveredFarm.WoodlandCount:N0} wooded":
                range>EditDistance&&(editing||roadTool||cityTool||waterTool)?"Zoom closer to use this tool":
                cityTool?"Click dry ground near a street to found a town  ·  Esc cancels":
                roadTool?RoadHelp():waterTool?Clock.Speed==0?"Resume the simulation to pour water":"Hold left mouse to pour water":
                editing?picking?"Click the ground to sample elevation":"Drag to sculpt  ·  Shift reverses raise and lower  ·  Ctrl+Z undoes a stroke":
                activeTab==4?"Hover over a farm to see acreage and field counts":null;
            if(string.IsNullOrEmpty(message))return;
            Frame(statusRect,10);
            Text(new Rect(statusRect.x+12,statusRect.y,statusRect.width-24,statusRect.height),message,14,
                message==warning?Warm:Paper,TextAnchor.MiddleCenter);
        }
    }
}
