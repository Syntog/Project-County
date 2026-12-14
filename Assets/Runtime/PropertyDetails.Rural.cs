using UnityEngine;

namespace ProjectCounty.Foundation
{
    internal sealed partial class PropertyDetails
    {
        void RuralYard(RanchSpec ranch,RuralLane lane)
        {
            occupied.Add(Area(0,0,width*2+.08f,depth*2+.08f));
            if(ranch!=null)RanchSupports(ranch);
            var inverse=Quaternion.Inverse(rotation);
            var drive=new Vector2[lane.points.Length];
            for(int i=0;i<drive.Length;i++)
            {
                var p=inverse*lane.points[i].Point.RelativeTo(home);
                drive[i]=new Vector2(p.x,p.z);
            }
            driveX=drive[^1].x;
            if(Mathf.Abs(driveX)>.1f)side=driveX>0?1:-1;
            Color gravel=Roll(312)<.66f?new Color(.64f,.55f,.43f):new Color(.58f,.55f,.50f);
            map.Roads.Roads.TryGetValue(claim.Home.parcel.roadId,out var road);
            RuralStrip(drive,lane.width,gravel,.085f,road);
            occupied.Add(new Rect(driveX-lane.width*.5f,drive[^1].y,lane.width,22-drive[^1].y));

            // A short walk links the actual porch to the side of the garage
            // apron. A house without a garage gets a separate parking pad.
            bool garage=ranch!=null&&ranch.DriveWidth>0;
            float half=garage?Mathf.Max(2.8f,ranch.DriveWidth*.5f):3.7f;
            float garageZ=garage?ranch.DriveZ+.43f:depth+2.3f;
            float edge=depth+7.25f;
            Slab(driveX-half,driveX+half,garageZ,edge,garage?.04f:float.NaN,Paving*.91f);
            float px=ranch?.WalkX??0,pz=(ranch?.WalkZ??depth)-.04f;
            float join=garage?depth+3:garageZ+.25f;
            Slab(px-.58f,px+.58f,pz,join,.016f,Paving);
            if(garage)
            {
                float x=driveX-side*(half-.14f);
                Slab(Mathf.Min(x,px-.58f),Mathf.Max(x,px+.58f),join-1.16f,join,float.NaN,Paving);
            }
            if(Roll(315)<.62f)Vehicle(driveX+side*(half-1.3f),edge-2.8f,Roll(316)<.57f);
            if(lane.shop)Workshop();

            if(Roll(317)<.16f)Pool(Roll(318)<.4f);
            else if(Roll(319)<.48f)Garden();
            if(Roll(320)<.34f)YardActivity();
            if(Roll(321)<.54f)Bins();
            Plantings(false);

            void Workshop()
            {
                // Place the garage on the same side as the main approach and
                // turn a spur into its door without driving across the porch.
                float x=side*17.8f;
                if(!Reserve(x,0,9.8f,11.4f,.83f,out float grade))return;
                Building(x,grade,0,9,10.8f,4.05f,1);
                Slab(x-3.9f,x+3.9f,5.41f,12,grade+.02f,gravel);
                Vector2[] branch={
                    new(driveX,19.6f),new(Mathf.Lerp(driveX,x,.22f),18.2f),
                    new(Mathf.Lerp(driveX,x,.74f),17.1f),new(x-side*.75f,15.3f),
                    new(x,13.4f),new(x,11.2f)
                };
                RuralStrip(branch,3.6f,gravel,.104f,null);
                occupied.Add(new Rect(Mathf.Min(driveX,x)-2,11,Mathf.Abs(x-driveX)+4,11));
            }
        }

