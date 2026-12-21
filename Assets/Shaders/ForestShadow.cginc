#ifndef COUNTY_FOREST_SHADOW
#define COUNTY_FOREST_SHADOW

// The terrain and foliage share a fixed sun. Shear the ground plane along
// the sun's rays so every point on a ray maps to the same pair of texels.
// XZ is render-relative, while terrain height is absolute.
static const float3 CountySun=float3(-.55,.79,.32);
float4 _ForestWindow; // snapped lower corner xz, inverse span, reference altitude
float4 _ForestFilter; // strength, texel size, depth bias in metres, reserved
float3 ForestShadowPoint(float3 world,float bias)
{
    float2 uv=(world.xz-world.y*(CountySun.xz/CountySun.y)-_ForestWindow.xy)*_ForestWindow.z;
    float height=(world.y+bias-_ForestWindow.w)*(1.0/768);
    #if defined(UNITY_REVERSED_Z)
        return float3(uv,.5+height);
    #else
        return float3(uv,.5-height);
    #endif
}

#if !defined(COUNTY_TREE_CASTER)
UNITY_DECLARE_SHADOWMAP(_ForestDepth);

// Fade the footprint before the edge of the sun view. Never sample the
// map in regional views, diagnostics, or on machines without depth compare.
half ForestShade(float3 world,float bias)
{
    half shade=0;
    UNITY_BRANCH if(_ForestFilter.x>0)
    {
        float3 p=ForestShadowPoint(world,bias*_ForestFilter.z);
        float2 r=p.xy-.5;
        float weight=_ForestFilter.x*(1-smoothstep(.080,.22,dot(r,r)));
        UNITY_BRANCH if(weight>0&&p.z<1&&p.z>0)
        {
            float2 d=float2(.78,.32)*_ForestFilter.y;
            float2 t=float2(-d.y,d.x);
            half light=UNITY_SAMPLE_SHADOW(_ForestDepth,float3(p.xy+d,p.z))
                      +UNITY_SAMPLE_SHADOW(_ForestDepth,float3(p.xy-d,p.z))
                      +UNITY_SAMPLE_SHADOW(_ForestDepth,float3(p.xy+t,p.z))
                      +UNITY_SAMPLE_SHADOW(_ForestDepth,float3(p.xy-t,p.z));
            shade=weight*(1-.25*light);
        }
    }
    return shade;
}

half3 ForestGroundLight(float3 world)
{
    return 1-half3(.43,.385,.30)*ForestShade(world,1);
}
#endif
#endif
