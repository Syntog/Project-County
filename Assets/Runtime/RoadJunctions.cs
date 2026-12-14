using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class RoadNetwork
    {
        internal sealed class Junction
        {
            public readonly MapPoint Point;
            public readonly Dictionary<Path,float> Roads=new();
            public Path Primary {get;private set;}
            public float Height {get;private set;}
            public float FlattenRadius {get;private set;}
            public Arm[] Arms {get;private set;}=Array.Empty<Arm>();
            public bool Paved {get;private set;}

            public Junction(MapPoint point)=>Point=point;

            public void Update()
            {
                var arms=new List<Arm>();
                Primary=null;
                FlattenRadius=0;
                foreach(var (road,travel) in Roads)
                {
                    if(Primary==null||road.Road.id>0&&(Primary.Road.id==0||road.Road.id<Primary.Road.id))
                    {
                        Primary=road;
                        Height=road.BaseElevation(travel);
                    }
                    var direction=road.At(travel).Direction;
                    FlattenRadius=Mathf.Max(FlattenRadius,road.Profile.HalfWidth*1.42f+2);
                    if(travel>1)arms.Add(new Arm(road,travel,-1,-direction));
                    if(road.Length-travel>1)arms.Add(new Arm(road,travel,1,direction));
                }
                arms.Sort((a,b)=>a.Angle.CompareTo(b.Angle));
                Arms=arms.ToArray();
                Paved=Roads.Count>1&&(Arms.Length>2||Arms.Length==2&&
                    (Vector2.Dot(Arms[0].Direction,Arms[1].Direction)>-.9995f||
                    Arms[0].Road.Road.type!=Arms[1].Road.Road.type));
                if(!Paved)return;
                for(int i=0;i<Arms.Length;i++)
                {
                    Arm a=Arms[i],b=Arms[(i+1)%Arms.Length];
                    float angle=b.Angle-a.Angle;
                    if(angle<0)angle+=Mathf.PI*2;
                    float cross=Mathf.Sin(angle);
                    float aWidth=a.Road.Profile.HalfWidth,bWidth=b.Road.Profile.HalfWidth;
                    if(angle<Mathf.PI-.06f)
                    {
                        a.Trim=Mathf.Max(a.Trim,(bWidth+aWidth*Mathf.Cos(angle))/Mathf.Max(.25f,cross)+3.5f);
                        b.Trim=Mathf.Max(b.Trim,(aWidth+bWidth*Mathf.Cos(angle))/Mathf.Max(.25f,cross)+3.5f);
                    }
                }
                foreach(var arm in Arms)
                {
                    float available=arm.Sign>0?arm.Road.Length-arm.Travel:arm.Travel;
                    foreach(var other in arm.Road.Junctions)
                    {
                        if(other==this||!other.Roads.TryGetValue(arm.Road,out float next))continue;
                        float delta=(next-arm.Travel)*arm.Sign;
                        if(delta>1)available=Mathf.Min(available,delta*.49f);
                    }
                    arm.Trim=Mathf.Min(available,Mathf.Clamp(arm.Trim,2,64));
                }
            }

            public (float from,float to) Cut(Path path)
            {
                float from=Roads[path],to=from;
                foreach(var arm in Arms)
                {
                    if(arm.Road!=path)continue;
                    if(arm.Sign<0)from-=arm.Trim;
                    else to+=arm.Trim;
                }
                return (from,to);
            }
        }

        internal sealed class Arm
        {
            public readonly Path Road;
            public readonly int Sign;
            public readonly float Travel,Angle;
            public readonly Vector2 Direction;
            public float Trim;
            public Arm(Path road,float travel,int sign,Vector2 direction)
            {
                Road=road;Travel=travel;Sign=sign;Direction=direction;
                Angle=Mathf.Atan2(direction.y,direction.x);
                Trim=3.5f;
            }

            public Station Portal=>Road.At(Mathf.Clamp(Travel+Sign*Trim,0,Road.Length));
        }

        readonly struct Contact
        {
            public readonly Path Other;
            public readonly MapPoint Point;
            public readonly float Travel,OtherTravel;
            public Contact(Path other,MapPoint point,float travel,float otherTravel)
            {Other=other;Point=point;Travel=travel;OtherTravel=otherTravel;}
        }

        Dictionary<long,List<Junction>> junctionBuckets=new();
        internal event Action<HashSet<Path>,HashSet<Junction>> JunctionsChanged;

        Junction FindJunction(MapPoint point,float radius)
        {
            double best=radius*radius;
            Junction result=null;
            for(int x=Bucket(point.X-radius);x<=Bucket(point.X+radius);x++)
            for(int z=Bucket(point.Z-radius);z<=Bucket(point.Z+radius);z++)
            {
                if(!junctionBuckets.TryGetValue(Key(x,z),out var nodes))continue;
                foreach(var node in nodes)
                {
                    double distance=Squared(point,node.Point);
                    if(distance>=best)continue;
                    best=distance;
                    result=node;
                }
            }
            return result;
        }

        static void SmoothJoin(ref RoadRecord road,Connection start,Connection end,MapPoint handle)
        {
            Vector2 difference=new((float)(road.x1-road.x0),(float)(road.z1-road.z0));
            float length=difference.magnitude;
            if(length<12)return;
            Vector2 chord=difference/length;
            bool alignStart=start.Outward.sqrMagnitude>.5f,alignEnd=end.Outward.sqrMagnitude>.5f;
            // A hairpin at a shared endpoint is a junction. A connection going back
            // to the other end of the same road gets a two-piece return curve.
            bool loop=alignStart&&alignEnd&&start.Id==end.Id;
            if(!loop)
            {
                alignStart&=Vector2.Dot(start.Outward,chord)>-.4f;
                alignEnd&=Vector2.Dot(end.Outward,-chord)>-.4f;
            }
            if(!alignStart&&!alignEnd)return;
            if(!road.curved&&!loop&&(!alignStart||Vector2.Dot(start.Outward,chord)>.9999f)&&
                (!alignEnd||Vector2.Dot(end.Outward,-chord)>.9999f))return;
            MapPoint a=road.BaseStart,b=road.BaseEnd;
            Vector2 aDirection=alignStart?start.Outward:Direction(a,handle);
            Vector2 bDirection=alignEnd?end.Outward:Direction(b,handle);
            if(!road.curved)
            {
                if(!alignStart)aDirection=chord;
                if(!alignEnd)bDirection=-chord;
            }
            float aLength=road.curved?Mathf.Clamp((float)Distance(a,handle)*.67f,length*.17f,length*.75f):length*.34f;
            float bLength=road.curved?Mathf.Clamp((float)Distance(b,handle)*.67f,length*.17f,length*.75f):length*.34f;
            if(loop)
            {
                Vector2 left=new(-chord.y,chord.x);
                var middle=Mix(a,b,.5);
                float offset=road.curved?(float)((handle.X-middle.X)*left.x+(handle.Z-middle.Z)*left.y):0;
                float side=offset<0?-1:1;
                var via=Along(middle,left,side*Mathf.Clamp(Mathf.Abs(offset),length*.65f,length*1.4f));
                road.viaX=via.X;road.viaZ=via.Z;
                aLength=bLength=length*.49f;
            }
            MapPoint first=Along(a,aDirection,aLength),last=Along(b,bDirection,bLength);
            road.bendX=first.X;road.bendZ=first.Z;road.controlX=last.X;road.controlZ=last.Z;
            road.curved=road.cubic=true;road.loop=loop;

            static Vector2 Direction(MapPoint a,MapPoint b)=>new Vector2((float)(b.X-a.X),(float)(b.Z-a.Z)).normalized;
        }

        List<Contact> FindContacts(Path path)
        {
            var contacts=new List<Contact>();
            Endpoint(path.Road.startRoadId,0);
            Endpoint(path.Road.endRoadId,path.Length);
            for(int i=1;i<path.Stations.Length;i++)
            {
                var a=path.Stations[i-1];var b=path.Stations[i];
                if(!buckets.TryGetValue(Key(Bucket(a.Point.X),Bucket(a.Point.Z)),out var spans))continue;
                double ux=b.Point.X-a.Point.X,uz=b.Point.Z-a.Point.Z;
                foreach(var span in spans)
                {
                    if(span.Path==path)continue;
                    var c=span.Path.Stations[span.Index];var d=span.Path.Stations[span.Index+1];
                    double vx=d.Point.X-c.Point.X,vz=d.Point.Z-c.Point.Z;
                    double cross=ux*vz-uz*vx;
                    if(cross*cross<.035*(ux*ux+uz*uz)*(vx*vx+vz*vz)||Math.Abs(cross)<.0001)continue;
                    double dx=c.Point.X-a.Point.X,dz=c.Point.Z-a.Point.Z;
                    double t=(dx*vz-dz*vx)/cross,s=(dx*uz-dz*ux)/cross;
                    if(t<-.00001||t>1.00001||s<-.00001||s>1.00001)continue;
                    float travel=Mathf.Lerp(a.Distance,b.Distance,(float)t);
                    float other=Mathf.Lerp(c.Distance,d.Distance,(float)s);
                    Add(span.Path,Mix(a.Point,b.Point,t),travel,other);
                }
            }
            for(int i=contacts.Count-1;i>=0;i--)
            {
                var contact=contacts[i];
                var junction=FindJunction(contact.Point,1.4f);
                if(junction==null)continue;
                foreach(var member in junction.Roads)
                    if(member.Key!=path)Add(member.Key,junction.Point,contact.Travel,member.Value);
            }
            return contacts;

            void Endpoint(int id,float travel)
            {
                if(id==0||!roads.TryGetValue(id,out var other)||other==path)return;
                var end=path.At(travel);
                var anchor=other.Nearest(end.Point);
                if(Squared(anchor.Point,end.Point)<4)
                    Add(other,end.Point,travel,anchor.Distance);
            }

            void Add(Path other,MapPoint point,float travel,float otherTravel)
            {
                if(path.Interior(travel)||other.Interior(otherTravel))return;
                foreach(var c in contacts)
                    if(c.Other==other&&Mathf.Abs(c.Travel-travel)<1.5f&&Mathf.Abs(c.OtherTravel-otherTravel)<1.5f)return;
                contacts.Add(new Contact(other,point,travel,otherTravel));
            }
        }

        void AttachPreview(Path path,List<Contact> contacts)
        {
            foreach(var contact in contacts)
            {
                var existing=FindJunction(contact.Point,1.4f);
                MapPoint point=existing?.Point??contact.Point;
                Junction preview=path.Junctions.Find(node=>Squared(node.Point,point)<2);
                if(preview==null)
                {
                    preview=new Junction(point);
                    path.Junctions.Add(preview);
                    if(existing!=null)
                        foreach(var entry in existing.Roads)preview.Roads.Add(entry.Key,entry.Value);
                }
                preview.Roads.TryAdd(contact.Other,contact.OtherTravel);
                preview.Roads.TryAdd(path,contact.Travel);
            }
            foreach(var junction in path.Junctions)junction.Update();
            Regrade(path);
        }

        void RegisterJunctions(Path path,bool added,bool notify)
        {
            var affected=new HashSet<Path>{path};
            var nodes=new HashSet<Junction>();
            if(added)
            {
                foreach(var contact in FindContacts(path))
                {
                    var node=FindJunction(contact.Point,1.4f);
                    if(node==null)
                    {
                        node=new Junction(contact.Point);
                        long key=Key(Bucket(node.Point.X),Bucket(node.Point.Z));
                        if(!junctionBuckets.TryGetValue(key,out var list))junctionBuckets[key]=list=new();
                        list.Add(node);
                    }
                    Attach(node,contact.Other,contact.OtherTravel);
                    Attach(node,path,contact.Travel);
                    nodes.Add(node);
                    foreach(var road in node.Roads.Keys)affected.Add(road);
                }
            }
            else
            {
                foreach(var node in path.Junctions)
                {
                    node.Roads.Remove(path);
                    foreach(var remaining in node.Roads.Keys)affected.Add(remaining);
                    if(node.Roads.Count<2)
                    {
                        foreach(var remaining in node.Roads.Keys)remaining.Junctions.Remove(node);
                        node.Roads.Clear();
                        long key=Key(Bucket(node.Point.X),Bucket(node.Point.Z));
                        var list=junctionBuckets[key];
                        list.Remove(node);
                        if(list.Count==0)junctionBuckets.Remove(key);
                    }
                    nodes.Add(node);
                }
                path.Junctions.Clear();
            }
            foreach(var road in affected)foreach(var node in road.Junctions)nodes.Add(node);
            foreach(var node in nodes)node.Update();
            foreach(var road in affected)Regrade(road);
            if(notify)JunctionsChanged?.Invoke(affected,nodes);

            static void Attach(Junction node,Path road,float travel)
            {
                if(node.Roads.TryAdd(road,travel))road.Junctions.Add(node);
            }
        }

        static void Regrade(Path path)
        {
            for(int i=0;i<path.Stations.Length;i++)
            {
                var station=path.Stations[i];
                float basis=path.BaseElevation(station.Distance),height=basis;
                float strongest=0;
                foreach(var node in path.Junctions)
                {
                    // A tangent between arc pieces is not an intersection.
                    // Flattening it would create a dip on either side of the join.
                    if(!node.Paved&&path.Road.generated&&path.Road.cubic)continue;
                    float travel=node.Roads[path];
                    var (from,to)=node.Cut(path);
                    float delta=station.Distance-travel;
                    float trim=delta<0?travel-from:to-travel;
                    float influence=1-Mathf.SmoothStep(0,1,(Mathf.Abs(delta)-trim)/Mathf.Max(12,trim*.8f));
                    if(influence<=strongest)continue;
                    strongest=influence;
                    height=Mathf.Lerp(basis,node.Height,influence);
                }
                path.Stations[i]=new Station(station.Point,station.Direction,height,station.Distance);
            }
        }

        float GradeJunction(MapPoint point,float ground)
        {
            var node=FindJunction(point,37);
            if(node==null||!node.Paved)return ground;
            float distance=(float)Distance(point,node.Point);
            float strength=1-Mathf.SmoothStep(0,1,(distance-node.FlattenRadius)/8);
            return Mathf.Lerp(ground,Mathf.Min(ground,node.Height-.32f),strength);
        }

        bool OverlapsPavement(Path path,Station station,List<Contact> contacts)
        {
            if(!buckets.TryGetValue(Key(Bucket(station.Point.X),Bucket(station.Point.Z)),out var spans))return false;
            foreach(var span in spans)
            {
                float clearance=path.Profile.HalfWidth+span.Path.Profile.HalfWidth-.5f;
                double separation=Project(span,station.Point,out float t);
                if(separation>=clearance*clearance)continue;
                float travel=Mathf.Lerp(span.Path.Stations[span.Index].Distance,span.Path.Stations[span.Index+1].Distance,t);
                bool connected=false;
                foreach(var contact in contacts)
                {
                    if(contact.Other!=span.Path)continue;
                    var a=path.At(contact.Travel).Direction;
                    var b=span.Path.At(contact.OtherTravel).Direction;
                    float cross=Mathf.Abs(a.x*b.y-a.y*b.x);
                    float allowance=Mathf.Min(115,(clearance+3)/Mathf.Max(.26f,cross));
                    if(cross<.2f&&separation<.25&&Mathf.Abs(travel-contact.OtherTravel)>3&&
                        Mathf.Abs(station.Distance-contact.Travel)>3)continue;
                    if(Mathf.Abs(station.Distance-contact.Travel)<=allowance&&
                        Mathf.Abs(travel-contact.OtherTravel)<=allowance){connected=true;break;}
                }
                if(!connected)
                {
                    if(path.OnSpan(station.Distance)||span.Path.OnSpan(travel))
                    {
                        float elevation=Mathf.Lerp(span.Path.Stations[span.Index].Height,span.Path.Stations[span.Index+1].Height,t);
                        if(Math.Abs(station.Height-elevation)>=CrossingClearance)continue;
                    }
                    return true;
                }
            }
            return false;
        }
    }
}
