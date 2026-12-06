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
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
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
            fixed4 frag(Output input):SV_Target
            {
                float distanceToView=length(_WorldSpaceCameraPos-input.world);
                float haze=saturate((distanceToView-1200)/37000)*.27;
                float2 grains=input.world.xz*16;
                float detail=1-smoothstep(.3,2,max(length(ddx(grains)),length(ddy(grains))));
                float variation=frac(sin(dot(floor(grains),float2(12.9898,78.233)))*43758.5453)-.5;
                float3 surface=input.color.rgb*(1+variation*detail*(1-input.color.a)*.43);
                return fixed4(lerp(surface,float3(.66,.74,.76),haze),1);
            }
            ENDCG
        }
    }
}
