#include "LabTerrain.h"
#include "LabHydrology.h"
#include "LabRegionField.h"

// Each decision has a stable address. Changing lake count, tributary density
// or camera coverage cannot advance a random stream used by another feature.
double FLabTerrain::WaterRandom(uint32 Index)const
{
    uint32 H=Seed^((uint32(Recipe.Region)+1u)*0x91e10da5u)^(Index*0x9e3779b9u);
    H=(H^(H>>16))*0x7feb352du;
    H=(H^(H>>15))*0x846ca68bu;
    return double((H^(H>>16))>>8)/16777216.;
}

void FLabTerrain::PrepareWater()
{
    const FVector2D Directions[]={{1,0},{0,1},{-1,0},{0,-1}};
    Downstream=Directions[int32(4.*WaterRandom(1))];
    const double Angle=(WaterRandom(8)-.5)*1.43;
    InlandNormal=MapSpace(FMath::Cos(Angle),FMath::Sin(Angle));
    CoastOffset=.21*(WaterRandom(9)-.5);
    CoastBend=.052+.092*WaterRandom(10);
    CoastPhase=UE_TWO_PI*WaterRandom(11);
    CoastFrequency=5.+7.*WaterRandom(12);
    if(Recipe.TerrainHydrology)return;
    RouteRiver();
    if(Recipe.Rivers>0)PlaceTributaries();
    if(Recipe.Lakes>0)PlaceBasins();
}

void FLabTerrain::RouteRiver()
{
    // Least-cost path through a low-resolution slice of the whole map.
    // The two ends, regional bends and eroded low ground steer the route.
    // No prescribed waypoint in the interior. Lateral movement is bounded
    // so a single low patch cannot pull the entire river across the map.
    constexpr int32 N=65,Half=26,Rows=Half*2+1;
    constexpr double Step=1./(N-1);
    const double Start=.75*(WaterRandom(2)-.5),End=.75*(WaterRandom(3)-.5);
    const double Bow=.45*(WaterRandom(4)-.5);
    const double Phase=WaterRandom(5)*UE_TWO_PI,Frequency=7.+WaterRandom(6)*7.;
    const double Wandering=.055+.064*WaterRandom(7);
    double Prev[Rows]={},Next[Rows]={};
    int32 Parent[N][Rows];
    for(int32 I=0;I<N;++I)
    {
        const double U=Step*I,X=U-.5;
        const double Target=FMath::Clamp(FMath::Lerp(Start,End,U)+
            4.*U*(1.-U)*(Bow+Wandering*FMath::Sin(Frequency*U+Phase)),-.38,.38);
        for(int32 J=0;J<Rows;++J)
        {
            const double Y=(J-Half)*Step;
            const FVector2D P=MapSpace(X,Y);
            const FStrata Rock=Strata(P.X,P.Y);
            const double Low=Rock.Relief-.48*Rock.Drainage-.22*Rock.Deposit;
            const double Relief=.58*Noise(5.2*P.X,5.2*P.Y,520)+.22*Noise(17.*P.X,17.*P.Y,521);
            const double Bias=(I==0||I==N-1?900.:50.)*FMath::Square(Y-Target);
            double Best=DBL_MAX;
            for(int32 K=FMath::Max(0,J-2);K<=FMath::Min(Rows-1,J+2);++K)
            {
                const double Cost=Prev[K]+.086*FMath::Square(J-K);
                if(Cost<Best){Best=Cost;Parent[I][J]=K;}
            }
            Next[J]=Best+Bias+Relief+(Recipe.Geology?.65:.28)*Low;
        }
        FMemory::Memcpy(Prev,Next,sizeof(Prev));
    }
    int32 Row=0;
    for(int32 J=1;J<Rows;++J)if(Prev[J]<Prev[Row])Row=J;
    ChannelGuide.SetNumUninitialized(N);
    for(int32 I=N-1;I>=0;--I)
    {
        ChannelGuide[I]=(Row-Half)*Step;
        Row=Parent[I][Row];
    }
    for(int32 Pass=0;Pass<4;++Pass)
    {
        double Left=ChannelGuide[0];
        for(int32 I=1;I<N-1;++I)
        {
            const double Here=ChannelGuide[I];
            ChannelGuide[I]=.25*(Left+2.*Here+ChannelGuide[I+1]);
            Left=Here;
        }
    }
}

