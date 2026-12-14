Shader "CountyRanches/Exterior"
{
    Properties
    {
        _MainTex ("Exterior", 2D) = "white" {}
        _Gloss ("Window sheen", Range(0,1)) = 0
        _Atlas ("Limit atlas mip range", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Cull Back
            ZWrite On
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            half _Gloss, _Atlas;
            struct Attributes
            {
                float4 position:POSITION;
                float3 normal:NORMAL;
                float2 uv:TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 position:SV_POSITION;
                float2 uv:TEXCOORD0;
                float3 world:TEXCOORD1;
                half3 normal:TEXCOORD2;
            };
            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                o.position=UnityObjectToClipPos(v.position);
                o.world=mul(unity_ObjectToWorld,v.position).xyz;
                o.normal=UnityObjectToWorldNormal(v.normal);
                o.uv=v.uv;
                return o;
            }
            fixed4 frag(Varyings i):SV_Target
            {
                // Self-contained daylight for the unlit map, including the same distance haze.
                half3 n=normalize(i.normal);
                half3 sun=normalize(half3(.39,.76,.58));
                half facing=max(0,dot(n,sun));
                half3 light=half3(.655,.68,.726)+.16*max(n.y,0)+facing*half3(.409,.367,.297);
                float2 dx=ddx(i.uv),dy=ddy(i.uv);
                // Limit the filter footprint at map scale to keep adjacent atlas islands separate.
                if(_Atlas>.5)
                {
                    float s=min(1.0,.014/max(1e-6,max(length(dx),length(dy))));
                    dx*=s;dy*=s;
                }
                half3 surface=tex2Dgrad(_MainTex,i.uv,dx,dy).rgb;
                float3 view=_WorldSpaceCameraPos-i.world;
                half edge=1-saturate(dot(n,normalize(view)));
                half sheen=_Gloss*(.018+.085*edge*edge);
                half3 hazeColor=half3(.66,.74,.76);
                #ifndef UNITY_COLORSPACE_GAMMA
                    light*=light;
                    hazeColor=GammaToLinearSpace(hazeColor);
                    sheen*=.4;
                #endif
                half3 lit=surface*light+sheen*half3(.59,.77,.93);
                half haze=saturate((length(view)-1200)/37000)*.27;
                return fixed4(lerp(lit,hazeColor,haze),1);
            }
            ENDCG
        }
    }
}
