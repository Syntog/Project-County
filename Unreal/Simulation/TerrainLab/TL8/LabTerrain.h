#pragma once

#include "LabState.h"
#include "LabRelief.h"

// An immutable copy of the landform and its edits. Worker tasks can share it.
// Always sample in absolute map metres, independent of the viewport and LOD.
class FLabTerrain
{
public:
    explicit FLabTerrain(const FLabDocument& Document);
    const TSharedPtr<const FLabWorld,ESPMode::ThreadSafe>& GeneratedWorld()const{return World;}
    bool HasWatershed()const{return bool(Watershed);}
    FVector2D SurveyOrigin()const{return Origin;}
    bool FixedScale()const{return Recipe.PhysicalScale;}
    int32 WorldSeed()const{return Recipe.Seed;}
    ELabRegion WorldRegion()const{return Recipe.Region;}
    double ReliefMetres()const{return ReliefScale;}
    double WaterLevel(FVector2D P)const;
    double Height(FVector2D Position) const;
    // Fixed for the recipe. Panning and zooming must not remap height colours.
    double ElevationRange() const {return FMath::Lerp(ReliefScale*.16,Reference.Relief*1.65,Reference.Strength);}
    // A coarse preview may need more room for a thin tributary. The
    // physical field, crops and exports always use zero sample pitch.
    double PreviewHeight(FVector2D Position,double Spacing) const;
    double PreviewHeight(FVector2D Position,FVector2D Pitch,double* Level=nullptr) const;
    FVector2D WaterFlow(FVector2D Position) const;
    bool FindRiverbank(FVector2D& Bank,FVector2D* LookAt=nullptr) const;
    FVector2D RiverPoint(double Fraction) const;
    // Water material data at an already-clipped vertex. Rise/run comes from
    // the actual ground mesh and includes any sculpting under the channel.
    FVector2D WaterAt(FVector2D Position, FLabSample& Sample) const;
    FLabSample Sample(FVector2D Position, double Step = 2.) const;
    // Reuse a mesh's sampled height and rise/run on irregular triangles.
    FLabSample SampleKnown(FVector2D Position,double HeightMetres,double Slope,double Pitch=0.,const double* Surface=nullptr) const;
    // Square grid ordered west to east, first row north. Positions and spacing in metres.
    void SampleGrid(FVector2D NorthWest, int32 Side, double Spacing, TArray<FLabSample>& Out) const;

private:
    friend struct FLabWorld;
    FLabTerrain(const FLabDocument& Document,bool SurveyOnly);
    TSharedPtr<const struct FLabHydrology,ESPMode::ThreadSafe> Watershed;
    FVector2D DrainAxis=FVector2D(1.,0.);
    double Divide=0.,SlopeBias=0.,BasinShift=0.;
    double ValleyLowland(double X,double Y)const;
    TSharedPtr<const FLabWorld,ESPMode::ThreadSafe> World;
    struct FBrushCell
    {
        TArray<int32> Sculpt;
        TArray<int32> Paint;
    };
    struct FBasin
    {
        FVector2D Centre, InverseRadii;
        double Skew, Depth;
        FVector2D Axis=FVector2D(1.,0.);
    };
    struct FBranch
    {
        double X, Y, Side, Bend, Reach;
        double Length=2.,Phase=0.;
    };
    struct FArm
    {
        double Start,End,Spread,Phase;
    };
    struct FStrata
    {
        double Rock, Grade, Relief, Drainage, Deposit;
    };
    struct FChannel
    {
        // Width-adjusted distance in world fractions. Zero on the thalweg.
        double Distance=1., FloodWidth=0., Flood=0., Energy=0., Bars=0.;
        double BankDistance=1.; // Dry mountain setback, independent of the bed profile.
        FVector2D Velocity=FVector2D::ZeroVector;
    };
    struct FChannelFootprint
    {
        FVector2D Pitch; // Local mesh steps as fractions of world width.
        double Distance=3., Blend=0.;
        void Include(double Offset,double HalfWidth,double Step,double Excursion);
        double Shape(double BareHeight,double Depth) const;
    };

