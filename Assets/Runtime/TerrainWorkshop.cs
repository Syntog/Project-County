using System;
using System.IO;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed class TerrainWorkshop : MonoBehaviour
    {
        const float MaxDistance=1850000, MinDistance=28, EditDistance=10500;
        static readonly Color Ink=new(.06f,.13f,.15f);
        static readonly Color Accent=new(.51f,.86f,.75f);
        static readonly Color Warm=new(.98f,.78f,.44f);
        static readonly Color Muted=new(.66f,.75f,.74f);
        readonly TerrainMap map=new();
        TerrainTiles tiles;
        Camera cameraView;
        MapPoint focus,origin;
        float range=5400,heading=-8,pitch=54,radius=280,strength=.70f,targetHeight=80;
        float heldSeconds,noticeUntil;
        bool contours,editing,picking,sculpting,editingHeightText;
        string notice="",targetText="80";
        BrushMode brushMode;
        LineRenderer ring;
        Material ringMaterial;
        Texture2D overview,panelTexture,buttonTexture,highlightTexture;
        GUIStyle panel,title,caption,body,action,activeAction,field;
        Rect banner,toolbar,inspector,navigation;
        Rect overviewRect;
        string SavePath => Path.Combine(Application.persistentDataPath,"FoundationMap.json");

        void Awake()
        {
            Application.targetFrameRate=60;
            focus=TerrainMap.Start;
            var viewer=new GameObject("Perspective survey camera",typeof(Camera));
            viewer.transform.SetParent(transform,false);
            cameraView=viewer.GetComponent<Camera>();
            viewer.tag="MainCamera";
            cameraView.fieldOfView=49;
            cameraView.clearFlags=CameraClearFlags.SolidColor;
            cameraView.backgroundColor=new Color(.53f,.68f,.72f);
            var scenery=new GameObject("Streamed terrain tiles");
            scenery.transform.SetParent(transform,false);
            tiles=new TerrainTiles(scenery.transform,map);
            var indicator=new GameObject("Sculpting footprint",typeof(LineRenderer));
            indicator.transform.SetParent(transform,false);
            ring=indicator.GetComponent<LineRenderer>();
            ringMaterial=new Material(Resources.Load<Shader>("CountyGuide"));
            ring.sharedMaterial=ringMaterial;
            ring.loop=true;ring.positionCount=80;ring.enabled=false;
            CreateOverview();
            UpdateCamera();
        }

        void CreateOverview()
        {
            const int size=160;
            overview=new Texture2D(size,size,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
            var pixels=new Color32[size*size];
            for(int z=0;z<size;z++)
            for(int x=0;x<size;x++)
            {
                float h=TerrainMap.BaseHeight(x*TerrainMap.Extent/size,z*TerrainMap.Extent/size);
                pixels[z*size+x]=h<=0?new Color(.12f,.31f,.37f):
                    Color.Lerp(new Color(.29f,.47f,.33f),new Color(.68f,.65f,.43f),Mathf.Clamp01(h/450));
            }
            overview.SetPixels32(pixels);
            overview.Apply();
        }

        void UpdateCamera()
        {
            origin=new MapPoint(Math.Round(focus.X/4096)*4096,Math.Round(focus.Z/4096)*4096);
            Quaternion rotation=Quaternion.Euler(pitch,heading,0);
            Vector3 center=focus.RelativeTo(origin,map.Height(focus));
            Vector3 position=center-rotation*Vector3.forward*range;
            var under=new MapPoint(origin.X+position.x,origin.Z+position.z);
            position.y=Mathf.Max(position.y,map.Height(under)+9);
            cameraView.transform.SetPositionAndRotation(position,rotation);
            cameraView.nearClipPlane=Mathf.Max(.25f,range*.00045f);
            cameraView.farClipPlane=Mathf.Max(90000,range*3+60000);
        }

        void Update()
        {
            Layout();
            ReadInputs();
            UpdateCamera();
            tiles.Contours=contours;
            tiles.Update(focus,origin,range);
        }

        void Layout()
        {
            float w=Screen.width,h=Screen.height;
            banner=new Rect(17,16,Mathf.Min(440,w*.55f),82);
            toolbar=new Rect(17,h-85,Mathf.Min(w-34,685),68);
            inspector=new Rect(w-300,16,283,editing?258:101);
            navigation=new Rect(w-235,h-240,218,223);
            overviewRect=new Rect(navigation.x+13,navigation.y+28,192,144);
        }

        bool OnInterface(Vector2 pointer) =>
            banner.Contains(pointer)||toolbar.Contains(pointer)||inspector.Contains(pointer)||navigation.Contains(pointer);

        void ReadInputs()
        {
            bool text=editingHeightText;
            if(!text)
            {
                if(Input.GetKeyDown(KeyCode.Home)) FitWorld();
                if(Input.GetKeyDown(KeyCode.Escape))
                { FinishStroke(); editing=false; picking=false; }
                bool ctrl=Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.RightControl);
                if(ctrl&&Input.GetKeyDown(KeyCode.Z)){FinishStroke();History(false);}
                if(ctrl&&Input.GetKeyDown(KeyCode.Y)){FinishStroke();History(true);}
            }
            Vector2 pointer=new(Input.mousePosition.x,Screen.height-Input.mousePosition.y);
            bool onInterface=OnInterface(pointer);
            float dt=Time.unscaledDeltaTime;
            bool orbit=Input.GetMouseButton(1), pan=Input.GetMouseButton(2);
            if(!sculpting && !onInterface)
            {
                if(orbit)
                {
                    heading+=Input.GetAxisRaw("Mouse X")*3.3f;
                    pitch=Mathf.Clamp(pitch-Input.GetAxisRaw("Mouse Y")*2.7f,18,88);
                }
                if(pan) Move(-Input.GetAxisRaw("Mouse X")*range*.021f,-Input.GetAxisRaw("Mouse Y")*range*.021f);
                float wheel=Input.mouseScrollDelta.y;
                if(wheel!=0)
                {
                    bool anchored=PickGround(out MapPoint before);
                    range=Mathf.Clamp(range*Mathf.Pow(.78f,wheel),MinDistance,MaxDistance);
                    UpdateCamera();
                    if(anchored&&PickGround(out MapPoint after))
                        SetFocus(focus.X+before.X-after.X,focus.Z+before.Z-after.Z);
                }
            }
            if(!sculpting && !text)
            {
                float multiplier=(Input.GetKey(KeyCode.LeftShift)?2.2f:1);
                float pace=range*dt*.88f*multiplier;
                float east=(Input.GetKey(KeyCode.D)||Input.GetKey(KeyCode.RightArrow)?1:0)-
                    (Input.GetKey(KeyCode.A)||Input.GetKey(KeyCode.LeftArrow)?1:0);
                float north=(Input.GetKey(KeyCode.W)||Input.GetKey(KeyCode.UpArrow)?1:0)-
                    (Input.GetKey(KeyCode.S)||Input.GetKey(KeyCode.DownArrow)?1:0);
                if(east!=0||north!=0)Move(east*pace,north*pace);
            }
            UpdateCamera();
            if(sculpting&&!Input.GetMouseButton(0)) FinishStroke();
            ring.enabled=false;
            if(!editing||onInterface||orbit||pan)return;
            if(range>EditDistance)
            {
                if(Input.GetMouseButtonDown(0)) Notify("Zoom closer to sculpt terrain.");
                return;
            }
            if(!PickGround(out MapPoint point)) return;
            DrawFootprint(point);
            if(Input.GetMouseButtonDown(0))
            {
                if(picking)
                {
                    targetHeight=Mathf.Round(map.Height(point)*10)/10;
                    targetText=targetHeight.ToString("0.0");
                    picking=false;
                    Notify("Elevation sampled");
                    return;
                }
                map.BeginStroke();sculpting=true;heldSeconds=.045f;
            }
            if(!sculpting)return;
            heldSeconds=Mathf.Min(.16f,heldSeconds+dt);
            if(heldSeconds<.048f)return;
            BrushMode mode=brushMode;
            if(Input.GetKey(KeyCode.LeftShift)&&mode==BrushMode.Raise) mode=BrushMode.Lower;
            if(Input.GetKey(KeyCode.LeftShift)&&mode==BrushMode.Lower&&brushMode==BrushMode.Lower) mode=BrushMode.Raise;
            map.Dab(point,radius,strength,heldSeconds,mode,targetHeight);
            heldSeconds=0;
        }

        void SetFocus(double x,double z) =>
            focus=new MapPoint(Math.Max(0,Math.Min(TerrainMap.Extent,x)),Math.Max(0,Math.Min(TerrainMap.Extent,z)));
        void Move(float east,float north)
        {
            Vector3 delta=Quaternion.Euler(0,heading,0)*new Vector3(east,0,north);
            SetFocus(focus.X+delta.x,focus.Z+delta.z);
        }

        bool PickGround(out MapPoint hit)
        {
            hit=default;
            Ray ray=cameraView.ScreenPointToRay(Input.mousePosition);
            if(ray.direction.y>-.008f)return false;
            float limit=Mathf.Min(cameraView.farClipPlane,(TerrainMap.MinHeight-ray.origin.y)/ray.direction.y+2);
            float last=0;
            for(float t=0;t<limit;t+=Mathf.Clamp(t*.065f,4,Mathf.Max(35,range*.018f)))
            {
                Vector3 p=ray.GetPoint(t);
                var point=new MapPoint(origin.X+p.x,origin.Z+p.z);
                if(p.y>map.Height(point)){last=t;continue;}
                float a=last,b=t;
                for(int i=0;i<13;i++)
                {
                    float mid=(a+b)*.5f;
                    p=ray.GetPoint(mid);
                    if(p.y>map.Height(new MapPoint(origin.X+p.x,origin.Z+p.z)))a=mid;
                    else b=mid;
                }
                p=ray.GetPoint(b);
                hit=new MapPoint(origin.X+p.x,origin.Z+p.z);
                return hit.X>=0&&hit.Z>=0&&hit.X<=TerrainMap.Extent&&hit.Z<=TerrainMap.Extent;
            }
            return false;
        }

        void DrawFootprint(MapPoint center)
        {
            ring.enabled=true;
            ring.startWidth=ring.endWidth=Mathf.Clamp(range*.003f,.8f,23);
            ring.startColor=ring.endColor=picking?Warm:Accent;
            for(int i=0;i<ring.positionCount;i++)
            {
                double angle=i*Math.PI*2/ring.positionCount;
                var edge=new MapPoint(center.X+radius*Math.Cos(angle),center.Z+radius*Math.Sin(angle));
                ring.SetPosition(i,edge.RelativeTo(origin,map.Height(edge)+Mathf.Max(1.1f,range*.00025f)));
            }
        }

        void FinishStroke()
        {
            if(!sculpting)return;
            map.EndStroke();
            sculpting=false;
        }
        void History(bool forward)
        {
            if(forward?map.Redo():map.Undo())Notify(forward?"Stroke restored":"Stroke undone");
        }
        void Notify(string value){notice=value;noticeUntil=Time.unscaledTime+4;}
        void FitWorld()
        {
            FinishStroke();editing=false;
            focus=new MapPoint(TerrainMap.Extent*.5,TerrainMap.Extent*.5);
            range=MaxDistance;heading=0;pitch=88;Notify("Full region");
        }
        void ReturnToCoast()
        {
            FinishStroke();focus=TerrainMap.Start;range=5400;heading=-8;pitch=54;
            Notify("Cedar Coast");
        }

        void Save()
        {
            FinishStroke();
            try { map.Save(SavePath);Notify("Terrain saved"); }
            catch(IOException error) { Notify("Save failed · "+error.Message); }
            catch(UnauthorizedAccessException error) { Notify("Save failed · "+error.Message); }
        }
        void Load()
        {
            FinishStroke();
            try
            {
                if(!File.Exists(SavePath)){Notify("Create a terrain save first");return;}
                map.Load(SavePath);Notify("Terrain save opened");
            }
            catch(Exception error) { Notify("Load failed · "+error.Message); }
        }

        GUIStyle Skin(int size,Color color,bool bold=false)
        {
            return new GUIStyle(GUI.skin.label){fontSize=size,fontStyle=bold?FontStyle.Bold:FontStyle.Normal,
                normal={textColor=color},wordWrap=false};
        }
        static Texture2D Solid(Color color)
        {
            var tex=new Texture2D(1,1);
            tex.SetPixel(0,0,color);tex.Apply();
            return tex;
        }
        void Styles()
        {
            if(panel!=null)return;
            panelTexture=Solid(new Color(Ink.r,Ink.g,Ink.b,.96f));
            buttonTexture=Solid(new Color(.14f,.24f,.25f));
            highlightTexture=Solid(Accent);
            panel=new GUIStyle(GUI.skin.box){normal={background=panelTexture}};
            title=Skin(29,Color.white,true);
            body=Skin(14,new Color(.92f,.96f,.93f));
            caption=Skin(12,Muted,true);
            action=new GUIStyle(GUI.skin.button){fontSize=13,fontStyle=FontStyle.Bold,
                normal={background=buttonTexture,textColor=Color.white},
                hover={background=highlightTexture,textColor=Ink},
                active={background=highlightTexture,textColor=Ink}};
            activeAction=new GUIStyle(action){normal={background=highlightTexture,textColor=Ink}};
            field=new GUIStyle(GUI.skin.textField){fontSize=14,padding=new RectOffset(6,5,3,3)};
        }

        void OnGUI()
        {
            if(tiles==null)return;
            Styles();
            Layout();
            GUI.Box(banner,GUIContent.none,panel);
            GUI.Label(new Rect(banner.x+14,banner.y+8,banner.width-28,20),"PROJECT COUNTY  /  TERRAIN WORKSHOP",caption);
            GUI.Label(new Rect(banner.x+12,banner.y+24,banner.width-24,43),"Cedar Coast",title);
            GUI.Label(new Rect(banner.x+15,banner.y+61,banner.width-30,16),"1,000 × 1,000 MILE REGION",caption);
            DrawToolbar();
            DrawInspector();
            DrawNavigation();
            editingHeightText = editing && brushMode==BrushMode.Flatten && GUI.GetNameOfFocusedControl()=="height";
        }

        void DrawToolbar()
        {
            GUI.Box(toolbar,GUIContent.none,panel);
            string help=editing?(range>EditDistance?"Zoom in to sculpt terrain":picking?"Click the ground to sample its elevation":
                "Drag to sculpt  •  Shift reverses raise/lower  •  Ctrl+Z undo  •  Ctrl+Y redo"):
                "Right drag to orbit  •  Middle drag or WASD to pan  •  Scroll to zoom";
            GUI.Label(new Rect(toolbar.x+11,toolbar.y+4,toolbar.width-19,22),
                Time.unscaledTime<noticeUntil?notice:help,body);
            string[] names={"Explore","Raise","Lower","Smooth","Flatten"};
            float width=(toolbar.width-26)/names.Length;
            for(int i=0;i<names.Length;i++)
            {
                bool selected=i==0?!editing:editing && (int)brushMode==i-1;
                if(!GUI.Button(new Rect(toolbar.x+10+i*width,toolbar.y+31,width-5,26),names[i],selected?activeAction:action))continue;
                FinishStroke();picking=false;editing=i!=0;
                if(editing)brushMode=(BrushMode)(i-1);
            }
        }

        void DrawInspector()
        {
            GUI.Box(inspector,GUIContent.none,panel);
            float x=inspector.x+13,y=inspector.y+9,w=inspector.width-26;
            GUI.Label(new Rect(x,y,w,20),editing?"TERRAIN BRUSH":"MAP OPTIONS",caption);
            if(editing)
            {
                GUI.Label(new Rect(x,y+27,w,18),"Radius   "+radius.ToString("0")+" m",body);
                radius=GUI.HorizontalSlider(new Rect(x,y+49,w,15),radius,24,1600);
                GUI.Label(new Rect(x,y+67,w,18),"Strength   "+Mathf.RoundToInt(strength*100)+"%",body);
                strength=GUI.HorizontalSlider(new Rect(x,y+89,w,15),strength,.05f,1f);
                if(brushMode==BrushMode.Flatten)
                {
                    GUI.Label(new Rect(x,y+108,110,22),"Target (meters)",body);
                    GUI.SetNextControlName("height");
                    string value=GUI.TextField(new Rect(x+111,y+108,62,22),targetText,10,field);
                    if(value!=targetText)
                    {
                        targetText=value;
                        if(float.TryParse(value,out float entered)&&float.IsFinite(entered))
                            targetHeight=Mathf.Clamp(entered,TerrainMap.MinHeight,TerrainMap.MaxHeight);
                    }
                    if(GUI.Button(new Rect(x+179,y+108,w-179,22),"Sample",picking?activeAction:action))
                        picking=!picking;
                }
                y+=136;
            }
            if(GUI.Button(new Rect(x,y+17,w,27),"Contour lines",contours?activeAction:action))contours=!contours;
            GUI.enabled=map.CanUndo;
            if(GUI.Button(new Rect(x,y+53,w*.5f-3,27),"Undo",action))History(false);
            GUI.enabled=map.CanRedo;
            if(GUI.Button(new Rect(x+w*.5f+3,y+53,w*.5f-3,27),"Redo",action))History(true);
            GUI.enabled=true;
            if(editing)GUI.Label(new Rect(x,y+86,w,20),map.EditCount.ToString("N0")+" edited elevation samples",caption);
        }

        void DrawNavigation()
        {
            GUI.Box(navigation,GUIContent.none,panel);
            GUI.Label(new Rect(navigation.x+13,navigation.y+6,192,20),"REGIONAL OVERVIEW",caption);
            GUI.DrawTexture(overviewRect,overview,ScaleMode.StretchToFill);
            float nx=(float)(focus.X/TerrainMap.Extent),nz=(float)(focus.Z/TerrainMap.Extent);
            float ox=overviewRect.x+nx*overviewRect.width,oy=overviewRect.yMax-nz*overviewRect.height;
            Color color=GUI.color;GUI.color=Warm;
            GUI.DrawTexture(new Rect(ox-4,oy-1,8,2),Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(ox-1,oy-4,2,8),Texture2D.whiteTexture);
            GUI.color=color;
            Event input=Event.current;
            if(input.type==EventType.MouseDown&&input.button==0&&overviewRect.Contains(input.mousePosition))
            {
                float px=(input.mousePosition.x-overviewRect.x)/overviewRect.width;
                float pz=(overviewRect.yMax-input.mousePosition.y)/overviewRect.height;
                SetFocus(px*TerrainMap.Extent,pz*TerrainMap.Extent);
                range=Mathf.Min(range,25000);pitch=57;
                input.Use();
            }
            float x=navigation.x+13,y=navigation.y+178;
            if(GUI.Button(new Rect(x,y,46,24),"Coast",action))ReturnToCoast();
            if(GUI.Button(new Rect(x+49,y,50,24),"Region",action))FitWorld();
            if(GUI.Button(new Rect(x+102,y,44,24),"Save",action))Save();
            if(GUI.Button(new Rect(x+149,y,44,24),"Load",action))Load();
            GUI.Label(new Rect(x,y+25,196,18),range>=1000?(range/1000).ToString("0.0")+" km camera range":range.ToString("0")+" m camera range",caption);
        }

        void OnDestroy()
        {
            tiles?.Dispose();
            Destroy(ringMaterial);Destroy(overview);Destroy(panelTexture);Destroy(buttonTexture);Destroy(highlightTexture);
        }
    }
}
