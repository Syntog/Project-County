using System;
using System.Collections.Generic;
using UnityEngine;
using Block=ProjectCounty.Foundation.TownSimulation.Block;
using Timer=System.Diagnostics.Stopwatch;
using Shape=ProjectCounty.Foundation.BlockDisplay.Shape;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        // A trial owns its proposals, measured display and frozen settings together.
        // Neither a half-finished edit nor the pinned comparison can leak into a report.
        sealed class LabTrial
        {
            internal readonly Block Block;
            internal readonly BlockDisplay Display;
            internal readonly BlockLabSettings Settings;
            internal readonly BlockLabDiagnostics Diagnostics=new();
            internal LabTrial(Block source,BlockLabSettings settings)
            {
                Block=new Block{Face=source.Face};
                Display=new BlockDisplay(Block);
                Settings=settings.Copy();
            }
            internal double Coverage=>100*(Display.Used+Display.Reserved)/Math.Max(.0001,Block.Face.Area);
        }

        bool labOpen,labShowPin,labHadPhases;
        int? labSpeed;
        int labRevision;
        float labStart;
        Block labSource,labHover;
        BlockDisplay.Lot labLot;
        RoadBlocks labNetwork;
        BlockLabSettings labSettings=new();
        LabTrial labResult,labPin;
        LabTrial LabVisible=>labShowPin?labPin:labResult;
        IEnumerator<byte> labSteps;
        string labProblem;
        readonly List<RoadNetwork.Path> labRoads=new();
        int? labRoadHover;

        void OpenBlockLab()
        {
            if(labOpen)return;
            if(saveRequest.HasValue||savePreparationSpeed.HasValue){Notify("Finish saving before opening Debug");return;}
            var selected=SelectedBlock;
            CloseMenus();
            CollapseTools();
            ring.enabled=false;
            waterView.Marker(default,origin,0,0,false);
            labOpen=true;
            labHadPhases=cityPhases.enabled;
            cityPhases.enabled=false;
            labTab=0;labMode=0;
            noticeUntil=0;
            if(!session.IsGuest&&!session.IsHost)
            {
                labSpeed=Clock.Speed;
                Clock.SetSpeed(0);
            }
            labNetwork=map.Towns.Network;
            Layout();
            SelectLabBlock(selected);
            session.RecordDebugAction("Opened block development lab");
        }

        void CloseBlockLab()
        {
            if(labSpeed.HasValue)Clock.SetSpeed(labSpeed.Value);
            labSpeed=null;
            if(cityPhases)cityPhases.enabled=labHadPhases;
            labOpen=uiTextFocused=false;
            SelectLabBlock(null);
            labHover=null;labNetwork=null;
            if(Event.current!=null)GUI.FocusControl(null);
        }

        void SelectLabBlock(Block block)
        {
            labSource=block;
            labSettings.excludedRoads=Array.Empty<int>();
            labRoads.Clear();labRoadHover=null;labRoadPage=0;
            if(block!=null)
            {
                foreach(var edge in block.Face.Edges)
                    if(TownSimulation.HasFrontage(edge.Street)&&!labRoads.Contains(edge.Street))labRoads.Add(edge.Street);
                labRoads.Sort((a,b)=>a.Road.id.CompareTo(b.Road.id));
            }
            InvalidateLab();
            if(block!=null)FocusLabBlock();
        }

        void InvalidateLab()
        {
            labPin=null;
            labRevision=labSource?.Revision??0;
            ScheduleLabTrial();
        }

        void ScheduleLabTrial()
        {
            noticeUntil=0;
            labSteps?.Dispose();labSteps=null;
            labShowPin=false;
            labProblem=null;
            labLot=null;labResult=null;
            ClearLabHouses();
            if(labSource==null)return;
            if(BlockDisplay.OutlineOnly(labSource.Face))
            {
                labProblem="Choose a block under 5 km on each side.";
                return;
            }
            labStart=Time.unscaledTime+.14f;
            labSteps=RunLabTrial(labSource,new LabTrial(labSource,labSettings)).GetEnumerator();
        }

        IEnumerable<byte> RunLabTrial(Block source,LabTrial trial)
        {
            foreach(byte step in map.Towns.PreviewBlock(source,trial.Block,trial.Settings,trial.Diagnostics,session.WaterCover))
                yield return step;
            foreach(byte step in trial.Display.Build(map,trial.Block))yield return step;
            labResult=trial;
        }

        void UpdateBlockLab()
        {
            var sim=map.Towns;
            long until=Timer.GetTimestamp()+Timer.Frequency/250;
            if(!sim.CurrentBlocks||sim.Network!=labNetwork)
            {
                if(labSource!=null)
                {
                    SelectLabBlock(null);
                    Notify("Road network changed. Select a block again.");
                }
                labHover=null;
                while(!sim.StepNetwork())if(Timer.GetTimestamp()>=until)return;
                labNetwork=sim.Network;
            }
            if(labSource!=null&&labRevision!=labSource.Revision)InvalidateLab();
            var pointer=new Vector2(Input.mousePosition.x,Screen.height-Input.mousePosition.y)/uiScale;
            bool overMap=!debugOptions&&!OnFixedInterface(pointer);
            labHover=overMap&&hoverOnMap?BlockAt(hoveredPoint):null;
            labLot=null;
            if(overMap&&Input.GetMouseButtonDown(0)&&!Input.GetMouseButton(1)&&!Input.GetMouseButton(2))
            {
                if(labHover==null)Notify("Click inside a closed road loop");
                else if(labHover!=labSource)SelectLabBlock(labHover);
            }
            if(labSteps!=null&&Time.unscaledTime>=labStart)
            {
                try
                {
                    while(Timer.GetTimestamp()<until)
                    {
                        if(labSteps.MoveNext())continue;
                        labSteps.Dispose();labSteps=null;break;
                    }
                }
                catch(Exception error)
                {
                    labSteps.Dispose();labSteps=null;
                    labProblem="Preview failed. Press F9 to capture details.";
                    Debug.LogException(error);
                }
            }
            var visible=LabVisible;
            if(visible!=null&&labHover==labSource)
                foreach(var lot in visible.Display.Lots)
                    if(lot.Box.Contains(hoveredPoint)&&FarmPlotGeometry.Contains(lot.Plot.Rings,hoveredPoint))
                    {labLot=lot;break;}
            if(labMode==2)UpdateLabHouses(visible?.Block);
            else if(LabHousesBuilt>0)ClearLabHouses();
        }

        void FocusLabBlock()
        {
            if(labSource==null)return;
            var box=labSource.Face.Box;
            // Center the block in the clear space to the left of the inspector.
            float width=Screen.width/uiScale,height=Screen.height/uiScale;
            double metres=Math.Max(box.Width/(labPanel.x-60),box.Height/(height-152))*1.08;
            range=Mathf.Max(MinDistance,(float)(height*metres)/(2*Mathf.Tan(cameraView.fieldOfView*.5f*Mathf.Deg2Rad)));
            heading=0;pitch=90;
            SetFocus(box.Center.X+(width-labPanel.x)*.5*metres,box.Center.Z);
        }

        void DrawLabPlan(Func<MapPoint,Vector3> project,Action<Shape,Color,float> paint,
            Action<Clipper2Lib.Paths64,Color,bool,float> outline)
        {
            var visible=LabVisible;
            foreach(var block in map.Towns.Blocks)
            {
                if(block==labSource||!VisibleBlock(block))continue;
                bool hot=block==labHover;
                outline(block.Face.Land,hot?Accent:Pastels[block.Face.Tint],false,hot?3:1.4f);
            }
            if(labSource==null)return;
            if(visible!=null)
            {
                var d=visible.Display;
                if(labMode!=2)
                {
                    paint(d.Free,Gold,.57f);
                    foreach(var gap in d.Isolated)paint(gap,AccessLimited,.61f);
                    paint(d.Farmed,Good,.48f);
                }
                foreach(var lot in d.Lots)
                {
                    bool hot=lot==labLot;
                    Color tint=UtilizationColor(lot);
                    if(labMode!=2||hot)paint(lot.Plot,tint,hot?.68f:labMode==0?.52f:.23f);
                    if(labMode==2&&!hot)continue;
                    outline(lot.Plot.Rings,hot?Paper:lot.Invalid||!lot.Access?Bad:new Color(.82f,.94f,.99f),false,hot?2.6f:1.2f);
                    var center=project(lot.Home.Point);
                    if(lot.Proposed)
                    {
                        var access=project(lot.Home.parcel.Access);
                        Stroke(access,center,lot.Access?Paper:Bad,labMode==1?3:1.6f);
                        if(labMode==1)Dot(access,lot.Access?Good:Bad,4);
                        Dot(center,Ink,labMode==1?6:4);
                        Dot(center,Paper,labMode==1?3:2);
                    }
                }
            }
            outline(labSource.Face.Land,Accent,false,2.5f);
            if(labTab!=1)return;
            foreach(var edge in labSource.Face.Edges)
            {
                int id=edge.Street.Road.id;
                if(!TownSimulation.HasFrontage(edge.Street))continue;
                var settings=visible?.Settings??labSettings;
                var color=labRoadHover==id?Paper:Array.IndexOf(settings.excludedRoads,id)>=0?Bad:Good;
                var previous=project(edge.Start.Point);
                int count=Math.Clamp((int)(Math.Abs(edge.To-edge.From)/10),1,500);
                for(int i=1;i<=count;i++)
                {
                    var next=project(edge.Street.At(Mathf.Lerp(edge.From,edge.To,(float)i/count)).Point);
                    Stroke(previous,next,color,labRoadHover==id?6:3);
                    previous=next;
                }
            }
        }
    }
}
