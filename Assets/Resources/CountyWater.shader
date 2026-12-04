Shader "County/Water"
{
    Properties { _DynamicWater("Streamed surface", Float) = 0 }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+5" "DisableBatching"="True" }
        Pass
        {
            Offset -1, -1
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float _DynamicWater, _CountyWaterMaskEnabled, _CountyWakeEnabled;
            sampler2D _CountyWaterMask, _CountyWaterAtlas;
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
                float t=saturate((_Time.y-page.y)/.11);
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

            float BreakerFoam(float2 p,float depth,float t)
            {
                float along=dot(p,float2(.031,.063));
                float swell=sin(along+t*.43)+.34*sin(dot(p,float2(-.12,.08))-t*.9);
                // Crests travel toward decreasing depth, then leave patches of receding froth.
                float wash=depth*23+t*1.92+swell*1.14;
                float ridge=saturate(.5+.5*cos(wash));
                float crest=smoothstep(.74,.98,ridge);
                float wake=smoothstep(.5,.92,.5+.5*cos(wash-1.32))*.45;
                float bubbles=sin(dot(p,float2(.81,.52))+t*.43+swell)
                    +sin(dot(p,float2(-.68,1.07))-t*.57)
                    +.5*sin(dot(p,float2(1.9,.24))+t*.7);
                float filter=saturate(1-length(fwidth(p))*.2);
                float lace=lerp(.61,smoothstep(.3,1.45,abs(bubbles)),filter);
                float splash=max(crest*(.58+.42*lace),wake*lace);
                float residue=lace*.29*smoothstep(-.24,.76,swell);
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
                float depth=input.sample.r;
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
                    clip(input.sample.g);
                }

                float2 p=input.world.xz+_CountyWaterOrigin.xy;
                float distanceToView=length(_WorldSpaceCameraPos-input.world);
                float detail=saturate(1-distanceToView/16000);
                float t=_Time.y;
                float phase1=dot(p,float2(.063,.031))-t*1.28;
                float phase2=dot(p,float2(-.043,.096))-t*1.89;
                float phase3=dot(p,float2(.191,.14))-t*2.78;
                float phase4=dot(p,float2(.42,-.62))-t*3.6;
                float modulation=.69+.31*sin(dot(p,float2(.010,.019))-t*.18);
                float2 ripple=float2(1,.48)*(.11*cos(phase1))+
                    float2(-.46,1)*(.07*cos(phase2))*modulation+
                    float2(.77,.61)*(.043*cos(phase3))*saturate(1-fwidth(phase3))+
                    float2(.54,-.8)*(.022*cos(phase4))*saturate(1-fwidth(phase4));
                float3 normal=normalize(float3(ripple.x*detail,1,ripple.y*detail));
                float3 view=normalize(_WorldSpaceCameraPos-input.world);
                float fresnel=.038+.62*pow(1-saturate(dot(view,normal)),4.4);
                float3 shallow=float3(.102,.34,.335);
                float3 deep=float3(.058,.244,.30);
                float3 color=lerp(shallow,deep,smoothstep(.02,.42,depth));
                float3 reflected=reflect(-view,normal);
                float3 sky=lerp(float3(.46,.62,.65),float3(.23,.43,.61),saturate(reflected.y));
                color=lerp(color,sky,fresnel);
                float3 halfVector=normalize(view+normalize(float3(-.46,.72,.52)));
                float glint=pow(saturate(dot(normal,halfVector)),61)*.31*detail;
                color+=glint*float3(1,.9,.72);
                color+=(sin(phase1)*.006+sin(phase2)*.003)*detail;
                float shore=0;
                if(depth<.67&&distanceToView<6500)
                {
                    float coastal=1-smoothstep(1,6,abs(input.world.y-.22));
                    shore=BreakerFoam(p,depth,t)*lerp(.30,1,coastal)*saturate(1-distanceToView/6500);
                }
                float2 wakes=Wake(input.world.xz);
                float foam=(shore+wakes.x*.67+wakes.y*(.32+.13*sin(phase3)))*detail;
                color=lerp(color,float3(.90,.96,.94),saturate(foam));
                return float4(color,1);
            }
            ENDCG
        }
    }
}
