// Keep the saved height field continuous. Only the triangles intersecting the
// hollow space are removed from the display and its visibility collision.
// The shell overlaps the cut. Rock above the vault stays in place.
uint32 ExcavationKey(const FCountyFrame& F)
{
    uint32 Key=GetTypeHash(F.HorizonScale);
    if(F.Span<5200.)
        for(const auto& S:F.Shapes)
            if(S.Type==TEXT("tunnel"))
            {
                const double Values[]={S.X,S.Y,S.Z,S.X2,S.Y2,S.Z2,S.Depth,S.Width,S.Yaw};
                Key=FCrc::MemCrc32(Values,sizeof(Values),Key);
            }
    return Key;
}

uint64 CutPortals(const FCountyFrame& F,TBitArray<>& Open)
{
    Open.Reset();
    const int32 N=F.Grid;
    const double Step=F.Span/(N-1);
    if(F.Span>=5200. || Step>6.)return 0;
    uint64 Mask=0;
    for(const auto& S:F.Shapes)
    {
        if(S.Type!=TEXT("tunnel"))continue;
        if(Open.IsEmpty())Open.Init(false,N*N);
        const FVector2D A(S.X-F.CX+.5*F.Span,S.Y-F.CY+.5*F.Span);
        const FVector2D B(S.X2-F.CX+.5*F.Span,S.Y2-F.CY+.5*F.Span);
        const double Length=(B-A).Size();
        if(Length<.001)continue;
        const FVector2D D=(B-A)/Length;
        const FCountyBoreProfile Profile(S.Width*.5,int32(S.Depth));
        const double Radius=S.Width*.5+Profile.Extension+Step;
        const int32 Left=FMath::Max(1,FMath::FloorToInt((FMath::Min(A.X,B.X)-Radius)/Step));
        const int32 Right=FMath::Min(N-1,FMath::CeilToInt((FMath::Max(A.X,B.X)+Radius)/Step));
        const int32 Bottom=FMath::Max(1,FMath::FloorToInt((FMath::Min(A.Y,B.Y)-Radius)/Step));
        const int32 Top=FMath::Min(N-1,FMath::CeilToInt((FMath::Max(A.Y,B.Y)+Radius)/Step));
        const double Pad=FMath::Min(Step*.71,.82);
        for(int32 Y=Bottom;Y<=Top;++Y)
        for(int32 X=Left;X<=Right;++X)
        {
            const FVector2D V=FVector2D((X-.5)*Step,(Y-.5)*Step)-A;
            const double U=V.Dot(D);
            if(U<-((int32(S.Yaw)&16)?Profile.Extension:0.)-Pad ||
               U>Length+((int32(S.Yaw)&32)?Profile.Extension:0.)+Pad)continue;
            const double Lateral=FMath::Abs(FMath::Abs(D.X*V.Y-D.Y*V.X)-Profile.Offset);
            if(Lateral>Profile.Half+Pad)continue;

            // An underground vehicle must never start inside a solid Chaos
            // heightfield. Use the matching surface mesh over the whole bore.
            const int32 CX=(X-1)*8/(N-1),CY=7-(Y-1)*8/(N-1);
            Mask|=uint64(1)<<(CY*8+CX);
            const int32 I=Y*N+X;
            const double Low=FMath::Min(FMath::Min(F.Heights[I],F.Heights[I-1]),
                FMath::Min(F.Heights[I-N],F.Heights[I-N-1]));
            const double High=FMath::Max(FMath::Max(F.Heights[I],F.Heights[I-1]),
                FMath::Max(F.Heights[I-N],F.Heights[I-N-1]));
            const double Bed=FMath::Lerp(S.Z,S.Z2,U/Length);
            const double T=FMath::Clamp((Lateral-Pad)/Profile.Half,0.,1.);
            if(High>Bed && Low<Bed+.28+Profile.Spring+Profile.Rise*FMath::Sqrt(1.-T*T))Open[I]=true;
        }
    }
    return Mask;
}
