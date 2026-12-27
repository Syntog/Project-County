// Private Windows ABI used by CountyCore. Only the immutable sampler crosses
// the process's managed/native boundary. No editor, viewport or world files.
#include "TL8/LabRegionField.cpp"
#include "TL8/LabHydrology.cpp"
#include "TL8/LabLandforms.cpp"
#include "TL8/LabGeology.cpp"
#include "TL8/LabRelief.cpp"
#include "TL8/LabWaterLayout.cpp"
#include "TL8/LabWorld.cpp"
#include "TL8/LabTerrain.cpp"
#include "TL8/LabForest.h"

namespace CountyLab
{
    constexpr double Span=402336., Half=Span*.5;
    // County's established sea datum and editable/saveable altitude range.
    constexpr double Datum=.22;
    float Altitude(double z){return float(std::clamp(z+Datum,-900.,38000.));}
    FVector2D Local(double east,double north){return {east-Half,Half-north};}

    // Reproduce the standalone 257x257 PCG Spatial Noise input without
    // requiring an Unreal viewport on a dedicated server or a preview thread.
    double Fraction(double v){return v-std::floor(v);}
    double Corner(double x,double y)
    {
        const double a=50.*Fraction(x*.3183099+.71),b=50.*Fraction(y*.3183099+.113);
        return 2.*Fraction(a*b*(a+b))-1.;
    }
    double Noise(double x,double y)
    {
        double result=0.,weight=.5;
        for(int octave=0;octave<6;++octave)
        {
            const double i=std::floor(x),j=std::floor(y);
            const double u=x-i,v=y-j;
            const double a=u*u*(3.-2.*u),b=v*v*(3.-2.*v);
            result+=weight*FMath::Lerp(FMath::Lerp(Corner(i,j),Corner(i+1.,j),a),
                FMath::Lerp(Corner(i,j+1.),Corner(i+1.,j+1.),a),b);
            weight*=.5;
            const double next=1.6*x-1.2*y;
            y=1.2*x+1.6*y;
            x=next;
        }
        return .5+.5*result;
    }
    auto RegionalField(int32 seed)
    {
        auto field=std::make_shared<FLabRegionField>();
        field->Seed=seed;
        // PCG component seed 42. Win64 draws the spatial offset in Z,Y,X order.
        FRandomStream rng(int32((uint32(seed)*196314165u+907633515u)^(42u*73148459u+453816763u)));
        rng.FRand();
        const double y=100000.*rng.FRand(),x=100000.*rng.FRand();
        constexpr int n=FLabRegionField::Side;
        field->Raw.SetNumUninitialized(n*n);
        for(int j=0;j<n;++j)
        for(int i=0;i<n;++i)
            field->Raw[i+j*n]=float(Noise(x+i/32.,y+j/32.));
        return field;
    }

    // Keep in sync with LabTerrainPoint in Core/LabTerrainField.cs.
    struct Point
    {
        float Ground,Stage,Slope,Moisture,Fertility,Cover,FlowX,FlowZ;
        int32 Water,Biome;
        uint32 Banks,Climate;
    };
    static_assert(sizeof(Point)==48);
    uint32 Layers(float a,float b,float c,float d)
    {
        auto byte=[](float v){return uint32(std::clamp(v,0.f,1.f)*255.f+.5f);};
        return byte(a)|(byte(b)<<8)|(byte(c)<<16)|(byte(d)<<24);
    }
    int32 WaterKind(const FLabTerrain& field,FVector2D p,double pitch,float bed,float stage,FVector2D& flow)
    {
        if(stage<=bed)return 0;
        if(stage<=float(Datum))return 1;
        flow=field.GeneratedWorld()->Hydrology->At(p+field.SurveyOrigin(),pitch,0.).Flow;
        return flow.SizeSquared()>0.?3:2;
    }
    Point Read(const FLabTerrain& field,FVector2D p,double pitch)
    {
        FLabSample s;
        if(pitch<=0.)s=field.Sample(p);
        else
        {
            double stage;
            const double h=field.PreviewHeight(p,{pitch,pitch},&stage);
            const double dx=(field.PreviewHeight(p+FVector2D(pitch,0.),pitch)-h)/pitch;
            const double dy=(field.PreviewHeight(p+FVector2D(0.,pitch),pitch)-h)/pitch;
            s=field.SampleKnown(p,h,std::sqrt(dx*dx+dy*dy),pitch,&stage);
        }
        const float ground=Altitude(s.Height),stage=Altitude(s.Water);
        FVector2D flow(0.,0.);
        const int kind=WaterKind(field,p,pitch,ground,stage,flow);
        const auto stand=Stand(field,s,p,pitch);
        const float sand=(s.Biome==ELabBiome::Dune?1.f-s.Mix:0.f)+(s.Secondary==ELabBiome::Dune?s.Mix:0.f);
        return {ground,stage,s.Slope,s.Moisture,s.Fertility,s.Cover,float(flow.X),float(-flow.Y),kind,int32(s.Biome),
            Layers(s.RockExposure,s.Sediment,s.Rapids,sand),
            Layers(stand.Cover,stand.Pine,s.Floodplain,s.Moisture)};
    }
}

