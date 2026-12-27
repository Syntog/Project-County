#include "LabTerrain.h"
#include "LabHydrology.h"
#include "LabRegionField.h"
#include "LabWorld.h"

namespace TerrainField
{
    static double Unit(double V) { return FMath::Clamp(V, 0., 1.); }
    static double Fade(double T) { return T*T*(3. - 2.*T); }
    static double Ramp(double A, double B, double V) { return Fade(Unit((V-A)/(B-A))); }

    // Unsigned operations give the same lattice regardless of traversal order.
    static uint32 Scramble(uint32 H)
    {
        H ^= H >> 16;
        H *= 0x7feb352du;
        H ^= H >> 15;
        H *= 0x846ca68bu;
        return H ^ (H >> 16);
    }

    static double Weight(const FLabDab& D, FVector2D P)
    {
        const double D2 = (D.Centre-P).SizeSquared();
        if (D2 >= D.Radius*D.Radius) return 0.;
        const double R = FMath::Sqrt(D2)/D.Radius;
        return D.Strength * (D.Falloff <= 0. ? 1. : 1.-Ramp(1.-D.Falloff, 1., R));
    }
}

FLabTerrain::FLabTerrain(const FLabDocument& Document)
    : FLabTerrain(Document,false)
{
}

FLabTerrain::FLabTerrain(const FLabDocument& Document,bool SurveyOnly)
    : Recipe(Document.Recipe), Seed(TerrainField::Scramble(uint32(Recipe.Seed))),
      TrunkOffset(0.), Edits(Document.Dabs)
{
    CropWidth=FMath::Clamp(Recipe.Width,1000.,double(LabMaxWidth));
    Recipe.Width=Recipe.PhysicalScale?FLabWorld::PhysicalSpan:CropWidth;
    if(Recipe.ReferenceStrength>0)Reference=LabRelief::Profile(Recipe);
    if(!SurveyOnly&&(Recipe.Hybrid||(Recipe.PhysicalScale&&Recipe.TerrainHydrology)))
    {
        World=FLabWorld::Prepare(Document);
        if(World->Region&&World->Region->Prepare())RegionField=World->Region;
    }
    else if(Recipe.RegionalPCG&&Document.RegionField&&Document.RegionField->Seed==Recipe.Seed&&Document.RegionField->Prepare())
        RegionField=Document.RegionField;
    // Keep large regions within mountain-scale elevations. Small test sites
    // retain the same general slopes as the shape is scaled down.
    ReliefScale = Recipe.Width / (1. + Recipe.Width / 40000.);
    if(Recipe.LocalRelief>0)PrepareLandforms();
    const auto Jitter = [this](uint32 I)
    {
        return double(TerrainField::Scramble(Seed + I*0x9e3779b9u) >> 8)/8388608. - 1.;
    };

    if(Recipe.Geology)
    {
        RiverStyle=Recipe.River;
        if(RiverStyle==ELabRiver::Auto)
        {
            switch(Recipe.Region)
            {
                case ELabRegion::Coastal:
                case ELabRegion::Islands: RiverStyle=ELabRiver::Delta; break;
                case ELabRegion::Plains:
                case ELabRegion::Lakes: RiverStyle=ELabRiver::Braided; break;
                case ELabRegion::Mountains: RiverStyle=ELabRiver::Canyon; break;
                case ELabRegion::Hills: RiverStyle=ELabRiver::Rapids; break;
                case ELabRegion::Mixed: RiverStyle=ELabRiver(1+Seed%5u); break;
                default: RiverStyle=ELabRiver::Meandering; break;
            }
        }
    }
    if(Recipe.TerrainHydrology)
    {
        const double Bearing=UE_TWO_PI*WaterRandom(871);
        DrainAxis=FVector2D(FMath::Cos(Bearing),FMath::Sin(Bearing));
        Divide=.055+.26*WaterRandom(872);
        SlopeBias=.06+.61*WaterRandom(873);
        BasinShift=.49*(WaterRandom(874)-.5);
        PrepareWater(); // Only the continental edge, before rainfall.
        if(World)Watershed=World->Hydrology;
        else if(!SurveyOnly)
        {
            // On-demand terrain still needs a map-wide catchment survey.
            constexpr int32 D=FLabHydrology::Side;
            TArray<FVector4f> Survey;
            TArray<int32> Receiver;
            Survey.SetNumZeroed(D*D);
            ParallelFor(D,[&](int32 Y)
            {
                for(int32 X=0;X<D;++X)
                    Survey[X+Y*D].X=float(Ground(double(X)/(D-1)-.5,double(Y)/(D-1)-.5,FVector2D::ZeroVector));
            });
            Watershed=FLabHydrology::Build(Recipe,RiverStyle,Survey,Receiver);
        }
    }
    else if(Recipe.SeededWater)PrepareWater();
    else
    {
        TrunkOffset = Trunk(0.);
        if(RegionField&&Recipe.Geology&&Recipe.Rivers>0)GuideChannel();
        // Legacy documents retain the exact four original channel paths. New
        // tributaries grow in place, so raising their density preserves junctions.
        for (int32 I=0; I<(Recipe.Geology?9:4); ++I)
        {
            const double Reach = Recipe.Geology ? TerrainField::Unit((Recipe.Tributaries-11.*I)/19.)
                : TerrainField::Unit((Recipe.Rivers - 13.*I)/36.);
            if (Reach <= 0.) break;
            const double X = I<4?-.30+.19*I+.045*Jitter(40+I):-.39+.19*(I-4)+.034*Jitter(40+I);
            const FBranch Parent{X,Trunk(X),I%2 ? 1. : -1.,Jitter(50+I),Reach};
            Branches.Add(Parent);
            if(Recipe.Geology)
            {
                for(int32 J=0;J<2;++J)
                {
                    const double Size=.53*Reach*TerrainField::Unit((Recipe.Tributaries-18.-40.*J)/28.);
                    if(Size<=0.)break;
                    const double T=.12+.16*J+.047*Jitter(140+I*2+J);
                    Branches.Add(FBranch{Tributary(Parent,T),Parent.Y+T*Parent.Side,
                        Parent.Side,-4.4+.8*Jitter(180+I*2+J),Size});
                }
            }
        }

        if (Recipe.Lakes > 0)
        {
            // Warp all lake outlines with the same displacement as the terrain.
            // Changing the water slider moves the rims while keeping each centre.
            const double Size = FMath::Sqrt(Recipe.Lakes*.02);
            const auto Basin = [&](double X, double Y, double A, double B, int32 I)
            {
                Basins.Add(FBasin{FVector2D(X,Y), FVector2D(1./(A*Size),1./(B*Size)),
                    .48*Jitter(70+I), 1. + ReliefScale*A*.085});
            };
            if (Recipe.Region == ELabRegion::Lakes)
            {
                const double Side = (Seed & 1u) ? -1. : 1.;
                Basin(-.19, Side*(.09+.07*Jitter(15)), .215, .157, 0);
                Basin(.174, -Side*(.158+.04*Jitter(16)), .149, .106, 1);
                Basin(.236, Side*.239, .121, .075, 2);
            }
            for (int32 I=0; I<5; ++I)
            {
                const double X = -.34 + .17*I + .055*Jitter(80+I);
                const double Y = (.28 + .104*Jitter(90+I)) * (I%2 ? 1. : -1.);
                const double Radius = (Recipe.Region == ELabRegion::Mixed ? .074 : .041)
                    * (1.+.39*Jitter(100+I));
                Basin(X, Y, Radius, Radius*(.72+.15*Jitter(105+I)), 3+I);
            }
        }
    }

    if(Recipe.PhysicalScale&&!SurveyOnly)Origin=World?World->Origin:ChooseOrigin();
    if (Edits.IsEmpty()) return;
    // Index dabs once, preserving stroke order within each bucket. Coarsen
    // the index on large brush histories to bound duplicate references.
    double Area = 0.;
    for (FLabDab& D : Edits)
    {
        D.Strength = TerrainField::Unit(D.Strength);
        D.Falloff = TerrainField::Unit(D.Falloff);
        Area += FMath::Square(TerrainField::Unit(2.*D.Radius/CropWidth));
    }
    CellCount = 32;
    while (CellCount>1 && Area*CellCount*CellCount > 32.*Edits.Num()) CellCount /= 2;
    Cells.SetNum(CellCount*CellCount);
    for (int32 I=0; I<Edits.Num(); ++I)
    {
        const FLabDab& D = Edits[I];
        if (D.Radius<=0. || D.Strength<=0. || D.Tool==ELabTool::Explore) continue;
        const bool Sculpt = D.Tool==ELabTool::Raise || D.Tool==ELabTool::Lower
            || D.Tool==ELabTool::Level || D.Tool==ELabTool::Smooth;
        const int32 MaxX = CellAxis(D.Centre.X+D.Radius), MaxY = CellAxis(D.Centre.Y+D.Radius);
        for (int32 Y=CellAxis(D.Centre.Y-D.Radius); Y<=MaxY; ++Y)
        for (int32 X=CellAxis(D.Centre.X-D.Radius); X<=MaxX; ++X)
        {
            FBrushCell& Cell = Cells[Y*CellCount+X];
            (Sculpt ? Cell.Sculpt : Cell.Paint).Add(I);
        }
    }
}

