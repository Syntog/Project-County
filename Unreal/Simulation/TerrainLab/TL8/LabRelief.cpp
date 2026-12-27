#include "LabRelief.h"
#include "LabTerrain.h"

namespace LabRelief
{
namespace
{
    struct FStudy
    {
        double GridMetres, IntervalMetres, WidthMetres, ReliefMetres, LocalReliefMetres;
        double Grade, SteepGrade, Directionality, DryFraction, ShelfFraction;
    };
    // Versioned TL3 data, in exact catalog order. Regenerate offline with
    // Terrain references/Tools/measure-contours.mjs. No runtime GIS dependency.
    constexpr FStudy Studies[]={
#include "LabContourMeasurements.inl"
    };
    static_assert(UE_ARRAY_COUNT(Studies)==38);
    struct FGroup { int32 First,Last; }; // Inclusive, one-based study numbers.
    constexpr FGroup Arkansas{1,4}, Iowa{5,8}, Kansas{9,10}, Maine{11,12}, Ohio{13,14},
        Carolina{15,16}, Hawaii{17,27}, Colorado{28,29}, Utah{30,31}, Minnesota{32,33},
        Mississippi{34,35}, Louisiana{36,37};

    struct FBand
    {
        double Relief=0., Local=0., Grade=0., Steep=0., Alignment=0., Dry=0., Shelf=0.;
        void Add(const FBand& B,double W)
        {
            Relief+=B.Relief*W; Local+=B.Local*W; Grade+=B.Grade*W; Steep+=B.Steep*W;
            Alignment+=B.Alignment*W; Dry+=B.Dry*W; Shelf+=B.Shelf*W;
        }
    };

