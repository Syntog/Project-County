#include "LabTerrain.h"
#include "LabHydrology.h"
#include "LabRegionField.h"

namespace LabGeology
{
    static double Unit(double X) { return FMath::Clamp(X,0.,1.); }
    static double Ramp(double A,double B,double X)
    {
        const double T=Unit((X-A)/(B-A));
        return T*T*(3.-2.*T);
    }

    static double BankReach(double Width)
    {
        return FMath::Min(.21,6000./Width);
    }

    // Continuous ledges with narrow risers. A hard floor() here would produce
    // unstable normals and flickering brush picks on the terrace margins.
    static double Ledges(double Z,double Interval,double Amount)
    {
        const double Level=Z/Interval;
        const double Whole=FMath::FloorToDouble(Level);
        return FMath::Lerp(Z,Interval*(Whole+Ramp(.28,.72,Level-Whole)),Amount);
    }
}

void FLabTerrain::GuideChannel()
{
    // Pull the main stem into nearby eroded lows and drainage corridors.
    // A weighted cross section avoids snapping between equally viable valleys.
    // Bake once per snapshot. Tributaries then attach to the adjusted path.
    constexpr int32 N=FLabRegionField::Side;
    constexpr double Step=1./(N-1);
    TArray<double> Guide;
    Guide.SetNumUninitialized(N);
    for(int32 I=0;I<N;++I)
    {
        const double X=I*Step-.5,Y=Trunk(X);
        double Sum=0.,Offset=0.;
        for(int32 J=-6;J<=6;++J)
        {
            const FVector4f G=RegionField->GeologyAt(X,Y+J*Step);
            const double Low=.25+1.3*(1.-G.X)+.9*G.Y+.45*G.Z+.25*(1.-G.W);
            const double Weight=(7-FMath::Abs(J))*Low*Low*Low;
            Offset+=J*Weight;
            Sum+=Weight;
        }
        Guide[I]=Step*Offset/Sum;
    }
    for(int32 Pass=0;Pass<3;++Pass)
    {
        double Left=Guide[0];
        for(int32 I=1;I<N-1;++I)
        {
            const double Mid=Guide[I];
            Guide[I]=.25*(Left+2.*Mid+Guide[I+1]);
            Left=Mid;
        }
    }
    ChannelGuide=MoveTemp(Guide);
}

FLabTerrain::FStrata FLabTerrain::Strata(double X,double Y) const
{
    using namespace LabGeology;
    // A folded belt of resistant rock across less competent deposits. Keep
    // metre-scale joints at large extents, independent of preview resolution.
    const double Scale=FMath::Max(28.,Recipe.Width/630.);
    const double Fold=.84*X-.54*Y+.034*Noise(7.*X,8.*Y,203);
    const double Rock=Ramp(-.64,.65,Noise(5.*X,5.*Y,204)
        +.42*Noise(22.*Fold,7.*Y,205)+.26*Noise(Scale*X,Scale*Y,206));
    if(RegionField)
    {
        const FVector4f G=RegionField->GeologyAt(X,Y);
        return {Rock,G.W,G.X,G.Y,G.Z};
    }
    // Small offline sketches and documents without the PCG field keep the
    // same channel geometry and use local relief as a runoff proxy.
    const double Grade=Ramp(-.7,.8,Noise(10.*X,12.*Y,207));
    const double Drain=1.-Ramp(.01,.29,FMath::Abs(Noise(9.*Fold,8.*Y,208)));
    return {Rock,Grade,.5,Drain,Drain*(1.-Grade)};
}