void FLabTerrain::PlaceTributaries()
{
    const bool Delta=RiverStyle==ELabRiver::Delta;
    if(Recipe.Geology&&(Delta||RiverStyle==ELabRiver::Braided))
    {
        const int32 Count=Delta?1+int32(4.*WaterRandom(20)):2+int32(3.*WaterRandom(20));
        const double FanSide=WaterRandom(21)>.5?1.:-1.;
        for(int32 I=0;I<Count;++I)
        {
            const uint32 K=24+I*4;
            const double Side=I%2?-FanSide:FanSide;
            const double Spread=Side*(Delta?(.09+.13*WaterRandom(K))*(I<2?1.:.5):1.7+1.9*WaterRandom(K));
            const double Start=Delta?-.18+.29*WaterRandom(K+1):-.54+.87*WaterRandom(K+1);
            const double End=Delta?.5:Start+.085+.33*WaterRandom(K+2);
            Arms.Add({Start,End,Spread,UE_TWO_PI*WaterRandom(K+3)});
        }
    }
    // Trace outwards from a confluence. Test several upstream courses and
    // stop before a second channel, instead of cutting an X through it.
    const auto Fit=[this](FBranch B,int32 Parent,uint32 Salt)
    {
        FBranch Best=B;
        Best.Length=0.;
        constexpr double Step=1./256.;
        for(int32 Trial=0;Trial<5;++Trial)
        {
            FBranch Candidate=B;
            if(Trial)
            {
                Candidate.Phase=23.*WaterRandom(Salt+2*Trial);
                Candidate.Bend+=.96*(WaterRandom(Salt+2*Trial+1)-.5);
            }
            for(double T=Step;T<=B.Length;T+=Step)
            {
                const double X=Tributary(Candidate,T),Y=B.Y+T*B.Side;
                if(FMath::Max(FMath::Abs(X),FMath::Abs(Y))>.5)
                {
                    Candidate.Length=T+Step;
                    break;
                }
                const double Centre=Trunk(X);
                const double Gap=FMath::Min(.015,.30*T);
                bool Crossed=(Y-Centre)*B.Side<Gap;
                if(RiverStyle==ELabRiver::Delta)
                    for(int32 I=0;I<Arms.Num();++I)
                        Crossed|=(Y-Centre-ArmOffset(I,X,RiverRadius()))*B.Side<Gap;
                for(int32 J=0;J<Branches.Num()&&!Crossed;++J)
                {
                    const FBranch& Other=Branches[J];
                    const double Along=(Y-Other.Y)*Other.Side;
                    if(Along<0.||Along>Other.Length)continue;
                    const double Separation=FMath::Abs(X-Tributary(Other,Along));
                    Crossed=Separation<(J==Parent?FMath::Min(.012,T*.22):.014);
                }
                if(Crossed)
                {
                    Candidate.Length=FMath::Max(0.,T-.016);
                    break;
                }
            }
            if(Candidate.Length>Best.Length)Best=Candidate;
            if(Best.Length>=B.Length*.94)break;
        }
        return Best;
    };
    const double Density=Recipe.Geology?Recipe.Tributaries:Recipe.Rivers;
    const int32 Capacity=6+int32(7.*WaterRandom(43));
    TArray<FVector2D> Junctions;
    for(int32 I=0;I<Capacity;++I)
    {
        const double Strength=FMath::Clamp(.01*Density*Capacity-I,0.,1.);
        if(Strength<=0.)break;
        const uint32 K=100+I*80;
        // Pick a well separated junction with room for a stream on its chosen bank.
        double X=0.,Y=0.,Side=1.,Best=-DBL_MAX;
        for(int32 Attempt=0;Attempt<14;++Attempt)
        {
            const double U=-.425+.89*WaterRandom(K+2*Attempt);
            const double V=Trunk(U),Sign=WaterRandom(K+2*Attempt+1)>.5?1.:-1.;
            double Gap=.19;
            for(const FVector2D& Other:Junctions)
                Gap=FMath::Min(Gap,FMath::Abs(Other.X-U)+(Other.Y!=Sign?.1:0.));
            const double Score=Gap+.15*FMath::Min(.45,.5-Sign*V)-.35*FMath::Max(0.,U-.17);
            if(Score>Best){Best=Score;X=U;Y=V;Side=Sign;}
        }
        const double Run=.5-Y*Side;
        const double Reach=Strength*(.59+.56*WaterRandom(K+31));
        const double Length=Run*(.25+.99*WaterRandom(K+32));
        const double Grade=-.13+.94*WaterRandom(K+33);
        const FBranch Parent=Fit({X,Y,Side,Grade,Reach,Length,23.*WaterRandom(K+34)},INDEX_NONE,K+55);
        if(Parent.Length<.048)continue;
        Junctions.Add(FVector2D(X,Side));
        const int32 ParentIndex=Branches.Add(Parent);
        const int32 Children=Recipe.Geology?int32(3.*WaterRandom(K+35)):0;
        for(int32 J=0;J<Children;++J)
        {
            const uint32 L=K+40+J*7;
            const double T=Parent.Length*(.19+J*.28+.16*WaterRandom(L));
            const double U=Tributary(Parent,T),V=Y+Side*T;
            if(FMath::Max(FMath::Abs(U),FMath::Abs(V))>.46)continue;
            const double Fork=Parent.Bend+(WaterRandom(L+1)<.5?-1.:1.)*(.36+.54*WaterRandom(L+2));
            const FBranch Child=Fit({U,V,Side,Fork,Reach*(.35+.28*WaterRandom(L+3)),
                (Parent.Length-T)*(.36+.55*WaterRandom(L+4)),23.*WaterRandom(L+5)},ParentIndex,4000+32*I+12*J);
            if(Child.Length>.036)Branches.Add(Child);
        }
    }
}

