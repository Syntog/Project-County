Shader "Hidden/County/CityPhases"
{
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            StructuredBuffer<int2> _Cells;
            StructuredBuffer<int> _Members;
            StructuredBuffer<float4> _Cities;
            StructuredBuffer<float2> _Vertices;
            float3 _Right,_Up,_Forward,_MapEye;
            float _MapExtent;
            float2 _PhaseLobes;
            int _GridSize;

            float4 frag(v2f_img input):SV_Target
            {
                float2 uv=input.uv;
                float3 scene=tex2D(_MainTex,uv).rgb;
                float luma=dot(scene,float3(.299,.587,.114));
                // Retain soft terrain texture and enough contrast to read pavement.
                float paper=.53+.45*saturate(luma*1.65);
                float2 depthUV=uv;
                #if UNITY_UV_STARTS_AT_TOP
                    if(_MainTex_TexelSize.y<0)depthUV.y=1-depthUV.y;
                #endif
                float raw=SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture,depthUV);
                float2 ndc=depthUV*2-1;
                float3 ray=_Forward+ndc.x*_Right+ndc.y*_Up;
                float3 world=_MapEye+LinearEyeDepth(raw)*ray;
                if(Linear01Depth(raw)>.99999||any(world.xz<0)||any(world.xz>_MapExtent))
                    return float4(paper.xxx,1);
                int2 cell=min((int2)(world.xz*(_GridSize/_MapExtent)),_GridSize-1);
                int2 range=_Cells[cell.y*_GridSize+cell.x];
                float pixel=max(length(ddx(world.xz)),length(ddy(world.xz)));
                [loop] for(int n=0;n<range.y;n++)
                {
                    int city=3*_Members[range.x+n];
                    float4 bounds=_Cities[city];
                    if(any(world.xz<bounds.xy)||any(world.xz>bounds.zw))continue;
                    float3 center=_Cities[city+1].xyz;
                    float2 p=world.xz-center.xy;
                    int2 ring=(int2)_Cities[city+2].xy;
                    bool inside=false;
                    float dist2=1e30;
                    float2 a=_Vertices[ring.x];
                    [loop] for(int i=1;i<=ring.y;i++)
                    {
                        float2 b=_Vertices[ring.x+i],edge=b-a,ap=p-a;
                        float2 diff=ap-edge*saturate(dot(ap,edge)/max(dot(edge,edge),1e-10));
                        dist2=min(dist2,dot(diff,diff));
                        if((a.y>p.y)!=(b.y>p.y))
                            if(p.x<a.x+edge.x*(p.y-a.y)/edge.y)inside=!inside;
                        a=b;
                    }
                    if(!inside)continue;
                    // Let broad neighborhoods extend unevenly while meeting the municipal edge.
                    float angle=atan2(p.y,p.x);
                    float reach=1+_PhaseLobes.x*sin(2*angle+center.z)+_PhaseLobes.y*sin(3*angle-center.z);
                    float radial=length(p),border=sqrt(dist2);
                    float t=radial/max(.0001,radial+border*reach);
                    float3 core=float3(.88,.23,.23),middle=float3(.99,.57,.28),fringe=float3(1,.89,.49);
                    float3 tint=lerp(lerp(core,middle,t),lerp(middle,fringe,t),t);
                    tint*=.73+.33*saturate(luma*1.8);
                    float outline=1-smoothstep(.25,1.5,border/max(.025,pixel));
                    return float4(lerp(tint,float3(.97,.97,.95),outline),1);
                }
                return float4(paper.xxx,1);
            }
            ENDCG
        }
    }
}