int32 FLabTerrain::CellAxis(double Metres) const
{
    return FMath::Clamp(FMath::FloorToInt32((Metres/CropWidth + .5)*CellCount), 0, CellCount-1);
}

const FLabTerrain::FBrushCell& FLabTerrain::CellAt(FVector2D P) const
{
    return Cells[CellAxis(P.Y)*CellCount + CellAxis(P.X)];
}

double FLabTerrain::Noise(double X, double Y, uint32 Channel) const
{
    const int32 I = FMath::FloorToInt32(X), J = FMath::FloorToInt32(Y);
    const double A = TerrainField::Fade(X-I), B = TerrainField::Fade(Y-J);
    const uint32 Hash = Seed ^ (Channel*0x9e3779b9u);
    const auto Corner = [Hash](uint32 U, uint32 V)
    {
        return double(TerrainField::Scramble(Hash ^ (U*0x8da6b343u + V*0xd8163841u)) >> 8)
            /8388608. - 1.;
    };
    return FMath::Lerp(FMath::Lerp(Corner(I,J),Corner(I+1,J),A),
                       FMath::Lerp(Corner(I,J+1),Corner(I+1,J+1),A), B);
}

double FLabTerrain::Trunk(double X) const
{
    if(Recipe.SeededWater)
    {
        const int32 Last=ChannelGuide.Num()-1;
        const double U=TerrainField::Unit(X+.5)*Last;
        const int32 I=FMath::Min(int32(U),Last-1);
        const double A=ChannelGuide[I],B=ChannelGuide[I+1];
        const double Path=FMath::CubicInterp(A,.5*(B-ChannelGuide[FMath::Max(0,I-1)]),
            B,.5*(ChannelGuide[FMath::Min(I+2,Last)]-A),U-I);
        const bool Tight=RiverStyle==ELabRiver::Canyon||RiverStyle==ELabRiver::Rapids;
        const double Bend=(Tight?.016:.034)*Noise(10.*X,.41,603)+.011*Noise(25.*X,.61,604);
        return Path+Bend+.0031*Noise(85.*X,.15,605)+.0007*Noise(326.*X,.2,606);
    }
    if(Recipe.Geology)
    {
        // A constrained valley follows fractures in the rock. Mobile channels
        // have more sweeping bends and wandering centres. All meet (0,0).
        const bool Tight=RiverStyle==ELabRiver::Canyon||RiverStyle==ELabRiver::Rapids;
        const double Bend=Tight?.62:RiverStyle==ELabRiver::Meandering?1.16:.79;
        const double Turn=Tight?FMath::Abs(Noise(14.*X-.39,.74,12))-.5:Noise(9.*X-.39,.74,12);
        double Shift=0.;
        if(!ChannelGuide.IsEmpty())
        {
            const int32 Last=ChannelGuide.Num()-1;
            const double U=TerrainField::Unit(X+.5)*Last;
            const int32 I=FMath::Min(int32(U),Last-1);
            // C1 across cells so the flow tangent does not jump at a knot.
            const double A=ChannelGuide[I],B=ChannelGuide[I+1];
            const double DA=.5*(B-ChannelGuide[FMath::Max(0,I-1)]);
            const double DB=.5*(ChannelGuide[FMath::Min(I+2,Last)]-A);
            Shift=FMath::CubicInterp(A,DA,B,DB,U-I)*TerrainField::Ramp(0.,.065,FMath::Abs(X));
        }
        return Shift+Bend*(.117*Noise(3.8*X+.29,.42,11)+.049*Turn)
             + .012*Noise(23.*X+.19,.21,13) - TrunkOffset
             + (RegionField?.0028*Noise(112.*X,.32,67)+.00055*Noise(420.*X,.75,68):0.);
    }
    return .124*Noise(3.8*X+.29,.42,11) + .049*Noise(9.*X-.39,.74,12)
         + .013*Noise(23.*X+.19,.21,13) - TrunkOffset
         + (RegionField?.0028*Noise(112.*X,.32,67)+.00055*Noise(420.*X,.75,68):0.);
}

