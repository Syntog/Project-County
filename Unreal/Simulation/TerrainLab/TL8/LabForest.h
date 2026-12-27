#pragma once
#include "LabTerrain.h"

// Standalone TL8 LabForest.cpp. The simulation uses the same distribution,
// layer suitability and family selection without depending on the viewport.
namespace LabForest
{
struct FStand { float Cover=0.f, Age=0.f, Pine=0.f, Patchiness=0.f; };
struct FLabSite { FVector2D P; uint32 Seed; };
constexpr double TreePitch=8.;
namespace
{
    float Unit(double Value) { return float(FMath::Clamp(Value, 0., 1.)); }
    float Ramp(double A, double B, double Value)
    {
        const float T = Unit((Value - A) / (B - A));
        return T * T * (3.f - 2.f * T);
    }
    uint32 Mix(uint32 N)
    {
        N = (N ^ (N >> 16)) * 0x7feb352du;
        N = (N ^ (N >> 15)) * 0x846ca68bu;
        return N ^ (N >> 16);
    }
    double Random(uint32 N) { return (Mix(N) >> 8) / 16777216.; }
    float Weight(const FLabSample& S, ELabBiome B)
    {
        return (S.Biome == B ? 1.f-S.Mix : 0.f) + (S.Secondary == B ? S.Mix : 0.f);
    }
}

float TreeRoll(uint32 Hash,uint32 Salt)
{
    return float(Random(Hash+Salt));
}

static uint32 TreeHash(int32 X,int32 Y,int32 Seed)
{
    // Preserve both signed axes through the final permutation. XORing two
    // multiplied coordinates would give many mirrored cells the same seed.
    // These 14 bits per axis are unique across a 131 km window at this pitch.
    const uint32 Col=uint32(X),Row=uint32(Y);
    const uint32 Cell=(Col&0x3fffu)|((Row&0x3fffu)<<14);
    const uint32 Tile=Mix((Col>>14)*0x71553181u^(Row>>14)*0xad83c3a1u);
    return Mix(Mix(uint32(Seed))^Cell^(Tile<<28));
}

static FLabSite JitteredSite(int32 X,int32 Y,uint32 H)
{
    // Bounded jitter leaves at least 4.64 m between adjacent trunk centres.
    const FVector2D P(X+.29+.42*Random(H+1),Y+.29+.42*Random(H+2));
    return {P*TreePitch,H};
}

FLabSite TreeSite(int32 X,int32 Y,int32 Seed)
{
    return JitteredSite(X,Y,TreeHash(X,Y,Seed));
}

float TreeScale(uint32 Hash,const FStand& Stand,const FLabScatter& Rules)
{
    return (.5f+Rules.Size*.01f)*(.66f+.50f*Stand.Age+.16f*TreeRoll(Hash,22));
}

float TreeWidth(uint32 Hash,const FStand& Stand)
{
    return .83f+.22f*Stand.Age+.27f*TreeRoll(Hash,23);
}

bool Occupied(uint32 Hash,float Cover)
{
    return Cover>0.f&&TreeRoll(Hash,13)<Cover;
}

FStand Describe(const FLabSample& S, FVector2D P, const FLabScatter& Rules, double Footprint)
{
    FStand Stand;
    if (S.Wet() || S.Exclusion >= .999f) return Stand;
    const float Conifer = Weight(S, ELabBiome::Pine);
    const float Wood = Conifer + Weight(S, ELabBiome::Forest);
    Stand.Pine = Conifer / FMath::Max(Wood, .001f);
    // The seed changes the woodland boundary in map space. Fade frequencies
    // smaller than the sampled ground cells so distant hills don't sparkle.
    const FVector2D Origin(double(Mix(uint32(Rules.Seed)) & 65535u),
        double(Mix(uint32(Rules.Seed) + 70u) & 65535u));
    const FVector2D Q = P + Origin;
    const float Broad = FMath::PerlinNoise2D(Q / 183.);
    const float StandNoise = Footprint < 70. ? FMath::PerlinNoise2D(Q / 51.) * (1.f-Ramp(15.,70.,Footprint)) : 0.f;
    const float Gap = Footprint < 21. ? FMath::PerlinNoise2D(Q / 13.) * (1.f-Ramp(4.,21.,Footprint)) : 0.f;
    Stand.Patchiness = Unit(.54 + Broad*.53 + StandNoise*.98 + Gap*.31);
    Stand.Age = Unit(.38 + .38*S.Fertility + .32*Broad - .55*StandNoise + .08*Gap);
    const float Cluster = FMath::Lerp(1.f, .26f + 1.16f*Ramp(.12,.76,Stand.Patchiness), Rules.Clusters*.01f);
    const float Rock = Rules.Filters ? 1.f - .76f*S.RockExposure : 1.f;
    // River banks support narrow galleries of hardwoods even in open grassland.
    const float Gallery = S.Floodplain * Ramp(.38,.8,S.Moisture) * (.21f + .23f*S.Drainage);
    const float Habitat = FMath::Max(S.Cover, Wood*.87f + Gallery*(1.f-Wood));
    // Treeline follows the climate of the stand. A small shift from local
    // noise prevents an artificial horizontal stripe along mountain slopes.
    const double Treeline=2200.+270.*Stand.Pine+240.*Broad;
    const float Alpine=1.f-Ramp(Treeline-480.,Treeline+180.,S.Height);
    const double Limit=Rules.SlopeLimit*.015;
    const float Grade=1.f-.58f*Ramp(.46*Limit,FMath::Max(.001,Limit),S.Slope);
    Stand.Cover = Unit(Habitat*(1.-S.Exclusion)*Rock*Cluster*Alpine*Grade);
    if (!Rules.Filters)
        Stand.Cover=Unit(.68*(1.-S.Exclusion)*FMath::Lerp(1.f,.48f+.98f*Stand.Patchiness,Rules.Clusters*.01f));
    else if (S.Slope > Limit) Stand.Cover=0.f;
    return Stand;
}

float Coverage(const FLabSample& S,const FStand& Stand,const FLabScatter& Rules)
{
    // A whole metre of roots downhill from the trunk needs dry soil.
    // Use the same field derivative as the site test, independent of LOD.
    constexpr double RootRadius=1.;
    if(!Rules.Details||Rules.Trees<=0||S.Wet()||S.Height-S.Water<=.02+RootRadius*S.Slope||S.Exclusion>=.999f||
        (Rules.Filters&&S.Slope>Rules.SlopeLimit*.015f))return 0.f;
    return Unit(Stand.Cover*Rules.Trees*.017);
}

float Suitability(int32 Layer, ELabBiome Habitat, const FLabSample& S, const FStand& Stand,
    const FLabScatter& Rules, bool Child)
{
    // Cover already includes clustering, rock and the exclusion brush.
    if (Layer == 0) return Stand.Cover;
    const float Patch = FMath::Lerp(1.f,.48f+.98f*Stand.Patchiness,Rules.Clusters*.01f);
    if (!Rules.Filters) return .68f*Patch*(1.f-S.Exclusion);
    const float Stony = FMath::Max(S.RockExposure,Habitat==ELabBiome::Rock ? .9f : 0.f);
    const float Bank = FMath::Max(S.Floodplain,1.f-Ramp(.45,2.5,S.Height-S.Water));
    float Score;
    switch (Layer)
    {
        case 1: // Talus, freshly exposed outcrops and scoured gravel banks
            Score = .041f + .72f*Stony + .23f*Ramp(.21,.87,S.Slope) +
                Bank*(.14f+.27f*S.Drainage+.34f*S.Rapids) + .09f*S.Sediment;
            break;
        case 2: // Young stems in canopy gaps and shrubs in wet soil
            Score = (.09f + .28f*S.Moisture + .54f*Stand.Cover + .25f*Bank +
                (Child ? .20f : 0.f))*(1.f-.81f*Stony);
            break;
        case 3: // Older stands accumulate fallen wood. Floods strand debris.
            Score = .016f + Stand.Cover*(.22f+.47f*Stand.Age) + Bank*(.14f+.29f*S.Sediment) +
                (Child ? .16f : 0.f);
            break;
        default: // Grass gives way to ferns and leaf litter in deep shade.
            Score = (.68f+.36f*S.Fertility+.22f*S.Moisture-.42f*Stand.Cover)*(1.f-.87f*Stony);
            if (Habitat==ELabBiome::Dune) Score *= .53f;
            break;
    }
    return Unit(Score*Patch*(1.-S.Exclusion));
}

const TCHAR* Family(int32 Layer, ELabRegion Region, ELabBiome Habitat, const FLabSample& S,
    const FStand& Stand, float R, bool Child)
{
    const bool Wet = Habitat == ELabBiome::Wetland || S.Floodplain > .52f;
    const bool Pine = Habitat == ELabBiome::Pine;
    const bool Sand = Habitat == ELabBiome::Dune;
    const bool Stony = Habitat == ELabBiome::Rock || S.RockExposure > .56f;
    const bool Island = Region == ELabRegion::Islands;
    const bool Orchard = Habitat == ELabBiome::Orchard;
    const double Freeboard=S.Height-S.Water;
    const bool Shore = Freeboard < 2.6 && (Sand || Region == ELabRegion::Coastal || Island);
    switch (Layer)
    {
        case 0:
            if (Orchard) return TEXT("A08");
            if (Island) return Shore || R < .37f ? TEXT("B06") : TEXT("B07");
            if (Wet || (Freeboard < 2. && S.Moisture > .6f))
                return R < .28f ? TEXT("A04") : R < .56f ? TEXT("A05") :
                    R < .82f ? TEXT("A06") : TEXT("B08");
            if (Sand || Shore) return TEXT("B05");
            if (Pine) return Stony || S.Height > 1450. ? TEXT("B03") :
                R < .42f ? TEXT("B01") : R < .89f ? TEXT("B02") : TEXT("B04");
            if (S.Moisture < .36f && R < .52f) return TEXT("B04");
            if (Stand.Age < .4f || R < .16f) return TEXT("A03");
            return R < .54f ? TEXT("A01") : R < .88f ? TEXT("A02") : TEXT("A07");
        case 1:
            if (Shore && !Child && R < .22f) return TEXT("E08");
            if (Wet || Freeboard < 1.4) return R < .68f ? TEXT("E01") : TEXT("E02");
            if (Island && R < .7f) return TEXT("E05");
            if (Sand || S.Sediment > .52f) return TEXT("E04");
            if (Stony && !Child && S.Slope > .42f && R < .27f) return TEXT("E07");
            return R < .28f ? TEXT("E02") : R < .72f ? TEXT("E03") : TEXT("E06");
        case 2:
            if (Island && !Sand) return TEXT("C08");
            if (Wet) return TEXT("C03");
            if (Sand || S.Moisture < .34f) return TEXT("C05");
            if (Orchard) return TEXT("C06");
            if (Stony || (Pine && R < .33f)) return TEXT("C04");
            if (Child || R < .48f) return Pine ? TEXT("C02") : TEXT("C01");
            return TEXT("C07");
        case 3:
            if (Wet || Shore || Freeboard < 1.2) return TEXT("D08");
            if (Orchard) return R < .46f ? TEXT("D04") : TEXT("D07");
            if (Child && R < .32f) return TEXT("D03");
            if (S.Moisture > .58f && R < .36f) return TEXT("D06");
            return R < .13f ? TEXT("D01") : R < .27f ? TEXT("D02") : R < .44f ?
                TEXT("D03") : R < .73f ? TEXT("D05") : R < .89f ? TEXT("D07") : TEXT("F08");
        default:
            if (Shore && R < .33f) return TEXT("F07");
            if (Sand) return TEXT("F06");
            if (Wet || S.Moisture > .85f) return R < .31f ? TEXT("F04") : TEXT("F05");
            if (Stand.Cover > .45f && R < .57f) return R < .32f ? TEXT("F08") : TEXT("C07");
            return R < .22f && S.Fertility > .4f ? TEXT("F03") : R < .5f ? TEXT("F02") : TEXT("F01");
    }
}
}

namespace CountyLab
{
    inline FLabScatter Scatter(const FLabTerrain& Field)
    {
        FLabScatter Rules;
        Rules.Seed^=Field.WorldSeed()*17;
        return Rules;
    }

    // Ground shading and the trunk lattice share the same plant ecology.
    inline LabForest::FStand Stand(const FLabTerrain& Field,const FLabSample& S,FVector2D P,double Pitch)
    {
        const auto Rules=Scatter(Field);
        auto Result=LabForest::Describe(S,P,Rules,Pitch);
        Result.Cover=LabForest::Coverage(S,Result,Rules);
        return Result;
    }

    // Kept separate from the terrain grid. Only occupied sites are transferred
    // to the game, which applies roads, towns, farms and simulation water.
    struct Plant
    {
        double East,North;
        float Ground,Scale,Spread,Turn;
        int32 Slot;
        uint32 Seed;
    };
    static_assert(sizeof(Plant)==40);
}
