using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        Rect surveyPanel,surveyHint;
        bool surveyOpen,hasSurvey,surveyTint=true;
        LandUse surveyUse=LandUse.Agriculture;
        SurveyMode surveyMode=SurveyMode.Combined;
        static readonly string CombinedTip=$"{SuitabilityOverlay.AreaPercent}% area desirability + {100-SuitabilityOverlay.AreaPercent}% property suitability";
        LandUse? surveyRequest;
        MapPoint? surveyPin;
        MapPoint surveyPoint;
        SiteSurvey surveyReading;
        string surveyPlace;
        float nextSurvey;

        void ToggleLandSurvey()
        {
            if(surveyOpen){surveyOpen=false;return;}
            // The survey owns map clicks. Keep the selected group open when
            // launched from the overlay menu, and dismiss any editing tools.
            CollapseTools();
            if(!overlaysOpen)CloseMenus();
            SelectArea(null);
            selectedBlockPoint=null;
            surveyPin=null;
            surveyRequest=null;
            hasSurvey=false;
            surveyOpen=true;
            ShowSurveyTint();
            session.RecordDebugAction("Land survey opened");
        }

        void ShowSurveyTint()
        {
            cityPhases.enabled=false;
            surveyTint=true;
        }

        void PinSurvey(MapPoint point)
        {
            surveyPin=point;
            nextSurvey=0;
        }

        void UpdateLandSurvey()
        {
            // IMGUI can change the use after Update. Never pair a new label
            // with the area map from the last frame.
            surveyRequest=surveyTint?surveyUse:(LandUse?)null;
            if(!surveyPin.HasValue&&!hoverOnMap){hasSurvey=false;return;}
            // Avoid running the survey during IMGUI layout and repaint. A
            // pinned site also needs updates when a road opens or closes.
            if(hasSurvey&&Time.unscaledTime<nextSurvey)return;
            surveyPoint=surveyPin??hoveredPoint;
            surveyReading=map.Suitability.At(surveyPoint.X,surveyPoint.Z);
            surveyPlace=null;
            if(HasSeatDirectory&&!surveyReading.Wet)
            {
                // Use the live limits so a pinned parcel reflects founding and annexation.
                var city=map.Jurisdictions.CityAt(surveyPoint);
                if(city!=null)
                    surveyPlace=map.Towns.InArea(city.Id)==null?"Surveyed site":"Within city limits";
                else if(map.Jurisdictions.CountyAt(surveyPoint)!=null)
                    surveyPlace="Unincorporated";
            }
            hasSurvey=true;
            nextSurvey=Time.unscaledTime+(surveyPin.HasValue?.4f:.08f);
        }

        void DrawSurveyPin(MapPoint point)
        {
            if(Event.current.type!=EventType.Repaint)return;
            float height=map.Height(point);
            if(map.WaterAt(point.X,point.Z,out float level)!=0)height=Mathf.Max(height,level);
            var screen=cameraView.WorldToScreenPoint(point.RelativeTo(origin,height));
            if(screen.z<=0)return;
            float x=screen.x/uiScale,y=(Screen.height-screen.y)/uiScale;
            Fill(new Rect(x-10,y-10,20,20),Ink,10);
            Fill(new Rect(x-8,y-8,16,16),Accent,8);
            Fill(new Rect(x-4,y-4,8,8),Ink,4);
        }

        void DrawLandSurvey()
        {
            var r=surveyPanel;
            if(r.width==0)return;
            Frame(r);
            float x=r.x+12,y=r.y;
            float w=r.width-24;
            bool pinned=surveyPin.HasValue;
            Fill(new Rect(r.x+1,y+1,r.width-2,32),Hover);
            Text(new Rect(x,y,130,33),"LAND SURVEY",13,Accent,bold:true);
            var unpin=new Rect(r.xMax-106,y+1,73,31);
            if(pinned&&Segment(unpin,"Unpin"))
            {
                surveyPin=null;
                nextSurvey=0;
            }
            if(pinned)Hint(unpin,"Follow the pointer");
            var close=new Rect(r.xMax-31,y+2,28,28);
            if(IconButton(close,"close",null))surveyOpen=false;
            Hint(close,"Close land survey  ·  L");
            var site=surveyReading;
            string status=!hasSurvey?"Point to a site on the map":site.Wet?"Water at site":
                site.Buildable?"Buildable ground":"Limited building potential";
            Text(new Rect(x,y+38,w,25),status,18,Paper,bold:true);
            Text(new Rect(x,y+64,w,20),map.ConversionPolicy==LandConversion.Organic?
                "Organic growth":"Unrestricted conversion",13,Muted);
            if(hasSurvey&&surveyPlace!=null)
                Text(new Rect(x,y+64,w,20),surveyPlace,13,Mint,TextAnchor.MiddleRight);
            Fill(new Rect(x,y+89,w,1),Line);
            bool dry=hasSurvey&&!site.Wet;
            Fact(0,93,"Grade",dry?$"{site.Grade:0.0}%":"—",site.Grade switch
            {
                <3=>"Level ground suitable for town centers",
                <6=>"Gentle grades for farms and residential streets",
                <10=>"Rolling farmland and housing",
                <15=>"Pasture, some crops and homes",
                <25=>"Grazing and scattered buildings",
                <40=>"Very limited development",
                _=>"Generally left natural"
            });
            Fact(144,93,"Fertility",dry?site.Fertility.ToString():"—",site.Fertility switch
            {
                >=90=>"Prime farmland",>=75=>"Highly productive fields",>=60=>"Productive farmland",
                >=45=>"Mixed farming and pasture",>=30=>"Grazing and marginal crops",
                >=15=>"Limited agricultural use",_=>"Generally left undeveloped"
            });
            Fact(0,117,"Drainage",dry?site.Drainage.ToString("P0"):"—",
                "Dry ground on low banks can still flood");
            Fact(144,117,"Connected",dry?$"{site.ConnectedAcres:N1} ac":"—",
                "Connected land in the 7.3-acre survey area");
            Fact(0,141,"Road access",dry?site.Access.Road.ToString("P0"):"—",
                "Proximity to a road with a dry approach");
            Fact(144,141,"Job access",dry?site.Access.Jobs.ToString("P0"):"—",
                "Road access to towns, farms and factories");

            var toggle=new Rect(r.x+1,y+171,r.width-2,31);
            Fill(toggle,Hover);
            if(Hit(toggle))
            {
                if(surveyTint)surveyTint=false;
                else ShowSurveyTint();
            }
            Hint(toggle,"Show or hide the suitability heatmap");
            Text(new Rect(x,toggle.y,130,31),"PROPERTY SCORES",12,Accent,bold:true);
            bool ready=surveyTint&&surveyRequest==surveyUse&&tiles.SurveyOverlay.Ready;
            string tintState=!surveyTint?"Off":ready?"50%":"Loading…";
            Text(new Rect(x+127,toggle.y,124,31),"Heatmap  ·  "+tintState,12,Muted,TextAnchor.MiddleRight);
            Switch(new Rect(r.xMax-26,toggle.y+9,14,14),surveyTint);
            Row(0,LandUse.Agriculture,"Agriculture");
            Row(1,LandUse.Housing,"Housing");
            Row(2,LandUse.Commerce,"Commerce");
            Row(3,LandUse.Industry,"Industry");
            Row(4,LandUse.Settlement,"Settlement");
            Row(5,LandUse.Transportation,"Transportation");
            Fill(new Rect(x,y+380,w,1),Line);
            Text(new Rect(x,y+384,80,27),"MAP VIEW",12,Accent,bold:true);
            Text(new Rect(x+80,y+384,w-80,27),surveyUse.ToString(),13,Paper,TextAnchor.MiddleRight,true);

            // Query both scores at the same sampled point even between hover updates.
            int area=dry&&ready&&Event.current.type==EventType.Repaint?tiles.SurveyOverlay.AreaScore(surveyPoint):-1;
            int property=dry?site.Score(surveyUse):-1;
            int combined=area>=0?SuitabilityOverlay.CombinedScore(area,property):-1;
            Mode(0,SurveyMode.Area,"Area",area,"Desirability of the surrounding area");
            Mode(1,SurveyMode.Property,"Property",property,"Suitability of this specific site");
            Mode(2,SurveyMode.Combined,"Combined",combined,CombinedTip);
            Text(new Rect(x,y+464,57,31),"0   Low",12,Muted);
            for(int i=0;i<=50;i++)
                Fill(new Rect(x+56+3*i,y+476,3,8),SuitabilityOverlay.ColorFor(i*2));
            Text(new Rect(x+w-62,y+464,62,31),"High   100",12,Muted,TextAnchor.MiddleRight);
            Text(new Rect(x,y+496,w,24),pinned?"Pinned  ·  Click to move the pin":"Click the map to pin a site",
                13,pinned?Accent:Paper,TextAnchor.MiddleCenter,true);

            void Mode(int index,SurveyMode mode,string label,int value,string tip)
            {
                var cell=new Rect(x+92*index,y+414,90,48);
                bool active=surveyMode==mode;
                Fill(cell,active?Accent:Well);
                if(Hit(cell))
                {
                    surveyMode=mode;
                    ShowSurveyTint();
                }
                Hint(cell,tip);
                Text(new Rect(cell.x,cell.y+2,cell.width,20),label,13,active?Ink:Paper,TextAnchor.MiddleCenter,active);
                Text(new Rect(cell.x,cell.y+21,cell.width,24),value<0?"—":value.ToString(),16,
                    active?Ink:Paper,TextAnchor.MiddleCenter,true);
            }

            void Hint(Rect cell,string message)
            {
                if(Event.current.type!=EventType.Repaint||!GUI.enabled||!cell.Contains(Event.current.mousePosition))return;
                Frame(surveyHint);
                int size=TextWidth(message,13)<=surveyHint.width-16?13:12;
                Text(surveyHint,message,size,Paper,TextAnchor.MiddleCenter);
            }

            void Fact(float left,float top,string label,string value,string tip)
            {
                var cell=new Rect(x+left,y+top,130,23);
                Text(cell,label,13,Muted);
                Text(cell,value,13,Paper,TextAnchor.MiddleRight,true);
                if(dry)Hint(cell,tip);
            }

            void Row(int index,LandUse use,string label)
            {
                float top=y+202+index*29;
                var row=new Rect(r.x+1,top,r.width-2,29);
                if(Hit(row))
                {
                    surveyUse=use;
                    ShowSurveyTint();
                }
                if(Event.current.type!=EventType.Repaint)return;
                if(row.Contains(Event.current.mousePosition))Hint(row,"Show "+label.ToLowerInvariant()+" suitability on the map");
                int score=site.Score(use);
                bool active=surveyTint&&surveyUse==use;
                if(active)
                {
                    Fill(row,new Color32(81,64,40,255));
                    Fill(new Rect(row.x,top,3,29),Accent);
                }
                Text(new Rect(x,top,105,29),label,13,active?Accent:Paper,bold:active);
                Fill(new Rect(x+107,top+11,132,7),Line);
                if(dry&&score>0)Fill(new Rect(x+107,top+11,1.32f*score,7),SuitabilityOverlay.ColorFor(score));
                Text(new Rect(x+240,top,34,29),dry?score.ToString():"—",14,Paper,TextAnchor.MiddleRight,true);
            }
        }
    }
}