double FLabTerrain::RiverRadius() const
{
    const double Relative=Recipe.Region==ELabRegion::Valley?.014:.009;
    const double Unit=Recipe.PhysicalScale?(Recipe.Region==ELabRegion::Valley?95.:55.)/Recipe.Width:
        (RegionField||Recipe.Geology)?FMath::Min(Relative,480./Recipe.Width):Relative;
    return Unit*FMath::Sqrt(.02*Recipe.Rivers);
}

double FLabTerrain::Tributary(const FBranch& B,double T) const
{
    if(Recipe.SeededWater)
    {
        const double Drift=.48*Noise(7.*T,B.Phase,601)+.22*Noise(19.*T,B.Phase,602)
                          +.093*Noise(46.*T,B.Phase,607)+.037*Noise(95.*T,B.Phase,608);
        return B.X-T*B.Bend-FMath::Min(T,.067)*Drift;
    }
    return B.X-T*(.32+.17*B.Bend)-FMath::Min(T,.08)*
        (.42*Noise(T*11.,B.X*3.,15)+.12*Noise(T*32.,B.X*5.,16));
}

double FLabTerrain::BranchWidth(const FBranch& B,double T) const
{
    if(!Recipe.SeededWater)return B.Reach*(.60-.24*FMath::Min(1.,T));
    return B.Reach*(.65-.44*FMath::SmoothStep(.05,1.,T/B.Length));
}

void FLabTerrain::FChannelFootprint::Include(double Offset,double HalfWidth,double Step,double Excursion)
{
    // At least one common wet sample between adjacent cross sections, even
    // when the centre line is diagonal to the grid. A branch is tested at
    // its own width, not as a fraction of a widened main river.
    const double Support=1.12*Step+.65*Excursion;
    if(Support<=.86*HalfWidth||Offset>=Support*Distance)return;
    const double Weight=TerrainField::Ramp(.86*HalfWidth,1.18*HalfWidth,Support);
    if(Weight<=0.)return;
    Distance=Offset/Support;
    Blend=Weight;
}

double FLabTerrain::FChannelFootprint::Shape(double BareHeight,double Depth) const
{
    if(Blend<=0.)return BareHeight;
    // A thin bed beside a tall dry vertex clips almost at the wet vertex,
    // even with adequate sampling. Give its first bank a compatible slope
    // so the zero crossing stays near the channel edge between samples.
    const double Bed=Depth*(Distance-1.)*(1.+FMath::Min(1.,Distance));
    return FMath::Lerp(BareHeight,FMath::Min(BareHeight,Bed),
        Blend*(1.-TerrainField::Ramp(1.8,3.,Distance)));
}

double FLabTerrain::ChannelDistance(double X, double Y,FChannelFootprint* Footprint) const
{
    const double Centre=Trunk(X),WidthScale=1.+.22*Noise(17.*X,.2,14);
    double Nearest = FMath::Abs(Y-Centre) / WidthScale;
    const double Margin=Footprint?12.*Footprint->Pitch.GetMax():0.;
    if(Footprint&&FMath::Abs(Y-Centre)<Margin)
    {
        const double Step=Footprint->Pitch.X;
        Footprint->Include(FMath::Abs(Y-Centre),RiverRadius()*WidthScale,Footprint->Pitch.Y,
            FMath::Max(FMath::Abs(Trunk(X-Step)-Centre),FMath::Abs(Trunk(X+Step)-Centre)));
    }
    for (const FBranch& B : Branches)
    {
        const double Along = (Y-B.Y)*B.Side;
        // The displacement vanishes at the confluence. A rounded end cap
        // keeps the channel continuous where the tributary enters the trunk.
        const double T=FMath::Clamp(Along,0.,B.Length);
        const double Shift=X-B.X+T*(Recipe.SeededWater?B.Bend:.32+.17*B.Bend);
        const double Width=BranchWidth(B,T);
        const double Swing=Recipe.SeededWater?.84*FMath::Min(T,.067):.54*FMath::Min(T,.08);
        // Skip only beyond the valley's outer edge, allowing the largest meander.
        const double Limit=FMath::Max(.25*Width,Margin);
        if(FMath::Abs(Along-T)>Limit||FMath::Abs(Shift)>Limit+Swing)continue;
        const double Axis=Tributary(B,T);
        const double DX = X-Axis;
        const double Dist=Along!=T?FMath::Sqrt(DX*DX+FMath::Square(Along-T)):FMath::Abs(DX);
        if(Footprint&&Dist<Margin)
        {
            const double Step=Footprint->Pitch.Y;
            Footprint->Include(Dist,RiverRadius()*Width,Footprint->Pitch.X,
                FMath::Max(FMath::Abs(Tributary(B,FMath::Max(0.,T-Step))-Axis),FMath::Abs(Tributary(B,FMath::Min(B.Length,T+Step))-Axis)));
        }
        Nearest = FMath::Min(Nearest, Dist/Width);
    }
    return Nearest;
}

