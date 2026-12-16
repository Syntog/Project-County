using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        static readonly string[] LabViews={"Lots","Access","Houses"};
        static readonly string[] LabTabs={"Layout","Roads","Checks","Files"};
        int labTab,labMode,labRoadPage,labFilePage;
        Rect labPanel,labLegend;
        string labName="";
        string[] labFiles=Array.Empty<string>();
        GUIStyle labNameStyle;

        void LayoutBlockLab(float w,float h)
        {
            inspector=default;
            labPanel=new Rect(w-Edge-372,TopHeight+Edge,372,Mathf.Min(698,h-TopHeight-Edge*2));
            labLegend=new Rect(Edge,h-Edge-38,labPanel.x-2*Edge,38);
            statusRect=new Rect(Edge,labLegend.y-38,labLegend.width,30);
            boundaryReservations.Add(labPanel);
            boundaryReservations.Add(labLegend);
        }

        bool LabButton(Rect rect,string label,bool selected=false,bool enabled=true,string icon=null)
        {
            var before=GUI.enabled;
            GUI.enabled=before&&enabled;
            Fill(rect,Well);
            bool pressed=Segment(rect,label,selected,icon);
            if(!GUI.enabled)Fill(rect,new Color(.09f,.10f,.13f,.54f));
            GUI.enabled=before;
            return pressed;
        }

        void DrawBlockLab()
        {
            Fill(banner,Surface);
            Glyph(new Rect(0,0,16,TopHeight),"stripe",Accent);
            Text(new Rect(25,0,58,40),"DEBUG",14,Accent,bold:true);
            Fill(new Rect(88,11,1,18),Border);
            Text(new Rect(102,0,245,40),"BLOCK DEVELOPMENT LAB",16,Paper,bold:true);
            float start=banner.width-622;
            for(int i=0;i<3;i++)
                if(Segment(new Rect(start+i*88,0,88,40),LabViews[i],labMode==i))labMode=i;
            if(Segment(new Rect(start+264,0,110,40),"Fit block",false,"target"))FocusLabBlock();
            if(Segment(new Rect(start+374,0,143,40),"F9   Capture",false,"save")&&!capture.Busy)RequestReport();
            if(Segment(new Rect(start+517,0,105,40),"Exit",false,"close")){CloseBlockLab();return;}
            Fill(new Rect(0,39,banner.width,1),Border);
            var visible=LabVisible;
            var settings=visible?.Settings??labSettings;
            bool pinned=labShowPin;
            float x=labPanel.x+16,y=labPanel.y,w=labPanel.width-32;
            Frame(labPanel);
            DrawLabMetrics(x,y,w,visible);
            y+=126;
            for(int i=0;i<4;i++)
                if(LabButton(new Rect(x+i*w/4,y,w/4,32),LabTabs[i],labTab==i)&&i!=labTab)
                {
                    labTab=i;
                    GUI.FocusControl(null);
                    if(i==3)RefreshLabFiles();
                }
            y+=46;
            labRoadHover=null;
            bool before=GUI.enabled;
            GUI.enabled=before&&(!pinned||labTab>=2);
            switch(labTab)
            {
                case 0: DrawLabSliders(x,y,w,pinned?settings:labSettings);break;
                case 1: DrawLabRoads(x,y,w,settings);break;
                case 2: DrawLabChecks(x,y,w,visible);break;
                case 3: DrawLabFiles(x,y,w);break;
            }
            GUI.enabled=before;
            uiTextFocused=labTab==3&&GUI.GetNameOfFocusedControl()=="lab-name";
            if(labTab!=3)DrawLabCompare(x,labPanel.yMax-92,w);
            DrawLabLegend(visible);
        }

        void DrawLabMetrics(float x,float y,float w,LabTrial trial)
        {
            string block=labSource==null?"Select a block":$"Block {labSource.Face.Key:X8}";
            Text(new Rect(x,y+3,180,34),block,15,Paper,bold:true);
            Text(new Rect(x+170,y+3,w-170,34),labSource==null?"":$"{labSource.Face.Area:N2} ac",15,Accent,TextAnchor.MiddleRight,true);
            Fill(new Rect(x,y+37,w,1),Line);
            var d=trial?.Display;
            Value(0,"PROPOSED",trial==null?"—":trial.Block.Lots.Count+" lots",Large);
            Value(122,"COVERED",trial==null?"—":$"{trial.Coverage:F1}%",Paper);
            Value(236,"UNUSED",trial==null?"—":$"{d.Blocked+d.Available:N2} ac",Gold);
            Fill(new Rect(x,y+105,w,6),Line);
            float end=x;
            if(d!=null)
            {
                Bar(d.Used,Good);Bar(d.Reserved,Large);Bar(d.Available,Gold);Bar(d.Blocked,AccessLimited);
            }
            void Value(float left,string label,string value,Color color)
            {
                Text(new Rect(x+left,y+45,109,21),label,11,Muted,bold:true);
                Text(new Rect(x+left,y+65,110,31),value,19,color,bold:true);
            }
            void Bar(double acres,Color tint)
            {
                float width=(float)(w*acres/Math.Max(.0001,trial.Block.Face.Area));
                Fill(new Rect(end,y+105,width,6),tint);
                end+=width;
            }
        }

        void DrawLabSliders(float x,float y,float w,BlockLabSettings s)
        {
            bool changed=false;
            Text(new Rect(x,y,134,30),"Acreage target",14,Paper,bold:true);
            if(LabButton(new Rect(x+140,y,100,30),"Local phase",s.autoAcres)&&!s.autoAcres){s.autoAcres=true;changed=true;}
            if(LabButton(new Rect(x+240,y,100,30),"Manual",!s.autoAcres)&&s.autoAcres){s.autoAcres=false;changed=true;}
            y+=37;
            Text(new Rect(x,y,w,19),s.autoAcres?"Use the fallback outside city limits.":"Aim for this acreage wherever the lot fits.",13,Muted);
            y+=22;
            Slider(s.autoAcres?"Fallback area":"Target area",ref s.acres,.25f,40,.25f,$"{s.acres:F2} ac",true);
            Slider("Size variation",ref s.variation,0,1,.01f,$"{s.variation*100:F0}%");
            Slider("Depth / width",ref s.aspect,.5f,6,.05f,$"{s.aspect:F2}×");
            Slider("Setback",ref s.setback,0,400,1,$"{s.setback:F0} ft");
            Slider("Setback variation",ref s.setbackVariation,0,1,.01f,$"{s.setbackVariation*100:F0}%");
            Slider("Rear lot chance",ref s.rearChance,0,1,.01f,$"{s.rearChance*100:F0}%");
            Text(new Rect(x,y,w,21),"Rear lots are tried only where a driveway fits.",13,Muted);
            y+=34;
            Fill(new Rect(x,y,w,1),Line);
            y+=13;
            Text(new Rect(x,y,145,32),$"Seed   {s.seed}",14,Paper,bold:true);
            if(LabButton(new Rect(x+146,y,103,32),"New seed"))
            {
                s.seed=unchecked(s.seed+1);changed=true;
            }
            if(LabButton(new Rect(x+257,y,83,32),"Reset"))
            {
                labSettings=new BlockLabSettings();changed=true;
            }
            if(changed)ScheduleLabTrial();

            void Slider(string label,ref float value,float lo,float hi,float step,string shown,bool log=false)
            {
                Text(new Rect(x,y,122,36),label,13,Paper);
                var bar=new Rect(x+124,y+7,145,22);
                // A log scale keeps sub-acre lots reachable on the same track as 40 acres.
                float input=log?Mathf.Log(value):value;
                float raw=log?SignalSlider(bar,input,Mathf.Log(lo),Mathf.Log(hi)):SignalSlider(bar,value,lo,hi);
                if(raw!=input)
                {
                    float next=Mathf.Clamp(Mathf.Round((log?Mathf.Exp(raw):raw)/step)*step,lo,hi);
                    if(next!=value){value=next;changed=true;}
                }
                Text(new Rect(x+267,y,73,36),shown,13,Accent,TextAnchor.MiddleRight,true);
                y+=36;
            }
        }

        void DrawLabRoads(float x,float y,float w,BlockLabSettings settings)
        {
            Text(new Rect(x,y,w,23),"NEW DRIVEWAY ACCESS",13,Accent,bold:true);
            Text(new Rect(x,y+25,w,22),"Hover to locate a road. Click to allow or exclude it.",13,Muted);
            y+=59;
            if(labRoads.Count==0)
            {
                Text(new Rect(x,y,w,26),labSource==null?"Select an enclosed block.":"No roads can serve new lots here.",14,Paper);
                return;
            }
            int count=(int)((labPanel.yMax-146-y)/36);
            var ids=new List<int>(settings.excludedRoads);
            bool changed=false;
            for(int i=0;i<count&&i+labRoadPage*count<labRoads.Count;i++)
            {
                var road=labRoads[i+labRoadPage*count].Road;
                bool included=!ids.Contains(road.id);
                var row=new Rect(x,y+i*36,w,34);
                Fill(row,Well);
                if(row.Contains(Event.current.mousePosition))labRoadHover=road.id;
                if(Hit(row))
                {
                    if(included)ids.Add(road.id);else ids.Remove(road.id);
                    changed=true;
                }
                Switch(new Rect(x+8,row.y+9,16,16),included);
                Text(new Rect(x+36,row.y,183,34),$"#{road.id}    {road.type}",13,Paper);
                Text(new Rect(x+228,row.y,102,34),included?"Allowed":"Excluded",13,included?Good:Bad,TextAnchor.MiddleRight);
            }
            float bottom=labPanel.yMax-140;
            if(LabButton(new Rect(x,bottom,111,31),"Allow all")){ids.Clear();changed=true;}
            LabPages(x+134,bottom,ref labRoadPage,labRoads.Count,count);
            if(changed){labSettings.excludedRoads=ids.ToArray();ScheduleLabTrial();}
        }

        void LabPages(float x,float y,ref int page,int length,int count)
        {
            int pages=Math.Max(1,(length+count-1)/count);
            page=Mathf.Clamp(page,0,pages-1);
            if(pages<=1)return;
            if(LabButton(new Rect(x,y,61,31),"Prev",false,page>0))page--;
            Text(new Rect(x+61,y,84,31),$"{page+1} / {pages}",13,Muted,TextAnchor.MiddleCenter);
            if(LabButton(new Rect(x+145,y,61,31),"Next",false,page+1<pages))page++;
        }

        void DrawLabChecks(float x,float y,float w,LabTrial trial)
        {
            if(trial==null)
            {
                Text(new Rect(x,y,w,23),labProblem??(labSource==null?"Select a block to check the results.":"Checking properties…"),14,Muted);
                return;
            }
            var d=trial.Display;var check=trial.Diagnostics;
            Text(new Rect(x,y,w,23),"LAND USE",13,Accent,bold:true);
            y+=26;
            Row("Existing homes and farms",$"{d.Used:N2} ac",Good);
            Row("Proposed lots",$"{d.Reserved:N2} ac",Large);
            Row("Unused near roads",$"{d.Available:N2} ac",Gold);
            Row("Narrow or isolated",$"{d.Blocked:N2} ac",AccessLimited);
            Row("Invalid geometry",d.Issues.ToString(),d.Issues==0?Good:Bad);
            Row("Missing access",d.Missing.ToString(),d.Missing==0?Good:Bad);
            Fill(new Rect(x,y+7,w,1),Line);
            y+=16;
            Text(new Rect(x,y,w,23),"ALL FITTING ATTEMPTS",13,Accent,bold:true);
            y+=25;
            Row("Sites or groups tested",check.attempts.ToString(),Paper);
            Row("Unavailable site",check.failedSite.ToString(),Paper);
            Row("Insufficient dimensions",check.failedSize.ToString(),Paper);
            Row("Fit or terrain",check.failedFit.ToString(),Paper);
            Row("Failed rear group",check.failedAccess.ToString(),Paper);
            Text(new Rect(x,y+6,w,23),check.message??"Attempts include alternate road orders.",13,Muted);
            void Row(string label,string value,Color tint)
            {
                Text(new Rect(x,y,202,25),label,14,Paper);
                Text(new Rect(x+204,y,136,25),value,14,tint,TextAnchor.MiddleRight,true);
                y+=25;
            }
        }

        void DrawLabCompare(float x,float y,float w)
        {
            Fill(new Rect(x,y,w,1),Line);
            y+=12;
            if(LabButton(new Rect(x,y,116,32),labPin==null?"Pin as A":"Replace A",false,labResult!=null&&!labShowPin))
            {
                labPin=labResult;
                Notify("A pinned. Change a setting to compare.");
            }
            if(LabButton(new Rect(x+126,y,100,32),"A   Pinned",labShowPin,labPin!=null))labShowPin=true;
            if(LabButton(new Rect(x+226,y,114,32),"B   Current",!labShowPin))labShowPin=false;
            y+=39;
            string summary="Pin this result to compare another layout.";
            if(labPin!=null&&labResult!=null)
            {
                int count=labResult.Block.Lots.Count-labPin.Block.Lots.Count;
                double acres=labResult.Display.Reserved-labPin.Display.Reserved;
                summary=labShowPin?"A is locked. Select B to edit.":$"B vs A     {count:+0;-0;0} lots     {acres:+0.00;-0.00;0.00} planned ac";
            }
            else if(labSteps!=null)summary="Calculating layout…";
            Text(new Rect(x,y,w,25),summary,13,labPin!=null?Accent:Muted,TextAnchor.MiddleCenter);
        }

        void DrawLabLegend(LabTrial trial)
        {
            Frame(labLegend);
            float x=labLegend.x+14,y=labLegend.y;
            if(labSource==null)
                Text(new Rect(x,y,465,38),map.Towns.CurrentBlocks?"Click inside a road loop to preview its properties.":"Tracing enclosed blocks…",14,Paper,bold:true);
            else if(labLot!=null)
            {
                var h=labLot.Home;
                var road=h.parcel;
                string access=road==null?"":$"   ·   Road #{road.roadId}";
                if(road!=null&&labLot.Proposed)access+=$"   ·   {new MapMeasurements(h.Point,road.Access).Feet:N0} ft to road";
                Text(new Rect(x,y,535,38),$"{(labLot.Proposed?"Proposed":"Existing")}   ·   {labLot.Area:N2} ac"+access,14,Paper);
            }
            else if(labMode==2)
                Text(new Rect(x,y,480,38),trial==null?"Preparing preview…":$"{LabHousesBuilt} / {trial.Block.Lots.Count} preview homes     ·     Terrain unchanged",14,Paper);
            else
            {
                Key("Proposed",Large);Key("Existing",Good);Key("Unused",Gold);Key("Isolated",AccessLimited);Key("Invalid",Bad);
            }
            Text(new Rect(labLegend.xMax-240,y,226,38),labSpeed.HasValue?"PREVIEW ONLY    /    PAUSED":"PREVIEW ONLY    /    LIVE SESSION",12,Accent,TextAnchor.MiddleRight,true);
            string hint=null;
            if(Time.unscaledTime<noticeUntil)hint=notice;
            else if(labProblem!=null)hint=labProblem;
            else if(labHover!=null&&labHover!=labSource)hint=$"Select block {labHover.Face.Key:X8}    ·    {labHover.Face.Area:N2} ac";
            else if(labSource==null&&map.Towns.CurrentBlocks&&map.Towns.Blocks.Count==0)hint="No enclosed blocks yet. Connect roads at their junctions to create a loop.";
            else if(trial?.Diagnostics.message!=null)hint=trial.Diagnostics.message;
            else if(labSteps!=null&&!labShowPin)hint="Fitting properties…";
            if(!string.IsNullOrEmpty(hint))
            {
                var r=statusRect;
                r.width=Mathf.Min(r.width,TextWidth(hint,14)+30);
                Frame(r);
                Text(new Rect(r.x+13,r.y,r.width-24,r.height),hint,14,Paper);
            }
            void Key(string label,Color color)
            {
                Fill(new Rect(x,y+14,10,10),color);
                Text(new Rect(x+16,y,84,38),label,13,Paper);
                x+=94;
            }
        }

        string LabKey=>labSource?.Face.Key.ToString("X8");
        string LabWorld=>map.World?.Recipe.Code??map.Jurisdictions.MapId;

        void DrawLabFiles(float x,float y,float w)
        {
            Text(new Rect(x,y,w,20),labShowPin?"SAVE OR SHARE    /    A   PINNED":"SAVE OR SHARE",13,Accent,bold:true);
            var fieldBox=new Rect(x,y+29,w,33);
            Fill(fieldBox,Well);Outline(fieldBox,Border);
            labNameStyle??=new GUIStyle(GUIStyle.none){font=interfaceFont,fontSize=14,alignment=TextAnchor.MiddleLeft,
                padding=new RectOffset(9,9,0,0),clipping=TextClipping.Clip,normal={textColor=Paper},focused={textColor=Paper}};
            GUI.SetNextControlName("lab-name");
            labName=GUI.TextField(fieldBox,labName,40,labNameStyle);
            if(labName.Length==0&&GUI.GetNameOfFocusedControl()!="lab-name")
                Text(new Rect(x+9,y+29,w-15,33),"File name  ·  defaults to date and time",13,Muted);
            y+=71;
            if(LabButton(new Rect(x,y,165,33),"Save preset",false,true,"save"))SaveLabFile(false);
            if(LabButton(new Rect(x+174,y,166,33),"Export report",false,LabVisible!=null,"expand"))SaveLabFile(true);
            Text(new Rect(x,y+39,w,21),"Presets save settings. Reports add the block,",13,Muted);
            Text(new Rect(x,y+59,w,21),"roads, lot boundaries, homes and checks.",13,Muted);
            y+=93;
            Fill(new Rect(x,y,w,1),Line);
            y+=11;
            Text(new Rect(x,y,190,27),"IMPORT SETTINGS",13,Accent,bold:true);
            if(LabButton(new Rect(x+246,y,94,27),"Refresh"))RefreshLabFiles();
            y+=33;
            Text(new Rect(x,y,w,21),"Click a file to load its settings on this block.",13,Muted);
            y+=28;
            int count=Math.Max(1,(int)((labPanel.yMax-107-y)/32));
            if(labFiles.Length==0)Text(new Rect(x,y,w,29),"No JSON files in the Block Lab folder yet.",13,Muted);
            for(int i=0;i<count&&i+labFilePage*count<labFiles.Length;i++)
            {
                string file=labFiles[i+labFilePage*count];
                var row=new Rect(x,y+i*32,w,30);
                Fill(row,Well);
                if(Hit(row))LoadLabFile(file);
                Text(new Rect(x+9,row.y,w-18,30),Path.GetFileNameWithoutExtension(file),13,Paper);
            }
            float bottom=labPanel.yMax-103;
            if(LabButton(new Rect(x,bottom,123,31),"Open folder",false,true,"load"))
            {
                try
                {
                    Directory.CreateDirectory(BlockLabFiles.Folder);
                    Application.OpenURL(new Uri(BlockLabFiles.Folder).AbsoluteUri);
                }
                catch(Exception){Notify("Could not open the Block Lab folder in Documents.");}
            }
            LabPages(x+134,bottom,ref labFilePage,labFiles.Length,count);
            Fill(new Rect(x,bottom+43,w,1),Line);
            if(LabButton(new Rect(x,bottom+56,165,31),"Copy preset"))
            {
                GUIUtility.systemCopyBuffer=BlockLabFiles.PresetJson(LabVisible?.Settings??labSettings,LabKey);
                Notify("Copied settings as JSON");
            }
            if(LabButton(new Rect(x+174,bottom+56,166,31),"Paste JSON"))LoadLabFile(null);
        }

        void RefreshLabFiles()
        {
            labFilePage=0;
            try{labFiles=BlockLabFiles.List();}
            catch(Exception){labFiles=Array.Empty<string>();Notify("Cannot read the Block Lab folder in Documents.");}
        }

        void SaveLabFile(bool report)
        {
            var visible=LabVisible;
            if(report&&visible==null)return;
            try
            {
                var filename=report
                    ?BlockLabFiles.Export(labName,visible.Settings,visible.Diagnostics,visible.Display,visible.Block,LabWorld)
                    :BlockLabFiles.Save(labName,visible?.Settings??labSettings,LabKey);
                Notify("Saved   ·   "+filename);
                RefreshLabFiles();
                GUI.FocusControl(null);
            }
            catch(Exception error){LabFileError(error);}
        }

        void LoadLabFile(string filename)
        {
            try
            {
                string key;
                var settings=filename==null?BlockLabFiles.Parse(GUIUtility.systemCopyBuffer,out key):
                    BlockLabFiles.Load(filename,out key);
                bool reset=key!=LabKey&&settings.excludedRoads.Length!=0;
                if(key!=LabKey)settings.excludedRoads=Array.Empty<int>();
                else settings.excludedRoads=Array.FindAll(settings.excludedRoads,id=>labRoads.Exists(r=>r.Road.id==id));
                labSettings=settings;
                ScheduleLabTrial();
                labTab=0;
                Notify(reset?"Settings loaded. Road exclusions skipped for this block.":"Settings loaded   ·   "+(filename??"Clipboard"));
            }
            catch(Exception error){LabFileError(error);}
        }

        void LabFileError(Exception error)=>Notify(error is InvalidDataException?error.Message:
            "Cannot access this file. Check the Block Lab folder in Documents.");
    }
}
