#ifndef COUNTY_GROUND_COVER
#define COUNTY_GROUND_COVER

// The horizontal coordinates wrap every 256 m at a render-origin shift.
// Only use integer divisions of that period for close surface detail.
float3 CountyGround(float3 base,float3 normal,float4 mask,float3 work,float wood,
                    float3 local,float3 broad,float4 grass,float4 fleck,
                    float footprint,float distanceToView,float meadow,float detail)
{
    float slope=length(normal.xz);
    float side=saturate(dot(normal.xz,float2(-.86,.51))*1.3+.5);
    float slopeBreak=smoothstep(.26,.70,slope);
    float variation=(broad.g-.5)*.52+(grass.g-.5)*.29+(grass.b-.5)*.14;
    float damp=smoothstep(.09,.86,mask.x+variation*.5);
    float dry=smoothstep(.18,.86,mask.y+variation*.79);
    float nearWeight=(1-smoothstep(.18,1.1,footprint))*(1-smoothstep(550,2100,distanceToView));
    float sharp=nearWeight*(1-smoothstep(.045,.28,footprint))*detail;
    float grit=(grass.a-.5)*nearWeight+(fleck.a-.5)*sharp;
    float broken=(grass.g-.5)*.33+variation+(fleck.b-.5)*.22;
    float loose=smoothstep(.06,.87,mask.z+variation*.6);
    float pad=smoothstep(.03,.64,work.z);
    float earth=smoothstep(.04,.89,work.x);
    float wear=saturate(max(pad,max(earth,work.y)));
    float snow=smoothstep(5400,10100,local.y)*smoothstep(.6,.91,normal.y);

    // Change the broad turf first. The driest shoulders carry open sandy
    // spots, while shallow drainage lines hold darker, cooler greens.
    float3 turf=base*lerp(float3(1,1,1),float3(.61,.91,.88),damp);
    float3 straw=float3(.66,.59,.327)*(1+variation*.64+(grass.r-.5)*.29);
    turf=lerp(turf,straw,dry*.74);
    float3 soil=lerp(float3(.59,.459,.31),float3(.235,.196,.144),damp);
    soil*=1+broken*.56+grit*.58;
    float patch=smoothstep(.31,.61,broken+dry*.37+side*.09-damp*.22);
    turf=lerp(turf,soil,patch*.81);
    float litter=smoothstep(.33,.84,wood+variation)*nearWeight;
    float leaves=smoothstep(.035,.26,grit+broken*.28);
    turf=lerp(turf,float3(.49,.345,.175)*(1+broken*.45+grit),litter*(.19+.77*leaves));
    // Scale the small grass markings down smoothly as a pixel covers a tuft.
    turf*=1+(.40*grit+.19*(fleck.r-.5)*sharp)*(1-patch);
    float3 surface=lerp(base,turf,meadow);

    // Bedding follows elevation across the outcrop. The shallow oblique dip
    // has an integer phase change when either horizontal coordinate wraps.
    float rock=smoothstep(.19,.63,slope+variation*.25);
    float band=local.y+dot(local.xz,float2(.125,-.0625))+(broad.b-.5)*1.6+(grass.r-.5)*.26;
    float crest=abs(frac(band*.5)-.5);
    float strata=(smoothstep(.015,.11,crest)-.8)*(1-smoothstep(.2,1.28,footprint));
    float seams=1-smoothstep(.012,.052,abs(grass.g-.46+variation*.2));
    float3 stone=lerp(float3(.35,.336,.31),float3(.64,.596,.513),saturate(.45+variation*1.4));
    stone*=1+strata*.42+grit*.47+broken*.34-.22*seams*nearWeight;
    surface=lerp(surface,stone,rock*(1-snow)*(.59+.24*nearWeight));
    float3 scree=lerp(stone,float3(.54,.48,.385),.43)*(1+grit*.96+broken*.39);
    surface=lerp(surface,scree,loose*(1-slopeBreak*.78)*(1-snow));

    // Take only the dry-side bed. The signed shore and the simulation
    // decide the actual water boundary later in CountyLand.
    float fan=smoothstep(.06,.86,mask.w+variation*.4);
    float3 alluvium=lerp(float3(.78,.695,.528),float3(.48,.419,.312),damp*.62+slopeBreak*.32);
    surface=lerp(surface,alluvium*(1+broken*.49+grit*.86),fan*(1-wear));
    float3 cut=lerp(float3(.54,.417,.28),stone,slopeBreak);
    cut*=1+broken*.32+grit*.44;
    float3 gravel=float3(.59,.55,.46)*(1+grit*.97+broken*.42);
    surface=lerp(surface,cut,earth*.89);
    surface=lerp(surface,gravel,smoothstep(.03,.93,work.y+work.y*(1-work.y)*broken));
    return lerp(surface,float3(.49,.443,.344)*(1+broken*.095),pad);
}

#endif
