#ifndef COUNTY_FOREST_WIND
#define COUNTY_FOREST_WIND

float4 _CountyLandOrigin;
float4 _CountyWindEye;
float _CountyWindTime;

// In both leaf atlases each quarter-row runs from a shoot's attachment
// to its tip, with a 1.8% inset. Split palm and willow cards share this UV.
float ForestWindTip(float v)
{
    return v>.5?saturate((frac(v*4)-.018)/.964):0;
}

// Positions and the returned displacement use render-relative world metres.
// Use the viewing eye for both passes, even when drawing from the sun.
float3 ForestWindOffset(float3 world,float3 root,float tip)
{
    float3 eye=root-_CountyWindEye.xyz;
    float d2=dot(eye,eye);
    float3 motion=0;
    UNITY_BRANCH if(d2<360*360&&_CountyWindEye.w>0)
    {
        // Whole cycles per 256 m keep the breeze continuous across origin shifts.
        // Frequencies are whole cycles per 100 s so the clock can wrap as well.
        const float tau=6.2831853;
        float2 p=(root.xz+_CountyLandOrigin.zw)/256;
        float t=_CountyWindTime*.01;
        float phase=dot(p,float2(23,-31));
        float front=dot(p,float2(-2,1));
        float roll=sin(tau*(t*3-dot(p,float2(-1,2))));
        float gust=smoothstep(.44,1,sin(tau*(t*7-front+.075*roll)))*(.8+.2*roll);
        float swing=sin(tau*(t*29+phase-.09*roll));
        float crosswind=sin(tau*(t*43-2*phase));
        const float2 wind=float2(-.894427,.447214);
        const float2 across=float2(.447214,.894427);

        // Bend continuously through the stem. Branches inherit its full motion.
        float3 limb=world-root;
        float h=max(0,limb.y-.15);
        float bend=min(h,22)*smoothstep(0,5,h);
        float2 sway=wind*(.002+.006*swing+.014*gust)+across*(.003*crosswind+.002*roll);
        float3 delta=float3(sway.x,0,sway.y)*bend;

        // The smaller ripples travel out to flexible limbs. Only card tips
        // flutter independently. Coincident vertices always get the same phase.
        float detail=1-smoothstep(85*85,180*180,d2);
        UNITY_BRANCH if(detail>0)
        {
            float ripple=sin(tau*(t*77+phase)+dot(limb,float3(.65,.45,-.32)));
            float reach=saturate(dot(limb.xz,limb.xz)*.35);
            float flutter=sin(tau*(t*189-phase)+dot(limb,float3(1.8,.7,-.95)));
            float flex=detail*saturate(h*.75)*(1+.65*gust);
            delta+=flex*(ripple*reach*float3(-.026,.013,.012)+
                         flutter*tip*float3(-.010,.018,-.008));
        }
        motion=delta*(1-smoothstep(160*160,360*360,d2));
    }
    return motion;
}

#endif
