Shader "County/Land"
{
    Properties
    {
        _Contours("Contours", Float) = 0
        _Detail("Surface detail", 2D) = "gray" {}
        _Woodland("Woodland mesh", Float) = 0
        _SeaLevel("Sea level", Float) = 0
        _Procedural("Generated world", Float) = 0
        _MapView("Overhead map tint", Float) = 0
        _HighPeaks("Extended mountain relief", Float) = 0
        _Fertility("Soil fertility", Float) = 0
        _WorldCover("Water, soil, altitude and relief", 2D) = "black" {}
        _SmoothShores("Use signed shorelines", Float) = 0
        _ShoreDistance("Shore distance", 2D) = "black" {}
        _WaterCoverage("Regional water coverage", 2D) = "black" {}
        _CountyFarmMask("Farm field mask", 2D) = "black" {}
        _CountyFarmEdges("Farm field boundaries", 2D) = "black" {}
        _CountyFarmGrid("Farm grid", Vector) = (0,0,0,0)
        _CountyCityMask("City parcel surfaces", 2D) = "black" {}
        _CountyCityGrid("City grid", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "../Shaders/SurfaceSampling.cginc"
            float _Contours, _Woodland, _SeaLevel, _Procedural, _Fertility, _MapView, _HighPeaks;
            float _CountyDiagnosticMode, _CountyFarmSegmentRange;
            float4 _CountyLandOrigin, _CountyDiagnosticTile, _CountyFarmGrid, _CountyCityGrid;
            sampler2D _Detail, _CountyFarmMask, _CountyFarmEdges, _CountyCityMask, _WorldCover;
            float _SmoothShores, _CountyWaterMaskEnabled;
            float4 _CountyWaterMaskArea;
            sampler2D _ShoreDistance, _WaterCoverage, _CountyWaterMask;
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
            float3 SoilTint(float score)
            {
                float s=saturate(score)*5;
                float3 c=lerp(float3(158,67,38),float3(222,146,72),saturate(s));
                c=lerp(c,float3(248,220,129),saturate(s-1));
                c=lerp(c,float3(166,194,91),saturate(s-2));
                c=lerp(c,float3(66,150,86),saturate(s-3));
                return lerp(c,float3(13,86,71),saturate(s-4))/255;
            }
            fixed4 frag(Varying input):SV_Target
            {
                if(_CountyDiagnosticMode>.5)
                {
                    float light=.42+.34*saturate(dot(normalize(input.normal),normalize(float3(-.55,.79,.32))));
                    if(_CountyDiagnosticMode<1.5&&_CountyDiagnosticTile.x>0&&_Woodland<.5)
                    {
                        float2 local=mul(unity_WorldToObject,float4(input.world,1)).xz;
                        float2 edge=min(local,_CountyDiagnosticTile.x-local);
                        float2 border=1-smoothstep(0,max(fwidth(local)*2,1),edge);
                        float stage=saturate(_CountyDiagnosticTile.y/12);
                        float3 detail=lerp(float3(.26,.37,.76),float3(.32,.78,.40),stage);
                        float3 borderColor=_CountyDiagnosticTile.z>.5?float3(1,.31,.64):
                            _CountyDiagnosticTile.w>.5?float3(1,.79,.27):float3(.86,.96,.98);
                        return float4(lerp(detail*light,borderColor,max(border.x,border.y)),1);
                    }
                    return float4(float3(.30,.34,.38)*light*(_Woodland>.5?.64:1),1);
                }
                float distanceToView=length(_WorldSpaceCameraPos-input.world);
                float3 sun=normalize(float3(-.55,.79,.32));
                if(_Woodland>.5)
                {
                    float treeLight=.70+.31*saturate(dot(normalize(input.normal),sun));
                    return float4(input.color.rgb*treeLight,1);
                }

                float2 p=input.world.xz+_CountyLandOrigin.xy;
                float2 local=input.world.xz+_CountyLandOrigin.zw;
                float2 dx,dz;
                CountySurfaceFootprint(input.world,dx,dz);
                float footprint=max(length(dx),length(dz));
                float2 axis=float2(.86,.51);
                float2 oblique=CountyRotate(p,axis);
                float2 obliqueX=CountyRotate(dx,axis),obliqueZ=CountyRotate(dz,axis);
                float3 region=CountySurfaceTexture(_Detail,oblique,obliqueX,obliqueZ,121000).rgb;
                float3 district=CountySurfaceTexture(_Detail,p,dx,dz,11400).rgb;
                float3 landscape=CountySurfaceTexture(_Detail,oblique,obliqueX,obliqueZ,1900).rgb;
                float3 broad=CountySurfaceTexture(_Detail,local,dx,dz,256).rgb;
                float3 near=CountySurfaceTexture(_Detail,local,dx,dz,16).rgb;
                float3 fine=CountySurfaceTexture(_Detail,local,dx,dz,2).rgb;

                // Keep distant ridgelines lit by their real slope. The camera's
                // overhead view controls the atlas tint independently of distance.
                float geometry=(1-smoothstep(1.4,9,footprint))*(1-smoothstep(1800,8500,distanceToView));
                float mountain=_HighPeaks*smoothstep(600,2400,input.world.y);
                float3 normal=normalize(lerp(float3(0,1,0),input.normal,max(geometry,mountain)));
                float light=lerp(.70,.41,mountain)+lerp(.31,.62,mountain)*saturate(dot(normal,sun));
                float vegetation=saturate(.50+(region.g-.5)*.27+(district.r-.5)*.70+
                    (landscape.r-.5)*.74+(broad.r-.5)*.48);
                float3 grass=lerp(float3(.23,.36,.21),float3(.55,.59,.35),vegetation);
                float grain=(near.r-.5)*.24+(fine.b-.5)*.19;
                grass*=1+grain+(landscape.g-.5)*.16+(district.g-.5)*.17+(region.r-.5)*.24;
                float stone=saturate(.48+(broad.g-.5)*.34+(near.g-.5)*.30+(fine.b-.5)*.22);
                float3 rock=lerp(float3(.29,.27,.24),float3(.58,.52,.43),stone);
                float exposed=saturate((.93-normal.y)*3.7+(landscape.g-.58)*.27);
                float wetSand=(1-smoothstep(1.5,9,input.world.y-_SeaLevel))*geometry;
                float3 sand=float3(.70,.64,.48)*(1+grain+(broad.b-.5)*.22);
                float strata=(district.g-.5)*.53+(landscape.r-.5)*.36+(region.b-.5)*.24;
                rock*=1+mountain*strata;
                float3 highland=lerp(grass,rock,max(exposed,mountain));
                float snow=mountain*smoothstep(8300,20700,input.world.y+strata*4900)
                    *smoothstep(.43,.91,normal.y+strata*.35+(broad.r-.5)*.15);
                highland=lerp(highland,float3(.85,.90,.94)*(1+.35*grain+strata*.32),snow);
                float3 rgb=lerp(highland,sand,wetSand)*light;
                if(_CountyFarmGrid.z>0)
                {
                    float2 tilePosition=mul(unity_WorldToObject,float4(input.world,1)).xz;
                    float2 uv=tilePosition*_CountyFarmGrid.x+_CountyFarmGrid.y;
                    float distanceToEdge=(tex2Dlod(_CountyFarmMask,float4(uv,0,0)).r-.5)*(2*_CountyFarmGrid.w);
                    float edgeFilter=max(.055,fwidth(distanceToEdge)*.58);
                    if(distanceToEdge>-edgeFilter)
                    {
                        float texels=1/_CountyFarmGrid.y;
                        float2 attributeUV=(floor(uv*texels)+.5)/texels;
                        float4 field=tex2Dlod(_CountyFarmMask,float4(attributeUV,0,0));
                        float border=abs(distanceToEdge);
                        float4 edge=tex2Dlod(_CountyFarmEdges,float4(attributeUV,0,0));
                        float2 a=(edge.rg*2-1)*_CountyFarmSegmentRange;
                        float2 b=(edge.ba*2-1)*_CountyFarmSegmentRange;
                        float2 segment=b-a;
                        float lengthSquared=dot(segment,segment);
                        if(lengthSquared>0)
                        {
                            float2 fromSample=(uv-attributeUV)*texels*_CountyFarmGrid.z;
                            float along=dot(fromSample-a,segment)/lengthSquared;
                            float2 across=float2(-segment.y,segment.x)*rsqrt(lengthSquared);
                            float sampleSide=-dot(a,across);
                            float pixelSide=dot(fromSample-a,across);
                            border=min(border,length(fromSample-(a+segment*saturate(along))));
                            if(along>0&&along<1&&sampleSide*pixelSide<0&&abs(sampleSide)<_CountyFarmGrid.z*.72)
                            {
                                float2 otherUV=attributeUV+across*(sign(pixelSide)*1.1*_CountyFarmGrid.y);
                                float4 other=tex2Dlod(_CountyFarmMask,float4(otherUV,0,0));
                                if(other.r>.5)field=other;
                            }
                        }
                        float3 soil=float3(.43,.34,.22)*(1+grain);
                        float3 cover;
                        if(field.a>.75)
                        {
                            float3 leafLitter=float3(.46,.39,.28)*(1+grain+(broad.g-.5)*.17);
                            cover=lerp(rgb/light,leafLitter,.62);
                        }
                        else
                        {
                            float angle=field.b*6.2831853-3.14159265;
                            float row=dot(p,float2(-sin(angle),cos(angle)))*.74;
                            float rowDetail=1-smoothstep(.17,.66,footprint*.74);
                            float furrow=smoothstep(-.72,.64,cos(row*6.2831853));
                            cover=lerp(float3(.60,.43,.19),float3(.82,.66,.32),field.g);
                            cover*=1+(furrow-.55)*rowDetail*.36+(near.r-.5)*.19+(broad.g-.5)*.15;
                        }
                        float borderWidth=clamp(footprint*.50,.35,1.7);
                        float headland=1-smoothstep(3,10,footprint);
                        float planted=smoothstep(1.35-borderWidth,1.35+borderWidth,border);
                        float crop=smoothstep(1.6,2.5+borderWidth,border);
                        rgb=lerp(rgb,lerp(soil,cover,lerp(1,crop,headland))*light,
                            smoothstep(-edgeFilter,edgeFilter,distanceToEdge)*lerp(1,planted,headland));
                    }
                }
                if(_CountyCityGrid.z>0)
                {
                    float2 tilePosition=mul(unity_WorldToObject,float4(input.world,1)).xz;
                    float2 uv=tilePosition*_CountyCityGrid.x+_CountyCityGrid.y;
                    float edge=(tex2Dlod(_CountyCityMask,float4(uv,0,0)).r-.5)*(2*_CountyCityGrid.w);
                    float spread=max(.11,fwidth(edge)*.6);
                    if(edge>-spread)
                    {
                        float2 sampleUV=(floor(uv/_CountyCityGrid.y)+.5)*_CountyCityGrid.y;
                        float variant=floor(tex2Dlod(_CountyCityMask,float4(sampleUV,0,0)).g*5+.5);
                        float3 tint=variant<.5?float3(.97,1.10,.97):
                            variant<1.5?float3(1.09,1.05,.91):
                            variant<2.5?float3(.94,.99,.96):
                            variant<3.5?float3(1.07,.97,.88):
                            variant<4.5?float3(1.02,1.09,.95):float3(.95,1.04,1.09);
                        float stripeAxis=variant<2.5?dot(local,float2(.8,.6)):dot(local,float2(-.6,.8));
                        float striped=(cos(stripeAxis*2.0+variant)-.10)*(.012+variant*.003);
                        float textureVariation=(near.g-.5)*(.055+variant*.012)+(fine.r-.5)*.035;
                        float pattern=textureVariation+striped*(1-smoothstep(.2,1.6,footprint));
                        rgb=lerp(rgb,rgb*tint*(1+pattern),smoothstep(-spread,spread,edge));
                    }
                }
                if(_Procedural>.5)
                {
                    // Coarse tiles use the same full-resolution watershed as
                    // the preview. The fine mesh carries local soil and trees.
                    float4 cover=tex2D(_WorldCover,p/1609344.0);
                    float distant=max(smoothstep(13000,34000,distanceToView),smoothstep(.50,1,input.color.b));
                    float landFraction=max(1-cover.r,.001);
                    float altitude=cover.b/landFraction;
                    float3 upland=lerp(float3(.34,.48,.25),float3(.56,.49,.37),smoothstep(.035,.53,altitude));
                    upland=lerp(upland,float3(.81,.81,.74),smoothstep(.60,.93,altitude));
                    float3 relief=upland*(.69+.62*cover.a);
                    // The ground camera sees the same material all the way to
                    // the horizon. Coarse tiles still need water and survey data.
                    rgb*=lerp(float3(1,1,1),float3(.54,.79,.57),input.color.g);
                    rgb=lerp(rgb,relief,_MapView*.78);
                    if(_Fertility>.5)
                    {
                        float dry=lerp(input.color.a,1-cover.r,distant);
                        float soil=lerp(input.color.r,cover.g,distant)/max(dry,.001);
                        rgb=lerp(rgb,SoilTint(soil),.81*saturate(dry*3));
                    }
                    if(_SmoothShores>.5)
                    {
                        // The zero crossing stays fixed as the ground mesh
                        // refines. Filter wet area once a pixel spans multiple
                        // samples, never blend the old binary atlas into a bank.
                        float shore=CountyShore(_ShoreDistance,p);
                        float aa=max(.05,.64*fwidth(shore));
                        float coverage=smoothstep(-aa,aa,shore);
                        float remote=smoothstep(240,720,footprint);
                        float area=CountySurfaceTexture(_WaterCoverage,p,dx,dz,1609344.0).r;
                        coverage=lerp(coverage,area,remote);

                        // Step 16 and coarser have no water mesh. On fine tiles
                        // let the physical sheet take over as the camera nears.
                        float regionWeight=max(step(.2,input.color.b),smoothstep(4000,9500,distanceToView));
                        float2 page=(input.world.xz-_CountyWaterMaskArea.xy)*_CountyWaterMaskArea.z;
                        if(_CountyWaterMaskEnabled>.5&&all(page>=0)&&all(page<1)&&
                            tex2Dlod(_CountyWaterMask,float4(page,0,0)).r>0)regionWeight=0;
                        float3 water=lerp(float3(.11,.35,.35),float3(.073,.26,.313),max(remote,smoothstep(0,8,shore)));
                        rgb=lerp(rgb,water,coverage*regionWeight);
                    }
                    else
                    {
                        float3 water=lerp(float3(.14,.42,.48),float3(.08,.27,.35),cover.a);
                        rgb=lerp(rgb,water,distant*smoothstep(.12,.74,cover.r));
                    }
                }
                float interval=distanceToView>23000?200:distanceToView>5000?50:10;
                float steps=input.world.y/interval;
                float lineDistance=min(frac(steps),1-frac(steps));
                float contour=1-smoothstep(0,clamp(fwidth(steps)*1.10,.009,.35),lineDistance);
                rgb=lerp(rgb,rgb*.52,contour*_Contours);
                return float4(rgb,1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
