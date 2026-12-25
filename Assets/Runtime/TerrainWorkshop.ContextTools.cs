using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        Rect contextRow,contextSettings;
        bool farmInspectorClosed;
        GUIStyle sliderThumb;
        float ContextToolsTop=>contextSettings.height>0?contextSettings.y:contextRow.y;
        const int CityCellWidth=125,LandmarkCellWidth=168;
        const int CityRowWidth=(int)CityTool.OneWorldTradeCenter*CityCellWidth+LandmarkCellWidth;

        void LayoutContextTools(float w,float zoomLeft)
        {
            // The visible strips are also the hit masks. Map space around them stays interactive.
            float width=activeTab switch {2=>waterTool?524:282,3=>CityRowWidth,4=>388,MeasureTab=>280,_=>500};
            // Keep the last city button clear of the minimap controls on narrow screens.
            float left=Mathf.Min((w-width)*.5f,zoomLeft-6-width);
            contextRow=new Rect(left,toolbar.y-37,width,32);
            boundaryReservations.Add(contextRow);
            contextSettings=inspector=default;
            if(activeTab==3&&cityTool==CityTool.OneWorldTradeCenter)return;
            if(activeTab==3&&cityTool==CityTool.Rural)
            {
                contextSettings=new Rect((w-625)*.5f,contextRow.y-37,625,32);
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
            inspector=new Rect(Edge,TopHeight+Edge,300,activeTab==3?(cityTool==CityTool.Directory?362:326):pinnedFarm!=null?445:253);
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
                case MeasureTab:MeasureTools();break;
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
            Tool(CityTool.Factory,"Food processor","Processes imported inputs and sells packaged food locally or to an external market");
            Tool(CityTool.Plaza,"Processing hub","Larger food processor in the same industrial chain");
            Tool(CityTool.Grocery,"Grocery store","Sells packaged food to households in its connected market; hires as demand rises");
            Tool(CityTool.Rural,"Rural homes","Place a home in the countryside or on the outskirts of town");
            Tool(CityTool.OneWorldTradeCenter,"One World Trade Center","Place a landmark on clear, level land beside a local road  ·  84 × 84 m");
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
            if(cityTool==CityTool.Directory&&inspector.height>326)
            {
                var row=new Rect(inspector.x+1,inspector.y+326,inspector.width-2,35);
                Fill(row,Well);
                if(Segment(row,"Government directory  ·  G",icon:"crest"))OpenGovernment();
            }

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
                int width=tool==CityTool.OneWorldTradeCenter?LandmarkCellWidth:CityCellWidth;
                if(!Segment(ToolCell((int)tool*CityCellWidth,width),label,active,tip:tip))return;
                selectedBlockPoint=null;
                SelectArea(null);
                cityTool=tool;
                nextIndustryPreview=0;
            }
        }

        FarmSimulation.Farm pinnedFarm,joiningFarm;
        FarmSimulation.Plot pinnedField;
        bool confirmDivide;
        float nextFarmSummary;
        (double acres,int wheat,int pasture,int orchard,int woodland,int farms,int manager,int groupSize) farmSummary;

        void UpdateFarmSummary()
        {
            // Several IMGUI events run per frame. Count regional totals and
            // members of the selected group at most twice per second.
            int manager=pinnedFarm?.OperatorId??0;
            if(Time.unscaledTime<nextFarmSummary&&manager==farmSummary.manager&&
                map.Farms.Farms.Count==farmSummary.farms)return;
            nextFarmSummary=Time.unscaledTime+.5f;
            farmSummary=default;
            farmSummary.manager=manager;
            farmSummary.farms=map.Farms.Farms.Count;
            foreach(var holding in map.Farms.Farms.Values)
            {
                farmSummary.acres+=holding.HoldingAcres;
                farmSummary.wheat+=holding.WheatCount;farmSummary.pasture+=holding.PastureCount;
                farmSummary.orchard+=holding.OrchardCount;farmSummary.woodland+=holding.WoodlandCount;
                if(holding.OperatorId==manager)farmSummary.groupSize++;
            }
        }

        void ClearFarmPin()
        {
            pinnedFarm=joiningFarm=null;
            pinnedField=null;
            confirmDivide=false;
            nextFarmSummary=0;
        }

        void ValidateFarmPin()
        {
            if(pinnedFarm==null)return;
            if(!map.Farms.Farms.TryGetValue(pinnedFarm.Id,out var farm)||farm!=pinnedFarm)
            {ClearFarmPin();return;}
            if(pinnedField!=null&&(!farm.byId.TryGetValue(pinnedField.Record.id,out var current)||current!=pinnedField))
            {pinnedField=null;confirmDivide=false;}
            if(joiningFarm!=null&&(!map.Farms.Farms.TryGetValue(joiningFarm.Id,out var source)||source!=joiningFarm))
                joiningFarm=null;
        }

        void PinFarm(FarmSimulation.Farm farm,FarmSimulation.Plot field=null)
        {
            if(activeTab!=4||collapsed)ChooseTab(4);
            selectedBlockPoint=null;
            SelectArea(null);
            farmInspectorClosed=false;
            pinnedFarm=farm;
            pinnedField=field;
            confirmDivide=false;
        }

        void PickFarm()
        {
            var farm=hoverOnMap?map.Farms.At(hoveredPoint):null;
            if(farm!=null)
            {
                var field=map.Farms.PlotAt(hoveredPoint);
                PinFarm(farm,field?.Owner==farm?field:null);
                return;
            }
            // At regional zoom a four-pixel homestead marker can cover many
            // square kilometres. Resolve the nearest displayed marker on click.
            if(farmOverlay&&range>=2500&&(pitch>=54||range>EditDistance))
            {
                float best=8*8;
                foreach(var candidate in map.Farms.Farms.Values)
                {
                    var p=candidate.Home;
                    var screen=cameraView.WorldToScreenPoint(p.RelativeTo(origin,map.NaturalHeight(p.X,p.Z)));
                    if(screen.z<=cameraView.nearClipPlane)continue;
                    float d=((Vector2)(screen-Input.mousePosition)).sqrMagnitude;
                    if(d<best){best=d;farm=candidate;}
                }
            }
            if(farm!=null)PinFarm(farm);
            else if(joiningFarm==null)ClearFarmPin();
        }

        bool RemoteFarm(FarmSimulation.Farm farm)
        {
            if(!map.Roads.Roads.TryGetValue(farm.AccessRoad,out var road))return false;
            // The last leg into the yard can be an ordinary gravel driveway.
            return road.Road.farmConnector||map.Roads.Roads.TryGetValue(road.Road.startRoadId,out var upstream)
                &&upstream.Road.farmConnector;
        }

        void VisitFarm(bool remote)
        {
            FarmSimulation.Farm first=null,next=null;
            int current=pinnedFarm?.Id??0;
            foreach(var farm in map.Farms.Farms.Values)
            {
                if(remote&&!RemoteFarm(farm))continue;
                if(first==null||farm.Id<first.Id)first=farm;
                if(farm.Id>current&&(next==null||farm.Id<next.Id))next=farm;
            }
            next??=first;
            if(next==null){Notify(remote?"No farms with remote access roads yet.":"No farms in the region yet.");return;}
            PinFarm(next);
            FocusFarm(next);
        }

        void FocusFarm(FarmSimulation.Farm farm)
        {
            // Fit the whole property in the space beside the readout, including
            // long narrow properties and fields across the road from the yard.
            pitch=74;heading=-12;
            var rotate=Quaternion.Euler(0,-heading,0);
            var bounds=new Bounds(Vector3.zero,new Vector3(32,0,32));
            foreach(var field in farm.Fields)
                foreach(var vertex in field.Outline)bounds.Encapsulate(rotate*vertex.Point.RelativeTo(farm.Home,0));
            float view=2*Mathf.Tan(cameraView.fieldOfView*.5f*Mathf.Deg2Rad);
            float width=cameraView.aspect*view;
            float left=Mathf.Min(.4f,330*uiScale/Screen.width);
            range=Mathf.Clamp(Mathf.Max((bounds.size.x+48)/((.89f-left)*width),
                (bounds.size.z+48)/(.64f*view)),520,14000);
            SetFocus(farm.Home.X,farm.Home.Z);
            Move(bounds.center.x-range*width*left*.45f,bounds.center.z-range*view*.065f);
        }

        void FarmTools()
        {
            if(Segment(ToolCell(0,100),"Inspect",inspector.height>0,tip:"Click a farmhouse or field to pin it"))
            {
                ClearFarmPin();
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
            var farm=pinnedFarm??hoveredFarm;
            if(IconButton(new Rect(x+w-31,y+2,28,28),"close","Close farm details"))
            {
                ClearFarmPin();
                farmInspectorClosed=true;
                return;
            }
            if(pinnedFarm!=null)
            {
                if(IconButton(new Rect(x+w-62,y+2,28,28),"pin","Center on farm"))FocusFarm(farm);
                if(Segment(new Rect(x+w-134,y+2,70,28),"Unpin")){ClearFarmPin();return;}
            }
            Text(new Rect(x+12,y,w-150,34),farm==null?"REGIONAL FARMS":$"FARM {farm.Id}",14,Accent,bold:true);
            Fill(new Rect(x+1,y+34,w-2,33),Well);
            if(Segment(new Rect(x+1,y+34,149,33),pinnedFarm==null?"Visit farm":"Next farm",icon:"farms",
                tip:"Cycle through the region's farms")){VisitFarm(false);return;}
            if(Segment(new Rect(x+150,y+34,149,33),"Remote farm",tip:"Visit a farm with its own rural connection"))
            {VisitFarm(true);return;}
            UpdateFarmSummary();
            if(Event.current.type==EventType.Repaint)
            {
                if(farm==null)
                {
                    Row(0,"Farms",farmSummary.farms.ToString("N0"),Accent);
                    Row(1,"Total land",$"{farmSummary.acres:N1} ac");
                    Row(2,"Wheat fields",farmSummary.wheat.ToString("N0"));
                    Row(3,"Pastures",farmSummary.pasture.ToString("N0"));
                    Row(4,"Orchards",farmSummary.orchard.ToString("N0"));
                    Row(5,"Wooded plots",farmSummary.woodland.ToString("N0"));
                }
                else
                {
                    Row(0,"Total land",$"{farm.HoldingAcres:N1} ac",Accent);
                    Land(1,FarmLand.Wheat,farm.WheatCount);
                    Land(2,FarmLand.Pasture,farm.PastureCount);
                    Land(3,FarmLand.Orchard,farm.OrchardCount);
                    Land(4,FarmLand.Woodland,farm.WoodlandCount);
                    Row(5,"Yard and verge",$"{farm.YardAcres+farm.Area(FarmLand.Verge):N2} ac");
                }
                if(pinnedFarm==null)
                    Text(new Rect(x+10,y+218,w-20,33),"Click a farm or field to pin its details",13,Muted,TextAnchor.MiddleCenter);
                else
                {
                    var access=map.Farms.AccessFor(farm);
                    string road=access.YardConnected?RemoteFarm(farm)?"Gravel connector":"Road access":"No road access";
                    Row(6,road,$"{access.Reachable} / {access.Working} plots reached",access.Complete?Mint:Warm);
                    Row(7,farmSummary.groupSize>1?$"Operator  ·  {farmSummary.groupSize} farms":"Operator",$"Farm {farm.OperatorId}");
                    Row(8,pinnedField==null?"Select a field":$"{pinnedField.Record.land} {pinnedField.Record.id}",
                        pinnedField==null?"Click on the map":$"{pinnedField.Acres:N1} ac",pinnedField==null?Muted:Accent);
                }
            }
            if(pinnedFarm!=null)FarmActions(x+1,y+293,w-2);
            if(pinnedFarm!=null&&inspector.height>409)
            {
                var point=pinnedField?.Center??pinnedFarm.Home;
                var row=new Rect(x+1,y+409,w-2,35);
                Fill(row,Well);
                if(Hit(row,"Inspect local government at the "+(pinnedField==null?"farmhouse":"field center")))
                {InspectGovernment(point);return;}
                Text(new Rect(x+12,row.y,88,35),"Government",13,Muted);
                if(Event.current.type==EventType.Repaint)
                    Text(new Rect(x+100,row.y,w-112,35),Government.At(point).Authority,13,Accent,TextAnchor.MiddleRight,true);
            }

            void Land(int row,FarmLand land,int count)=>Row(row,$"{land}  ·  {count:N0}",$"{farm.Area(land):N1} ac");
            void Row(int index,string label,string value,Color? color=null)
            {
                float top=y+68+index*25;
                Fill(new Rect(x+1,top,w-2,1),Line);
                Text(new Rect(x+12,top,132,25),label,13,Paper);
                Text(new Rect(x+145,top,w-157,25),value,13,color??Muted,TextAnchor.MiddleRight);
            }
        }

        void FarmActions(float x,float y,float w)
        {
            Fill(new Rect(x,y,w,33),Well);
            if(session.IsGuest)
            {
                Text(new Rect(x,y,w,33),"The host manages farms",13,Muted,TextAnchor.MiddleCenter);
                return;
            }
            var left=new Rect(x,y,w*.55f,33);
            var right=new Rect(left.xMax,y,w-left.width,33);
            var farm=pinnedFarm;
            if(joiningFarm!=null)
            {
                bool different=joiningFarm.OperatorId!=farm.OperatorId;
                if(different&&Segment(left,$"Join operator {farm.OperatorId}",true))
                {
                    if(session.SetFarmOperator(joiningFarm.Id,farm.Id,out var message))joiningFarm=null;
                    nextFarmSummary=0;
                    Notify(message);
                    return;
                }
                if(!different)Text(left,"Choose another farm",13,Muted,TextAnchor.MiddleCenter);
                if(Segment(right,"Cancel")){joiningFarm=null;return;}
                Help(different?$"Farm {joiningFarm.Id} will join operator {farm.OperatorId}.":"Use Next farm or click another farm.",
                    "Both farms retain their yards and fields.");
                return;
            }
            if(confirmDivide)
            {
                if(Segment(left,"Confirm division",true))
                {
                    if(session.TryDivide(farm.Id,pinnedField.Record.id,out var message))
                        PinFarm(map.Farms.At(pinnedField.Center)??farm);
                    confirmDivide=false;
                    Notify(message);
                    return;
                }
                if(Segment(right,"Cancel")){confirmDivide=false;return;}
                Help("Move the pinned field to a new farm?","It needs room for a yard and road access.");
                return;
            }
            if(Segment(left,"Manage together",tip:"Choose another farm on the same road network"))
            {joiningFarm=farm;return;}
            if(farmSummary.groupSize>1)
            {
                if(Segment(right,"Separate",tip:"Leave this group and operate independently"))
                {
                    session.SetFarmOperator(farm.Id,farm.Id,out var message);
                    nextFarmSummary=0;
                    Notify(message);
                }
            }
            else Text(right,"Independent",13,Muted,TextAnchor.MiddleCenter);
            var divide=new Rect(x,y+34,w,33);
            if(pinnedField!=null&&pinnedField.Acres>=5&&
                pinnedField.Record.land is FarmLand.Wheat or FarmLand.Pasture or FarmLand.Orchard)
            {
                if(Segment(divide,"Divide into a new farm",tip:"Review splitting this field off as an independent farm"))
                    confirmDivide=true;
            }
            else Text(divide,"Select a working field of at least 5 acres",13,Muted,TextAnchor.MiddleCenter);
            Help("The new farm needs its own road access.","One working field must remain here.",69);

            void Help(string first,string second,int offset=43)
            {
                Text(new Rect(x,y+offset,w,20),first,12,Muted,TextAnchor.MiddleCenter);
                Text(new Rect(x,y+offset+20,w,20),second,12,Muted,TextAnchor.MiddleCenter);
            }
        }
    }
}
