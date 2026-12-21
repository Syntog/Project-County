Shader "County/Road"
{
    SubShader
    {
        Tags { "Queue"="Geometry+2" "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            Offset -1, -1
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "../Shaders/ForestShadow.cginc"
            float _CountyDiagnosticMode;
            float4 _CountyLandOrigin;
            struct Input { float4 vertex:POSITION; fixed4 color:COLOR; };
            struct Output { float4 position:SV_POSITION; fixed4 color:COLOR; float3 world:TEXCOORD0; };
            Output vert(Input input)
            {
                Output output;
                output.position=UnityObjectToClipPos(input.vertex);
                output.world=mul(unity_ObjectToWorld,input.vertex).xyz;
                output.color=input.color;
                return output;
            }
            // Repeat within the same 256 m origin as the adjoining land.
            // Keep the footprint derivatives continuous across the wrap.
            float Gravel(float2 cell)
            {
                float3 q=frac(cell.xyx*float3(.1031,.1030,.0973));
                q+=dot(q,q.yzx+33.33);
                return frac((q.x+q.y)*q.z)-.5;
            }
            fixed4 frag(Output input):SV_Target
            {
                float2 local=input.world.xz+_CountyLandOrigin.zw;
                float footprint=max(length(ddx(local)),length(ddy(local)));
                float2 p=frac(local/256)*256;
                float pebbles=Gravel(floor(p*16))*(1-smoothstep(.02,.10,footprint));
                float fines=Gravel(floor(p*64))*(1-smoothstep(.005,.025,footprint));
                float3 surface=input.color.rgb*(1+(pebbles*.43+fines*.24)*(1-input.color.a));
                if(_CountyDiagnosticMode<.5)surface*=ForestGroundLight(input.world);
                return fixed4(surface,1);
            }
            ENDCG
        }
    }
}
