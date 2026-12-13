using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        Rect surveyPanel,surveyHint;
        bool surveyOpen,hasSurvey,surveyTint=true;
        LandUse surveyUse=LandUse.Agriculture;
        MapPoint? surveyPin;
        SiteSurvey surveyReading;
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
            hasSurvey=false;
            surveyOpen=surveyTint=true;
            session.RecordDebugAction("Land survey opened");
        }

        void PinSurvey(MapPoint point)
        {
            surveyPin=point;
            nextSurvey=0;
        }

        void UpdateLandSurvey()
        {
            if(!surveyPin.HasValue&&!hoverOnMap){hasSurvey=false;return;}
            // Avoid running the survey during IMGUI layout and repaint. A
            // pinned site also needs updates when a road opens or closes.
            if(hasSurvey&&Time.unscaledTime<nextSurvey)return;
            var point=surveyPin??hoveredPoint;
            surveyReading=map.Suitability.At(point.X,point.Z);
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
            if(pinned&&Segment(new Rect(r.xMax-106,y+1,73,31),"Unpin",tip:"Follow the pointer"))
            {
                surveyPin=null;
                nextSurvey=0;
            }
            if(IconButton(new Rect(r.xMax-31,y+2,28,28),"close","Close land survey  ·  L"))surveyOpen=false;
            var site=surveyReading;
            string status=!hasSurvey?"Point to a site on the map":site.Wet?"Water at site":
                site.Buildable?"Buildable ground":"Limited building potential";
            Text(new Rect(x,y+38,w,25),status,18,Paper,bold:true);
            Text(new Rect(x,y+64,w,20),map.ConversionPolicy==LandConversion.Organic?
                "Organic growth":"Unrestricted conversion",13,Muted);
            Fill(new Rect(x,y+89,w,1),Line);
            bool dry=hasSurvey&&!site.Wet;
            Fact(0,93,"Grade",dry?$"{site.Grade:0.0}%":"—",site.Grade switch
            {
                <3=>"Level ground for most uses, including town centers",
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
                "Low banks can flood even when the ground is dry today");
            Fact(144,117,"Connected",dry?$"{site.ConnectedAcres:N1} ac":"—",
                "Connected ground in the local 7.3-acre survey area");
            Fact(0,141,"Road access",dry?site.Access.Road.ToString("P0"):"—",
                "Proximity to a road with a dry approach");
            Fact(144,141,"Job access",dry?site.Access.Jobs.ToString("P0"):"—",
                "Based on road access to towns, farms and factories");

            var toggle=new Rect(r.x+1,y+171,r.width-2,31);
            Fill(toggle,Hover);
            if(Hit(toggle,"Show or hide suitability shading"))surveyTint=!surveyTint;
            Text(new Rect(x,toggle.y,171,31),"SUITABILITY HEATMAP",12,Accent,bold:true);
            string tintState=!surveyTint?"Off":tiles.SurveyOverlay.Ready?"50% opacity":"Loading…";
            Text(new Rect(x+160,toggle.y,91,31),tintState,12,Muted,TextAnchor.MiddleRight);
            Switch(new Rect(r.xMax-26,toggle.y+9,14,14),surveyTint);
            Row(0,LandUse.Agriculture,"Agriculture");
            Row(1,LandUse.Housing,"Housing");
            Row(2,LandUse.Commerce,"Commerce");
            Row(3,LandUse.Industry,"Industry");
            Row(4,LandUse.Settlement,"Settlement");
            Row(5,LandUse.Transportation,"Transportation");
            Fill(new Rect(x,y+380,w,1),Line);
            Text(new Rect(x,y+382,57,31),"0   Low",12,Muted);
            for(int i=0;i<=50;i++)
                Fill(new Rect(x+56+3*i,y+394,3,8),SuitabilityOverlay.ColorFor(i*2));
            Text(new Rect(x+w-62,y+382,62,31),"High   100",12,Muted,TextAnchor.MiddleRight);
            Text(new Rect(x,y+416,w,24),pinned?"Pinned  ·  Click to move the pin":"Click the map to pin a site",
                13,pinned?Accent:Paper,TextAnchor.MiddleCenter,true);

            void Fact(float left,float top,string label,string value,string tip)
            {
                var cell=new Rect(x+left,y+top,130,23);
                Text(cell,label,13,Muted);
                Text(cell,value,13,Paper,TextAnchor.MiddleRight,true);
                if(dry&&cell.Contains(Event.current.mousePosition))
                    GUI.Label(cell,new GUIContent("",tip),GUIStyle.none);
            }

            void Row(int index,LandUse use,string label)
            {
                float top=y+202+index*29;
                var row=new Rect(r.x+1,top,r.width-2,29);
                if(Hit(row))
                {
                    surveyUse=use;
                    surveyTint=true;
                }
                if(Event.current.type!=EventType.Repaint)return;
                if(GUI.enabled&&row.Contains(Event.current.mousePosition))
                {
                    string hint="Show "+label.ToLowerInvariant()+" suitability on the map";
                    Frame(surveyHint);
                    int size=TextWidth(hint,13)<=surveyHint.width-16?13:12;
                    Text(surveyHint,hint,size,Paper,TextAnchor.MiddleCenter);
                }
                int score=site.Score(use);
                bool active=surveyTint&&surveyUse==use;
                if(active)
                {
                    Fill(row,new Color32(81,64,40,255));
                    Fill(new Rect(row.x,top,3,29),Accent);
                }
                Text(new Rect(x,top,105,29),label,13,active?Accent:Paper,bold:active);
                Fill(new Rect(x+107,top+11,132,7),Line);
                if(hasSurvey&&score>0)Fill(new Rect(x+107,top+11,1.32f*score,7),SuitabilityOverlay.ColorFor(score));
                Text(new Rect(x+240,top,34,29),hasSurvey?score.ToString():"—",14,Paper,TextAnchor.MiddleRight,true);
            }
        }
    }
}
