Shader "County/Canopy"
{
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct Crown { float4 center,shape; };
            StructuredBuffer<Crown> _Crowns;
            float _CountyDiagnosticMode;
            struct Output { float4 position:SV_POSITION; float3 color:COLOR; };

            Output vert(float4 v:POSITION,float3 normal:NORMAL,uint vertex:SV_VertexID,uint group:SV_InstanceID)
            {
                Crown crown=_Crowns[group*16+vertex/6];
                float needle=crown.shape.z;
                float turn=crown.shape.w;
                float3 p=v.xyz;
                p.y=lerp(.29,1,p.y);
                if(needle>.5&&p.y<.99)p.y*=.72;
                p.xz*=crown.shape.xy;
                p.y*=crown.center.w;
                float c=1-2*turn*turn,s=2*turn*sqrt(saturate(1-turn*turn));
                p.xz=mul(float2x2(c,s,-s,c),p.xz);
                Output o;
                o.position=mul(UNITY_MATRIX_VP,float4(crown.center.xyz+p,1));
                normal.xz=mul(float2x2(c,s,-s,c),normal.xz);
                float light=saturate(.31+.69*dot(normal,normalize(float3(-.55,.79,.32))));
                float shade=.72+.37*light+.046*s;
                float3 tint=lerp(float3(.91,.96,1.06),float3(1.08,1,.91),light);
                o.color=lerp(float3(.27,.386,.178),float3(.201,.326,.208),needle)*shade*tint;
                if(_CountyDiagnosticMode>.5)o.color=.36*float3(.30,.34,.38)*shade;
                return o;
            }

            half4 frag(Output i):SV_Target {return half4(i.color,1);}
            ENDCG
        }
    }
}
