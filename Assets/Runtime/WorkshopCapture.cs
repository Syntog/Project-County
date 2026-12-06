using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    public sealed class WorkshopCapture
    {
        // The built-in UI layer also holds in-world placement guides.
        public const int OverlayLayer=5;
        const int FooterHeight=49;
        readonly CaptureBuild build;
        readonly string documents;
        public bool Busy {get;private set;}
        public CaptureBuild Build=>build;

        public WorkshopCapture():this(CaptureBuild.Current(),null){}

        public WorkshopCapture(CaptureBuild build,string documents)
        {this.build=build;this.documents=documents;}

        public IEnumerator TakeSplit(Camera camera,Action<bool> cleanPass,Action<string> finished)
        {
            if(Busy||!camera)yield break;
            Busy=true;
            string notice;
            yield return new WaitForEndOfFrame();
            Texture2D screen=null,other=null,merged=null;
            try
            {
                screen=ScreenCapture.CaptureScreenshotAsTexture();
                if(!screen)throw new InvalidOperationException("The game frame could not be read.");
                int width=screen.width,height=screen.height;
                if(width*2>SystemInfo.maxTextureSize||height>SystemInfo.maxTextureSize)
                    throw new InvalidOperationException("The combined screenshot exceeds the available texture size. Resize the game window.");
                merged=new Texture2D(width*2,height,TextureFormat.RGBA32,false);
                other=CleanFrame(camera,width,height,cleanPass);
                merged.SetPixels32(0,0,width,height,screen.GetPixels32());
                merged.SetPixels32(width,0,width,height,other.GetPixels32());
                byte[] png=merged.EncodeToPNG();
                if(png==null||png.Length==0)throw new InvalidOperationException("The screenshot PNG could not be encoded.");
                string path=BuildCaptureArchive.Save(build,false,png,documents);
                notice="ScreenCap saved · "+Path.GetFileName(path);
            }
            catch(Exception error)
            {
                Debug.LogWarning("Project County screenshot: "+error);
                notice="Screenshot failed · "+error.Message;
            }
            finally
            {
                if(screen)Object.Destroy(screen);
                if(other)Object.Destroy(other);
                if(merged)Object.Destroy(merged);
                Busy=false;
            }
            finished?.Invoke(notice);
        }

        public IEnumerator TakeDebug(string tool,MapPoint focus,float range,int speed,Rect privateArea,Rect privateNotice,
            Func<int,int,Dictionary<string,byte[]>> collect,Action<string> finished)
        {
            if(Busy)yield break;
            Busy=true;
            yield return new WaitForEndOfFrame();
            Task<string> save=null;
            string notice=null;
            Texture2D screen=null,footer=null,merged=null;
            try
            {
                screen=ScreenCapture.CaptureScreenshotAsTexture();
                if(!screen)throw new InvalidOperationException("The game frame could not be read.");
                int width=screen.width,height=screen.height;
                var pixels=screen.GetPixels32();
                Mask(privateArea,pixels,width,height);
                Mask(privateNotice,pixels,width,height);
                string summary=$"Build {build.ShortId}  |  Tool {tool}  |  Speed {speed}x";
                string cameraInfo=FormattableString.Invariant(
                    $"Map X {focus.X:0} Z {focus.Z:0}  |  Range {range:0} m  |  {width}x{height}");
                footer=DebugFooter(width,summary,cameraInfo);
                merged=new Texture2D(width,height+FooterHeight,TextureFormat.RGBA32,false);
                merged.SetPixels32(0,FooterHeight,width,height,pixels);
                merged.SetPixels32(0,0,width,FooterHeight,footer.GetPixels32());
                byte[] png=merged.EncodeToPNG();
                if(png==null||png.Length==0)throw new InvalidOperationException("The screenshot PNG could not be encoded.");
                var entries=collect(width,height);
                entries.Add("screenshot.png",png);
                string root=BuildCaptureArchive.ResolveDocumentsPath(documents);
                save=Task.Run(()=>BuildCaptureArchive.SaveDebug(build,entries,root));
            }
            catch(Exception error)
            {
                Debug.LogWarning("Project County debug report: "+error);
                notice="Debug report failed · "+error.Message;
            }
            finally
            {
                if(screen)Object.Destroy(screen);
                if(footer)Object.Destroy(footer);
                if(merged)Object.Destroy(merged);
            }
            if(save!=null)
            {
                while(!save.IsCompleted)yield return null;
                if(save.IsCompletedSuccessfully)notice="Debug report saved · "+Path.GetFileName(save.Result);
                else
                {
                    var error=save.Exception?.GetBaseException();
                    Debug.LogWarning("Project County debug report: "+error);
                    notice="Debug report failed · "+(error?.Message??"Save interrupted");
                }
            }
            Busy=false;
            finished?.Invoke(notice);
        }

        static void Mask(Rect area,Color32[] pixels,int width,int height)
        {
            if(area.width<=0||area.height<=0)return;
            int left=Mathf.Clamp(Mathf.FloorToInt(area.xMin),0,width);
            int right=Mathf.Clamp(Mathf.CeilToInt(area.xMax),0,width);
            int bottom=Mathf.Clamp(height-Mathf.CeilToInt(area.yMax),0,height);
            int top=Mathf.Clamp(height-Mathf.FloorToInt(area.yMin),0,height);
            Color32 cover=new(16,29,33,255);
            for(int y=bottom;y<top;y++)Array.Fill(pixels,cover,y*width+left,right-left);
        }

        static Texture2D CleanFrame(Camera camera,int width,int height,Action<bool> cleanPass)
        {
            var target=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32);
            var previousTarget=camera.targetTexture;
            var previousActive=RenderTexture.active;
            int previousMask=camera.cullingMask;
            try
            {
                cleanPass?.Invoke(true);
                camera.cullingMask=previousMask&~(1<<OverlayLayer);
                camera.targetTexture=target;
                camera.Render();
                return Read(target);
            }
            finally
            {
                camera.targetTexture=previousTarget;
                camera.cullingMask=previousMask;
                RenderTexture.active=previousActive;
                RenderTexture.ReleaseTemporary(target);
                cleanPass?.Invoke(false);
            }
        }

        static Texture2D DebugFooter(int width,string summary,string camera)
        {
            var font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            int size=Mathf.Clamp(width/43,10,17);
            font.RequestCharactersInTexture(summary+camera,size,FontStyle.Normal);
            var vertices=new List<Vector3>();
            var uv=new List<Vector2>();
            var triangles=new List<int>();
            Line(summary,29);
            Line(camera,9);
            var mesh=new Mesh{name="Screenshot debug footer"};
            mesh.SetVertices(vertices);
            mesh.SetUVs(0,uv);
            mesh.SetTriangles(triangles,0);
            var target=RenderTexture.GetTemporary(width,FooterHeight,0,RenderTextureFormat.ARGB32);
            var previous=RenderTexture.active;
            try
            {
                RenderTexture.active=target;
                GL.Clear(false,true,new Color(.055f,.10f,.12f,1));
                GL.PushMatrix();
                try
                {
                    GL.LoadPixelMatrix(0,width,0,FooterHeight);
                    if(font.material.SetPass(0))Graphics.DrawMeshNow(mesh,Matrix4x4.identity);
                }
                finally {GL.PopMatrix();}
                return Read(target);
            }
            finally
            {
                RenderTexture.active=previous;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(mesh);
            }

            void Line(string value,int baseline)
            {
                float x=12;
                foreach(char c in value)
                {
                    if(!font.GetCharacterInfo(c,out var glyph,size,FontStyle.Normal))continue;
                    if(x+glyph.maxX>width-8)break;
                    int i=vertices.Count;
                    vertices.Add(new Vector3(x+glyph.minX,baseline+glyph.minY,0));
                    vertices.Add(new Vector3(x+glyph.minX,baseline+glyph.maxY,0));
                    vertices.Add(new Vector3(x+glyph.maxX,baseline+glyph.maxY,0));
                    vertices.Add(new Vector3(x+glyph.maxX,baseline+glyph.minY,0));
                    uv.Add(glyph.uvBottomLeft);uv.Add(glyph.uvTopLeft);uv.Add(glyph.uvTopRight);uv.Add(glyph.uvBottomRight);
                    triangles.Add(i);triangles.Add(i+1);triangles.Add(i+2);
                    triangles.Add(i);triangles.Add(i+2);triangles.Add(i+3);
                    x+=glyph.advance;
                }
            }
        }

        static Texture2D Read(RenderTexture target)
        {
            RenderTexture.active=target;
            var result=new Texture2D(target.width,target.height,TextureFormat.RGBA32,false);
            try
            {
                result.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
                return result;
            }
            catch {Object.Destroy(result);throw;}
        }
    }
}
