Shader "County/SeaSpray"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct In { float4 vertex:POSITION; float2 uv:TEXCOORD0; fixed4 color:COLOR; };
            struct Out { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; fixed4 color:COLOR; };
            Out vert(In i)
            {
                Out o;
                o.vertex=UnityObjectToClipPos(i.vertex);o.uv=i.uv;o.color=i.color;
                return o;
            }
            fixed4 frag(Out i):SV_Target
            {
                float2 local=i.uv*2-1;
                float fade=1-smoothstep(.12,1,dot(local,local));
                return fixed4(i.color.rgb,fade*i.color.a);
            }
            ENDCG
        }
    }
}
