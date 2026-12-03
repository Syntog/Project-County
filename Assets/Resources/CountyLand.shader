Shader "County/Land"
{
    Properties { _Contours("Contours", Float) = 0 }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float _Contours;
            struct App { float4 vertex:POSITION; float3 normal:NORMAL; fixed4 color:COLOR; };
            struct Varying { float4 position:SV_POSITION; float3 world:TEXCOORD0; half3 normal:TEXCOORD1; fixed4 color:COLOR; };
            Varying vert(App input)
            {
                Varying output;
                output.position=UnityObjectToClipPos(input.vertex);
                output.world=mul(unity_ObjectToWorld,input.vertex).xyz;
                output.normal=UnityObjectToWorldNormal(input.normal);
                output.color=input.color;
                return output;
            }
            fixed4 frag(Varying input):SV_Target
            {
                float3 normal=normalize(input.normal);
                float light=.70+.31*saturate(dot(normal,normalize(float3(-.55,.79,.32))));
                float2 p=input.world.xz;
                float grain=.98+.024*sin(p.x*.33+sin(p.y*.27))*sin(p.y*.33);
                float3 rgb=input.color.rgb*light*grain;
                float distanceToView=length(_WorldSpaceCameraPos-input.world);
                float interval=distanceToView>23000?200:distanceToView>5000?50:10;
                float steps=input.world.y/interval;
                float lineDistance=min(frac(steps),1-frac(steps));
                float contour=1-smoothstep(0,clamp(fwidth(steps)*1.10,.009,.35),lineDistance);
                rgb=lerp(rgb,rgb*.52,contour*_Contours*step(.8,input.color.a));
                float haze=saturate((distanceToView-1200)/37000)*(.30-.26*saturate((_WorldSpaceCameraPos.y-12000)/70000));
                return float4(lerp(rgb,float3(.66,.74,.76),haze),1);
            }
            ENDCG
        }
    }
}