double FLabTerrain::ArmOffset(int32 I,double X,double Radius)const
{
    const FArm& A=Arms[I];
    const double T=FMath::Clamp((X-A.Start)/(A.End-A.Start),0.,1.);
    const double Drift=Noise(12.*X+A.Phase,A.Phase,615+I);
    if(RiverStyle==ELabRiver::Delta)
        return A.Spread*T*(1.+.29*Drift+.16*FMath::Sin(7.*T+A.Phase));
    // Braids separate for one reach and rejoin the stem at both ends.
    return A.Spread*Radius*(4.*T*(1.-T))*(1.+.38*Drift+.20*FMath::Sin(10.*T+A.Phase));
}

double FLabTerrain::CoastDistance(double X,double Y,double Sea)const
{
    if(Recipe.PhysicalScale)
    {
        X*=Recipe.Width/LabRelief::RegionMetres;
        Y*=Recipe.Width/LabRelief::RegionMetres;
    }
    const double Offshore=X*InlandNormal.X+Y*InlandNormal.Y;
    const double Along=Y*InlandNormal.X-X*InlandNormal.Y;
    const double Arc=CoastBend*FMath::Sin(CoastPhase+Along*CoastFrequency);
    const double Bay=.093*Noise(4.6*Along,1.64*Offshore,580)+.048*Noise(12.*Along,7.*Offshore,581);
    const double Point=.019*Noise(26.*Along,16.*Offshore,582)+.006*Noise(77.*Along,53.*Offshore,583);
    const double Complexity=1.+.012*(Recipe.CoastComplexity-50);
    return .515-.765*Sea+CoastOffset-Offshore+Arc*Complexity+Bay*Complexity+Point*Complexity;
}

