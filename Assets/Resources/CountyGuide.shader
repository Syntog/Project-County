Shader "County/Guide"
{
    Properties { [Enum(UnityEngine.Rendering.CompareFunction)] _DepthTest("Depth test", Float) = 4 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest [_DepthTest]
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct Input { float4 vertex:POSITION; fixed4 color:COLOR; };
            struct Output { float4 position:SV_POSITION; fixed4 color:COLOR; };
            Output vert(Input input)
            {
                Output output;
                output.position=UnityObjectToClipPos(input.vertex);
                output.color=input.color;
                return output;
            }
            fixed4 frag(Output input):SV_Target {return input.color;}
            ENDCG
        }
    }
}
