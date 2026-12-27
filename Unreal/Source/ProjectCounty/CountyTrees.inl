// PCW21 uses the authored Terrain Lab meshes, including their masked canopy,
// wind, bark and ground-cover materials. The simulation chooses each model on
// its stable planting lattice. Only transforms cross the async scene boundary.
namespace LabPlants
{
    constexpr int32 Families=48, Variants=2, CrownBase=Families*Variants, Slots=CrownBase+6;
    using FBatches=TArray<TWeakObjectPtr<UInstancedStaticMeshComponent>>;
    using FPlacements=TMap<int32,TArray<FTransform>>;

    void Initialize(AActor* Owner,FBatches& Batches,FBatches& Horizon)
    {
        // Warm the small local library once on the first Terrain Lab world.
        // No asset lookups while moving or switching between zoom bands.
        TArray<UStaticMesh*> Library;
        for(int32 Slot=0;Slot<Slots;++Slot)
        {
            const int32 Family=Slot/Variants;
            const FString Key=Slot>=CrownBase?FString::Printf(TEXT("SM_W01_%02d"),Slot-CrownBase+1):
                FString::Printf(TEXT("SM_%c%02d_%02d"),TCHAR('A'+Family/8),1+Family%8,1+Slot%Variants);
            const FString Path=FString::Printf(TEXT("/Game/Lab/%s.%s"),*Key,*Key);
            auto* Model=LoadObject<UStaticMesh>(nullptr,*Path,nullptr,LOAD_NoWarn);
            if(!Model)
            {
                UE_LOG(LogTemp,Warning,TEXT("Terrain Lab vegetation missing %s. Using legacy tree meshes."),*Path);
                return;
            }
            Library.Add(Model);
        }
        // Horizon rings can refresh without the central vegetation tile.
        // Share the six models but give those transforms their own buffers.
        for(int32 Batch=0;Batch<Slots+6;++Batch)
        {
            const int32 Slot=Batch<Slots?Batch:CrownBase+(Batch-Slots);
            auto* Part=NewObject<UInstancedStaticMeshComponent>(Owner,NAME_None,RF_Transient);
            Owner->AddInstanceComponent(Part);
            Part->SetupAttachment(Owner->GetRootComponent());
            Part->SetMobility(EComponentMobility::Movable);
            Part->SetCanEverAffectNavigation(false);
            Part->SetGenerateOverlapEvents(false);
            Part->SetCollisionEnabled(ECollisionEnabled::NoCollision);
            Part->SetStaticMesh(Library[Slot]);
            Part->SetRemoveSwap();
            if(Slot>=40*Variants) // grass and distant crowns
            {
                Part->SetCastShadow(false);
                Part->SetAffectDistanceFieldLighting(false);
                Part->SetVisibleInRayTracing(false);
            }
            Part->RegisterComponent();
            (Batch<Slots?Batches:Horizon).Add(Part);
        }
    }

    template<typename Sampler>
    void Place(FPlacements& Out,const FCountyFrame& F,const FCountyShape& S,Sampler Ground)
    {
        // Local simulation coordinates are metres north. Unreal is cm south.
        Vec Root(S.X-F.CX,S.Y-F.CY,0.);
        Root.Z=Ground(Root);
        int32 Slot=int32(S.X2);
        if(Slot<0 || Slot>=CrownBase)return;
        const int32 Family=Slot/Variants;
        const uint32 Seed=uint32(S.Y2);
        const double Scale=S.Depth;
        FQuat Turn(FVector::UpVector,FMath::DegreesToRadians(S.Yaw));
        if(Family<16)
        {
            // At subpixel leaf size switch to the Lab's opaque multi-lobed
            // crown at the same trunk. Stagger the handoff across the stand.
            const double Range=510.+double(Seed%391u);
            if(F.Span*.66>Range || Root.SizeSquared2D()>Range*Range)
            {
                const bool Pine=Family>=8 && Family<=10;
                Slot=CrownBase+int32(Pine?4u+(Seed&1u):Seed%4u);
            }
            Root.Z-=.018;
        }
        else
        {
            // Seat undergrowth against the very triangles being displayed.
            // Keep saplings upright, settle broad rocks deeper into slopes.
            const double DX=Ground(Root+Vec(.5,0.,0.))-Ground(Root-Vec(.5,0.,0.));
            const double DY=Ground(Root+Vec(0.,.5,0.))-Ground(Root-Vec(0.,.5,0.));
            if(Family>=18)
                Turn=FQuat::FindBetweenNormals(Vec::UpVector,Vec(-DX,DY,1.).GetSafeNormal())*Turn;
            const bool Rock=Family>=32 && Family<40;
            Root.Z-=Scale*(Rock?(Family>=38?.62:Family==32?.04:.19):.012);
        }
        const double Width=Scale*S.Z2;
        Out.FindOrAdd(Slot).Emplace(Turn,Root*Vec(100.,-100.,100.),Vec(Width,Width,Scale));
    }

