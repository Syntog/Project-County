using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        const int Edge=23;
        static readonly Color Paper=new(.94f,.98f,.98f);
        static readonly Color Surface=new(.075f,.148f,.174f,.97f);
        static readonly Color Mint=new(.53f,.90f,.77f);
        static readonly Color Line=new(.7f,.86f,.86f,.22f);
        static readonly Color Hover=new(.72f,.96f,.93f,.11f);
        static readonly Color Well=new(.025f,.075f,.10f,.64f);
        readonly Dictionary<string,Texture2D> hudArt=new();
        readonly Dictionary<int,int> townPopulation=new();
        int residents,previousSpeed=1;
        Rect overlayButton,menuButton,optionsPanel,zoomBar,statusRect;
        bool overlaysOpen=true,menuOpen,miniExpanded;
        GUIStyle hudText;

        void LoadHudArt()
        {
            foreach(var texture in Resources.LoadAll<Texture2D>("Coastline"))
                hudArt.Add(texture.name,texture);
        }

        static float InterfaceScale()=>Mathf.Min(Screen.width/1430f,Screen.height/790f,
            Mathf.Max(.86f,Mathf.Min(Screen.width/1660f,Screen.height/940f)));

        void Layout()
        {
            uiScale=InterfaceScale();
            float w=Screen.width/uiScale,h=Screen.height/uiScale;
            banner=new Rect(Edge,Edge,724,81);
            simulationControls=new Rect(Edge,h-Edge-105,278,105);
            float dockHeight=collapsed?56:activeTab==1?209:163;
            toolbar=new Rect((w-718)*.5f,h-Edge-dockHeight,718,dockHeight);
            statusRect=new Rect(toolbar.x,toolbar.y-45,toolbar.width,37);
            menuButton=new Rect(w-Edge-51,Edge,51,51);
            sessionButton=new Rect(menuButton.x-61,Edge,51,51);
            overlayButton=new Rect(sessionButton.x-197,Edge,187,51);
            overlayControls=new Rect(w-Edge-312,Edge+61,312,planningTab?PlanMenuHeight:map.IsProcedural?428:348);
            optionsPanel=new Rect(w-Edge-260,Edge+61,260,341+(hasLegacyDemoSave?41:0)+(map.IsProcedural?41:0));
            networkPanel=new Rect(w-Edge-320,Edge+61,320,158);
            areaPanel=new Rect(Edge,banner.yMax+12,300,228);

            float height=editing?(brushMode==BrushMode.Flatten?196:157):
                roadTool?(roadMode==RoadMode.Remove?100:roadMode==RoadMode.Parallel?244:186):waterTool?138:activeTab==3?241:0;
            inspector=new Rect(Edge,simulationControls.y-12-height,300,height);
            navigation=miniExpanded?new Rect(w-Edge-456,toolbar.y-59-306,456,306):
                new Rect(w-Edge-254,h-Edge-170,254,170);
            overviewRect=new Rect(navigation.x+6,navigation.y+6,navigation.width-12,navigation.height-12);
            zoomBar=new Rect(navigation.x-49,navigation.yMax-114,40,114);

            // One set of bounds for gameplay input and label placement, even at fractional scaling.
            boundaryReservations.Clear();
            boundaryReservations.Add(banner);
            boundaryReservations.Add(simulationControls);
            boundaryReservations.Add(toolbar);
            boundaryReservations.Add(navigation);
            boundaryReservations.Add(zoomBar);
            boundaryReservations.Add(overlayButton);
            boundaryReservations.Add(sessionButton);
            boundaryReservations.Add(menuButton);
            if(height>0)boundaryReservations.Add(inspector);
            if(overlaysOpen)boundaryReservations.Add(overlayControls);
            if(ShowBlockDetails)boundaryReservations.Add(areaPanel);
            if(menuOpen)boundaryReservations.Add(optionsPanel);
            if(multiplayerOpen)boundaryReservations.Add(networkPanel);
            if(boundaries.Selected!=null||selectedTown!=0)boundaryReservations.Add(areaPanel);
            if(Time.unscaledTime<noticeUntil||editing||roadTool||waterTool||cityTool)
                boundaryReservations.Add(statusRect);
        }

        bool OnInterface(Vector2 point)=>OnFixedInterface(point)||boundaries.IsLabel(point);
        bool OnFixedInterface(Vector2 point)
        {
            foreach(var box in boundaryReservations)if(box.Contains(point))return true;
            return false;
        }

        static void Fill(Rect r,Color c,float radius=0)
        {
            if(Event.current.type==EventType.Repaint)
                GUI.DrawTexture(r,Texture2D.whiteTexture,ScaleMode.StretchToFill,true,0,c,0,radius);
        }

        static void Frame(Rect r,float radius=14)
        {
            Fill(new Rect(r.x-2,r.y+3,r.width+4,r.height+2),new Color(0,.035f,.06f,.18f),radius+2);
            Fill(r,new Color(.54f,.7f,.71f,.55f),radius);
            Fill(new Rect(r.x+1,r.y+1,r.width-2,r.height-2),Surface,radius-1);
        }

        void Glyph(Rect r,string name,Color color)
        {
            if(Event.current.type!=EventType.Repaint||!hudArt.TryGetValue(name,out var image))return;
            GUI.DrawTexture(r,image,ScaleMode.ScaleToFit,true,0,color,0,0);
        }

        void Text(Rect r,string value,int size,Color color,TextAnchor align=TextAnchor.MiddleLeft,bool bold=false)
        {
            if(Event.current.type!=EventType.Repaint)return;
            hudText??=new GUIStyle(GUIStyle.none){clipping=TextClipping.Clip,wordWrap=false};
            hudText.fontSize=size;
            hudText.alignment=align;
            hudText.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
            hudText.normal.textColor=color;
            GUI.Label(r,value,hudText);
        }

        static bool Hit(Rect r,string tip=null)
        {
            if(GUI.enabled&&r.Contains(Event.current.mousePosition))Fill(r,Hover,8);
            return GUI.Button(r,tip==null?GUIContent.none:new GUIContent("",tip),GUIStyle.none);
        }

        bool IconButton(Rect r,string icon,string tip,bool selected=false)
        {
            if(selected)Fill(r,new Color(.3f,.72f,.60f,.22f),10);
            bool click=Hit(r,tip);
            float size=Mathf.Min(23,r.height*.52f);
            Glyph(new Rect(r.center.x-size/2,r.center.y-size/2,size,size),icon,selected?Mint:Paper);
            return click;
        }

        // The workshop models housing types, not individual residents. Keep the estimate
        // independent of saves and re-evaluate only the city that gained or upgraded a home.
        void RecountPopulation()
        {
            residents=0;
            townPopulation.Clear();
            foreach(var town in map.Towns.Towns.Values)RefreshTownPopulation(town);
        }
        void RefreshTownPopulation(TownSimulation.Town town)
        {
            int estimate=0;
            for(int i=0;i<town.Homes.Count;i++)
                estimate+=town.Homes[i].type switch {
                    HousingType.House=>3,HousingType.Duplex=>6,HousingType.Apartment=>24,
                    HousingType.Skyscraper=>120,_=>0};
            townPopulation.TryGetValue(town.Id,out int old);
            residents+=estimate-old;
            townPopulation[town.Id]=estimate;
        }

        void DrawDashboard()
        {
            Frame(banner);
            float x=banner.x,y=banner.y;
            Glyph(new Rect(x+17,y+16,48,48),"mark",Color.white);
            Text(new Rect(x+77,y+10,173,33),map.World?.Recipe.TypeName??"Cedar Coast",24,Paper,bold:true);
            var county=hoverOnMap?currentCounty:map.Jurisdictions.CountyAt(focus);
            var town=map.Towns.At(hoverOnMap?hoveredPoint:focus);
            var city=hoverOnMap?currentCity:map.Jurisdictions.CityAt(focus);
            Glyph(new Rect(x+77,y+50,14,14),"pin",Mint);
            var place=new Rect(x+94,y+43,168,27);
            if(county!=null&&Hit(place,"Open county details"))SelectArea(county.Id);
            Text(place,county?.Name??"Outside county limits",14,county!=null&&county==boundaries.Selected?Warm:Muted);
            if(town!=null||city!=null)
            {
                var cityRect=new Rect(x+268,y+18,115,45);
                if(Hit(cityRect,"Open city details"))
                {
                    if(town!=null)SelectTown(town.Id);
                    else SelectArea(city.Id);
                }
                Text(new Rect(cityRect.x,y+12,112,22),"CITY",11,Muted,bold:true);
                Text(new Rect(cityRect.x,y+35,112,29),town?.Name??city.Name,14,Mint,bold:true);
            }
            else
            {
                Text(new Rect(x+268,y+12,112,22),"CITY",11,Muted,bold:true);
                Text(new Rect(x+268,y+35,112,29),"Unincorporated",13,Muted);
            }
            Fill(new Rect(x+252,y+19,1,43),Line);
            Readout(385,159,"treasury","TREASURY","Unlimited",
                "The terrain workshop has no spending limit.");
            Readout(544,180,"population","EST. POPULATION",(residents+map.Farms.Farms.Count*3).ToString("N0"),
                "Estimated residents: 3 per house or farm, 6 per duplex, 24 per apartment building, 120 per tower.");

            void Readout(float offset,float width,string image,string label,string value,string tip)
            {
                float left=x+offset;
                Fill(new Rect(left,y+19,1,43),Line);
                Glyph(new Rect(left+10,y+26,30,30),image,Color.white);
                Text(new Rect(left+46,y+13,width-48,22),label,11,Muted,bold:true);
                Text(new Rect(left+46,y+34,width-48,31),value,19,Paper,bold:true);
                GUI.Label(new Rect(left,y,width,81),new GUIContent("",tip),GUIStyle.none);
            }
        }

        void CloseMenus()
        {
            menuOpen=multiplayerOpen=overlaysOpen=miniExpanded=false;
            if(Event.current!=null)GUI.FocusControl(null);
            uiTextFocused=false;
        }

        void ToggleOverlays()
        {
            bool open=!overlaysOpen;
            CloseMenus();
            overlaysOpen=open;
        }

        static readonly string[] LayerTitles={"Boundaries","Road network","Farm parcels","City phases","Contour lines"};
        bool SoilVisible=>map.IsProcedural&&showFertility;
        static readonly string[] LayerIcons={"boundaries","roads","farms","phases","contours"};
        static readonly Color[] LayerColors={Mint,new(.98f,.78f,.44f),new(1,.66f,.42f),new(.72f,.68f,1),new(.77f,.84f,.88f)};
        bool LayerOn(int i)=>i switch {
            0=>boundaries.Visible,1=>roadOverlay,2=>farmOverlay,3=>cityPhases.enabled,4=>contours,_=>PlanningOn(i-5)};

        void ToggleLayer(int i)
        {
            switch(i)
            {
                case 0:
                    boundaries.Visible=!boundaries.Visible;
                    if(!boundaries.Visible)SelectArea(null);
                    break;
                case 1:roadOverlay=!roadOverlay;break;
                case 2:farmOverlay=!farmOverlay;break;
                case 3:cityPhases.enabled=!cityPhases.enabled;break;
                case 4:contours=!contours;break;
                default:TogglePlanning(i-5);break;
            }
        }

        void Switch(Rect r,bool on)
        {
            Fill(r,on?Mint:new Color(.29f,.36f,.39f),11);
            Fill(new Rect(on?r.xMax-18:r.x+3,r.y+3,15,15),on?Ink:Paper,8);
        }

        void DrawUtilities()
        {
            int count=(SoilVisible?1:0)+(structureOverlay?1:0);
            for(int i=0;i<LayerTitles.Length+PlanningTitles.Length;i++)if(LayerOn(i))count++;
            float x=overlayButton.x,y=overlayButton.y;
            Frame(overlayButton);
            if(Hit(overlayButton,"Map overlays  ·  O"))ToggleOverlays();
            Glyph(new Rect(x+17,y+14,23,23),"layers",Mint);
            Text(new Rect(x+49,y,78,51),"Overlays",16,Paper,bold:true);
            Fill(new Rect(x+124,y+14,23,23),new Color(.2f,.42f,.38f,.65f),7);
            Text(new Rect(x+124,y+14,23,23),count.ToString(),13,Mint,TextAnchor.MiddleCenter,true);
            Glyph(new Rect(x+157,y+17,17,17),overlaysOpen?"arrowUp":"arrowDown",Paper);
            Frame(sessionButton);
            if(IconButton(sessionButton,"user",session.IsHost?"Multiplayer  ·  Hosting":session.IsGuest?"Multiplayer  ·  Guest":"Multiplayer",multiplayerOpen||session.IsGuest||session.IsHost))
            {
                FinishStroke();
                bool open=!multiplayerOpen;
                CloseMenus();
                multiplayerOpen=open;
            }
            Frame(menuButton);
            if(IconButton(menuButton,menuOpen?"close":"menu","Workshop menu",menuOpen))
            {
                bool open=!menuOpen;
                CloseMenus();
                menuOpen=open;
            }
            if(overlaysOpen)
            {
                Frame(overlayControls);
                x=overlayControls.x;y=overlayControls.y;
                Text(new Rect(x+20,y+9,160,30),"MAP OVERLAYS",12,Muted,bold:true);
                var clear=new Rect(x+206,y+7,92,30);
                if(count>0&&Hit(clear))
                {
                    structureOverlay=false;
                    if(SoilVisible)tiles.Fertility=showFertility=false;
                    for(int i=0;i<LayerTitles.Length+PlanningTitles.Length;i++)if(LayerOn(i))ToggleLayer(i);
                }
                Text(clear,"Clear all",13,count>0?Mint:Muted,TextAnchor.MiddleCenter,true);
                for(int group=0;group<2;group++)
                {
                    var tab=new Rect(x+12+group*145,y+40,143,30);
                    bool active=planningTab==(group==1);
                    Fill(tab,active?new Color(.18f,.33f,.34f):Well,6);
                    if(Hit(tab))planningTab=group==1;
                    Text(tab,group==0?"Map":"Block planning",14,active?Mint:Paper,TextAnchor.MiddleCenter,true);
                }
                var titles=planningTab?PlanningTitles:LayerTitles;
                float step=planningTab?38:40;
                for(int i=0;i<titles.Length;i++)
                {
                    var row=new Rect(x+10,y+76+step*i,292,step-1);
                    int index=planningTab?5+i:i;
                    if(Hit(row))ToggleLayer(index);
                    Glyph(new Rect(row.x+10,row.center.y-10,20,20),planningTab?PlanIcons[i]:LayerIcons[i],planningTab?PlanColors[i]:LayerColors[i]);
                    Text(new Rect(row.x+39,row.y,207,row.height),titles[i],planningTab?14:16,Paper);
                    Switch(new Rect(row.xMax-45,row.center.y-10,36,21),LayerOn(index));
                }
                if(planningTab)DrawPlanLegend(x,y+345);
                else
                {
                    if(map.IsProcedural)DrawFertility(x,y+276);
                    var r=new Rect(x+10,y+(map.IsProcedural?356:276),292,39);
                    if(Hit(r))structureOverlay=!structureOverlay;
                    Glyph(new Rect(r.x+10,r.y+9,20,20),"roads",DeckTint);
                    Text(new Rect(r.x+39,r.y,207,39),"Bridges and tunnels",16,Paper);
                    Switch(new Rect(r.xMax-45,r.y+9,36,21),structureOverlay);
                    Text(new Rect(r.x+39,r.y+36,106,20),"Cyan bridges",13,DeckTint);
                    Text(new Rect(r.x+152,r.y+36,124,20),"Violet tunnels",13,BoreTint);
                }
            }
            if(menuOpen)DrawOptions();
            if(multiplayerOpen)DrawMultiplayer();
        }

        static readonly Color[] SoilColors={new Color32(158,67,38,255),new Color32(222,146,72,255),
            new Color32(248,220,129,255),new Color32(166,194,91,255),new Color32(66,150,86,255),new Color32(13,86,71,255)};
        void DrawFertility(float x,float y)
        {
            var row=new Rect(x+10,y,292,39);
            if(Hit(row))tiles.Fertility=showFertility=!showFertility;
            Glyph(new Rect(x+20,y+10,20,20),"fields",Mint);
            Text(new Rect(x+49,y,207,39),"Fertility",16,Paper);
            Switch(new Rect(row.xMax-45,y+9,36,21),showFertility);
            float score=hoverOnMap?map.Fertility(hoveredPoint):-1;
            Text(new Rect(x+21,y+42,88,27),score<0?"Soil quality":$"{score:0} / 100",13,Muted);
            Text(new Rect(x+101,y+42,30,27),"Low",12,Muted);
            for(int i=0;i<SoilColors.Length;i++)Fill(new Rect(x+133+i*20,y+50,20,11),SoilColors[i]);
            Text(new Rect(x+262,y+42,40,27),"High",12,Muted);
        }

        void DrawOptions()
        {
            Frame(optionsPanel);
            float x=optionsPanel.x+10,y=optionsPanel.y+10;
            Text(new Rect(x+11,y,200,24),"WORKSHOP",12,Muted,bold:true);
            y+=28;
            if(Row("map","New world",!session.IsGuest&&!session.IsHost))
            {
                FinishStroke();
                OpenWorldSetup();
            }
            if(map.IsProcedural&&Row("pin","Copy world code"))
            {
                GUIUtility.systemCopyBuffer=map.World.Recipe.Code;
                Notify("Copied  ·  "+map.World.Recipe.Code);
            }
            if(Row("save","Save map",!session.IsGuest))Save();
            if(Row("load","Load map",!session.IsGuest))Load();
            if(hasLegacyDemoSave&&Row("load","Load old boundary demo",!session.IsGuest))Load(true);
            if(Row("target",map.IsProcedural?"Return to start":"Return to coast"))ReturnToCoast();
            if(Row("map","View full region  ·  Home"))FitWorld();
            if(Row("undo","Undo terrain  ·  Ctrl+Z",map.CanUndo&&!session.IsGuest))History(false);
            if(Row("redo","Redo terrain  ·  Ctrl+Y",map.CanRedo&&!session.IsGuest))History(true);
            bool Row(string icon,string label,bool available=true)
            {
                var r=new Rect(x,y,240,40);
                y+=41;
                bool enabled=GUI.enabled;
                GUI.enabled=enabled&&available;
                bool pressed=Hit(r);
                Glyph(new Rect(x+10,r.y+10,20,20),icon,Mint);
                Text(new Rect(x+45,r.y,190,40),label,15,Paper);
                GUI.enabled=enabled;
                if(pressed)CloseMenus();
                return pressed;
            }
        }

        void TogglePause()
        {
            if(session.IsGuest)return;
            FinishStroke();
            if(Clock.Speed==0)session.SetSimulationSpeed(previousSpeed);
            else
            {
                previousSpeed=Clock.Speed;
                session.SetSimulationSpeed(0);
            }
        }

        static readonly int[] Rates={0,1,3,5,10};
        void DrawSimulationSpeed()
        {
            Frame(simulationControls);
            float x=simulationControls.x,y=simulationControls.y;
            Glyph(new Rect(x+17,y+14,23,23),"sun",Warm);
            string label=Clock.Speed==0?"Paused":session.IsGuest?"Host speed":"Session time";
            Text(new Rect(x+49,y+11,116,29),label,15,Clock.Speed==0?Warm:Paper,bold:true);
            long seconds=(long)Clock.Seconds;
            Text(new Rect(x+159,y+11,100,29),$"{seconds/3600:00}:{seconds/60%60:00}:{seconds%60:00}",
                15,Muted,TextAnchor.MiddleRight);
            Fill(new Rect(x+12,y+49,254,44),Well,10);
            bool enabled=GUI.enabled;
            GUI.enabled=enabled&&!session.IsGuest;
            for(int i=0;i<Rates.Length;i++)
            {
                int speed=Rates[i];
                bool selected=speed==Clock.Speed;
                var r=new Rect(x+16+i*50,y+53,47,36);
                if(selected)Fill(r,speed==0?Warm:Mint,7);
                if(Hit(r,speed==0?"Pause or resume  ·  Space":null))
                {
                    if(speed==0)TogglePause();
                    else session.SetSimulationSpeed(speed);
                }
                if(speed==0)Glyph(new Rect(r.x+14,r.y+9,18,18),"pause",selected?Ink:Paper);
                else Text(r,speed+"×",15,selected?Ink:Paper,TextAnchor.MiddleCenter,true);
            }
            GUI.enabled=enabled;
        }
    }
}
