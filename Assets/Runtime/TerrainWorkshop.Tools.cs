using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        const int MeasureTab=5;
        internal const int TabWidth=100;
        static readonly string[] TabNames={"TERRAIN","ROADS","WATER","CITIES","FARMS","MEASURE"};
        static readonly string[] TabIcons={"terrain","roads","water","cities","farms","ruler"};
        static readonly string[] BrushIcons={"raise","lower","smooth","flatten"};
        static readonly string[] ModeNames={"Straight","Curved","Parallel"};
        static readonly string[] ModeIcons={"straight","curved","parallel"};
        static readonly RoadType[] RoadOrder={RoadType.LocalStreet,RoadType.Arterial,RoadType.Collector,
            RoadType.NarrowLane,RoadType.RuralGravel,RoadType.RegionalHighway,RoadType.Interstate};
        int activeTab;
        bool collapsed=true;

        void ChooseTab(int index)
        {
            CloseGovernment();
            FinishStroke();
            EndAnnexationReview();
            surveyOpen=false;
            ResetRoadPlacement();
            ClearFarmPin();
            ClearMeasurement();
            if(index==MeasureTab||index==4)
            {
                if(index==MeasureTab)measureArea=false;
                else farmInspectorClosed=false;
                selectedBlockPoint=null;
                SelectArea(null);
            }
            if(Event.current!=null)GUI.FocusControl(null);
            activeTab=index;
            collapsed=editing=picking=editingHeightText=false;
            roadTool=index==1;
            waterTool=index==2;
            cityTool=CityTool.Directory;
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

        Rect roadPalette,roadFormation,roadStructures,roadRemove,roadOffset,roadSpacingBox;
        static readonly string[] RoadLabels={"LOCAL STREET","ARTERIAL","COLLECTOR","NARROW LANE",
            "RURAL GRAVEL","HIGHWAY","INTERSTATE"};

        void CollapseTools()
        {
            ChooseTab(0);
            collapsed=true;
        }

        void DrawTools()
        {
            Frame(toolbar);
            for(int i=0;i<TabNames.Length;i++)
            {
                var r=new Rect(toolbar.x+i*TabWidth,toolbar.y,TabWidth,toolbar.height);
                if(!Segment(r,TabNames[i],!collapsed&&activeTab==i,TabIcons[i]))continue;
                if(!collapsed&&activeTab==i)CollapseTools();
                else ChooseTab(i);
                return;
            }
            if(collapsed)return;
            if(activeTab==1)RoadTools();
            else DrawContextTools();
        }

        void LayoutRoadTools(float w)
        {
            float cell=Mathf.Clamp(Mathf.Round(w*.071f),104,116);
            float width=(cell+3)*RoadOrder.Length+7;
            float height=Mathf.Round(cell/1.55f)+34;
            roadPalette=new Rect(Mathf.Round((w-width)*.5f),toolbar.y-6-height,width,height);
            float y=roadPalette.y-40;
            roadFormation=new Rect(roadPalette.xMax-135,y,135,35);
            roadRemove=new Rect(roadFormation.x-45,y,40,35);
            roadStructures=new Rect(roadPalette.x,y,244,35);
            boundaryReservations.Add(roadPalette);
            boundaryReservations.Add(roadFormation);
            boundaryReservations.Add(roadRemove);
            boundaryReservations.Add(roadStructures);
            roadOffset=roadSpacingBox=default;
            if(roadMode==RoadMode.Remove)return;
            if(roadStructure is RoadStructure.Bridge or RoadStructure.Tunnel)
            {
                roadOffset=new Rect(roadStructures.xMax+5,y,145,35);
                boundaryReservations.Add(roadOffset);
            }
            if(roadMode==RoadMode.Parallel)
            {
                roadSpacingBox=new Rect(roadRemove.x-171,y,166,35);
                boundaryReservations.Add(roadSpacingBox);
            }
        }

        void RoadTools()
        {
            // The road art carries its own alpha. Only the backing plate is translucent.
            Fill(roadPalette,new Color32(28,31,36,193));
            Outline(roadPalette,Border);
            float step=(roadPalette.width-7)/RoadOrder.Length;
            for(int i=0;i<RoadOrder.Length;i++)
            {
                var type=RoadOrder[i];
                var r=new Rect(roadPalette.x+5+i*step,roadPalette.y+5,step-3,roadPalette.height-10);
                var name=new Rect(r.x,r.yMax-24,r.width,24);
                bool active=roadMode!=RoadMode.Remove&&roadType==type;
                if(active)Fill(r,new Color(1,.75f,.25f,.10f));
                var profile=RoadProfile.For(type);
                var tip=$"{profile.Name}  ·  {profile.HalfWidth*2:F1} m wide  ·  {profile.HalfWidth*2/.3048f:F0} ft";
                if(Hit(r,tip))
                {
                    if(roadMode==RoadMode.Remove)roadMode=RoadMode.Straight;
                    roadType=type;
                    if(roadMode==RoadMode.Parallel)HideRoadPreview();
                    else ResetRoadPlacement();
                }
                Glyph(new Rect(r.x,r.y,r.width,r.height-24),"surface"+i,Color.white);
                Fill(name,active?Accent:Surface);
                Text(name,RoadLabels[i],12,active?Ink:Paper,TextAnchor.MiddleCenter,true);
                Outline(r,active?Accent:Line);
                if(active)
                {
                    Outline(new Rect(r.x-1,r.y-1,r.width+2,r.height+2),Accent);
                    var tick=new Rect(r.x,r.y,17,17);
                    Fill(tick,Accent);
                    Glyph(tick,"check",Ink);
                }
            }
            Frame(roadFormation);
            for(int i=0;i<ModeNames.Length;i++)
            {
                var r=new Rect(roadFormation.x+45*i,roadFormation.y,45,35);
                Fill(new Rect(r.x,r.y,1,35),Line);
                if(IconButton(r,ModeIcons[i],ModeNames[i],(int)roadMode==i))
                {
                    roadMode=(RoadMode)i;
                    ResetRoadPlacement();
                }
            }
            Frame(roadRemove);
            if(IconButton(roadRemove,"demolish","Remove road",roadMode==RoadMode.Remove))
            {
                roadMode=roadMode==RoadMode.Remove?RoadMode.Straight:RoadMode.Remove;
                ResetRoadPlacement();
            }
            Frame(roadStructures);
            for(int i=0;i<BuildModes.Length;i++)
            {
                var mode=BuildModes[i];
                var r=new Rect(roadStructures.x+61*i,roadStructures.y,61,35);
                if(Segment(r,mode.ToString(),mode==roadStructure&&roadMode!=RoadMode.Remove,tip:StructureHints[i]))
                {
                    if(roadMode==RoadMode.Remove)roadMode=RoadMode.Straight;
                    roadStructure=mode;
                    HideRoadPreview();
                }
            }
            if(roadOffset.width>0)
            {
                Frame(roadOffset);
                bool up=roadStructure==RoadStructure.Bridge;
                if(IconButton(new Rect(roadOffset.x,roadOffset.y,29,35),"minus","Reduce offset"))AdjustElevation(up?-1:1);
                if(IconButton(new Rect(roadOffset.xMax-29,roadOffset.y,29,35),"plus","Increase offset"))AdjustElevation(up?1:-1);
                string amount=up?$"Rise {bridgeRise:0} m":$"Depth {tunnelDepth:0} m";
                Text(roadOffset,amount,13,up?DeckTint:BoreTint,TextAnchor.MiddleCenter,true);
            }
            if(roadSpacingBox.width>0)
            {
                Frame(roadSpacingBox);
                var selected=RoadProfile.For(roadType);
                var guide=map.Roads.Roads.TryGetValue(parallelRoad,out var source)?source.Profile:selected;
                float minimum=RoadNetwork.ParallelMinimum(guide,selected);
                float current=Mathf.Max(minimum,roadSpacing);
                float x=roadSpacingBox.x,y=roadSpacingBox.y;
                Text(new Rect(x+7,y,52,35),"Spacing",12,Paper);
                float spacing=Mathf.Round(SignalSlider(new Rect(x+59,y+6,53,23),current,minimum,RoadNetwork.MaximumSpacing));
                Text(new Rect(x+113,y,51,35),$"{current:0} m",12,Accent,TextAnchor.MiddleCenter,true);
                if(spacing!=Mathf.Round(current)){roadSpacing=spacing;HideRoadPreview();}
            }
        }

        static readonly string[] StructureHints={
            "Automatically cross water and steep terrain",
            "Grade the land along the road",
            "Bridge deck rise  ·  Page Up / Down 3 m  ·  Shift 1 m",
            "Tunnel bore depth  ·  Page Up / Down 3 m  ·  Shift 1 m"
        };
        static readonly RoadStructure[] BuildModes={RoadStructure.Auto,RoadStructure.Surface,RoadStructure.Bridge,RoadStructure.Tunnel};
        static readonly Color DeckTint=new(.22f,.89f,1),BoreTint=new(.79f,.59f,1);
        void AdjustElevation(int delta)
        {
            if(roadStructure==RoadStructure.Bridge)bridgeRise=Mathf.Clamp(bridgeRise+delta,3,RoadNetwork.MaxLift);
            else if(roadStructure==RoadStructure.Tunnel)tunnelDepth=Mathf.Clamp(tunnelDepth-delta,8,RoadNetwork.MaxLift);
            else roadStructure=delta>0?RoadStructure.Bridge:RoadStructure.Tunnel;
            HideRoadPreview();
        }

        static string RuralSummary(RuralProperty property)=>
            $"Rural property {property.id}  ·  {property.Acres:N1} acres  ·  "+
            (property.homes.Length==1?"1 home  ·  3 residents":"2 homes  ·  6 residents");

        void DrawHudStatus()
        {
            if(Event.current.type!=EventType.Repaint||debugOptions)return;
            string warning=roadTool&&roadPreviewVisible?roadPreview.Error??roadPreview.Warning:
                PlacingCityItem&&cityTool!=CityTool.Place&&ring.enabled&&(cityTool!=CityTool.Rural||hoveredRural==null)?industryError:null;
            string message=Time.unscaledTime<noticeUntil?notice:
                !string.IsNullOrEmpty(GUI.tooltip)?GUI.tooltip:
                !string.IsNullOrEmpty(warning)?warning:
                activeTab==3&&townPending?"Waiting for the host to confirm placement…":
                range>EditDistance&&(editing||roadTool||PlacingCityItem||waterTool)?"Zoom closer to use this tool":
                ReviewingAnnexation?"Click a parcel on the map or list to change the proposed boundary":
                DrawingExpansion?"Click to add corners  ·  Backspace undoes a corner  ·  Esc cancels":
                Measuring?MeasureHelp():
                cityTool==CityTool.Place?"Click dry ground to start a city  ·  A street is added if needed":
                cityTool==CityTool.Rural&&session.IsGuest?"Only the host can place rural properties":
                cityTool==CityTool.Rural&&session.GeneratingRoads?"Waiting for roads to finish":
                hoveredRural!=null&&(cityTool==CityTool.Rural||!PlacingCityItem&&!editing&&!roadTool&&!waterTool)?RuralSummary(hoveredRural):
                cityTool==CityTool.Rural?ring.enabled&&ruralPreview!=null?ruralPreview:"Click beside a rural road or on the outskirts of town":
                cityTool==CityTool.OneWorldTradeCenter?ring.enabled&&industryOutline.Count>0?
                    "Click to place One World Trade Center  ·  Esc cancels":"Find a level 84 × 84 m site beside a local road  ·  Esc cancels":
                PlacingCityItem?"Click beside a street on the side you want to build  ·  Esc cancels":
                hoveredFarm!=null?$"Farm {hoveredFarm.Id}  ·  {hoveredFarm.HoldingAcres:N1} acres  ·  {hoveredFarm.Fields.Count:N0} parcels"+
                    (activeTab==4?"  ·  Click to pin":""):
                roadTool?RoadHelp():waterTool?Clock.Speed==0?"Resume the simulation to pour water":"Hold left mouse to pour water":
                editing?picking?"Click the ground to sample elevation":"Drag to sculpt  ·  Shift reverses raise and lower  ·  Ctrl+Z undoes a stroke":
                activeTab==3?"Move over the map to compare desirability  ·  Select a settlement to visit it":
                activeTab==4?joiningFarm!=null?"Select another farm on the map or use Next farm":
                    pinnedFarm!=null?"Click a field to inspect it  ·  Esc clears the pin":"Click a farm to pin it or use Visit farm":null;
            if(string.IsNullOrEmpty(message)){statusWidth=0;return;}
            statusWidth=Mathf.Min(MaxStatusWidth,TextWidth(message,13)+28);
            statusRect.width=statusWidth;
            statusRect.x=Mathf.Round((banner.width-statusWidth)*.5f);
            Frame(statusRect);
            Text(new Rect(statusRect.x+12,statusRect.y,statusRect.width-24,statusRect.height),message,13,
                message==warning?Warm:Paper,TextAnchor.MiddleCenter);
        }
    }
}