    void Upload(const FBatches& Batches,const FPlacements& Placements)
    {
        // Reuse buffers across camera-relative pans, including when the
        // new window contains slightly more or fewer sites of one species.
        for(int32 Slot=0;Slot<Batches.Num();++Slot)
        {
            auto* Part=Batches[Slot].Get();
            if(!Part)continue;
            const auto* Sites=Placements.Find(Slot);
            const int32 Old=Part->GetInstanceCount();
            if(!Sites || !Sites->Num())
            {
                if(Old)Part->ClearInstances();
                continue;
            }
            const int32 Num=Sites->Num();
            if(!Old || Num<Old/2)
            {
                if(Old)Part->ClearInstances();
                Part->AddInstances(*Sites,false,false,false);
                continue;
            }
            if(Old>Num)
            {
                TArray<int32> Trim;
                Trim.Reserve(Old-Num);
                for(int32 I=Old-1;I>=Num;--I)Trim.Add(I);
                Part->RemoveInstances(Trim,true);
            }
            const TArrayView<const FTransform> Poses=MakeArrayView(*Sites);
            Part->BatchUpdateInstancesTransforms(0,Poses.Left(FMath::Min(Old,Num)),false,false,true);
            if(Num>Old)Part->AddInstancesById(Poses.RightChop(Old),false,false);
        }
    }
}

// Bake one small atlas per world. Each column of a crown uses part of the
// same swatch, so all species and trunks stay in one shadow-casting section.
void PaintForest(UMaterialInterface* Parent,UProceduralMeshComponent* Trees)
{
    if(!Parent||!Trees)return;
    constexpr int32 Size=1024;
    constexpr uint32 TreeColors[]={
        0x6e5442,0x84725a,0x594733,0x31553c,0x3e6446,0x405e37,0x34594a,0x577736,
        0x65873c,0x677734,0x709344,0x516f38,0x849146,0x517d47,0x60753f,0x427345};
    TArray<FColor> Leaves,Relief;
    Leaves.SetNumUninitialized(Size*Size);Relief.SetNumUninitialized(Size*Size);
    ParallelFor(Size/8,[&](int32 Batch)
    {
        for(int32 I=Batch*8*Size;I<(Batch+1)*8*Size;I++)
        {
            using namespace GroundDetail;
            const int32 X=I%Size,Y=I/Size,Slot=(X>>8)+4*(Y>>8);
            const uint32 C=TreeColors[Slot];
            const float T=(Y&255)/255.f;
            const bool Bark=Slot<3;
            const float Broad=Noise(X*.044,Y*(Bark?.009:.052));
            const float Mid=Noise(X*.142+Broad,Y*(Bark?.017:.18));
            const float Fleck=Noise(X*.43,Y*(Bark?.038:.58));
            const float Light=(1.29f-.9f*T+.23f*Broad+.23f*Mid+.35f*Fleck);
            auto Byte=[](float V){return uint8(FMath::Clamp(V,0.f,255.f));};
            Leaves[I]=FColor(Byte((C>>16)*Light*(1.13f-.24f*T)),Byte(((C>>8)&255)*Light),Byte((C&255)*Light));
            Relief[I]=FColor(Byte(128+55*(Fleck-Broad)),Byte(128+58*(Fleck+Mid)),255);
        }
    });
    auto* Diffuse=GroundDetail::Texture(Leaves,Size,false);
    auto* Normal=GroundDetail::Texture(Relief,Size,true);
    auto* Mat=UMaterialInstanceDynamic::Create(Parent,Trees);
    if(!Diffuse||!Normal||!Mat)return;
    Mat->SetTextureParameterValue(TEXT("BaseColorTexture"),Diffuse);
    Mat->SetTextureParameterValue(TEXT("NormalTexture"),Normal);
    Mat->SetScalarParameterValue(TEXT("RoughnessConst"),.97f);
    Mat->SetScalarParameterValue(TEXT("SpecularConst"),.06f);
    Trees->SetMaterial(0,Mat);
}

struct FCountyCrown
{
    FGeometry& G;
    uint32 State;
    FLinearColor Leaf;
    int32 Slot;

    void UV(int32 ID,double U,double V)
    {
        G.Section.ProcVertexBuffer.Last().UV0=FVector2D(((ID%4)+FMath::Clamp(U,.04,.96))*.25,
            ((ID/4)+FMath::Clamp(V,.04,.96))*.25);
    }

