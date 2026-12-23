using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;
using Town=ProjectCounty.Foundation.TownSimulation.Town;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        // Only the sketch lives on the client. Even in single player the
        // simulation recomputes the union before changing the actual boundary.
        readonly List<FarmVertex> expansionPoints=new();
        Town expansionCity;
        int expansionRevision;
        Paths64 expansionOriginal;
        BlockDisplay.Shape expansionAdded;
        MapPoint? expansionCursor;
        double expansionAcres;
        string expansionError;
        bool DrawingExpansion=>expansionCity!=null;

        void BeginExpansion(Town town)
        {
            ChooseTab(3);
            selectedBlockPoint=null;
            expansionCity=town;
            expansionRevision=town.MunicipalRevision;
            expansionOriginal=TownSimulation.MunicipalShape(town.Limits);
            var box=Land.Bounds(expansionOriginal);
            framingRegion=false;
            pitch=80;heading=0;
            range=Mathf.Max(300,(float)Math.Max(box.Width,box.Height)*1.75f);
            SetFocus(box.Center.X-range*.10,box.Center.Z);
        }

        void ClearExpansion()
        {
            expansionPoints.Clear();
            expansionCity=null;
            expansionAdded=null;
            expansionOriginal=null;
            expansionCursor=null;
            expansionError=null;
            expansionAcres=0;
        }

        void ExpansionPointer(bool available)
        {
            if(!map.Towns.Towns.TryGetValue(selectedTown,out var town)||town!=expansionCity||
                town.MunicipalRevision!=expansionRevision||!session.CanManageCity(town))
            {
                ClearExpansion();
                Notify("City limits changed. Start a new outline.");
                return;
            }
            if(available)UpdateCurrentAreas();
            expansionCursor=available&&hoverOnMap?hoveredPoint:null;
            if(expansionCursor is MapPoint p&&Input.GetMouseButtonDown(0))AddExpansionPoint(p);
        }

        void AddExpansionPoint(MapPoint p)
        {
            if(expansionPoints.Count>=64){Notify("Use up to 64 corners per expansion.");return;}
            foreach(var vertex in expansionPoints)
                if(vertex.Point.RelativeTo(p).sqrMagnitude<1)
                {Notify("The outline closes automatically.");return;}
            expansionPoints.Add(new FarmVertex(p));
            PreviewExpansion();
        }

        void UndoExpansionPoint()
        {
            if(expansionPoints.Count==0)return;
            expansionPoints.RemoveAt(expansionPoints.Count-1);
            PreviewExpansion();
        }

        void PreviewExpansion()
        {
            expansionAdded=null;
            expansionError=null;
            expansionAcres=0;
            if(expansionPoints.Count<3)return;
            if(!map.Towns.TryManualExpansion(expansionCity,expansionPoints.ToArray(),out var outline,out expansionError))return;
            var added=Clipper.Difference(new Paths64{Land.Path(outline)},expansionOriginal,FillRule.NonZero);
            expansionAdded=new BlockDisplay.Shape(added);
            expansionAcres=Land.Acres(added);
        }

        void DrawExpansionOverlay(Func<MapPoint,Vector3> project,Action<BlockDisplay.Shape,Color,float> paint,
            Action<Paths64,Color,bool,float> rings)
        {
            rings(expansionOriginal,Paper,false,2);
            if(expansionAdded!=null)
            {
                paint(expansionAdded,Accent,.37f);
                rings(expansionAdded.Rings,Accent,false,3);
            }
            var color=expansionError==null?Accent:Bad;
            int count=expansionPoints.Count;
            for(int i=0;i<count;i++)
            {
                var a=project(expansionPoints[i].Point);
                if(i+1<count)Stroke(a,project(expansionPoints[i+1].Point),color,2);
                else
                {
                    if(count>=3)Stroke(a,project(expansionPoints[0].Point),color,2,true);
                    if(expansionCursor.HasValue&&count<64)Stroke(a,project(expansionCursor.Value),Paper,2,true);
                }
                Dot(a,Ink,7);
                Dot(a,color,5);
            }
            if(expansionCursor.HasValue&&count<64)Dot(project(expansionCursor.Value),Paper,4);
        }

        void DrawExpansionPanel(Town town)
        {
            if(DetailHeader("EXPAND CITY",town.Name)){ClearExpansion();return;}
            float x=areaPanel.x+12,y=areaPanel.y,w=areaPanel.width-24;
            Text(new Rect(x,y+67,w,21),"Click at least three corners around new land.",13,Paper);
            Text(new Rect(x,y+88,w,21),"Overlap the city. The outline closes itself.",13,Muted);
            Fill(new Rect(x,y+118,w,1),Line);
            double acres=town.Limits.SquareMiles*640;
            Row(126,"Current city",acres,Paper);
            Row(149,"Land to add",expansionAcres,Accent);
            Row(172,"New city area",acres+expansionAcres,Paper);
            Fill(new Rect(x,y+201,w,1),Line);
            string status=expansionError??(town.Proposal!=null?"Applying replaces the current request.":
                expansionAdded!=null?"Gold shows the land that will join the city.":"Start inside the white city boundary.");
            var hint=new Rect(x,y+205,w,40);
            if(Event.current.type==EventType.Repaint)
            {
                SetTextStyle(13,false);
                hudText.wordWrap=true;
                hudText.alignment=TextAnchor.MiddleLeft;
                hudText.normal.textColor=expansionError==null?Muted:Bad;
                GUI.Label(hint,status,hudText);
                hudText.wordWrap=false;
            }
            var tools=new Rect(x,y+253,w,30);
            Fill(tools,Well);
            if(Segment(new Rect(x,tools.y,w*.5f,30),"Cancel")){ClearExpansion();return;}
            var undo=new Rect(x+w*.5f,tools.y,w*.5f,30);
            if(expansionPoints.Count==0)Text(undo,"Undo corner",13,Muted,TextAnchor.MiddleCenter);
            else if(Segment(undo,"Undo corner")){UndoExpansionPoint();return;}
            var apply=new Rect(x,y+290,w,35);
            Fill(apply,Well);
            if(expansionAdded==null)
                Text(apply,expansionError!=null?"Adjust the outline":$"{expansionPoints.Count} of 3 corners placed",
                    13,Muted,TextAnchor.MiddleCenter);
            else if(Segment(apply,"Apply expansion",true)&&session.ExpandCity(town.Id,expansionRevision,expansionPoints.ToArray()))
                ClearExpansion();

            void Row(float top,string label,double value,Color color)
            {
                var line=new Rect(x,y+top,w,22);
                Text(line,label,13,color);
                Text(line,$"{value:N1} acres",13,color,TextAnchor.MiddleRight,true);
            }
        }
    }
}
