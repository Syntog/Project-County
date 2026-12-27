#include "LabTerrain.h"
#include "LabWorld.h"

namespace
{
    // Quintic gradient noise with its analytic derivative. The slope of
    // each fold guides the smaller spurs and hollows that grow on it.
    struct FFold
    {
        double Value;
        FVector2D Grade;
    };

    FVector2D Direction(uint32 Hash)
    {
        Hash=(Hash^(Hash>>16))*0x7feb352du;
        Hash=(Hash^(Hash>>15))*0x846ca68bu;
        constexpr double D=.7071067811865475, C=.9238795325112867, S=.3826834323650898;
        static const FVector2D Gradients[]={
            {1,0},{C,S},{D,D},{S,C},{0,1},{-S,C},{-D,D},{-C,S},
            {-1,0},{-C,-S},{-D,-D},{-S,-C},{0,-1},{S,-C},{D,-D},{C,-S}};
        return Gradients[Hash>>28];
    }

    FFold Fold(FVector2D P,uint32 Salt)
    {
        const int32 I=FMath::FloorToInt32(P.X),J=FMath::FloorToInt32(P.Y);
        const double X=P.X-I,Y=P.Y-J;
        constexpr uint32 East=0x8da6b343u, South=0xd8163841u;
        const uint32 H=uint32(I)*East+uint32(J)*South;
        const FVector2D A=Direction(H^Salt),B=Direction((H+East)^Salt);
        const FVector2D C=Direction((H+South)^Salt),D=Direction((H+East+South)^Salt);
        const double NW=A.X*X+A.Y*Y, NE=B.X*(X-1.)+B.Y*Y;
        const double SW=C.X*X+C.Y*(Y-1.), SE=D.X*(X-1.)+D.Y*(Y-1.);
        const auto Weight=[](double T){return T*T*T*(10.+T*(6.*T-15.));};
        const auto Slope=[](double T){return 30.*FMath::Square(T*(T-1.));};
        const double U=Weight(X),V=Weight(Y);
        const double N=FMath::Lerp(NW,NE,U),R=FMath::Lerp(SW,SE,U);
        const FVector2D G=FMath::Lerp(FMath::Lerp(A,B,U),FMath::Lerp(C,D,U),V);
        return {FMath::Lerp(N,R,V),G+FVector2D(Slope(X)*FMath::Lerp(NE-NW,SE-SW,V),Slope(Y)*(R-N))};
    }

    // Blend short cuts along the fall line of the parent slope. Each
    // section has a low centre and two banks, with a small turn and offset
    // at each lattice site. A cut on a broad spur steers the next fork.
    FFold Flutes(FVector2D P,FVector2D Slope,uint32 Salt)
    {
        const int32 I=FMath::FloorToInt32(P.X),J=FMath::FloorToInt32(P.Y);
        const double X=P.X-I,Y=P.Y-J;
        const double G2=Slope.SizeSquared();
        const double Inv=1./FMath::Sqrt(.18+G2);
        const FVector2D Down=Slope*Inv;
        const FVector2D Cross(-Down.Y,Down.X);
        const double U=X*X*(3.-2.*X),V=Y*Y*(3.-2.*Y);
        FFold Result{0.,FVector2D::ZeroVector};
        for(int32 B=0;B<=1;++B)for(int32 A=0;A<=1;++A)
        {
            const uint32 H=uint32(I+A)*0x8da6b343u+uint32(J+B)*0xd8163841u;
            const FVector2D Jitter=Direction(Salt^H);
            const FVector2D Axis=Cross+Down*(.27*Jitter.Y);
            const double T=1.45*((X-A)*Axis.X+(Y-B)*Axis.Y)+.47*Jitter.X;
            const double R=T*T;
            if(R>=1.)continue;
            const double W=(A?U:1.-U)*(B?V:1.-V);
            const double Cut=(7.*R-1.)*FMath::Square(1.-R);
            const double Rate=1.45*T*(18.-42.*R)*(1.-R);
            Result.Value+=W*Cut;
            Result.Grade+=Axis*(W*Rate);
        }
        const double Strength=G2/(.18+G2);
        return {Strength*Result.Value,Result.Grade*Strength};
    }

    // Only the mesh filters detail. Physical samples, slope queries and
    // exports all evaluate every band at the original map coordinates.
    double ResolveBand(double Pitch,double Length)
    {
        return 1.-FMath::SmoothStep(1./6.,.385,Pitch/Length);
    }
}