    // Group first so a place with many exports does not outweigh a place
    // with only two. TL8 always evaluates at the same regional scale.
    FBand Sample(FGroup Group,double Width)
    {
        FBand Total;
        double Sum=0.;
        for(int32 I=Group.First;I<=Group.Last;++I)
        {
            const FStudy& S=Studies[I-1];
            const double Octaves=FMath::Log2(FMath::Max(3000.,Width)/S.WidthMetres);
            const double W=1./(1.+1.25*Octaves*Octaves);
            // Regional dry slopes are smoothed and quantized more strongly.
            // A coarse source can set range, but contributes less fine relief.
            const double Confidence=1./(1.+S.GridMetres/180.+S.IntervalMetres/80.);
            const double Whole=FMath::Max(S.ReliefMetres,.5*S.IntervalMetres);
            const double Local=FMath::Max(S.LocalReliefMetres,.5*S.IntervalMetres);
            const double Relief=FMath::Lerp(Local,Whole,FMath::SmoothStep(1400.,S.WidthMetres,Width));
            Total.Add({Relief,Local*Confidence,S.Grade*Confidence,S.SteepGrade*Confidence,
                S.Directionality,S.DryFraction,S.ShelfFraction},W);
            Sum+=W;
        }
        FBand Result;
        Result.Add(Total,1./Sum);
        return Result;
    }
}

const TCHAR* Sources(ELabRegion Region)
{
    switch(Region)
    {
    case ELabRegion::Coastal:return TEXT("Acadia and Barataria");
    case ELabRegion::Plains:return TEXT("Iowa and Mississippi");
    case ELabRegion::Mountains:return TEXT("Colorado, Carolina and Ouachita");
    case ELabRegion::Hills:return TEXT("Flint Hills, Hocking and Ouachita");
    case ELabRegion::Lakes:return TEXT("Voyageurs, Minnesota");
    case ELabRegion::Valley:return TEXT("Mississippi, Iowa and Ouachita");
    case ELabRegion::Islands:return TEXT("Hawaiian Islands and Maui Nui");
    default:return TEXT("Canyonlands and regional studies");
    }
}

FProfile Profile(const FLabRecipe& R)
{
    const double Width=R.PhysicalScale?RegionMetres:R.Width;
    FBand B;
    const auto Use=[&](FGroup Group,double Weight){B.Add(Sample(Group,Width),Weight);};
    switch(R.Region)
    {
    case ELabRegion::Plains:Use(Iowa,.87);Use(Mississippi,.13);break;
    case ELabRegion::Hills:Use(Kansas,.48);Use(Ohio,.32);Use(Arkansas,.20);break;
    case ELabRegion::Mountains:Use(Colorado,.53);Use(Carolina,.33);Use(Arkansas,.14);break;
    case ELabRegion::Coastal:Use(Maine,.69);Use(Louisiana,.31);break;
    case ELabRegion::Lakes:Use(Minnesota,1.);break;
    case ELabRegion::Valley:Use(Mississippi,.33);Use(Iowa,.18);Use(Arkansas,.49);break;
    case ELabRegion::Islands:Use(Hawaii,1.);break;
    default:
        Use(Utah,.38);Use(Colorado,.12);Use(Carolina,.07);Use(Arkansas,.07);
        Use(Ohio,.05);Use(Iowa,.05);Use(Kansas,.05);Use(Minnesota,.05);
        Use(Hawaii,.04);Use(Maine,.04);Use(Mississippi,.04);Use(Louisiana,.04);break;
    }

    FProfile P;
    P.Strength=FMath::Clamp(.01*R.ReferenceStrength,0.,1.);
    const double ReliefControl=.16+.0168*R.Hills;
    const double Small=FMath::Min(1.,FMath::Sqrt(Width/3200.));
    // Use the original continental download solely for long wavelengths.
    // Its ~3.7 km cells cannot describe local grades or river boundaries.
    const auto& Continent=Studies[37];
    const double Wide=FMath::SmoothStep(60000.,1000000.,Width);
    const double Regional=Wide*FMath::Sqrt(B.Relief*Continent.ReliefMetres)*.34;
    P.Relief=FMath::Clamp((B.Relief*Small+Regional)*ReliefControl,1.,FMath::Min(4200.,.24*Width));
    P.Local=FMath::Min(B.Local*Small*ReliefControl,P.Relief);
    P.Grade=B.Grade;
    P.Steep=B.Steep;
    P.Alignment=FMath::Clamp(B.Alignment*2.4+Wide*Continent.Directionality,0.,1.);
    P.Plains=Sample(Mississippi,Width).Relief/FMath::Max(1.,B.Relief);
    P.Benches=FMath::Clamp((B.Steep/FMath::Max(.003,B.Grade)-1.4)*.65,0.,1.);
    P.Coast=B.Dry;
    P.Shelf=B.Shelf;

    FRandomStream Stream(R.Seed);
    const bool NewIslands=R.SeededWater&&R.Region==ELabRegion::Islands;
    const double Angle=(Stream.FRand()-.5)*(NewIslands?UE_TWO_PI:1.25);
    P.Cos=FMath::Cos(Angle);
    P.Sin=FMath::Sin(Angle);
    // Unequal elliptical peaks along the same curved, submerged ridge.
    // Shelf width depends on the island-chain and Maui Nui channel studies.
    const double Support=.5*(Studies[17].ShelfFraction+P.Shelf);
    if(NewIslands)
    {
        // Vary the whole shelf and the position of the high island, including
        // chains with a secondary ridge off the main volcanic axis.
        const double Offset=.34*(Stream.FRand()-.5);
        const double Arc=.10+.11*Stream.FRand();
        const double Phase=UE_TWO_PI*Stream.FRand();
        const double Frequency=5.+6.*Stream.FRand();
        const int32 Main=Stream.RandRange(1,5);
        for(int32 I=0;I<7;++I)
        {
            const double X=(I-3)*.119+(Stream.FRand()-.5)*.104;
            const double Y=Offset+Arc*FMath::Sin(Frequency*X+Phase)+(Stream.FRand()-.5)*.18;
            const double Mass=I==Main?1.:.23+.62*Stream.FRand();
            const double Length=.034+.05*Mass+.08*Support;
            P.Peaks[I]={X,Y,1./Length,1./(Length*(.78+.76*Stream.FRand())),Mass};
        }
        if(R.PhysicalScale)
        {
            // Surround the original chain with independent volcanic belts.
            // Bins only accelerate lookup. Every overlapping shelf is indexed
            // across its entire footprint, including adjoining bins.
            P.Archipelago.SetNum(FProfile::Bins*FProfile::Bins);
            const auto AddPeak=[&](const FProfile::FPeak& Peak)
            {
                const double RX=4./Peak.InvLength,RY=4./Peak.InvWidth;
                for(int32 V=FProfile::Bin(Peak.Y-RY);V<=FProfile::Bin(Peak.Y+RY);++V)
                for(int32 U=FProfile::Bin(Peak.X-RX);U<=FProfile::Bin(Peak.X+RX);++U)
                    P.Archipelago[U+V*FProfile::Bins].Add(Peak);
            };
            for(const auto& Peak:P.Peaks)AddPeak(Peak);
            for(int32 Chain=0;Chain<320;++Chain)
            {
                // Scatter chains across the complete rotated survey. Neither
                // the positions nor the number of peaks depend on the crop.
                const double East=Stream.FRandRange(-10.f,10.f);
                const double South=Stream.FRandRange(-10.f,10.f);
                const double Direction=Stream.FRand()*UE_TWO_PI;
                const double Tilt=Stream.FRandRange(-.21f,.21f);
                const double Scale=.68+1.18*Stream.FRand();
                const int32 Count=Stream.RandRange(3,9);
                for(int32 J=0;J<Count;++J)
                {
                    const double Mass=.24+.76*Stream.FRand();
                    const double Run=Scale*.126*(J-.5*(Count-1));
                    const double ArcAngle=Direction+Tilt*J;
                    const double X=East+Run*FMath::Cos(ArcAngle)+.095*(Stream.FRand()-.5);
                    const double Y=South+Run*FMath::Sin(ArcAngle)+.095*(Stream.FRand()-.5);
                    const double Length=Scale*(.034+.05*Mass+.08*Support);
                    const double Span=Length*(.73+.76*Stream.FRand());
                    if(X*X+Y*Y>.50)AddPeak({X,Y,1./Length,1./Span,Mass});
                }
            }
        }
        return P;
    }
    for(int32 I=0;I<7;++I)
    {
        const double X=(I-3)*.129+(Stream.FRand()-.5)*.039;
        const double Y=.073*FMath::Sin(10.*X+Angle)+(Stream.FRand()-.5)*.142;
        const double Mass=I==3?1.:(I==1||I==5?.68:.26)+.26*Stream.FRand();
        const double Length=.037+.046*Mass+.08*Support;
        P.Peaks[I]={X,Y,1./Length,1./(Length*(.89+.56*Stream.FRand())),Mass};
    }
    return P;
}
}

