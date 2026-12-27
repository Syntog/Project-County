// Dynamic terrain is streamed independently from the saved world. Keep the
// material in the native cook and rebuild only its texture inputs on tile changes.
UMaterialInterface* GroundMaterial()
{
    // The native Windows cook contains a lit FlattenMaterial instance with
    // UseBaseColor enabled. Its generated asset suffix varies by engine build.
    TArray<FString> Names;
    IFileManager::Get().FindFiles(Names,*(FPaths::EngineContentDir()/TEXT("BasicShapes/M_Cube_WorldGridMaterial_*.uasset")),true,false);
    Names.Sort();
    for(const FString& File:Names)
    {
        FString Name=FPaths::GetBaseFilename(File);
        FString Path=TEXT("/Engine/BasicShapes/")+Name+TEXT(".M_")+Name;
        if(auto* Base=LoadObject<UMaterialInterface>(nullptr,*Path,nullptr,LOAD_NoWarn))
        {
            UTexture* Input=nullptr;
            if(Base->GetTextureParameterValue(FMaterialParameterInfo(TEXT("BaseColorTexture")),Input))return Base;
        }
    }
    return nullptr;
}

namespace GroundDetail
{
    // The centre 81.25% of the image maps linearly to the editable window.
    // The border covers all outer bands at progressively coarser texel sizes.
    constexpr double Interior=.8125;
    // Sample in absolute county metres, preserving the pattern through pans,
    // camera rotation, save reloads, and floating origin changes.
    inline uint32 Hash(uint32 X,uint32 Y)
    {
        uint32 H=(X*0x8da6b343u)^(Y*0xd8163841u);
        H^=H>>16; H*=0x7feb352du; H^=H>>15; H*=0x846ca68bu;
        return H^(H>>16);
    }
    inline float Value(int32 X,int32 Y) {return (Hash(X,Y)>>8)*(2.f/16777216.f)-1.f;}
    inline float Smooth(float V){ V=FMath::Clamp(V,0.f,1.f);return V*V*(3.f-2.f*V); }
    inline float Noise(double U,double V)
    {
        const int32 X=FMath::FloorToInt(U),Y=FMath::FloorToInt(V);
        const float A=Smooth(float(U-X)),B=Smooth(float(V-Y));
        return FMath::Lerp(FMath::Lerp(Value(X,Y),Value(X+1,Y),A),
                           FMath::Lerp(Value(X,Y+1),Value(X+1,Y+1),A),B);
    }
    struct FGroundSample
    {
        FVector3f Color;
        float Rock;
        float Beach;
        float Alpine;
    };

    // One owner per mip, from CPU preparation through the final RHI update.
    // The render command can outlive both the incoming snapshot and the HUD.
    struct FMipChain
    {
        int32 Size=0;
        TArray<TArray<FColor>> Levels;

        void Build(TArray<FColor>&& Image,int32 Width,bool Wrap=false)
        {
            Size=Width;
            Levels.Reserve(FMath::FloorLog2(uint32(Size))+1);
            Levels.Add(MoveTemp(Image));
            for(int32 Side=Size/2;Side>0;Side/=2)
            {
                const FColor* Src=Levels.Last().GetData();
                auto& Dest=Levels.AddDefaulted_GetRef();
                Dest.SetNumUninitialized(Side*Side);
                const int32 Pitch=2*Side;
                for(int32 Y=0;Y<Side;++Y)
                for(int32 X=0;X<Side;++X)
                {
                    const FColor* Q=Src+2*(X+Y*Pitch);
                    const auto Average=[Q,Pitch](int32 K)
                    {
                        const auto* P=reinterpret_cast<const uint8*>(Q)+K;
                        return uint8((P[0]+P[4]+P[4*Pitch]+P[4*Pitch+4]+2)/4);
                    };
                    Dest[Y*Side+X]=FColor(Average(2),Average(1),Average(0),Wrap?Average(3):255);
                }
            }
        }
    };

    struct FMipUpload
    {
        TArray<FColor> Pixels;
        FUpdateTextureRegion2D Rect;
        FMipUpload(TArray<FColor>&& Source,int32 Side)
            : Pixels(MoveTemp(Source)),Rect(0,0,0,0,Side,Side) {}
    };

