#ifndef COUNTY_SURFACE_SAMPLING
#define COUNTY_SURFACE_SAMPLING

// Project a pixel onto the horizontal material plane. Mesh slope and tile density
// must not select different texture mips on either side of an LOD boundary.
void CountySurfaceFootprint(float3 world, out float2 dx, out float2 dz)
{
    float3 right=UNITY_MATRIX_V[0].xyz;
    float3 up=UNITY_MATRIX_V[1].xyz;
    float3 forward=-UNITY_MATRIX_V[2].xyz;
    float3 ray=world-_WorldSpaceCameraPos;
    float viewDepth=max(.01,dot(ray,forward));
    float3 perspective=ray/viewDepth;
    float3 direction=lerp(perspective,forward,unity_OrthoParams.w);
    float vertical=(direction.y<0?-1:1)*max(abs(direction.y),.12);
    float depth=lerp(viewDepth,1,unity_OrthoParams.w);
    float2 size=2*depth/(abs(float2(UNITY_MATRIX_P._m00,UNITY_MATRIX_P._m11))*_ScreenParams.xy);
    dx=(right.xz-direction.xz*(right.y/vertical))*size.x;
    dz=(up.xz-direction.xz*(up.y/vertical))*size.y;
}

float2 CountyRotate(float2 value,float2 axis)
{
    return float2(dot(value,axis),dot(value,float2(-axis.y,axis.x)));
}

float4 CountySurfaceTexture(sampler2D textureMap,float2 positionXZ,float2 dx,float2 dz,float period)
{
    return tex2Dgrad(textureMap,positionXZ/period,dx/period,dz/period);
}

// Same cubic B-spline as WorldShorelines.Signed. Pair the weights on each
// side to evaluate a 4x4 neighbourhood with four bilinear texture reads.
float CountyShore(sampler2D field,float2 positionXZ)
{
    const float n=8192;
    float2 pixel=positionXZ*(n/1609344.0)-.5;
    float2 t=frac(pixel),u=1-t;
    float2 a=u*u*u/6,d=t*t*t/6;
    float2 b=(4-6*t*t+3*t*t*t)/6;
    float2 left=a+b,right=1-left;
    float2 centre=floor(pixel)+.5;
    float2 lo=(centre-a/left)/n,hi=(centre+1+d/right)/n;
    float low=lerp(tex2Dlod(field,float4(lo,0,0)).r,tex2Dlod(field,float4(hi.x,lo.y,0,0)).r,right.x);
    float high=lerp(tex2Dlod(field,float4(lo.x,hi.y,0,0)).r,tex2Dlod(field,float4(hi,0,0)).r,right.x);
    return lerp(low,high,right.y)*255-128;
}

#endif