    double Random()
    {
        State^=State<<13;
        State^=State>>17;
        State^=State<<5;
        return double(State>>8)/16777216.;
    }

    // Continuous crown normals soften the silhouette between the irregular rings.
    // Vertex light represents occluded lower branches and new growth at the tip.
    FColor Foliage(double Exposure,double Warmth) const
    {
        FLinearColor C=Leaf*float(Exposure);
        C.R*=float(.85+.43*Warmth);
        C.G*=float(.96+.09*Warmth);
        C.B*=float(1.09-.25*Warmth);
        C.A=1.f;
        return C.ToFColor(false);
    }

    void Connect(int32 A,int32 B,int32 Sides)
    {
        for(int32 I=0;I<Sides;++I)
        {
            const int32 J=(I+1)%Sides;
            G.Index(A+I,A+J,B+I);
            G.Index(B+I,A+J,B+J);
        }
    }

    void Limb(const Vec& Foot,const Vec& Tip,double Width,int32 Sides)
    {
        const Vec Tangent=(Tip-Foot).GetSafeNormal();
        const Vec X=Vec::RightVector.Cross(Tangent).GetSafeNormal();
        const Vec Y=Tangent.Cross(X);
        const int32 Base=G.Count();
        for(int32 J=0;J<2;++J)
        for(int32 I=0;I<Sides;++I)
        {
            const double A=I*(2.*UE_DOUBLE_PI/Sides);
            const Vec Normal=X*FMath::Cos(A)+Y*FMath::Sin(A);
            G.Add((J?Tip:Foot)+Normal*Width*(J?.45:1.),Normal,Paint(J?0x554435:0x786149,.84+.24*Random()));
            UV(Slot%3,.5+.39*(Normal.X+.37*Normal.Y),J?.12:.88);
        }
        Connect(Base,Base+Sides,Sides);
    }

    // Each crown is a closed indexed mesh. Pine whorls have a broad skirt
    // with drooping ends. Broadleaf lobes have rounded, asymmetrical shoulders.
    void Crown(Vec Base,double Height,double Radius,int32 Sides,int32 Rings,bool Pine,double Light)
    {
        const double Phase=Random()*2.*UE_DOUBLE_PI;
        const Vec Lean=Vec(FMath::Cos(Phase),FMath::Sin(Phase),0.)*(Radius*(Pine?.065:.18));
        const int32 Bottom=G.Add(Base,-Vec::UpVector,Foliage(.33*Light,0.));
        UV(Slot,.5,.95);
        for(int32 Ring=0;Ring<Rings;++Ring)
        {
            const double T=Pine?.10+.73*Ring/Rings:(Ring+1.)/(Rings+1.);
            const double Z=Pine?.34+.40*T:(T-.5)*2.;
            const double Reach=Pine?1.04-T:FMath::Sqrt(1.-Z*Z);
            const int32 Start=G.Count();
            for(int32 I=0;I<Sides;++I)
            {
                const double A=Phase+(I+.32*Ring)*(2.*UE_DOUBLE_PI/Sides);
                const Vec Radial(FMath::Cos(A),FMath::Sin(A),0.);
                const bool Bough=Pine && !(I%2) && Sides>=8;
                const double Scale=(Bough?1.19:.91)+.22*Random();
                const double Level=T+(Random()-.5)*(Pine?.12:.19)-(Bough?.085:0.);
                const Vec Position=Base+Lean*T+Radial*(Radius*Reach*Scale)+Vec(0.,0.,Height*Level);
                const Vec Normal=(Radial*Reach+Vec(0.,0.,Z+.13+(Random()-.5)*.35)).GetSafeNormal();
                G.Add(Position,Normal,Foliage(Light*(.48+T*.71)*(.75+.47*Random()),T));
                const int32 Half=Sides/2;
                const double Wrap=I<=Half?double(I)/Half:double(Sides-I)/(Sides-Half);
                UV(Slot,.065+.87*Wrap,.91-.82*T+.035*(Radial.Y-Radial.X)*Reach);
            }
            if(Ring)Connect(Start-Sides,Start,Sides);
            else for(int32 I=0;I<Sides;++I)G.Index(Bottom,Start+(I+1)%Sides,Start+I);
        }
        const int32 Top=G.Add(Base+Lean+Vec(0.,0.,Height),Vec::UpVector,Foliage(Light*1.27,1.));
        UV(Slot,.5,.06);
        for(int32 I=0;I<Sides;++I)G.Index(Top-Sides+I,Top-Sides+(I+1)%Sides,Top);
    }
};

