Shader "County/Forest"
{
    Properties
    {
        _MainTex ("Forest atlas", 2D) = "white" {}
        _Cutoff ("Leaf coverage", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        CGINCLUDE
        #include "UnityCG.cginc"
        #include "../../Shaders/ForestWind.cginc"
        sampler2D _MainTex;
        half _Cutoff;

        struct Vertex
        {
            float4 position:POSITION;
            float3 normal:NORMAL;
            float4 color:COLOR;
            float2 uv:TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        float3 TreePosition(Vertex v)
        {
            float3 world=mul(unity_ObjectToWorld,v.position).xyz;
            #ifdef _ALPHATEST_ON
                world+=ForestWindOffset(world,unity_ObjectToWorld._m03_m13_m23,ForestWindTip(v.uv.y));
            #endif
            return world;
        }
        ENDCG
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ALPHATEST_ON
            #include "../../Shaders/ForestShadow.cginc"
            #include "../../Shaders/ForestBark.cginc"
            float4 _ForestShape;
            float _CountyDiagnosticMode;

            struct Varying
            {
                float4 position:SV_POSITION;
                half3 normal:TEXCOORD1;
                half3 color:COLOR;
                float2 uv:TEXCOORD0;
                float3 world:TEXCOORD2;
                half3 crown:TEXCOORD3;
            };

            Varying vert(Vertex v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varying o;
                o.world=TreePosition(v);
                o.position=mul(UNITY_MATRIX_VP,float4(o.world,1));
                o.normal=UnityObjectToWorldNormal(v.normal);
                o.uv=v.uv;

                // Light each crown as a volume. Its outer shoots see the sky,
                // while inner shoots are sheltered by higher branches.
                float3 q=v.position.xyz*_ForestShape.xyz;
                float height=saturate(q.y);
                q.y=(q.y-_ForestShape.w)/max(.18,1-_ForestShape.w);
                q=mul((float3x3)unity_ObjectToWorld,q);
                float shell=saturate(length(q));
                float facing=dot(q,normalize(CountySun))*rsqrt(.09+dot(q,q));
                float sky=saturate(.22+.57*height+.26*q.y+.18*shell);
                float open=saturate(.12+.52*shell+.53*height);
                #ifdef _ALPHATEST_ON
                    float leaf=(v.uv.y>.5||v.uv.y<.25&&v.color.g>v.color.r)?1:0;
                #else
                    float leaf=saturate((v.color.g-v.color.r)*32)*saturate(v.position.y*.8);
                #endif
                o.crown=half3(saturate(.41+.55*facing+.12*q.y)*open,sky,leaf);

                // Instance orientation stays fixed through all levels and origin shifts.
                float3 axis=UnityObjectToWorldDir(float3(1,0,0));
                float hue=axis.x*.68+axis.z*.52;
                float3 tint=1+hue*float3(.16,.04,-.095)+axis.z*.095;
                float3 pigment=v.color.rgb*lerp(1,tint,leaf);
                #ifndef _ALPHATEST_ON
                    float needle=smoothstep(.42,.85,v.color.b/max(v.color.g,.001));
                    pigment*=1+leaf*lerp(.23,.49,needle);
                #endif
                o.color=pigment*lerp(.65,1,saturate(v.position.y*1.1));
                return o;
            }

            half4 frag(Varying i, fixed side:VFACE):SV_Target
            {
                half4 texel=tex2D(_MainTex,i.uv);
                half3 normal=normalize(i.normal)*(side>=0?1:-1);
                #ifdef _ALPHATEST_ON
                    clip(texel.a-_Cutoff);
                    normal=ForestBarkNormal(normal,i.uv,i.world);
                #endif
                half3 sun=normalize(CountySun);
                half incidence=dot(normal,sun);
                half diffuse=saturate(incidence);
                if(_CountyDiagnosticMode>.5)
                    return half4(half3(.30,.34,.38)*(.42+.34*diffuse)*.64,1);

                #ifdef UNITY_COLORSPACE_GAMMA
                    texel.rgb=GammaToLinearSpace(texel.rgb);
                #endif
                half3 pigment=texel.rgb*i.color;
                half exposure=i.crown.x,sky=i.crown.y,leaf=i.crown.z;
                half blocked=ForestShade(i.world,lerp(1.15,1.8,leaf));
                half3 wood=half3(.38,.42,.48)+half3(.94,.85,.71)*diffuse*(1-blocked);
                // Blended two-sided diffuse and backlighting soften the planes
                // of the leaf cards without lighting both sides equally.
                half scatter=.68+.28*abs(incidence)+.16*diffuse;
                half transmission=0;
                #ifdef _ALPHATEST_ON
                    half forward=saturate(dot(normalize(i.world-_WorldSpaceCameraPos),sun));
                    transmission=forward*forward*forward*forward*saturate(-incidence);
                #endif
                half3 ambient=lerp(half3(.16,.21,.25),half3(.42,.50,.54),sky);
                half3 direct=half3(1.28,1.10,.78)*exposure*scatter+half3(.61,.51,.18)*transmission*sky;
                half3 light=ambient*(1-.16*blocked)+direct*(1-.84*blocked);
                half luminance=dot(pigment,half3(.213,.715,.072));
                pigment=lerp(pigment,luminance.xxx,.105*leaf);
                half3 color=pigment*lerp(wood,light,leaf);
                #ifdef UNITY_COLORSPACE_GAMMA
                    color=LinearToGammaSpace(color);
                #endif
                return half4(color,1);
            }
            ENDCG
        }
        Pass
        {
            Name "CrownDepth"
            Tags { "LightMode"="ShadowCaster" }
            Cull Off
            ZWrite On
            ZTest LEqual
            ColorMask 0
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vertDepth
            #pragma fragment fragDepth
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ALPHATEST_ON
            #define COUNTY_TREE_CASTER
            #include "../../Shaders/ForestShadow.cginc"

            struct DepthVarying { float4 position:SV_POSITION; float2 uv:TEXCOORD0; };

            DepthVarying vertDepth(Vertex v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                DepthVarying o;
                float3 p=ForestShadowPoint(TreePosition(v),0);
                #if UNITY_UV_STARTS_AT_TOP
                    p.y=1-p.y;
                #endif
                #if defined(SHADER_API_GLCORE) || defined(SHADER_API_GLES3)
                    p.z=p.z*2-1;
                #endif
                o.position=float4(p.xy*2-1,p.z,1);
                o.uv=v.uv;
                return o;
            }
            half4 fragDepth(DepthVarying i):SV_Target
            {
                clip(tex2D(_MainTex,i.uv).a-_Cutoff);
                return 0;
            }
            ENDCG
        }
    }
}