    UTexture2D* UploadTexture(FMipChain& Chain,bool Normal,UTexture2D* Existing,bool Wrap=false)
    {
        const int32 Size=Chain.Size;
        if(!Size)return nullptr;
        const bool Reuse=Existing && Existing->GetSizeX()==Size && Existing->GetSizeY()==Size &&
            Existing->GetNumMips()==Chain.Levels.Num() && Existing->NeverStream &&
            !Existing->IsCurrentlyVirtualTextured() && Existing->GetResource() &&
            Existing->GetResource()->GetTexture2DResource();
        UTexture2D* Tile=Reuse?Existing:UTexture2D::CreateTransient(Size,Size,PF_B8G8R8A8);
        if(!Tile)return nullptr;
        if(!Reuse)
        {
            Tile->SRGB=!Normal;
            Tile->NeverStream=true;
            Tile->LODGroup=Normal?TEXTUREGROUP_WorldNormalMap:TEXTUREGROUP_World;
            Tile->Filter=TF_Trilinear;
            Tile->AddressX=Wrap?TA_Wrap:TA_Clamp; Tile->AddressY=Wrap?TA_Wrap:TA_Clamp;
        }
        auto& Mips=Tile->GetPlatformData()->Mips;
        for(int32 Side=Size,Level=0;Side>0;Side/=2,++Level)
        {
            auto& Pixels=Chain.Levels[Level];
            if(Reuse)
            {
                auto Upload=MakeShared<FMipUpload,ESPMode::ThreadSafe>(MoveTemp(Pixels),Side);
                Tile->UpdateTextureRegions(Level,1,&Upload->Rect,Side*sizeof(FColor),sizeof(FColor),
                    reinterpret_cast<uint8*>(Upload->Pixels.GetData()),
                    [Upload](uint8*,const FUpdateTextureRegion2D*){(void)Upload;});
                continue;
            }
            if(Level>0)Mips.Add(new FTexture2DMipMap(Side,Side,1));
            auto& Bytes=Mips.Last().BulkData;
            Bytes.Lock(LOCK_READ_WRITE);
            const int64 Count=Pixels.Num()*sizeof(FColor);
            FMemory::Memcpy(Bytes.Realloc(Count),Pixels.GetData(),Count);
            Bytes.Unlock();
        }
        if(!Reuse)Tile->UpdateResource();
        return Tile;
    }

    // Startup-only bark, leaves and pavement use the same filter and wrap rules.
    UTexture2D* Texture(TArray<FColor>& Pixels,int32 Size,bool Normal,UTexture2D* Existing=nullptr,bool Wrap=false)
    {
        FMipChain Chain;
        Chain.Build(MoveTemp(Pixels),Size,Wrap);
        return UploadTexture(Chain,Normal,Existing,Wrap);
    }

