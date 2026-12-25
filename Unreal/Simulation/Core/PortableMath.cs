// Source compatibility only. No Unity binaries are linked into the Unreal build.
// Keep the game's X/Z map arithmetic in metres. Its horizontal vectors use x/y.
using System;
using System.Runtime.CompilerServices;

namespace UnityEngine
{
    public static class Mathf
    {
        public const float PI = MathF.PI;
        public const float Deg2Rad = PI / 180f;
        public const float Rad2Deg = 180f / PI;
        public static float Abs(float x) => Math.Abs(x);
        public static int Abs(int x) => Math.Abs(x);
        public static float Atan2(float y,float x) => (float)Math.Atan2(y,x);
        public static float Ceil(float x) => MathF.Ceiling(x);
        public static int CeilToInt(float x) => (int)MathF.Ceiling(x);
        public static float Clamp(float x,float a,float b) => x < a ? a : x > b ? b : x;
        public static int Clamp(int x,int a,int b) => x < a ? a : x > b ? b : x;
        public static float Clamp01(float x) => Clamp(x,0f,1f);
        public static float Cos(float x) => (float)Math.Cos(x);
        public static float Exp(float x) => (float)Math.Exp(x);
        public static float Floor(float x) => MathF.Floor(x);
        public static int FloorToInt(float x) => (int)MathF.Floor(x);
        public static float InverseLerp(float a,float b,float x) => a == b ? 0f : Clamp01((x-a)/(b-a));
        public static float Lerp(float a,float b,float t) => LerpUnclamped(a,b,Clamp01(t));
        public static float LerpUnclamped(float a,float b,float t) => a+(b-a)*t;
        public static float Max(float a,float b) => Math.Max(a,b);
        public static int Max(int a,int b) => Math.Max(a,b);
        public static float Min(float a,float b) => Math.Min(a,b);
        public static int Min(int a,int b) => Math.Min(a,b);
        public static float Pow(float x,float y) => (float)Math.Pow(x,y);
        public static float Repeat(float t,float length) => Clamp(t-Floor(t/length)*length,0f,length);
        public static float Round(float x) => MathF.Round(x);
        public static int RoundToInt(float x) => (int)MathF.Round(x);
        public static float Sign(float x) => x >= 0 ? 1 : -1;
        public static float Sin(float x) => (float)Math.Sin(x);
        public static float Sqrt(float x) => MathF.Sqrt(x);
        public static float SmoothStep(float start,float end,float t)
        {
            t=Clamp01(t);
            t=t*t*(3f-2f*t);
            return start*(1f-t)+end*t;
        }

        // Legacy Cedar Coast only. Use a stable gradient field. PCW recipe worlds
        // implement their own seeded noise in the original generation sources.
        static float Fade(float t) => t*t*t*(t*(t*6f-15f)+10f);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float Gradient(int i,int j,float x,float y)
        {
            uint h=unchecked((uint)i*0x9e3779b1u + (uint)j*0x85ebca77u);
            h=unchecked((h ^ (h>>16))*0x7feb352du);
            h^=h>>15;
            if((h&1)!=0)x=-x;
            if((h&2)!=0)y=-y;
            return (h & 4) != 0 ? x+y : (h & 8) != 0 ? x : y;
        }
        public static float PerlinNoise(float x,float y)
        {
            int i=FloorToInt(x),j=FloorToInt(y);
            x-=i; y-=j;
            float u=Fade(x),v=Fade(y);
            float a=LerpUnclamped(Gradient(i,j,x,y),Gradient(i+1,j,x-1f,y),u);
            float b=LerpUnclamped(Gradient(i,j+1,x,y-1f),Gradient(i+1,j+1,x-1f,y-1f),u);
            return 0.5f+0.5f*LerpUnclamped(a,b,v);
        }
    }

    public struct Vector2
    {
        public float x,y;
        public Vector2(float x,float y){this.x=x;this.y=y;}
        public static Vector2 right => new(1f,0f);
        public static Vector2 up => new(0f,1f);
        public readonly float sqrMagnitude => x*x+y*y;
        public readonly float magnitude => MathF.Sqrt(sqrMagnitude);
        public readonly Vector2 normalized => magnitude > 1e-5f ? this/magnitude : default;
        public void Normalize() => this=normalized;
        public static float Dot(Vector2 a,Vector2 b) => a.x*b.x+a.y*b.y;
        public static Vector2 Lerp(Vector2 a,Vector2 b,float t) => a+(b-a)*Mathf.Clamp01(t);
        public static float Angle(Vector2 a,Vector2 b)
        {
            float scale=MathF.Sqrt(a.sqrMagnitude*b.sqrMagnitude);
            return scale<1e-15f ? 0f : (float)Math.Acos(Mathf.Clamp(Dot(a,b)/scale,-1,1))*Mathf.Rad2Deg;
        }
        public static Vector2 operator +(Vector2 a,Vector2 b) => new(a.x+b.x,a.y+b.y);
        public static Vector2 operator -(Vector2 a,Vector2 b) => new(a.x-b.x,a.y-b.y);
        public static Vector2 operator -(Vector2 a) => new(-a.x,-a.y);
        public static Vector2 operator *(Vector2 a,float f) => new(a.x*f,a.y*f);
        public static Vector2 operator *(float f,Vector2 a) => a*f;
        public static Vector2 operator /(Vector2 a,float f) => new(a.x/f,a.y/f);
    }

