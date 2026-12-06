#if COUNTY_CAPTURE_SMOKE
using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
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
            const BindingFlags privateInstance=BindingFlags.Instance|BindingFlags.NonPublic;
            var workshopType=typeof(TerrainWorkshop);
            workshopType.GetField("openWorkshop",privateInstance).SetValue(workshop,true);
            for(int i=0;i<28;i++)yield return null;
            var camera=Camera.main;
            var root=Path.Combine(Path.GetTempPath(),"CountyScreenshotSmoke-"+Guid.NewGuid().ToString("N"));
            var build=new CaptureBuild{id=new string('d',40),title="Screenshot test",releasedAt="2026-12-06T18:00:00Z"};
            var capture=new WorkshopCapture(build,root);
            workshopType.GetField("capture",privateInstance).SetValue(workshop,capture);
            string notice=null;
            bool headless=Application.isBatchMode;
            int mask=camera.cullingMask;
            yield return capture.TakeSplit(camera,null,text=>notice=text);
            if(notice==null||!notice.StartsWith("ScreenCap saved")){ Fail(notice);yield break; }
            var withAndWithout=Read(File.ReadAllBytes(Find("Project County ScreenCaps","*.png")));
            int width=Screen.width,height=Screen.height;
            Color left=withAndWithout.GetPixel(36,height-85),right=withAndWithout.GetPixel(36+width,height-85);
            Color sceneLeft=withAndWithout.GetPixel(width/2,height/2);
            Color sceneRight=withAndWithout.GetPixel(width+width/2,height/2);
            if(withAndWithout.width!=width*2||withAndWithout.height!=height||sceneRight.maxColorComponent<.14f||
                (!headless&&(right.g-left.g<.15f||sceneLeft.maxColorComponent<.14f||Mathf.Abs(sceneLeft.g-sceneRight.g)>.075f))||
                camera.cullingMask!=mask||camera.targetTexture!=null)
            { Fail("F10 rendered an unexpected HUD or scene: "+left+" "+right+" "+sceneLeft+" "+sceneRight);yield break; }
            Debug.LogWarning("Debug capture test warning at 127.0.0.2");
            workshopType.GetMethod("StartDebugCapture",privateInstance).Invoke(workshop,new object[]{"Water shoreline test",true});
            while(capture.Busy)yield return null;
            string zipPath=Find("Project County Debug Captures","*.zip");
            using var zip=ZipFile.OpenRead(zipPath);
            var debug=Read(ReadEntry("screenshot.png"));
            var diagnostic=Read(ReadEntry("diagnostic.png"));
            string json=Text("report.json");
            string logs=Text("player-log.txt");
            if(!json.Contains("\"schemaVersion\": 1")||!json.Contains("County/Land")||
                !Text("frames.csv").Contains("water_mesh_update_ms")||!Text("map-save.json").Contains("\"samples\"")||
                !Text("note.txt").Contains("Water shoreline test")||!logs.Contains("Debug capture test warning")||
                logs.Contains("127.0.0.2"))
            { Fail("F9 report was missing diagnostics, privacy redaction or the requested map and note.");yield break; }
            int glyphs=0;
            for(int y=1;y<47;y++)
            for(int x=1;x<Math.Min(600,width);x++)
                if(debug.GetPixel(x,y).r>.5f)glyphs++;
            if(debug.width!=width||debug.height!=height+49||glyphs<150||
                (!headless&&debug.GetPixel(width/2,height/2+49).maxColorComponent<.14f)||
                diagnostic.width!=width||diagnostic.height!=height||diagnostic.GetPixel(width/2,height/2).maxColorComponent<.14f)
            { Fail("F9 was missing readable diagnostics. Footer ink: "+glyphs);yield break; }
            foreach(string tool in new[]{"Water","Roads / Straight"})
            {
                var image=WorkshopRenderDiagnostics.Render(camera,width,height,tool,
                    (TerrainTiles)workshopType.GetField("tiles",privateInstance).GetValue(workshop),
                    (WaterView)workshopType.GetField("waterView",privateInstance).GetValue(workshop),
                    (RoadView)workshopType.GetField("roadView",privateInstance).GetValue(workshop));
                if(!image||image.EncodeToPNG().Length==0||camera.cullingMask!=mask||camera.targetTexture!=null)
                { Fail("The diagnostic pass did not render or restore the view for "+tool);yield break; }
                Destroy(image);
            }
            Debug.Log("Capture smoke passed: F10 clean render and F9 ZIP, screenshot, diagnostics, redacted log, timing data, map, and note. "+root);
            Application.Quit(0);

            string Find(string archive,string pattern)=>Directory.GetFiles(Path.Combine(root,archive),pattern,SearchOption.AllDirectories)[0];
            string Text(string file)=>System.Text.Encoding.UTF8.GetString(ReadEntry(file));
            byte[] ReadEntry(string file)
            {
                using var stream=zip.GetEntry(file).Open();
                using var output=new MemoryStream();
                stream.CopyTo(output);
                return output.ToArray();
            }
            Texture2D Read(byte[] bytes)
            {
                var image=new Texture2D(2,2);
                if(!image.LoadImage(bytes))throw new Exception("Invalid report PNG");
                return image;
            }
            void Fail(string message){Debug.LogError(message+" "+root);Application.Quit(1);}
        }
    }
}
#endif
