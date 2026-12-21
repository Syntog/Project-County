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
        string countyQuery="";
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

        // Identical lookups in the generator and the in-game directory. An exact
        // identifier is useful when several counties share a word in their names.
        static void FindCountySeats(JurisdictionMap catalog,List<(Area County,Area Seat)> results,string text)
        {
            results.Clear();
            string query=text.Trim();
            foreach(var county in catalog.Areas)
            {
                if(county.IsCity||catalog.SeatOf(county) is not { } seat)continue;
                if(query.Length==0||county.Name.IndexOf(query,System.StringComparison.OrdinalIgnoreCase)>=0||
                    seat.Name.IndexOf(query,System.StringComparison.OrdinalIgnoreCase)>=0||
                    county.Id.Equals(query,System.StringComparison.OrdinalIgnoreCase))
                    results.Add((county,seat));
            }
            results.Sort((a,b)=>string.CompareOrdinal(a.County.Name,b.County.Name));
        }

        string CountySearch(Rect box,string name,string query,out bool enter,string placeholder="Find county or seat")
        {
            var e=Event.current;
            bool focused=GUI.GetNameOfFocusedControl()==name;
            enter=focused&&e.type==EventType.KeyDown&&e.keyCode is KeyCode.Return or KeyCode.KeypadEnter;
            if(enter||focused&&e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape)
            {
                if(!enter)query="";
                GUI.FocusControl(null);
                e.Use();
            }
            if(focused&&e.type==EventType.MouseDown&&!box.Contains(e.mousePosition))GUI.FocusControl(null);
            GUI.SetNextControlName(name);
            string value=GUI.TextField(new Rect(box.x,box.y,box.width-30,box.height),query,64,field);
            if(value.Length==0)
            {
                if(!focused)Text(new Rect(box.x+8,box.y,box.width-40,box.height),placeholder,14,Muted);
            }
            else if(IconButton(new Rect(box.xMax-28,box.y,28,box.height),"close","Clear search"))
                return "";
            return value;
        }

        void FilterCountySeats(string value)
        {
            countyQuery=value;
            countyScroll=Vector2.zero;
            FindCountySeats(directoryCatalog,countySeats,value);
        }

        // Survey roles survive a town growing or a new jurisdiction being added.
        // Only rebuild the directory when the underlying world changes.
        bool DrawDirectoryTabs(float x,float y,float w)
        {
            if(directoryCatalog!=map.BaseJurisdictions)
            {
                directoryCatalog=map.BaseJurisdictions;
                FilterCountySeats("");
            }
            if(Segment(new Rect(x,y-3,122,26),"Developed",!seatDirectory))seatDirectory=false;
            if(Segment(new Rect(x+122,y-3,124,26),"County seats",seatDirectory))seatDirectory=true;
            if(!seatDirectory)return false;

            const int rowHeight=34;
            bool searchable=map.World.Recipe.counties>16;
            if(searchable)
            {
                string value=CountySearch(new Rect(x,y+29,w,27),"county-search",countyQuery,out bool enter);
                if(value!=countyQuery)FilterCountySeats(value);
                if(enter&&countySeats.Count>0){VisitSettlement(countySeats[0].Seat);return true;}
            }
            float shift=searchable?rowHeight:0;
            var list=new Rect(x,y+50+shift,w,204-shift);
            float contentWidth=w-(countySeats.Count*rowHeight>list.height?17:0);
            float split=Mathf.Floor(contentWidth*.5f);
            Text(new Rect(x,y+25+shift,split,24),searchable?$"COUNTY  ·  {countySeats.Count}":"COUNTY",12,Muted,bold:true);
            Text(new Rect(x+split+6,y+25+shift,split-6,24),"COUNTY SEAT",12,Accent,bold:true);
            if(countySeats.Count==0)Text(new Rect(x,list.y,w,30),"No matching counties or seats.",13,Muted);
            int left=DirectoryClick(new Rect(x,list.y,split,list.height),countyScroll.y,countySeats.Count,rowHeight,"View county settlements");
            int right=DirectoryClick(new Rect(x+split,list.y,contentWidth-split,list.height),countyScroll.y,countySeats.Count,rowHeight,"Go to county seat");
            countyScroll=GUI.BeginScrollView(list,countyScroll,new Rect(0,0,contentWidth,countySeats.Count*rowHeight));
            for(int i=0;i<countySeats.Count;i++)
            {
                float top=i*rowHeight;
                if(top+rowHeight<countyScroll.y||top>=countyScroll.y+list.height)continue;
                var (county,seat)=countySeats[i];
                Fill(new Rect(0,top,contentWidth,1),Line);
                Text(new Rect(0,top,split-4,rowHeight),county.Name,TextWidth(county.Name,13)>split-4?11:13,Paper);
                Text(new Rect(split+6,top,contentWidth-split-6,rowHeight),seat.Name,TextWidth(seat.Name,13)>split-6?11:13,Warm);
            }
            GUI.EndScrollView();
            Text(new Rect(x,y+260,w,21),"Choose a county to see its settlements.",13,Paper);
            Text(new Rect(x,y+281,w,21),"Select its permanent seat to visit it.",13,Muted);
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
                var button=new Rect(x,y+86,w,42);
                Fill(button,Well);
                if(Hit(button,"Go to "+seat.Name))VisitSettlement(seat);
                Text(new Rect(x+7,button.y+1,w-14,19),"PERMANENT COUNTY SEAT",12,Accent,bold:true);
                SettlementRow(seat,new Rect(x+7,button.y+19,w-14,21),true);
            }
            Text(new Rect(x,y+128,w,25),"OTHER SETTLEMENTS",12,Accent,bold:true);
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
                SettlementRow(site,new Rect(0,top,width,29),false);
            }
            GUI.EndScrollView();
            if(next!=null)VisitSettlement(next);

            void SettlementRow(Area site,Rect row,bool primary)
            {
                if(Event.current.type!=EventType.Repaint)return;
                var town=map.Towns.InArea(site.Id);
                string status=town!=null?"Developed":"Surveyed";
                string type=town?.Stage??site.SettlementType;
                int size=primary?14:13;
                Text(row,site.Name,size,Paper,bold:primary);
                if(!string.IsNullOrEmpty(type))
                {
                    string detail=type+"  ·  "+status;
                    if(TextWidth(site.Name,size,primary)+TextWidth(detail,12)+8<=row.width)status=detail;
                }
                Text(row,status,12,town!=null?Mint:Muted,TextAnchor.MiddleRight);
            }
        }

        void SurveyFacts(Area site,float x,float y,float w)
        {
            Text(new Rect(x,y,w,25),"Surveyed as",13,Muted);
            Text(new Rect(x,y,w,25),site.SettlementType,13,Paper,TextAnchor.MiddleRight,true);
            Text(new Rect(x,y+24,w,25),"Location",13,Muted);
            Text(new Rect(x,y+24,w,25),site.SiteReason,13,Paper,TextAnchor.MiddleRight);
            Fill(new Rect(x,y+49,w,1),Line);
        }

        void DrawSurveySite(Area site)
        {
            if(DetailHeader(site.IsCountySeat?"COUNTY SEAT  ·  SURVEYED":"SURVEYED SITE",site.Name))
            {SelectArea(null);return;}
            float x=areaPanel.x+12,y=areaPanel.y,w=areaPanel.width-24;
            SurveyFacts(site,x,y+61,w);
            Text(new Rect(x,y+113,w,24),"Area",13,Muted);
            Text(new Rect(x,y+113,w,24),$"{site.SquareMiles:N1} sq mi",13,Paper,TextAnchor.MiddleRight);
            Text(new Rect(x,y+137,w,21),"No homes yet  ·  Use Cities → Place city",13,Muted);
            var county=map.Jurisdictions.Find(site.CountyId);
            if(county!=null&&Segment(new Rect(x,y+160,w,26),county.Name,icon:"pin",tip:"View county settlements"))
                SelectArea(county.Id);
            if(Segment(new Rect(x,y+189,w,26),"Go to site",icon:"target"))VisitSettlement(site);
        }
    }
}
