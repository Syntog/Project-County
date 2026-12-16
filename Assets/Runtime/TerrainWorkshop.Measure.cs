using System;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        // This is a local annotation. The two map points survive camera rebasing
        // and never enter the simulation, undo history or a save.
        bool Measuring=>activeTab==MeasureTab;
        bool measureArea,measurePinned;
        MapPoint? measureStart;
        MapPoint measureEnd;

        void ClearMeasurement()
        {
            measureStart=null;
            measurePinned=false;
        }

        void MeasureTools()
        {
            if(Segment(ToolCell(0,100),"Distance",!measureArea)&&measureArea)
            {
                ClearMeasurement();
                measureArea=false;
            }
            if(Segment(ToolCell(100,100),"Area",measureArea)&&!measureArea)
            {
                ClearMeasurement();
                measureArea=true;
            }
            bool enabled=GUI.enabled;
            GUI.enabled=enabled&&measureStart.HasValue;
            if(Segment(ToolCell(200,80),"Clear",tip:"Clear measurement  ·  Esc"))ClearMeasurement();
            GUI.enabled=enabled;
        }

        string MeasureHelp()
        {
            if(measurePinned)return measureArea?"Drag a new area  ·  Esc clears":"Click to start a new line  ·  Esc clears";
            if(!measureStart.HasValue)return measureArea?"Drag between opposite corners  ·  Sides run east–west and north–south":
                "Click a starting point, then move the mouse to measure";
            return measureArea?"Release to keep the area  ·  Esc cancels":"Click to keep the distance  ·  Esc cancels";
        }

        void MeasurePointer(MapPoint? point,bool down,bool held,bool up)
        {
            if(down&&point.HasValue)
            {
                if(!measureArea&&measureStart.HasValue&&!measurePinned)
                {
                    measureEnd=point.Value;
                    measurePinned=measureEnd.X!=measureStart.Value.X||measureEnd.Z!=measureStart.Value.Z;
                    return;
                }
                measureStart=measureEnd=point.Value;
                measurePinned=false;
            }
            if(!measureStart.HasValue||measurePinned)return;
            // A release over a panel, or one swallowed by a menu, keeps the last
            // valid corner. A stray click must not leave a zero-width selection.
            if(point.HasValue&&(!measureArea||held||up))measureEnd=point.Value;
            if(measureArea&&(up||!held))
            {
                var start=measureStart.Value;
                if(start.X==measureEnd.X||start.Z==measureEnd.Z)ClearMeasurement();
                else measurePinned=true;
            }
        }

        // Construct the direction in camera space. Reconstructing it from
        // translated near-plane points loses fractional feet far from the origin.
        Ray MeasureRay(Vector3 screen)
        {
            var v=cameraView.ScreenToViewportPoint(screen);
            var projection=cameraView.projectionMatrix;
            var direction=cameraView.transform.rotation*new Vector3(
                (2*v.x-1+projection.m02)/projection.m00,(2*v.y-1+projection.m12)/projection.m11,1);
            return new Ray(cameraView.transform.position+direction*cameraView.nearClipPlane,direction);
        }

        Vector3 MeasureProjection(MapPoint p)=>
            cameraView.WorldToScreenPoint(p.RelativeTo(origin,MapSurface(map,p)));

        // Sample a bounded grid so the outline and tint follow the landscape at
        // oblique angles. Only the display follows relief, not the plan dimensions.
        const int MeasureSteps=8;
        readonly Vector3[,] measureGrid=new Vector3[MeasureSteps+1,MeasureSteps+1];

        void DrawMeasurement()
        {
            var a=measureStart.Value;
            var b=measureEnd;
            const int n=MeasureSteps;
            GL.Begin(GL.QUADS);
            if(measureArea)
            {
                GL.Color(new Color(1,.75f,.25f,.2f));
                for(int i=0;i<=n;i++)
                for(int j=0;j<=n;j++)
                {
                    var p=new MapPoint(a.X+(b.X-a.X)*i/n,a.Z+(b.Z-a.Z)*j/n);
                    measureGrid[i,j]=MeasureProjection(p);
                    if(i>0&&j>0)Quad(measureGrid[i-1,j-1],measureGrid[i,j-1],measureGrid[i,j],measureGrid[i-1,j]);
                }
                for(int i=1;i<=n;i++)
                {
                    EdgeLine(measureGrid[i-1,0],measureGrid[i,0]);
                    EdgeLine(measureGrid[i-1,n],measureGrid[i,n]);
                    EdgeLine(measureGrid[0,i-1],measureGrid[0,i]);
                    EdgeLine(measureGrid[n,i-1],measureGrid[n,i]);
                }
                Marker(measureGrid[n,0],4);
                Marker(measureGrid[0,n],4);
            }
            else
            {
                for(int i=0;i<=n;i++)
                {
                    measureGrid[i,i]=MeasureProjection(new MapPoint(a.X+(b.X-a.X)*i/n,a.Z+(b.Z-a.Z)*i/n));
                    if(i>0)EdgeLine(measureGrid[i-1,i-1],measureGrid[i,i]);
                }
            }
            Marker(measureGrid[0,0],7);
            Marker(measureGrid[n,n],7);
            GL.End();

            void EdgeLine(Vector3 start,Vector3 end)
            {
                Stroke(start,end,Ink,4*uiScale);
                Stroke(start,end,Accent,2*uiScale);
            }
            void Marker(Vector3 point,float radius)
            {
                Dot(point,Ink,(radius+2)*uiScale);
                Dot(point,Accent,radius*uiScale);
            }
        }

        void DrawMeasureReadout()
        {
            if(Event.current.type!=EventType.Repaint)return;
            var start=measureStart.Value;
            var m=new MapMeasurements(start,measureEnd);
            const int n=MeasureSteps;
            var anchor=measureGrid[n,n];
            string title,unit,first,second,third;
            if(measureArea)
            {
                title=m.Acres is >0 and <.001?"<0.001 acres":m.Acres<1?$"{m.Acres:N3} acres":$"{m.Acres:N2} acres";
                unit=m.SquareMiles>=1?$"{m.SquareMiles:N2} sq mi":"AREA";
                first=$"{Feet(m.WidthFeet)} × {Feet(m.HeightFeet)} ft";
                second=$"{m.SquareFeet:N0} sq ft";
                third=Feet(m.PerimeterFeet)+" ft";
            }
            else
            {
                title=m.Miles is >0 and <.0001?"<0.0001 mi":m.Miles<.1?$"{m.Miles:N4} mi":$"{m.Miles:N3} mi";
                unit="DISTANCE";
                first=Feet(m.Feet)+" ft";
                second=m.Feet==0?"—":$"{m.Direction}  {Math.Round(m.Bearing)%360:000}°";
                double rise=(MapSurface(map,measureEnd)-MapSurface(map,start))/.3048;
                third=m.Feet<1?"—":$"{rise:+#,0.0;-#,0.0;0.0} ft  ·  {rise/m.Feet:+0.0%;-0.0%;0.0%}";
            }

            float width=Mathf.Max(226,TextWidth(title,21,true)+TextWidth(unit,12,true)+40);
            width=Mathf.Max(width,108+Mathf.Max(TextWidth(first,14),Mathf.Max(TextWidth(second,14),TextWidth(third,14))));
            var box=MeasureBox(anchor,measureGrid[0,0],width,106);
            Frame(box);
            Fill(new Rect(box.x,box.y,3,box.height),Accent);
            var left=new Rect(box.x+14,box.y+3,box.width-26,33);
            Text(left,title,21,Accent,bold:true);
            Text(left,unit,12,Muted,TextAnchor.MiddleRight,true);
            Fill(new Rect(left.x,box.y+37,left.width,1),Line);
            Row(0,measureArea?"E–W × N–S":"Length",first);
            Row(1,measureArea?"Area":"Bearing",second);
            Row(2,measureArea?"Perimeter":"Rise / grade",third);
            if(measureArea)
            {
                var other=Side(measureGrid[n,0],measureGrid[n/2,0],m.WidthFeet,default);
                Side(measureGrid[0,n],measureGrid[0,n/2],m.HeightFeet,other);
            }

            static string Feet(double feet)=>feet<1000?feet.ToString("N1"):feet.ToString("N0");
            void Row(int index,string label,string value)
            {
                var rect=new Rect(left.x,box.y+41+index*20,left.width,20);
                Text(rect,label,13,Muted);
                Text(rect,value,14,Paper,TextAnchor.MiddleRight);
            }
            Rect Side(Vector3 end,Vector3 mid,double feet,Rect other)
            {
                var originPoint=measureGrid[0,0];
                if(mid.z<=0||originPoint.z<=0||end.z<=0)return default;
                string label=Feet(feet)+" ft";
                float w=TextWidth(label,13,true)+16;
                var tag=new Rect(Mathf.Round(mid.x/uiScale-w*.5f),Mathf.Round((Screen.height-mid.y)/uiScale)-11,w,22);
                if(Vector2.Distance(originPoint,end)<(w+36)*uiScale||box.Overlaps(tag)||other.Overlaps(tag)||!MeasureSpace(tag))
                    return default;
                Frame(tag);
                Text(tag,label,13,Paper,TextAnchor.MiddleCenter,true);
                return tag;
            }
        }

        Rect MeasureBox(Vector3 end,Vector3 start,float width,float height)
        {
            // Prefer the outside of the selection, then flip at a screen edge or
            // HUD panel. Keep a pinned result readable when panning past its end.
            if(end.z>0)
            {
                float x=end.x/uiScale,y=(Screen.height-end.y)/uiScale;
                for(int i=0;i<8;i++)
                {
                    bool right=(end.x>=start.x)^((i&2)!=0);
                    bool below=(end.y<=start.y)^((i&1)!=0);
                    var box=new Rect(Mathf.Round(right?x+18:x-width-18),
                        Mathf.Round(below?y+14:y-height-14),width,height);
                    // When a panel blocks the nearest quadrant, slide along
                    // its edge before resorting to a fixed readout.
                    if(i>=4)
                    {
                        box.x=Mathf.Clamp(box.x,6,banner.width-width-6);
                        box.y=Mathf.Clamp(box.y,TopHeight+6,statusRect.y-height-6);
                        if(box.Contains(new Vector2(x,y)))continue;
                    }
                    if(MeasureSpace(box))return box;
                }
            }
            return new Rect(Mathf.Round((banner.width-width)*.5f),statusRect.y-height-6,width,height);
        }

        bool MeasureSpace(Rect rect)
        {
            if(rect.x<6||rect.xMax>banner.width-6||rect.y<TopHeight+6||rect.yMax>Screen.height/uiScale-6)return false;
            foreach(var panel in boundaryReservations)if(panel.Overlaps(rect))return false;
            return true;
        }
    }
}
