using System;
using System.Collections;
using System.Collections.Generic;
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

        public WorkshopCapture():this(CaptureBuild.Current(),null){}

        public WorkshopCapture(CaptureBuild build,string documents)
        {this.build=build;this.documents=documents;}

        public IEnumerator Take(Camera camera,bool debug,string tool,MapPoint focus,float range,int speed,
            Action<bool> cleanPass,Action<string> finished)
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
                int outputWidth=debug?width:width*2,outputHeight=debug?height+FooterHeight:height;
                if(outputWidth>SystemInfo.maxTextureSize||outputHeight>SystemInfo.maxTextureSize)
                    throw new InvalidOperationException("The combined screenshot exceeds the available texture size. Resize the game window.");
                merged=new Texture2D(outputWidth,outputHeight,TextureFormat.RGBA32,false);
                if(debug)
                {
                    string summary=$"Build {build.ShortId}  |  Tool {tool}  |  Speed {speed}x";
                    string cameraInfo=FormattableString.Invariant(
                        $"Map X {focus.X:0} Z {focus.Z:0}  |  Range {range:0} m  |  {width}x{height}");
                    other=DebugFooter(width,summary,cameraInfo);
                    merged.SetPixels32(0,FooterHeight,width,height,screen.GetPixels32());
                    merged.SetPixels32(0,0,width,FooterHeight,other.GetPixels32());
                }
                else
                {
                    other=CleanFrame(camera,width,height,cleanPass);
                    merged.SetPixels32(0,0,width,height,screen.GetPixels32());
                    merged.SetPixels32(width,0,width,height,other.GetPixels32());
                }
                byte[] png=merged.EncodeToPNG();
                if(png==null||png.Length==0)throw new InvalidOperationException("The screenshot PNG could not be encoded.");
                string path=BuildCaptureArchive.Save(build,debug,png,documents);
                notice=(debug?"Debug capture saved":"ScreenCap saved")+" · "+System.IO.Path.GetFileName(path);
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
