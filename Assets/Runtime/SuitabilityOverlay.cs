using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    // Only immutable survey data goes to the worker. Live routes, surface
    // water, sculpted ground and Unity textures all belong to the main thread.
    internal sealed class SuitabilityOverlay : IDisposable
    {
        const int N=WorldAtlas.Size,Side=49;
        static readonly Color[] Ramp={
            new Color32(221,48,79,255),new Color32(255,127,38,255),
            new Color32(255,222,75,255),new Color32(101,239,139,255),new Color32(0,202,226,255)};
        readonly Material ground;
        readonly TerrainMap map;
        Texture2D atlas,detail,previous;
        Task<byte[]> pending;
        CancellationTokenSource cancel;
        LandUse layer;
        bool visible;
        int cursor=-1,targetStep,localRevision=-1;
        Window work,front;
        bool cacheDirty,refresh;
        float swappedAt;
        readonly Dictionary<(int x,int z),(SiteSurvey sample,float time)> cache=new();
        readonly LandSuitability.SurveyBatch neighborhood=new();
        readonly Color32[] pixels=new Color32[Side*Side];
        float refreshAt;
        int roadRevision=-1;
        float nextActivity;
        bool dirty;
        IEnumerator<MapPoint> frontage;
        readonly Dictionary<int,byte> boosts=new();
        readonly HashSet<int> painted=new();
        public bool Ready=>visible&&atlas&&pending==null;
#if COUNTY_CAPTURE_SMOKE
        public int ActiveCells=>painted.Count;
        public bool LocalReady=>front.Width==Side&&front.Step==targetStep&&front.X==work.X&&front.Z==work.Z;
        public Vector4 DisplayedWindow=>ground.GetVector("_SurveyWindow");
        public Vector4 PreviousWindow=>ground.GetVector("_SurveyOldWindow");
        public float DetailBlend=>ground.GetFloat("_SurveyBlend");
        public int ReusedSites {get;private set;}
        int reused;
        public bool MatchesLiveSurvey()
        {
            if(!LocalReady)return false;
            var frame=detail.GetPixelData<Color32>(0);
            for(int z=0;z<Side;z+=6)
            for(int x=0;x<Side;x+=6)
            {
                var expected=Pixel(map.Suitability.At((front.X+(x-Side/2)*front.Step)*Unit,
                    (front.Z+(z-Side/2)*front.Step)*Unit));
                var stored=frame[z*Side+x];
                if(stored.r!=expected.r||stored.g!=expected.g)return false;
            }
            return true;
        }
#endif

        public static Color ColorFor(int score)
        {
            float t=Math.Clamp(score,0,100)*.04f;
            int n=Math.Min(3,(int)t);
            return Color.Lerp(Ramp[n],Ramp[n+1],t-n);
        }

        public SuitabilityOverlay(TerrainMap map,Material ground)
        {
            this.map=map;
            this.ground=ground;
            for(int i=0;i<Ramp.Length;i++)ground.SetVector("_SurveyStop"+i,Ramp[i]);
            map.WorldChanged+=Clear;
            map.Reloaded+=Clear;
            map.Towns.Changed+=TownChanged;
            map.Towns.WorkplaceAdded+=WorkplaceAdded;
            map.Farms.LandChanged+=LandChanged;
            map.Changed+=LandChanged;
        }

        void TownChanged(TownSimulation.Town town)=>Invalidate();
        void WorkplaceAdded(Workplace workplace)=>Invalidate();
        void LandChanged(TerrainMap.SampleArea area)=>Invalidate();
        void Invalidate()
        {
            dirty=cacheDirty=true;
            refreshAt=0;
        }

        // One byte per cell. Multiplying scores by land coverage before
        // filtering keeps water from pulling down the scores along a bank.
        static byte[] Bake(RegionalSurvey survey,LandUse use,CancellationToken token)
        {
            var data=new byte[N*N];
            // Commerce requires customers or a road. Neither exists in the
            // underlying terrain. The road survey adds both below.
            if(use==LandUse.Commerce)return data;
            var options=new ParallelOptions{CancellationToken=token,
                MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount/2,1,4)};
            Parallel.For(0,N,options,z=>{
                for(int x=0,i=z*N;x<N;x++,i++)
                    data[i]=(byte)((survey.CellAt(x,z).Score(use)*255+50)/100);
            });
            return data;
        }

        void Select(LandUse use)
        {
            Cancel();
            layer=use;
            ground.SetFloat("_Survey",0);
            var survey=map.World.Survey;
            cancel=new CancellationTokenSource();
            var token=cancel.Token;
            pending=Task.Run(()=>Bake(survey,use,token),token);
            // Cached readings include all six scores. Only the coloured
            // textures need to be discarded when switching the legend.
            ResetDetail();
        }

        void PublishAtlas()
        {
            if(!atlas)
            {
                atlas=new Texture2D(N,N,TextureFormat.R8,true,true){
                    name="Regional suitability",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear};
                ground.SetTexture("_SurveyAtlas",atlas);
            }
            atlas.SetPixelData(pending.GetAwaiter().GetResult(),0);
            atlas.Apply(true,false);
            pending=null;
            cancel.Dispose();
            cancel=null;
            roadRevision=-1;
            painted.Clear();
            ground.SetFloat("_Survey",1);
        }

        public void Update(bool show,LandUse use,MapPoint focus,float range)
        {
            if(!show||!map.IsProcedural)
            {
                if(visible)
                {
                    ground.SetFloat("_Survey",0);
                    visible=false;
                    Cancel();
                    ResetDetail();
                }
                return;
            }
            if(!visible||layer!=use)Select(use);
            visible=true;
            if(pending!=null&&pending.IsCompleted)PublishAtlas();
            if(Ready&&layer!=LandUse.Agriculture)UpdateActivity();
            if(localRevision!=map.Roads.Revision)
            {
                localRevision=map.Roads.Revision;
                Invalidate();
            }
            Refine(focus,range);
        }

        // At regional zoom a road is narrower than one pixel. Use the best
        // accessible frontage within a cell so towns remain visible when
        // zooming out. Only the local window resolves individual setbacks.
        IEnumerable<MapPoint> SampleRoads()
        {
            foreach(var road in map.Roads.Roads.Values)
            {
                if(road.Structured||road.Road.farmConnector||
                    road.Road.type is RoadType.RegionalHighway or RoadType.Interstate)continue;
                int count=Math.Max(1,(int)Math.Ceiling(road.Length/(GeneratedWorld.Cell*.5)));
                for(int i=0;i<count;i++)yield return road.At((i+.5f)*road.Length/count).Point;
            }
        }

        void UpdateActivity()
        {
            // A topology change invalidates the enumerator. Discard the
            // unfinished pass and never publish a mixture of network versions.
            if(roadRevision!=map.Roads.Revision)
            {
                frontage?.Dispose();
                frontage=null;
                roadRevision=map.Roads.Revision;
                nextActivity=0;
                dirty=true;
            }
            if(frontage==null)
            {
                if(!dirty||Time.unscaledTime<nextActivity)return;
                dirty=false;
                boosts.Clear();
                frontage=SampleRoads().GetEnumerator();
            }
            var survey=map.World.Survey;
            long deadline=Stopwatch.GetTimestamp()+Stopwatch.Frequency/2000;
            while(frontage.MoveNext())
            {
                var p=frontage.Current;
                int i=survey.Index(p.X,p.Z);
                var s=survey.CellAt(i%N,i/N,map.Suitability.AccessAt(p));
                int score=s.Score(layer);
                if(score!=0&&(!boosts.TryGetValue(i,out byte best)||score>best))boosts[i]=(byte)score;
                if(Stopwatch.GetTimestamp()>=deadline)return;
            }
            frontage.Dispose();
            frontage=null;
            nextActivity=Time.unscaledTime+1;
            if(painted.Count==0&&boosts.Count==0)return;
            var data=atlas.GetPixelData<byte>(0);
            foreach(int i in painted)data[i]=(byte)((survey.CellAt(i%N,i/N).Score(layer)*255+50)/100);
            painted.Clear();
            foreach(var pair in boosts)
            {
                data[pair.Key]=(byte)((pair.Value*255+50)/100);
                painted.Add(pair.Key);
            }
            atlas.Apply(true,false);
        }

        // Quantise to one world lattice. A point shared by two zoom levels has
        // the same key, even when the camera origin has just been rebased.
        const double Unit=TerrainMap.Spacing*.5;
        const float Transition=.14f;
        const int PreviewSide=13;
        readonly struct Window
        {
            internal readonly int X,Z,Step,Width;
            internal Window(int x,int z,int step,int width){X=x;Z=z;Step=step;Width=width;}
            internal Vector4 Transform=>Width==0?Vector4.zero:
                new Vector4((float)(X*Unit),(float)(Z*Unit),(float)(1/(Width*Step*Unit)),1);
            internal bool Covers(int x,int z,int padding)=>Width!=0&&
                Math.Max(Math.Abs(X-x),Math.Abs(Z-z))+padding<=Width/2*Step;
        }

        // The renderer only sees finished maps. Movement can retarget the next
        // survey without clearing the current texture or moving its world bounds.
        void Refine(MapPoint focus,float range)
        {
            if(range>8000)
            {
                ground.SetFloat("_SurveyLocal",0);
                return;
            }
            ground.SetFloat("_SurveyLocal",1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(5000,8000,range)));
            float now=Time.unscaledTime;
            float blend=Mathf.Clamp01((now-swappedAt)/Transition);
            ground.SetFloat("_SurveyBlend",blend);
            int step=1;
            while(step*Unit*Side<range*2.25)step*=2;
            int x=(int)Math.Round(focus.X/Unit/step)*step,z=(int)Math.Round(focus.Z/Unit/step)*step;
            bool moved=step!=targetStep||Math.Abs(x-work.X)>step*6||Math.Abs(z-work.Z)>step*6;
            if(moved)
            {
                bool preview=!front.Covers(x,z,step*12);
                targetStep=step;
                work=new Window(x,z,preview?step*4:step,preview?PreviewSide:Side);
                cursor=0;
                refresh=false;
            }
            else if(cursor<0)
            {
                if(now<refreshAt)return;
                // A coarse pass has already covered the view. Fill in the
                // intervening points, or resample live water on a stable view.
                refresh=work.Width==Side;
                work=new Window(work.X,work.Z,step,Side);
                cursor=0;
            }