FVector2D FLabTerrain::WaterFlow(FVector2D Position) const
{
    if(Recipe.Rivers<=0)return FVector2D::ZeroVector;
    if(Watershed)
    {
        double Stage=0.;
        const double Bed=PreviewHeight(Position,FVector2D::ZeroVector,&Stage);
        return Bed<Stage?Watershed->At(Position+Origin,0.,0.).Flow:FVector2D::ZeroVector;
    }
    const FVector2D P=(Position+Origin)/Recipe.Width;
    const FVector2D Local=RiverSpace(P.X,P.Y);
    const double X=Local.X,Y=Local.Y;
    if(Recipe.Geology)
    {
        const auto Stone=Strata(P.X,P.Y);
        const double Radius=RiverRadius();
        const auto C=Channel(P.X,P.Y,Stone,Radius,true);
        return Reference.Strength>0.&&!C.Velocity.IsZero()?
            C.Velocity*RiverSignal(P.X,P.Y,Height(Position),Stone,C,Radius):C.Velocity;
    }
    const double R=RiverRadius(),E=.00002;
    const double Lateral=FMath::Abs(Y-Trunk(X))/(1.+.22*Noise(17.*X,.2,14));
    FVector2D Flow=FVector2D(2.*E,Trunk(X+E)-Trunk(X-E)).GetSafeNormal(1.e-20)*
        (1.8*(1.-TerrainField::Ramp(.2,1.,Lateral/R)));
    for(const FBranch& B:Branches)
    {
        const double T=(Y-B.Y)*B.Side;
        if(T<=0.||T>B.Length)continue;
        const double Width=R*BranchWidth(B,T);
        const double D=FMath::Abs(X-Tributary(B,T));
        if(D>=Width)continue;
        const double Ahead=FMath::Max(0.,T-E);
        const FVector2D ToTrunk(Tributary(B,Ahead)-Tributary(B,T+E),-B.Side*(T+E-Ahead));
        Flow+=ToTrunk.GetSafeNormal(1.e-20)*(1.25*(1.-TerrainField::Ramp(.15,1.,D/Width)));
    }
    return MapSpace(Flow.X,Flow.Y);
}

// A warped trough and its surrounding divides are landforms only. No
// path or inlet is prescribed. Rain may drain to either end or a side basin.
double FLabTerrain::ValleyLowland(double X,double Y) const
{
    if(Recipe.PhysicalScale)
    {
        const double Ratio=Recipe.Width/LabRelief::RegionMetres;
        const double U=X*Ratio,V=Y*Ratio;
        const double Across=DrainAxis.X*V-DrainAxis.Y*U;
        const double Warp=Divide*(Noise(3.2*U,3.2*V,884)+.42*Noise(7.*U,7.*V,885));
        return .48*FMath::Sin(2.1*(Across-BasinShift+Warp+.32*Noise(.54*U,.54*V,888)));
    }
    const double Across=DrainAxis.X*Y-DrainAxis.Y*X;
    return Across-BasinShift+Divide*(Noise(3.2*X,3.2*Y,884)+.42*Noise(7.*X,7.*Y,885));
}