void FLabTerrain::PlaceBasins()
{
    const bool District=Recipe.Region==ELabRegion::Lakes;
    const bool Maritime=Recipe.Ocean>0&&(Recipe.Region==ELabRegion::Coastal||Recipe.Region==ELabRegion::Mixed);
    const double Size=FMath::Sqrt(Recipe.Lakes*.02);
    const int32 Major=District?2+int32(3.*WaterRandom(50)):0;
    const int32 Count=Major+3+int32(6.*WaterRandom(51));
    TArray<double> Radii;
    for(int32 I=0;I<Count;++I)
    {
        const uint32 K=2000+I*160;
        const double Radius=I<Major?(.119+.071*WaterRandom(K))*(I==0?1.15:.9):
            (.024+.04*WaterRandom(K))*(Recipe.Region==ELabRegion::Mixed?1.32:1.);
        const double Minor=Radius*(.42+.52*WaterRandom(K+1));
        const double Angle=UE_PI*WaterRandom(K+2);
        // Search across both axes. Prefer independent low basins on land,
        // keeping the same centres when the user adjusts lake coverage.
        double Best=-DBL_MAX;
        FVector2D Centre=FVector2D::ZeroVector;
        for(int32 Try=0;Try<40;++Try)
        {
            const double Extent=.475-.81*Radius;
            const double X=Extent*(2.*WaterRandom(K+4+3*Try)-1.);
            const double Y=Extent*(2.*WaterRandom(K+5+3*Try)-1.);
            double Gap=0.;
            for(int32 J=0;J<I;++J)
                Gap=FMath::Min(Gap,FVector2D::Distance(FVector2D(X,Y),Basins[J].Centre)-Radius-Radii[J]-.018);
            const double ToSurvey=Recipe.PhysicalScale?LabRelief::RegionMetres/Recipe.Width:1.;
            const FStrata Rock=Strata(X*ToSurvey,Y*ToSurvey);
            double Score=WaterRandom(K+6+3*Try)+12.*Gap+.49*Rock.Drainage-.50*Rock.Relief;
            if(Maritime)Score+=9.*FMath::Min(0.,CoastDistance(X*ToSurvey,Y*ToSurvey,.01*Recipe.Ocean)-Radius);
            if(Score>Best){Best=Score;Centre=FVector2D(X,Y);}
        }
        Radii.Add(Radius);
        Basins.Add({Centre,FVector2D(1./(Radius*Size),1./(Minor*Size)),.32*(2.*WaterRandom(K+3)-1.),
            1.+ReliefScale*Radius*.085,FVector2D(FMath::Cos(Angle),FMath::Sin(Angle))});
    }
}

