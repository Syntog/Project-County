using System;
using UnityEngine;
using Town=ProjectCounty.Foundation.TownSimulation.Town;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        // An edit belongs to one immutable proposal. A host update, new map or
        // different selection must never apply the checked rows to a new survey.
        int annexTown,annexRevision,annexMask;
        BlockDisplay.Shape[] annexShapes;
        MapPoint[] annexLabels;
        double[] annexAcres;
        bool ReviewingAnnexation=>annexTown!=0&&selectedTown==annexTown&&
            map.Towns.Towns.TryGetValue(annexTown,out var town)&&town.MunicipalRevision==annexRevision&&
            town.Proposal?.Length==annexShapes.Length&&session.CanManageCity(town);

        void EndAnnexationReview()
        {
            ClearExpansion();
            annexTown=0;
            annexShapes=null;
            annexLabels=null;
            annexAcres=null;
        }

        void NotifyAnnexation(Town town)
        {
            if(town.Proposal!=null&&!town.Deferred&&session.CanManageCity(town))
                Notify(town.Name+" requests land. Review it in the city directory.");
        }

        int MunicipalPanelHeight(Town town)
        {
            if(DrawingExpansion)return 338;
            if(ReviewingAnnexation)return 329+annexShapes.Length*32;
            int facts=HasSeatDirectory&&!string.IsNullOrEmpty(town.Limits.CountyId)?52:0;
            return 388+facts+(town.Claimed&&session.CanManageCity(town)?36:0);
        }

        void DrawMunicipality(Town town,float x,float y,float w)
        {
            Fill(new Rect(x,y,w,1),Line);
            var area=new Rect(x,y+3,w,24);
            Text(area,"City area",13,Paper);
            Text(area,$"{town.Limits.SquareMiles*640:N1} acres",13,Paper,TextAnchor.MiddleRight,true);
            var residentsRow=new Rect(x,y+27,w,23);
            Text(residentsRow,"RESIDENTS BY COUNTY",12,Accent,bold:true);
            Text(residentsRow,town.Residents.ToString("N0"),14,Paper,TextAnchor.MiddleRight,true);
            var counties=map.Jurisdictions.RelatedAreas(town.Limits);
            var totals=town.ResidentsByCounty;
            int count=counties.Count+(totals.ContainsKey("")?1:0);
            var list=new Rect(x,y+51,w,46);
            float cw=count>2?w-17:w;
            int selected=DirectoryClick(new Rect(x,list.y,cw,list.height),areaScroll.y,count,23,"Open county details");
            if(selected>=0&&selected<counties.Count){SelectArea(counties[selected].Id);return;}
            // Use the parent coordinate space for all controls before the
            // clipped county list transforms the pointer into scroll space.
            DrawBoundaryPolicy(town,x,y,w);
            areaScroll=GUI.BeginScrollView(list,areaScroll,new Rect(0,0,cw,count*23));
            for(int i=0;i<count;i++)
            {
                var county=i<counties.Count?counties[i]:null;
                totals.TryGetValue(county?.Id??"",out int population);
                var row=new Rect(0,i*23,cw,23);
                Fill(row,Well);
                Text(new Rect(6,row.y,cw-90,23),county?.Name??"Outside counties",13,Muted);
                Text(new Rect(0,row.y,cw-6,23),population.ToString("N0"),13,Muted,TextAnchor.MiddleRight);
            }
            GUI.EndScrollView();
        }

        void DrawBoundaryPolicy(Town town,float x,float y,float w)
        {
            bool manage=session.CanManageCity(town);
            bool pending=town.Proposal is {Length:>0};
            Fill(new Rect(x,y+105,w,1),Line);
            var policy=new Rect(x,y+111,w,22);
            Text(policy,"CITY LIMITS",12,Accent,bold:true);
            string state=!town.Claimed?"Autonomous":town.Restricted?"Restricted":manage?"Claimed by you":"Claimed";
            Text(policy,state,13,Paper,TextAnchor.MiddleRight,true);
            string hint=!manage?"Another player controls expansion.":
                !town.Claimed?"The city can annex land as it grows.":
                town.Restricted?"Growth continues inside the current limits.":
                town.Deferred?"A deferred request is ready for review.":
                pending?"The city is waiting for your decision.":"Expansion requires your approval.";
            Text(new Rect(x,y+132,w,22),hint,13,Muted);
            if(!manage)return;
            var controls=new Rect(x,y+158,w,29);
            Fill(controls,Well);
            if(!town.Claimed)
            {
                if(Segment(new Rect(x,controls.y,150,29),"Claim city",true,tip:"Review boundary changes while development continues"))
                    session.ManageCity(town.Id,MunicipalAction.Claim,town.MunicipalRevision);
                else ExpandButton(controls.y,150);
                return;
            }
            if(Segment(new Rect(x,controls.y,126,29),"Release city",tip:"Return annexation decisions to the city"))
            {
                session.ManageCity(town.Id,MunicipalAction.Release,town.MunicipalRevision);
                return;
            }
            if(Segment(new Rect(x+126,controls.y,w-126,29),town.Restricted?"Allow requests":"Block requests",
                tip:town.Restricted?"Resume requests for expansion":"Keep the existing boundary and stop requests"))
            {
                session.ManageCity(town.Id,town.Restricted?MunicipalAction.Allow:MunicipalAction.Restrict,town.MunicipalRevision);
                return;
            }
            var request=new Rect(x,controls.y+36,town.Restricted?w:150,29);
            Fill(request,Well);
            if(ExpandButton(request.y,town.Restricted?0:150)||town.Restricted)return;
            if(!Segment(request,pending?(town.Deferred?"Resume review":"Review annexation"):"Survey new land",
                pending,"target",pending?"Edit the proposed city limits":"Check for adjacent land without waiting for demand"))return;
            if(!pending&&!session.ManageCity(town.Id,MunicipalAction.Request,town.MunicipalRevision))return;
            if(town.Proposal is {Length:>0})BeginAnnexationReview(town);

            bool ExpandButton(float top,float offset)
            {
                var button=new Rect(x+offset,top,w-offset,29);
                Fill(button,Well);
                if(!Segment(button,"Expand city",tip:"Draw adjoining land to add to this city"))return false;
                BeginExpansion(town);
                return true;
            }
        }

        void BeginAnnexationReview(Town town)
        {
            ChooseTab(3);
            annexTown=town.Id;
            annexRevision=town.MunicipalRevision;
            var parcels=town.Proposal;
            annexMask=(1<<parcels.Length)-1;
            annexShapes=new BlockDisplay.Shape[parcels.Length];
            annexLabels=new MapPoint[parcels.Length];
            annexAcres=new double[parcels.Length];
            double x0=map.ExtentMetres,z0=x0,x1=0,z1=0;
            for(int i=0;i<parcels.Length;i++)
            {
                var shape=annexShapes[i]=new BlockDisplay.Shape(new(){FarmPlotGeometry.Path(parcels[i].points)});
                annexAcres[i]=FarmPlotGeometry.Acres(shape.Rings);
                var box=FarmPlotGeometry.Bounds(shape.Rings);
                x0=Math.Min(x0,box.Left);z0=Math.Min(z0,box.Bottom);
                x1=Math.Max(x1,box.Right);z1=Math.Max(z1,box.Top);
                // The widest open strip keeps a number inside a concave lot.
                double best=0;
                var v=shape.Fill;
                for(int j=0;j<v.Count;j+=4)
                {
                    var a=v[j];var b=v[j+1];var c=v[j+2];var d=v[j+3];
                    double size=(b.X-a.X+c.X-d.X)*(c.Z-a.Z);
                    if(size<=best)continue;
                    best=size;
                    annexLabels[i]=new MapPoint((a.X+b.X+c.X+d.X)*.25,(a.Z+c.Z)*.5);
                }
            }
            SetFocus((x0+x1)*.5,(z0+z1)*.5);
            pitch=80;heading=0;
            range=Mathf.Max(300,(float)Math.Max(x1-x0,z1-z0)*1.66f);
        }

        void ToggleAnnexParcel(MapPoint point)
        {
            for(int i=0;i<annexShapes.Length;i++)
            {
                if(!FarmPlotGeometry.Contains(annexShapes[i].Rings,point))continue;
                annexMask^=1<<i;
                return;
            }
        }

        void DrawAnnexNumbers()
        {
            if(Event.current.type!=EventType.Repaint)return;
            for(int i=0;i<annexLabels.Length;i++)
            {
                var p=annexLabels[i];
                var screen=cameraView.WorldToScreenPoint(p.RelativeTo(origin,map.Height(p)));
                if(screen.z<cameraView.nearClipPlane)continue;
                var box=new Rect(screen.x/uiScale-10,(Screen.height-screen.y)/uiScale-10,20,20);
                bool included=(annexMask&(1<<i))!=0;
                Fill(box,included?Accent:Surface);
                Outline(box,included?Ink:Paper);
                Text(box,(i+1).ToString(),13,included?Ink:Paper,TextAnchor.MiddleCenter,true);
            }
        }

        void DrawAnnexationReview(Town town)
        {
            if(DetailHeader("ANNEXATION REVIEW",town.Name)){EndAnnexationReview();return;}
            float x=areaPanel.x+12,y=areaPanel.y,w=areaPanel.width-24;
            var parcels=town.Proposal;
            int all=(1<<parcels.Length)-1;
            int selected=0,homes=0,properties=0,farms=0;
            double acres=0;
            for(int i=0;i<parcels.Length;i++)
            {
                if((annexMask&(1<<i))==0)continue;
                var parcel=parcels[i];
                selected++;
                acres+=annexAcres[i];homes+=parcel.homes;
                properties+=parcel.properties;farms+=parcel.farms;
            }
            Metric(0,"Current area",$"{town.Limits.SquareMiles*640:N1} acres");
            Metric(1,"Area after approval",$"{town.Limits.SquareMiles*640+acres:N1} acres");
            Metric(2,"Vacant street lots (est.)",town.RemainingCapacity.ToString("N0"));
            Metric(3,"Properties affected",$"{properties:N0}  ·  {farms:N0} "+(farms==1?"farm":"farms"));
            Metric(4,"Potential new homes",homes.ToString("N0"));
            Fill(new Rect(x,y+183,w,1),Line);
            Text(new Rect(x,y+190,w-107,26),$"PARCELS   {selected} / {parcels.Length}",12,Accent,bold:true);
            if(Segment(new Rect(x+w-108,y+190,54,26),"All"))annexMask=all;
            if(Segment(new Rect(x+w-54,y+190,54,26),"None"))annexMask=0;
            float top=y+222;
            for(int i=0;i<parcels.Length;i++,top+=32)
            {
                var parcel=parcels[i];
                var row=new Rect(x,top,w,30);
                bool included=(annexMask&(1<<i))!=0;
                Fill(row,included?Well:Surface);
                if(Hit(row,$"{parcel.properties} properties  ·  {parcel.farms} farms  ·  {parcel.homes} potential homes"))
                    annexMask^=1<<i;
                Switch(new Rect(x+6,top+7,16,16),included);
                Text(new Rect(x+31,top,w-121,30),$"{i+1}   {parcel.name}",13,included?Paper:Muted);
                Text(new Rect(x+w-88,top,82,30),$"{annexAcres[i]:N1} ac",13,included?Warm:Muted,TextAnchor.MiddleRight);
            }
            Text(new Rect(x,top+2,w,22),"Selected land",13,Muted);
            Text(new Rect(x,top+2,w,22),$"+{acres:N1} acres",14,Accent,TextAnchor.MiddleRight,true);
            Fill(new Rect(x,top+29,w,29),Well);
            if(Segment(new Rect(x,top+29,92,29),"Back")){EndAnnexationReview();return;}
            if(town.Deferred)Text(new Rect(x+92,top+29,92,29),"Deferred",13,Muted,TextAnchor.MiddleCenter);
            else if(Segment(new Rect(x+92,top+29,92,29),"Defer",tip:"Keep this request for later"))
            {Decide(MunicipalAction.Defer);return;}
            if(Segment(new Rect(x+184,top+29,w-184,29),"Reject",tip:"Dismiss this proposal and keep the current limits"))
            {Decide(MunicipalAction.Reject);return;}
            var approve=new Rect(x,top+66,w,31);
            if(selected==0)Text(approve,"Select land to approve",13,Muted,TextAnchor.MiddleCenter);
            else if(Segment(approve,annexMask==all?"Approve all":"Approve selected land",true))
                Decide(MunicipalAction.Approve);

            void Metric(int row,string label,string value)
            {
                var bounds=new Rect(x,y+63+row*23,w,23);
                Text(bounds,label,13,Muted);
                Text(bounds,value,13,Paper,TextAnchor.MiddleRight,true);
            }
            void Decide(MunicipalAction action)
            {
                if(session.ManageCity(town.Id,action,annexRevision,action==MunicipalAction.Approve?annexMask:0))
                    EndAnnexationReview();
            }
        }

        void CountyPopulation(JurisdictionMap.Area county)
        {
            var row=new Rect(areaPanel.x+12,areaPanel.yMax-30,areaPanel.width-24,24);
            Fill(new Rect(row.x,row.y-2,row.width,1),Line);
            Text(row,"County residents",13,Muted);
            if(Event.current.type==EventType.Repaint)
                Text(row,map.Towns.CountyResidents(county.Id).ToString("N0"),13,Paper,TextAnchor.MiddleRight,true);
        }
    }
}
