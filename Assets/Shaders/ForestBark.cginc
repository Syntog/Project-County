#ifndef COUNTY_FOREST_BARK
#define COUNTY_FOREST_BARK

sampler2D _ForestBarkNormal;

// The two close cutout atlases put wood in tile 4 of a 4 x 4 grid.
// Evaluate derivatives before the branch to keep mip selection stable.
half3 ForestBarkNormal(half3 normal,float2 atlasUV,float3 world)
{
    float2 uv=atlasUV*4-float2(0,1);
    float2 dx=ddx(uv),dy=ddy(uv);
    float3 px=ddx(world),py=ddy(world);
    float3 ray=world-_WorldSpaceCameraPos;
    float distance2=dot(ray,ray);
    UNITY_BRANCH
    if(uv.x<1&&uv.y>0&&uv.y<1&&distance2<10000&&abs(normal.y)<.85)
    {
        // No tangent streams on these meshes. Solve the local UV frame
        // per face, preserving mirrored UVs and nonuniform tree scales.
        float3 u=px*dy.y-py*dx.y;
        float3 v=py*dx.x-px*dy.x;
        u-=normal*dot(u,normal);
        v-=normal*dot(v,normal);
        float2 inv=rsqrt(max(float2(dot(u,u),dot(v,v)),1e-18));
        float orientation=sign(dx.x*dy.y-dx.y*dy.x);
        half2 slope=UnpackNormal(tex2Dgrad(_ForestBarkNormal,uv,dx,dy)).xy;
        float fade=(1-smoothstep(1600,10000,distance2))*(1-smoothstep(.55,.85,abs(normal.y)));
        float2 relief=slope*inv*(orientation*fade);
        normal=normalize(normal+u*relief.x+v*relief.y);
    }
    return normal;
}

#endif
