using System;
using System.Collections.Generic;
using Point=ProjectCounty.Foundation.MapPoint;
using Ring=System.Collections.Generic.List<ProjectCounty.Foundation.MapPoint>;

namespace ProjectCounty.Foundation
{
    internal sealed partial class TerrainSurvey
    {
        // PCW10. A cross-section is a good way to choose a divide but cannot
        // follow a channel that turns back on itself. Refit the chosen cut
        // before either child, the state outline or the ownership raster uses it.
        float Margin(Point p)=>atlas.Shores.MainBank(p.X*Cell,p.Z*Cell);
        static double Gap2(Point a,Point b)=>Square(a.X-b.X)+Square(a.Z-b.Z);
        static Point Blend(Point a,Point b,double t)=>new(a.X+(b.X-a.X)*t,a.Z+(b.Z-a.Z)*t);

        void RefineCut(Ring parent,double[] course,bool vertical,int first,int count,
            ref Crossing from,ref Crossing to,ref Ring left,ref Ring right)
        {
            var guide=new Ring{from.P};
            for(int i=(int)Math.Floor(from.T)+1;i<to.T;i++)guide.Add(At(i,course[i],vertical));
            guide.Add(to.P);
            if(guide.Count<4||!guide.Exists(p=>Margin(p)>0))return;

            var start=from;var end=to;
            void TrimBoth(Ring points)
            {
                TrimJoin(parent,points,ref start,vertical);
                points.Reverse();
                TrimJoin(parent,points,ref end,vertical);
                points.Reverse();
            }
            TrimBoth(guide);

            var path=TraceChannels(guide);
            // Tracing can find the existing channel a little earlier than the
            // coarse survey. Clip both approaches before testing the full cut.
            TrimBoth(path);
            if(!Interior(path,parent,start.Edge,end.Edge))return;
            Ring Side(Crossing a,Crossing b,bool reverse)
            {
                var points=new Ring{a.P};
                int stop=b.Edge+(b.Position<a.Position?parent.Count:0);
                for(int j=a.Edge+1;j<=stop;j++)points.Add(parent[j%parent.Count]);
                points.Add(b.P);
                for(int j=1;j<path.Count-1;j++)points.Add(reverse?path[^(j+1)]:path[j]);
                return points;
            }
            var lower=vertical?Side(end,start,false):Side(start,end,true);
            var upper=vertical?Side(start,end,true):Side(end,start,false);
            int minimum=seatLand==null?32:4;
            if(Land(lower).Count<minimum*first||Land(upper).Count<minimum*(count-first))return;
            from=start;to=end;
            left=lower;right=upper;
        }

        // Two cuts attracted to the same reach can run side by side before
        // intersecting. End the arriving cut where it first meets that river.
        // Insert the new junction on the exact existing edge, never beside it.
        void TrimJoin(Ring parent,Ring guide,ref Crossing join,bool vertical)
        {
            if(Margin(join.P)<0)return;
            const double reachSquared=1.4*1.4;
            int trim=0;
            Crossing target=join;
            for(int i=1;i<Math.Min(64,guide.Count/2);i++)
            {
                var p=guide[i];
                double best=reachSquared;
                Crossing found=default;
                for(int j=0;j<parent.Count;j++)
                {
                    var a=parent[j];var b=parent[(j+1)%parent.Count];
                    double d=Gap2(a,b);
                    if(d<1e-9)continue;
                    double t=Math.Clamp(((p.X-a.X)*(b.X-a.X)+(p.Z-a.Z)*(b.Z-a.Z))/d,.001,.999);
                    var q=Blend(a,b,t);
                    double gap=Gap2(p,q);
                    if(gap>=best||Margin(q)<0||Margin(Blend(p,q,.5))<-.15f)continue;
                    best=gap;
                    found=new Crossing(j,q,Along(q,vertical),j+t);
                }
                if(best>=reachSquared)break;
                if(Gap2(join.P,found.P)>1.5){trim=i;target=found;}
            }
            if(trim==0)return;
            guide.RemoveRange(0,trim);
            guide[0]=target.P;
            join=target;
        }