// Pick the same starting site even on a one-kilometre crop. The backing
// survey has a margin around the largest map, so moving the origin never
// exposes a clamped border. All choices precede brush edits.
FVector2D FLabTerrain::ChooseOrigin() const
{
    const double Limit=.5*(Recipe.Width-LabMaxWidth)-1000.;
    const auto Wet=[&](FVector2D P,bool Ocean)
    {
        double Stage=0.;
        const double Bed=Ground(P.X/Recipe.Width,P.Y/Recipe.Width,FVector2D::ZeroVector,nullptr,nullptr,0,&Stage);
        return Ocean?Bed<0.:Bed<Stage;
    };
    const auto Bank=[&](FVector2D A,FVector2D B,bool Ocean)
    {
        if(Wet(A,Ocean))Swap(A,B);
        for(int32 I=0;I<18;++I)
        {
            const FVector2D Mid=.5*(A+B);
            if(Wet(Mid,Ocean))B=Mid;else A=Mid;
        }
        return A+100.*(A-B).GetSafeNormal();
    };
    if(Recipe.Ocean>0&&(Recipe.Region==ELabRegion::Islands||Recipe.Region==ELabRegion::Coastal))
    {
        // Seek the nearest beach on actual terrain, including the finer
        // coastal noise missing from the runoff grid.
        const bool Water=Wet(FVector2D::ZeroVector,true);
        for(double Range=2000.;Range<=Limit;Range+=2000.)
        for(int32 K=0;K<16;++K)
        {
            const double Angle=K*UE_TWO_PI/16.;
            const FVector2D Axis(FMath::Cos(Angle),FMath::Sin(Angle));
            if(Wet(Axis*Range,true)!=Water)return Bank(Axis*(Range-2000.),Axis*Range,true);
        }
    }
    if(Recipe.Region==ELabRegion::Lakes&&Recipe.Lakes>0)
    {
        if(Watershed&&Watershed->Basins)
        {
            const int32 N=Watershed->GridSide;
            const double Cell=Watershed->CellSize;
            for(int32 Radius=0;Radius*Cell<Limit-Cell;++Radius)
            for(int32 Offset=-Radius;Offset<=Radius;++Offset)
            for(int32 Side=0;Side<4;++Side)
            {
                const int32 X=Side<2?Offset:Side==2?Radius:-Radius;
                const int32 Y=Side<2?(Side==0?Radius:-Radius):Offset;
                const int32 I=(Y+N/2)*N+X+N/2;
                if(Watershed->Lakes[I].Y<=0.f)continue;
                const FVector2D P=FVector2D(X,Y)*Cell;
                for(int32 J:{I-1,I+1,I-N,I+N})
                {
                    if(Watershed->Lakes[J].Y>0.f)continue;
                    const FVector2D Q=FVector2D(J%N-N/2,J/N-N/2)*Cell;
                    if(Wet(P,false)&&!Wet(Q,false))return Bank(Q,P,false);
                }
            }
        }
        else if(!Watershed)
        {
            for(const auto& Basin:Basins)
            {
                const FVector2D P=Basin.Centre*LabRelief::RegionMetres;
                if(P.GetAbsMax()<Limit&&Wet(P,false)&&!Wet(FVector2D::ZeroVector,false))
                    return Bank(FVector2D::ZeroVector,P,false);
            }
        }
    }
    if(Recipe.Region==ELabRegion::Valley&&Recipe.Rivers>0)
    {
        if(!Watershed)
        {
            const FVector2D P=MapSpace(0.,Trunk(0.))*Recipe.Width;
            if(P.GetAbsMax()<Limit)return P;
        }
        else
        {
            const double Cell=Watershed->CellSize;
            const FVector2D Centre(Recipe.Width*.5,Recipe.Width*.5);
            FVector2D Site=FVector2D::ZeroVector;
            double Best=-1.;
            for(const auto& Link:Watershed->Reaches)
            {
                const FVector2D P=(Link.Start+.5*Link.Delta)*Cell-Centre;
                if(P.GetAbsMax()>Limit||Watershed->Lakes[Link.Cell].X>0.f)continue;
                const double Radius=(Link.Width+.5*Link.WidthDelta)*Cell;
                const double Score=Radius/(1.+P.SizeSquared()/FMath::Square(50000.));
                if(Score<=Best)continue;
                const FVector2D D=Link.Delta.GetSafeNormal();
                Site=P+FVector2D(-D.Y,D.X)*(Radius+65.);
                Best=Score;
            }
            return Site;
        }
    }
    return FVector2D::ZeroVector;
}

FVector2D FLabTerrain::RiverPoint(double Fraction) const
{
    if(Watershed)return Watershed->Along(Fraction)-Origin;
    const double X=FMath::Clamp(Fraction,0.,1.)-.5;
    return MapSpace(X,Trunk(X))*Recipe.Width-Origin;
}