double FLabTerrain::Ground(double X,double Y,FVector2D Pitch,float* BakeBase,
    FVector4f* BakeFolds,int32 Split,double* Level) const
{
    using namespace TerrainField;
    // Rotate and displace the noise domains so the terrain, lake shore and
    // smaller rock formations never follow the square sampling lattice.
    const double Length=Recipe.PhysicalScale?LabRelief::RegionMetres:Recipe.Width;
    const double RegionX=X*(Recipe.Width/Length),RegionY=Y*(Recipe.Width/Length);
    const double U = RegionX + .058*Noise(5.*RegionX,5.*RegionY,1) + .013*Noise(17.*RegionX,17.*RegionY,2);
    const double V = RegionY + .058*Noise(5.*RegionX,5.*RegionY,3) + .013*Noise(17.*RegionX,17.*RegionY,4);
    const double P = .8*U+.6*V, Q = .8*V-.6*U;
    const double Belt = Ramp(-.52,.71,Noise(P*2.4,Q*3.8,5)+.3*Noise(U*7.,V*7.,6));
    const double Downs = Ramp(-.95,.95,Noise(U*6.,V*6.,7)+.38*Noise(P*14.,Q*14.,8));
    const double Fine = Noise(31.*P,31.*Q,9) + .43*Noise(72.*U,72.*V,10)
                      + .17*Noise(151.*P,151.*Q,18);
    const double Wear = Recipe.Erosion*.01;
    const double Ridgelet = FMath::Square(1.-FMath::Abs(Noise(U*17.,V*17.,20)));
    const FStrata Stone=Recipe.Geology?Strata(X,Y):FStrata{};
    const double Radius=Recipe.Rivers>0?RiverRadius():0.;
    const FVector2D LocalRiver=RiverSpace(X,Y);
    FChannelFootprint Projected{(Downstream.X==0.?FVector2D(Pitch.Y,Pitch.X):Pitch)/Recipe.Width};
    FChannelFootprint* Coverage=Radius>0.&&Pitch.GetMin()>0.?&Projected:nullptr;
    const FChannel Stream=Recipe.Geology&&!Recipe.TerrainHydrology?Channel(X,Y,Stone,Radius,false,Coverage):FChannel{};
    const double Banks = Recipe.TerrainHydrology?
        (Recipe.Region==ELabRegion::Valley?FMath::Abs(ValleyLowland(X,Y)):1.):Recipe.Geology?Stream.Distance:ChannelDistance(LocalRiver.X,LocalRiver.Y,Coverage);
    const double Rough = .12+Recipe.Roughness*.0176;
    double Z;
    if(World&&Recipe.Hybrid)Z=World->Elevation(X,Y);
    else
    {
        const double Ridge = FMath::Square(1.-FMath::Abs(Noise(P*5.,Q*7.,19)));
        const double Incision = Ramp(.01,.43,FMath::Abs(Noise(P*10.,Q*8.,21)));
        const double Crags = (.34+.66*Belt)*(.12+.72*Ridge+.16*Ridgelet)
                           * (1.-Wear*(.16+.49*(1.-Incision)));
        const double Valley = Ramp(.054,.25,Banks);
        double Form = 0., Grain = .002;
        switch (Recipe.Region)
        {
            case ELabRegion::Plains:    Form = .0015+.004*Belt+.006*Downs; Grain=.00055; break;
            case ELabRegion::Hills:     Form = .007+.051*Downs+.020*Belt; break;
            case ELabRegion::Mountains: Form = .012+.046*Downs+.199*Crags; Grain=.005; break;
            case ELabRegion::Lakes:     Form = .004+.017*Downs+.024*Belt; Grain=.0014; break;
            case ELabRegion::Valley:    Form = .004+.009*Downs+Valley*(.024+.093*Crags+.028*Downs); break;
            case ELabRegion::Islands:   Form = .008+.086*Crags+.021*Downs; break;
            case ELabRegion::Mixed:     Form = .004+.034*Downs+.149*Crags*Belt; Grain=.003; break;
            default:                    Form = .008+.025*Downs+.070*Crags; break;
        }
        if(RegionField)
        {
            const FVector3f Field=RegionField->At(X,Y);
            const double HeightBand=FMath::Lerp(double(Field.X),Recipe.Geology?Stone.Relief:double(Field.Y),Wear);
            const double Drainage=(Recipe.Geology?Stone.Drainage:Field.Z)*Wear;
            // PCG supplies the broad ridges and valleys. Smaller octaves and the
            // regional profile break up the interpolated field at ground level.
            const double Mass=Ramp(.14,.90,HeightBand+.06*Fine);
            Form=Form*(.39+1.25*Mass)*(1.-.32*Drainage)
                + Grain*(5.*Mass-1.9*Drainage);
        }
        // At 804 km even the finest regional octave spans roughly 5 km. Fade in
        // metre-scale features independently of the camera and mesh spacing.
        double Texture = Fine;
        if (!BakeBase&&Recipe.Width>9000.)
        {
            const double East = P*Length, South = Q*Length;
            const double Local = 8.4*Noise(East/820.,South/820.,27)
                + 1.9*Noise(East/160.,South/160.,28) + .28*Noise(East/26.,South/26.,29);
            Texture += Ramp(9000.,60000.,Recipe.Width)*Local/(.002*ReliefScale);
        }
        const double Land = Form*(1.-.22*Wear*(1.-Incision)) + Texture*Rough*Grain*(1.-.43*Wear);
        Z = ReliefScale*(.0015+(.14+Recipe.Hills*.0172)*FMath::Max(0.,Land));
        if(Recipe.Geology)Z=RaiseRidges(RegionX,RegionY,Stone,Z);
        if(BakeBase)
        {
            *BakeBase=float(Z);
            Z=*BakeBase;
        }
    }
    // On a continent the 26-820 m surface noise is below the regional
    // sampling limit. Keep it continuous when a patch crosses a grid line.
    if(((World&&Recipe.Hybrid)||BakeBase)&&Recipe.Width>9000.)
    {
        const double East=P*Length,South=Q*Length;
        const double Local=8.4*Noise(East/820.,South/820.,27)
            +1.9*Noise(East/160.,South/160.,28)+.28*Noise(East/26.,South/26.,29);
        const double Grain=Recipe.Region==ELabRegion::Mountains?2.5:Recipe.Region==ELabRegion::Plains?.275:
            Recipe.Region==ELabRegion::Mixed?1.5:Recipe.Region==ELabRegion::Lakes?.7:1.;
        Z=FMath::Max(.04,Z+Ramp(9000.,60000.,Recipe.Width)*Local*Rough*Grain*(1.-.43*Wear));
    }
    double IslandShore=0.;
    const double Influence=Reference.Strength;
    if(Influence>0.)
    {
        const double Target=ReferenceHeight(X,Y,Z,Banks,Belt,Downs,Stone,IslandShore);
        Z=FMath::Lerp(Z,Target,Influence);
    }
    if(Recipe.TerrainHydrology)
    {
        // Vary broad gradients and interfluves independently of stream settings.
        const double Slope=DrainAxis.X*X+DrainAxis.Y*Y;
        const double Ridge=FMath::Square(Noise(X*2.8,Y*2.8,887));
        Z*=FMath::Max(.18,1.+SlopeBias*1.58*Slope+Divide*(1.9*Ridge+.72*Noise(X*4.,Y*4.,886)));
    }
    const double BeforeChannel=Z;
    if(Recipe.Geology&&!Recipe.TerrainHydrology)
    {
        if(Radius>0.)Z=CutChannel(X,Y,Stone,Stream,Radius,Z);
    }

    // Ground is continuous across the zero-metre water plane. A shallow
    // floodplain between the bed and the bluff keeps banks from forming walls.
    else if (!Recipe.TerrainHydrology&&Recipe.Rivers>0)
    {
        const double Plain=Recipe.Region==ELabRegion::Valley?.085:.044;
        const double FloodWidth = Radius + (RegionField?FMath::Min(Plain,8000./Recipe.Width):Plain);
        if (Banks<Radius)
            Z = -(1.25+.00085*ReliefScale)*(1.-FMath::Square(Banks/Radius));
        else if (Banks<FloodWidth)
        {
            const double Shelf = ReliefScale*(.0007+.066*(Banks-Radius)+.00033*Fine);
            Z = FMath::Lerp(Shelf*Ramp(Radius,Radius+FMath::Min(.011,(FloodWidth-Radius)*.25),Banks),Z,Ramp(Radius,FloodWidth,Banks));
        }
    }

    // Apply only to the rendered channel bed. Shorelines, impoundments and
    // the player's sculpted dams below must still take precedence.
    if(Coverage&&!Recipe.TerrainHydrology)Z=Projected.Shape(Z,FMath::Min(9.,1.25+.00085*ReliefScale));
    if(!Recipe.TerrainHydrology&&Influence>0.&&Recipe.Region==ELabRegion::Islands&&Recipe.Ocean>0&&Radius>0.)
    {
        // Incise gullies on island slopes. A continent-spanning river at
        // sea level would split each summit along the same artificial line.
        const double Mouth=1.-Ramp(.0,.18,IslandShore);
        const double Ravine=1.-Ramp(.0,Radius*3.5,Banks);
        const double Incised=BeforeChannel*(1.-.23*Ravine);
        Z=FMath::Lerp(Z,FMath::Lerp(Incised,Z,Mouth),Influence);
    }

    // One continuous field perturbs every shoreline. Linked basins share
    // their inlets even where the order of their nearest edges changes.
    double Inlets=0.;
    if(Influence>0.&&!Basins.IsEmpty())
    {
        const double Rim=Noise(16.*P,9.*Q,411)+.66*Noise(41.*U,46.*V,412)+.28*Noise(99.*P,87.*Q,413);
        const double Fingers=Ramp(.54,.93,Ridgelet)*Ramp(.12,.85,Downs);
        Inlets=Influence*FMath::Clamp((Recipe.Region==ELabRegion::Lakes?.68:.45)*
            (Rim+.73*Fingers-.18),-.55,.95);
    }
    for (const FBasin& B : Basins)
    {
        const double DX=(U-B.Centre.X)*B.Axis.X+(V-B.Centre.Y)*B.Axis.Y;
        const double DY=(V-B.Centre.Y)*B.Axis.X-(U-B.Centre.X)*B.Axis.Y;
        const double D2 = (FMath::Square((DX+DY*B.Skew)*B.InverseRadii.X)
                        + FMath::Square(DY*B.InverseRadii.Y))*(1.+Inlets);
        if (D2<2.56)
        {
            const double Bed = B.Depth*(D2-1.);
            Z = FMath::Min(Z, FMath::Lerp(Bed,Z,Ramp(1.,2.56,D2)));
        }
    }

    if (Recipe.Ocean>0 && (Recipe.Region==ELabRegion::Coastal ||
        Recipe.Region==ELabRegion::Mixed || Recipe.Region==ELabRegion::Islands))
    {
        const double Sea = Recipe.Ocean*.01;
        const double Shore = Recipe.Region==ELabRegion::Islands
            ? .26*(.68*Noise(P*4.,Q*4.,25)+.31*Noise(U*8.,V*8.,26)+.074*Fine+.67-1.39*Sea)
            : Recipe.SeededWater?CoastDistance(X,Y,Sea):.55-.734*Sea-U+.097*Noise(P*3.,Q*5.,24)+.013*Fine;
        const double Shelf = FMath::Max(-.04,.15*Shore)*ReliefScale;
        const double Original = FMath::Min(Z,FMath::Lerp(Shelf,Z,Ramp(0.,.11,Shore)));
        if(Influence>0.)
        {
            const bool Islands=Recipe.Region==ELabRegion::Islands;
            // Low marshes give way to rock headlands along the same shore.
            const double Exposed=Ramp(-.6,.65,Noise(3.2*RegionX,4.6*RegionY,416)+.42*Belt);
            const double Edge=Islands?IslandShore:Shore+(.024+.045*Exposed)*
                (Noise(9.*P,13.*Q,417)+.32*Noise(30.*U,39.*V,418));
            const double Rise=Islands?.84*Reference.Relief:FMath::Lerp(.006,.18,Exposed)*ReliefScale;
            const double Depth=Islands?FMath::Min(.11*Recipe.Width,4600.):.035*ReliefScale;
            const double Bed=Edge<0.?-Depth*Ramp(0.,Islands?.38:.22,-Edge):Rise*Edge;
            const double Coast=FMath::Min(Z,FMath::Lerp(Bed,Z,Ramp(0.,Islands?.28:.082,Edge)));
            Z=FMath::Lerp(Original,Coast,Influence);
        }
        else Z=Original;
    }
    // Double River valley uplands above the lowland transition. Use the
    // same lift for the watershed survey and the final land, before fitting
    // water. A later brush edit still targets absolute metres.
    const double Gain=Recipe.TerrainHydrology&&Recipe.Region==ELabRegion::Valley?
        1.+Ramp(.045,.205,Banks):1.;
    if(BakeFolds)
    {
        double Offset=0.,Parent=0.;
        FVector2D Slope=FVector2D::ZeroVector;
        if(Split>0&&Z!=0.)
            AddBands(FVector2D(X,Y)*Recipe.Width,FMath::Abs(Z),0.,Stone,Stream.Flood,
                0,Split,Offset,Slope,Parent);
        *BakeFolds=FVector4f(float(Offset),float(Slope.X),float(Slope.Y),float(Parent));
        if(Z>0.)
        {
            const double Delta=ShapeWeight*Offset,Limit=.72*Z;
            Z+=Delta*Limit/FMath::Sqrt(Delta*Delta+Limit*Limit);
        }
        return Z*Gain;
    }
    if(World&&Recipe.Hybrid&&Z>0.)
    {
        const FVector4f Flow=World->Watercourse(X,Y);
        // Keep water topology analytic, including the very narrow branches.
        const double Cut=(Flow.W-.01*Flow.Z*World->Spacing*(World->Side-1)/(World->DrainSize-1))/Gain;
        Z-=Cut*Z/(Z+3.*FMath::Abs(Cut));
    }
    if(!Bands.IsEmpty())
        Z=LocalHeight(FVector2D(X,Y)*Recipe.Width,Z,Pitch.GetMax(),Stone,Stream.Flood);
    Z*=Gain;
    if(Watershed)
    {
        const auto W=Watershed->At(FVector2D(X,Y)*Recipe.Width,Pitch.GetMax(),Z);
        if(Level)*Level=W.Surface;
        return W.Bed;
    }
    return Z;
}