void FLabTerrain::PrepareLandforms()
{
    ShapeWeight=FMath::Clamp(Recipe.LocalRelief*.0125,0.,1.25);
    // Profile controls the vertical scale and the balance of hard shoulders
    // and rounded slopes. Keep some relief even on a nearly flat plain.
    switch(Recipe.Region)
    {
        case ELabRegion::Plains:    Upland=.055; break;
        case ELabRegion::Valley:    Upland=.32; break;
        case ELabRegion::Lakes:     Upland=.225; break;
        case ELabRegion::Coastal:   Upland=.31; break;
        case ELabRegion::Hills:     Upland=.40; break;
        case ELabRegion::Mixed:     Upland=.63; break;
        case ELabRegion::Islands:   Upland=Recipe.TerrainHydrology?.39:.71; break;
        case ELabRegion::Mountains: Upland=1.; break;
        default: Upland=.4; break;
    }
    const double Measured=FMath::Clamp(2.8*Reference.Grade+.62*Reference.Steep,.04,1.);
    Upland=FMath::Lerp(Upland,Measured,.28*Reference.Strength);
    Furrows=(.22+.006*Recipe.Erosion)*(.73+.4*Upland);
    const double Relief=(.38+.0124*Recipe.Hills)*(.45+.011*Recipe.Roughness);
    const double Formation=(.018+.126*Upland)*Relief;
    const double Bedrock=(.049+.092*Upland)*(.36+.0128*Recipe.Roughness);
    const double Strike=FMath::Atan2(Reference.Sin,Reference.Cos)+(Seed%997u)*.00315;
    // Leave the broadest contours and watershed divides to the regional
    // generator. Interleave fixed physical scales so a 20 m rise still has
    // structure when the chosen world spans a thousand miles.
    constexpr double Lengths[]={22500.,9000.,3600.,1440.,576.,230.4,92.16,36.864,14.7456,5.89824,2.359296,.9437184};
    for(int32 I=0;I<UE_ARRAY_COUNT(Lengths);++I)
    {
        const double L=Lengths[I];
        const double Fit=FMath::SmoothStep(3.,10.,Recipe.Width/L);
        if(Fit<=0.)continue;
        const double Small=1./(1.+L/54.);
        const double Grade=FMath::Lerp(Formation,Bedrock,Small);
        const double LongFalloff=1./FMath::Sqrt(1.+L/770.);
        const double Intermediate=FMath::SmoothStep(26.,800.,L);
        const double Amplitude=Grade*L*LongFalloff*Fit*(1.+Intermediate*(.54+.76*Upland));
        const double Angle=Strike+I*2.196+(.34+.49*Reference.Alignment)*FMath::Sin(1.41*I);
        const double Aspect=1.+(.26+.5*Upland+.38*Reference.Alignment)*(I%2?.53:1.);
        Bands.Add(FLandBand{FVector2D(FMath::Cos(Angle),FMath::Sin(Angle)),L,Amplitude,Aspect,
            Seed^(0x9e3779b9u*uint32(640+I))});
    }
}

double FLabTerrain::LocalDrainage(FVector2D P,double Pitch) const
{
    // Signed catchment signal shared by erosion and habitat. The shoulders
    // of the same winding swale are drier than its low, sheltered centre.
    const double Large=ResolveBand(Pitch,5600.);
    if(Large<=0.)return 0.;
    const double X=.893*P.X-.45*P.Y,Y=.45*P.X+.893*P.Y;
    const double A=Noise(X/3920.,Y/5820.,534);
    const double B=Noise((X+570.*A)/915.,Y/690.,535);
    const double Plain=Large*(-.32*A+.24*(.42-FMath::Abs(A)))+
        ResolveBand(Pitch,1260.)*(.54*(.37-FMath::Abs(B))-.16*B);
    const double Local=ResolveBand(Pitch,340.);
    if(Local<=0.)return Plain;
    const double Bend=Noise((Y-72.*B)/133.,X/198.,536);
    const double Channel=Noise((X+42.*Bend)/217.,(Y+22.*B)/368.,537)+.19*B;
    const double Stream=1.-FMath::SmoothStep(.015,.35,FMath::Abs(Channel));
    const double Branch=1.-FMath::SmoothStep(.02,.26,FMath::Abs(Bend+.41*Channel));
    return Plain+Local*(.68*Stream+.42*Branch*(1.-Stream)-.31-.24*Channel);
}

