using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class RoadView
    {
        // Built in the same local coordinate system and mesh as the pavement.
        // Material colors distinguish lit faces, shaded beams and recessed surfaces.
        void BuildStructure(RoadNetwork.Path path,MapPoint originPoint)
        {
            float w=path.Profile.HalfWidth;
            Color chalk=new(.76f,.76f,.71f),stone=new(.54f,.56f,.55f),shade=new(.36f,.40f,.42f);
            Color steel=new(.22f,.28f,.31f),dark=new(.08f,.11f,.14f),lamp=new(1,.76f,.31f);
            Vector3 P(RoadNetwork.Station s,float x,float y,float forward=0)
            {
                var p=s.Offset(x).RelativeTo(originPoint,s.Height+y);
                return p+new Vector3(s.Direction.x,0,s.Direction.y)*forward;
            }
            void Box(RoadNetwork.Station s,float x,float along,float half,float depth,float bottom,float top,Color face)
            {
                Vector3 A(float dx,float dz,float h)=>P(s,x+dx,h,along+dz);
                var a=A(-half,-depth,bottom);var b=A(half,-depth,bottom);
                var c=A(-half,depth,bottom);var d=A(half,depth,bottom);
                var rise=Vector3.up*(top-bottom);
                Quad(a,b,a+rise,b+rise,face*.91f);Quad(c,d,c+rise,d+rise,face*.83f);
                Quad(a,c,a+rise,c+rise,face*.72f);Quad(b,d,b+rise,d+rise,face);
                Quad(a+rise,b+rise,c+rise,d+rise,face*1.1f);
                Quad(a,b,c,d,shade);
            }
            void Sweep(float start,float end,float x,float h,float x2,float h2,Color color)
            {
                var a=path.At(start);
                foreach(var b in path.Stations)
                {
                    if(b.Distance<=start)continue;
                    if(b.Distance>=end)break;
                    Quad(P(a,x,h),P(a,x2,h2),P(b,x,h),P(b,x2,h2),color);
                    a=b;
                }
                var last=path.At(end);
                Quad(P(a,x,h),P(a,x2,h2),P(last,x,h),P(last,x2,h2),color);
            }
            float first=path.SpanStart,last=path.SpanEnd;
            if(path.Road.structure==RoadStructure.Tunnel)
            {
                Portal(first,1);Portal(last,-1);
                return;
            }
            float curb=path.Profile.Elevation(0,w)-.035f;
            Sweep(first,last,-w,-1.15f+curb,w,-1.15f+curb,dark);
            for(int side=-1;side<=1;side+=2)
            {
                float x=w*side;
                Sweep(first,last,x,curb-1.15f,x,curb-.58f,steel);
                Sweep(first,last,x,curb-.58f,x,curb+.54f,stone);
                Sweep(first,last,x,curb+.54f,x-side*.38f,curb+.54f,chalk);
                Sweep(first,last,x-side*.38f,curb+.54f,x-side*.38f,curb,shade);
                Sweep(first,last,x-side*.17f,curb+.84f,x-side*.17f,curb+.99f,steel);
                Sweep(first,last,x-side*.27f,curb+.99f,x-side*.06f,curb+.99f,chalk);
                for(float t=first;t<last;t+=5)
                {
                    var s=path.At(t);
                    Box(s,x-side*.17f,0,.065f,.095f,curb+.53f,curb+.91f,steel);
                }
            }
            int spans=Mathf.Max(1,Mathf.CeilToInt((last-first)/44));
            for(int i=0;i<=spans;i++)
            {
                bool end=i==0||i==spans;
                var s=path.At(Mathf.Lerp(first,last,i/(float)spans));
                if(end)
                {
                    float floor=Mathf.Min(-2.2f,map.GroundHeight(s.Point)-s.Height-1);
                    Box(s,0,0,w,1.1f,floor,curb-.08f,stone);
                    continue;
                }
                int count=w>8?2:1;
                for(int k=0;k<count;k++)
                {
                    float x=count==1?0:(k==0?-1:1)*w*.53f;
                    var p=s.Offset(x);
                    if(!map.Roads.PierClear(p,path,3))continue;
                    float floor=map.GroundHeight(p)-s.Height;
                    if(floor>=curb-2)continue;
                    float width=Mathf.Min(2.4f,w*.29f);
                    Box(s,x,0,width+.6f,1.8f,floor-1.1f,floor+.42f,shade);
                    Box(s,x,0,width,1.1f,floor-.6f,curb-1.48f,stone);
                    Box(s,x,0,w/(count*1.35f),1.42f,curb-1.83f,curb-.98f,shade);
                }
            }

            void Portal(float t,int sign)
            {
                // Start the masonry a few metres before the protected terrain
                // so the mouth stays visible even on coarser ground tiles.
                float cover=Mathf.Min((float)TerrainMap.Spacing*1.6f,Mathf.Min(t,path.Length-t)*.76f);
                float mouth=t-sign*cover;
                const float inset=1.4f;
                var s=path.At(mouth);
                float width=w+.4f;
                float rise=Mathf.Min(3.2f,width*.58f);
                const float spring=4.7f;
                float crown=spring+rise;
                for(int side=-1;side<=1;side+=2)
                {
                    float x=side*(width+.85f);
                    Box(s,x,-sign*.5f,.85f,.5f,-1,spring,stone);
                    Box(s,x,-sign*1.05f,.81f,.12f,.28f,.62f,Yellow);
                    Box(s,x,-sign*1.05f,.81f,.12f,1.1f,1.45f,Yellow);
                    float approach=sign>0?Mathf.Max(0,mouth-28):Mathf.Min(path.Length,mouth+28);
                    var a=path.At(approach);
                    Quad(P(a,side*w,-.6f),P(a,side*w,.25f),P(s,side*width,-.65f),P(s,side*width,spring),shade);
                    Quad(P(a,side*(w+.6f),-.6f),P(a,side*(w+.6f),.25f),
                        P(s,side*(width+1.7f),-1),P(s,side*(width+1.7f),spring),stone);
                    Quad(P(a,side*w,.25f),P(a,side*(w+.6f),.25f),P(s,side*width,spring),P(s,side*(width+1.7f),spring),chalk);
                    Quad(P(s,side*width,-.65f,-sign),P(s,side*width,spring,-sign),
                        P(s,side*width,-.65f,sign*5),P(s,side*width,spring,sign*5),dark);
                }
                // Carry the portal shell into the hillside along the road.
                var back=path.At(t);
                for(int side=-1;side<=1;side+=2)
                {
                    float x=side*(width+1.7f);
                    Quad(P(s,x,-1),P(s,x,spring),P(back,x,-1),P(back,x,spring),stone);
                }
                Color black=new(.024f,.033f,.041f);
                Quad(P(s,-width,-.7f,sign*inset),P(s,width,-.7f,sign*inset),
                    P(s,-width,spring,sign*inset),P(s,width,spring,sign*inset),black);
                for(int i=0;i<24;i++)
                {
                    float a=i*Mathf.PI/24,b=(i+1)*Mathf.PI/24;
                    Vector3 Arch(float angle,float pad,float distance)=>P(s,Mathf.Cos(angle)*(width+pad),
                        spring+Mathf.Sin(angle)*(rise+pad),distance*sign);
                    Quad(Arch(a,0,-1),Arch(a,1.7f,-1),Arch(b,0,-1),Arch(b,1.7f,-1),i%2==0?stone:stone*.94f);
                    Vector3 Rear(float angle)=>P(back,Mathf.Cos(angle)*(width+1.7f),
                        spring+Mathf.Sin(angle)*(rise+1.7f));
                    Quad(Arch(a,1.7f,-1),Rear(a),Arch(b,1.7f,-1),Rear(b),chalk);
                    Triangle(Rear(a),Rear(b),P(back,0,0),shade);
                    Quad(Arch(a,0,-1),Arch(a,0,inset),Arch(b,0,-1),Arch(b,0,inset),dark);
                    Triangle(Arch(a,0,inset),Arch(b,0,inset),P(s,0,spring,inset*sign),black);
                }
                for(int i=-1;i<=1;i++)
                    Box(s,i*width*.41f,sign*.8f,.38f,.52f,crown-.73f,crown-.5f,lamp);
            }
        }
    }
}
