Shader "Mil Caminos/Terrain library"
{
    Properties { _MainTex ("Field atlas", 2D) = "white" {} _Cutoff ("Clip", Range(0,1))=0 }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "../../Shaders/ForestShadow.cginc"
            sampler2D _MainTex;
            half _Cutoff;
            struct Vertex {
                float4 position:POSITION;
                float3 normal:NORMAL;
                float4 color:COLOR;
                float2 uv:TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings {
                float4 position:SV_POSITION;
                float3 normal:TEXCOORD1;
                float3 color:COLOR;
                float2 uv:TEXCOORD0;
                float3 world:TEXCOORD2;
            };
            Varyings vert(Vertex v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                o.position = UnityObjectToClipPos(v.position);
                o.world=mul(unity_ObjectToWorld,v.position).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.color = v.color.rgb;
                o.uv = v.uv;
                return o;
            }
            half4 frag(Varyings i, fixed side : VFACE) : SV_Target
            {
                half4 sampleColor = tex2D(_MainTex, i.uv);
                clip(sampleColor.a - _Cutoff);
                half3 atlas = sampleColor.rgb;
                #ifdef UNITY_COLORSPACE_GAMMA
                    atlas = GammaToLinearSpace(atlas);
                #endif
                half3 normal = normalize(i.normal) * (side >= 0 ? 1 : -1);
                half3 sun = normalize(float3(-.55, .79, .32));
                half diffuse = saturate(dot(normal,sun));
                if (_Cutoff>0 && i.uv.y>.5) diffuse=.28+.66*abs(dot(normal,sun));
                half3 color = i.color * atlas * (.59 + .60*diffuse);
                #ifdef UNITY_COLORSPACE_GAMMA
                    color = LinearToGammaSpace(color);
                #endif
                return half4(color*ForestGroundLight(i.world),1);
            }
            ENDCG
        }
    }
}
