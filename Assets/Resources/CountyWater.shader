Shader "County/Water"
{
    Properties
    {
        _DynamicWater("Streamed surface", Float) = 0
        [HideInInspector] _WaterField("Surface samples", 2D) = "black" {}
        [HideInInspector] _WaterUploaded("Surface update time", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+5" }
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float _DynamicWater;
            sampler2D _CountyWaterMask;
            sampler2D _WaterField;
            float _WaterUploaded;
            float _CountyWaterMaskEnabled;
            float4 _CountyWaterMaskArea, _CountyWaterOrigin, _CountyVessel;
            float _CountyWakeEnabled;

            struct Input { float4 vertex:POSITION; float4 sample:COLOR; float2 uv:TEXCOORD0; };
            struct Varying { float4 position:SV_POSITION; float3 world:TEXCOORD0; float4 sample:TEXCOORD1; float2 uv:TEXCOORD2; };

            float BlendTime() {return saturate((_Time.y-_WaterUploaded)/.105);}

            float2 Wake(float2 position)
            {
                if(_CountyWakeEnabled<.5)return float2(0,0);
                float2 relative=position-_CountyVessel.xy;
                float behind=-dot(relative,_CountyVessel.zw);
                float side=abs(dot(relative,float2(-_CountyVessel.w,_CountyVessel.z)));
                float travel=saturate(behind/12)*saturate(1-behind/265);
                float fork=exp(-abs(side-behind*.34)*.26);
                float wash=exp(-side/(4+max(0,behind)*.046));
                return float2(travel*fork,travel*wash)*_CountyWakeEnabled;
            }

            Varying vert(Input input)
            {
                Varying output;
                float4 position=mul(unity_ObjectToWorld,input.vertex);
                if(_DynamicWater>.5)
                {
                    float4 field=tex2Dlod(_WaterField,float4(input.uv,0,0));
                    position.y=lerp(field.r,field.g,BlendTime());
                }
                output.world=position.xyz;
                output.position=mul(UNITY_MATRIX_VP,position);
                output.sample=input.sample;
                output.uv=input.uv;
                return output;
            }

            fixed4 frag(Varying input):SV_Target
            {
                float depth=input.sample.r;
                if(_DynamicWater>.5)
                {
                    float4 field=tex2D(_WaterField,input.uv);
                    depth=lerp(field.b,field.a,BlendTime());
                    clip(depth-.022);
                }
                else if(_CountyWaterMaskEnabled>.5)
                {
                    float2 uv=(input.world.xz-_CountyWaterMaskArea.xy)*_CountyWaterMaskArea.z;
                    if(all(uv>=0)&&all(uv<1))clip(.5-tex2D(_CountyWaterMask,uv).r);
                }
                float2 p=input.world.xz+_CountyWaterOrigin.xy;
                float distanceToView=length(_WorldSpaceCameraPos-input.world);
                float detail=saturate(1-distanceToView/11000);
                float ocean=step(input.world.y,2.0);
                float phase=dot(p,float2(.073,.022))-_Time.y*1.55;
                float phase2=dot(p,float2(-.031,.103))-_Time.y*1.9;
                float phase3=dot(p,float2(.25,-.38))-_Time.y*2.3;
                float fine=sin(phase3)*saturate(1-distanceToView/1900)*saturate(1-fwidth(phase3)*.7);
                float modulation=.54+.46*sin(dot(p,float2(.008,.018)));
                float slope=cos(phase)*.12+cos(phase2)*.075*modulation+fine*.038;
                float3 normal=normalize(float3(slope*detail,1,-slope*.44*detail));
                float3 view=normalize(_WorldSpaceCameraPos-input.world);
                float reflectivity=pow(1-saturate(dot(view,normal)),3.5);
                depth=saturate(depth);
                float3 shallow=lerp(float3(.18,.40,.39),float3(.21,.48,.47),ocean);
                float3 deep=lerp(float3(.089,.25,.29),float3(.065,.265,.34),ocean);
                float3 color=lerp(shallow,deep,smoothstep(0,1,depth));
                color=lerp(color,float3(.55,.68,.73),reflectivity*.56);
                color+=(sin(phase)*.012+sin(phase2)*.008*modulation+fine*.006)*detail;

                float breaker=pow(saturate(.5+.5*sin(phase+depth*7)),8);
                float surf=breaker*(1-smoothstep(.09,.34,depth))*ocean*detail;
                surf*=smoothstep(.025,.18,depth);
                float2 wakes=Wake(input.world.xz);
                float foam=wakes.x*.52+wakes.y*(.35+.23*sin(phase*2.2));
                float incline=1-abs(normalize(cross(ddx(input.world),ddy(input.world))).y);
                float cascade=smoothstep(.19,.68,incline)*_DynamicWater*detail*
                    (.37+.53*sin(input.world.y*.47+_Time.y*7+phase2)*.5);
                color=lerp(color,float3(.84,.93,.90),saturate(surf*.77+foam*detail+cascade));
                return float4(color,1);
            }
            ENDCG
        }
    }
}