double FLabTerrain::WaterLevel(FVector2D Position) const
{
    if(!Watershed)return 0.;
    double Stage=0.;
    Position+=Origin;
    Ground(Position.X/Recipe.Width,Position.Y/Recipe.Width,FVector2D::ZeroVector,nullptr,nullptr,0,&Stage);
    return Stage;
}

double FLabTerrain::Height(FVector2D Position) const
{
    return PreviewHeight(Position,0.);
}

double FLabTerrain::PreviewHeight(FVector2D Position,double Spacing) const
{
    return PreviewHeight(Position,FVector2D(Spacing,Spacing));
}

double FLabTerrain::PreviewHeight(FVector2D Position,FVector2D Pitch,double* Level) const
{
    if(Level)*Level=0.;
    const FVector2D Site=Position+Origin;
    double Z = Ground(Site.X/Recipe.Width,Site.Y/Recipe.Width,Pitch,nullptr,nullptr,0,Level);
    if (Cells.IsEmpty()) return Z;
    for (int32 I : CellAt(Position).Sculpt)
    {
        const FLabDab& D = Edits[I];
        const double A = TerrainField::Weight(D,Position);
        if (A<=0.) continue;
        if (D.Tool==ELabTool::Raise) Z += FMath::Abs(D.Target)*A;
        else if (D.Tool==ELabTool::Lower) Z -= FMath::Abs(D.Target)*A;
        else Z = FMath::Lerp(Z,D.Target,A); // Level and pre-sampled Smooth
    }
    return Z;
}