        Ring TraceChannels(Ring guide)
        {
            var path=new Ring{guide[0]};
            int current=0;
            while(current<guide.Count-1)
            {
                token.ThrowIfCancellationRequested();
                if(Margin(guide[current])>.06f)
                {
                    int end=current,begin=current;
                    for(int k=current+1;k<=Math.Min(current+16,guide.Count-1)&&k<=end+10;k++)
                        if(Margin(guide[k])>.06f)end=k;
                    while(end>current+1)
                    {
                        if(FollowWater(guide[current],guide[end],path))
                        {
                            current=end;
                            break;
                        }
                        end=current+(end-current)/2;
                        while(end>current+1&&Margin(guide[end])<=.06f)end--;
                    }
                    if(current!=begin)continue;
                }
                path.Add(guide[++current]);
            }
            path=FairOpenWater(path);
            // Fair the raster path in world space. Protect wet vertices from
            // being pulled onto the bank on the inside of a tight meander.
            for(int pass=0;pass<8;pass++)
            {
                var last=path[0];
                for(int k=1;k<path.Count-1;k++)
                {
                    var p=path[k];var next=path[k+1];
                    var q=Blend(p,Blend(last,next,.5),.5);
                    float water=Margin(p);
                    if((water>-.9f||pass<2)&&Margin(q)>=Math.Min(.12f,water))path[k]=q;
                    last=p;
                }
            }
            var result=new Ring{path[0]};
            for(int k=1;k<path.Count-1;k++)
            {
                var a=result[^1];var b=path[k+1];var p=path[k];
                double d=Gap2(a,b);
                double t=d==0?0:Math.Clamp(((p.X-a.X)*(b.X-a.X)+(p.Z-a.Z)*(b.Z-a.Z))/d,0,1);
                if(d<=1&&Gap2(Blend(a,b,t),p)<.00016)continue;
                result.Add(p);
            }
            result.Add(path[^1]);
            return result;
        }

        // A guide point in a bay can make two searches double back around
        // the same headland. Pull the route straight where a clear line of
        // sight exists through open water, leaving shallow channels alone.
        bool ClearWater(Point a,Point b,int minimum=192)
        {
            int n=Math.Max(1,(int)Math.Ceiling(Math.Sqrt(Gap2(a,b))*Texels));
            for(int k=0;k<=n;k++)
            {
                var p=Blend(a,b,(double)k/n);
                int x=Math.Clamp((int)(p.X*Texels),0,Pitch-1);
                int z=Math.Clamp((int)(p.Z*Texels),0,Pitch-1);
                if(atlas.Shores.Distance[z*Pitch+x]<minimum)return false;
            }
            return true;
        }

        static void Straight(Point a,Point b,Ring path)
        {
            int n=(int)Math.Ceiling(Math.Sqrt(Gap2(a,b))*Texels);
            for(int j=1;j<n;j++)path.Add(Blend(a,b,(double)j/n));
            path.Add(b);
        }

        Ring FairOpenWater(Ring path)
        {
            var result=new Ring{path[0]};
            for(int i=0;i<path.Count-1;)
            {
                int end=i;
                if(Margin(path[i])>.6f)
                {
                    while(end<Math.Min(i+36,path.Count-1)&&Margin(path[end+1])>0)end++;
                    while(end>i+3&&!ClearWater(path[i],path[end],151))end--;
                }
                if(end>i+3)
                {
                    Straight(path[i],path[end],result);
                    i=end;
                }
                else result.Add(path[++i]);
            }
            return result;
        }

        // Bounded shortest path over the same displaced water field used by
        // the renderer. Integer costs and a stable tie break keep offline
        // generation repeatable. Deep open water has no preferred direction.
        const int Pitch=WorldShorelines.Resolution;
        const int Texels=Pitch/N;
        readonly SortedSet<(int cost,int index)> frontier=new();
        int[] distances=Array.Empty<int>(),previous=Array.Empty<int>();

