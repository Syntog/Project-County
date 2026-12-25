Shader "County/CurtainWall"
{
    Properties
    {
        _MainTex ("Glass and stone", 2D) = "white" {}
        _MetallicGlossMap ("Metallic (R), Smoothness (A)", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "../../Shaders/ForestShadow.cginc"
            sampler2D _MainTex, _MetallicGlossMap;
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
                // The map has fixed daylight without scene lights or reflection probes.
                // Keep the atlas reflections, adding a moving glint across the eight facets.
                half3 glass=tex2D(_MainTex,i.uv).rgb;
                half2 finish=tex2D(_MetallicGlossMap,i.uv).ra;
                float3 view=_WorldSpaceCameraPos-i.world;
                half3 n=normalize(i.normal),v=normalize(view);
                half3 sun=normalize(CountySun);
                half3 light=half3(.72,.76,.82)+.08*saturate(n.y)
                    +half3(.48,.41,.32)*saturate(dot(n,sun));
                half edge=1-saturate(dot(n,v));
                half glint=pow(saturate(dot(reflect(-v,n),sun)),64);
                half sheen=finish.y*(.03+.20*edge*edge+finish.x*.8*glint);
                half3 sky=half3(.66,.74,.76);
                #ifndef UNITY_COLORSPACE_GAMMA
                    light*=light;
                    sky=GammaToLinearSpace(sky);
                    sheen*=.5;
                #endif
                half3 lit=glass*light+sheen*half3(.73,.85,1);
                half haze=saturate((length(view)-1200)/37000)*.27;
                return fixed4(lerp(lit,sky,haze),1);
            }
            ENDCG
        }
    }
}
