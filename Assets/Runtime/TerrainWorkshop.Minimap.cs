using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        readonly GUIContent mapJump=new();
        readonly GUIContent regionShortcut=new("", "Fit the full region (Home)");
        float lastMinimapRange=-1;

        void DrawNavigation()
        {
            Frame(navigation);
            GUI.DrawTexture(overviewRect,overview,ScaleMode.StretchToFill,true,0,Color.white,0,9);
            if(overviewRoads)
                GUI.DrawTexture(overviewRect,overviewRoads,ScaleMode.StretchToFill,true,0,Color.white,0,9);
            if(Event.current.type==EventType.Repaint)DrawCameraFootprint();

            // Register the overlaid controls before the map so a click has a single owner.
            Rect expand=new(overviewRect.xMax-34,overviewRect.y+6,28,28);
            Rect north=new(overviewRect.x+5,overviewRect.y+4,28,40);
            Fill(expand,new Color(.055f,.14f,.16f,.82f),6);
            if(IconButton(expand,miniExpanded?"close":"expand",miniExpanded?"Restore minimap":"Expand minimap"))
            {
                if(miniExpanded)miniExpanded=false;
                else { CloseMenus();miniExpanded=true; }
            }
            if(GUI.Button(north,regionShortcut,GUIStyle.none))FitWorld();
            if(GUI.enabled&&north.Contains(Event.current.mousePosition))
                Fill(north,new Color(0,0,0,.32f),6);
            Text(new Rect(north.x,north.y+1,28,16),"N",12,Ink,TextAnchor.MiddleCenter,true);
            Text(new Rect(north.x,north.y,28,16),"N",12,Color.white,TextAnchor.MiddleCenter,true);
            Glyph(new Rect(north.x+5,north.y+17,18,21),"north",Ink);
            Glyph(new Rect(north.x+5,north.y+16,18,21),"north",Color.white);

            if(range!=lastMinimapRange)
            {
                lastMinimapRange=range;
                string distance=range>=1000?$"{range/1000:N1} km":$"{range:N0} m";
                mapJump.tooltip="Click to move the camera  ·  "+distance+" range";
            }
            Vector2 mouse=Event.current.mousePosition;
            bool overControl=expand.Contains(mouse)||north.Contains(mouse);
            if(GUI.Button(overviewRect,overControl?GUIContent.none:mapJump,GUIStyle.none)&&!overControl)
            {
                FinishStroke();
                ResetRoadPlacement();
                Vector2 point=Rect.PointToNormalized(overviewRect,mouse);
                SetFocus(point.x*TerrainMap.Extent,(1-point.y)*TerrainMap.Extent);
                range=Mathf.Min(range,25000);
                pitch=57;
            }

            Frame(zoomBar,12);
            float step=(zoomBar.height-6)/3;
            Rect key=new(zoomBar.x+3,zoomBar.y+3,zoomBar.width-6,step);
            bool enabled=GUI.enabled;
            GUI.enabled=enabled&&range>MinDistance;
            if(IconButton(key,"plus","Zoom in"))ZoomMinimap(.65f);
            key.y+=step;
            Fill(new Rect(key.x+5,key.y,key.width-10,1),new Color(1,1,1,.14f));
            GUI.enabled=enabled&&!framingRegion;
            if(IconButton(key,"minus","Zoom out"))ZoomMinimap(1/.65f);
            key.y+=step;
            Fill(new Rect(key.x+5,key.y,key.width-10,1),new Color(1,1,1,.14f));
            GUI.enabled=enabled;
            if(IconButton(key,"target",map.IsProcedural?"Return to starting location":"Return to Cedar Coast"))ReturnToCoast();
        }

        void ZoomMinimap(float factor)
        {
            float limit=RegionDistance(cameraView.fieldOfView,cameraView.aspect,focusHeight);
            if(factor>1&&range*factor>=limit)FrameRegion();
            else
            {
                framingRegion=false;
                range=Mathf.Clamp(range*factor,MinDistance,limit);
            }
        }

        void DrawCameraFootprint()
        {
            // The minimap is north-up. Project the viewport onto the focus plane
            // and bound its corners, including the horizon at shallow pitch.
            Vector2 center=Project(focus.X,focus.Z),lo=center,hi=center;
            for(int i=0;i<4;i++)
            {
                Ray ray=cameraView.ViewportPointToRay(new Vector3(i%2,i/2,0));
                float distance=ray.direction.y<-.0001f
                    ? Mathf.Clamp((focusHeight-ray.origin.y)/ray.direction.y,0,cameraView.farClipPlane)
                    : cameraView.farClipPlane;
                Vector3 ground=ray.GetPoint(distance);
                Vector2 corner=Project(origin.X+ground.x,origin.Z+ground.z);
                lo=Vector2.Min(lo,corner);
                hi=Vector2.Max(hi,corner);
            }

            // At street scale the entire viewport can be smaller than a pixel.
            // Keep a legible targeting box around the marker at those distances.
            lo=Vector2.Min(lo,center-new Vector2(12,8));
            hi=Vector2.Max(hi,center+new Vector2(12,8));
            Rect box=Rect.MinMaxRect(
                Mathf.Max(overviewRect.x+2,lo.x),Mathf.Max(overviewRect.y+2,lo.y),
                Mathf.Min(overviewRect.xMax-2,hi.x),Mathf.Min(overviewRect.yMax-2,hi.y));
            GUI.DrawTexture(box,Texture2D.whiteTexture,ScaleMode.StretchToFill,true,0,Ink,3,3);
            box=Rect.MinMaxRect(box.x+1,box.y+1,box.xMax-1,box.yMax-1);
            GUI.DrawTexture(box,Texture2D.whiteTexture,ScaleMode.StretchToFill,true,0,Color.white,1.5f,2);
            Fill(new Rect(center.x-5,center.y-5,10,10),Ink,5);
            Fill(new Rect(center.x-3,center.y-3,6,6),new Color(1,.97f,.80f),3);

            Vector2 Project(double x,double z)=>new(
                overviewRect.x+(float)(x/TerrainMap.Extent)*overviewRect.width,
                overviewRect.yMax-(float)(z/TerrainMap.Extent)*overviewRect.height);
        }
    }
}
