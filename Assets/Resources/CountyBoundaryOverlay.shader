Shader "County/BoundaryOverlay"
{
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct Attributes { float4 position:POSITION; fixed4 color:COLOR; };
            struct Fragment { float4 position:SV_POSITION; fixed4 color:COLOR; };
            Fragment vert(Attributes input)
            {
                Fragment output;
                output.position=UnityObjectToClipPos(input.position);
                output.color=input.color;
                return output;
            }
            fixed4 frag(Fragment input):SV_Target {return input.color;}
            ENDCG
        }
    }
}
