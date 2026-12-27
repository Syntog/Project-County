#pragma once

#include "../LabRuntime.h"

struct FLabRegionField;
struct FLabWorld;
constexpr int32 LabMaxWidth=1609344;

// Stored values have stable ordinals. All positions are in metres, +X east, +Y south.
enum class ELabRegion : uint8 { Coastal, Plains, Mountains, Hills, Lakes, Valley, Islands, Mixed, Count };
enum class ELabRiver : uint8 { Auto, Meandering, Braided, Canyon, Rapids, Delta, Count };
enum class ELabBiome : uint8 { Meadow, Forest, Pine, Wetland, Rock, Dune, Orchard, Count };
enum class ELabTool : uint8 { Explore, Raise, Lower, Level, Smooth, Paint, Exclude, Restore, Count };
enum class ELabMap : uint8 { Natural, Elevation, Slope, Moisture, Fertility, Biomes, Density, Count };

struct FLabRecipe
{
    int32 Seed = 360183;
    ELabRegion Region = ELabRegion::Valley;
    double Width = 8000.; // Square world, centred at (0,0).
    // Percentages, inclusive 0..100
    int32 Rivers=50, Lakes=50, Hills=50, Ocean=50, Erosion=50, Roughness=50;
    int32 Moisture=50, Forest=50, Wetlands=50, Blend=50;
    int32 CoastComplexity=50; // County's advanced coastline slider
    bool RegionalPCG=true;
    ELabRiver River=ELabRiver::Auto;
    int32 Ridges=55, Terraces=42, Tributaries=55, Sediment=50, Weathering=50;
    bool Geology=true;
    // Older recipes leave each feature at zero. Interactive defaults are
    // applied separately so that loading an earlier world keeps its heights.
    int32 ReferenceStrength=0;
    int32 LocalRelief=0;
    bool Hybrid=false;
    // TL1–5 retain their original shorelines when reopened.
    bool SeededWater=false;
    // TL7 keeps seeded coastlines and routes runoff over the terrain.
    bool TerrainHydrology=false;
    // TL8 uses world metres for features. Width only selects the map extent.
    bool PhysicalScale=false;
    // Strokes outside the current crop reappear when it is widened.
    double EditWidth() const { return PhysicalScale?double(LabMaxWidth):Width; }
};

struct FLabDab
{
    ELabTool Tool=ELabTool::Raise;
    ELabBiome Biome=ELabBiome::Forest;
    FVector2D Centre=FVector2D::ZeroVector;
    double Radius=100., Strength=.5, Falloff=.7, Target=0.;
    int32 Stroke=0;
    // Strength and Falloff are normalized. Target is signed metres for
    // Raise/Lower, an absolute elevation for Level/Smooth.
};

struct FLabSample
{
    double Height=0., Water=0.; // Ground and water-surface Z, in metres. Dry when Water <= Height.
    float Slope=0., Moisture=0., Fertility=0., Cover=0., Exclusion=0.;
    // Slope is rise/run, all other factors are 0..1.
    ELabBiome Biome=ELabBiome::Meadow;
    ELabBiome Secondary=ELabBiome::Meadow;
    float Mix=0.; // Secondary influence on ground tint and species selection.
    float RockExposure=0.f, Sediment=0.f, Drainage=0.f, Floodplain=0.f, Current=0.f, Rapids=0.f;
    ELabRiver River=ELabRiver::Auto;
    bool Wet() const {return Water>Height;}
};

struct FLabScatter
{
    int32 Seed=729, Trees=67, Understory=45, Stones=46, Grass=59, Debris=28;
    int32 Size=50, Variation=40, Clusters=55, SlopeLimit=65, Budget=55;
    bool Prune=true, Filters=true, Details=true, Children=true, SamplePalette=true, Align=true;
};

struct FLabDocument
{
    FLabRecipe Recipe;
    FLabScatter Scatter;
    TArray<FLabDab> Dabs;
    // Only worker snapshots carry the generated data. Undo records stay small.
    TSharedPtr<const FLabRegionField,ESPMode::ThreadSafe> RegionField;
    TSharedPtr<const FLabWorld,ESPMode::ThreadSafe> World;
};
