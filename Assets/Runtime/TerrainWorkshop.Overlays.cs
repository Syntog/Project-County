using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        // Category order is independent of the layer indices shared with the building tools.
        const int RoadGroup=0,BoundaryGroup=2,PhaseGroup=3,TerrainGroup=4,PlanningGroup=5,WaterGroup=6,GrowthGroup=7;
        static readonly (string label,string heading,int layer)[] OverlayGroups={
            ("Roads","ROAD OVERLAYS",1),("Farms","FARM OVERLAYS",2),("Boundaries","BOUNDARIES",0),
            ("City phases","CITY PHASES",3),("Terrain","TERRAIN OVERLAYS",4),
            ("Planning","BLOCK PLANNING",-1),("Water","WATER OVERLAYS",-1),("City growth","CITY GROWTH",-1)
        };
        const int OverlayHeader=33,OverlayRow=30,OverlayFooter=32;
        int overlayCategory=-1;
        Rect overlayPanel;
        bool waterDepthOverlay,shorelineOverlay;
        StateSurvey.State inspectedState;
        const int StateRow=27;

        void OpenStateOverview(StateSurvey.State state)
        {
            CloseMenus();
            overlaysOpen=true;
            overlayCategory=BoundaryGroup;
            inspectedState=state;
        }

        int ActiveLayerCount()
        {
            int count=(SoilVisible?1:0)+(structureOverlay?1:0)+(waterDepthOverlay?1:0)+(shorelineOverlay?1:0);
            if(surveyOpen)count++;
            if(streetPlanOverlay)count++;
            for(int i=0;i<GrowthLayers.Length;i++)if(GrowthOn(i))count++;
            if(map.World?.States!=null)
            {
                if(boundaries.StateLines)count++;
                if(boundaries.SettlementLines)count++;
            }
            for(int i=0;i<LayerTitles.Length+PlanningTitles.Length;i++)if(LayerOn(i))count++;
            return count;
        }

        void ClearOverlays()
        {
            waterDepthOverlay=shorelineOverlay=structureOverlay=streetPlanOverlay=false;
            growthMask=0;
            surveyOpen=false;
            tiles.Fertility=showFertility=false;
            if(map.World?.States!=null)
            {
                boundaries.StateLines=boundaries.SettlementLines=false;
                if(boundaries.Selected is {IsCity:true})SelectArea(null);
            }
            // Use the normal toggles to release selected blocks and county information.
            for(int i=0;i<LayerTitles.Length+PlanningTitles.Length;i++)if(LayerOn(i))ToggleLayer(i);
        }

        bool CategoryActive(int i)=>i switch {
            BoundaryGroup=>boundaries.Visible||boundaries.StateLines||boundaries.SettlementLines,
            PlanningGroup=>planningMask!=0,
            GrowthGroup=>growthMask!=0,
            WaterGroup=>waterDepthOverlay||shorelineOverlay,
            RoadGroup=>roadOverlay||structureOverlay||streetPlanOverlay,
            _=>LayerOn(OverlayGroups[i].layer)||(i==TerrainGroup&&(SoilVisible||surveyOpen))
        };

        Rect OverlayTabRect(int i)
        {
            float step=(overlayControls.width-2)/OverlayGroups.Length;
            return new Rect(overlayControls.x+1+i*step,overlayControls.y+1,step,overlayControls.height-2);
        }

        void LayoutOverlays(float w,float h)
        {
            float width=Mathf.Min(w-2*Edge,OverlayGroups.Length*121+2);
            overlayControls=new Rect(w-Edge-width,TopHeight+8,width,36);
            boundaryReservations.Add(overlayControls);
            overlayPanel=default;
            if(overlayCategory<0)return;

            int rows=overlayCategory switch {
                PlanningGroup=>PlanningTitles.Length,
                GrowthGroup=>GrowthLayers.Length,
                RoadGroup=>3,
                WaterGroup=>2,
                BoundaryGroup when map.World?.States!=null=>3,
                TerrainGroup when map.IsProcedural=>3,
                _=>1
            };
            int legend=overlayCategory switch {
                PlanningGroup=>planningMask==0||!legendExpanded?40:64+20*Keys[legendIndex].Length,
                GrowthGroup=>growthMask==0?38:124,
                TerrainGroup when SoilVisible=>31,
                PhaseGroup when cityPhases.enabled=>172,
                BoundaryGroup when map.World?.States!=null=>StateRow*(3+map.World.States.Areas.Count),
                RoadGroup=>(roadOverlay?76:0)+(structureOverlay?28:0)+(streetPlanOverlay?102:0)+
                    (streetPlanOverlay&&roadOverlay?44:0),
                WaterGroup when waterDepthOverlay=>31,
                _=>0
            };
            float panelWidth=overlayCategory==BoundaryGroup&&map.World?.States!=null?346:
                overlayCategory is PlanningGroup or GrowthGroup?312:overlayCategory==PhaseGroup?286:244;
            overlayPanel=new Rect(overlayControls.xMax-panelWidth,overlayControls.yMax+6,
                panelWidth,OverlayHeader+rows*OverlayRow+legend+OverlayFooter);
            boundaryReservations.Add(overlayPanel);
        }

        void DrawOverlays()
        {
            Frame(overlayControls);
            for(int i=0;i<OverlayGroups.Length;i++)
            {
                var tab=OverlayTabRect(i);
                var group=OverlayGroups[i];
                bool active=overlayCategory==i;
                string icon=i is PlanningGroup or GrowthGroup?"layers":i==WaterGroup?"water":LayerIcons[group.layer];
                if(Segment(tab,group.label,active,icon,trailing:10))
                {
                    inspectedState=null;
                    overlayCategory=active?-1:i;
                    return;
                }
                if(CategoryActive(i))Fill(new Rect(tab.xMax-10,tab.center.y-2.5f,5,5),active?Ink:Accent,2.5f);
            }
            if(overlayCategory<0||overlayPanel.width<=0)return;

            Frame(overlayPanel);
            float x=overlayPanel.x,y=overlayPanel.y,width=overlayPanel.width;
            Fill(new Rect(x+1,y+1,width-2,OverlayHeader-1),Hover);
            var category=OverlayGroups[overlayCategory];
            Text(new Rect(x+12,y,width-48,OverlayHeader),category.heading,13,Accent,bold:true);
            if(IconButton(new Rect(overlayPanel.xMax-30,y+3,26,26),"close","Close options"))
            {
                inspectedState=null;
                overlayCategory=-1;
                return;
            }
            y+=OverlayHeader;

            if(overlayCategory==PlanningGroup)
            {
                for(int i=0;i<PlanningTitles.Length;i++)
                    if(Option(PlanningTitles[i],PlanningOn(i)))TogglePlanning(i);
                DrawPlanLegend(x,y);
            }
            else if(overlayCategory==GrowthGroup)
            {
                for(int i=0;i<GrowthLayers.Length;i++)
                    if(Option(GrowthLayers[i],GrowthOn(i),GrowthColor(i)))ToggleGrowth(i);
                DrawGrowthLegend(x,y,width);
            }
            else if(overlayCategory==BoundaryGroup&&map.World?.States!=null)
            {
                if(Option("County lines",boundaries.Visible,Warm))ToggleLayer(0);
                if(Option("States",boundaries.StateLines,StateLine))boundaries.StateLines=!boundaries.StateLines;
                if(Option("Settlements",boundaries.SettlementLines,Mint))
                {
                    boundaries.SettlementLines=!boundaries.SettlementLines;
                    if(!boundaries.SettlementLines&&boundaries.Selected is {IsCity:true})SelectArea(null);
                }
                DrawStateTable(x,y,width);
            }
            else if(overlayCategory==WaterGroup)
            {
                if(Option("Water depth",waterDepthOverlay))waterDepthOverlay=!waterDepthOverlay;
                if(Option("Shorelines",shorelineOverlay))shorelineOverlay=!shorelineOverlay;
                if(waterDepthOverlay)DrawDepthKey(x,y);
            }
            else
            {
                if(Option(LayerTitles[category.layer],LayerOn(category.layer)))ToggleLayer(category.layer);
                if(overlayCategory==PhaseGroup&&cityPhases.enabled)DrawPhaseKey(x,y,width);
                if(overlayCategory==RoadGroup)
                {
                    if(Option("Bridges and tunnels",structureOverlay))structureOverlay=!structureOverlay;
                    if(Option("City street plans",streetPlanOverlay))streetPlanOverlay=!streetPlanOverlay;
                    if(streetPlanOverlay)
                    {
                        if(roadOverlay)
                        {
                            Text(new Rect(x+13,y,218,22),"CITY STREET PLANS",11,Accent,bold:true);
                            y+=22;
                        }
                        DrawStreetPlanKey(x,y);
                        y+=102;
                        if(roadOverlay)
                        {
                            Text(new Rect(x+13,y,218,22),"ROAD NETWORK",11,Accent,bold:true);
                            y+=22;
                        }
                    }
                    if(roadOverlay)
                    {
                        Key(0,0,"Highway",RoadType.RegionalHighway);
                        Key(1,0,"County road",RoadType.PavedCounty);
                        Key(0,1,"Arterial",RoadType.Arterial);
                        Key(1,1,"Collector",RoadType.Collector);
                        Key(0,2,"Gravel / lane",RoadType.RuralGravel);
                        Key(1,2,"Local street",RoadType.LocalStreet);
                        y+=76;
                    }
                    if(structureOverlay)
                    {
                        Fill(new Rect(x+13,y+8,10,10),DeckTint);
                        Text(new Rect(x+29,y,86,26),"Bridges",12,Paper);
                        Fill(new Rect(x+122,y+8,10,10),BoreTint);
                        Text(new Rect(x+138,y,86,26),"Tunnels",12,Paper);
                    }
                }
                if(overlayCategory==TerrainGroup&&map.IsProcedural)
                {
                    if(Option("Fertility",SoilVisible))
                    {
                        showFertility=!SoilVisible;
                        if(showFertility)cityPhases.enabled=false;
                        if(showFertility&&surveyOpen)surveyTint=false;
                    }
                    if(Option("Land survey  ·  L",surveyOpen))ToggleLandSurvey();
                    if(SoilVisible)DrawSoilKey(x,y);
                }
            }

            var clear=new Rect(x+1,overlayPanel.yMax-OverlayFooter,width-2,OverlayFooter-1);
            Fill(new Rect(clear.x,clear.y,clear.width,1),Line);
            bool available=ActiveLayerCount()!=0;
            if(available&&Hit(clear))ClearOverlays();
            Text(clear,"Clear all overlays",12,available?Accent:Muted,TextAnchor.MiddleCenter);

            bool Option(string label,bool on,Color? swatch=null)
            {
                var r=new Rect(x+1,y,width-2,OverlayRow);
                y+=OverlayRow;
                Fill(new Rect(r.x,r.y,r.width,1),Line);
                bool clicked=Hit(r);
                if(swatch.HasValue)Fill(new Rect(r.x+11,r.center.y-2,15,4),swatch.Value);
                float inset=swatch.HasValue?35:11;
                Text(new Rect(r.x+inset,r.y,r.width-inset-33,r.height),label,13,Paper);
                var box=new Rect(r.xMax-26,r.center.y-7,14,14);
                Fill(box,on?Accent:Muted);
                if(on)Glyph(box,"check",Ink);
                else Fill(new Rect(box.x+1,box.y+1,12,12),Surface);
                return clicked;
            }

            void Key(int column,int row,string label,RoadType type)
            {
                float left=x+13+column*109,top=y+2+24*row;
                Fill(new Rect(left,top+10,12,4),RoadColor(type));
                Text(new Rect(left+18,top,90,24),label,12,Paper);
            }
        }

        void DrawStateTable(float x,float y,float width)
        {
            var survey=map.World.States;
            var active=inspectedState??survey.StateFor(hoverOnMap?currentCounty:map.Jurisdictions.CountyAt(focus));
            Fill(new Rect(x,y,width,1),Line);
            Row("STATE","COUNTIES","LAND  mi²","WATER  mi²",Muted,11);
            foreach(var state in survey.Areas)
            {
                var box=new Rect(x+1,y,width-2,StateRow);
                if(state==active)Fill(box,JurisdictionOverlay.StateShadow);
                if(Hit(box,"Go to "+state.Name))
                {
                    OpenGovernment(state);
                    LocateGovernment(null);
                    return;
                }
                Row(state.Name,state.CountyCount.ToString(),state.LandSquareMiles.ToString("N0"),
                    state.WaterSquareMiles.ToString("N0"),state==active?JurisdictionOverlay.StateColor:Paper,13);
            }
            Fill(new Rect(x,y,width,1),Line);
            if(Hit(new Rect(x+1,y,width-2,StateRow),"Open national directory"))OpenGovernment();
            Row("Nation",map.World.Recipe.counties.ToString(),survey.LandSquareMiles.ToString("N0"),
                survey.WaterSquareMiles.ToString("N0"),Muted,13);
            if(Segment(new Rect(x+1,y,width-2,StateRow),"Government directory  ·  G",icon:"crest"))OpenGovernment();

            void Row(string name,string counties,string land,string water,Color color,int size)
            {
                Text(new Rect(x+12,y,110,StateRow),name,size,color,bold:true);
                Text(new Rect(x+122,y,60,StateRow),counties,size,color,TextAnchor.MiddleRight);
                Text(new Rect(x+184,y,73,StateRow),land,size,color,TextAnchor.MiddleRight);
                Text(new Rect(x+259,y,75,StateRow),water,size,color,TextAnchor.MiddleRight);
                y+=StateRow;
            }
        }

        void DrawPhaseKey(float x,float y,float width)
        {
            if(Event.current.type!=EventType.Repaint)return;
            x+=13;
            width-=26;
            Fill(new Rect(x,y,width,1),Line);
            var city=hoverOnMap?map.Jurisdictions.CityAt(hoveredPoint):null;
            float phase=city?.SettlementPhase(hoveredPoint)??0;
            var lots=TownSimulation.AcreRange(phase);
            Text(new Rect(x,y+4,width-91,23),city?.Name??"Point inside a city",13,city==null?Muted:Paper,bold:true);
            Text(new Rect(x+width-93,y+4,93,23),city==null?"50% tint":$"{lots.x:0.#}–{lots.y:0.#} ac",
                13,city==null?Muted:Accent,TextAnchor.MiddleRight,true);
            const int steps=65;
            float step=width/steps;
            for(int i=0;i<steps;i++)
                Fill(new Rect(x+step*i,y+34,step,9),SuitabilityOverlay.ColorFor(Mathf.RoundToInt(i*100f/(steps-1))));
            if(city!=null)
            {
                float at=x+Mathf.Clamp(phase*width,1,width-1);
                Fill(new Rect(at-2,y+30,5,17),Ink);
                Fill(new Rect(at-1,y+31,3,15),Paper);
            }
            Text(new Rect(x,y+48,123,20),"CITY CENTER",11,Muted,bold:true);
            Text(new Rect(x+width-126,y+48,126,20),"CITY LIMITS",11,Muted,TextAnchor.MiddleRight,true);
            Fill(new Rect(x,y+72,width,1),Line);
            Text(new Rect(x,y+76,width,20),"TARGET LOT SIZE",11,Accent,bold:true);
            Anchor(0,"Dense center");
            Anchor(1,"Suburban");
            Anchor(2,"Outer edge");
            Anchor(3,"Rural fringe");

            void Anchor(int index,string label)
            {
                float stop=index/3f;
                var acres=TownSimulation.AcreRange(stop);
                float left=x+(index%2)*134,top=y+99+(index/2)*34;
                Fill(new Rect(left,top+3,3,26),SuitabilityOverlay.ColorFor(Mathf.RoundToInt(100*stop)));
                Text(new Rect(left+10,top,114,16),label,12,Paper,bold:true);
                Text(new Rect(left+10,top+15,114,16),$"{acres.x:0.#}–{acres.y:0.#} ac",12,Muted);
            }
        }

        void DrawSoilKey(float x,float y)
        {
            float score=surveyOpen&&hasSurvey?(surveyReading.Wet?-1:surveyReading.Fertility):
                hoverOnMap?map.Fertility(hoveredPoint):-1;
            Text(new Rect(x+12,y,67,29),score<0?"Soil":$"{score:0} / 100",12,Muted);
            Text(new Rect(x+79,y,29,29),"Low",12,Muted);
            for(int i=0;i<SoilColors.Length;i++)Fill(new Rect(x+107+i*15,y+10,15,9),SoilColors[i]);
            Text(new Rect(x+204,y,36,29),"High",12,Muted);
        }

        void DrawDepthKey(float x,float y)
        {
            // At regional scale the atlas draws coverage without the local water mesh.
            if(map.IsProcedural&&range>=12000)
            {
                Text(new Rect(x+12,y,220,29),"Zoom in to see water depth",12,Muted);
                return;
            }
            Text(new Rect(x+12,y,56,29),"Shallow",12,Muted);
            Color shallow=new Color32(128,231,238,255),deep=new Color32(17,65,145,255);
            for(int i=0;i<16;i++)Fill(new Rect(x+67+i*8,y+10,8,9),Color.Lerp(shallow,deep,i/15f));
            Text(new Rect(x+202,y,39,29),"Deep",12,Muted);
        }
    }
}
