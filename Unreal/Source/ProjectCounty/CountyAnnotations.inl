// Inside FDetails. The analysis sheet has the same diagonals as the actual
// ground. UVs address sample centers, even on the rim of a streamed tile.
void DrawSurvey()
{
    const double Side=FMath::RoundToDouble(FMath::Sqrt(double(F.Analysis.Num())));
    const int32 N=F.Grid;
    // Sit above parcel lawns but below the raised road surface.
    const double Half=F.Span*.5, Lift=FMath::Max(.043,F.Span*.000016);
    G.Section.ProcVertexBuffer.Reserve(N*N);
    G.Section.ProcIndexBuffer.Reserve(6*(N-1)*(N-1));
    for(int32 Y=0;Y<N;++Y)
    for(int32 X=0;X<N;++X)
    {
        const int32 I=Y*N+X;
        G.Add(Vec(X*Step-Half,Y*Step-Half,F.Heights[I]+Lift),Vec::UpVector,FColor::White);
        G.Section.ProcVertexBuffer.Last().UV0=(FVector2D(X,Y)*((Side-1.)/(N-1))+.5)/Side;
        if(X && Y)G.GroundCell(I,N);
    }
}

void DrawAnnotations()
{
    // One close-up parcel can cover a whole 505² tile. Give the two
    // triangles per cell their own budget, independent of farms and props.
    constexpr int32 Budget=2200000;
    for(const auto& S:F.Shapes)
    {
        if(G.Count()>=Budget)break;
        if(S.Type!=TEXT("tint"))continue;
        const Vec A(S.X-F.CX,S.Y-F.CY,0),B(S.X2-F.CX,S.Y2-F.CY,0),C(S.Width-F.CX,S.Depth-F.CY,0);
        FColor Color=Paint(S.Color);
        Color.A=uint8(FMath::Clamp(S.Z,0.,1.)*255.);
        const double Lift=FMath::Max(.035,F.Span*.000009)*(1.+.14*S.Yaw);
        Drape(A,B,C,nullptr,[&](Vec* Q,int32 N,double)
        {
            const int32 Start=G.Count();
            for(int32 I=0;I<N;++I)
            {
                Q[I].Z=GroundAt(Q[I])+Lift;
                G.Add(Q[I],Vec::UpVector,Color);
                G.Section.ProcVertexBuffer.Last().UV0=FVector2D(.5,.5);
            }
            for(int32 I=1;I+1<N;++I)G.Index(Start,Start+I,Start+I+1);
        },Budget);
    }

    // Interpolate the top surface at each clipped vertex, including crossings
    // of rivers. Sampling the bed alone punches holes through the strokes.
    TArray<float> Top;
    for(const auto& S:F.Shapes)
    {
        if(G.Count()>=Budget)break;
        if(S.Type!=TEXT("stroke") || S.Width<=0.)continue;
        if(Top.IsEmpty())
        {
            Top=F.Heights;
            for(int32 I=0;I<Top.Num();++I)Top[I]=FMath::Max(Top[I],F.Water[I]);
        }
        const Vec A(S.X-F.CX,S.Y-F.CY,0),B(S.X2-F.CX,S.Y2-F.CY,0);
        const double Length=(B-A).Size2D(),R=.65*S.Width;
        const Vec Along=Length>1.e-6?(B-A)/Length:Vec::ForwardVector;
        const Vec Across(-Along.Y,Along.X,0);
        const FColor Color=Paint(S.Color);
        const double Lift=FMath::Clamp(F.Span*.00004,.086,6.)+FMath::Max(.13,F.Span*.000015);
        // The center strip samples a diameter of the coverage texture.
        // Each end samples a semicircle. Adjacent strokes thus share a
        // round join at any angle, with a full disk for a junction point.
        auto Strip=[&](double Lo,double Hi)
        {
            const Vec U=A+Along*Lo,V=A+Along*Hi,W=Across*R,Last=U+W;
            Drape(U-W,V-W,V+W,&Last,[&](Vec* Q,int32 N,double)
            {
                const int32 Start=G.Count();
                for(int32 I=0;I<N;++I)
                {
                    Vec P=Q[I];
                    const double T=Along.Dot(P-A);
                    const double End=T-FMath::Clamp(T,0.,Length);
                    const FVector2D UV(End,Across.Dot(P-A));
                    P.Z=SampleHeight(P.X+F.CX,P.Y+F.CY,F.CX,F.CY,F.Span,F.Grid,Top);
                    if(S.Height==1. && Length>0.)
                        P.Z=FMath::Max(P.Z,FMath::Lerp(S.Z,S.Z2,FMath::Clamp(T/Length,0.,1.)));
                    P.Z+=Lift;
                    G.Add(P,Vec::UpVector,Color);
                    G.Section.ProcVertexBuffer.Last().UV0=FVector2D(.5,.5)+UV*(.5/R);
                }
                for(int32 I=1;I+1<N;++I)G.Index(Start,Start+I,Start+I+1);
            },Budget);
        };
        if(Length<=1.e-6){Strip(-R,R);continue;}
        Strip(-R,0.);
        // Limit the clipper's bounding box on long diagonal survey arcs.
        const double Reach=F.Span*.71+R;
        const double Center=-A.Dot(Along);
        const double End=FMath::Min(Length,Center+Reach);
        for(double T=FMath::Max(0.,Center-Reach);T<End;T+=8.*Step)
            Strip(T,FMath::Min(End,T+8.*Step));
        Strip(Length,Length+R);
    }
}
