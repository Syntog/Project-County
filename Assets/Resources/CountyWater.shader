Shader "County/Water"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+5" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct Varying {float4 position:SV_POSITION; float3 world:TEXCOORD0;};
            Varying vert(float4 position:POSITION)
            {
                Varying output;
                output.position=UnityObjectToClipPos(position);
                output.world=mul(unity_ObjectToWorld,position).xyz;
                return output;
            }
            fixed4 frag(Varying input):SV_Target
            {
                float2 p=input.world.xz;
                float3 view=normalize(_WorldSpaceCameraPos-input.world);
                float glint=pow(1-saturate(view.y),3)*.27;
                float wrinkle=(sin(p.x*.091+p.y*.17+_Time.y*.7)+sin(p.x*.17-p.y*.063-_Time.y*.9))*.025;
                wrinkle*=saturate(1-length(_WorldSpaceCameraPos-input.world)/22500);
                return float4(float3(.12,.33,.39)+glint+wrinkle,1);
            }
            ENDCG
        }
    }
}
