using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // Local-space indexed geometry shared across instances. CountyRoad uses vertex
    // colour, with two-sided faces and no lighting pass, so bake the shading here.
    internal sealed class PropertyGeometry
    {
        internal readonly Vector3[] Points;
        internal readonly Color32[] Colors;
        internal readonly int[] Indices;
        static readonly Dictionary<char,Color32> palette=new()
        {
            ['W']=new(164,112,65,255),['B']=new(92,60,43,255),['T']=new(214,179,120,255),
            ['I']=new(73,83,87,255),['K']=new(36,39,43,255),['S']=new(174,185,188,255),
            ['A']=new(255,255,255,0),['R']=new(187,58,46,255),['O']=new(225,118,44,255),
            ['Y']=new(241,194,66,255),['G']=new(83,137,66,255),['L']=new(151,181,80,255),
            ['D']=new(48,92,63,255),['C']=new(231,221,190,255),['F']=new(241,242,236,255),
            ['U']=new(54,92,153,255),['V']=new(114,182,210,255),['P']=new(224,130,149,255),
            ['M']=new(128,86,150,255),['E']=new(47,144,137,255),['H']=new(86,132,149,255),
            ['N']=new(137,132,119,255),['J']=new(160,83,59,255)
        };

        internal PropertyGeometry(Vector3 size,string recipe)
        {
            var builder=new Builder();
            foreach(string token in recipe.Split(' ',StringSplitOptions.RemoveEmptyEntries))builder.Add(size,token);
            Points=builder.points.ToArray();Colors=builder.colors.ToArray();Indices=builder.indices.ToArray();
            // Beam endpoints are centerlines. Fit the completed silhouette, including
            // beam thickness, to the exact footprint used for parcel reservations.
            Vector3 min=Points[0],max=min;
            foreach(var point in Points){min=Vector3.Min(min,point);max=Vector3.Max(max,point);}
            var span=max-min;
            if(span.x<=0||span.y<=0||span.z<=0)throw new FormatException("Flat property model "+recipe);
            var scale=new Vector3(size.x/span.x,size.y/span.y,size.z/span.z);
            var origin=new Vector3(size.x*.5f,0,size.z*.5f);
            for(int i=0;i<Points.Length;i++)Points[i]=Vector3.Scale(Points[i]-min,scale)-origin;
        }

        // Zero alpha marks faces tinted in the individual property's accent colour.
        internal Color Tint(int i,Color accent)
        {
            var c=Colors[i];
            if(c.a!=0)return c;
            var result=accent*(c.r/255f);result.a=1;return result;
        }

        sealed class Builder
        {
            internal readonly List<Vector3> points=new();
            internal readonly List<Color32> colors=new();
            internal readonly List<int> indices=new();
            const int Sides=8;
            static readonly Vector2[] circle=Circle();
            static Vector2[] Circle()
            {
                var result=new Vector2[Sides];
                for(int i=0;i<Sides;i++)
                {
                    float a=i*(Mathf.PI*2/Sides);
                    result[i]=new Vector2(Mathf.Cos(a),Mathf.Sin(a));
                }
                return result;
            }

            Vector3 center,right,up,forward;
            int layer;
            Color32 paint;
            int Vertex(float x,float y,float z,float shade)
            {
                points.Add(center+right*x+up*y+forward*z);
                colors.Add(new Color32((byte)(paint.r*shade),(byte)(paint.g*shade),(byte)(paint.b*shade),paint.a));
                return points.Count-1;
            }
            void Tri(int a,int b,int c)
            {
                indices.Add(a);indices.Add(b);indices.Add(c);
            }
            void Quad(int a,int b,int c,int d)
            {
                Tri(a,b,c);Tri(a,c,d);
            }

            internal void Add(Vector3 size,string token)
            {
                bool beam=token.StartsWith("b",StringComparison.Ordinal);
                int offset=char.IsLower(token[0])?1:0;
                char shape=offset==0?'a':token[0];
                if(token.Length!=offset+(beam?8:7)||!palette.TryGetValue(token[offset],out paint))
                    throw new FormatException("Invalid property part "+token);
                int Digit(int i)
                {
                    int n=token[offset+1+i]-'0';
                    if(n<0||n>9)throw new FormatException("Invalid coordinate "+token);
                    return n;
                }
                Vector3 Point(int x,int y,int z)=>new((x/9f-.5f)*size.x,y/9f*size.y,(z/9f-.5f)*size.z);
                if(beam)
                {
                    Vector3 a=Point(Digit(0),Digit(1),Digit(2)),b=Point(Digit(3),Digit(4),Digit(5));
                    center=(a+b)*.5f;up=(b-a)*.5f;
                    float r=Digit(6)*Mathf.Min(size.x,Mathf.Min(size.y,size.z))/18f;
                    if(a==b||r==0)throw new FormatException("Empty beam "+token);
                    var axis=up.normalized;
                    right=Vector3.Cross(axis,Mathf.Abs(axis.y)>.96f?Vector3.forward:Vector3.up).normalized*r;
                    forward=Vector3.Cross(right,axis);
                    Block();
                    return;
                }
                Vector3 lo=Point(Digit(0),Digit(2),Digit(4)),hi=Point(Digit(1),Digit(3),Digit(5));
                Vector3 extent=(hi-lo)*.5f;
                if(extent.x<=0||extent.y<=0||extent.z<=0)throw new FormatException("Empty part "+token);
                center=(lo+hi)*.5f;
                // Trim and panels often end on the same grid plane as a wall.
                // Give later pieces a tiny reveal to avoid depth flicker.
                extent+=Vector3.one*(layer++*.0008f*Mathf.Min(size.x,Mathf.Min(size.y,size.z)));
                right=Vector3.right*extent.x;up=Vector3.up*extent.y;forward=Vector3.forward*extent.z;
                if(shape is 'x' or 'o')(up,right)=(right,up);
                if(shape is 'z' or 'q')(up,forward)=(forward,up);
                if(shape=='h')(right,forward)=(forward,right);
                switch(shape)
                {
                    case 'a':Block();break;
                    case 'g':case 'h':Roof();break;
                    case 'w':case 'v':Ramp(shape=='w'?-1:1);break;
                    case 'r':case 'o':case 'q':Hoop();break;
                    case 'c':case 'x':case 'z':case 't':case 'u':case 'p':case 's':Round(shape);break;
                    default:throw new FormatException("Unknown shape "+token);
                }
            }

            void Block()
            {
                int a=Vertex(-1,-1,-1,.62f),b=Vertex(1,-1,-1,.54f),c=Vertex(1,-1,1,.66f),d=Vertex(-1,-1,1,.74f);
                int e=Vertex(-1,1,-1,.96f),f=Vertex(1,1,-1,.82f),g=Vertex(1,1,1,.91f),h=Vertex(-1,1,1,1);
                Quad(a,b,c,d);Quad(e,h,g,f);
                Quad(a,e,f,b);Quad(b,f,g,c);Quad(c,g,h,d);Quad(d,h,e,a);
            }

            void Roof()
            {
                int a=Vertex(-1,-1,-1,.8f),b=Vertex(1,-1,-1,.62f),c=Vertex(1,-1,1,.72f),d=Vertex(-1,-1,1,.9f);
                int e=Vertex(0,1,-1,.95f),f=Vertex(0,1,1,1);
                Tri(a,e,b);Tri(c,f,d);Quad(a,d,f,e);Quad(b,e,f,c);Quad(a,b,c,d);
            }

            void Ramp(int high)
            {
                int a=Vertex(-1,-1,-high,.86f),b=Vertex(1,-1,-high,.75f),c=Vertex(1,-1,high,.57f),d=Vertex(-1,-1,high,.7f);
                int e=Vertex(-1,1,high,1),f=Vertex(1,1,high,.87f);
                Quad(a,e,f,b);Tri(a,d,e);Tri(b,f,c);Quad(c,f,e,d);Quad(a,b,c,d);
            }

            int Ring(float level,float radius,float brightness)
            {
                int start=points.Count;
                foreach(var v in circle)
                    Vertex(v.x*radius,level,v.y*radius,brightness*(.87f-.09f*v.x+.08f*v.y));
                return start;
            }
            void Join(int a,int b)
            {
                for(int i=0;i<Sides;i++)
                {
                    int j=(i+1)%Sides;
                    Quad(a+i,a+j,b+j,b+i);
                }
            }
            void Cap(int ring,int tip)
            {
                for(int i=0;i<Sides;i++)Tri(ring+i,ring+(i+1)%Sides,tip);
            }
            void Round(char shape)
            {
                if(shape=='s')
                {
                    int low=Ring(-.68f,.73f,.72f),mid=Ring(0,1,.92f),high=Ring(.68f,.73f,1);
                    Join(low,mid);Join(mid,high);
                    Cap(low,Vertex(0,-1,0,.56f));Cap(high,Vertex(0,1,0,1));
                    return;
                }
                int bottom=Ring(-1,shape=='u'?.5f:1,.77f);
                Cap(bottom,Vertex(0,-1,0,.6f));
                if(shape=='p'){Cap(bottom,Vertex(0,1,0,1));return;}
                int top=Ring(1,shape=='t'?.5f:1,1);
                Join(bottom,top);Cap(top,Vertex(0,1,0,1));
            }
            void Hoop()
            {
                int a=Ring(-1,1,.7f),b=Ring(1,1,1),c=Ring(1,.67f,.87f),d=Ring(-1,.67f,.61f);
                Join(a,b);Join(b,c);Join(c,d);Join(d,a);
            }
        }
    }
}
