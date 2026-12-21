Shader "County/Ground contact"
{
    SubShader
    {
        Tags { "Queue"="Geometry+1" "RenderType"="Transparent" }
        Pass
        {
            ZWrite Off
            Cull Off
            Offset -1, -1
            Blend DstColor Zero
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct App { float4 vertex:POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varying { float4 position:SV_POSITION; float2 uv:TEXCOORD0; };

            Varying vert(App v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varying o;
                o.position=UnityObjectToClipPos(v.vertex);
                o.uv=v.vertex.xz*2;
                return o;
            }
            fixed4 frag(Varying i):SV_Target
            {
                float d=saturate(1-dot(i.uv,i.uv));
                return fixed4(1-float3(.48,.45,.39)*d*d*d,1);
            }
            ENDCG
        }
    }
}