double FLabTerrain::ReferenceHeight(double X,double Y,double Base,double Banks,double Belt,double Downs,
    const FStrata& Stone,double& IslandShore) const
{
    const LabRelief::FProfile& P=Reference;
    const double Scale=Recipe.PhysicalScale?LabRelief::RegionMetres:Recipe.Width;
    const double Factor=Recipe.Width/Scale;
    const FVector2D Survey(X,Y);
    X*=Factor;
    Y*=Factor;
    const double A=P.Cos*X+P.Sin*Y, B=P.Cos*Y-P.Sin*X;
    const double U=A+.032*Noise(4.*A,5.*B,370);
    const double V=B+.040*Noise(5.*A,3.*B,371);
    const double Curve=Noise(6.*U,4.*V,372);
    const double Across=V+.034*Curve;
    const auto Smooth=[](double Lo,double Hi,double Value){return FMath::SmoothStep(Lo,Hi,Value);};
    // The field, the grade estimator, exports and the mesh all use the same
    // map-space coordinates. Zoom changes sampling density only.
    const double East=A*Scale, South=B*Scale;
    const double Wear=.01*Recipe.Erosion;
    const double Rough=.01*Recipe.Roughness;
    const bool Fitted=Recipe.TerrainHydrology||Recipe.PhysicalScale;
    const double Joint=Noise(East/840.,South/760.,374);
    const double Warp=East+31.*Joint;
    const double Swale=Fitted?
        Noise((.8*East+.6*South)/585.,(.8*South-.6*East+72.*Joint)/(318.+184.*P.Alignment),375):
        Noise(Warp/310.,South/(316.+184.*P.Alignment),375);
    const double Fine=Noise(Warp/83.,South/96.,376)+.25*Noise(East/24.,South/21.,377)
        +.058*Noise(East/6.4,South/5.2,378);
    const double Folds=Noise((2.9-1.3*P.Alignment)*U,6.5*Across,379);
    // A local joint should never displace a regional divide by kilometres.
    const double Break=Fitted?FMath::Min(.10,1200./Scale):.10;
    const double Spines=1.-Smooth(.018,.85,FMath::Abs(Folds+Break*Joint));
    const double Spur=Noise(14.*U,19.*V+.82*Folds,380);
    const double Gap=Smooth(.12,.79,Noise(5.4*U,2.1*V,381));
    // Deep cuts follow actual drainage. The zero contours of the shorter
    // swale field form closed loops, so don't excavate those as valleys.
    const double Hollow=Fitted?Stone.Drainage*(1.-Spines):
        1.-Smooth(.01,.36,FMath::Abs(Swale+.13*Joint));
    const double Catchment=FMath::Clamp(.46*Stone.Drainage+.54*Hollow,0.,1.);
    const double Old=FMath::Max(0.,Base/ReliefScale-.0015);
    const double Terrace=.01*Recipe.Terraces;
    const double Crest=.54+.0092*Recipe.Ridges;
    const double CloseScale=FMath::Min(1.,Scale/3600.);
    double Form=0., Detail=1., Grain=1.;
    // Keep a contribution from the existing geology/PCG surface within each
    // type. It carries regional divides, erosion, bedding and sediment masks.
    switch(Recipe.Region)
    {
    case ELabRegion::Plains:
        Form=.24+.39*Downs+.17*Belt+21.*Old+.079*Curve-.12*Wear*Catchment;
        Detail=.73;
        break;
    case ELabRegion::Hills:
        Form=.12+.49*Downs+.30*Spines*Crest+.12*Spur+4.5*Old-.15*Wear*Catchment;
        break;
    case ELabRegion::Mountains:
    {
        const double Range=(.35+.65*Belt)*(.26+.74*Spines)*(.99-.59*Gap);
        Form=.085+.16*Downs+1.03*Range*Crest+.92*Old
            +(.14*Spur-.19*Wear*Catchment)*(.25+.75*Range);
        if(Fitted)
        {
            // Exposed ribs rise along the strike of the range. Cap their
            // height in metres, independently of the world width.
            const double Rib=1.-Smooth(.025,.64,FMath::Abs(Swale+.25*Joint));
            const double Exposure=Smooth(-.64,.67,Joint+.42*Spur);
            const double Height=FMath::Min(115.,.65*P.Local)*CloseScale;
            Form+=Height*Rib*(.35+.65*Exposure)*(.01*Recipe.Ridges)/P.Relief;
        }
        Grain=.42+.85*Range;
        break;
    }
    case ELabRegion::Lakes:
        Form=.15+.32*Downs+.24*Belt+.22*Spines+8.4*Old+.11*Spur;
        Detail=.71;
        break;
    case ELabRegion::Valley:
    {
        // The low Mississippi plain and the tributary hills have different
        // local relief. Follow the trunk around bends and leave traces of an
        // older meander on the elevated bench, beyond the current bed.
        const FVector2D Path=RiverSpace(Survey.X,Survey.Y);
        const double D=Recipe.TerrainHydrology?ValleyLowland(Survey.X,Survey.Y):Recipe.Rivers>0?Path.Y-Trunk(Path.X):B;
        const double Rise=Smooth(.035,.205,FMath::Abs(D)+.024*Curve);
        const double High=.64*Rise+.36*Smooth(.04,.23,Banks);
        const double Cutoff=1.-Smooth(.002,.015,FMath::Abs(D-.069-.033*Noise(Path.X*9.,.31,385)));
        const double Flat=FMath::Clamp(P.Plains,.035,.25);
        Form=Flat*(.62+.31*Downs+.19*Curve-.29*Cutoff)
            +High*(.21+.28*Downs+.28*Spines*Crest+2.85*Old+.095*Spur);
        Detail=FMath::Lerp(Flat,1.,High);
        break;
    }
    case ELabRegion::Coastal:
    {
        const double Headland=Smooth(-.6,.65,Noise(3.2*X,4.6*Y,416)+.42*Belt);
        Form=.025+(.13+.36*Downs+.35*Spines+2.9*Old+.11*Spur)*Headland;
        Detail=.058+.94*Headland;
        break;
    }
    case ELabRegion::Islands:
    {
        // Peaks have separate crests but their broad submerged shoulders
        // add together. A low saddle can join only the deeper contours.
        // The shelf follows the broad ridge. On land the resistant spurs
        // project through the surf, with inlets cutting between them.
        // Warp the volcanic chain at island scale, then limit the two
        // short wavelengths in metres. Scaling a 310 m swale with the map
        // used to fold a cone back over itself many times on a large island.
        const double SwaleShift=Fitted?FMath::Min(.011,40./Scale):.011;
        const double JointShift=Fitted?FMath::Min(.008,80./Scale):.008;
        const double RidgeU=U+(Fitted?.014:.027)*Spur+SwaleShift*Swale;
        const double RidgeV=V+(Fitted?.015:.032)*Noise(17.*U-.63*Spur,14.*V,423)+JointShift*Joint;
        double Cones=0.,Shelf=0.;
        const auto AccumulatePeak=[&](const LabRelief::FProfile::FPeak& Peak)
        {
            const double Offshore=FMath::Square((U-Peak.X)*Peak.InvLength)+FMath::Square((V-Peak.Y)*Peak.InvWidth);
            if(Offshore>=16.)return;
            const double R2=FMath::Square((RidgeU-Peak.X)*Peak.InvLength)+FMath::Square((RidgeV-Peak.Y)*Peak.InvWidth);
            const double Foot=FMath::Max(0.,1.-.58*R2);
            Cones=FMath::Max(Cones,Peak.Height*Foot*Foot);
            if(Offshore<5.5)Shelf+=FMath::Square(1.-Offshore/5.5)*Peak.Height;
        };
        if(P.Archipelago.IsEmpty())
        {
            for(const auto& Peak:P.Peaks)AccumulatePeak(Peak);
        }
        else
        {
            const int32 Index=P.Bin(U)+P.Bin(V)*P.Bins;
            for(const auto& Peak:P.Archipelago[Index])AccumulatePeak(Peak);
        }
        // Keep bays and headlands, but don't let metre-scale noise
        // repeatedly split the coastal shelf into tiny isolated summits.
        const double Surf=Fitted?
            .042*Joint*FMath::Min(1.,28000./Scale)+.037*Swale*FMath::Min(1.,9700./Scale)
                +.015*Fine*FMath::Min(1.,2300./Scale):
            .042*Joint+.037*Swale+.015*Fine;
        const double Fray=(.095*Spur+Surf)*Smooth(.015,.27,Shelf)*(1.+.012*(Recipe.CoastComplexity-50));
        const double Sea=.01*Recipe.Ocean;
        IslandShore=.83*Cones+(.079+.11*P.Shelf)*Shelf+Fray+.026*Curve
            -(.135+.41*Sea-.063*P.Coast);
        Form=.024+Cones*(.79+.14*Spur-.18*Wear*Catchment)+.28*Old+.026*Belt;
        Detail=(Fitted?.40:1.)*(.15+.85*Smooth(.01,.48,Cones));
        break;
    }
    default:
    {
        // Break a plateau into benches above a branching canyon. Blend its
        // edges with hills and plains using one shared drainage network.
        const double Plateau=Smooth(.25,.82,Belt+.15*Curve);
        const double Level=.35+.45*Downs+.24*Spines+.22*Spur;
        const double Bench=FMath::FloorToDouble(4.*Level);
        const double Ledge=(Bench+Smooth(.30,.70,4.*Level-Bench))*.25;
        const double Canyon=1.-Smooth(.025,.27,FMath::Abs(Folds+.11*Spur));
        const double Top=.34+FMath::Lerp(Level,Ledge,Terrace*P.Benches)-.64*Canyon*(.45+.55*Wear);
        Form=.92*Old+FMath::Lerp(.062+.19*Downs+.063*Spines,Top,Plateau);
        Detail=.22+.78*Plateau;
        Grain=1.-.68*Plateau*(1.-Canyon);
        break;
    }
    }
    const double ValleyDepth=(.09+.19*Wear)*Catchment;
    // Soft secondary crests run along the local strike. Their contribution
    // is positive and bounded even on the high-relief contour profiles.
    const double Local=Fitted?.13*Joint+.105*Crest*Smooth(-.14,.85,Swale+.3*Joint):
        .25*Joint+.135*Swale;
    const double Texture=P.Local*(Local-ValleyDepth)
        + FMath::Min(.09*P.Relief,CloseScale*(17.*P.Grade+4.*P.Steep))*Fine;
    const double Target=Form*P.Relief+Texture*Detail*Grain*(.21+1.58*Rough)*CloseScale;
    // Smooth the foot of the dry surface; channels, basins and the coast
    // handle true zero crossings afterwards. Sculpted heights come last.
    const double Rounding=.035*P.Relief;
    return .04+.5*(Target+FMath::Sqrt(Target*Target+Rounding*Rounding));
}