FLabTerrain::FChannel FLabTerrain::Channel(double X,double Y,const FStrata& Stone,double Radius,bool Flow,
    FChannelFootprint* Footprint) const
{
    using namespace LabGeology;
    FChannel C;
    const FVector2D Local=RiverSpace(X,Y);
    X=Local.X;
    Y=Local.Y;
    const double Centre=Trunk(X);
    C.Distance=FMath::Abs(Y-Centre);
    if(Radius<=0.)return C;
    const bool Canyon=RiverStyle==ELabRiver::Canyon;
    const bool Rapids=RiverStyle==ELabRiver::Rapids;
    const bool Braid=RiverStyle==ELabRiver::Braided;
    const bool Delta=RiverStyle==ELabRiver::Delta;
    const double Rock=Stone.Rock,Grade=Stone.Grade;
    const double Mobile=Recipe.Sediment*.01;
    const double Rough=Noise(37.*X,25.*Y,210);
    const double W=(1.07-.13*Rock-.08*Grade+.14*Noise(17.*X,.2,14)+.06*Rough);
    const double MainWidth=W*(Canyon?.54:Rapids?.72:Braid?.67:Delta?1.-.49*Ramp(-.22,.41,X):1.);
    const double Primary=C.Distance;
    C.Distance/=MainWidth;
    const double Margin=Footprint?12.*Footprint->Pitch.GetMax():0.;
    if(Footprint&&Primary<Margin)
    {
        const double Step=Footprint->Pitch.X;
        Footprint->Include(Primary,Radius*MainWidth,Footprint->Pitch.Y,
            FMath::Max(FMath::Abs(Trunk(X-Step)-Centre),FMath::Abs(Trunk(X+Step)-Centre)));
    }
    // Normalizing by channel width is right for the bed, but would force
    // even a kilometre-high ridge to descend over a tiny tributary's width.
    // Track a second distance in map units for the slope envelope.
    const bool TrackBanks=(Recipe.Region==ELabRegion::Mountains||Reference.Strength>0.)&&!Flow;
    if(TrackBanks)C.BankDistance=FMath::Min(BankReach(Recipe.Width),Primary-Radius*MainWidth);
    C.Energy=Unit((Rapids?.68:Canyon?.44:Braid?.23:Delta?.025:.13)
        +(.29*Grade+.23*Rock+.12*Rough)*(Delta?.29:1.));
    C.FloodWidth=FMath::Min(Recipe.Region==ELabRegion::Valley?.085:.044,8000./Recipe.Width)
        *(Canyon?.39:Rapids?.64:Braid?1.15:Delta?1.55:1.)*(1.13-.23*Rock-.18*Grade);

    // Add tangent vectors only where a path actually carries water. The
    // blending at junctions avoids jumps when two centre lines overlap.
    const double E=FMath::Min(.00015,.08*Radius);
    double Weight=0.;
    const auto Carry=[&](FVector2D Direction,double D,double Rate,double Influence=1.)
    {
        const double A=(1.-Ramp(.12,1.,D/Radius))*Influence;
        C.Velocity+=Direction.GetSafeNormal(1.e-20)*(A*Rate);
        Weight+=A;
    };
    if(Flow&&C.Distance<Radius)
        Carry(FVector2D(2.*E,Trunk(X+E)-Trunk(X-E)),C.Distance,1.);
    if(Braid||Delta)
    {
        // Channel islands are real dry land between submerged arms. The arms
        // meet repeatedly on a braid, but continue to diverge at the delta.
        // Keep their positions fixed when the overview widens thin streams.
        const double Base=RiverRadius();
        const double Furthest=Recipe.SeededWater?(Delta?.33:5.9*Base):(Delta?.16:3.7*Base);
        if(Primary<Furthest+FMath::Max3(.25,C.FloodWidth+Radius,Margin))
        {
            const int32 Count=Recipe.SeededWater?Arms.Num():(Delta?4:2);
            for(int32 Arm=0;Arm<Count;++Arm)
            {
                if(Recipe.SeededWater)
                {
                    const double Pad=Footprint?Footprint->Pitch.X:0.;
                    if(X<Arms[Arm].Start-Pad||X>Arms[Arm].End+Pad)continue;
                }
                const double Side=(Arm%2==0)?1.:-1.;
                const double Reach=Arm>=2?.55:1.;
                const auto Offset=[&](double U)
                {
                    if(Recipe.SeededWater)return ArmOffset(Arm,U,Base);
                    const double Drift=Noise(23.*U+.37*Arm,.83,211+Arm);
                    if(Delta)return Side*Reach*(.097+.019*Drift+.7*Base)
                        *Ramp(-.22+.06*Arm,.51,U);
                    const double Cycles=FMath::Max(31.,Recipe.Width/6200.);
                    return Side*Base*(1.08+Mobile+.45*Drift)
                        *(.56+.54*FMath::Sin(Cycles*U+Arm*1.9+Drift));
                };
                const double Width=W*(Delta?.36+.09*Reach:.42+.09*Mobile);
                const double Shift=Offset(X);
                const double DeltaY=FMath::Abs(Y-Centre-Shift);
                const double D=DeltaY/Width;
                if(Footprint&&DeltaY<Margin)
                {
                    const double Step=Footprint->Pitch.X;
                    const double Left=Trunk(X-Step)+Offset(X-Step);
                    const double Right=Trunk(X+Step)+Offset(X+Step);
                    Footprint->Include(DeltaY,Radius*Width,Footprint->Pitch.Y,
                        FMath::Max(FMath::Abs(Left-Centre-Shift),FMath::Abs(Right-Centre-Shift)));
                }
                C.Distance=FMath::Min(C.Distance,D);
                if(TrackBanks)C.BankDistance=FMath::Min(C.BankDistance,(D-Radius)*Width);
                if(Flow&&D<Radius)
                    Carry(FVector2D(2.*E,Trunk(X+E)+Offset(X+E)-Trunk(X-E)-Offset(X-E)),D,.75);
            }
        }
    }

    for(const FBranch& B:Branches)
    {
        const double Along=(Y-B.Y)*B.Side;
        const double T=FMath::Clamp(Along,0.,B.Length);
        const double Width=BranchWidth(B,T);
        // Reject only outside the maximum displacement of the winding path.
        // Both the valley relief and the entire floodplain must have faded.
        double Limit=Width*FMath::Min(Flow?FMath::Max(C.Distance,Radius):C.Distance,
            FMath::Max(.25,C.FloodWidth+Radius));
        // Taper the setback with the smallest streams as they first appear.
        const double Influence=FMath::Min(1.,Width/.12);
        if(TrackBanks)Limit=FMath::Max(Limit,Radius*Width+C.BankDistance*Influence);
        if(Footprint)Limit=FMath::Max(Limit,Margin);
        const double Swing=Recipe.SeededWater?.84*FMath::Min(T,.067):.54*FMath::Min(T,.08);
        const double Drift=Recipe.SeededWater?B.Bend:.32+.17*B.Bend;
        if(FMath::Abs(Along-T)>Limit||FMath::Abs(X-B.X+T*Drift)>Limit+Swing)continue;
        const double Axis=Tributary(B,T);
        const double DX=X-Axis;
        const double Cross=Along!=T?FMath::Sqrt(DX*DX+FMath::Square(Along-T)):FMath::Abs(DX);
        const double D=Cross/Width;
        if(Footprint&&Cross<Margin)
        {
            const double Step=Footprint->Pitch.Y;
            Footprint->Include(Cross,Radius*Width,Footprint->Pitch.X,
                FMath::Max(FMath::Abs(Tributary(B,FMath::Max(0.,T-Step))-Axis),FMath::Abs(Tributary(B,FMath::Min(B.Length,T+Step))-Axis)));
        }
        C.Distance=FMath::Min(C.Distance,D);
        if(TrackBanks)C.BankDistance=FMath::Min(C.BankDistance,(D-Radius)*Width/Influence);
        if(Flow&&D<Radius&&Along>0.)
        {
            const double A=FMath::Max(0.,T-E);
            Carry(FVector2D(Tributary(B,A)-Tributary(B,T+E),-B.Side*(T+E-A)),D,
                .55+.28*B.Reach,Ramp(0.,Radius,T));
        }
    }
    if(Weight>0.)
    {
        const double Speed=(.46+2.62*C.Energy)*(Delta?.75:1.);
        C.Velocity=MapSpace(C.Velocity.X,C.Velocity.Y)*(Speed/FMath::Max(1.,Weight));
    }
    const double FloodMargin=FMath::Max(0.,C.Distance-Radius);
    C.Flood=1.-Ramp(0.,C.FloodWidth,FloodMargin);
    if(C.Flood>0.)
    {
        // Low-energy channels sort fines into inside bends and sand bars.
        const double Size=FMath::Max(56.,Recipe.Width/330.);
        const double Drift=Noise(Size*X,Size*Y,218);
        C.Bars=Unit(Mobile*(Braid?1.65:Delta?1.83:1.26)*(.77+.46*Drift+.20*Rough)
            *(1.-.62*C.Energy));
    }
    return C;
}

