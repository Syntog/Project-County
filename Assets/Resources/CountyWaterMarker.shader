Shader "County/WaterMarker"
{
    Properties { _Color("Color", Color) = (.3,.8,1,1) }
    SubShader
    {
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            fixed4 _Color;
            struct Input { float4 vertex:POSITION; float3 normal:NORMAL; };
            struct Output { float4 position:SV_POSITION; float3 normal:TEXCOORD0; };
            Output vert(Input i)
            {
                Output o;
                o.position=UnityObjectToClipPos(i.vertex);
                o.normal=UnityObjectToWorldNormal(i.normal);
                return o;
            }
            fixed4 frag(Output i):SV_Target
            {
                float light=.60+.40*saturate(dot(normalize(i.normal),normalize(float3(-.6,.8,.35))));
                return float4(_Color.rgb*light,1);
            }
            ENDCG
        }
    }
}
