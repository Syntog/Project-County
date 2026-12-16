#if COUNTY_CAPTURE_SMOKE
using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class CaptureSmoke
    {
        static IEnumerator MeasureSmoke(TerrainWorkshop workshop,RenderTexture target,Action<string,bool,Vector2?> shot)
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var type=typeof(TerrainWorkshop);
            T Read<T>(string name)=>(T)type.GetField(name,flags).GetValue(workshop);
            void Write(string name,object value)=>type.GetField(name,flags).SetValue(workshop,value);
            object Call(string method,params object[] args)=>type.GetMethod(method,flags).Invoke(workshop,args);
            static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
            void Click(string field,float offset)
            {
                var rect=Read<Rect>(field);
                var p=new Vector2(rect.x+offset,rect.center.y);
                Check((bool)Call("OnFixedInterface",p),"Unprotected measurement control.");
                PaintHud(workshop,target,p*Read<float>("uiScale"));
                Call("Layout");
            }
            void Pointer(MapPoint? point,bool down=false,bool held=false,bool up=false)=>
                Call("MeasurePointer",point,down,held,up);
            bool Pinned()=>Read<bool>("measurePinned");
            MapPoint? StartPoint()=>Read<MapPoint?>("measureStart");
            MapMeasurements Result()=>new(StartPoint().Value,Read<MapPoint>("measureEnd"));

            Write("pendingWorld",FringeGrowthCheck.World());
            while(Read<TerrainMap>("map")==null)yield return null;
            var map=Read<TerrainMap>("map");
            var session=Read<TerrainSession>("session");
            FringeGrowthCheck.SetUp(map,session);
            FringeGrowthCheck.Grow(map,session);
            var focus=FringeGrowthCheck.Focus;
            MapPoint At(double east,double north)=>new(focus.X+east,focus.Z+north);
            Call("SetFocus",focus.X,focus.Z);
            Write("range",1120f);Write("pitch",65f);Write("heading",30f);
            for(int i=0;i<145;i++)yield return null;
            Write("noticeUntil",0f);

            MapPoint Pick(MapPoint p)
            {
                var camera=Read<Camera>("cameraView");
                var screen=(Vector3)Call("MeasureProjection",p);
                var ui=new Vector2(screen.x,Screen.height-screen.y)/Read<float>("uiScale");
                Check(screen.z>0&&!(bool)Call("OnInterface",ui),"Measurement endpoint blocked by UI.");
                var ray=(Ray)Call("MeasureRay",screen);
                Check(TerrainWorkshop.TryHoverPoint(map,Read<MapPoint>("origin"),ray,
                    camera.farClipPlane/Vector3.Dot(ray.direction,camera.transform.forward),out var hit)
                    &&new MapMeasurements(hit,p).Feet<.05,"Map hit missed its displayed endpoint.");
                return hit;
            }

            int roads=map.Roads.Roads.Count,properties=map.Towns.RuralProperties.Count;
            Click("toolbar",5.5f*TerrainWorkshop.TabWidth);
            Check((string)Call("CaptureTool")=="Measure distance","Measure did not start in distance mode.");
            var start=Pick(At(-310,310));
            var end=Pick(At(310,-310));
            Pointer(start,true,true);
            Pointer(start,up:true);
            Pointer(end);
            Check(!Pinned()&&Result().Direction=="SE"&&Math.Abs(Result().Miles-Math.Sqrt(2)*620/1609.344)<.0001,
                "Moving without a held button did not preview distance.");
            shot("measure-distance",false,null);
            Pointer(end,true,true);
            Pointer(focus);
            Check(Pinned()&&Result().Direction=="SE","Second click did not lock the line.");
            Pointer(focus,true,true);
            Pointer(At(1609.344,0));
            Check(!Pinned()&&Math.Abs(Result().Miles-1)<1e-8,"New line was not one mile.");
            Click("contextRow",150);
            Check(!StartPoint().HasValue&&Read<bool>("measureArea"),"Area retained the distance.");
            Write("range",560f);Write("heading",16f);Write("pitch",77f);
            for(int i=0;i<40;i++)yield return null;
            start=At(-146,95);
            end=At(55.168,-5.584);
            Pick(start);Pick(end);
            Pointer(start,true,true);
            Pointer(focus,held:true);
            Check(!Pinned()&&Result().Acres>0,"No live area while dragging.");
            Pointer(end,up:true);
            Pointer(At(-1,-1));
            Check(Pinned()&&Math.Abs(Result().Acres-5)<1e-8,"Expected a five-acre rectangle.");
            shot("measure-area",false,null);
            Write("heading",83f);Write("range",920f);
            yield return null;
            Check(Pinned()&&Math.Abs(Result().Acres-5)<1e-8,"View changes moved the selection.");
            Click("contextRow",240);
            Check(!StartPoint().HasValue,"Clear retained a corner.");
            Pointer(null,true,true);
            Check(!StartPoint().HasValue,"Click off the map started a measurement.");
            Pointer(start,true,true);Pointer(start,up:true);
            Check(!StartPoint().HasValue,"A click pinned an empty rectangle.");
            Pointer(end,true,true);Pointer(start,held:true);Pointer(null,up:true);
            Check(Pinned()&&Math.Abs(Result().Acres-5)<1e-8,"HUD release lost the last valid point.");
            Call("FitWorld");
            yield return null;
            Check(Pinned(),"Region view discarded measurement.");
            var camera=Read<Camera>("cameraView");
            var ray=(Ray)Call("MeasureRay",new Vector3(Screen.width*.5f,Screen.height*.5f,0));
            Check(TerrainWorkshop.TryHoverPoint(map,Read<MapPoint>("origin"),ray,camera.farClipPlane,out var center),
                "No map hit at region zoom.");
            Pointer(center,true,true);
            Pointer(new MapPoint(center.X+1609.344,center.Z+1609.344),up:true);
            Check(Math.Abs(Result().Acres-640)<1e-6,"Region view lost the scale of one square mile.");
            Click("toolbar",TerrainWorkshop.TabWidth*1.5f);
            Check(!StartPoint().HasValue&&Read<bool>("roadTool"),"Roads inherited the measurement.");
            Check(map.Roads.Roads.Count==roads&&map.Towns.RuralProperties.Count==properties,
                "Measuring changed simulation content.");
        }
    }
}
#endif