    void PaintTile(const FCountyFrame& F,const FGeometry& Mesh,const FGeometry& Outer,int32 Size,
        FMipChain& Diffuse,FMipChain& Relief)
    {
        if(!Size||(F.NaturalView&&F.Span>65000.)||F.Colors.Num()!=F.Grid*F.Grid)return;
        const int32 N=F.Grid;
        const bool bLab=F.UsesLabTerrain();
        TArray<FGroundSample> Samples;
        const int32 Count=N*N;
        constexpr int32 Rows=FCountyFrame::HorizonRings, PerSide=FCountyFrame::HorizonSides, RowSize=4*PerSide;
        const int32 Boundary=4*(N-1);
        const bool Distant=F.HorizonHeights.Num()==Rows*RowSize&&Outer.Count()>=Boundary+Rows*RowSize;
        Samples.SetNumUninitialized(Count+(Distant?Rows*RowSize:0));
        for(int32 I=0;I<Samples.Num();++I)
        {
            const float H=I<Count?F.Heights[I]:F.HorizonHeights[I-Count];
            const int32 C=I<Count?F.Colors[I]:F.HorizonColors[I-Count];
            const float Slope=1.f-float(I<Count?Mesh.Section.ProcVertexBuffer[I].Normal.Z:
                Outer.Section.ProcVertexBuffer[Boundary+I-Count].Normal.Z);
            auto& S=Samples[I];
            S.Color=FVector3f((C>>16)&255,(C>>8)&255,C&255);
            S.Rock=Smooth((Slope-.019f)*7.f);
            S.Beach=Smooth((2.6f-H)*.48f);
            S.Alpine=Smooth((H-1430.f)/780.f);
            if(F.NaturalView && !bLab && (N==505 || N==169))
            {
                // Match the cooked material's elevation and slope response
                // in the distant rings and in unloaded Landscape components.
                const float Snow=Smooth((H-3502.f)/488.f);
                const float Grass=FMath::Pow(FMath::Clamp(1.f-Slope,0.f,1.f),12.f);
                S.Color=FMath::Lerp(FVector3f(128,121,111),FMath::Lerp(
                    FVector3f(115,131,80),FVector3f(226,233,241),Snow),Grass);
                S.Rock=1.f-Grass;S.Alpine=Snow;
            }
        }
        TArray<FColor> Pixels,Normals;
        Pixels.SetNumUninitialized(Size*Size);
        Normals.SetNumUninitialized(Size*Size);
        const double Interval=F.Span/(Size*Interior);
        const float Grain=FMath::Clamp(1.4f-float(Interval)*.28f,0.f,1.f);
        const double Detail=FMath::Min(1.,.64/Interval);
        const double AnalysisScale=1./FMath::Max(180.,Interval*2.5);
        // The texture is a power of two. Every pixel on one square ring
        // has exactly the same radius, including the two negative quadrants.
        TArray<double> RingFactor;
        RingFactor.SetNumUninitialized(Size/2);
        for(int32 K=0;K<Size/2;++K)
        {
            const double Radius=(2.*K+1.)/Size;
            const double At=FMath::Max(0.,(Radius-Interior)/(1.-Interior)*Rows);
            RingFactor[K]=At>0.?F.Span*.5*FMath::Pow(FMath::Max(1.,F.HorizonScale),At/Rows)/Radius:F.Span*.5/Interior;
        }
        ParallelFor(Size/8,[&](int32 Batch)
        {
            for(int32 Y=Batch*8;Y<(Batch+1)*8;++Y)
            {
                const double DY=(2.*Y+1.)/Size-1.;
                for(int32 X=0;X<Size;++X)
                {
                    const double DX=(2.*X+1.)/Size-1.;
                    const double Radius=FMath::Max(FMath::Abs(DX),FMath::Abs(DY));
                    const double Factor=RingFactor[int32(Radius*(Size/2))];
                    const double At=FMath::Max(0.,(Radius-Interior)/(1.-Interior)*Rows);
                    const double Divisor=FMath::Max(Radius,Interior);
                    float A,B;
                    int32 Id0,Id1,Id2,Id3;
                    if(!Distant || At<1.)
                    {
                        const double I=(.5+.5*DX/Divisor)*(N-1),J=(.5+.5*DY/Divisor)*(N-1);
                        const int32 Col=FMath::Clamp(int32(I),0,N-2),Row=FMath::Clamp(int32(J),0,N-2);
                        A=float(I-Col);B=float(J-Row);
                        Id0=Row*N+Col;Id1=Id0+1;Id2=Id0+N;Id3=Id2+1;
                    }
                    else
                    {
                        const double Position=(FMath::Abs(DY)>=FMath::Abs(DX)?
                            (DY<0.?.5+.5*DX/Radius:2.5-.5*DX/Radius):
                            (DX>0.?1.5+.5*DY/Radius:3.5-.5*DY/Radius))*PerSide;
                        const int32 K=FMath::Clamp(int32(Position),0,RowSize-1);
                        const int32 R=FMath::Clamp(int32(At)-1,0,Rows-2);
                        A=float(Position-K);B=float(At-1.-R);
                        Id0=Count+R*RowSize+K;Id1=Count+R*RowSize+(K+1)%RowSize;
                        Id2=Id0+RowSize;Id3=Id1+RowSize;
                    }
                    const double U=F.CX+DX*Factor,V=F.CY+DY*Factor;
                    auto Read=[&](auto Member){
                        return FMath::Lerp(FMath::Lerp(Samples[Id0].*Member,Samples[Id1].*Member,A),
                                           FMath::Lerp(Samples[Id2].*Member,Samples[Id3].*Member,A),B);
                    };
                    FVector3f Base=Read(&FGroundSample::Color);
                    const float ScreenEdge=1.f-.55f*Smooth(float(At/Rows));
                    const double P=.8*U+.6*V,Q=.8*V-.6*U;
                    auto Byte=[](float F0){return uint8(FMath::Clamp(F0+.5f,0.f,255.f));};
                    if(!F.NaturalView)
                    {
                        // Keep the survey hue and legend. Add fine relief to the
                        // same mip-filtered material, without repainting biomes.
                        const float BroadShade=Noise(U*AnalysisScale,V*AnalysisScale);
                        const float GrainShade=Noise(P*.58*Detail,Q*.58*Detail);
                        const FVector3f Tint=Base*(1.f+ScreenEdge*(.115f*BroadShade+.075f*GrainShade));
                        Pixels[Y*Size+X]=FColor(Byte(Tint.X),Byte(Tint.Y),Byte(Tint.Z));
                        Normals[Y*Size+X]=FColor(Byte(128.f+9.f*GrainShade),Byte(128.f+7.f*BroadShade),255);
                        continue;
                    }
                    const float Broad=Noise(P*.021,Q*.016);
                    const float Soil=Noise((U+Broad*5.)*.096,V*.115);
                    const float Tuft=Noise(P*.48*Detail,Q*.56*Detail);
                    const float Fine=Noise(U*1.57*Detail,V*1.23*Detail);
                    const float Fleck=(Grain>0.f?Grain*Noise(Q*3.17,P*3.75):0.f)
                        +(Grain<1.f?(1.f-Grain)*Noise(P*.143,Q*.21):0.f);
                    const float Alpine=Read(&FGroundSample::Alpine);
                    const float Rock=Smooth((Read(&FGroundSample::Rock)-.13f)*1.72f+.34f*Soil+.48f*Alpine);
                    FVector3f Color;
                    // TL8 already supplied the soil, rock and canopy tint.
                    // Retain fine grain without painting another climate on it.
                    if(bLab)Color=Base*(1.f+ScreenEdge*(.085f*Broad+.09f*Soil+.065f*Tuft+.065f*Fine+.08f*Fleck));
                    else if(N==505)Color=Base*(1.f+.21f*Noise(U/180.,V/180.)+.055f*Broad+.041f*Soil);
                    else
                    {
                        const float Dry=Smooth((Broad+.46f*Soil+.27f*Tuft-.08f)*1.27f);
                        const float Beach=Read(&FGroundSample::Beach);
                        Color=Base*FVector3f(.84f,.867f,.81f);
                        Color+=FVector3f(24.f,11.f,-1.f)*Dry;
                        Color=FMath::Lerp(Color,FVector3f(193.f,177.f,134.f),Beach);
                        const float Strata=Noise(P*.067*Detail+(Soil+Tuft)*.38,Q*.85*Detail);
                        Color=FMath::Lerp(Color,FVector3f(115.f,108.f,94.f)*(1.f+.235f*Strata),Rock);
                        Color=FMath::Lerp(Color,FVector3f(218.f,227.f,233.f),Smooth((Alpine-.56f)*2.55f-.91f*Rock+.18f*Soil+.21f*Broad));
                        const float Light=1.f+Broad*.094f+Soil*.119f+Tuft*.108f+Fine*.092f+Fleck*.103f;
                        Color=FMath::Lerp(Base,Color*Light,ScreenEdge);
                    }
                    Pixels[Y*Size+X]=FColor(Byte(Color.X),Byte(Color.Y),Byte(Color.Z));
                    const float Amplitude=ScreenEdge*(11.f+Rock*30.f);
                    Normals[Y*Size+X]=FColor(Byte(128.f+(Tuft-Fine)*Amplitude),
                        Byte(128.f+(Fleck+Soil*.52f)*Amplitude),255,255);
                }
            }
        },EParallelForFlags::BackgroundPriority);
        Diffuse.Build(MoveTemp(Pixels),Size);
        Relief.Build(MoveTemp(Normals),Size);
    }

    bool BindTile(UMaterialInstanceDynamic* Material,FMipChain& Color,FMipChain& Normal,
        TWeakObjectPtr<UTexture2D>& Diffuse,TWeakObjectPtr<UTexture2D>& Relief)
    {
        if(!Material||!Color.Size||!Normal.Size)return false;
        auto* ColorMap=UploadTexture(Color,false,Diffuse.Get());
        auto* NormalMap=UploadTexture(Normal,true,Relief.Get());
        if(!ColorMap||!NormalMap)return false;
        Diffuse=ColorMap;Relief=NormalMap;
        Material->SetTextureParameterValue(TEXT("BaseColorTexture"),ColorMap);
        Material->SetTextureParameterValue(TEXT("NormalTexture"),NormalMap);
        Material->SetScalarParameterValue(TEXT("RoughnessConst"),.91f);
        Material->SetScalarParameterValue(TEXT("SpecularConst"),.17f);
        return true;
    }
}
