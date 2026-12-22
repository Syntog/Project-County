Shader "County/Water"
{
    Properties
    {
        _DynamicWater("Streamed surface", Float) = 0
        [HideInInspector] _MapExtent("Map width (metres)", Float) = 804672
        _SmoothShores("Use signed shorelines", Float) = 0
        _ShoreDistance("Shore distance", 2D) = "black" {}
        [HideInInspector] _CountyStreamGrid("Stream offsets", 2D) = "black" {}
        [HideInInspector] _CountyStreamSegments("Stream endpoints", 2D) = "black" {}
        [HideInInspector] _CountyStreamLayout("Stream data layout", Vector) = (0,0,0,0)
        [Enum(UnityEngine.Rendering.CompareFunction)] _DepthTest("Depth test", Float) = 4
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+5" "DisableBatching"="True" }
        Pass
        {
            Offset -1, -1
            ZTest [_DepthTest]
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "../Shaders/SurfaceSampling.cginc"

            float _DynamicWater, _CountyWaterMaskEnabled, _CountyWakeEnabled, _CountyDiagnosticMode;
            float2 _CountyWaterOverlay;
            float _CountySimulationTime, _CountyWaterPresentationTime;
            sampler2D _CountyWaterMask, _CountyWaterAtlas, _CountyWaterWaves;
            sampler2D _ShoreDistance, _CountyShelf;
            float _SmoothShores;
            float4 _CountyWaterMaskArea, _CountyWaterOrigin, _CountyVessel;
            static const float TileCells=32;
            static const float AtlasPitch=34;
            static const float AtlasSize=1088;

            struct Input { float4 vertex:POSITION; float4 sample:COLOR; };
            struct Varying { float4 position:SV_POSITION; float3 world:TEXCOORD0; float4 sample:TEXCOORD1; };

            float2 WaterCell(float2 world)
            {
                return (world-_CountyWaterMaskArea.xy)*(_CountyWaterMaskArea.z*128*TileCells);
            }

            float2 OwnerTile()
            {
                float2 corner=mul(unity_ObjectToWorld,float4(0,0,0,1)).xz;
                return floor(WaterCell(corner)/TileCells+.5);
            }

            float2 Page(float2 tile)
            {
                if(any(tile<0)||any(tile>=128))return float2(0,0);
                return tex2Dlod(_CountyWaterMask,float4((tile+.5)/128,0,0)).rg;
            }

            float2 FieldSample(float2 sample,float2 tile,float2 page)
            {
                float slot=page.x-1;
                float2 atlasTile=float2(fmod(slot,32),floor(slot/32));
                float2 uv=(atlasTile*AtlasPitch+clamp(sample-tile*TileCells,-1,32)+1.5)/AtlasSize;
                float4 data=tex2Dlod(_CountyWaterAtlas,float4(uv,0,0));
                float t=saturate((_CountyWaterPresentationTime-page.y)/.08);
                return lerp(data.rb,data.ga,t);
            }

            float2 SharedSample(float2 sample,float2 owner,float2 homePage)
            {
                float2 other=floor(sample/TileCells);
                float2 page=Page(other);
                bool ready=page.x>0;
                return FieldSample(sample,ready?other:owner,ready?page:homePage);
            }

            float2 Surface(float2 cell,float2 owner)
            {
                float2 home=Page(owner);
                if(home.x<=0)return float2(0,0);
                float2 sample=cell-.5;
                float2 index=floor(sample);
                float2 tile=floor(index/TileCells);
                float2 local=index-tile*TileCells;
                float2 page=Page(tile);
                if(page.x>0&&all(local<TileCells-1))return FieldSample(sample,tile,page);
                float2 t=frac(sample);
                float2 a=SharedSample(index,owner,home), b=SharedSample(index+float2(1,0),owner,home);
                float2 c=SharedSample(index+float2(0,1),owner,home), d=SharedSample(index+1,owner,home);
                return lerp(lerp(a,b,t.x),lerp(c,d,t.x),t.y);
            }

            float2 Wake(float2 position)
            {
                if(_CountyWakeEnabled<.5)return float2(0,0);
                float2 relative=position-_CountyVessel.xy;
                float behind=-dot(relative,_CountyVessel.zw);
                float side=abs(dot(relative,float2(-_CountyVessel.w,_CountyVessel.z)));
                if(behind<0 || behind>280 || side>114)return float2(0,0);
                float travel=saturate(behind/12)*saturate(1-behind/265);
                float fork=exp(-abs(side-behind*.34)*.26);
                float wash=exp(-side/(4+behind*.046));
                return float2(travel*fork,travel*wash);
            }

            float BreakerFoam(float depth,float t,float swell,float froth,float depthPerPixel)
            {
                // Crests travel toward decreasing depth, then leave patches of receding froth.
                float wash=depth*23+t*1.92+swell*5;
                float ridge=saturate(.5+.5*cos(wash));
                float crest=smoothstep(.74,.98,ridge);
                float wake=smoothstep(.5,.92,.5+.5*cos(wash-1.32))*.45;
                float lace=smoothstep(.30,.66,froth);
                float splash=max(crest*(.58+.42*lace),wake*lace);
                splash*=1-smoothstep(.5,2.7,depthPerPixel*23);
                float residue=lace*.33*smoothstep(.27,.58,swell);
                return saturate(splash+residue)*(1-smoothstep(.14,.67,depth));
            }

            Varying vert(Input input)
            {
                Varying output;
                float4 position=mul(unity_ObjectToWorld,input.vertex);
                if(_DynamicWater>.5)
                {
                    float2 cell=WaterCell(position.xz);
                    float2 owner=OwnerTile();
                    float2 field=Surface(cell,owner);
                    if(field.y<.0001)
                    {
                        field=Surface(cell+float2(1,0),owner)+Surface(cell-float2(1,0),owner)+
                            Surface(cell+float2(0,1),owner)+Surface(cell-float2(0,1),owner);
                        if(field.y<.0001)
                            field=Surface(cell+float2(1,1),owner)+Surface(cell+float2(-1,1),owner)+
                                Surface(cell+float2(1,-1),owner)+Surface(cell-float2(1,1),owner);
                    }
                    position.y=field.y>.0001?field.x/field.y:.22;
                }
                output.world=position.xyz;
                output.position=mul(UNITY_MATRIX_VP,position);
                output.sample=input.sample;
                return output;
            }

            fixed4 frag(Varying input):SV_Target
            {
                float depth;
                float distanceToView=length(_WorldSpaceCameraPos-input.world);
                float2 p=input.world.xz+_CountyWaterOrigin.xy;
                float shoreDistance=0;
                if(_DynamicWater>.5)
                {
                    float2 cell=WaterCell(input.world.xz);
                    float2 owner=OwnerTile();
                    float2 tile=floor(cell/TileCells);
                    if(any(tile!=owner))
                    {
                        if(Page(tile).x>0)discard;
                        // Leave original ocean and lake coverage to the background sheet.
                        float2 ghost=FieldSample(floor(cell),owner,Page(owner));
                        clip(.025-ghost.y);
                    }
                    // The terrain depth test handles the actual intersection. Comparing
                    // the mesh height to a second interpolator would cut holes on slopes.
                    depth=Surface(cell,owner).y;
                    clip(depth-.012);
                }
                else
                {
                    if(_CountyWaterMaskEnabled>.5)clip(.5-Page(floor(WaterCell(input.world.xz)/TileCells)).x);
                    if(_SmoothShores>.5)
                    {
                        // The depth buffer intersects the bed. Use the same
                        // bank as CountyLand even between coarse mesh vertices.
                        clip(12000-distanceToView);
                        shoreDistance=CountyShore(_ShoreDistance,p);
                        if(_CountyStreamLayout.x>0&&shoreDistance<8)
                            shoreDistance=max(shoreDistance,CountyStream(p).x/_CountyStreamLayout.w);
                        clip(shoreDistance);
                    }
                    else clip(min(input.sample.g,input.sample.b));
                    depth=1-exp(-max(0,input.sample.g)*.5);
                }

                if(_CountyDiagnosticMode>1.5&&_CountyDiagnosticMode<2.5)
                {
                    float shade=smoothstep(.025,.96,depth);
                    float3 color=lerp(float3(.34,.94,.91),float3(.06,.25,.66),shade);
                    if(_DynamicWater>.5)
                    {
                        float2 tile=WaterCell(input.world.xz)/TileCells;
                        float2 edge=min(frac(tile),1-frac(tile));
                        float2 grid=1-smoothstep(0,clamp(fwidth(tile)*1.6,.001,.1),edge);
                        color=lerp(float3(1,.67,.16),float3(.73,.16,.48),shade);
                        color=lerp(color,float3(1,.97,.82),max(grid.x,grid.y));
                    }
                    return float4(color,1);
                }
                if(_CountyDiagnosticMode>.5)return float4(.14,.26,.35,1);

                float2 dx,dz;
                CountySurfaceFootprint(input.world,dx,dz);
                float pixelMeters=max(length(dx),length(dz));
                float t=_CountySimulationTime;
                float2 direction=float2(.78,.626);
                float2 across=float2(-direction.y,direction.x);
                float2 angled=CountyRotate(p,direction);
                float3 fine=CountySurfaceTexture(_CountyWaterWaves,p+float2(-2.3,1.1)*t,dx,dz,43).rgb;
                float3 swell=CountySurfaceTexture(_CountyWaterWaves,angled+float2(-3.8,-1.6)*t,
                    CountyRotate(dx,direction),CountyRotate(dz,direction),226).rgb;
                float regional=CountySurfaceTexture(_CountyWaterWaves,p+t*float2(.8,-1.5),dx,dz,6800).b;
                // Screen-space footprint also responds to foreshortening at the horizon.
                float fineWeight=(1-smoothstep(.32,3.4,pixelMeters))*(1-smoothstep(550,2600,distanceToView));
                float swellWeight=(1-smoothstep(2,25,pixelMeters))*(1-smoothstep(2600,14500,distanceToView));
                float2 broadSlope=direction*(swell.r-.5)+across*(swell.g-.5);
                float2 ripple=(fine.rg-.5)*.23*fineWeight+broadSlope*.19*swellWeight;
                float3 normal=normalize(float3(ripple.x,1,ripple.y));
                float3 view=normalize(_WorldSpaceCameraPos-input.world);
                float fresnel=.038+.62*pow(1-saturate(dot(view,normal)),4.4);
                float3 shallow=float3(.102,.34,.335);
                float3 deep=float3(.058,.244,.30);
                float3 color=lerp(shallow,deep,smoothstep(.02,.42,depth));
                float3 offshore=0;
                float marsh=0;
                if(_CountyShelfScale>0)
                {
                    float4 survey=CountySurfaceTexture(_CountyShelf,p,dx,dz,1/_CountyShelfScale);
                    offshore=CountyShelfColor(survey);
                    marsh=survey.b;
                    float rock=saturate((survey.g-.25)*1.3333);
                    float3 shoal=lerp(float3(.191,.466,.421),float3(.085,.325,.331),rock);
                    shoal=lerp(shoal,float3(.216,.342,.235),marsh);
                    float3 shelf=lerp(shoal,offshore,smoothstep(.07,.99,depth));
                    color=lerp(color,shelf,saturate(survey.g*4+survey.a*12));
                }
                float3 reflected=reflect(-view,normal);
                float3 sky=lerp(float3(.46,.62,.65),float3(.23,.43,.61),saturate(reflected.y));
                color=lerp(color,sky,fresnel);
                float3 halfVector=normalize(view+normalize(float3(-.46,.72,.52)));
                float glint=pow(saturate(dot(normal,halfVector)),48)*.21;
                color+=glint*float3(1,.9,.72);
                color+=(regional-.5)*.026+(swell.b-.5)*.014*swellWeight;
                float shore=0;
                float depthPerPixel=fwidth(depth);
                if(depth<.67&&distanceToView<6500)
                {
                    float coastal=1-smoothstep(1,6,abs(input.world.y-.22));
                    float froth=lerp(swell.b,fine.b,fineWeight);
                    shore=BreakerFoam(depth,t,swell.b,froth,depthPerPixel)*lerp(.30,1,coastal)*
                        (1-smoothstep(3,28,pixelMeters))*saturate(1-distanceToView/6500);
                }
                float2 wakes=Wake(input.world.xz);
                float foam=shore*(1-.88*marsh)+(wakes.x*.67+wakes.y*(.25+.25*fine.b))*saturate(1-distanceToView/6500);
                color=lerp(color,float3(.90,.96,.94),saturate(foam));
                if(_SmoothShores>.5)
                {
                    // Match the regional surface before dropping this sheet.
                    float3 water=lerp(float3(.11,.35,.35),float3(.073,.26,.313),smoothstep(0,8,shoreDistance));
                    if(_CountyShelfScale>0)water=offshore;
                    color=lerp(color,water,smoothstep(6500,11500,distanceToView));
                }
                // Both static surfaces and the simulation encode depth as 1 - exp(-metres / 2).
                if(_CountyWaterOverlay.x>.5)
                    color=lerp(float3(.502,.906,.933),float3(.067,.255,.569),saturate(depth));
                if(_CountyWaterOverlay.y>.5)
                {
                    float shoreBand=1-smoothstep(0,max(.045,depthPerPixel*2),depth);
                    if(_SmoothShores>.5&&_DynamicWater<.5)
                        shoreBand=1-smoothstep(0,max(.1,fwidth(shoreDistance)*2),shoreDistance);
                    color=lerp(color,float3(.94,1,1),shoreBand);
                }
                return float4(color,1);
            }
            ENDCG
        }
    }
}