void FLabTerrain::Habitat(FLabSample& S,FVector2D P,double Pitch) const
{
    using namespace TerrainField;
    const FVector2D Site=P+Origin;
    const double X = Site.X/Recipe.Width, Y = Site.Y/Recipe.Width;
    if(Recipe.Geology||Watershed)WaterAt(P,S);
    if(World&&!S.Wet())
    {
        const FVector4f Flow=World->Watercourse(X,Y);
        S.Drainage+=.55f*Flow.Y*(1.f-S.Drainage);
        S.Sediment+=.60f*Flow.Z*(1.f-S.Sediment);
    }
    // Dry alluvial hollows collect moisture and fine sediment. Rockier
    // shoulders dry faster. Paint and exclusion are still applied last.
    const double Wash=ShapeWeight>0.&&!S.Wet()?ShapeWeight*LocalDrainage(Site,Pitch):0.;
    if(Wash!=0.)
    {
        S.Drainage=float(Unit(S.Drainage+.42*FMath::Max(0.,Wash)));
        S.RockExposure=float(Unit(S.RockExposure-.21*Wash*(.35+.65*Upland)));
        S.Sediment=float(Unit(S.Sediment+.33*Wash*(1.-Ramp(.12,.65,S.Slope))));
    }
    const double Alt = FMath::Max(0.,S.Height/ReliefScale);
    // A coastal plain tens of metres above sea level is not all intertidal.
    // Use the local water line and the drainage field in physical metres.
    // ReliefScale otherwise makes the entire first 250 m a damp riverbank.
    const double Freeboard = FMath::Max(0.,S.Height-S.Water);
    const double Bank = Recipe.PhysicalScale && Watershed ?
        (1.-Ramp(.45,5.5+6.*S.Floodplain,Freeboard)) :
        1.-Ramp(.0003,.007,Freeboard/ReliefScale);
    const FVector3f Regional=RegionField?RegionField->At(X,Y):FVector3f(.5f,.5f,0.f);
    const double Climate = .21*Noise(X*5.,Y*5.,31) + .1*Noise(X*14.,Y*14.,32)
        + .18*Regional.Z+.28*(.5-Regional.Y);
    const double Moisture = S.Wet() ? 1. : Unit(.09+.76*Recipe.Moisture*.01 + Climate
        + .34*Bank - .24*Ramp(.04,.18,Alt)
        + .17*S.Floodplain+.11*S.Drainage-.17*S.RockExposure+.22*Wash);
    S.Moisture = float(Moisture);
    S.Fertility = S.Wet() ? 0.f : float(Unit((1.-Ramp(.035,.44,S.Slope)) *
        (1.-Ramp(.07,.2,Alt)) * (1.-.87*FMath::Abs(Moisture-.64)) *
        (.82+.16*Noise(X*7.,Y*7.,33)+.12*Bank+.27*S.Sediment-.38*S.RockExposure)));

    // First choose the forest belt. Then layer shoreline and rock over it.
    // Keep the two strongest weights for both species selection and tint.
    const double Blend = .0001+.003*Recipe.Blend;
    const auto Transition = [Blend](double V) { return Ramp(-Blend,Blend,V); };
    const double Stands = .34*Noise(8.*X,8.*Y,34) + .19*Noise(28.*X,28.*Y,35)
                        + .08*Noise(87.*X,87.*Y,36)+.15*Wash;
    const double Wood = Recipe.Forest==0 ? 0. :
        Transition(1.4*(Recipe.Forest*.01-.5)+.46*(Moisture-.5)+Stands-.047
            +.24*S.Floodplain+.12*S.Drainage-.36*S.RockExposure);
    const double Conifer = Transition(Alt*4.8-.29+.19*Noise(4.*X,4.*Y,37)
        +(Recipe.Region==ELabRegion::Mountains ? .17 : 0.));
    const double Stone = Transition(FMath::Max3(double(S.Slope)-.67,3.*(Alt-.163),double(S.RockExposure)-.68));
    const bool Maritime = Recipe.Ocean>0 && (Recipe.Region==ELabRegion::Coastal ||
        Recipe.Region==ELabRegion::Mixed || Recipe.Region==ELabRegion::Islands);
    const double Dune = Maritime ? Transition(Bank-.32+Climate)*Transition(.86-Moisture) : 0.;
    const double Marsh = Recipe.Wetlands==0 ? 0. :
        Transition(.57*Bank+.7*Moisture+.009*Recipe.Wetlands-1.36
            +.27*S.Floodplain+.11*S.Sediment-.28*S.Rapids) * Transition(.26-S.Slope);

    constexpr int32 N = int32(ELabBiome::Count);
    double Natural[N] = {};
    Natural[int32(ELabBiome::Meadow)] = 1.-Wood;
    Natural[int32(ELabBiome::Forest)] = Wood*(1.-Conifer);
    Natural[int32(ELabBiome::Pine)] = Wood*Conifer;
    const auto Layer = [&Natural](ELabBiome Type, double Amount)
    {
        for (double& W : Natural) W *= 1.-Amount;
        Natural[int32(Type)] += Amount;
    };
    Layer(ELabBiome::Dune,Dune);
    Layer(ELabBiome::Wetland,Marsh);
    Layer(ELabBiome::Rock,Stone);

    double Weights[N];
    FMemory::Memcpy(Weights,Natural,sizeof(Natural));
    double Exclusion = 0.;
    int32 LastPaint = INDEX_NONE;
    if (!Cells.IsEmpty())
    {
        for (int32 I : CellAt(P).Paint)
        {
            const FLabDab& D = Edits[I];
            const double A = Weight(D,P);
            if (A<=0.) continue;
            if (D.Tool==ELabTool::Restore)
            {
                for (int32 K=0; K<N; ++K) Weights[K]=FMath::Lerp(Weights[K],Natural[K],A);
                Exclusion *= 1.-A;
                if (A==1.) LastPaint=INDEX_NONE;
            }
            else if (D.Tool==ELabTool::Exclude) Exclusion += (1.-Exclusion)*A;
            else if (D.Tool==ELabTool::Paint && D.Biome<ELabBiome::Count)
            {
                LastPaint = int32(D.Biome);
                for (double& W : Weights) W *= 1.-A;
                Weights[LastPaint] += A;
            }
        }
    }
    int32 First = 0;
    for (int32 K=1; K<N; ++K)
        if (Weights[K]>Weights[First] || (Weights[K]==Weights[First] && K==LastPaint)) First=K;
    int32 Next = First==0 ? 1 : 0;
    for (int32 K=0; K<N; ++K)
        if (K!=First && Weights[K]>Weights[Next]) Next=K;

    S.Biome = ELabBiome(First);
    S.Secondary = Weights[Next]>0. ? ELabBiome(Next) : S.Biome;
    S.Mix = float(Weights[Next]/(Weights[First]+Weights[Next]));
    S.Exclusion = float(Exclusion);
    const double Canopy = Weights[int32(ELabBiome::Forest)]+Weights[int32(ELabBiome::Pine)];
    S.Cover = S.Wet() ? 0.f : float(Unit(Canopy*Unit(.82+.28*Stands)
        + .68*Weights[int32(ELabBiome::Orchard)]
        + Recipe.Forest*.01*(.15*Weights[int32(ELabBiome::Meadow)]+.27*Weights[int32(ELabBiome::Wetland)])));
}