double FLabTerrain::RaiseRidges(double X,double Y,const FStrata& Stone,double Z) const
{
    using namespace LabGeology;
    const double Wear=Recipe.Weathering*.01;
    const double Erosion=Recipe.Erosion*.01;
    const double Resistant=Stone.Rock*(1.-.54*Wear);
    const double Hills=Recipe.Hills*.01;
    const bool Mountains=Recipe.Region==ELabRegion::Mountains;
    const bool Rolling=Recipe.Region==ELabRegion::Hills||Recipe.Region==ELabRegion::Mixed;
    const double Size=Mountains?.117:Rolling?.046:Recipe.Region==ELabRegion::Valley?.025:.009;
    const double Spine=.84*X-.54*Y+.037*Noise(7.*X,8.*Y,203);
    const double Along=.54*X+.84*Y;
    const double Fold=Noise(8.*Spine,3.*Along,219)+.22*Noise(18.*Spine,12.*Along,220);
    const double Crest=FMath::Square(1.-Unit(FMath::Abs(Fold)));
    const double Rib=1.-FMath::Abs(Noise(47.*Spine,17.*Along,221));
    const double Uplift=Size*Hills*Recipe.Ridges*.01*(.62+.76*Resistant)
        *Crest*(.51+.49*Rib)*(1.-Wear*.27);
    Z+=Uplift*ReliefScale;
    // Weather weak beds faster. Talus accumulates below the exposed ledges
    // and the hydraulic drainage network cuts more deeply through soft beds.
    Z*=1.-Erosion*Stone.Drainage*(.30-.22*Resistant)-.09*Wear*(1.-Stone.Rock);
    Z+=ReliefScale*.0024*Stone.Deposit*(.01*Recipe.Sediment)*Erosion;
    const double Interval=FMath::Clamp(.0018*ReliefScale,1.5,22.)*(Mountains?1.6:1.);
    const double Tilt=Interval*(.56*Noise(X*12.,Y*12.,222)+.17*Rib);
    const double Shelf=Recipe.Terraces*.01*(.15+.85*Resistant)*Ramp(.001,.019,Z/ReliefScale);
    return FMath::Max(.04,Ledges(Z+Tilt,Interval,Shelf)-Tilt);
}

