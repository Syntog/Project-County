using System;
using System.Collections.Generic;
using UnityEngine;
using Area=ProjectCounty.Foundation.JurisdictionMap.Area;
using State=ProjectCounty.Foundation.StateSurvey.State;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        GovernmentSurvey government;
        GovernmentSurvey Government=>government??=new GovernmentSurvey(map);
        bool governmentOpen,governmentRural;
        MapPoint? governmentPin;
        float pinRange,pinPitch,pinHeading;
        State governmentState;
        string governmentId,governmentQuery="";
        Rect governmentPanel;
        Vector2 governmentScroll;
        JurisdictionMap governmentCatalog;
        int governmentTowns,governmentFarms,governmentHomes;
        const int GovernmentRow=39;
        enum GovKind { State,County,City,Rural,Farm,Home }

        // Store navigation targets, never a snapshot of the residents.
        // A live survey can replace every area object on annexation.
        readonly struct GovEntry
        {
            public readonly GovKind Kind;
            public readonly string Name;
            public readonly Area Area;
            public readonly State State;
            public readonly MapPoint Point;
            public GovEntry(GovKind kind,string name,Area area=null,State state=null,MapPoint point=default)
            {
                Kind=kind;Name=name;Area=area;State=state;Point=point;
            }
        }
        readonly List<GovEntry> governmentRows=new();

        void CloseGovernment()
        {
            if(!governmentOpen)return;
            governmentOpen=false;
            governmentPin=null;
            governmentId=null;
            governmentState=null;
            governmentCatalog=null;
            governmentRows.Clear();
            boundaries.Select(null);
            if(Event.current!=null)GUI.FocusControl(null);
            uiTextFocused=false;
        }

        void ToggleGovernment()
        {
            if(governmentOpen)CloseGovernment();
            else OpenGovernment();
        }

        void OpenGovernment(State state=null,Area area=null,bool rural=false)
        {
            var pin=surveyOpen?surveyPin:null;
            CollapseTools();
            CloseMenus();
            selectedBlockPoint=null;
            SelectArea(null);
            governmentOpen=true;
            governmentPin=pin;
            pinRange=range;pinPitch=pitch;pinHeading=heading;
            BrowseGovernment(state,area,rural,false);
        }

        void BrowseGovernment(State state,Area area,bool rural,bool travel)
        {
            governmentId=area?.Id;
            governmentRural=rural&&area!=null&&!area.IsCity;
            governmentState=state??map.World?.States?.StateFor(area?.IsCity==true?Government.FoundingCounty(area):area);
            governmentQuery="";
            governmentScroll=default;
            governmentCatalog=null;
            if(Event.current!=null)GUI.FocusControl(null);
            boundaries.Select(governmentId);
            if(area?.IsCity==true)boundaries.SettlementLines=true;
            else if(area!=null)boundaries.Visible=true;
            else if(map.World?.States!=null)boundaries.StateLines=true;
            if(travel)LocateGovernment(area);
        }

        void LocateGovernment(Area area)
        {
            if(area==null&&governmentState==null){FrameRegion();return;}
            var ring=area?.Perimeter??governmentState.Perimeter;
            double west=ring[0].X,east=west,south=ring[0].Z,north=south;
            foreach(var p in ring)
            {
                west=Math.Min(west,p.X);east=Math.Max(east,p.X);
                north=Math.Max(north,p.Z);south=Math.Min(south,p.Z);
            }
            // Leave the left inspector and lower toolbar clear of the outline.
            double left=(governmentPanel.xMax+16)/banner.width;
            double view=2*Math.Tan(cameraView.fieldOfView*Math.PI/360);
            double width=(east-west)/(cameraView.aspect*(1-left));
            range=Mathf.Clamp((float)(Math.Max(width*1.12,(north-south)*1.30)/view),400,
                RegionDistance(cameraView.fieldOfView,cameraView.aspect,focusHeight,map.ExtentMetres));
            SetFocus((west+east)*.5-range*view*cameraView.aspect*left*.5,(south+north)*.5);
            heading=0;pitch=area?.IsCity==true?78:90;
        }

        void RefreshGovernmentRows(Area area)
        {
            var catalog=map.Jurisdictions;
            if(governmentCatalog==catalog&&governmentTowns==map.Towns.Towns.Count&&
                (!governmentRural||governmentFarms==map.Farms.Farms.Count&&governmentHomes==map.Towns.RuralHomes))return;
            governmentCatalog=catalog;
            governmentTowns=map.Towns.Towns.Count;
            governmentFarms=map.Farms.Farms.Count;
            governmentHomes=map.Towns.RuralHomes;
            var rows=governmentRows;
            rows.Clear();
            string query=governmentQuery.Trim();
            bool search=query.Length>0;
            bool Match(string name)=>!search||name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
            var states=map.World?.States;
            if(search||area==null)
            {
                if(states!=null&&(search||governmentState==null))
                    foreach(var s in states.Areas)
                        if(Match(s.Name))rows.Add(new GovEntry(GovKind.State,s.Name,state:s));
                if(search||states==null||governmentState!=null)
                    foreach(var place in catalog.Areas)
                    {
                        if(!search&&(place.IsCity||states!=null&&states.StateFor(place)!=governmentState))continue;
                        if(Match(place.Name)||query.Equals(place.Id,StringComparison.OrdinalIgnoreCase))
                            rows.Add(new GovEntry(place.IsCity?GovKind.City:GovKind.County,place.Name,place));
                    }
            }
            else if(governmentRural)
            {
                bool Outside(MapPoint point)=>area.Contains(point)&&catalog.CountyAt(point)==area&&
                    map.Towns.InArea(catalog.CityAt(point)?.Id)==null;
                foreach(var farm in map.Farms.Farms.Values)
                    if(Outside(farm.Home))rows.Add(new GovEntry(GovKind.Farm,$"Farm {farm.Id}",point:farm.Home));
                foreach(var lot in map.Towns.RuralProperties)
                    for(int i=0;i<lot.homes.Length;i++)
                    {
                        var point=lot.homes[i].Point;
                        if(Outside(point))rows.Add(new GovEntry(GovKind.Home,
                            $"Rural home {lot.id}"+(lot.homes.Length>1?$" · {i+1}":""),point:point));
                    }
            }
            else
            {
                foreach(var item in catalog.RelatedAreas(area))
                    rows.Add(new GovEntry(item.IsCity?GovKind.City:GovKind.County,item.Name,item));
            }
            var founding=area?.IsCity==true?Government.FoundingCounty(area):null;
            int Priority(GovEntry item)
            {
                if(search)return item.Name.Equals(query,StringComparison.OrdinalIgnoreCase)?0:
                    item.Name.StartsWith(query,StringComparison.OrdinalIgnoreCase)?1:2;
                if(item.Area!=null&&(item.Area.IsCountySeat||item.Area==founding))return 0;
                return 1;
            }
            rows.Sort((a,b)=>{
                int rank=Priority(a).CompareTo(Priority(b));
                return rank!=0?rank:string.CompareOrdinal(a.Name,b.Name);
            });
            if(!search&&area is {IsCity:false}&&!governmentRural)
                rows.Insert(rows.Count>0&&rows[0].Area.IsCountySeat?1:0,new GovEntry(GovKind.Rural,"Unincorporated land",area));
        }

        void VisitGovernment(GovEntry entry)
        {
            if(entry.Kind==GovKind.Farm||entry.Kind==GovKind.Home)
            {
                SetFocus(entry.Point.X,entry.Point.Z);
                range=entry.Kind==GovKind.Farm?520:240;
                pitch=66;heading=0;
                InspectGovernment(entry.Point);
                return;
            }
            BrowseGovernment(entry.State,entry.Area,entry.Kind==GovKind.Rural,true);
        }

        // In Explore a property click is read-only. Construction, measurements,
        // block selection, and the dedicated farm tool keep their own clicks.
        bool InspectProperty(MapPoint point)
        {
            if(!governmentOpen&&(range>EditDistance||map.Farms.At(point)==null&&
                map.Towns.RuralAt(point)==null&&map.Towns.At(point)==null))return false;
            InspectGovernment(point);
            return true;
        }
    }
}