#if COUNTY_CAPTURE_SMOKE
            if(cursor==0)reused=0;
#endif
            if(cursor==0||cacheDirty)neighborhood.Clear();
            if(cacheDirty||(cache.Count>16384-Side*Side&&cursor==0))
            {
                cache.Clear();
                cacheDirty=false;
            }
            // Live queries must stay on the simulation thread. Keep the same
            // time budget even on a cold cache or during repeated wheel input.
            int count=work.Width*work.Width;
            long deadline=Stopwatch.GetTimestamp()+Stopwatch.Frequency/650;
            while(cursor<count)
            {
                int i=cursor++;
                int sx=work.X+(i%work.Width-work.Width/2)*work.Step;
                int sz=work.Z+(i/work.Width-work.Width/2)*work.Step;
                pixels[i]=default;
                if((uint)sx<=TerrainMap.Samples*2&&(uint)sz<=TerrainMap.Samples*2)
                {
                    var key=(sx,sz);
                    if(refresh||!cache.TryGetValue(key,out var entry)||now-entry.time>4)
                    {
                        // At wider pitches the sample neighborhoods barely overlap.
                        entry=(map.Suitability.At(sx*Unit,sz*Unit,work.Step<=4?neighborhood:null),now);
                        cache[key]=entry;
                    }
#if COUNTY_CAPTURE_SMOKE
                    else reused++;
#endif
                    pixels[i]=Pixel(entry.sample);
                }
                if(Stopwatch.GetTimestamp()>=deadline)return;
            }
            // Neither texture may be overwritten mid-transition.
            if(blend<1&&front.Width!=0)return;
            var next=previous;
            previous=detail;
            if(!next)next=new Texture2D(work.Width,work.Width,TextureFormat.RGBA32,false,true){
                name="Local suitability",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            else if(next.width!=work.Width)next.Reinitialize(work.Width,work.Width);
            next.SetPixelData(pixels,0);
            next.Apply(false,false);
            detail=next;
            ground.SetTexture("_SurveyPrevious",previous?previous:detail);
            ground.SetTexture("_SurveyDetail",detail);
            ground.SetVector("_SurveyOldWindow",front.Transform);
            ground.SetVector("_SurveyWindow",work.Transform);
            ground.SetFloat("_SurveyBlend",0);
            swappedAt=now;
            front=work;
#if COUNTY_CAPTURE_SMOKE
            ReusedSites=reused;
#endif
            cursor=-1;
            refreshAt=now+(work.Width==Side?.35f:0);
        }

        Color32 Pixel(SiteSurvey value)=>value.Wet?default:
            new Color32((byte)((value.Score(layer)*255+50)/100),255,0,0);

        void ResetDetail()
        {
            work=front=default;
            targetStep=0;
            cursor=-1;
            ground.SetVector("_SurveyWindow",Vector4.zero);
            ground.SetVector("_SurveyOldWindow",Vector4.zero);
            ground.SetFloat("_SurveyLocal",0);
        }
        void Cancel()
        {
            frontage?.Dispose();
            frontage=null;
            if(cancel==null)return;
            cancel.Cancel();
            cancel.Dispose();
            pending=null;
            cancel=null;
        }
        void Clear()
        {
            Cancel();
            ground.SetFloat("_Survey",0);
            ResetDetail();
            visible=false;
            cache.Clear();
            neighborhood.Clear();
            boosts.Clear();
            painted.Clear();
            if(atlas)Object.Destroy(atlas);
            if(detail)Object.Destroy(detail);
            if(previous)Object.Destroy(previous);
            atlas=detail=previous=null;
        }
        public void Dispose()
        {
            map.WorldChanged-=Clear;
            map.Reloaded-=Clear;
            map.Towns.Changed-=TownChanged;
            map.Towns.WorkplaceAdded-=WorkplaceAdded;
            map.Farms.LandChanged-=LandChanged;
            map.Changed-=LandChanged;
            Clear();
        }
    }
}