double FLabTerrain::CutChannel(double X,double Y,const FStrata& Stone,const FChannel& C,double Radius,double Z) const
{
    using namespace LabGeology;
    const bool Canyon=RiverStyle==ELabRiver::Canyon;
    const auto Shoulder=[&](double Elevation)
    {
        if(C.BankDistance<=0.)return Elevation;
        const double Reach=BankReach(Recipe.Width);
        if(C.BankDistance>=Reach)return Elevation;
        // Keep the original gentle banks. Above this grade, ease the excess
        // into a talus slope instead of pulling a high peak straight down.
        // Both the onset and the return to untouched relief are C1 continuous.
        const double Grade=(Canyon?1.22:.71)+.22*Stone.Rock;
        const double Allowance=.0009*ReliefScale+Grade*C.BankDistance*Recipe.Width;
        const double Excess=Elevation-Allowance;
        const double Return=Ramp(.46*Reach,Reach,C.BankDistance);
        double Original=Elevation;
        if(Excess>0.&&Recipe.Region==ELabRegion::Mountains)
        {
            const double Slope=Allowance+Excess/(1.+2.*Excess/Allowance);
            Original=FMath::Lerp(Slope,Elevation,Return);
        }
        if(Reference.Strength<=0.)return Original;
        const double GradeLimit=FMath::Clamp(.90*Reference.Steep,.022,.72)
            *(Canyon?1.28:1.)*(.72+.42*Stone.Rock);
        const double Ceiling=.24+GradeLimit*C.BankDistance*Recipe.Width;
        // A smooth minimum limits the ramp beside narrow streams without
        // requiring the entire hinterland to stand at river elevation.
        const double Low=Ceiling*Elevation/FMath::Sqrt(Ceiling*Ceiling+Elevation*Elevation);
        return FMath::Lerp(Original,FMath::Lerp(Low,Elevation,Return),Reference.Strength);
    };
    if(C.Flood<=0.)return Shoulder(Z);
    const bool Rapids=RiverStyle==ELabRiver::Rapids;
    const bool Delta=RiverStyle==ELabRiver::Delta;
    const double T=C.Distance/Radius;
    const double Size=FMath::Max(118.,Recipe.Width/56.);
    const double Joint=Noise(Size*X,Size*Y,223);
    const double Ledge=Stone.Rock*(1.-.006*Recipe.Weathering);
    if(T<1.)
    {
        // Scour pools in soft banks alternate with shallow resistant riffles.
        // Limit the depth on large maps rather than scaling to hundreds of m.
        const double Depth=(.64+FMath::Min(7.8,.00085*ReliefScale))
            *(Canyon?1.79:Rapids?.61:Delta?.55:1.);
        const double Bed=1.-FMath::Square(T);
        const double Scour=(1.+.23*(1.-Stone.Rock)-.42*C.Bars)
            *(1.-(.12+.37*C.Energy)*Joint);
        const double Riffles=1.-(Rapids?.44:.18)*Ledge*(.5+.5*Joint);
        return -Depth*Scour*Riffles*FMath::Lerp(Bed,Bed*(2.-Bed),Canyon?.83:.22*Ledge);
    }
    const double H=(C.Distance-Radius)/C.FloodWidth;
    const double BankMetres=Recipe.Width*(C.Distance-Radius);
    const double CutBank=Ramp(-.72,.65,Noise(34.*X,22.*Y,224)+.21*Joint);
    const double Slip=FMath::Lerp(.014,.165,CutBank*Ledge+.27*C.Energy);
    const double Angle=Canyon?.58+.6*Ledge:Delta?.006:Rapids?.17+.24*Ledge:Slip;
    const double Shelf=FMath::Min(BankMetres*Angle,ReliefScale*(Canyon?.021:.0037));
    const double Bar=(.09+FMath::Min(1.2,.00014*ReliefScale))*C.Bars*(1.+.54*Joint);
    const double Sill=Ramp(0.,.22,T-1.)*Bar;
    const double Rise=Canyon?Ramp(0.,.72,H):Ramp(.11,.99,H);
    const double Bluff=Z+(Canyon?ReliefScale*.015*Ledge*(1.-Ramp(.38,1.,H)):0.);
    const double Bank=FMath::Lerp(Shelf+Sill,Bluff,Rise);
    const double Steps=Recipe.Terraces*.01*(.59+.39*Ledge)*C.Flood;
    return Shoulder(Ledges(Bank,FMath::Clamp(ReliefScale*(Canyon?.0012:.00046),.6,12.),Steps));
}