    // Internal procedural coordinates cover the entire survey. CropWidth
    // clips the playable window. Brush coordinates remain local to it.
    FLabRecipe Recipe;
    double CropWidth=0.;
    FVector2D Origin=FVector2D::ZeroVector;
    FVector2D ChooseOrigin() const;
    LabRelief::FProfile Reference;
    TSharedPtr<const FLabRegionField,ESPMode::ThreadSafe> RegionField;
    uint32 Seed;
    double ReliefScale, TrunkOffset;
    // Each band uses a fixed length in map metres, independent of zoom.
    struct FLandBand
    {
        FVector2D Axis;
        double Wavelength,Amplitude,Aspect;
        uint32 Salt;
    };
    TArray<FLandBand,TInlineAllocator<12>> Bands;
    double ShapeWeight=0., Upland=0., Furrows=0.;
    void PrepareLandforms();
    void AddBands(FVector2D P,double Level,double Pitch,const FStrata& Stone,double Flood,
        int32 Start,int32 End,double& Offset,FVector2D& Slope,double& Parent) const;
    double LocalHeight(FVector2D P,double Z,double Pitch,const FStrata& Stone,double Flood) const;
    double LocalDrainage(FVector2D P,double Pitch) const;
    ELabRiver RiverStyle=ELabRiver::Meandering;
    TArray<double> ChannelGuide;
    TArray<FBasin> Basins;
    TArray<FBranch> Branches;
    TArray<FArm> Arms;
    // River coordinates are downstream and cross-stream fractions of map width.
    FVector2D Downstream=FVector2D(1.,0.);
    FVector2D InlandNormal=FVector2D(1.,0.);
    double CoastOffset=0.,CoastBend=0.,CoastPhase=0.,CoastFrequency=0.;
    FVector2D RiverSpace(double X,double Y)const
    {
        return {Downstream.X*X+Downstream.Y*Y,Downstream.X*Y-Downstream.Y*X};
    }
    FVector2D MapSpace(double X,double Y)const
    {
        return {Downstream.X*X-Downstream.Y*Y,Downstream.Y*X+Downstream.X*Y};
    }
    double WaterRandom(uint32 Index)const;
    void PrepareWater();
    void RouteRiver();
    void PlaceTributaries();
    void PlaceBasins();
    double CoastDistance(double X,double Y,double Sea)const;
    double ArmOffset(int32 I,double X,double Radius)const;
    double BranchWidth(const FBranch& Branch,double T)const;
    TArray<FLabDab> Edits;
    TArray<FBrushCell> Cells;
    int32 CellCount = 0;

    int32 CellAxis(double Metres) const;
    const FBrushCell& CellAt(FVector2D P) const;
    double Noise(double X, double Y, uint32 Channel) const;
    void GuideChannel();
    double Trunk(double X) const;
    double RiverRadius() const;
    double Tributary(const FBranch& Branch,double T) const;
    double ChannelDistance(double X, double Y,FChannelFootprint* Footprint) const;
    FStrata Strata(double X,double Y) const;
    FChannel Channel(double X,double Y,const FStrata& Stone,double Radius,bool Flow,
        FChannelFootprint* Footprint=nullptr) const;
    double RiverSignal(double X,double Y,double Z,const FStrata& Stone,const FChannel& C,double Radius) const;
    double RaiseRidges(double X,double Y,const FStrata& Stone,double Z) const;
    double CutChannel(double X,double Y,const FStrata& Stone,const FChannel& Stream,double Radius,double Z) const;
    double ReferenceHeight(double X,double Y,double Base,double Banks,double Belt,double Downs,
        const FStrata& Stone,double& IslandShore) const;
    double Ground(double X,double Y,FVector2D Pitch,float* BakeBase=nullptr,
        FVector4f* BakeFolds=nullptr,int32 Split=0,double* Level=nullptr) const;
    void Habitat(FLabSample& S,FVector2D P,double Pitch) const;
};