bool FLabTerrain::FindRiverbank(FVector2D& Bank,FVector2D* LookAt)const
{
    if(Recipe.Rivers<=0)return false;
    if(Watershed)
    {
        // Search the largest river first, then other catchments. Flooded
        // margins can be far above sea level. Always test the local stage.
        const auto TryReach=[&](int32 K)
        {
            const auto& R=Watershed->Reaches[K];
            const double Cell=Watershed->CellSize,Half=.5*CropWidth;
            if(Watershed->Lakes[R.Cell].X>0.f)return false;
            const FVector2D A=R.Start*Cell-FVector2D(.5*Recipe.Width,.5*Recipe.Width)-Origin;
            const double Along=Recipe.PhysicalScale?
                FMath::Clamp(-FVector2D::DotProduct(A,R.Delta)*R.InverseLength2/Cell,0.,1.):.5;
            const FVector2D P=A+Along*R.Delta*Cell;
            const FVector2D T=R.Delta.GetSafeNormal();
            const auto Dry=[&](FVector2D Q)
            {
                double Stage;
                const double Z=PreviewHeight(Q,FVector2D::ZeroVector,&Stage);
                return Z>=Stage;
            };
            if(P.GetAbsMax()>=Half||Dry(P)||WaterFlow(P).IsNearlyZero())return false;
            for(double Sign:{1.,-1.})
            {
                const FVector2D Normal=Sign*FVector2D(-T.Y,T.X);
                double Near=0.,Far=.25;
                while(Far<6.*Cell&&(P+Far*Normal).GetAbsMax()<Half&&!Dry(P+Far*Normal))
                {
                    Near=Far;Far*=1.5;
                }
                if(Far>=6.*Cell||(P+Far*Normal).GetAbsMax()>=Half)continue;
                for(int32 J=0;J<22;++J)
                {
                    const double Mid=.5*(Near+Far);
                    if(Dry(P+Normal*Mid))Far=Mid;else Near=Mid;
                }
                Bank=P+Normal*Far;
                if(LookAt)*LookAt=P+T*FMath::Min(80.,Cell*1.5);
                return true;
            }
            return false;
        };
        const int32 M=Watershed->Main.Num();
        for(int32 I=0;I<M;++I)
        {
            const int32 J=M/2+(I%2?-(I+1)/2:I/2);
            if(TryReach(Watershed->Main[J]))return true;
        }
        for(int32 I=0;I<Watershed->Reaches.Num();++I)if(TryReach(I))return true;
        return false;
    }
    // Search outwards along the channel. A lake, an estuary or an edit may
    // conceal a reach, so do not depend on any single point being usable.
    const double Edge=CropWidth*.5;
    for(int32 I=0;I<49;++I)
    {
        const double Fraction=.5+(I%2?1.:-1.)*((I+1)/2)/52.;
        const FVector2D P=RiverPoint(Fraction);
        if(P.GetAbsMax()>=Edge||Height(P)>0.||WaterFlow(P).IsNearlyZero())continue;
        for(double Sign:{1.,-1.})
        {
            const FVector2D Side=MapSpace(0.,Sign);
            const double Limit=Edge-FVector2D::DotProduct(P,Side);
            double Near=0.,Far=2.;
            while(Far<Limit&&Height(P+Side*Far)<=0.)
            {
                Near=Far;
                Far=FMath::Min(Limit,Far*1.35);
            }
            if(Far>=Limit||Height(P+Side*Far)<=0.)continue;
            for(int32 J=0;J<26;++J)
            {
                const double Mid=.5*(Near+Far);
                if(Height(P+Side*Mid)>0.)Far=Mid;else Near=Mid;
            }
            Bank=P+Side*Far;
            if(LookAt)*LookAt=RiverPoint(Fraction+FMath::Min(.025,150./Recipe.Width));
            return true;
        }
    }
    return false;
}
