using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // The grid cannot represent a river narrower than a cell. Keep its actual
    // bends in the existing shape stream and drape them on the renderer mesh.
    // The source water plane remains intact for the simulation and surveys.
    float[] riverTerrain,riverSource,riverDisplay;
    readonly List<Shape> riverStrips=new();
    readonly List<int> replacedSamples=new();
    readonly HashSet<WaterFlow.TileKey> activePages=new();
    readonly record struct Channel(float X,float Z,float Radius,float EndX,float EndZ,float EndRadius);

    void RegionalRivers(Snapshot s,Window view)
    {
        double step=s.span/(s.grid-1);
        var shores=Map.Atlas?.Shores;
        // TL8 keeps narrow channels connected in its pitched bed and stage.
        // Draping the old atlas strips here would draw a second river.
        if(Map.Atlas?.Lab!=null || s.span<5200 || step<18 || shores?.Valleys==null)
        {
            if(riverSource!=null)
            {
                riverSource=riverTerrain=riverDisplay=null;
                riverStrips.Clear();
                replacedSamples.Clear();
                activePages.Clear();
            }
            return;
        }
        if(riverSource!=s.water)
        {
            // A wave can replace the water plane each tick. Only its live
            // footprint changes which natural channels should be drawn.
            var surfaces=game.Water.Surfaces;
            if(riverTerrain!=s.heights || !activePages.SetEquals(surfaces.Keys))
            {
                activePages.Clear();
                foreach(var key in surfaces.Keys)activePages.Add(key);
                riverStrips.Clear();
                replacedSamples.Clear();
                riverDisplay=null;
                BuildRiverStrips(s,view,step,shores);
                riverTerrain=s.heights;
            }
            else if(replacedSamples.Count!=0 && !s.water.AsSpan().SequenceEqual(riverSource))
            {
                riverDisplay=(float[])s.water.Clone();
                foreach(int k in replacedSamples)riverDisplay[k]=-9999f;
            }
            riverSource=s.water;
        }
        if(s.shapes.Count+riverStrips.Count>300000)return;
        s.shapes.AddRange(riverStrips);
        s.riverDisplay=riverDisplay;
    }

    void BuildRiverStrips(Snapshot s,Window view,double step,WorldShorelines shores)
    {
        const int budget=24000;
        var candidates=new List<Channel>();
        var valleys=shores.Valleys;
        var streams=shores.Streams;
        int tiles=Map.SampleCount/WaterFlow.Side;
        bool Live(double x,double z)=>Map.EditedAt(new MapPoint(x,z)) ||
            (activePages.Count!=0 && activePages.Contains(WaterWorld.TileAt(x,z,tiles)));
        void Suppress(int index)
        {
            riverDisplay??=(float[])s.water.Clone();
            riverDisplay[index]=-9999f;
            replacedSamples.Add(index);
        }

        void Consider(Channel c)
        {
            float r=Math.Max(c.Radius,c.EndRadius);
            if(r<=0 || Math.Min(c.Radius,c.EndRadius)>1.35*step ||
               Math.Max(c.X,c.EndX)<view.West-r || Math.Min(c.X,c.EndX)>view.East+r ||
               Math.Max(c.Z,c.EndZ)<view.South-r || Math.Min(c.Z,c.EndZ)>view.North+r ||
               (c.X==c.EndX && c.Z==c.EndZ))return;
            // An excavated or actively simulated reach stays on the live plane.
            if(Map.EditCount!=0||activePages.Count!=0)
            {
                if(Live(c.X,c.Z)||Live(c.EndX,c.EndZ)||Live((c.X+c.EndX)*.5,(c.Z+c.EndZ)*.5))return;
                if(activePages.Count!=0)
                {
                    var a=WaterWorld.TileAt(c.X,c.Z,tiles);
                    var b=WaterWorld.TileAt(c.EndX,c.EndZ,tiles);
                    if(!a.Equals(b))
                        for(int x=Math.Min(a.X,b.X);x<=Math.Max(a.X,b.X);x++)
                        for(int z=Math.Min(a.Z,b.Z);z<=Math.Max(a.Z,b.Z);z++)
                            if(activePages.Contains(new(x,z)))return;
                }
            }
            candidates.Add(c);
        }

        void Valley(int i)
        {
            var reach=valleys[i];
            var a=reach.A;
            var b=reach.B;
            Consider(new(a.X,a.Z,a.Radius,b.X,b.Z,b.Radius));
        }
        if(s.span<s.extent*.25)
        {
            var visible=new HashSet<int>();
            valleys.CollectReaches(view.West,view.South,view.East,view.North,visible);
            foreach(int id in visible)Valley(id);
        }
        else for(int i=0;i<valleys.Count;i++)Valley(i);
        // The first fine segments duplicate the valley centerlines. Query the
        // existing spatial bins for visible tributaries, once per segment.
        if(streams!=null && s.span<=85000)
        {
            const int side=WorldAtlas.Size;
            int Bin(double v)=>Math.Clamp((int)(v/streams.CellSize),0,side-1);
            var visited=new HashSet<int>();
            for(int j=Bin(view.South);j<=Bin(view.North);j++)
            for(int i=Bin(view.West);i<=Bin(view.East);i++)
            {
                int bin=j*side+i;
                for(int k=streams.Offsets[bin];k<streams.Offsets[bin+1];k++)
                {
                    int id=streams.Indices[k];
                    if(id<streams.MainSegments || !visited.Add(id))continue;
                    var line=streams[id];
                    if(Math.Max(line.R0,line.R1)<s.span*.00009)continue;
                    Consider(new(line.X0,line.Z0,line.R0,line.X1,line.Z1,line.R1));
                }
            }
        }
        // Simplify entire paths before applying a transfer budget. Culling
        // individual links by width can turn one river into disconnected dashes.
        if(candidates.Count>budget || step>=Map.Atlas.CellSize)
            candidates=SimplifyRivers(candidates,s.span*.00015,step*3);
        if(candidates.Count>budget && !TrimRiverEnds(candidates,budget))return;
        foreach(var line in candidates)
        {
            riverStrips.Add(new Shape{type="river",x=line.X,y=line.Z,x2=line.EndX,y2=line.EndZ,
                width=2*line.Radius,depth=2*line.EndRadius});
            // Retire only river samples covered by an emitted strip. Retain
            // lakes, ocean, wider reaches, edits and all live water pages.
            double pad=Math.Max(line.Radius,line.EndRadius)+step*.25;
            int First(double value)=>(int)Math.Max(0,Math.Ceiling((value-pad)/step));
            int Last(double value)=>(int)Math.Min(s.grid-1,Math.Floor((value+pad)/step));
            int west=First(Math.Min(line.X,line.EndX)-view.West),east=Last(Math.Max(line.X,line.EndX)-view.West);
            int south=First(Math.Min(line.Z,line.EndZ)-view.South),north=Last(Math.Max(line.Z,line.EndZ)-view.South);
            double dx=line.EndX-line.X,dz=line.EndZ-line.Z;
            for(int j=south;j<=north;j++)
            for(int i=west;i<=east;i++)
            {
                int index=j*s.grid+i;
                if((riverDisplay??s.water)[index]<=-9000)continue;
                double x=view.West+i*step,z=view.South+j*step;
                double u=x-line.X,v=z-line.Z;
                double along=Math.Clamp((u*dx+v*dz)/(dx*dx+dz*dz),0,1);
                u-=along*dx;v-=along*dz;
                double radius=line.Radius+along*(line.EndRadius-line.Radius)+step*.25;
                if(u*u+v*v>radius*radius || Live(x,z) || Map.WaterKind(x,z)!=3)continue;
                Suppress(index);
            }
        }
        // A tributary narrower than a fraction of a screen pixel must not
        // become a whole grid cell of cyan when the distant camera crosses it.
        if(streams==null)return;
        for(int j=0;j<s.grid;j++)
        for(int i=0;i<s.grid;i++)
        {
            int k=j*s.grid+i;
            var plane=riverDisplay??s.water;
            if(plane[k]<=-9000 || (i>0&&plane[k-1]>-9000) || (i+1<s.grid&&plane[k+1]>-9000) ||
                (j>0&&plane[k-s.grid]>-9000) || (j+1<s.grid&&plane[k+s.grid]>-9000))continue;
            double x=view.West+i*step,z=view.South+j*step;
            if(Live(x,z)||Map.WaterKind(x,z)!=3||!streams.Sample(x,z,out var creek)||
               creek.Margin<0||creek.Radius>=s.span*.00009)continue;
            Suppress(k);
        }
    }

    static bool TrimRiverEnds(List<Channel> lines,int budget)
    {
        // A narrow reach can connect two wide ones. Only shorten exposed
        // ends, starting with the smallest tributaries. Some headwater
        // chains run in reverse, so either end can be a leaf.
        var joints=new Dictionary<(float,float),List<int>>();
        var ends=new PriorityQueue<int,(float radius,int index)>();
        void Add((float,float) point,int i)
        {
            if(!joints.TryGetValue(point,out var links))joints.Add(point,links=new(2));
            links.Add(i);
        }
        void QueueEnd(List<int> links)
        {
            if(links.Count!=1)return;
            int i=links[0];
            ends.Enqueue(i,(Math.Max(lines[i].Radius,lines[i].EndRadius),i));
        }
        for(int i=0;i<lines.Count;i++)
        {
            var c=lines[i];
            Add((c.X,c.Z),i);
            Add((c.EndX,c.EndZ),i);
        }
        foreach(var links in joints.Values)QueueEnd(links);
        var removed=new bool[lines.Count];
        int left=lines.Count;
        while(left>budget)
        {
            // A closed network with no ends is safer on the live grid.
            if(!ends.TryDequeue(out int i,out _))return false;
            if(removed[i])continue;
            removed[i]=true;
            left--;
            var c=lines[i];
            var a=joints[(c.X,c.Z)];
            var b=joints[(c.EndX,c.EndZ)];
            a.Remove(i);
            b.Remove(i);
            QueueEnd(a);
            QueueEnd(b);
        }
        int write=0;
        for(int i=0;i<lines.Count;i++)
            if(!removed[i])lines[write++]=lines[i];
        lines.RemoveRange(write,lines.Count-write);
        return true;
    }

    static List<Channel> SimplifyRivers(List<Channel> lines,double tolerance,double maxLength)
    {
        // Shared endpoints are identical atlas stations. Never bridge gaps,
        // invent a connection to a nearby stream, or cut across a confluence.
        var starts=new Dictionary<(float,float),int>(lines.Count);
        var incoming=new int[lines.Count];
        var next=new int[lines.Count];
        var used=new bool[lines.Count];
        for(int i=0;i<lines.Count;i++)
        {
            var point=(lines[i].X,lines[i].Z);
            if(!starts.TryAdd(point,i))starts[point]=-1;
        }
        for(int i=0;i<lines.Count;i++)
        {
            var end=(lines[i].EndX,lines[i].EndZ);
            next[i]=starts.GetValueOrDefault(end,-1);
            if(next[i]>=0)incoming[next[i]]++;
        }

        var result=new List<Channel>();
        Span<int> bends=stackalloc int[24];
        // Follow source-to-outlet chains first. A second pass covers loops.
        for(int pass=0;pass<2;pass++)
        for(int first=0;first<lines.Count;first++)
        {
            if(used[first] || (pass==0&&incoming[first]==1))continue;
            int index=first;
            while(index>=0 && !used[index])
            {
                var a=lines[index];
                int count=0;
                used[index]=true;
                while(next[index]>=0 && !used[next[index]] && incoming[next[index]]==1 && count<bends.Length)
                {
                    var b=lines[next[index]];
                    double dx=b.EndX-a.X,dz=b.EndZ-a.Z,length2=dx*dx+dz*dz;
                    if(length2>maxLength*maxLength||length2<=1e-6)break;
                    bends[count++]=index;
                    bool straight=true;
                    for(int k=0;k<count;k++)
                    {
                        var p=lines[bends[k]];
                        double u=p.EndX-a.X,v=p.EndZ-a.Z;
                        double t=Math.Clamp((u*dx+v*dz)/length2,0,1);
                        u-=t*dx;v-=t*dz;
                        if(u*u+v*v>tolerance*tolerance){straight=false;break;}
                    }
                    if(!straight)break;
                    index=next[index];
                    used[index]=true;
                }
                var last=lines[index];
                result.Add(new(a.X,a.Z,a.Radius,last.EndX,last.EndZ,last.EndRadius));
                index=next[index];
                if(index>=0&&incoming[index]!=1)break;
            }
        }
        return result;
    }
}