double FLabTerrain::RiverSignal(double X,double Y,double Z,const FStrata& Stone,const FChannel& C,double Radius) const
{
    // Deep canyon rivers can be deeper than the old 16 m ocean cutoff.
    // Measure excess depth below the actual scoured bed before suppressing
    // the current downstream in lakes and offshore.
    if(Recipe.SeededWater&&Z< -2.&&C.Distance<Radius)
        Z-=CutChannel(X,Y,Stone,C,Radius,0.);
    return 1.-Reference.Strength*FMath::SmoothStep(2.,16.,-Z);
}

FVector2D FLabTerrain::WaterAt(FVector2D Position, FLabSample& S) const
{
    const FVector2D Site=Position+Origin;
    if(Watershed)
    {
        const auto W=Watershed->At(Site,0.,0.);
        const double Steep=FMath::SmoothStep(.09,.79,double(S.Slope));
        const double Flood=W.Flood*(1.-Steep);
        const FVector2D Velocity=S.Wet()&&S.Height>=-15.?W.Flow:FVector2D::ZeroVector;
        S.Floodplain=float(Flood);
        S.Sediment=float(Flood*Recipe.Sediment*.01*(1.-.8*W.Energy));
        S.Drainage=float(Flood);
        S.Current=float(FMath::Min(1.,Velocity.Size()/3.));
        S.Rapids=float(W.Energy*S.Current);
        S.River=Flood>0.?RiverStyle:ELabRiver::Auto;
        if(Recipe.Geology)
        {
            const FStrata Stone=Strata(Site.X/Recipe.Width,Site.Y/Recipe.Width);
            S.RockExposure=float(FMath::Clamp((.55*Stone.Rock+.73*Steep+.14*Stone.Grade)*
                (1.-.7*S.Sediment)*(1.-.0032*Recipe.Weathering),0.,1.));
            S.Drainage=float(FMath::Max(Flood,Stone.Drainage));
        }
        return Velocity;
    }
    if(!Recipe.Geology)return WaterFlow(Position);
    using namespace LabGeology;
    const double X=Site.X/Recipe.Width,Y=Site.Y/Recipe.Width;
    const FStrata Stone=Strata(X,Y);
    const double Radius=RiverRadius();
    const FChannel C=Channel(X,Y,Stone,Radius,S.Wet());
    const double Steep=Ramp(.10,.94,S.Slope);
    const double High=Ramp(.019,.13,S.Height/ReliefScale);
    // Reject submerged continuation of terrestrial drainage and sediment
    // in deep shelf water. Keep the full signal through the shallows.
    const double Shallow=RiverSignal(X,Y,S.Height,Stone,C,Radius);
    const double Flood=C.Flood*(1.-Steep)*(1.-High)*Shallow;
    const double Sediment=Unit(C.Bars*Flood+(Recipe.Sediment*.01)*Stone.Deposit*(1.-Steep)*Shallow);
    const double Exposure=Unit((.57*Stone.Rock+.70*Steep+.29*High+.14*Stone.Grade)
        *(1.-.69*Sediment)*(1.-.0032*Recipe.Weathering));
    S.RockExposure=float(Exposure);
    S.Sediment=float(Sediment);
    S.Floodplain=float(Flood);
    S.Drainage=float(FMath::Max(Stone.Drainage*Shallow,Flood));
    S.River=C.Flood*Shallow>0.?RiverStyle:ELabRiver::Auto;
    S.Current=float(Unit(C.Velocity.Size()*Shallow/3.1));
    // Turbulence also marks the narrow scoured bank for gravel placement.
    // A dry, sculpted dam over the bed never inherits the current beneath it.
    const double Splash=!S.Wet()&&Radius>0.&&C.Distance>=Radius?
        C.Energy*(1.-Ramp(.6,5.,S.Height))*(1.-Ramp(1.,1.55,C.Distance/Radius)):0.;
    S.Rapids=float(Unit((C.Energy*.83+.36*Steep+.19*Exposure)*
        Ramp(.09,.75,FMath::Max(Splash,double(S.Current)))));
    return C.Velocity*Shallow;
}
