using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        Rect contextRow,contextSettings;
        bool farmInspectorClosed;
        GUIStyle sliderThumb;
        float ContextToolsTop=>contextSettings.height>0?contextSettings.y:contextRow.y;

        void LayoutContextTools(float w,float h)
        {
            // The visible strips are also the hit masks. Map space around them stays interactive.
            float width=activeTab switch {2=>waterTool?524:282,3=>625,4=>388,_=>500};
            contextRow=new Rect((w-width)*.5f,toolbar.y-37,width,32);
            boundaryReservations.Add(contextRow);
            contextSettings=inspector=default;
            if(activeTab==3&&cityTool==CityTool.Rural)
            {
                contextSettings=new Rect(contextRow.x,contextRow.y-37,width,32);
                boundaryReservations.Add(contextSettings);
                return;
            }
            if(activeTab==0&&editing)
            {
                width=brushMode==BrushMode.Flatten?632:412;
                contextSettings=new Rect((w-width)*.5f,contextRow.y-37,width,32);
                boundaryReservations.Add(contextSettings);
            }

            // The directory and farm readout share the left slot with pinned selection details.
            if(activeTab!=3&&(activeTab!=4||farmInspectorClosed))return;
            if(boundaries.Selected!=null||selectedTown!=0||ShowBlockDetails)return;
            inspector=new Rect(Edge,TopHeight+Edge,activeTab==3?300:236,activeTab==3?326:136);
            boundaryReservations.Add(inspector);
        }

        void DrawContextTools()
        {
            Frame(contextRow);
            switch(activeTab)
            {
                case 0:TerrainTools();break;
                case 2:WaterTools();break;
                case 3:CityTools();break;
                case 4:FarmTools();break;
            }
        }

        // Keep Unity's built-in slider capture and drag behavior, but paint the Signal track.
        float SignalSlider(Rect r,float value,float min,float max)
        {
            if(max<=min)return min;
            sliderThumb??=new GUIStyle(GUIStyle.none){fixedWidth=10};
            float next=GUI.HorizontalSlider(r,value,min,max,GUIStyle.none,sliderThumb);
            float x=r.x+(r.width-10)*Mathf.InverseLerp(min,max,next);
            Fill(new Rect(r.x+5,r.center.y-2,r.width-10,4),Line);
            Fill(new Rect(r.x+5,r.center.y-2,x-r.x,4),Accent);
            Fill(new Rect(x,r.center.y-6,10,12),GUI.enabled&&r.Contains(Event.current.mousePosition)?Paper:Accent);
            return next;
        }

        Rect ToolCell(float left,float width)=>new(contextRow.x+left,contextRow.y,width,contextRow.height);

        void TerrainTools()
        {
            if(Segment(ToolCell(0,84),"Explore",!editing,tip:"Right drag to orbit  ·  Middle drag or WASD to pan  ·  Scroll to zoom"))
                ChooseTab(0);
            for(int i=0;i<BrushIcons.Length;i++)
            {
                var mode=(BrushMode)i;
                if(Segment(ToolCell(84*(i+1),84),mode.ToString(),editing&&brushMode==mode))ChooseBrush(mode);
            }
            bool enabled=GUI.enabled;
            for(int i=0;i<2;i++)
            {
                GUI.enabled=enabled&&!session.IsGuest&&(i==0?map.CanUndo:map.CanRedo);
                if(IconButton(ToolCell(420+i*40,40),i==0?"undo":"redo",i==0?"Undo terrain  ·  Ctrl+Z":"Redo terrain  ·  Ctrl+Y"))
                    History(i==1);
            }
            GUI.enabled=enabled;
            if(editing&&contextSettings.height>0)BrushSettings();
        }

        void BrushSettings()
        {
            Frame(contextSettings);
            float x=contextSettings.x,y=contextSettings.y;
            Text(new Rect(x+11,y,51,32),"Radius",13,Paper);
            radius=SignalSlider(new Rect(x+60,y+5,87,22),radius,24,1600);
            Text(new Rect(x+149,y,52,32),$"{radius:0} m",12,Accent,TextAnchor.MiddleCenter,true);
            Fill(new Rect(x+205,y+1,1,30),Line);
            Text(new Rect(x+216,y,58,32),"Strength",13,Paper);
            strength=SignalSlider(new Rect(x+275,y+5,84,22),strength,.05f,1);
            Text(new Rect(x+359,y,49,32),$"{Mathf.RoundToInt(strength*100)}%",12,Accent,TextAnchor.MiddleCenter,true);
            if(brushMode!=BrushMode.Flatten)return;
            Fill(new Rect(x+411,y+1,1,30),Line);
            Text(new Rect(x+422,y,47,32),"Target",13,Paper);
            GUI.SetNextControlName("height");
            string value=GUI.TextField(new Rect(x+470,y+4,66,24),targetText,10,field);
            if(value!=targetText)
            {
                targetText=value;
                if(float.TryParse(value,out float entered)&&float.IsFinite(entered))
                    targetHeight=Mathf.Clamp(entered,TerrainMap.MinHeight,TerrainMap.MaxHeight);
            }
            Text(new Rect(x+540,y,16,32),"m",12,Muted);
            if(Segment(new Rect(x+557,y,75,32),"Sample",picking,tip:"Pick the target height from the map"))
            {
                GUI.FocusControl(null);
                picking=!picking;
            }
        }

        void WaterTools()
        {
            if(Segment(ToolCell(0,94),"Explore",!waterTool)){FinishStroke();waterTool=false;}
            if(Segment(ToolCell(94,94),"Add water",waterTool))ChooseTab(2);
            if(Segment(ToolCell(188,94),"Test wake",tip:"Preview a boat wake on Cedar Coast"))
            {
                FinishStroke();
                waterTool=false;
                ShowWake();
            }
            if(!waterTool||contextRow.width<=282)return;
            var box=ToolCell(282,242);
            Fill(new Rect(box.x,box.y+1,1,30),Line);
            Text(new Rect(box.x+11,box.y,39,32),"Flow",13,Paper);
            waterRate=SignalSlider(new Rect(box.x+50,box.y+5,93,22),waterRate,300,15000);
            Text(new Rect(box.x+147,box.y,90,32),$"{waterRate:N0} m³/s",12,Accent,TextAnchor.MiddleCenter,true);
            if(box.Contains(Event.current.mousePosition))
            {
                string flow=session.IsGuest?"Water simulated by host":water.ActiveCount==0?"Flow solver idle":
                    water.ActiveCount+" active water tiles";
                GUI.Label(box,new GUIContent("",$"{flow}  ·  Surface updates {waterView.UploadMilliseconds:0.00} ms"),GUIStyle.none);
            }
        }

        void CityTools()
        {
            Tool(CityTool.Directory,"City directory","Compare local demand or visit a settlement");
            Tool(CityTool.Place,"Place city","Choose dry ground. The city can build its own streets and homes.");
            Tool(CityTool.Factory,"Factory","A factory attracts enough households for a town");
            Tool(CityTool.Plaza,"Factory plaza","A factory plaza attracts enough households for a city");
            Tool(CityTool.Rural,"Rural homes","Place a residential property outside city limits");
            if(cityTool==CityTool.Rural&&contextSettings.height>0)
            {
                Frame(contextSettings);
                bool enabled=GUI.enabled;
                GUI.enabled=enabled&&!session.IsGuest;
                Option(RuralLayout.Roadside,"Roadside","Compact home with a short private drive");
                Option(RuralLayout.Deep,"Deep lot","A house set well back in a meadow or wooded property");
                Option(RuralLayout.Rear,"Rear lot","Leave roadside space open beside a narrow access strip");
                Option(RuralLayout.Pair,"Two homes","One property with two homes and separate driveways");
                bool automatic=map.Towns.RuralEnabled;
                if(Segment(new Rect(contextSettings.x+456,contextSettings.y,169,32),"Automatic homes",
                    automatic,automatic?"check":null,"Allow rural homes to grow independently along public roads"))
                    session.SetRuralEnabled(!automatic);
                GUI.enabled=enabled;
                return;
            }
            if(inspector.height<=0)return;
            Frame(inspector);
            DrawTownInspector(inspector.x+12,inspector.y+10,inspector.width-24);

            void Option(RuralLayout layout,string label,string hint)
            {
                var cell=new Rect(contextSettings.x+114*(int)layout,contextSettings.y,114,32);
                if(!Segment(cell,label,ruralLayout==layout,tip:hint))return;
                ruralLayout=layout;
                nextIndustryPreview=0;
            }

            void Tool(CityTool tool,string label,string tip)
            {
                bool active=cityTool==tool&&(tool!=CityTool.Directory||inspector.height>0);
                if(!Segment(ToolCell((int)tool*125,125),label,active,tip:tip))return;
                selectedBlockPoint=null;
                SelectArea(null);
                cityTool=tool;
                nextIndustryPreview=0;
            }
        }

        void FarmTools()
        {
            if(Segment(ToolCell(0,100),"Inspect",inspector.height>0,tip:"Hover over a farmhouse or parcel to inspect it"))
            {
                selectedBlockPoint=null;
                SelectArea(null);
                farmInspectorClosed=false;
            }
            if(Segment(ToolCell(100,128),"Farm parcels",farmOverlay,farmOverlay?"check":null))
                ToggleLayer(2);
            bool enabled=GUI.enabled;
            GUI.enabled=enabled&&!session.IsGuest;
            bool automatic=session.AutomaticFarmsEnabled;
            if(Segment(ToolCell(228,160),"Automatic farms",automatic,automatic?"check":null,"Allow farm growth outside city limits"))
                session.SetAutomaticFarms(!automatic);
            GUI.enabled=enabled;
            if(inspector.height<=0)return;
            Frame(inspector);
            float x=inspector.x,y=inspector.y,w=inspector.width;
            if(IconButton(new Rect(x+w-31,y+2,28,28),"close","Close farm details"))farmInspectorClosed=true;
            if(Event.current.type!=EventType.Repaint)return;
            if(hoveredFarm!=null)
            {
                Text(new Rect(x+12,y,w-48,34),$"FARM {hoveredFarm.Id}",13,Accent,bold:true);
                Row(0,"Area",$"{hoveredFarm.Acres:N0} acres");
                Row(1,"Wheat fields",hoveredFarm.WheatCount.ToString("N0"));
                Row(2,"Wooded plots",hoveredFarm.WoodlandCount.ToString("N0"));
            }
            else
            {
                double acres=0;
                foreach(var farm in map.Farms.Farms.Values)acres+=farm.Acres;
                Text(new Rect(x+12,y,w-48,34),"REGIONAL FARMS",13,Accent,bold:true);
                Row(0,"Farms",map.Farms.Farms.Count.ToString("N0"));
                Row(1,"Area",$"{acres:N0} acres");
                Row(2,"Growth",automatic?"Automatic":"Off");
            }

            void Row(int index,string label,string value)
            {
                float top=y+34+index*33;
                Fill(new Rect(x+1,top,w-2,1),Line);
                Text(new Rect(x+12,top,100,33),label,13,Paper);
                Text(new Rect(x+112,top,w-124,33),value,13,Muted,TextAnchor.MiddleRight);
            }
        }
    }
}