    public struct Vector3
    {
        public float x,y,z;
        public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}
        public static Vector3 right => new(1f,0f,0f);
        public static Vector3 up => new(0f,1f,0f);
        public static Vector3 forward => new(0f,0f,1f);
        public static Vector3 one => new(1f,1f,1f);
        public static Vector3 Min(Vector3 a,Vector3 b) => new(MathF.Min(a.x,b.x),MathF.Min(a.y,b.y),MathF.Min(a.z,b.z));
        public static Vector3 Max(Vector3 a,Vector3 b) => new(MathF.Max(a.x,b.x),MathF.Max(a.y,b.y),MathF.Max(a.z,b.z));
        public static bool operator ==(Vector3 a,Vector3 b) => (a-b).sqrMagnitude<1e-10f;
        public static bool operator !=(Vector3 a,Vector3 b) => !(a==b);
        public readonly override bool Equals(object other) => other is Vector3 v && x.Equals(v.x) && y.Equals(v.y) && z.Equals(v.z);
        public readonly override int GetHashCode() => HashCode.Combine(x,y,z);
        public readonly float sqrMagnitude => x*x+y*y+z*z;
        public readonly float magnitude => MathF.Sqrt(sqrMagnitude);
        public readonly Vector3 normalized => magnitude > 1e-5f ? this/magnitude : default;
        public static Vector3 Scale(Vector3 a,Vector3 b) => new(a.x*b.x,a.y*b.y,a.z*b.z);
        public static Vector3 Cross(Vector3 a,Vector3 b) => new(a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x);
        public static Vector3 operator +(Vector3 a,Vector3 b) => new(a.x+b.x,a.y+b.y,a.z+b.z);
        public static Vector3 operator -(Vector3 a,Vector3 b) => new(a.x-b.x,a.y-b.y,a.z-b.z);
        public static Vector3 operator *(Vector3 a,float f) => new(a.x*f,a.y*f,a.z*f);
        public static Vector3 operator *(float f,Vector3 a) => a*f;
        public static Vector3 operator /(Vector3 a,float f) => new(a.x/f,a.y/f,a.z/f);
    }

    public struct Vector4
    {
        public float x,y,z,w;
        public Vector4(float x,float y,float z,float w){this.x=x;this.y=y;this.z=z;this.w=w;}
    }

    // ForestPatch retains an optional surface reference. The Unreal renderer
    // consumes plant data separately, without a managed graphics context.
    public sealed class Mesh
    {
        public Vector3[] vertices;
        public int[] triangles;
    }

    public readonly struct Quaternion
    {
        readonly System.Numerics.Quaternion rotation;
        Quaternion(System.Numerics.Quaternion rotation) => this.rotation=rotation;
        public static Quaternion Euler(float x,float y,float z) => new(System.Numerics.Quaternion.CreateFromYawPitchRoll(
            y*Mathf.Deg2Rad,x*Mathf.Deg2Rad,z*Mathf.Deg2Rad));
        public static Vector3 operator *(Quaternion q,Vector3 v)
        {
            var r=System.Numerics.Vector3.Transform(new(v.x,v.y,v.z),q.rotation);
            return new(r.X,r.Y,r.Z);
        }
    }

    public struct Color32
    {
        public byte r,g,b,a;
        public Color32(byte r,byte g,byte b,byte a){this.r=r;this.g=g;this.b=b;this.a=a;}
        public static implicit operator Color(Color32 color) => new(color.r/255f,color.g/255f,color.b/255f,color.a/255f);
    }
    public struct Color
    {
        public float r,g,b,a;
        public Color(float r,float g,float b,float a=1f){this.r=r;this.g=g;this.b=b;this.a=a;}
        public static Color operator *(Color c,float scale) => new(c.r*scale,c.g*scale,c.b*scale,c.a*scale);
    }
}
