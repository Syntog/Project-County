#ifndef COUNTY_SURVEY_ACTIVITY
#define COUNTY_SURVEY_ACTIVITY

sampler2D _ActivityPages, _ActivityAtlas;
// World resolution, inverse page table side, inverse atlas columns and rows.
float4 _ActivityLayout;

inline float2 ActivityPage(float2 address,float level)
{
    float2 pageUV=(floor(address)+.5)*_ActivityLayout.y;
    float2 slot=floor(tex2Dlod(_ActivityPages,float4(pageUV,0,0)).rg*255+.5);
    float2 atlasUV=(slot+frac(address))*_ActivityLayout.zw;
    return tex2Dlod(_ActivityAtlas,float4(atlasUV,0,level)).rg;
}

// Each 32 x 32 page has its own mip chain through 1 x 1. Hardware filtering
// is safe within one page. Across a seam, resolve the four world neighbours
// individually, including the empty slot for a missing page.
inline float2 ActivityLevel(float2 cell,float level)
{
    float scale=exp2(-level);
    float side=32*scale;
    float last=_ActivityLayout.x*scale-.5;
    float2 center=clamp(cell*scale,.5,last);
    float2 lo=floor(center-.5)+.5;
    float2 hi=min(lo+1,last);
    float2 value=0;
    UNITY_BRANCH
    if(all(floor(lo/side)==floor(hi/side)))
        value=ActivityPage(center/side,level);
    else
    {
        float2 t=center-lo;
        float2 a=lerp(ActivityPage(lo/side,level),ActivityPage(float2(hi.x,lo.y)/side,level),t.x);
        float2 b=lerp(ActivityPage(float2(lo.x,hi.y)/side,level),ActivityPage(hi/side,level),t.x);
        value=lerp(a,b,t.y);
    }
    return value;
}

inline float2 SurveyActivity(float2 p,float footprint)
{
    float2 value=0;
    UNITY_BRANCH
    if(_ActivityLayout.x>0)
    {
        float density=_ActivityLayout.x/_MapExtent;
        float2 cell=p*density;
        float level=log2(clamp(footprint*density,1,min(32,_ActivityLayout.x)));
        value=ActivityLevel(cell,floor(level));
        UNITY_BRANCH
        if(frac(level)>0)
            value=lerp(value,ActivityLevel(cell,ceil(level)),frac(level));
    }
    return value;
}

#endif