        bool FollowWater(Point a,Point b,Ring path)
        {
            int ax=Math.Clamp((int)(a.X*Texels),0,Pitch-1),az=Math.Clamp((int)(a.Z*Texels),0,Pitch-1);
            int bx=Math.Clamp((int)(b.X*Texels),0,Pitch-1),bz=Math.Clamp((int)(b.Z*Texels),0,Pitch-1);
            int margin=Texels*7;
            int x0=Math.Max(0,Math.Min(ax,bx)-margin),z0=Math.Max(0,Math.Min(az,bz)-margin);
            int w=Math.Min(Pitch,Math.Max(ax,bx)+margin+1)-x0,h=Math.Min(Pitch,Math.Max(az,bz)+margin+1)-z0;
            int start=(az-z0)*w+ax-x0,end=(bz-z0)*w+bx-x0;
            if(start==end)return false;
            if(ClearWater(a,b)){Straight(a,b,path);return true;}
            if(distances.Length<w*h){distances=new int[w*h];previous=new int[w*h];}
            Array.Fill(distances,int.MaxValue,0,w*h);
            distances[start]=0;
            frontier.Clear();
            int Estimate(int x,int z)
            {
                int dx=Math.Abs(bx-x),dz=Math.Abs(bz-z);
                return Math.Max(dx,dz)*100+Math.Min(dx,dz)*41;
            }
            int budget=Estimate(ax,az)*3+1200;
            frontier.Add((Estimate(ax,az),start));
            var field=atlas.Shores.Distance;
            while(frontier.Count!=0)
            {
                var item=frontier.Min;
                frontier.Remove(item);
                int i=item.index,x=i%w,z=i/w;
                if(item.cost!=distances[i]+Estimate(x+x0,z+z0))continue;
                if(i==end)
                {
                    int mark=path.Count;
                    for(int j=previous[i];j!=start;j=previous[j])
                        path.Add(new Point((j%w+x0+.5)/Texels,(j/w+z0+.5)/Texels));
                    path.Reverse(mark,path.Count-mark);
                    path.Add(b);
                    return true;
                }
                for(int dz=-1;dz<=1;dz++)
                for(int dx=-1;dx<=1;dx++)
                {
                    if((dx==0&&dz==0)||(uint)(x+dx)>=w||(uint)(z+dz)>=h)continue;
                    int j=i+dz*w+dx;
                    int u=x+x0+dx,v=z+z0+dz;
                    int wet=field[v*Pitch+u];
                    if(wet<128)continue;
                    int edge=Math.Max(0,180-wet);
                    int cost=distances[i]+(dx==0||dz==0?100:141)+edge*edge/10;
                    if(cost>=distances[j])continue;
                    int score=cost+Estimate(u,v);
                    if(score>budget)continue;
                    previous[j]=i;
                    distances[j]=cost;
                    frontier.Add((score,j));
                }
            }
            return false;
        }

        // A refit can bend either way. Only accept simple cuts wholly inside
        // the parent, with the two intended contacts and no other crossings.
        bool Interior(Ring path,Ring parent,int start,int end)
        {
            static double Cross(Point a,Point b,Point c)=>(b.X-a.X)*(c.Z-a.Z)-(b.Z-a.Z)*(c.X-a.X);
            static bool Touch(Point a,Point b,Point c,Point d)
            {
                if(Math.Max(a.X,b.X)<Math.Min(c.X,d.X)||Math.Max(c.X,d.X)<Math.Min(a.X,b.X)||
                    Math.Max(a.Z,b.Z)<Math.Min(c.Z,d.Z)||Math.Max(c.Z,d.Z)<Math.Min(a.Z,b.Z))return false;
                return Cross(a,b,c)*Cross(a,b,d)<=0&&Cross(c,d,a)*Cross(c,d,b)<=0;
            }
            for(int i=1;i<path.Count;i++)
            {
                if((i&63)==0)token.ThrowIfCancellationRequested();
                Point a=path[i-1],b=path[i];
                if(Gap2(a,b)<1e-12)return false;
                for(int j=0;j<parent.Count;j++)
                {
                    if(i==1&&j==start||i==path.Count-1&&j==end)continue;
                    if(Touch(a,b,parent[j],parent[(j+1)%parent.Count]))return false;
                }
                for(int j=1;j<i-1;j++)
                    if(Touch(a,b,path[j-1],path[j]))return false;
            }
            var mid=Blend(path[0],path[1],.5);
            bool inside=false;
            var prev=parent[^1];
            foreach(var p in parent)
            {
                if((p.Z>mid.Z)!=(prev.Z>mid.Z)&&mid.X<(prev.X-p.X)*(mid.Z-p.Z)/(prev.Z-p.Z)+p.X)inside=!inside;
                prev=p;
            }
            return inside;
        }
    }
}
