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

#endif
