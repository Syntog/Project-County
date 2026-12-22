#ifndef COUNTY_SURFACE_SAMPLING
#define COUNTY_SURFACE_SAMPLING

float _MapExtent;
float _CountyShelfScale;

// Divide out wet area after filtering, so a narrow channel does not
// become a pale line as the overview switches to lower mip levels.
float3 CountyShelfColor(float4 survey)
{
    float basin=saturate(survey.a/max(.004,survey.r));
    float3 water=lerp(float3(.094,.345,.355),float3(.065,.263,.321),smoothstep(0,.46,basin));
    return lerp(water,float3(.040,.178,.273),smoothstep(.40,.98,basin));
}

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
    float2 pixel=positionXZ*(n/_MapExtent)-.5;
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

// Fine streams are narrower than a sample of the world shoreline texture.
// Offsets delimit a compact list of tapered segments for each atlas cell,
// with a halo for filtering. Layout = side, pairs per row, 1/rows, m/code.
sampler2D _CountyStreamGrid,_CountyStreamSegments;
float4 _CountyStreamLayout;

// Return bank distance (positive inside), radius and water level in metres.
float3 CountyStream(float2 positionXZ)
{
    float n=_CountyStreamLayout.x;
    float2 cell=clamp(floor(positionXZ*(n/_MapExtent)),0,n-1);
    float2 next=cell+float2(1,0);
    if(next.x>=n)next=float2(0,cell.y+1);
    float2 scale=1/float2(n,n+1);
    float first=tex2Dlod(_CountyStreamGrid,float4((cell+.5)*scale,0,0)).r;
    float end=tex2Dlod(_CountyStreamGrid,float4((next+.5)*scale,0,0)).r;
    float3 best=float3(-170,0,0);
    float pairs=_CountyStreamLayout.y;
    [loop] for(int i=(int)first;i<(int)end;i++)
    {
        float row=floor(i/pairs);
        float2 uv=float2((i-row*pairs+.25)/pairs,(row+.5)*_CountyStreamLayout.z);
        float4 a=tex2Dlod(_CountyStreamSegments,float4(uv,0,0));
        float4 b=tex2Dlod(_CountyStreamSegments,float4(uv+float2(.5/pairs,0),0,0));
        float2 span=b.xy-a.xy,offset=positionXZ-a.xy;
        float t=saturate(dot(offset,span)/max(.0001,dot(span,span)));
        float2 section=lerp(a.zw,b.zw,t);
        float margin=section.x-length(offset-t*span);
        if(margin>best.x)best=float3(margin,section);
    }
    return best;
}

// Integrate both sides of a narrow channel. At map distances give creeks
// a fractional pixel of contrast and let their tapered ends fade to zero.
float CountyStreamCoverage(float2 bank,float pixel)
{
    float aa=clamp(pixel*.62,.15,92);
    float extra=max(0,aa*.75-bank.y)*smoothstep(0,14,bank.y)*smoothstep(2,55,pixel);
    float nearBank=smoothstep(-aa,aa,bank.x+extra);
    float farBank=smoothstep(-aa,aa,bank.x-2*bank.y-extra);
    return (nearBank-farBank)*(1-smoothstep(150,260,pixel));
}

#endif