#define LAB_API extern "C" __declspec(dllexport)
LAB_API FLabTerrain* CountyLabCreate(int region,int seed,int rivers,int lakes,int hills,int ocean,
    int relief,int ruggedness,int erosion,int moisture,int forest,int wetlands,int coast) noexcept
{
    try
    {
        if(region<0||region>=int(ELabRegion::Count))return nullptr;
        FLabDocument doc;
        auto& r=doc.Recipe;
        r.Width=CountyLab::Span;
        r.Region=ELabRegion(region);
        r.Seed=seed;
        r.PhysicalScale=r.Hybrid=r.SeededWater=r.TerrainHydrology=r.RegionalPCG=true;
        r.ReferenceStrength=100;
        r.LocalRelief=relief<=50?relief*8/5:80+(relief-50)*2/5;
        r.Rivers=rivers;
        r.Lakes=lakes;
        r.Hills=hills;
        r.Ocean=ocean;
        r.Roughness=ruggedness;
        r.Erosion=erosion;
        r.Moisture=moisture;
        r.Forest=forest;
        r.Wetlands=wetlands;
        r.CoastComplexity=coast;
        doc.RegionField=CountyLab::RegionalField(seed);
        auto field=std::make_unique<FLabTerrain>(doc);
        if(!field->HasWatershed()||!field->GeneratedWorld())return nullptr;
        return field.release();
    }
    catch(...){return nullptr;}
}
LAB_API void CountyLabDestroy(FLabTerrain* field) noexcept {delete field;}
LAB_API int32 CountyLabPlantRow(const FLabTerrain* field,int32 layer,int32 start,int32 row,
    int32 stride,double pitch,float fade,CountyLab::Plant* sites,int32 count) noexcept
{
    using namespace LabForest;
    const auto rules=CountyLab::Scatter(*field);
    const int32 amounts[]={rules.Trees,rules.Stones,rules.Understory,rules.Debris,rules.Grass};
    if(layer<0||layer>=int32(UE_ARRAY_COUNT(amounts))||stride<1)return 0;
    const int32 seed=rules.Seed+layer*3491;
    int32 accepted=0;
    for(int32 col=start;col<start+count;++col)
    {
        // Descend to one existing site per block. The chosen child stays
        // put when a closer view reveals the other three.
        int32 x=col*stride,y=row*stride;
        for(int32 block=stride;block>1;block/=2)
        {
            const uint32 choice=TreeHash(x/block,y/block,seed)&3u;
            x+=int32(choice&1u)*(block/2);
            y+=int32(choice>>1)*(block/2);
        }
        auto site=TreeSite(x,y,seed);
        const auto h=site.Seed;
        const auto p=site.P*(pitch/TreePitch);
        if(std::abs(p.X)>=CountyLab::Half||std::abs(p.Y)>=CountyLab::Half)continue;
        const auto s=field->Sample(p);
        if(s.Wet()||s.Slope>rules.SlopeLimit*.015f||s.Height-s.Water<=.02+.3*s.Slope)continue;
        const auto stand=Describe(s,p,rules,1.);
        const auto biome=TreeRoll(h,5)<s.Mix?s.Secondary:s.Biome;
        const float probability=layer==0?Coverage(s,stand,rules):
            Suitability(layer,biome,s,stand,rules,false)*amounts[layer]*.017f*fade;
        if(!Occupied(h,probability))continue;
        const auto* family=Family(layer,field->WorldRegion(),biome,s,stand,TreeRoll(h,21),false);
        const int32 slot=((family[0]-'A')*8+(family[2]-'1'))*2+int32((h>>10)&1);
        const float size=layer==0?TreeScale(h,stand,rules):layer==4?
            .62f+.24f*s.Fertility+.27f*TreeRoll(h,22):.78f+.40f*TreeRoll(h,22);
        sites[accepted++]={p.X+CountyLab::Half,CountyLab::Half-p.Y,CountyLab::Altitude(s.Height),
            size*(1.f+(TreeRoll(h,46)-.5f)*rules.Variation*.01f),
            layer==0?TreeWidth(h,stand):1.f,360.f*TreeRoll(h,29),slot,h};
    }
    return accepted;
}
LAB_API float CountyLabHeight(const FLabTerrain* field,double x,double z,float* level,int32* kind) noexcept
{
    double stage;
    const auto p=CountyLab::Local(x,z);
    const float bed=CountyLab::Altitude(field->PreviewHeight(p,FVector2D::ZeroVector,&stage));
    *level=CountyLab::Altitude(stage);
    FVector2D flow;
    *kind=CountyLab::WaterKind(*field,p,0.,bed,*level,flow);
    return bed;
}
LAB_API void CountyLabSample(const FLabTerrain* field,double x,double z,double pitch,CountyLab::Point* result) noexcept
{
    *result=CountyLab::Read(*field,CountyLab::Local(x,z),pitch);
}
LAB_API void CountyLabRow(const FLabTerrain* field,double x,double z,double step,double pitch,
    CountyLab::Point* points,int count) noexcept
{
    for(int i=0;i<count;++i)
        points[i]=CountyLab::Read(*field,CountyLab::Local(x+step*i,z),pitch);
}