        // Keep the door edge at foundation level, then grade the pad into
        // the driveway. Close raised edges so a sloping site has no air gap.
        void Slab(float left,float right,float back,float front,float door,Color color)
        {
            int rows=Mathf.Max(1,Mathf.CeilToInt((front-back)/2));
            Vector3 a=default,b=default;
            for(int i=0;i<=rows;i++)
            {
                float z=Mathf.Lerp(back,front,i/(float)rows);
                var l=Point(left);var r=Point(right);
                if(i>0)
                {
                    quad(a,b,r,l,color);
                    Edge(a,l);Edge(b,r);
                }
                if(i==0||i==rows)Edge(l,r);
                a=l;b=r;

                Vector3 Point(float x)
                {
                    float y=Ground(x,z)+.123f;
                    if(!float.IsNaN(door))
                        y=Mathf.Lerp(door,y,Mathf.Clamp01((z-back)/Mathf.Min(5,front-back)));
                    return at(x,y,z);
                }
            }
            occupied.Add(Rect.MinMaxRect(left,back,right,front));
            void Edge(Vector3 p,Vector3 q)=>quad(p,q,q-Vector3.up*1.2f,p-Vector3.up*1.2f,color*.76f);
        }

        // The first surveyed point is on the road centerline. Match both
        // sides to the road cross-section before following the terrain.
        void RuralStrip(Vector2[] line,float width,Color color,float lift,RoadNetwork.Path road)
        {
            float half=width*.5f;
            int start=road==null?0:1;
            Vector2 previous=line[start];
            Vector2 across=Normal(line[start+1]-previous)*half;
            Vector3 a=GroundPoint(previous-across),b=GroundPoint(previous+across);
            if(road!=null)
            {
                var world=rotation*new Vector3(line[0].x,0,line[0].y);
                var station=road.Nearest(new MapPoint(home.X+world.x,home.Z+world.z));
                var dir=rotation*new Vector3(line[1].x-line[0].x,0,line[1].y-line[0].y);
                float sign=Mathf.Sign(station.Direction.x*dir.z-station.Direction.y*dir.x);
                float flare=half+.7f;
                Join(Curb(-flare),Curb(flare),a,b,.87f);

                Vector3 Curb(float offset)
                {
                    var p=road.At(Mathf.Clamp(station.Distance+sign*offset,0,road.Length));
                    float edge=road.Profile.HalfWidth-.08f;
                    float y=road.Profile.Elevation(p.Height,edge)+(road.Profile.Sidewalk>0?.13f:0)+.018f;
                    var v=Quaternion.Inverse(rotation)*p.Offset(sign*edge).RelativeTo(home,y-baseY);
                    return at(v.x,v.y,v.z);
                }
            }
            for(int i=start+1;i<line.Length;i++)
            {
                var delta=line[i]-previous;
                var normal=Normal(delta);
                var next=i+1<line.Length?Normal(line[i+1]-line[i]):normal;
                var end=(normal+next)*(half/Mathf.Max(.5f,1+Vector2.Dot(normal,next)));
                int steps=Mathf.Max(1,Mathf.CeilToInt(delta.magnitude/2.75f));
                for(int j=1;j<=steps;j++)
                {
                    float t=j/(float)steps;
                    var p=previous+delta*t;
                    var offset=Vector2.Lerp(across,end,t);
                    var l=GroundPoint(p-offset);var r=GroundPoint(p+offset);
                    Join(a,b,l,r,.28f);
                    a=l;b=r;
                }
                previous=line[i];across=end;
            }

            Vector2 Normal(Vector2 d)=>new Vector2(d.y,-d.x).normalized;
            Vector3 GroundPoint(Vector2 p)
            {
                // Keep the throat visible over the graded shoulder, fading
                // back into the lower gravel ribbon before reaching the pad.
                float raise=road==null?0:.085f*(1-Mathf.SmoothStep(0,1,
                    (p-line[0]).magnitude/road.Profile.GradingEdge));
                return at(p.x,Ground(p.x,p.y)+lift+raise,p.y);
            }
            void Join(Vector3 l,Vector3 r,Vector3 u,Vector3 v,float skirt)
            {
                // Slightly darker loose gravel between the two wheel tracks.
                var m=Vector3.Lerp(l,r,.38f);var n=Vector3.Lerp(l,r,.62f);
                var p=Vector3.Lerp(u,v,.38f);var q=Vector3.Lerp(u,v,.62f);
                quad(l,m,p,u,color);
                quad(m,n,q,p,color*.89f);
                quad(n,r,v,q,color);
                var drop=Vector3.up*skirt;
                quad(l,u,u-drop,l-drop,color*.75f);
                quad(r,v,v-drop,r-drop,color*.75f);
            }
        }
    }
}
