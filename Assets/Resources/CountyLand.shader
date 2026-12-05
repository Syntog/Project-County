Shader "County/Land"
{
    Properties
    {
        _Contours("Contours", Float) = 0
        _Detail("Surface detail", 2D) = "gray" {}
    }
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
            float4 _CountyLandOrigin;
            sampler2D _Detail;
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
                float2 p=input.world.xz+_CountyLandOrigin.xy;
                float2 local=input.world.xz+_CountyLandOrigin.zw;
                float distanceToView=length(_WorldSpaceCameraPos-input.world);
                float footprint=max(length(ddx(input.world.xz)),length(ddy(input.world.xz)));
                float3 normal=normalize(lerp(input.normal,float3(0,1,0),smoothstep(70,900,footprint)*.60));
                float light=.70+.31*saturate(dot(normal,normalize(float3(-.55,.79,.32))));
                float2 oblique=float2(dot(p,float2(.86,.51)),dot(p,float2(-.51,.86)));
                float3 region=tex2D(_Detail,oblique/121000).rgb;
                float3 district=tex2D(_Detail,p/11400).rgb;
                float3 landscape=tex2D(_Detail,oblique/1900).rgb;
                float3 broad=tex2D(_Detail,local/256).rgb;
                float3 near=tex2D(_Detail,local/16).rgb;
                float3 fine=tex2D(_Detail,local/2).rgb;
                // Landscape-scale detail remains visible when the meadow and grit footprints disappear.
                float landscapeWeight=smoothstep(.45,4,footprint)*(1-smoothstep(70,330,footprint));
                float districtWeight=smoothstep(.8,11,footprint);
                float regionWeight=smoothstep(32,320,footprint);
                float grass=(landscape.r-.5)*landscapeWeight*.27+(district.r-.5)*districtWeight*.25+
                    (region.r-.5)*regionWeight*.36;
                float rock=(landscape.g-.5)*landscapeWeight*.20+(district.g-.5)*districtWeight*.20+
                    (region.g-.5)*regionWeight*.24;
                float rough=saturate((.93-normal.y)*3.7+(broad.g-.5)*.6+rock*.5);
                float meadow=.79+broad.r*.42+(near.r-.5)*.30+(fine.b-.5)*.20+grass;
                float stone=.65+broad.g*.45+near.g*.26+fine.b*.18+rock;
                float3 meadowColor=input.color.rgb*meadow;
                meadowColor+=float3(.11,.075,.018)*(broad.r-.5+grass);
                float3 stoneColor=lerp(float3(.28,.26,.23),float3(.52,.47,.39),stone);
                float3 detailColor=lerp(input.color.rgb,lerp(meadowColor,stoneColor,rough),step(.8,input.color.a));
                float3 rgb=detailColor*light;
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
