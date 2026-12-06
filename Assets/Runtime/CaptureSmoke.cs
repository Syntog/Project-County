#if COUNTY_CAPTURE_SMOKE
using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed class CaptureSmoke : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Load()=>new GameObject("Capture smoke").AddComponent<CaptureSmoke>();

        IEnumerator Start()
        {
            yield return null;
            var workshop=FindFirstObjectByType<TerrainWorkshop>();
            typeof(TerrainWorkshop).GetField("openWorkshop",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(workshop,true);
            for(int i=0;i<28;i++)yield return null;
            var camera=Camera.main;
            var root=Path.Combine(Path.GetTempPath(),"CountyScreenshotSmoke-"+Guid.NewGuid().ToString("N"));
            var build=new CaptureBuild{id=new string('d',40),title="Screenshot test",releasedAt="2026-12-06T18:00:00Z"};
            var capture=new WorkshopCapture(build,root);
            string notice=null;
            int mask=camera.cullingMask;
            yield return capture.Take(camera,false,"Explore",TerrainMap.Start,5400,1,null,text=>notice=text);
            if(notice==null||!notice.StartsWith("ScreenCap saved")){ Fail(notice);yield break; }
            var withAndWithout=Read("Project County ScreenCaps");
            int width=Screen.width,height=Screen.height;
            Color left=withAndWithout.GetPixel(36,height-85),right=withAndWithout.GetPixel(36+width,height-85);
            Color sceneLeft=withAndWithout.GetPixel(width/2,height/2);
            Color sceneRight=withAndWithout.GetPixel(width+width/2,height/2);
            if(withAndWithout.width!=width*2||withAndWithout.height!=height||right.g-left.g<.15f||
                sceneLeft.maxColorComponent<.14f||Mathf.Abs(sceneLeft.g-sceneRight.g)>.075f||
                camera.cullingMask!=mask||camera.targetTexture!=null)
            { Fail("F10 rendered an unexpected HUD or scene: "+left+" "+right+" "+sceneLeft+" "+sceneRight);yield break; }
            yield return capture.Take(camera,true,"Roads / Curved",TerrainMap.Start,5400,3,null,text=>notice=text);
            if(notice==null||!notice.StartsWith("Debug capture saved")){ Fail(notice);yield break; }
            var debug=Read("Project County Debug Captures");
            int glyphs=0;
            for(int y=1;y<47;y++)
            for(int x=1;x<Math.Min(600,width);x++)
                if(debug.GetPixel(x,y).r>.5f)glyphs++;
            if(debug.width!=width||debug.height!=height+49||glyphs<150||debug.GetPixel(width/2,height/2+49).maxColorComponent<.14f)
            { Fail("F9 was missing readable diagnostics. Footer ink: "+glyphs);yield break; }
            Debug.Log("Capture smoke passed: F10 HUD and clean halves; F9 single screenshot and footer. "+root);
            Application.Quit(0);

            Texture2D Read(string archive)
            {
                var path=Directory.GetFiles(Path.Combine(root,archive), "*.png",SearchOption.AllDirectories)[0];
                var image=new Texture2D(2,2);
                if(!image.LoadImage(File.ReadAllBytes(path)))throw new Exception("Invalid PNG "+path);
                return image;
            }
            void Fail(string message){Debug.LogError(message+" "+root);Application.Quit(1);}
        }
    }
}
#endif
