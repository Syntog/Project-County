using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // Access is evaluated on the simulation thread, at fixed world positions.
    // Each completed snapshot can then serve any layer, at any camera scale.
    internal sealed class SurveyActivity
    {
        readonly TerrainMap map;
        readonly SurveyActivityTexture texture;
        int revision=-1,resolution;
        bool dirty=true;
        float nextRefresh;
        IEnumerator<int> sampling;
        Dictionary<int,SiteAccess> samples;
        Task<SurveyActivityTexture.Packed> pending;
        CancellationTokenSource cancel;
        internal bool Ready {get;private set;}
#if COUNTY_CAPTURE_SMOKE
        internal int ActiveCells {get;private set;}
#endif
        internal SurveyActivity(TerrainMap map,Material ground)
        {
            this.map=map;
            texture=new SurveyActivityTexture(ground);
        }

        internal void Invalidate()=>dirty=true;
        internal Vector2 At(MapPoint point)=>texture.At(point,map.ExtentMetres);

        // A moving camera never changes the grid. Limit the size of a
        // snapshot for very large regions using only the scale of development.
        int Resolution()
        {
            double area=0;
            foreach(var road in map.Roads.Roads.Values)
                if(RoadNetwork.ProvidesFrontage(road))
                    area+=(road.Length+2*RoadNetwork.MaximumFootprint)*2*RoadNetwork.MaximumFootprint;
            foreach(var town in map.Towns.Towns.Values)
                area+=Math.Min(41000000,200000+100000.0*town.HouseholdCount);
            area+=map.Farms.Farms.Count*640000.0+map.Towns.Workplaces.Count*15000000.0;
            int n=map.SampleCount/4;
            while(n>WorldAtlas.Size&&area>600000*Math.Pow(map.ExtentMetres/n,2))n/=2;
            return n;
        }

        IEnumerable<int> Frontage()
        {
            double pitch=map.ExtentMetres/resolution;
            double pad=RoadNetwork.MaximumFootprint/pitch+.5;
            var visited=new HashSet<int>();
            foreach(var road in map.Roads.Roads.Values)
            {
                if(!RoadNetwork.ProvidesFrontage(road))continue;
                int count=Math.Max(1,(int)Math.Ceiling(road.Length/pitch));
                for(int i=0;i<count;i++)
                {
                    var p=road.At((i+.5f)*road.Length/count).Point;
                    double x=p.X/pitch-.5,z=p.Z/pitch-.5;
                    for(int v=Math.Max(0,(int)Math.Ceiling(z-pad));v<=z+pad&&v<resolution;v++)
                    for(int u=Math.Max(0,(int)Math.Ceiling(x-pad));u<=x+pad&&u<resolution;u++)
                    {
                        int key=v*resolution+u;
                        if(visited.Add(key))yield return key;
                    }
                }
            }
        }

        internal void Update(LandUse use)
        {
            if(revision!=map.Roads.Revision)
            {
                Stop();
                revision=map.Roads.Revision;
                dirty=true;
                nextRefresh=0;
            }
            if(pending!=null)
            {
                if(!pending.IsCompleted)return;
                var field=pending.GetAwaiter().GetResult();
                texture.Publish(field);
#if COUNTY_CAPTURE_SMOKE
                ActiveCells=field==null?0:(samples?.Count??0);
#endif
                pending=null;
                cancel.Dispose();
                cancel=null;
                Ready=true;
                nextRefresh=Time.unscaledTime+1;
                return;
            }
            if(sampling==null)
            {
                if(Ready&&(!dirty||Time.unscaledTime<nextRefresh))return;
                if(use==LandUse.Agriculture)
                {
                    // Farms inform regional agriculture. Property agriculture
                    // has no road term, so avoid surveying the whole network.
                    if(dirty)samples=null;
                    dirty=false;
                    resolution=Resolution();
                }
                else if(samples==null||dirty)
                {
                    dirty=false;
                    resolution=Resolution();
                    samples=new Dictionary<int,SiteAccess>();
                    sampling=Frontage().GetEnumerator();
                }
            }
            if(sampling!=null)
            {
                long deadline=Stopwatch.GetTimestamp()+Stopwatch.Frequency/(Ready?1000:500);
                double pitch=map.ExtentMetres/resolution;
                while(sampling.MoveNext())
                {
                    int key=sampling.Current;
                    var p=new MapPoint((key%resolution+.5)*pitch,(key/resolution+.5)*pitch);
                    var access=map.Suitability.AccessAt(p);
                    if(access.Road>0)samples.Add(key,access);
                    if(Stopwatch.GetTimestamp()>=deadline)return;
                }
                sampling.Dispose();
                sampling=null;
            }
            var survey=map.World.Survey;
            var sources=new List<AreaInfluence>(AreaInfluence.Sources(map,use));
            var roads=use==LandUse.Agriculture?null:samples;
            int size=resolution;
            double cellPitch=map.ExtentMetres/size;
            cancel=new CancellationTokenSource();
            var token=cancel.Token;
            pending=Task.Run(()=>Bake(survey,use,size,cellPitch,roads,sources,token),token);
        }

        // R adds the actual gain from frontage to the property estimate.
        // G smooths access over the neighbourhood. The tent integrates to 1,
        // so empty land counts too and one road never paints a whole town.
        static SurveyActivityTexture.Packed Bake(RegionalSurvey survey,LandUse use,int n,double pitch,
            Dictionary<int,SiteAccess> roads,List<AreaInfluence> sources,CancellationToken token)
        {
            var cells=new Dictionary<int,Vector2>();
            // Give a neighbourhood the same physical radius on every map.
            int radius=Math.Max(1,(int)Math.Round(16*TerrainMap.Spacing/pitch));
            float norm=1f/(radius*radius*radius*radius);
            if(roads!=null)foreach(var pair in roads)
            {
                token.ThrowIfCancellationRequested();
                int x=pair.Key%n,z=pair.Key/n;
                int u=x/(n/WorldAtlas.Size),v=z/(n/WorldAtlas.Size);
                var site=survey.CellAt(u,v);
                // A coastal cell's coarse center may be water even though
                // the frontage sample has a verified dry approach.
                SiteSurvey Estimate(SiteAccess access)=>site.Wet?
                    new SiteSurvey(false,0,50,0,1,false,0,1,access):survey.CellAt(u,v,access);
                int baseline=site.Wet?Estimate(default).Score(use):site.Score(use);
                int gain=Estimate(pair.Value).Score(use)-baseline;
                if(gain<=0)continue;
                cells.TryGetValue(pair.Key,out var property);
                property.x=gain*.01f;
                cells[pair.Key]=property;
                float strength=gain*norm/(100-baseline);
                for(int j=Math.Max(0,z-radius+1);j<z+radius&&j<n;j++)
                for(int i=Math.Max(0,x-radius+1);i<x+radius&&i<n;i++)
                {
                    int key=j*n+i;
                    cells.TryGetValue(key,out var value);
                    value.y+=strength*(radius-Math.Abs(x-i))*(radius-Math.Abs(z-j));
                    cells[key]=value;
                }
            }
            // Add each source's distance-weighted contribution before applying
            // diminishing returns. Several employers on one block should not
            // turn the entire surrounding countryside into prime frontage.
            var demand=new Dictionary<int,float>();
            foreach(var source in sources)
            {
                token.ThrowIfCancellationRequested();
                double x=source.Point.X/pitch-.5,z=source.Point.Z/pitch-.5,r=source.Radius/pitch;
                if(r<=0||source.Strength<=0)continue;
                for(int j=Math.Max(0,(int)Math.Ceiling(z-r));j<=z+r&&j<n;j++)
                for(int i=Math.Max(0,(int)Math.Ceiling(x-r));i<=x+r&&i<n;i++)
                {
                    float t=(float)(1-Math.Sqrt((i-x)*(i-x)+(j-z)*(j-z))/r);
                    if(t<=0)continue;
                    int key=j*n+i;
                    demand.TryGetValue(key,out float total);
                    demand[key]=total+source.Strength*t*t*(3-2*t);
                }
            }
            foreach(var pair in demand)
            {
                token.ThrowIfCancellationRequested();
                cells.TryGetValue(pair.Key,out var value);
                value.y+=(1-value.y)*pair.Value/(1+pair.Value);
                cells[pair.Key]=value;
            }
            return SurveyActivityTexture.Pack(cells,n,token);
        }

        void Stop()
        {
            if(sampling!=null)
            {
                sampling.Dispose();
                sampling=null;
                samples=null;
            }
            cancel?.Cancel();
            cancel?.Dispose();
            cancel=null;
            pending=null;
        }

        internal void Deselect()
        {
            Stop();
            Ready=false;
        }

        internal void Clear()
        {
            Deselect();
            texture.Clear();
            samples=null;
            revision=-1;
        }
    }
}
