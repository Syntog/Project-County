// Included inside CountyLandscape. The square bands use one row of samples
// per radius in the same order as CountyHorizon.cs. The first band stitches to
// every actual editable edge vertex, including when its resolution changes.
void BuildHorizon(const FCountyFrame& F,const FGeometry* Near,FGeometry& Land,FGeometry& Sea,FGeometry& Groves,
    bool bBuildWater,bool bBuildGroves,TMap<int32,TArray<FTransform>>* Crowns)
{
    const bool bBuildLand=Near!=nullptr;
    const bool bLab=F.UsesLabTerrain();
    if(bLab && F.Span>=F.Extent)return;
    const int32 Side=F.RingSides(),RowSize=4*Side;
    const int32 Rows=F.RingCount(),Total=Rows*RowSize;
    if((!bBuildLand&&!bBuildWater&&!bBuildGroves)||F.Grid<3||F.HorizonHeights.Num()!=Total||
        F.HorizonColors.Num()!=Total||F.HorizonWater.Num()!=Total||F.Water.Num()!=F.Grid*F.Grid||
        (bBuildLand&&Near->Count()<F.Grid*F.Grid))return;

    struct FRimPoint
    {
        Vec Location;
        FVector2D Ray;
        double Level=-9999;
        int32 GroundIndex=INDEX_NONE,WaterIndex=INDEX_NONE;
        bool Wet() const {return Level>-9000.;}
    };
    const int32 EdgeLength=F.Grid-1;
    const int32 Boundary=4*EdgeLength;
    TArray<FRimPoint> Points;
    Points.SetNum(Boundary+Total);

    // The horizon uses the perimeter only. Copy the exact edge vertices,
    // including normals and UVs, without duplicating the entire near grid.
    if(bBuildLand)Land.Section.ProcVertexBuffer.Reserve(2*Boundary+Total);
    const double Step=F.Span/EdgeLength;
    const bool LabShore=bBuildWater && bLab && F.LabHorizon.Num()>0;
    LabSurface::FShore Shore(Sea,LabShore?Boundary+Total:0,8.);
    for(int32 I=0;I<Boundary;++I)
    {
        const int32 Edge=I/EdgeLength,K=I%EdgeLength;
        const int32 X=Edge==0?K:Edge==1?EdgeLength:Edge==2?EdgeLength-K:0;
        const int32 Y=Edge==0?0:Edge==1?K:Edge==2?EdgeLength:EdgeLength-K;
        FRimPoint& P=Points[I];
        const int32 Sample=Y*F.Grid+X;
        if(bBuildLand)
        {
            const auto& Vertex=Near->Section.ProcVertexBuffer[Sample];
            P.GroundIndex=Land.Section.ProcVertexBuffer.Add(Vertex);
            Land.Section.SectionLocalBox+=Vertex.Position;
        }
        P.Location=Vec(X*Step-F.Span*.5,Y*Step-F.Span*.5,F.Heights[Sample]);
        P.Level=F.Water[Sample];
        if(LabShore)
        {
            const LabSurface::FSite Site(F.LabSurface,Sample);
            Shore.Banks[I]={P.Location,Site.Depth(P.Location.Z,P.Level),0.,Site};
        }
        if((bBuildWater||bBuildGroves)&&!P.Wet())
        {
            // Match the flooded neighbor extension in BuildWater on dry banks.
            double Surface=-9999.;
            for(int32 J=FMath::Max(0,Y-1);J<=FMath::Min(EdgeLength,Y+1);++J)
                for(int32 M=FMath::Max(0,X-1);M<=FMath::Min(EdgeLength,X+1);++M)
                    Surface=FMath::Max(Surface,double(F.Water[J*F.Grid+M]));
            if(Surface>-9000.)P.Level=FMath::Min(Surface,P.Location.Z-.09);
        }
    }
    for(int32 Row=0;Row<Rows;Row++)
    {
        const double R=F.Span*.5*FMath::Pow(F.HorizonScale,double(Row+1)/Rows);
        for(int32 K=0;K<RowSize;K++)
        {
            const int32 I=Row*RowSize+K;
            const int32 Edge=K/Side;
            const double T=2.*(K%Side)/Side-1.;
            const double X=Edge==0?T:Edge==1?1.:Edge==2?-T:-1.;
            const double Y=Edge==0?-1.:Edge==1?T:Edge==2?1.:-T;
            auto& P=Points[Boundary+I];
            P.Ray=FVector2D(X,Y);
            P.Location=Vec(X*R,Y*R,F.HorizonHeights[I]);
            if(bLab)
            {
                // The survey clamps samples to the county map. Extending
                // their geometry past it repeats water along each ring.
                P.Location.X=FMath::Clamp(P.Location.X,-F.CX,F.Extent-F.CX);
                P.Location.Y=FMath::Clamp(P.Location.Y,-F.CY,F.Extent-F.CY);
            }
            P.Level=F.HorizonWater[I];
            if(LabShore)
            {
                const LabSurface::FSite Site(F.LabHorizon,I);
                Shore.Banks[Boundary+I]={P.Location,Site.Depth(P.Location.Z,P.Level),0.,Site};
            }
        }
    }
    if(bBuildLand)
    {
        Land.Section.ProcIndexBuffer.Reserve(6*Total+9*Boundary);
        for(int32 I=0;I<Total;I++)
        {
            const int32 At=Boundary+I,K=I%RowSize;
            auto& P=Points[At];
            const auto& Prev=Points[At+(K==0?RowSize-1:-1)];
            const auto& Next=Points[At+(K==RowSize-1?1-RowSize:1)];
            const auto& Inner=Points[I>=RowSize?At-RowSize:K*EdgeLength/Side];
            const auto& Outer=Points[I+RowSize<Total?At+RowSize:At];
            Vec N=(Outer.Location-Inner.Location).Cross(Next.Location-Prev.Location).GetSafeNormal();
            if(bLab && N.Z<=0.)N=Vec::UpVector;
            const double Rock=bLab?0.:FMath::Clamp((.975-N.Z)*4.,0.,1.);
            const double Shade=bLab?1.:.96+.04*FMath::Sin(.0038*(F.CX+P.Location.X)-.0063*(F.CY+P.Location.Y));
            const FColor Tint=Paint(F.HorizonColors[I],Shade);
            const FColor Granite=Paint(0x88847b,Shade);
            const auto Channel=[Rock](uint8 A,uint8 B){return uint8(A+(B-A)*Rock);};
            const FColor Color(Channel(Tint.R,Granite.R),Channel(Tint.G,Granite.G),Channel(Tint.B,Granite.B));
            P.GroundIndex=Land.Add(P.Location,N,Color);
            // PaintTile still addresses the original angular sample even
            // when the last triangle in a row ends at the map boundary.
            const double UVRadius=.5*FMath::Lerp(GroundDetail::Interior,1.,double(I/RowSize+1)/Rows);
            Land.Section.ProcVertexBuffer.Last().UV0=FVector2D(.5,.5)+P.Ray*UVRadius;
            if(bLab && F.NaturalView && F.LabHorizon.Num())
                LabSurface::FSite(F.LabHorizon,I).Ground(Land.Section.ProcVertexBuffer.Last(),0.);
        }
    }
    auto WaterVertex=[&](FRimPoint& P,double Surface)
    {
        if(P.WaterIndex==INDEX_NONE)
        {
            const double W=P.Wet()?P.Level:FMath::Min(Surface,P.Location.Z-.09);
            const double Depth=W-P.Location.Z;
            const int32 Tint=Depth>15.?0x26546a:Depth>3.?0x316e82:Depth>1.?0x40848c:0x65a59b;
            const double Wave=FMath::Sin((F.CX+P.Location.X)*.117+(F.CY+P.Location.Y)*.63);
            P.WaterIndex=Sea.Add(Vec(P.Location.X,P.Location.Y,W+(bLab?0.:.032)),
                Vec(.002*Wave,.009*Wave,1.).GetSafeNormal(),Paint(Tint,1.+Wave*.044));
        }
        return P.WaterIndex;
    };
    const bool bGroves=bBuildGroves&&F.NaturalView&&!F.HorizonGroves.IsEmpty();
    TArray<FIntVector> GroundFaces;
    if(bGroves)GroundFaces.Reserve(Boundary+2*Total);
    auto Join=[&](int32 I,int32 J,int32 K)
    {
        auto& A=Points[I];auto& B=Points[J];auto& C=Points[K];
        // Keep the angular slots intact for the indexed grove lookup below.
        // Clipped triangles can be vertical if two pitches disagree on height.
        if(bGroves)GroundFaces.Emplace(I,J,K);
        if(bLab && (B.Location-A.Location).Cross(C.Location-A.Location).Z<1.e-8)return;
        if(bBuildLand)Land.Index(A.GroundIndex,B.GroundIndex,C.GroundIndex);
        if(LabShore)
        {
            Shore.Face(I,J,K);
            return;
        }
        if(bBuildWater&&(A.Wet()||B.Wet()||C.Wet()))
        {
            const double W=FMath::Max3(A.Level,B.Level,C.Level);
            const int32 V0=WaterVertex(A,W),V1=WaterVertex(B,W),V2=WaterVertex(C,W);
            Sea.Index(V0,V1,V2);
        }
    };

    // Advance whichever edge ends first in normalized perimeter coordinates.
    // Integer comparisons keep all four corners identical at every grid size.
    for(int32 Row=0;Row<Rows;Row++)
    {
        const int32 OuterStart=Boundary+Row*RowSize;
        const int32 InnerCount=Row==0?Boundary:RowSize;
        const int32 InnerStart=OuterStart-InnerCount;
        int32 A=0,B=0;
        while(A<InnerCount||B<RowSize)
        {
            const int32 Inner=InnerStart+A%InnerCount,Outer=OuterStart+B%RowSize;
            if((A+1)*RowSize<=(B+1)*InnerCount)
            {
                ++A;
                Join(Inner,Outer,InnerStart+A%InnerCount);
            }
            else
            {
                ++B;
                Join(Inner,Outer,OuterStart+B%RowSize);
            }
        }
    }
    // Native LOD edges can be a few metres below the fixed simulation
    // samples. Close the inside of the distant ring at those silhouettes.
    if(bBuildLand && !bLab && (F.Grid==505 || F.Grid==169))
    {
        const int32 Start=Land.Count();
        for(int32 I=0;I<Boundary;++I)
        {
            auto EdgeVertex=Land.Section.ProcVertexBuffer[Points[I].GroundIndex];
            EdgeVertex.Position.Z-=11000.;
            Land.Section.SectionLocalBox+=EdgeVertex.Position;
            Land.Section.ProcVertexBuffer.Add(EdgeVertex);
        }
        for(int32 I=0;I<Boundary;++I)
        {
            const int32 J=(I+1)%Boundary;
            Land.Index(Points[I].GroundIndex,Points[J].GroundIndex,Start+I);
            Land.Index(Points[J].GroundIndex,Start+J,Start+I);
        }
    }
    if(!bGroves)return;
    // Locate each world-anchored grove in the same triangle emitted above.
    // An angular bin may cover several triangles in the first transition band.
    const double LogRadius=Rows/FMath::Loge(F.HorizonScale);
    const double MaxRadius=FMath::Min(26.,4.+F.Span*.005);
    for(int32 I=0;I+1<F.HorizonGroves.Num();I+=2)
    {
        const double X=F.HorizonGroves[I]-F.CX,Y=F.HorizonGroves[I+1]-F.CY;
        const double Range=FMath::Max(FMath::Abs(X),FMath::Abs(Y));
        if(Range<F.Span*.5+MaxRadius)continue;
        const int32 Row=FMath::FloorToInt(FMath::Loge(2.*Range/F.Span)*LogRadius);
        if(Row<0||Row>=Rows)continue;
        const double Phase=FMath::Abs(Y)>=FMath::Abs(X)?
            (Y<0?.5+.5*X/Range:2.5-.5*X/Range):(X>0?1.5+.5*Y/Range:3.5-.5*Y/Range);
        const int32 K=FMath::Clamp(FMath::FloorToInt(Phase*Side),0,RowSize-1);
        const int32 InnerCount=Row==0?Boundary:RowSize;
        const int32 First=Row==0?0:Boundary+(2*Row-1)*RowSize;
        const int32 Start=First+FMath::Max(0,K+K*InnerCount/RowSize-2);
        const int32 End=First+FMath::Min(InnerCount+RowSize,K+4+(K+1)*InnerCount/RowSize);
        for(int32 T=Start;T<End;++T)
        {
            const auto& Face=GroundFaces[T];
            const auto& A=Points[Face.X];
            const auto& B=Points[Face.Y];
            const auto& C=Points[Face.Z];
            const Vec U=B.Location-A.Location,V=C.Location-A.Location;
            const Vec P=Vec(X,Y,0)-A.Location;
            const Vec Normal=U.Cross(V);
            if(Normal.Z<1.e-8)continue;
            const double S=P.Cross(V).Z/Normal.Z,L=U.Cross(P).Z/Normal.Z;
            if(S<0||L<0||S+L>1.)continue;
            if(A.Wet()||B.Wet()||C.Wet()||Normal.Z<Normal.Size()*.83)break;
            const double Z=A.Location.Z+S*U.Z+L*V.Z;
            const uint32 Seed=HashCombineFast(GetTypeHash(F.HorizonGroves[I]),GetTypeHash(F.HorizonGroves[I+1]));
            if(Crowns)
            {
                // Read the conifer influence on the matching outer ring. The
                // authored W01 meshes have real stems and the same lobed crown
                // silhouettes as the outer portion of the central patch.
                const auto Site=LabSurface::FSite(F.LabHorizon,Row*RowSize+K);
                const bool Pine=((Seed>>16)&255)<((Site.Climate>>8)&255);
                const int32 Slot=int32(Pine?4u+(Seed&1u):Seed%4u);
                const FQuat Turn(Vec::UpVector,(Seed&65535u)*(2.*UE_DOUBLE_PI/65536.));
                const double Size=.81+.52*((Seed>>8)&255)/255.;
                const double Spread=Size*FMath::Clamp(FMath::Sqrt(F.Span/515.),1.,2.1);
                Crowns->FindOrAdd(Slot).Emplace(Turn,Vec(100.*X,-100.*Y,100.*(Z-.018)),Vec(Spread,Spread,Size));
                break;
            }
            if(!bLab && Z>1720.+((Seed>>16)&255)*1.55)break;
            const double R=MaxRadius*(.57+.42*(Seed&255)/255.);
            const double Height=(8.+((Seed>>8)&255)*.049)*FMath::Clamp(F.Span/1250.,.67,1.);
            const int32 Hue=(Seed&256)?0x355733:0x426038;
            const double Light=.82+.32*((Seed>>16)&255)/255.;
            const Vec N=Normal.GetSafeNormal();
            const int32 Base=Groves.Count();
            // A shaded footprint and uneven sunlit crown share five edges.
            for(int32 J=0;J<5;J++)
            {
                const double Angle=(J+.5*(Seed&3))*2.*UE_DOUBLE_PI/5.;
                const double DX=R*FMath::Cos(Angle),DY=R*FMath::Sin(Angle);
                const double Bias=(N.X*DX+N.Y*DY)/N.Z;
                Groves.Add(Vec(X+DX,Y+DY,Z-Bias+.035),N,Paint(0x233f2e,.77));
                const double Shoulder=Height*(.34+.13*((Seed>>J)&3));
                Groves.Add(Vec(X+.73*DX,Y+.73*DY,Z-.73*Bias+Shoulder),
                    Vec(DX,DY,R*.52).GetSafeNormal(),Paint(Hue,Light));
            }
            const int32 Tip=Groves.Add(Vec(X,Y,Z+Height),Vec::UpVector,Paint(0x65814a,Light));
            for(int32 J=0;J<5;J++)
            {
                const int32 M=Base+J*2,Q=Base+(J+1)%5*2;
                Groves.Index(M,Q,Q+1);Groves.Index(M,Q+1,M+1);Groves.Index(M+1,Q+1,Tip);
            }
            break;
        }
    }
}
