using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        const int Edge=16,TopHeight=40,MaxStatusWidth=530;
        static readonly Color Paper=new Color32(242,243,245,255);
        static readonly Color Surface=new Color32(28,31,36,253);
        static readonly Color Line=new Color32(68,73,80,255);
        static readonly Color Hover=new Color32(255,255,255,24);
        static readonly Color Well=new Color32(38,42,49,255);
        static readonly Color Border=new Color32(83,88,97,255);
        static readonly Color Mint=new(.53f,.90f,.77f); // cartographic city limits and planning history
        readonly Dictionary<string,Texture2D> hudArt=new();
        readonly Dictionary<int,int> townPopulation=new();
        int residents,previousSpeed=1;
        Rect overlayButton,menuButton,optionsPanel,zoomBar,statusRect;
        bool overlaysOpen,menuOpen,debugMenu,qualityMenu,miniExpanded;
        const string QualityPreference="ProjectCounty.GraphicsQuality";
        static string[] qualityNames;
        static string[] QualityNames=>qualityNames??=QualitySettings.names;

        static void ChooseQuality(int index)
        {
            QualitySettings.SetQualityLevel(index,true);
            // Only explicit menu choices are remembered. Hosts, world codes
            // and saved cameras have no authority over the local renderer.
            PlayerPrefs.SetString(QualityPreference,QualityNames[index]);
            PlayerPrefs.Save();
        }
        GUIStyle hudText;
        readonly GUIContent measuredText=new();
        float statusWidth;
        Font interfaceFont;

        void LoadHudArt()
        {
            // Keep the legacy map and world setup pictograms where Signal has no replacement.
            foreach(var texture in Resources.LoadAll<Texture2D>("Coastline"))
                hudArt[texture.name]=texture;
            foreach(var texture in Resources.LoadAll<Texture2D>("Signal"))
                hudArt[texture.name]=texture;
            if(Array.Exists(Font.GetOSInstalledFontNames(),name=>name=="Bahnschrift"))
                interfaceFont=Font.CreateDynamicFontFromOSFont("Bahnschrift",14);
        }

        // Reserve room for the two inspectors and a square preview, even on a small window.
        static float InterfaceScale()=>Mathf.Min(Screen.width/1280f,Screen.height/750f,
            Mathf.Max(1,Screen.height/960f));

        void Layout()
        {
            float scale=Mathf.Min(Screen.width/1920f,Screen.height/1080f);
            uiScale=Mathf.Min(Mathf.Min(Screen.width/1200f,Screen.height/720f),Mathf.Max(1,scale));
            float w=Screen.width/uiScale,h=Screen.height/uiScale;
            banner=new Rect(0,0,w,TopHeight);
            menuButton=new Rect(w-48,0,48,TopHeight);
            sessionButton=new Rect(w-96,0,48,TopHeight);
            overlayButton=new Rect(sessionButton.x-145,0,145,TopHeight);
            simulationControls=new Rect(overlayButton.x-195,0,195,TopHeight);
            float toolWidth=TabNames.Length*TabWidth;
            toolbar=new Rect(Mathf.Round((w-toolWidth)*.5f),h-Edge-36,toolWidth,36);
            int menuRows=qualityMenu?QualityNames.Length+1:debugMenu?5:map.IsProcedural?10:9;
            optionsPanel=new Rect(w-Edge-256,TopHeight+8,256,36+menuRows*32);
            networkPanel=new Rect(w-Edge-318,TopHeight+8,318,166);
            areaPanel=new Rect(Edge,TopHeight+Edge,300,AreaDetailHeight);

            // Input, label collision checks and painting use the same logical bounds.
            boundaryReservations.Clear();
            boundaryReservations.Add(banner);
            if(labOpen){LayoutBlockLab(w,h);return;}
            boundaryReservations.Add(toolbar);
            inspector=default;
            float top=toolbar.y;
            float miniWidth=Mathf.Clamp(Mathf.Round(w*.11f),146,186);
            const int zoomOffset=35;
            if(!collapsed)
            {
                if(activeTab==1){LayoutRoadTools(w);top=roadFormation.y;}
                else {LayoutContextTools(w,w-Edge-miniWidth-zoomOffset);top=ContextToolsTop;}
            }
            statusRect=new Rect((w-statusWidth)*.5f,top-33,statusWidth,28);
            // Farm hover text must not suppress the map hit that caused it to appear.
            if(statusWidth>0&&(Time.unscaledTime<noticeUntil||editing||roadTool||waterTool||PlacingCityItem||Measuring))
                boundaryReservations.Add(statusRect);
            float miniHeight=Mathf.Round(miniWidth/1.24f);
            navigation=miniExpanded?new Rect(w-Edge-456,top-44-306,456,306):
                new Rect(w-Edge-miniWidth,h-Edge-miniHeight,miniWidth,miniHeight);
            overviewRect=new Rect(navigation.x+4,navigation.y+4,navigation.width-8,navigation.height-8);
            zoomBar=new Rect(navigation.x-zoomOffset,navigation.yMax-86,30,86);
            boundaryReservations.Add(navigation);
            boundaryReservations.Add(zoomBar);
            if(overlaysOpen)LayoutOverlays(w,h);
            if(surveyOpen)
            {
                surveyPanel=new Rect(Edge,overlaysOpen?overlayControls.yMax+8:TopHeight+Edge,298,530);
                boundaryReservations.Add(surveyPanel);
                // The hint vanishes off the row, so the map below it stays interactive.
                surveyHint=new Rect(surveyPanel.x,surveyPanel.yMax+6,surveyPanel.width,28);
            }
            if(menuOpen)boundaryReservations.Add(optionsPanel);
            if(multiplayerOpen)boundaryReservations.Add(networkPanel);
            governmentPanel=default;
            if(governmentOpen)
            {
                RefreshGovernmentRows(map.Jurisdictions.Find(governmentId));
                int rows=Mathf.Clamp(governmentRows.Count,1,5);
                int height=string.IsNullOrWhiteSpace(governmentQuery)?343+rows*GovernmentRow:538;
                governmentPanel=new Rect(Edge,overlaysOpen?overlayControls.yMax+8:TopHeight+Edge,356,height);
                boundaryReservations.Add(governmentPanel);
            }
            else if(ShowBlockDetails||boundaries.Selected!=null||selectedTown!=0)
            {
                var box=areaPanel;
                if(!ReviewingAnnexation&&!DrawingExpansion&&boundaries.Selected!=null)box.height+=36;
                boundaryReservations.Add(box);
            }
        }

        bool OnInterface(Vector2 point)=>OnFixedInterface(point)||(!labOpen&&!Measuring&&!DrawingExpansion&&boundaries.IsLabel(point));
        bool OnFixedInterface(Vector2 point)
        {
            foreach(var box in boundaryReservations)if(box.Contains(point))return true;
            return false;
        }

        static void Fill(Rect r,Color c,float radius=0)
        {
            if(Event.current.type==EventType.Repaint && r.width>0 && r.height>0)
                GUI.DrawTexture(r,Texture2D.whiteTexture,ScaleMode.StretchToFill,true,0,c,0,radius);
        }

        static void Outline(Rect r,Color color)
        {
            Fill(new Rect(r.x,r.y,r.width,1),color);
            Fill(new Rect(r.x,r.yMax-1,r.width,1),color);
            Fill(new Rect(r.x,r.y+1,1,r.height-2),color);
            Fill(new Rect(r.xMax-1,r.y+1,1,r.height-2),color);
        }

        static void Frame(Rect r)
        {
            if(r.width<=0||r.height<=0)return;
            Fill(new Rect(r.x-1,r.y+2,r.width+2,r.height+1),new Color(0,0,0,.22f));
            Fill(r,Surface);
            Outline(r,Border);
        }

        void Glyph(Rect r,string name,Color color)
        {
            if(Event.current.type!=EventType.Repaint)return;
            if(name=="ruler")
            {
                var ruler=new Rect(r.x,r.y+3,16,10);
                Outline(ruler,color);
                for(int i=1;i<=4;i++)Fill(new Rect(r.x+3*i,ruler.y,1,i%2==0?6:4),color);
                return;
            }
            if(!hudArt.TryGetValue(name,out var image))return;
            GUI.DrawTexture(r,image,ScaleMode.ScaleToFit,true,0,color,0,0);
        }

        void SetTextStyle(int size,bool bold)
        {
            hudText??=new GUIStyle(GUIStyle.none){font=interfaceFont,clipping=TextClipping.Clip,wordWrap=false,richText=false};
            hudText.fontSize=size;
            hudText.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
        }

        float TextWidth(string value,int size,bool bold=false)
        {
            SetTextStyle(size,bold);
            measuredText.text=value;
            return Mathf.Ceil(hudText.CalcSize(measuredText).x);
        }

        void Text(Rect r,string value,int size,Color color,TextAnchor align=TextAnchor.MiddleLeft,bool bold=false)
        {
            if(Event.current.type!=EventType.Repaint)return;
            SetTextStyle(size,bold);
            hudText.alignment=align;
            hudText.normal.textColor=color;
            GUI.Label(r,value,hudText);
        }

        static bool Hit(Rect r,string tip=null)
        {
            if(GUI.enabled&&r.Contains(Event.current.mousePosition))Fill(r,Hover);
            return GUI.Button(r,tip==null?GUIContent.none:new GUIContent("",tip),GUIStyle.none);
        }

        bool IconButton(Rect r,string icon,string tip,bool selected=false)
        {
            if(selected)Fill(r,Accent);
            bool click=Hit(r,tip);
            float size=Mathf.Min(19,Mathf.Round(r.height*.54f));
            Glyph(new Rect(r.center.x-size/2,r.center.y-size/2,size,size),icon,selected?Ink:Paper);
            return click;
        }

        bool Segment(Rect r,string label,bool active=false,string icon=null,string tip=null,float trailing=0)
        {
            Fill(new Rect(r.x,r.y+1,1,r.height-2),Line);
            if(active)Fill(r,Accent);
            bool click=Hit(r,tip);
            if(Event.current.type!=EventType.Repaint)return click;
            Color color=active?Ink:Paper;
            if(icon!=null)
            {
                float offset=Mathf.Max(4,Mathf.Round((r.width-TextWidth(label,13,true)-22-trailing)*.5f));
                Glyph(new Rect(r.x+offset,r.center.y-8,16,16),icon,active?Ink:Muted);
                r.xMin+=offset+22;
                Text(r,label,13,color,bold:true);
            }
            else Text(r,label,13,color,TextAnchor.MiddleCenter,active);
            return click;
        }

        void Switch(Rect r,bool on)
        {
            Fill(r,on?Accent:Line);
            if(on)Glyph(new Rect(r.center.x-8,r.center.y-8,16,16),"check",Ink);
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
            if(!governmentOpen&&HasSeatDirectory&&selectedTown==0&&boundaries.Selected?.Id==town.Limits.Id)
                selectedTown=town.Id;
            // All rural households, including those inside towns, are added once in DrawDashboard.
            int estimate=town.StreetHouseholds*3;
            townPopulation.TryGetValue(town.Id,out int old);
            residents+=estimate-old;
            townPopulation[town.Id]=estimate;
        }

        void DrawDashboard()
        {
            Fill(banner,Surface);
            Fill(new Rect(0,banner.yMax-1,banner.width,1),Line);
            Glyph(new Rect(0,0,16,TopHeight),"stripe",Accent);
            var governmentButton=new Rect(15,0,43,TopHeight);
            if(governmentOpen)Fill(governmentButton,Hover);
            if(Hit(governmentButton,"Government directory  ·  G"))ToggleGovernment();
            Glyph(new Rect(24,7,26,26),"crest",Accent);

            float stats=simulationControls.x-238;
            float x=60;
            string name=(map.World?.Recipe.TypeName??"Cedar Coast").ToUpperInvariant();
            var county=hoverOnMap?currentCounty:map.Jurisdictions.CountyAt(focus);
            var state=map.World?.States?.StateFor(county);
            float stateWidth=state==null?0:TextWidth(state.Name,13,true)+24;
            float nameWidth=TextWidth(name,17,true)+15;
            if(nameWidth+stateWidth+260<=stats-x)
            {
                Text(new Rect(x,0,nameWidth,TopHeight),name,17,Paper,bold:true);
                x+=nameWidth;
            }
            if(state!=null)
            {
                Fill(new Rect(x,12,1,16),Line);
                var stateName=new Rect(x+2,0,stateWidth-4,TopHeight);
                if(Hit(stateName,"Open state government"))OpenGovernment(state);
                Text(stateName,state.Name,13,StateLine,TextAnchor.MiddleCenter,true);
                x+=stateWidth;
            }
            var town=map.Towns.At(hoverOnMap?hoveredPoint:focus);
            var city=hoverOnMap?currentCity:map.Jurisdictions.CityAt(focus);
            string countyName=county?.Name??"Outside county limits";
            float placeWidth=Mathf.Min(TextWidth(countyName,13)+28,(stats-x)*.5f);
            Fill(new Rect(x,12,1,16),Line);
            var place=new Rect(x+10,0,placeWidth-12,TopHeight);
            if(county!=null&&Hit(place,"Open county details"))
            {
                if(governmentOpen)BrowseGovernment(null,county,false,false);
                else SelectArea(county.Id);
            }
            Text(place,countyName,13,county!=null&&county==boundaries.Selected?Accent:Muted);
            if(town!=null||city!=null)
            {
                var cityRect=new Rect(x+placeWidth,0,Mathf.Min(stats-x-placeWidth,204),TopHeight);
                bool surveyed=HasSeatDirectory&&town==null&&!string.IsNullOrEmpty(city.CountyId);
                string tip=surveyed?"Inspect surveyed site":"Open city details";
                if(city?.IsCountySeat==true)tip+="  ·  Permanent county seat";
                if(Hit(cityRect,tip))
                {
                    if(governmentOpen)BrowseGovernment(null,town?.Limits??city,false,false);
                    else if(town!=null)SelectTown(town.Id);
                    else SelectArea(city.Id);
                }
                if(surveyed)SiteSymbol(new Vector2(cityRect.x+8,20),6,city.IsCountySeat);
                else Glyph(new Rect(cityRect.x,12,16,16),"pin",Accent);
                Text(new Rect(cityRect.x+21,0,cityRect.width-23,TopHeight),town?.Name??city.Name,13,Paper);
            }
            Readout(stats,120,"money","Unlimited","Treasury  ·  No spending limit in the workshop");
            Readout(stats+120,118,"people",(residents+(map.Farms.Farms.Count+map.Towns.RuralHomes)*3).ToString("N0"),
                "Estimated residents  ·  House or farm 3  ·  Duplex 6  ·  Apartment building 24  ·  Tower 120");

            void Readout(float left,float width,string image,string label,string tip)
            {
                Fill(new Rect(left,0,1,TopHeight),Line);
                Glyph(new Rect(left+13,11,18,18),image,Accent);
                Text(new Rect(left+39,0,width-42,TopHeight),label,14,Paper,bold:true);
                GUI.Label(new Rect(left,0,width,TopHeight),new GUIContent("",tip),GUIStyle.none);
            }
        }

        void CloseMenus()
        {
            menuOpen=debugMenu=qualityMenu=multiplayerOpen=overlaysOpen=miniExpanded=false;
            overlayCategory=-1;
            inspectedState=null;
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
        // Keep the player's soil preference while the survey temporarily
        // takes over the terrain colours.
        bool SoilVisible=>map.IsProcedural&&showFertility&&!cityPhases.enabled&&!(surveyOpen&&surveyTint);
        static readonly string[] LayerIcons={"boundaries","roads","farms","cities","terrain"};
        bool LayerOn(int i)=>i switch {
            0=>boundaries.Visible,1=>roadOverlay,2=>farmOverlay,3=>cityPhases.enabled,4=>contours,_=>PlanningOn(i-5)};

        void ToggleLayer(int i)
        {
            switch(i)
            {
                case 0:
                    boundaries.Visible=!boundaries.Visible;
                    if(!boundaries.Visible&&(map.World?.States==null||boundaries.Selected is {IsCity:false}))
                        SelectArea(null);
                    break;
                case 1:roadOverlay=!roadOverlay;break;
                case 2:farmOverlay=!farmOverlay;break;
                case 3:
                    cityPhases.enabled=!cityPhases.enabled;
                    if(cityPhases.enabled&&surveyOpen)surveyTint=false;
                    break;
                case 4:contours=!contours;break;
                default:TogglePlanning(i-5);break;
            }
        }

        static readonly Color[] SoilColors={new Color32(158,67,38,255),new Color32(222,146,72,255),
            new Color32(248,220,129,255),new Color32(166,194,91,255),new Color32(66,150,86,255),new Color32(13,86,71,255)};

        void DrawUtilities()
        {
            float x=overlayButton.x;
            Fill(new Rect(x,0,1,TopHeight),Line);
            Fill(new Rect(sessionButton.x,0,1,TopHeight),Line);
            Fill(new Rect(menuButton.x,0,1,TopHeight),Line);
            if(overlaysOpen)
            {
                Fill(overlayButton,new Color32(81,64,40,255));
                Fill(new Rect(x,TopHeight-3,overlayButton.width,3),Accent);
            }
            if(Hit(overlayButton,"Map overlays  ·  O"))ToggleOverlays();
            Glyph(new Rect(x+11,11,18,18),"layers",Accent);
            Text(new Rect(x+36,0,75,TopHeight),"OVERLAYS",13,overlaysOpen?Accent:Paper,bold:true);
            int count=ActiveLayerCount();
            if(count>0)Text(new Rect(x+106,0,20,TopHeight),count.ToString(),12,Accent,TextAnchor.MiddleCenter,true);
            Glyph(new Rect(x+125,13,14,14),overlaysOpen?"arrowUp":"arrowDown",Paper);
            if(IconButton(sessionButton,"people",session.IsHost?"Multiplayer  ·  Hosting":session.IsGuest?"Multiplayer  ·  Guest":"Multiplayer",multiplayerOpen||session.IsGuest||session.IsHost))
            {
                FinishStroke();
                bool open=!multiplayerOpen;
                CloseMenus();
                multiplayerOpen=open;
            }
            if(IconButton(menuButton,menuOpen?"close":"menu","Workshop menu",menuOpen))
            {
                bool open=!menuOpen;
                CloseMenus();
                menuOpen=open;
            }
            if(overlaysOpen)DrawOverlays();
            if(menuOpen)DrawOptions();
            if(multiplayerOpen)DrawMultiplayer();
        }

        void DrawOptions()
        {
            Frame(optionsPanel);
            float x=optionsPanel.x,y=optionsPanel.y;
            Text(new Rect(x+12,y,209,34),qualityMenu?"GRAPHICS   /   THIS PC":debugMenu?"DEBUG":"WORKSHOP",13,Accent,bold:true);
            if(IconButton(new Rect(optionsPanel.xMax-31,y+3,27,27),"close","Close menu"))CloseMenus();
            y+=34;
            if(qualityMenu)
            {
                for(int i=0;i<QualityNames.Length;i++)
                    if(Row("layers",QualityNames[i],i==QualitySettings.GetQualityLevel()?"Active":""))
                    {
                        ChooseQuality(i);
                        Notify("Graphics quality   ·   "+QualityNames[i]+"   ·   This PC");
                        return;
                    }
                if(Row("undo","Back to workshop"))menuOpen=true;
                return;
            }
            if(debugMenu)
            {
                if(Row("layers","Block development lab","F8"))OpenBlockLab();
                if(Row("save","Capture report","F9",!capture.Busy))RequestReport();
                if(Row("menu","Report options","Shift+F9",!capture.Busy))OpenDebugOptions();
                if(Row("expand","Split screenshot","F10",!capture.Busy))TakeSplitCapture();
                if(Row("undo","Back to workshop"))menuOpen=true;
                return;
            }
            if(Row("map","New world","",!session.IsGuest&&!session.IsHost))
            {
                FinishStroke();
                OpenWorldSetup();
            }
            if(map.IsProcedural&&Row("pin","Copy world code"))
            {
                GUIUtility.systemCopyBuffer=map.World.Recipe.Code;
                Notify("Copied  ·  "+map.World.Recipe.Code);
            }
            if(Row("save","Save game","Ctrl+S",!session.IsGuest))OpenSaveMenu(SaveMenu.Save);
            if(Row("load","Load game","Ctrl+L",!session.IsGuest))OpenSaveMenu(SaveMenu.Load);
            if(Row("target",map.IsProcedural?"Return to start":"Return to coast"))ReturnToCoast();
            if(Row("map","Full region","Home"))FitWorld();
            if(Row("undo","Undo terrain","Ctrl+Z",map.CanUndo&&!session.IsGuest))History(false);
            if(Row("redo","Redo terrain","Ctrl+Y",map.CanRedo&&!session.IsGuest))History(true);
            if(Row("layers","Graphics quality",QualityNames[QualitySettings.GetQualityLevel()]))qualityMenu=menuOpen=true;
            if(Row("layers","Debug","›"))debugMenu=menuOpen=true;
            bool Row(string icon,string label,string key="",bool available=true)
            {
                var r=new Rect(x+1,y,optionsPanel.width-2,32);
                y+=32;
                Fill(new Rect(r.x,r.y,r.width,1),Line);
                bool enabled=GUI.enabled;
                GUI.enabled=enabled&&available;
                bool pressed=Hit(r);
                Glyph(new Rect(r.x+11,r.y+8,16,16),icon,Muted);
                Text(new Rect(r.x+37,r.y,147,32),label,13,available?Paper:Muted);
                Text(new Rect(r.xMax-77,r.y,65,32),key,12,Muted,TextAnchor.MiddleRight);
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
            Fill(new Rect(simulationControls.x,0,1,TopHeight),Line);
            bool enabled=GUI.enabled;
            GUI.enabled=enabled&&!session.IsGuest;
            long seconds=(long)Clock.Seconds;
            string time=$"  ·  Session  {seconds/3600:00}:{seconds/60%60:00}:{seconds%60:00}";
            if(session.IsGuest)
                GUI.Label(simulationControls,new GUIContent("","Host controls speed"+time),GUIStyle.none);
            for(int i=0;i<Rates.Length;i++)
            {
                int speed=Rates[i];
                bool selected=speed==Clock.Speed;
                var r=new Rect(simulationControls.x+7+37*i,6,34,28);
                if(selected)Fill(r,Accent);
                string tip=speed==0?"Pause or resume  ·  Space":speed+"× speed";
                if(Hit(r,tip+time))
                {
                    if(speed==0)TogglePause();
                    else session.SetSimulationSpeed(speed);
                }
                if(speed==0)Glyph(new Rect(r.x+10,r.y+7,14,14),"pause",selected?Ink:Paper);
                else Text(r,speed+"×",13,selected?Ink:Paper,TextAnchor.MiddleCenter,true);
            }
            GUI.enabled=enabled;
        }
    }
}