void BuildCountyTree(FSite& Lot,const FCountyShape& S,uint32 Seed,double Span,int32 VertexCount,bool bLab)
{
    const double H=FMath::Max(1.,S.Height);
    const double R=FMath::Max(.4,S.Width*.5);
    const double Altitude=Lot.Origin.Z;
    if(!bLab && Altitude>1720.+((Seed>>16)&255)*1.55)return;
    // A diagnostic cook may not contain the authored PCW21 library.
    const bool Pine=bLab?(S.X2>=16. && S.X2<22.):(Seed%9u)<3u||Altitude>1160.+((Seed>>8)&255)*1.4;
    const int32 Tint=S.Color?S.Color:0x55773f;
    auto Leaf=FLinearColor::FromSRGBColor(FColor((Tint>>16)&255,(Tint>>8)&255,Tint&255));
    if(Pine)Leaf*=FLinearColor(.55f,.84f,1.08f);
    FCountyCrown Tree{Lot.G,Seed|1u,Leaf,int32(Pine?3+Seed%4:7+Seed%9)};
    const Vec Root=Lot.Origin;
    const Vec Up=Vec::UpVector;
    // Spread LOD changes across the stand. The more expensive branching
    // models are reserved for the center of close views and small groves.
    const double Scale=(Span*.73+Root.Size2D()*.74)*(.88+Tree.Random()*.26);
    const int Detail=Scale<398. && VertexCount<270000?4:
                     Scale<900. && VertexCount<330000?3:
                     Scale<1500. && VertexCount<405000?2:
                     Scale<3650. && VertexCount<500000?1:0;
    if(VertexCount>MaxFeatureVertices-16)return;
    const double Radius=R*(Pine?.73:1.);
    if(Detail==0)
    {
        // At regional scale the crown and its shaded base take 7-10 vertices.
        Tree.Crown(Root-Up*.25,H,Radius, Pine?5:4,Pine?1:2,Pine,.94);
        return;
    }
    const Vec Fork=Root+Up*(H*(Pine?.57:.51))+Lot.AxisX*(R*.055);
    Tree.Limb(Root-Up*.62,Fork,FMath::Clamp(H*.016,.10,.46),Detail>=3?5:3);
    if(Pine)
    {
        const int32 Levels=Detail==4?6:Detail==3?4:Detail==2?3:2;
        const int32 Sides=Detail==4?12:Detail==3?8:Detail==2?6:5;
        for(int32 I=0;I<Levels;++I)
        {
            const double T=double(I)/(Levels-1);
            const double Base=.16+T*(Detail>=3?.54:.32);
            const double Height=FMath::Min(1.-Base,1.22/Levels+.10);
            Tree.Crown(Root+Up*(H*Base),H*Height,Radius*(1.-T*.49),Sides,
                       Detail==4?3:Detail==3?2:1,true,.77+.36*T);
        }
        return;
    }
    if(Detail<=2)
    {
        Tree.Crown(Root+Up*(H*.22),H*.78,Radius,Detail==2?7:5,Detail==2?3:2,false,1.);
        if(Detail==2)
        {
            const double A=Tree.Random()*UE_DOUBLE_PI;
            const Vec Side=Lot.AxisX*FMath::Cos(A)+Lot.AxisY*FMath::Sin(A);
            Tree.Crown(Root+Side*Radius*.64+Up*(H*.19),H*.51,Radius*.58,5,2,false,.87);
            Tree.Crown(Root-Side*Radius*.67+Up*(H*.33),H*.48,Radius*.54,5,2,false,1.);
        }
        return;
    }
    Tree.Crown(Root+Up*(H*.33),H*.67,Radius*.78,Detail==4?9:7,3,false,1.08);
    const int32 Limbs=Detail==4?7:5;
    for(int32 I=0;I<Limbs;++I)
    {
        const double A=(I+Tree.Random()*.44)*(2.*UE_DOUBLE_PI/Limbs);
        const Vec Side=Lot.AxisX*FMath::Cos(A)+Lot.AxisY*FMath::Sin(A);
        const double Extent=Radius*(.48+.24*Tree.Random());
        const double Base=H*(.21+.21*Tree.Random());
        const Vec Bud=Root+Side*Extent+Up*Base;
        const double Height=H*(.36+.17*Tree.Random());
        if(Detail==4)
        {
            Tree.Limb(Root+Up*(H*.22),Bud+Up*(Height*.35),H*.008,4);
            Tree.Crown(Bud+Side*Radius*.28+Up*Height*.32,Height*.68,Radius*.31,5,2,false,1.07);
        }
        Tree.Crown(Bud,Height,Radius*(.48+.16*Tree.Random()),Detail==4?7:5,2,false,.79+.29*Tree.Random());
    }
}