FLabSample FLabTerrain::SampleKnown(FVector2D Position,double HeightMetres,double Slope,double Pitch,const double* Surface) const
{
    FLabSample S;
    S.Height = HeightMetres;
    S.Water = Surface?*Surface:WaterLevel(Position);
    S.Slope = float(FMath::Max(0.,Slope));
    Habitat(S,Position,Pitch);
    return S;
}

FLabSample FLabTerrain::Sample(FVector2D Position, double Step) const
{
    // Match the spacing of the terrain mesh when supplying Step. At the
    // boundary use only the part of the derivative stencil inside the world.
    const double Half = .5*Recipe.Width;
    Step = FMath::Clamp(Step,.01,Half);
    const double West = FMath::Max(-Half,Position.X-Step), East = FMath::Min(Half,Position.X+Step);
    const double North = FMath::Max(-Half,Position.Y-Step), South = FMath::Min(Half,Position.Y+Step);
    const double DX = East>West ? (Height(FVector2D(East,Position.Y))-Height(FVector2D(West,Position.Y)))/(East-West) : 0.;
    const double DY = South>North ? (Height(FVector2D(Position.X,South))-Height(FVector2D(Position.X,North)))/(South-North) : 0.;
    double Stage;
    const double Bed=PreviewHeight(Position,FVector2D::ZeroVector,&Stage);
    return SampleKnown(Position,Bed,FMath::Sqrt(DX*DX + DY*DY),0.,&Stage);
}

void FLabTerrain::SampleGrid(FVector2D NorthWest, int32 Side, double Spacing, TArray<FLabSample>& Out) const
{
    Out.Reset();
    if (Side<1 || Side>46340 || Spacing<=0. || !FMath::IsFinite(Spacing)) return;
    TArray<double> Elevations,Levels;
    if(Watershed)Levels.SetNumUninitialized(Side*Side);
    Elevations.SetNumUninitialized(Side*Side);
    const auto At = [&](int32 X, int32 Y) { return NorthWest + FVector2D(X*Spacing,Y*Spacing); };
    const EParallelForFlags Flags = Side>=64 ? EParallelForFlags::None : EParallelForFlags::ForceSingleThread;
    ParallelFor(Side, [&](int32 Y)
    {
        for (int32 X=0; X<Side; ++X)
            Elevations[Y*Side+X] = PreviewHeight(At(X,Y),FVector2D::ZeroVector,Watershed?&Levels[Y*Side+X]:nullptr);
    }, Flags);
    // The elevation buffer is immutable during the layer pass. Adjacent
    // worker rows share reads only, and each owns its own output samples.
    Out.SetNum(Side*Side);
    ParallelFor(Side, [&](int32 Y)
    {
        for (int32 X=0; X<Side; ++X)
        {
            const int32 I = Y*Side+X;
            const FVector2D P = At(X,Y);
            if (X==0 || Y==0 || X==Side-1 || Y==Side-1)
            {
                Out[I] = Sample(P,Spacing);
                continue;
            }
            const double DX = (Elevations[I+1]-Elevations[I-1])/(2.*Spacing);
            const double DY = (Elevations[I+Side]-Elevations[I-Side])/(2.*Spacing);
            Out[I] = SampleKnown(P, Elevations[I], FMath::Sqrt(DX*DX+DY*DY),0.,Watershed?&Levels[I]:nullptr);
        }
    }, Flags);
}
