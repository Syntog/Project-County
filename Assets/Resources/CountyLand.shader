Shader "County/Land"
{
    Properties
    {
        _Contours("Contours", Float) = 0
        _Detail("Surface detail", 2D) = "gray" {}
        _SeaLevel("Sea level", Float) = 0
        _Procedural("Generated world", Float) = 0
        [HideInInspector] _MapExtent("Map width (metres)", Float) = 804672
        _MapView("Overhead map tint", Float) = 0
        _HighPeaks("Extended mountain relief", Float) = 0
        _Alpine("Slope-based mountain materials", Float) = 0
        [HideInInspector] _Progressive("Progressive terrain", Float) = 0
        [HideInInspector] _FineSurface("Close surface grain", Float) = 1
        [HideInInspector] _Valleys("Eroded banks", Float) = 0
        [HideInInspector] _TerrainRange("Terrain range", Float) = 0
        [HideInInspector] _ReliefOffset("Surface coordinates", Vector) = (0,0,0,0)
        _Fertility("Soil fertility", Float) = 0
        [HideInInspector] _Survey("Land suitability", Float) = 0
        [HideInInspector] _SurveyAtlas("Regional suitability", 2D) = "black" {}
        [HideInInspector] _ActivityPages("Activity pages", 2D) = "black" {}
        [HideInInspector] _ActivityAtlas("Property and area activity", 2D) = "black" {}
        [HideInInspector] _ActivityLayout("Activity layout", Vector) = (0,0,0,0)
        [HideInInspector] _SurveyAreaWeight("Area weight", Float) = 0
        [HideInInspector] _SurveyDetail("Local suitability", 2D) = "black" {}
        [HideInInspector] _SurveyPrevious("Previous local suitability", 2D) = "black" {}
        _WorldCover("Water, soil, altitude and relief", 2D) = "black" {}
        _SmoothShores("Use signed shorelines", Float) = 0
        _ShoreDistance("Shore distance", 2D) = "black" {}
        [HideInInspector] _CountyStreamGrid("Stream offsets", 2D) = "black" {}
        [HideInInspector] _CountyStreamSegments("Stream endpoints", 2D) = "black" {}
        [HideInInspector] _CountyStreamLayout("Stream data layout", Vector) = (0,0,0,0)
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
            #pragma multi_compile_local __ COUNTY_CITY_PHASES
            #pragma target 4.5 COUNTY_CITY_PHASES
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "../Shaders/ForestShadow.cginc"
            #include "../Shaders/SurfaceSampling.cginc"
            #include "../Shaders/GroundCover.cginc"
            #include "../Shaders/SurveyActivity.cginc"
            float _Contours, _SeaLevel, _Procedural, _Fertility, _MapView, _HighPeaks;
            float _CountyDiagnosticMode, _CountyFarmSegmentRange, _Alpine, _Progressive, _Valleys;
            float4 _ReliefOffset;
            float _TerrainRange, _FineSurface;
            float4 _CountyLandOrigin, _CountyDiagnosticTile, _CountyFarmGrid, _CountyCityGrid;
            sampler2D _Detail, _CountyFarmMask, _CountyFarmEdges, _CountyCityMask, _WorldCover;
            float _SmoothShores, _CountyWaterMaskEnabled;
            float2 _CountyWaterOverlay;
            float4 _CountyWaterMaskArea;
            sampler2D _ShoreDistance, _WaterCoverage, _CountyWaterMask;
            float4 _WaterCoverage_TexelSize;
            sampler2D _SurveyAtlas, _SurveyDetail, _SurveyPrevious;
            float _Survey, _SurveyBlend, _SurveyLocal, _SurveyAreaWeight;
            float4 _SurveyWindow, _SurveyOldWindow, _SurveyStop0, _SurveyStop1, _SurveyStop2, _SurveyStop3, _SurveyStop4;
            float LocalSurvey(sampler2D field,float4 window,float2 p,float regional)
            {
                float2 delta=(p-window.xy)*window.z;
                float weight=window.w*(1-smoothstep(.39,.49,max(abs(delta.x),abs(delta.y))));
                float2 sampleRG=tex2Dlod(field,float4(delta+.5,0,0)).rg;
                return regional*(1-weight*sampleRG.g)+weight*sampleRG.r;
            }
            float3 SurveyTint(float score)
            {
                float s=saturate(score)*4;
                float3 tint=lerp(_SurveyStop0.rgb,_SurveyStop1.rgb,saturate(s));
                tint=lerp(tint,_SurveyStop2.rgb,saturate(s-1));
                tint=lerp(tint,_SurveyStop3.rgb,saturate(s-2));
                return lerp(tint,_SurveyStop4.rgb,saturate(s-3));
            }
            #if defined(COUNTY_CITY_PHASES)
            #include "../Shaders/CityPhases.cginc"
            #endif
            struct App {
                float4 vertex:POSITION; float3 normal:NORMAL; fixed4 color:COLOR; float2 blend:TEXCOORD1;
                float4 cover:TEXCOORD2; float3 work:TEXCOORD3;
            };
            struct Varying {
                float4 position:SV_POSITION; float3 world:TEXCOORD0; half3 normal:TEXCOORD1; fixed4 color:COLOR;
                half4 cover:TEXCOORD2; half3 work:TEXCOORD3;
            };
            Varying vert(App input)
            {
                Varying output;
                input.vertex.y+=input.blend.x*smoothstep(.78,1,_TerrainRange*input.blend.y);
                output.position=UnityObjectToClipPos(input.vertex);
                output.world=mul(unity_ObjectToWorld,input.vertex).xyz;
                // Terrain tiles only translate. Preserve interpolated edge
                // normals until the fragment stage on a mixed-resolution seam.
                output.normal=_Progressive>.5?input.normal:UnityObjectToWorldNormal(input.normal);
                output.color=input.color;
                // Missing mesh UVs can read as (0,0,0,1) on graphics APIs.
                output.cover=input.color.b<.375?input.cover:0;
                output.work=input.color.b<.20?input.work:0;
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
            // Project onto the three world planes. Vertical faces retain their
            // grain, and each projection filters along its own screen footprint.
            float3 RockSample(float3 p,float3 dx,float3 dy,float3 weights)
            {
                return tex2Dgrad(_Detail,p.zy,dx.zy,dy.zy).rgb*weights.x+
                       tex2Dgrad(_Detail,p.xz,dx.xz,dy.xz).rgb*weights.y+
                       tex2Dgrad(_Detail,p.xy,dx.xy,dy.xy).rgb*weights.z;
            }

            float3 AlpineSurface(float3 p,float2 local,float3 n,float3 grass,float3 sun,
                                 out float light,out float meadow)
            {
                // Use the terrain normal at every zoom. 1-cos(angle) runs
                // from .039 at 16 degrees to .357 at 50 degrees.
                float slope=1-saturate(n.y);
                float high=smoothstep(1200,6100,p.y);
                float sunlit=saturate(dot(n,sun));
                float ridge=max(high,smoothstep(.015,.32,slope));
                light=lerp(.70+.31*sunlit,.44+.59*sunlit,ridge);
                meadow=1;
                // Differentiate before the large atlas offset loses sub-metre detail.
                float3 finePos=float3(local.x,p.y,local.y);
                float3 dx=ddx(finePos),dy=ddy(finePos);
                float3 surface=grass;
                UNITY_BRANCH
                if(slope>=.015||p.y>=1200)
                {
                    float3 weights=n*n;
                    weights*=weights;
                    weights/=weights.x+weights.y+weights.z;
                    // Tilt the bedding planes and cross them with finer joints.
                    // The smallest projection repeats within the 256 m local origin.
                    float3 dip=float3(.28,1.85,-.16);
                    float3 beds=RockSample(float3(p.x,dot(p,dip),p.z)/23700,
                        float3(dx.x,dot(dx,dip),dx.z)/23700,float3(dy.x,dot(dy,dip),dy.z)/23700,weights);
                    float3 block=RockSample(p/2100,dx/2100,dy/2100,weights);
                    float3 grit=RockSample(finePos/64,dx/64,dy/64,weights);
                    float mineral=(beds.r-.5)*.86+(block.g-.5)*.58+(grit.b-.5)*.35;
                    float joint=beds.g-.46+(block.r-.5)*.45+(grit.g-.5)*.20;
                    float fracture=1-smoothstep(.006,.045,abs(joint));
                    float lip=1-smoothstep(.0,.041,abs(joint-.055));
                    float3 stone=lerp(float3(.27,.31,.34),float3(.66,.66,.62),saturate(.54+mineral*1.35));
                    stone*=1-.21*fracture+.12*lip+.29*(grit.r-.5)+.17*(block.b-.5);

                    // Pale alpine turf survives on benches. Broken stone and moss
                    // interrupt the edge of the outcrops before bare cliffs begin.
                    float uneven=smoothstep(.015,.14,slope)*mineral;
                    float cliffs=smoothstep(.036,.36,slope+uneven*.19);
                    float scree=smoothstep(4000,10400,p.y+mineral*3100);
                    float exposed=lerp(cliffs,1,scree);
                    float3 turf=lerp(grass,grass*float3(.95,.94,1.04)+float3(.07,.04,.065),high);
                    float moss=(1-high)*(1-cliffs)*smoothstep(.35,.73,block.r);
                    stone=lerp(stone,turf,.45*moss);

                    // Snow settles in cool pockets and sheds from steep faces.
                    float shelter=.5-dot(n.xz,sun.xz);
                    float drift=(beds.b-.5)*3300+(block.g-.5)*1900+(grit.g-.5)*540;
                    float pack=smoothstep(6200,13900,p.y+drift+(shelter-.5)*1950);
                    float retention=smoothstep(.61,.95,n.y+mineral*.20);
                    float snow=pack*retention;
                    float3 ice=lerp(float3(.74,.83,.91),float3(.96,.98,.99),.26+.74*sunlit);
                    ice*=1+.09*(beds.r-.5)+.065*(grit.b-.5);
                    meadow=(1-exposed)*(1-snow);
                    surface=lerp(lerp(turf,stone,exposed),ice,snow);
                }
                return surface;
            }

            fixed4 frag(Varying input):SV_Target
            {
                if(_CountyDiagnosticMode>.5)
                {
                    float light=.42+.34*saturate(dot(normalize(input.normal),normalize(float3(-.55,.79,.32))));
                    if(_CountyDiagnosticMode<1.5&&_CountyDiagnosticTile.x>0)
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
                    return float4(float3(.30,.34,.38)*light,1);
                }
                float distanceToView=length(_WorldSpaceCameraPos-input.world);
                float3 sun=normalize(float3(-.55,.79,.32));

                float2 p=input.world.xz+_CountyLandOrigin.xy;
                float2 local=input.world.xz+_CountyLandOrigin.zw+_ReliefOffset.xy;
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
                float4 near=CountySurfaceTexture(_Detail,local,dx,dz,16);
                float4 fine=CountySurfaceTexture(_Detail,local,dx,dz,2);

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
                float wetSand=(1-smoothstep(1.5,9,input.world.y-_SeaLevel))*geometry;
                float3 sand=float3(.70,.64,.48)*(1+grain+(broad.b-.5)*.22);
                float meadow=1;
                float3 highland;
                if(_Alpine>.5)
                {
                    highland=AlpineSurface(float3(p.x,input.world.y,p.y),local,normalize(input.normal),
                        grass,sun,light,meadow);
                    wetSand*=meadow;
                }
                else
                {
                    float stone=saturate(.48+(broad.g-.5)*.34+(near.g-.5)*.30+(fine.b-.5)*.22);
                    float3 rock=lerp(float3(.29,.27,.24),float3(.58,.52,.43),stone);
                    float exposed=saturate((.93-normal.y)*3.7+(landscape.g-.58)*.27);
                    float strata=(district.g-.5)*.53+(landscape.r-.5)*.36+(region.b-.5)*.24;
                    rock*=1+mountain*strata;
                    highland=lerp(grass,rock,max(exposed,mountain));
                    float snow=mountain*smoothstep(8300,20700,input.world.y+strata*4900)
                        *smoothstep(.43,.91,normal.y+strata*.35+(broad.r-.5)*.15);
                    highland=lerp(highland,float3(.85,.90,.94)*(1+.35*grain+strata*.32),snow);
                }
                float occupied=0;
                float worked=max(input.work.x,max(input.work.y,input.work.z));
                if(_Progressive>.5)
                {
                    // Draw out small grades on farmland without exaggerating
                    // the geometry underneath vehicles, buildings or water.
                    float3 n=normalize(input.normal);
                    float gentle=1-smoothstep(.065,.40,length(n.xz));
                    float roll=dot(n.xz,sun.xz);
                    float field=(1-smoothstep(2000,12500,distanceToView))*(1-smoothstep(5,21,footprint));
                    light*=1+clamp(roll*4.6,-.19,.19)*gentle*field;
                    float material=(1-smoothstep(3500,11000,distanceToView))*(1-smoothstep(4,13,footprint));
                    UNITY_BRANCH
                    if(material>0)
                    {
                        float3 layered=CountyGround(highland,n,input.cover,input.work,input.color.g,
                            float3(local.x,input.world.y,local.y),broad,near,fine,footprint,distanceToView,meadow,_FineSurface);
                        highland=lerp(highland,layered,material);
                        wetSand*=1-material*worked;
                    }

                    // Use the same filtered surface in every tile. The world
                    // origin wraps at 256 m, a multiple of all three periods.
                    // Sub-grid roughness affects lighting only.
                    float ground=1-smoothstep(.34,2.8,footprint);
                    float closeUp=1-smoothstep(.034,.32,footprint);
                    float2 relief=(broad.rg-.5)*.42*field+(near.gr-.5)*.54*ground+(fine.rg-.5)*.63*closeUp*_FineSurface;
                    relief*=1-smoothstep(.06,.65,input.work.z);
                    float3 micro=normalize(n+float3(relief.x,0,relief.y));
                    light+=.75*(saturate(dot(micro,sun))-saturate(dot(n,sun)));
                }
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
                        if(field.a>.875)
                        {
                            float3 leafLitter=float3(.46,.39,.28)*(1+grain+(broad.g-.5)*.17);
                            cover=lerp(rgb/light,leafLitter,.62);
                        }
                        else
                        {
                            float angle=field.b*6.2831853-3.14159265;
                            float2 alongRow=float2(cos(angle),sin(angle));
                            float acrossRow=dot(p,float2(-alongRow.y,alongRow.x));
                            if(field.a>.625)
                            {
                                // Match the 12 m orchard grid across tile seams, cuts
                                // and close-up tree meshes. Keep a shadow in each row.
                                float2 delta=(frac(float2(dot(p,alongRow),acrossRow)/12+.5)-.5)*12;
                                float aa=clamp(footprint*.55,.08,2.3);
                                float rows=1-smoothstep(2.3-aa,2.9+aa,abs(delta.y));
                                float tree=1-smoothstep(2.1-aa,2.5+aa,length(delta));
                                float detail=1-smoothstep(2,8,footprint);
                                cover=lerp(float3(.41,.52,.24),float3(.48,.55,.26),field.g);
                                cover=lerp(cover,float3(.35,.32,.18),lerp(.35,rows*.74,detail));
                                cover=lerp(cover,float3(.12,.28,.10),lerp(.15,tree,detail));
                            }
                            else if(field.a<.375)
                            {
                                float hay=cos(acrossRow*.34)*(1-smoothstep(2.5,8,footprint));
                                cover=lerp(float3(.31,.52,.21),float3(.60,.66,.31),field.g);
                                cover*=1+hay*.054+(landscape.r-.5)*.23+grain*.45;
                            }
                            else
                            {
                                float row=acrossRow*.74;
                                float rowDetail=1-smoothstep(.17,.66,footprint*.74);
                                float furrow=smoothstep(-.72,.64,cos(row*6.2831853));
                                cover=lerp(float3(.60,.43,.19),float3(.82,.66,.32),field.g);
                                cover*=1+(furrow-.55)*rowDetail*.36;
                            }
                            cover*=1+(near.r-.5)*.19+(broad.g-.5)*.15;
                        }
                        float borderWidth=clamp(footprint*.50,.35,1.7);
                        float headland=1-smoothstep(3,10,footprint);
                        float planted=smoothstep(1.35-borderWidth,1.35+borderWidth,border);
                        float crop=smoothstep(1.6,2.5+borderWidth,border);
                        occupied=smoothstep(-edgeFilter,edgeFilter,distanceToEdge)*lerp(1,planted,headland);
                        // Preserve field edges and rows. Allow only a slight
                        // value change where the field crosses a depression.
                        cover*=1-.095*input.cover.x;
                        rgb=lerp(rgb,lerp(soil,cover,lerp(1,crop,headland))*light,occupied);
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
                        occupied=max(occupied,smoothstep(-spread,spread,edge));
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
                #if defined(COUNTY_CITY_PHASES)
                if(_Procedural<=.5)rgb=CityPhaseTint(rgb,p,footprint);
                #endif
                if(_Procedural>.5)
                {
                    // Coarse tiles use the same full-resolution watershed as
                    // the preview. The fine mesh carries local soil and trees.
                    float4 cover=tex2D(_WorldCover,p/_MapExtent);
                    float distant=max(smoothstep(13000,34000,distanceToView),smoothstep(.50,1,input.color.b));
                    float landFraction=max(1-cover.r,.001);
                    float altitude=cover.b/landFraction;
                    float3 upland=lerp(float3(.34,.48,.25),float3(.56,.49,.37),smoothstep(.035,.53,altitude));
                    upland=lerp(upland,float3(.81,.81,.74),smoothstep(.60,.93,altitude));
                    if(_Alpine>.5)
                    {
                        // The overhead atlas stores compressed elevation.
                        upland=lerp(float3(.34,.48,.25),float3(.47,.55,.35),smoothstep(.20,.43,altitude));
                        upland=lerp(upland,float3(.52,.54,.55),smoothstep(.42,.64,altitude));
                        upland=lerp(upland,float3(.85,.89,.94),smoothstep(.52,.74,altitude));
                    }
                    float3 relief=upland*(.69+.62*cover.a);
                    // The ground camera sees the same material all the way to
                    // the horizon. Coarse tiles still need water and survey data.
                    float woods=input.color.g*meadow*(1-saturate(worked+occupied+input.cover.w));
                    float heightVariation=saturate(.48+(landscape.g-.5)*1.45+(broad.r-.5)*.62);
                    float3 crowns=lerp(float3(.14,.25,.145),float3(.29,.40,.19),heightVariation);
                    float canopy=smoothstep(850,3400,distanceToView)*_Progressive;
                    rgb=lerp(rgb,lerp(rgb*float3(.54,.79,.57),crowns*light,canopy*.88),woods);
                    rgb=lerp(rgb,relief,_MapView*.78);
                    #if defined(COUNTY_CITY_PHASES)
                    rgb=CityPhaseTint(rgb,p,footprint);
                    #else
                    UNITY_BRANCH
                    if(_Survey>.5)
                    {
                        float2 terrain=tex2D(_SurveyAtlas,p/_MapExtent).rg;
                        float baseline=saturate(terrain.r/max(.001,terrain.g));
                        float2 activity=SurveyActivity(p,footprint);
                        float area=lerp(baseline,1,activity.g);
                        float score=saturate(baseline+activity.r);
                        UNITY_BRANCH
                        if(_SurveyLocal>0 && _SurveyAreaWeight<1)
                        {
                            float local=LocalSurvey(_SurveyDetail,_SurveyWindow,p,score);
                            // Each finished texture has its own fixed world bounds.
                            // Blend the scores before applying the 50% tint once.
                            UNITY_BRANCH
                            if(_SurveyBlend<1)
                                local=lerp(LocalSurvey(_SurveyPrevious,_SurveyOldWindow,p,score),
                                    local,smoothstep(0,1,_SurveyBlend));
                            score=lerp(score,local,_SurveyLocal);
                        }
                        rgb=lerp(rgb,SurveyTint(lerp(score,area,_SurveyAreaWeight)),.5);
                    }
                    else if(_Fertility>.5)
                    {
                        float dry=lerp(input.color.a,1-cover.r,distant);
                        float soil=lerp(input.color.r,cover.g,distant)/max(dry,.001);
                        rgb=lerp(rgb,SoilTint(soil),.81*saturate(dry*3));
                    }
                    #endif
                    if(_SmoothShores>.5)
                    {
                        // The zero crossing stays fixed as the ground mesh
                        // refines. Filter wet area once a pixel spans multiple
                        // samples, never blend the old binary atlas into a bank.
                        float shore=CountyShore(_ShoreDistance,p);
                        float aa=max(.05,.64*fwidth(shore));
                        float coverage=smoothstep(-aa,aa,shore);
                        float remote=smoothstep(240,720,footprint);
                        float4 survey=CountySurfaceTexture(_WaterCoverage,p,dx,dz,_MapExtent);
                        float area=survey.r;
                        coverage=lerp(coverage,area,remote);

                        // Step 16 and coarser have no water mesh. On fine tiles
                        // let the physical sheet take over as the camera nears.
                        // Blue stores spacing in atlas cells. Step 8 is ~98 m
                        // and step 16 is ~196 m regardless of the map width.
                        float spacing=input.color.b*(_MapExtent*_WaterCoverage_TexelSize.x);
                        float regionWeight=max(step(150,spacing),smoothstep(4000,9500,distanceToView));
                        float2 page=(input.world.xz-_CountyWaterMaskArea.xy)*_CountyWaterMaskArea.z;
                        bool simulated=_CountyWaterMaskEnabled>.5&&all(page>=0)&&all(page<1)&&
                            tex2Dlod(_CountyWaterMask,float4(page,0,0)).r>0;
                        coverage*=simulated?0:regionWeight;
                        if(_CountyStreamLayout.x>0&&footprint<260)
                        {
                            float3 creek=CountyStream(p);
                            float mask=CountyStreamCoverage(creek.xy,footprint);
                            // Keep the channel continuous when it falls between
                            // mesh vertices. The water sheet draws over this tint.
                            float weight=max(regionWeight,1-smoothstep(.8,1.6,creek.y/max(1,spacing)));
                            // A simulated page owns edits. Only keep sub-cell
                            // streams on ground still at their original head.
                            if(simulated)weight=(1-smoothstep(5,10,creek.y))*
                                (1-smoothstep(.25,1.5,abs(input.world.y-creek.z)));
                            coverage=max(coverage,mask*weight);
                            shore=max(shore,creek.x/_CountyStreamLayout.w);
                        }
                        #if !defined(COUNTY_CITY_PHASES)
                        // A flat point bar exposes a broad fan of alluvium.
                        // Steeper faces show a thinner edge of darker earth.
                        if(_Valleys>.5&&(!simulated||(_CountyShelfScale>0&&survey.g>.01))&&
                            _Survey<.5&&_Fertility<.5&&_CountyWaterOverlay.y<.5)
                        {
                            float metres=max(0,-shore)*_CountyStreamLayout.w;
                            float cut=smoothstep(.035,.20,length(normal.xz));
                            float bar=saturate(.50+(broad.g-.5)*1.6+(landscape.g-.5)*1.1+grain);
                            float strip=lerp(7+29*bar,5+9*bar,cut);
                            float exposed=(1-smoothstep(strip*.24,strip,metres))*geometry;
                            exposed*=smoothstep(1,6,input.world.y-_SeaLevel);
                            exposed*=1-saturate(occupied+worked);
                            float3 sediment=lerp(float3(.72,.64,.47),float3(.43,.34,.25),cut);
                            sediment*=1-.32*(1-smoothstep(.4,4.2,metres))*input.cover.x;
                            sediment*=light*(1+grain+(broad.b-.5)*.21)*lerp(.68,1,smoothstep(0,5,metres));
                            if(!simulated)rgb=lerp(rgb,sediment,exposed*.86);
                            if(_CountyShelfScale>0&&survey.g>.01)
                            {
                                float rock=saturate((survey.g-.25)*1.3333);
                                float marsh=survey.b;
                                float mottling=(broad.b-.5)*.33+(landscape.g-.5)*.28+grain;
                                float width=(19+bar*22+marsh*27)*(1-.55*rock);
                                float fringe=(1-smoothstep(.24*width,width,metres))*geometry;
                                fringe*=smoothstep(.015,.24,survey.g)*(1-saturate(occupied+worked));
                                float3 sandbar=lerp(float3(.48,.405,.292),float3(.787,.713,.545),smoothstep(0,9,metres));
                                float reeds=smoothstep(.22,.80,marsh+mottling);
                                float3 tidal=lerp(sandbar,lerp(float3(.33,.30,.19),float3(.39,.46,.23),bar),reeds);
                                float3 ledge=lerp(float3(.247,.255,.242),float3(.465,.456,.42),bar);
                                float3 bank=lerp(tidal,ledge,saturate(rock*1.27+cut*.27));
                                rgb=lerp(rgb,bank*light*(1+mottling),fringe*(.92-.28*rock));
                            }
                        }
                        #endif
                        float3 water=lerp(float3(.11,.35,.35),float3(.073,.26,.313),max(remote,smoothstep(0,8,shore)));
                        if(_CountyShelfScale>0)
                        {
                            water=CountyShelfColor(survey);
                            // Fill sub-grid slivers between the triangulated
                            // bed and the exact bank. Simulation and graded
                            // surfaces continue to own their waterline.
                            if(!simulated&&survey.g>.01)
                                coverage=max(coverage,smoothstep(-aa,aa,shore)*(1-saturate(occupied+worked)));
                        }
                        // Regional tiles have no local water mesh. Carry the shoreline onto the atlas.
                        if(_CountyWaterOverlay.y>.5)
                            water=lerp(float3(.94,1,1),water,smoothstep(0,aa*3,abs(shore)));
                        rgb=lerp(rgb,water,coverage);
                    }
                    else
                    {
                        float3 water=lerp(float3(.14,.42,.48),float3(.08,.27,.35),cover.a);
                        rgb=lerp(rgb,water,distant*smoothstep(.12,.74,cover.r));
                    }
                }
                if(_Survey<.5&&_Fertility<.5&&_CountyWaterOverlay.y<.5)
                    rgb*=ForestGroundLight(input.world);
                if(_Contours>.5)
                {
                    // Use the mesh normal to make gentle grades readable alongside the lines.
                    // Steep terrain already has visible relief from its normal lighting.
                    float2 grade=normalize(input.normal).xz;
                    float relief=clamp(dot(grade,normalize(sun.xz))*5.5,-.14,.14);
                    float gentle=1-smoothstep(.04,.24,length(grade));
                    rgb*=1+relief*gentle*smoothstep(_SeaLevel+.25,_SeaLevel+2,input.world.y);

                    float interval=distanceToView>23000?200:distanceToView>5000?50:10;
                    float steps=input.world.y/interval;
                    float lineDistance=min(frac(steps),1-frac(steps));
                    // Size lines in screen pixels. A height-space minimum can tint
                    // whole flats, and subpixel contour intervals need to fade out.
                    float pixel=fwidth(input.world.y)/interval;
                    float contour=1-smoothstep(pixel*.25,max(pixel*1.25,1e-7),lineDistance);
                    contour*=step(1e-8,pixel)*(1-smoothstep(.16,.40,pixel));
                    rgb=lerp(rgb,rgb*.52,contour);
                }
                return float4(rgb,1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
