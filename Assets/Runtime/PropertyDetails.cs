using System;
using System.Collections.Generic;
using Clipper2Lib;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // All measurements are in metres, with +Z facing the road. Emit into the existing house mesh.
    internal sealed partial class PropertyDetails
    {
        static readonly Color Timber=new(.40f,.27f,.17f),Trim=new(.88f,.84f,.73f),
            Paving=new(.70f,.66f,.57f),Iron=new(.19f,.23f,.24f),Brick=new(.56f,.29f,.19f);
        static readonly Color[] Foliage={new(.34f,.50f,.22f),new(.18f,.36f,.24f),new(.48f,.55f,.22f),new(.25f,.44f,.28f)};
        static readonly Color[] Accents={new(.76f,.24f,.16f),new(.22f,.42f,.55f),new(.94f,.66f,.23f),new(.16f,.49f,.45f),new(.77f,.74f,.62f)};
        readonly TerrainMap map;
        readonly MapPoint home;
        readonly Quaternion rotation;
        readonly float baseY,width,depth;
        readonly bool farm;
        readonly uint seed;
        readonly Color accent,leaves;
        readonly Func<float,float,float,Vector3> at;
        readonly Action<Vector3,Vector3,Vector3,Color> triangle;
        readonly Action<Vector3,Vector3,Vector3,Vector3,Color> quad;
        readonly List<Rect> occupied=new(20);
        readonly List<Vector2[]> rings=new();
        // Each yard samples the same terrain grid repeatedly. The cache lives for one mesh build.
        readonly Dictionary<long,float> groundSamples=new();
        readonly TownSimulation.Claim claim;
        Rect sidewalk;
        float driveX;
        int side;

        internal static uint Seed(MapPoint p)=>unchecked((uint)Math.Round(p.X*100)*73856093u^(uint)Math.Round(p.Z*100)*19349663u);
        float Roll(int key)=>FarmPlotGeometry.Roll(unchecked(seed+0x9e3779b9u*(uint)key));
        int Pick(int key,int count)=>(int)(Roll(key)*count);

        internal PropertyDetails(TerrainMap map,MapPoint home,Quaternion rotation,float baseY,float width,float depth,
            TownSimulation.Claim claim,Func<float,float,float,Vector3> at,Action<Vector3,Vector3,Vector3,Vector3,Color> quad,
            Action<Vector3,Vector3,Vector3,Color> triangle)
        {
            this.map=map;this.home=home;this.rotation=rotation;this.baseY=baseY;
            this.width=width;this.depth=depth;this.at=at;this.quad=quad;this.triangle=triangle;
            seed=Seed(home);
            this.claim=claim;
            farm=claim==null;
            side=Roll(1)<.5f?1:-1;
            accent=Accents[Pick(2,Accents.Length)];
            leaves=Foliage[Pick(3,Foliage.Length)];
            var inverse=Quaternion.Inverse(rotation);
            if(farm)
            {
                double h=FarmSimulation.YardHalf;
                rings.Add(new[]{Local(-h,-h),Local(h,-h),Local(h,h),Local(-h,h)});
            }
            else foreach(var ring in claim.Boundary)
            {
                var points=new Vector2[ring.points.Length];
                for(int i=0;i<points.Length;i++)
                    points[i]=Local(ring.points[i].x-home.X,ring.points[i].z-home.Z);
                rings.Add(points);
            }
            Vector2 Local(double x,double z)
            {
                var v=inverse*new Vector3((float)x,0,(float)z);
                return new Vector2(v.x,v.z);
            }
        }

        float Ground(float x,float z)
        {
            var v=rotation*new Vector3(x,0,z);
            return map.Height(new MapPoint(home.X+v.x,home.Z+v.z),groundSamples)-baseY;
        }

        static Rect Area(float x,float z,float w,float d)=>new(x-w*.5f,z-d*.5f,w,d);

        // A centre inside the polygon plus no edge entering the rectangle also excludes
        // notches and entire holes that would slip through a four-corner test.
        bool Fits(Rect r)
        {
            var p=r.center;
            float rx=r.width*.5f+.08f,rz=r.height*.5f+.08f;
            bool inside=false;
            foreach(var ring in rings)
            {
                for(int i=0,j=ring.Length-1;i<ring.Length;j=i++)
                {
                    var a=ring[j]-p;var b=ring[i]-p;
                    if((a.y>0)!=(b.y>0)&&a.x-a.y*(b.x-a.x)/(b.y-a.y)>0)inside=!inside;
                    if(Mathf.Min(a.x,b.x)>rx||Mathf.Max(a.x,b.x)<-rx||
                        Mathf.Min(a.y,b.y)>rz||Mathf.Max(a.y,b.y)<-rz)continue;
                    if(Mathf.Abs(a.x*b.y-a.y*b.x)<=rx*Mathf.Abs(b.y-a.y)+rz*Mathf.Abs(b.x-a.x))return false;
                }
            }
            return inside;
        }

        bool Free(Rect r)
        {
            foreach(var other in occupied)if(r.Overlaps(other))return false;
            return Fits(r);
        }

        bool Reserve(float x,float z,float w,float d,float tolerance,out float y)
        {
            y=0;
            var r=Area(x,z,w,d);
            if(!Free(r))return false;
            float low=Ground(x,z),high=low;
            for(int i=0;i<4;i++)
            {
                float sample=Ground((i&1)==0?r.xMin:r.xMax,i<2?r.yMin:r.yMax);
                low=Mathf.Min(low,sample);high=Mathf.Max(high,sample);
            }
            if(high-low>tolerance)return false;
            y=high;
            occupied.Add(r);
            return true;
        }

        internal void Draw(float peak,bool duplex,bool flatRoof,List<Vector3> vertices,List<Color> colors,List<int> indices)
        {
            occupied.Add(Area(0,0,width*2+.52f,depth*2+.52f));
            if(!flatRoof&&width>=1&&depth>=1&&Roll(4)<.74f)
            {
                float cx=side*width*.36f,cz=-depth*.4f;
                Box(cx,peak-1.5f,cz,.76f,2.28f,.83f,Brick);
                Box(cx,peak+.78f,cz,.91f,.16f,.98f,Trim);
            }
            if(!flatRoof&&Roll(5)<.46f&&Fits(Area(0,depth+.61f,duplex?4.2f:2.4f,1.24f)))
                Awning(duplex?2.1f:1.2f);
            Front(duplex);
            int style=Pick(6,10);
            bool workshop=farm?Roll(7)<.54f:style==2||style==3;
            Driveway(workshop);
            if(farm||style==4&&FarmPlotGeometry.Acres(claim.Shape)>.9)Outbuilding(true);
            if(!farm&&!flatRoof&&style<2)Pool(style==0);
            if(style==5||style==6)Garden();
            if(flatRoof||Roll(8)<.65f)Patio();
            if(style>=7||farm||Roll(9)<.31f)Outbuilding(false);
            if(style!=5&&style!=6&&Roll(10)<(farm?.86f:.39f))Garden();
            if(sidewalk.width>0)occupied.Add(sidewalk);
            AddCatalogProps(duplex,flatRoof,workshop,vertices,colors,indices);
            if(Roll(187)<.64f)YardActivity();
            if(Roll(188)<.63f)Bins();
            Plantings(duplex);
            if(Roll(11)<(farm?.58f:.36f))Fence();
        }

        void Front(bool duplex)
        {
            if(farm)
            {
                Surface(-.65f,.65f,depth,4,Paving,.10f);
                occupied.Add(new Rect(-1.7f,4,3.4f,18));
            }
            else
            {
                float end=depth;
                for(int i=1;i<=18;i++)
                {
                    float next=depth+i*.3f;
                    if(!Fits(new Rect(duplex?-1.7f:-.6f,depth,duplex?3.4f:1.2f,next-depth)))break;
                    end=next;
                }
                if(end-depth>2.1f&&Roll(12)<.76f)
                {
                    float left=-1.8f,right=1.8f;
                    for(int i=0;i<13;i++)
                    {
                        if(Fits(new Rect(left-1.5f,end-1.22f,1.5f,1.22f)))left-=1.5f;
                        if(Fits(new Rect(right,end-1.22f,1.5f,1.22f)))right+=1.5f;
                    }
                    if(Fits(new Rect(left,end-1.22f,right-left,1.22f)))
                    {
                        sidewalk=new Rect(left,end-1.22f,right-left,1.22f);
                        for(float x=left;x<right;x+=1.5f)
                            Surface(x,Mathf.Min(x+1.48f,right),end-1.22f,end,Paving,.13f);
                        end-=1.22f;
                    }
                }
                if(duplex){Walk(-1.1f);Walk(1.1f);}else Walk(0);
                occupied.Add(new Rect(duplex?-1.8f:-.7f,depth,duplex?3.6f:1.4f,end-depth));
                void Walk(float x)
                {
                    for(float z=depth;z<end-.04f;z+=.86f)
                        Surface(x-.58f,x+.58f,z,Mathf.Min(end,z+.83f),Paving,.10f);
                }
            }
            float mx=-side*(farm?2.4f:duplex?2.45f:1.48f),mz=farm?10:depth+2.25f;
            if(sidewalk.width>0)mz=Mathf.Min(mz,sidewalk.yMin-.5f);
            if(mz>depth+.8f&&Reserve(mx,mz,.68f,.86f,.36f,out float y))
            {
                Box(mx,y-.38f,mz,.15f,1.47f,.15f,Timber);
                Box(mx,y+1.09f,mz,.42f,.36f,.68f,Iron);
                Box(mx,y+1.45f,mz,.48f,.07f,.74f,Trim);
                Box(mx+.23f,y+1.31f,mz,.06f,.31f,.16f,Brick);
            }
        }

        void Driveway(bool workshop)
        {
            Color surface=farm?new Color(.52f,.43f,.32f):Roll(13)<.5f?Paving:new Color(.31f,.32f,.32f);
            for(int attempt=0;attempt<2;attempt++)
            {
                int sign=attempt==0?side:-side;
                float x=sign*(width+(workshop?3.45f:2.28f)),start=depth-6;
                float end=depth;
                if(!Free(Area(x,depth-3,3.45f,6)))continue;
                for(int i=1;i<=18;i++)
                {
                    float next=depth+i*.3f;
                    if(!Fits(new Rect(x-1.73f,depth,3.46f,next-depth)))break;
                    end=next;
                }
                if(end<depth+1||farm&&end<7.4f)continue;
                if(farm&&!Fits(new Rect(Mathf.Min(0,x),4.2f,Mathf.Abs(x),3.2f)))continue;
                side=sign;
                driveX=x;
                occupied.Add(new Rect(x-1.73f,start,3.46f,end-start));
                for(float z=start;z<end;z+=2)
                    Surface(x-1.67f,x+1.67f,z,Mathf.Min(z+2,end),surface,.07f);
                if(farm)
                {
                    float l=Mathf.Min(0,x),r=Mathf.Max(0,x);
                    Surface(l,r,4.2f,7.4f,surface,.085f);
                    occupied.Add(new Rect(l,4.2f,r-l,3.2f));
                }
                if(workshop&&Reserve(x,start-3.65f,5.9f,7.3f,.72f,out float y))
                    Building(x,y,start-3.65f,5.35f,6.8f,3.3f,1);
                if(farm||Roll(14)<.78f)Vehicle(x,depth-2.6f,farm||Roll(15)<.31f);
                return;
            }
        }

        void Outbuilding(bool barn)
        {
            float w=barn?8.2f:3.25f,d=barn?7.4f:3.6f;
            for(int i=0;i<5;i++)
            {
                float x=i==0?0:(i%2==1?-side:side)*(width+(i<3?0:w*.5f+1));
                float z=-depth-d*.5f-(i==0&&farm?.65f:i<3?6.4f:1);
                if(Reserve(x,z,w+.6f,d+.6f,.8f,out float y))
                {
                    Building(x,y,z,w,d,barn?4.2f:2.35f,barn?2:0);
                    return;
                }
            }
        }

        void Garden()
        {
            int count=1+Pick(16,3);
            for(int i=0;i<6&&count>0;i++)
            {
                float x=-side*(width+1.7f+(i%3)*2.3f),z=i<3?-1:-depth-4;
                if(!Reserve(x,z,2.12f,3.6f,.4f,out float y))continue;
                Box(x,y-.42f,z,1.8f,.72f,3.2f,Timber);
                for(int row=-1;row<=1;row++)
                    Box(x,y+.3f,z+row*.94f,1.48f,.2f+Roll(90+i+row)*.28f,.59f,row==0?leaves:leaves*.75f);
                count--;
            }
        }

        void Plantings(bool duplex)
        {
            int trees=1+Pick(17,5);
            for(int i=0;i<11&&trees>0;i++)
            {
                float x=(i%2==0?-1:1)*(2+Roll(20+i)*(width+9));
                float z=i<7?-depth-3-Roll(40+i)*14:depth-2-Roll(40+i)*depth;
                float radius=1.25f+Roll(60+i)*1.53f;
                if(!Reserve(x,z,radius*2+.3f,radius*2+.3f,1.8f,out _))continue;
                Tree(x,Ground(x,z),z,radius,i);
                trees--;
            }
            int shrubs=2+Pick(18,6);
            for(int i=0;i<shrubs;i++)
            {
                float x=(i%2==0?1:-1)*(width-.55f-i/2*1.18f),z=depth+1;
                if(Mathf.Abs(x)<(duplex?2.35f:2)||!Reserve(x,z,1.14f,1.16f,.48f,out _))continue;
                float y=Ground(x,z);
                if(Roll(190+i)<.34f)
                {
                    Box(x,y-.25f,z,1.08f,.54f,.86f,Brick);
                    Box(x,y+.29f,z,.98f,.26f,.76f,leaves);
                    for(int j=-1;j<=1;j++)Box(x+j*.3f,y+.55f,z+j*.13f,.22f,.15f,.24f,j==0?Trim:accent);
                }
                else Crown(x,y-.09f,z,.55f,.67f+Roll(80+i)*.56f,Foliage[Pick(110+i,4)],false);
            }
        }

        void Fence()
        {
            // Follow the surveyed perimeter on small lots. Enclose only the homesite
            // on acreage so a single property cannot generate miles of fencing.
            var shape=farm?FarmPlotGeometry.Yard(home):claim.Shape;
            if(!farm)
            {
                FarmVertex Corner(float x,float z)
                {
                    var v=rotation*new Vector3(x,0,z);
                    return new FarmVertex(home.X+v.x,home.Z+v.z);
                }
                var yard=FarmPlotGeometry.Path(new[]{Corner(-23,-29),Corner(23,-29),Corner(23,29),Corner(-23,29)});
                shape=Clipper.Intersect(shape,new Paths64{yard},FillRule.NonZero);
            }
            double units=FarmPlotGeometry.Units;
            var inset=Clipper.InflatePaths(shape,-.32*units,JoinType.Miter,EndType.Polygon);
            var inverse=Quaternion.Inverse(rotation);
            bool rails=farm||Roll(185)<.48f;
            Color paint=Roll(186)<.36f?Trim:Timber;
            int remaining=76;
            foreach(var path in inset)
            {
                if(Clipper.Area(path)<=0)continue;
                for(int i=0,j=path.Count-1;i<path.Count;j=i++)
                {
                    var a=Local(path[j]);var b=Local(path[i]);
                    int n=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(a,b)/3.3f));
                    for(int k=0;k<n;k++)
                    {
                        var p=Vector2.Lerp(a,b,k/(float)n);
                        var q=Vector2.Lerp(a,b,(k+1f)/n);
                        var r=Area((p.x+q.x)*.5f,(p.y+q.y)*.5f,Mathf.Abs(p.x-q.x)+.18f,Mathf.Abs(p.y-q.y)+.18f);
                        if(r.yMax>depth&&(r.xMin<2&&r.xMax>-2||r.xMin<driveX+2&&r.xMax>driveX-2))continue;
                        if(Blocked(r))continue;
                        if(remaining--==0)return;
                        Panel(p,q);
                    }
                }
            }

            Vector2 Local(Point64 point)
            {
                var v=inverse*new Vector3((float)(point.X/units-home.X),0,(float)(point.Y/units-home.Z));
                return new Vector2(v.x,v.z);
            }
            bool Blocked(Rect r)
            {
                foreach(var other in occupied)if(other!=sidewalk&&other.Overlaps(r))return true;
                return false;
            }
            void Panel(Vector2 p,Vector2 q)
            {
                float y=Ground(p.x,p.y);
                var a=at(p.x,y,p.y);var b=at(q.x,Ground(q.x,q.y),q.y);
                Box(p.x,y-.12f,p.y,.15f,rails?1.36f:1.68f,.15f,paint*.83f);
                void Board(float bottom,float top)=>quad(a+Vector3.up*bottom,b+Vector3.up*bottom,
                    b+Vector3.up*top,a+Vector3.up*top,paint);
                if(rails){Board(.38f,.54f);Board(.92f,1.08f);}
                else Board(.04f,1.42f);
            }
        }

        void Surface(float l,float r,float b,float f,Color color,float lift)
        {
            Vector3 P(float x,float z)=>at(x,Ground(x,z)+lift,z);
            quad(P(l,b),P(r,b),P(r,f),P(l,f),color);
        }

        void Box(float x,float y,float z,float w,float h,float d,Color color)
        {
            float l=x-w*.5f,r=x+w*.5f,b=z-d*.5f,f=z+d*.5f;
            var a=at(l,y,b);var c=at(r,y,b);var e=at(r,y,f);var g=at(l,y,f);
            var up=Vector3.up*h;
            quad(a,c,c+up,a+up,color*.82f);
            quad(c,e,e+up,c+up,color*.70f);
            quad(e,g,g+up,e+up,color);
            quad(g,a,a+up,g+up,color*.91f);
            quad(a+up,c+up,e+up,g+up,color*1.12f);
        }
    }
}
