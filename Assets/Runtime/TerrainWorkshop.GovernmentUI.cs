using System;
using UnityEngine;
using Area=ProjectCounty.Foundation.JurisdictionMap.Area;
using State=ProjectCounty.Foundation.StateSurvey.State;
using Totals=ProjectCounty.Foundation.GovernmentSurvey.Totals;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        void FilterGovernment(string query)
        {
            governmentQuery=query;
            governmentCatalog=null;
            governmentScroll=default;
        }

        void DrawGovernment()
        {
            var r=governmentPanel;
            if(r.width<=0)return;
            Frame(r);
            float x=r.x+12,y=r.y,w=r.width-24;
            Fill(new Rect(r.x+1,y+1,r.width-2,33),Hover);
            Glyph(new Rect(x,y+8,18,18),"crest",Accent);
            Text(new Rect(x+26,y,w-60,34),"GOVERNMENT",13,Accent,bold:true);
            if(governmentPin is MapPoint pin&&Segment(new Rect(r.xMax-157,y+2,121,29),"Back to pin",icon:"pin"))
            {
                SetFocus(pin.X,pin.Z);
                range=pinRange;pitch=pinPitch;heading=pinHeading;
                InspectGovernment(pin);
                return;
            }
            if(IconButton(new Rect(r.xMax-32,y+2,28,29),"close","Close government  ·  G"))
            {CloseGovernment();return;}

            string query=CountySearch(new Rect(x,y+42,w,28),"government-search",governmentQuery,
                out bool enter,"Find a state, county or settlement");
            var area=map.Jurisdictions.Find(governmentId);
            if(governmentId!=null&&area==null){BrowseGovernment(null,null,false,false);return;}
            if(query!=governmentQuery){FilterGovernment(query);RefreshGovernmentRows(area);}
            if(enter&&governmentRows.Count>0){VisitGovernment(governmentRows[0]);return;}
            bool search=!string.IsNullOrWhiteSpace(query);
            if(!search)
            {
                if(GovPath(area,x,y+75,w))return;
                string title=governmentRural?"Unincorporated land":area?.Name??governmentState?.Name??"Nation";
                Text(new Rect(x,y+101,w-36,32),title,TextWidth(title,21,true)>w-36?17:21,Paper,bold:true);
                if(IconButton(new Rect(r.xMax-41,y+101,31,31),"target","Show on map"))LocateGovernment(area);
                if(Event.current.type==EventType.Repaint)
                {
                    var totals=governmentRural?Government.Unincorporated(area):
                        area?.IsCity==true?Government.City(area):area!=null?Government.County(area):
                        governmentState!=null?Government.State(governmentState):Government.Nation();
                    GovStats(x,y+142,w,totals);
                }
            }
            bool city=area?.IsCity==true;
            string group=search?"RESULTS":governmentRural?"RURAL ADDRESSES":city?"RESIDENTS BY COUNTY":
                area!=null?"SETTLEMENTS & RURAL LAND":governmentState!=null||map.World?.States==null?"COUNTIES":"STATES";
            float top=y+(search?112:294);
            Text(new Rect(x,top-29,w-85,28),$"{group}  ·  {governmentRows.Count:N0}",12,Accent,bold:true);
            Text(new Rect(x+w-90,top-29,90,28),"RESIDENTS",12,Muted,TextAnchor.MiddleRight,true);
            var list=new Rect(x,top,w,r.yMax-49-top);
            int rowCount=governmentRows.Count;
            float width=w-(rowCount*GovernmentRow>list.height?17:0);
            int requested=DirectoryClick(new Rect(x,top,width,list.height),governmentScroll.y,rowCount,GovernmentRow,
                "Show details and locate on map");
            governmentScroll=GUI.BeginScrollView(list,governmentScroll,new Rect(0,0,width,rowCount*GovernmentRow));
            if(Event.current.type==EventType.Repaint)
            {
                int first=Mathf.Max(0,(int)(governmentScroll.y/GovernmentRow));
                for(int i=first;i<rowCount&&i*GovernmentRow<governmentScroll.y+list.height;i++)
                    GovRow(governmentRows[i],search?null:area,i*GovernmentRow,width);
            }
            GUI.EndScrollView();
            if(requested>=0){VisitGovernment(governmentRows[requested]);return;}
            if(rowCount==0)
                Text(new Rect(x,top,w,38),search?"No matches. Try a shorter name.":governmentRural?
                    "No rural homes or farmhouses here yet.":"No entries in this area.",14,Muted,TextAnchor.MiddleCenter);
            Fill(new Rect(r.x+1,r.yMax-40,r.width-2,1),Line);
            if(search)
            {
                if(Segment(new Rect(x,r.yMax-36,w,31),"Clear search"))FilterGovernment("");
                return;
            }
            if(city)
            {
                bool developed=map.Towns.InArea(area.Id)!=null;
                if(Segment(new Rect(x,r.yMax-36,w,31),developed?"City details":"Surveyed site details",
                    icon:"cities",tip:developed?"Open city controls and growth history":"Open the settlement inspector"))
                    SelectArea(area.Id);
            }
            else
                Text(new Rect(x,r.yMax-37,w,33),"Click the map to inspect local government",13,Muted,TextAnchor.MiddleCenter);
        }

        bool GovPath(Area area,float x,float y,float width)
        {
            if(area==null&&governmentState==null)
            {
                Text(new Rect(x,y,width,26),map.World?.Recipe.TypeName??"Cedar Coast",13,Muted);
                return false;
            }
            if(Link("Nation",Accent)){BrowseGovernment(null,null,false,true);return true;}
            if(area!=null&&governmentState!=null&&Link(governmentState.Name,StateLine))
            {BrowseGovernment(governmentState,null,false,true);return true;}
            var county=governmentRural?area:area?.IsCity==true?Government.FoundingCounty(area):null;
            if(county!=null&&Link(county.Name,Warm))
            {BrowseGovernment(null,county,false,true);return true;}
            return false;

            bool Link(string name,Color color)
            {
                float span=Mathf.Min(TextWidth(name,13,true)+8,governmentPanel.xMax-14-x);
                var r=new Rect(x,y,span,26);
                bool clicked=Hit(r,"Go to "+name);
                Text(r,name,13,color,bold:true);
                Fill(new Rect(r.xMax+2,y+7,1,12),Border);
                x+=span+13;
                return clicked;
            }
        }

        static string GovDensity(Totals totals)
        {
            if(totals.Land<=0)return "—";
            double density=totals.Density;
            return density>0&&density<.01?"<0.01":density.ToString(density>0&&density<1?"N2":"N1");
        }

        void GovStats(float x,float y,float w,Totals totals)
        {
            Fill(new Rect(x-1,y,w+2,117),Well);
            x+=10;w-=20;
            Text(new Rect(x,y+5,w*.5f,18),"RESIDENTS",11,Muted,bold:true);
            Text(new Rect(x+w*.5f,y+5,w*.5f,18),"PER MI² OF LAND",11,Muted,TextAnchor.MiddleRight,true);
            Text(new Rect(x,y+21,w*.55f,26),totals.Residents.ToString("N0"),20,Paper,bold:true);
            Text(new Rect(x+w*.55f,y+21,w*.45f,26),GovDensity(totals),18,Paper,TextAnchor.MiddleRight,true);
            float city=totals.Residents>0?w*totals.Incorporated/totals.Residents:0;
            Fill(new Rect(x,y+54,w,5),totals.Residents>0?Warm:Line);
            Fill(new Rect(x,y+54,city,5),Mint);
            Text(new Rect(x,y+61,w*.5f,24),$"In cities  {totals.Incorporated:N0}",13,Mint);
            Text(new Rect(x+w*.4f,y+61,w*.6f,24),$"Unincorporated  {totals.Unincorporated:N0}",13,Warm,TextAnchor.MiddleRight);
            Fill(new Rect(x,y+86,w,1),Line);
            Text(new Rect(x,y+87,w*.5f,28),"Land  "+SquareMiles(totals.Land),13,Paper);
            Text(new Rect(x+w*.5f,y+87,w*.5f,28),"Water  "+SquareMiles(totals.Water),13,StateLine,TextAnchor.MiddleRight);
            static string SquareMiles(double value)=>value>0&&value<.01?"<0.01 mi²":
                value.ToString(value>=100?"N1":"N2")+" mi²";
        }

        void GovRow(GovEntry entry,Area parent,float y,float w)
        {
            string detail;
            Color color=Muted;
            int population;
            var area=entry.Area;
            switch(entry.Kind)
            {
                case GovKind.State:
                    detail=$"{entry.State.CountyCount} counties";
                    color=StateLine;
                    population=Government.State(entry.State).Residents;
                    break;
                case GovKind.County:
                    if(parent?.IsCity==true)
                    {
                        var town=map.Towns.InArea(parent.Id);
                        detail=town==null?"Site county":Government.FoundingCounty(parent)?.Id==area.Id?"Founding county":"Within city limits";
                        population=town==null?map.Towns.SurveyedResidents(parent.Id):0;
                        if(town!=null)town.ResidentsByCounty.TryGetValue(area.Id,out population);
                    }
                    else
                    {
                        var seat=map.Jurisdictions.SeatOf(area);
                        detail=seat==null?"County":"Seat  ·  "+seat.Name;
                        population=Government.County(area).Residents;
                    }
                    color=Warm;
                    break;
                case GovKind.City:
                    var active=map.Towns.InArea(area.Id);
                    detail=area.IsCountySeat?"County seat  ·  ":"";
                    detail+=active?.Stage??"Surveyed site";
                    if(parent==null&&Government.FoundingCounty(area) is { } county)detail+="  ·  "+county.Name;
                    color=area.IsCountySeat?Accent:active!=null?Mint:Muted;
                    // A surveyed site is part of the unincorporated row until founded.
                    population=active?.Residents??(parent==null?map.Towns.SurveyedResidents(area.Id):-1);
                    if(parent!=null&&active!=null)active.ResidentsByCounty.TryGetValue(parent.Id,out population);
                    break;
                case GovKind.Rural:
                    detail="County government";
                    color=Warm;
                    population=Government.County(area).Unincorporated;
                    break;
                default:
                    detail=entry.Kind==GovKind.Farm?"Farmhouse":"Residence";
                    population=3;
                    break;
            }
            Fill(new Rect(0,y,w,1),Line);
            Text(new Rect(3,y+2,w-90,19),entry.Name,14,Paper,bold:true);
            Text(new Rect(3,y+19,w-55,18),detail,12,color);
            Text(new Rect(w-96,y+1,72,GovernmentRow-1),population<0?"—":population.ToString("N0"),14,Paper,TextAnchor.MiddleRight,true);
            Glyph(new Rect(w-15,y+13,13,13),"target",Muted);
        }
    }
}
