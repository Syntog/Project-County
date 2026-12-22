using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        bool streetPlanOverlay;
        static readonly Color ReservedStreet=new Color32(73,167,255,255);
        static readonly Color ReservedLand=new Color32(36,131,245,86);
        readonly List<(Vector3 a,Vector3 b,Color color,bool next)> streetStrokes=new();
        Vector3 streetPointer;
        float streetPickDistance;
        (RoadType type,string town,string reason,float width,bool next)? streetPick;
        GUIStyle streetReason;

        static Color StreetPlanColor(RoadType type)=>type switch {
            RoadType.Arterial=>Bad,
            RoadType.Collector=>AccessLimited,
            _=>Gold
        };

        void DrawStreetPlanKey(float x,float y)
        {
            Fill(new Rect(x+12,y,220,1),Line);
            Key(0,0,"Built road",Color.white);
            Key(1,0,"Reserved",ReservedStreet);
            Key(0,1,"Arterial",StreetPlanColor(RoadType.Arterial));
            Key(1,1,"Collector",StreetPlanColor(RoadType.Collector));
            Key(0,2,"Local street",StreetPlanColor(RoadType.LocalStreet));
            Key(1,2,"Next candidate",Good);
            Text(new Rect(x+13,y+73,218,25),streetStrokes.Count==0?
                "No planned streets in view":"Hover over a street for details",12,Muted);
            Fill(new Rect(x+12,y+101,220,1),Line);

            void Key(int column,int row,string label,Color color)
            {
                float left=x+13+column*109,top=y+2+24*row;
                Fill(new Rect(left,top+10,12,4),color);
                Text(new Rect(left+18,top,94,24),label,12,Paper);
            }
        }

        // Draw the reserved ground first. Store only visible projected segments so
        // built roads and the proposed centerlines can be drawn over the blue bands.
        void PrepareStreetPlans()
        {
            streetStrokes.Clear();
            var mouse=Event.current.mousePosition;
            streetPointer=new Vector3(mouse.x,Screen.height-mouse.y,1);
            streetPick=null;
            streetPickDistance=float.PositiveInfinity;
            foreach(var town in map.Towns.Towns.Values)
            for(int index=0;index<town.PlannedStreets.Count;index++)
            {
                var line=town.PlannedStreets[index];
                var a=line.Start;
                var b=line.End;
                float reserved=line.curved?0:line.width;
                var bounds=new Bounds(a.RelativeTo(origin,TerrainMap.MinHeight),Vector3.zero);
                bounds.Encapsulate(b.RelativeTo(origin,TerrainMap.MaxHeight));
                if(line.curved)bounds.Encapsulate(line.Control.RelativeTo(origin));
                bounds.Expand(new Vector3(reserved*1.415f,0,reserved*1.415f));
                if(!GeometryUtility.TestPlanesAABB(overlayFrustum,bounds))continue;

                // Use the same curve and perpendicular offsets as road placement.
                var road=new RoadRecord{x0=a.X,z0=a.Z,x1=b.X,z1=b.Z,curved=line.curved,
                    bendX=line.Control.X,bendZ=line.Control.Z};
                float length=b.RelativeTo(a).magnitude;
                int steps=Mathf.Clamp(Mathf.CeilToInt(length/Mathf.Max(10,range*.014f)),line.curved?6:1,32);
                Color color=line.next?Good:StreetPlanColor(line.type);
                Vector3 last=default,left=default,right=default;
                for(int i=0;i<=steps;i++)
                {
                    double t=(double)i/steps;
                    road.lateralOffset=0;
                    var p=Project(RoadNetwork.Center(road,t));
                    float radius=0;
                    if(reserved>0&&length>=.1f)
                    {
                        // The reservation uses a square cap half a street width beyond each end.
                        double edge=t+(i==0?-1:i==steps?1:0)*reserved*.5/length;
                        road.lateralOffset=-reserved*.5f;
                        var l=Project(RoadNetwork.Center(road,edge));
                        road.lateralOffset=reserved*.5f;
                        var r=Project(RoadNetwork.Center(road,edge));
                        if(i==0||i==steps)Stroke(l,r,ReservedStreet,1.5f*uiScale);
                        if(i>0&&last.z>0&&p.z>0)
                        {
                            GL.Color(ReservedLand);
                            Quad(left,l,r,right);
                            Stroke(left,l,ReservedStreet,1.5f*uiScale);
                            Stroke(right,r,ReservedStreet,1.5f*uiScale);
                            var delta=((Vector2)(p-last)).normalized;
                            radius=Mathf.Abs(Vector2.Dot(new Vector2(-delta.y,delta.x),r-l))*.5f;
                            if(radius<4*uiScale)Stroke(last,p,ReservedStreet,8*uiScale);
                        }
                        left=l;right=r;
                    }
                    if(i>0&&last.z>cameraView.nearClipPlane&&p.z>cameraView.nearClipPlane)
                    {
                        streetStrokes.Add((last,p,color,line.next));
                        InspectStreet(last,p,line.type,town.Name,line.reason,reserved,line.next,radius);
                    }
                    last=p;
                }
            }

            Vector3 Project(MapPoint p)=>cameraView.WorldToScreenPoint(p.RelativeTo(origin,PlanningHeight(p)));
        }

        void DrawStreetPlans()
        {
            // Keep the next candidate legible at crossings.
            for(int pass=0;pass<2;pass++)
            foreach(var segment in streetStrokes)
            {
                if(segment.next!=(pass==1))continue;
                float width=(segment.next?5:3)*uiScale;
                Stroke(segment.a,segment.b,Ink,width+2*uiScale);
                Stroke(segment.a,segment.b,segment.color,width);
            }
        }

        // Pick the actual on-screen line, even on steep ground or an angled camera.
        void InspectStreet(Vector3 a,Vector3 b,RoadType type,string town=null,string reason=null,
            float width=0,bool next=false,float radius=0)
        {
            float tolerance=Mathf.Max(radius,8*uiScale);
            if(streetPointer.x<Mathf.Min(a.x,b.x)-tolerance||streetPointer.x>Mathf.Max(a.x,b.x)+tolerance||
                streetPointer.y<Mathf.Min(a.y,b.y)-tolerance||streetPointer.y>Mathf.Max(a.y,b.y)+tolerance)return;
            Vector2 ab=b-a,delta=streetPointer-a;
            float t=Mathf.Clamp01(Vector2.Dot(delta,ab)/Mathf.Max(.001f,ab.sqrMagnitude));
            float distance=(delta-ab*t).sqrMagnitude;
            if(distance>tolerance*tolerance||distance>streetPickDistance||distance==streetPickDistance&&!next)return;
            streetPickDistance=distance;
            streetPick=(type,town,reason,width,next);
        }

        void DrawStreetInspection()
        {
            if(Event.current.type!=EventType.Repaint||!streetPick.HasValue||debugOptions||measureStart.HasValue||
                streetPointer.x<0||streetPointer.y<0||streetPointer.x>=Screen.width||streetPointer.y>=Screen.height||
                OnInterface(new Vector2(streetPointer.x,Screen.height-streetPointer.y)/uiScale))return;
            var pick=streetPick.Value;
            bool built=pick.town==null;
            string stage=built?"BUILT":pick.next?"NEXT CANDIDATE":"PLANNED";
            Color tint=built?Color.white:pick.next?Good:StreetPlanColor(pick.type);
            const float width=304;
            float height=built&&pick.width==0?34:56;
            if(!string.IsNullOrEmpty(pick.reason))
            {
                streetReason??=new GUIStyle(GUIStyle.none){font=interfaceFont,fontSize=13,wordWrap=true,
                    richText=false,normal={textColor=Paper}};
                measuredText.text=pick.reason;
                height+=Mathf.Ceil(streetReason.CalcHeight(measuredText,width-28))+8;
            }
            var box=MeasureBox(streetPointer,streetPointer,width,height);
            Frame(box);
            Fill(new Rect(box.x,box.y,3,height),tint);
            var row=new Rect(box.x+14,box.y+4,width-28,24);
            Text(row,RoadProfile.For(pick.type).Name,14,Paper,bold:true);
            Text(row,stage,11,tint,TextAnchor.MiddleRight,true);
            if(built&&pick.width==0)return;
            row.y+=21;
            if(pick.width>0)
            {
                string reserved=$"{pick.width:0.#} m reserved";
                Text(row,reserved,12,ReservedStreet,TextAnchor.MiddleRight);
                row.width-=TextWidth(reserved,12)+8;
            }
            Text(row,pick.town??"First stage",12,Muted);
            if(!string.IsNullOrEmpty(pick.reason))
                GUI.Label(new Rect(row.x,box.y+54,width-28,height-54),pick.reason,streetReason);
        }
    }
}