void FLabTerrain::AddBands(FVector2D P,double Level,double Pitch,const FStrata& Stone,double Flood,
    int32 Start,int32 End,double& Offset,FVector2D& Slope,double& Parent) const
{
    const double Rock=Recipe.Geology?Stone.Rock:.46;
    const double Deposit=FMath::Max(Flood,Stone.Deposit);
    const double Resistant=Rock*(1.-.006*Recipe.Weathering)*(1.-.8*Deposit);
    const double Uplift=.85+.46*Resistant+.20*Stone.Grade-.41*Deposit;
    for(int32 I=Start;I<End;++I)
    {
        const FLandBand& Band=Bands[I];
        const double L=Band.Wavelength;
        const double Visible=ResolveBand(Pitch,L);
        if(Visible<=0.)break;
        const FVector2D U=Band.Axis,V(-U.Y,U.X);
        const FVector2D Bend=Slope*(.24/FMath::Sqrt(1.+Slope.SizeSquared()));
        const FVector2D Q=P/L+Bend;
        const FFold Layer=Fold(FVector2D(FVector2D::DotProduct(U,Q)/Band.Aspect+.293,
            FVector2D::DotProduct(V,Q)-.418),Band.Salt);
        const double H=Layer.Value;
        // A smaller cut follows each broad low, while exposed rock on
        // the upper flank hardens into successive spurs and short benches.
        const double Axis=H+.19*Parent;
        const double Low=1.-FMath::SmoothStep(.01,.245,FMath::Abs(Axis));
        const double High=FMath::SmoothStep(-.19,.26,Parent+.36*H);
        const double Incision=Furrows*(.28+.72*(1.-High))*(.67+.33*Stone.Drainage);
        const double Shoulder=Resistant*High*(.2+.007*Recipe.Ridges);
        const double Ridge=.26-FMath::Sqrt(.0036+Axis*Axis);
        const double Branch=Furrows*(.53+.46*Upland)*FMath::SmoothStep(6.,85.,L)*
            (1.-.46*Deposit)*ResolveBand(Pitch*1.4,L);
        const FFold Rill=Branch>0.?Flutes(P/(L*1.35)+Bend,Slope,Band.Salt^0x1c90f943u):
            FFold{0.,FVector2D::ZeroVector};
        double Form;
        if(Recipe.TerrainHydrology)
        {
            // A fold may go below datum, but strengthening its rocky crest
            // must only add relief. Keep cuts in hollows, away from spurs.
            const double Spine=1.-FMath::SmoothStep(.02,.43,FMath::Abs(Axis));
            const double Protection=High*Spine;
            const double Spur=Shoulder*(.24*Spine+.12*FMath::Max(0.,H));
            const double Scour=Branch*Rill.Value-Incision*.36*(Low-.42);
            Form=H+Spur+Scour-Protection*FMath::Min(0.,Scour);
        }
        else Form=H*(1.-.29*Shoulder)+Shoulder*Ridge-Incision*.36*(Low-.42)+Branch*Rill.Value;
        const double A=Band.Amplitude*Uplift;
        // Shallow ground has less room for broad folds, while retaining
        // its smaller shelves, rills and roughness right down to the bank.
        const double Room=Level/FMath::Sqrt(Level*Level+1.35*A*A);
        Offset+=Form*Visible*A*Room;
        Slope=Slope*.58+U*(Layer.Grade.X/Band.Aspect)+V*Layer.Grade.Y+Rill.Grade*(.51*Branch);
        Parent=.64*H+.36*Parent;
    }
}

double FLabTerrain::LocalHeight(FVector2D P,double Z,double Pitch,const FStrata& Stone,double Flood) const
{
    if(Z==0.)return Z;
    const double Level=FMath::Abs(Z);
    const double Wash=LocalDrainage(P,Pitch);
    double Offset=-(1.4+6.*Upland)*Wash*(.42+.0116*Recipe.Erosion);
    FVector2D Slope=FVector2D::ZeroVector;
    double Parent=0.;
    int32 Start=0;
    if(World&&World->Split>0)
    {
        const FVector4f Saved=World->Landforms(P.X/Recipe.Width,P.Y/Recipe.Width,Pitch);
        Offset+=Saved.X;
        Slope=FVector2D(Saved.Y,Saved.Z);
        Parent=Saved.W;
        Start=World->Split;
    }
    AddBands(P,Level,Pitch,Stone,Flood,Start,Bands.Num(),Offset,Slope,Parent);
    // Preserve every zero crossing, including dry islands and submerged
    // river beds. The rational limit has unit derivative for small changes.
    const double Change=Offset*ShapeWeight*(Z>0.?1.:.25);
    const double Limit=.72*Level;
    return Z+Change*Limit/FMath::Sqrt(Change*Change+Limit*Limit);
}