// Draw the same analytic reaches into the county cartographic mask. The
// antialiased minimum width only affects the overview and survey search.
// Ground, water tests and construction always use physical widths.
LAB_API void CountyLabChannels(const FLabTerrain* field,uint8* pixels,int size) noexcept
{
    using namespace CountyLab;
    const auto& hydro=*field->GeneratedWorld()->Hydrology;
    const double scale=size/Span,unit=hydro.CellSize*scale;
    const double centre=(hydro.GridSide-1)*.5;
    const auto origin=field->SurveyOrigin();
    for(const auto& reach:hydro.Reaches)
    {
        const FVector2D a=(reach.Start-FVector2D(centre,centre))*hydro.CellSize-origin;
        const double x=(Half+a.X)*scale-.5,z=(Half-a.Y)*scale-.5;
        const double dx=reach.Delta.X*unit,dz=-reach.Delta.Y*unit;
        const double bound=2.+(reach.Width+std::max(0.,reach.WidthDelta))*unit;
        const int lowX=std::max(0,int(std::floor(x+std::min(0.,dx)-bound)));
        const int highX=std::min(size-1,int(std::ceil(x+std::max(0.,dx)+bound)));
        const int lowZ=std::max(0,int(std::floor(z+std::min(0.,dz)-bound)));
        const int highZ=std::min(size-1,int(std::ceil(z+std::max(0.,dz)+bound)));
        if(lowX>highX||lowZ>highZ)continue;
        for(int j=lowZ;j<=highZ;++j)
        for(int i=lowX;i<=highX;++i)
        {
            const double t=std::clamp(((i-x)*dx+(j-z)*dz)*reach.InverseLength2/(unit*unit),0.,1.);
            const double width=std::max(.75,(reach.Width+t*reach.WidthDelta)*unit);
            const double gap=width-std::hypot(i-x-dx*t,j-z-dz*t);
            auto& pixel=pixels[j*size+i];
            pixel=std::max(pixel,uint8(std::clamp(128.+32.*gap,0.,255.)));
        }
    }
}
