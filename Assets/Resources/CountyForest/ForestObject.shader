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
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ALPHATEST_ON
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            half _Cutoff;
            float _CountyDiagnosticMode;

            struct Vertex
            {
                float4 position:POSITION;
                float3 normal:NORMAL;
                float4 color:COLOR;
                float2 uv:TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varying
            {
                float4 position:SV_POSITION;
                float3 normal:TEXCOORD1;
                float3 color:COLOR;
                float2 uv:TEXCOORD0;
            };

            Varying vert(Vertex v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varying o;
                o.position=UnityObjectToClipPos(v.position);
                o.normal=UnityObjectToWorldNormal(v.normal);
                o.uv=v.uv;

                // Rotation is shared by all distance meshes and survives a render origin shift.
                float3 axis=UnityObjectToWorldDir(float3(1,0,0));
                float3 tint=1+axis.x*float3(.11,.055,-.03)+axis.z*.065;
                o.color=v.color.rgb*tint*lerp(.72,1,saturate(v.position.y*1.1));
                #ifndef _ALPHATEST_ON
                    // Solid crowns replace translucent shoots at distance. Keep their
                    // luminance close, especially for the blue-green conifers.
                    float leaf=saturate((v.color.g-v.color.r)*28)*saturate(v.position.y*.5);
                    float needle=smoothstep(.42,.85,v.color.b/max(v.color.g,.001));
                    o.color*=1+leaf*lerp(.23,.49,needle);
                #endif
                return o;
            }

            half4 frag(Varying i, fixed side:VFACE):SV_Target
            {
                half4 texel=tex2D(_MainTex,i.uv);
                half3 normal=normalize(i.normal)*(side>=0?1:-1);
                half incidence=dot(normal,normalize(float3(-.55,.79,.32)));
                half diffuse=saturate(incidence);
                #ifdef _ALPHATEST_ON
                    // The top two rows of Canopy and Palm hold two-sided leaf cards.
                    clip(texel.a-_Cutoff);
                    if(i.uv.y>.5) diffuse=.28+.66*abs(incidence);
                #endif
                if(_CountyDiagnosticMode>.5)
                    return half4(half3(.30,.34,.38)*(.42+.34*diffuse)*.64,1);

                // Terrain Models stores linear RGB on the mesh and sRGB in the atlas.
                #ifdef UNITY_COLORSPACE_GAMMA
                    texel.rgb=GammaToLinearSpace(texel.rgb);
                #endif
                half3 color=texel.rgb*i.color*(.59+.60*diffuse);
                #ifdef UNITY_COLORSPACE_GAMMA
                    color=LinearToGammaSpace(color);
                #endif
                return half4(color,1);
            }
            ENDCG
        }
    }
}
