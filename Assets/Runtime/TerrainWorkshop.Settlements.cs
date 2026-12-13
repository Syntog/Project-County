using System.Collections.Generic;
using UnityEngine;
using Area=ProjectCounty.Foundation.JurisdictionMap.Area;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        readonly List<(Area County,Area Seat)> countySeats=new();
        readonly Dictionary<string,string> seatLabels=new();
        JurisdictionMap directoryCatalog;
        Vector2 countyScroll;
        bool seatDirectory;
        bool HasSeatDirectory=>map.World?.Recipe.version>=6;

        int AreaDetailHeight
        {
            get
            {
                if(map.Towns.Towns.TryGetValue(selectedTown,out var town))
                    return MunicipalPanelHeight(town);
                if(boundaries.Selected is {IsCity:false})return HasSeatDirectory?305:255;
                return 224;
            }
        }

        string AreaTagText(Area area)
        {
            if(!area.IsCountySeat)return area.Name;
            if(!seatLabels.TryGetValue(area.Id,out string tag))
                seatLabels[area.Id]=tag="Seat  ·  "+area.Name;
            return tag;
        }

        // Keep hit regions in the same scaled space as the inspector and
        // clip partial rows without covering the neighboring scroll bar.
        static int DirectoryClick(Rect bounds,float offset,int count,int height,string tip)
        {
            int first=Mathf.Max(0,Mathf.FloorToInt(offset/height));
            for(int i=first;i<count;i++)
            {
                float y=bounds.y+i*height-offset;
                if(y>=bounds.yMax)break;
                var row=Rect.MinMaxRect(bounds.x,Mathf.Max(y,bounds.y),bounds.xMax,Mathf.Min(y+height,bounds.yMax));
                if(Hit(row,tip))return i;
            }
            return -1;
        }

        // Survey roles survive a town growing or a new jurisdiction being added.
        // Only rebuild the directory when the underlying world changes.
        bool DrawDirectoryTabs(float x,float y,float w)
        {
            if(directoryCatalog!=map.BaseJurisdictions)
            {
                directoryCatalog=map.BaseJurisdictions;
                countySeats.Clear();
                countyScroll=Vector2.zero;
                foreach(var county in directoryCatalog.Areas)
                    if(!county.IsCity&&directoryCatalog.SeatOf(county) is { } seat)
                        countySeats.Add((county,seat));
                countySeats.Sort((a,b)=>string.CompareOrdinal(a.County.Name,b.County.Name));
            }
            if(Segment(new Rect(x,y-3,122,26),"Developed",!seatDirectory))seatDirectory=false;
            if(Segment(new Rect(x+122,y-3,124,26),"County seats",seatDirectory))seatDirectory=true;
            if(!seatDirectory)return false;

            const int rowHeight=34;
            var list=new Rect(x,y+50,w,204);
            float contentWidth=w-(countySeats.Count*rowHeight>list.height?17:0);
            float split=Mathf.Floor(contentWidth*.5f);
            Text(new Rect(x,y+25,split,24),"COUNTY",12,Muted,bold:true);
            Text(new Rect(x+split+6,y+25,split-6,24),"COUNTY SEAT",12,Accent,bold:true);
            int left=DirectoryClick(new Rect(x,list.y,split,list.height),countyScroll.y,countySeats.Count,rowHeight,"View county settlements");
            int right=DirectoryClick(new Rect(x+split,list.y,contentWidth-split,list.height),countyScroll.y,countySeats.Count,rowHeight,"Go to county seat");
            countyScroll=GUI.BeginScrollView(list,countyScroll,new Rect(0,0,contentWidth,countySeats.Count*rowHeight));
            for(int i=0;i<countySeats.Count;i++)
            {
                float top=i*rowHeight;
                if(top+rowHeight<countyScroll.y||top>=countyScroll.y+list.height)continue;
                var (county,seat)=countySeats[i];
                Fill(new Rect(0,top,contentWidth,1),Line);
                Text(new Rect(0,top,split-4,rowHeight),county.Name,13,Paper);
                Text(new Rect(split+6,top,contentWidth-split-6,rowHeight),seat.Name,13,Warm);
            }
            GUI.EndScrollView();
            Text(new Rect(x,y+260,w,21),"Choose a county to see its settlements.",13,Paper);
            Text(new Rect(x,y+281,w,21),"Choose its seat to go there.",13,Muted);
            if(right>=0)VisitSettlement(countySeats[right].Seat);
            else if(left>=0)SelectArea(countySeats[left].County.Id);
            return true;
        }

        void VisitSettlement(Area site)
        {
            SelectArea(site.Id);
            SetFocus(site.Label.X,site.Label.Z);
            float span=Mathf.Max((float)(site.maxX-site.minX),(float)(site.maxZ-site.minZ));
            range=Mathf.Max(600,span*1.6f);
            pitch=72;
        }

        void DrawSurveyCounty(Area county)
        {
            if(DetailHeader("COUNTY",county.Name)){SelectArea(null);return;}
            CountyPopulation(county);
            float x=areaPanel.x+12,y=areaPanel.y,w=areaPanel.width-24;
            var seat=map.Jurisdictions.SeatOf(county);
            var related=map.Jurisdictions.RelatedAreas(county);
            Text(new Rect(x,y+62,w,24),"Area",13,Paper);
            Text(new Rect(x,y+62,w,24),$"{county.SquareMiles:N1} sq mi",13,Muted,TextAnchor.MiddleRight);
            if(seat!=null)
            {
                var button=new Rect(x,y+90,w,32);
                Fill(button,Well);
                if(Hit(button,"Go to "+seat.Name))VisitSettlement(seat);
                Text(new Rect(x+7,button.y,91,32),"County seat",13,Accent,bold:true);
                Text(new Rect(x+100,button.y,w-108,32),seat.Name,13,Paper,TextAnchor.MiddleRight,true);
            }
            Text(new Rect(x,y+126,w,25),"OTHER SETTLEMENTS",12,Accent,bold:true);
            int count=related.Count-(seat==null?0:1);
            if(count<=0)
            {
                Text(new Rect(x,y+154,w,26),"No other settlements in this county.",13,Muted);
                return;
            }
            var list=new Rect(x,y+153,w,116);
            float width=w-(count*29>list.height?17:0);
            int requested=DirectoryClick(new Rect(x,list.y,width,list.height),areaScroll.y,count,29,"Go to settlement");
            areaScroll=GUI.BeginScrollView(list,areaScroll,new Rect(0,0,width,count*29));
            Area next=null;
            int row=0;
            for(int i=0;i<related.Count;i++)
            {
                var site=related[i];
                if(site.Id==seat?.Id)continue;
                if(requested==row)next=site;
                float top=row++*29;
                if(top+29<areaScroll.y||top>=areaScroll.y+list.height)continue;
                Fill(new Rect(0,top,width,1),Line);
                Text(new Rect(0,top,width-94,29),site.Name,13,Paper);
                string type=string.IsNullOrEmpty(site.SettlementType)?"Developed":site.SettlementType;
                Text(new Rect(width-94,top,94,29),type,13,Muted,TextAnchor.MiddleRight);
            }
            GUI.EndScrollView();
            if(next!=null)VisitSettlement(next);
        }

        void SurveyFacts(Area site,float x,float y,float w)
        {
            Text(new Rect(x,y,w,25),"Surveyed as",13,Muted);
            Text(new Rect(x,y,w,25),site.SettlementType,13,Paper,TextAnchor.MiddleRight,true);
            Text(new Rect(x,y+24,w,25),"Site",13,Muted);
            Text(new Rect(x,y+24,w,25),site.SiteReason,13,Paper,TextAnchor.MiddleRight);
            Fill(new Rect(x,y+49,w,1),Line);
        }

        void DrawSurveySite(Area site)
        {
            if(DetailHeader(site.IsCountySeat?"COUNTY SEAT":"SURVEYED SETTLEMENT",site.Name))
            {SelectArea(null);return;}
            float x=areaPanel.x+12,y=areaPanel.y,w=areaPanel.width-24;
            SurveyFacts(site,x,y+61,w);
            Text(new Rect(x,y+113,w,24),"Area",13,Muted);
            Text(new Rect(x,y+113,w,24),$"{site.SquareMiles:N1} sq mi",13,Paper,TextAnchor.MiddleRight);
            Text(new Rect(x,y+137,w,21),"No homes built yet",13,Muted);
            var county=map.Jurisdictions.Find(site.CountyId);
            if(county!=null&&Segment(new Rect(x,y+160,w,26),county.Name,icon:"pin",tip:"View county settlements"))
                SelectArea(county.Id);
            if(Segment(new Rect(x,y+189,w,26),"Go to site",icon:"target"))VisitSettlement(site);
        }
    }
}
