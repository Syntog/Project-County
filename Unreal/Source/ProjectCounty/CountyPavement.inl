// Repeating road surfaces in alignment coordinates. Both textures are built
// once, kept alive by the component material and shared between all roads.
namespace Pavement
{
    using namespace GroundDetail;

    // Integer frequencies make noise continuous across texture edges.
    float TileNoise(float U,float V,int32 FX,int32 FY)
    {
        const float X=U*FX,Y=V*FY;
        const int32 A=FMath::FloorToInt(X),B=FMath::FloorToInt(Y);
        const float TX=Smooth(X-A),TY=Smooth(Y-B);
        const int32 C=(A+1)%FX,D=(B+1)%FY;
        return FMath::Lerp(FMath::Lerp(Value(A,B),Value(C,B),TX),
                           FMath::Lerp(Value(A,D),Value(C,D),TX),TY);
    }

    bool Bind(UMaterialInterface* Base,UProceduralMeshComponent* Mesh,bool Loose,bool Packed,bool Worn,bool FlatTest)
    {
        if(!Base||!Mesh)return false;
        auto* Material=UMaterialInstanceDynamic::Create(Base,Mesh);
        if(!Material)return false;
        constexpr int32 N=512;
        TArray<FColor> Pixels,Normals;
        Pixels.SetNumUninitialized(N*N);
        Normals.SetNumUninitialized(N*N);
        TArray<float> Relief;
        Relief.SetNumUninitialized(N*N);
        // The standard cook has a lit texture input. The dedicated pavement
        // graph additionally takes the tint from vertices and roughness from A.
        const float Roughness=Loose?.94f:Worn?.56f:.74f;
        const FVector3f Color=(Packed?FVector3f(196,196,196):
            Loose?FVector3f(166,144,110):FVector3f(68,72,75))*(Worn?.94f:1.f);
        ParallelFor(N,[&](int32 Y)
        {
            auto Byte=[](float X){return uint8(FMath::Clamp(X+.5f,0.f,255.f));};
            for(int32 X=0;X<N;++X)
            {
                const float U=float(X)/N,V=float(Y)/N;
                const float Fleck=Value(X,Y),Stone=TileNoise(U,V,186,294);
                const float Fine=TileNoise(U,V,49,93),Streak=TileNoise(U,V,79,6);
                const float Broad=TileNoise(U,V,7,12);
                const float Texture=.20f*Fleck+.16f*Stone+.095f*Fine+.085f*Broad+.056f*Streak;
                // A meandering hairline repair with feathered edges. Stagger
                // its ends across the pavement rather than striping every lane.
                const float Dist=FMath::Abs(V-.56f-.038f*Broad-.012f*Fine-.003f*Fleck);
                const float Repair=(1.f-Smooth(Dist*190.f))*Smooth((.21f-FMath::Abs(U-.32f))*14.f);
                const float Seam=Smooth((.014f-FMath::Min(U,1.f-U))*90.f);
                const float Factor=Loose?1.f+1.24f*Texture:
                    1.f+Texture-.39f*Repair-.135f*Seam+.13f*FMath::Max(0.f,Stone);
                const float Shine=Roughness+.055f*Fine-.21f*Repair+.03f*Stone;
                Pixels[Y*N+X]=FColor(Byte(Color.X*Factor),Byte(Color.Y*Factor),Byte(Color.Z*Factor),Byte(255*Shine));
                // Height in texture space. Derive both tangent components
                // from the same stones and cracks that affect surface color.
                Relief[Y*N+X]=(Loose?.70f:.32f)*Fleck+(Loose?1.32f:.55f)*Stone
                    +.31f*Fine+.25f*Streak-.44f*Seam-(Loose?0.f:1.8f*Repair);
            }
        });
        ParallelFor(N,[&](int32 Y)
        {
            auto Sample=[&](int X,int Row){return Relief[((Row+N)%N)*N+(X+N)%N];};
            for(int32 X=0;X<N;++X)
            {
                const float Dx=Sample(X-1,Y)-Sample(X+1,Y);
                const float Dy=Sample(X,Y-1)-Sample(X,Y+1);
                const float Wear=Worn?.62f:1.f;
                const auto Unit=FVector3f(.28f*Dx*Wear,.135f*Dy*Wear,1.f).GetSafeNormal();
                auto Pack=[](float A){return uint8(127.5f*(1.f+A)+.5f);};
                Normals[Y*N+X]=FColor(Pack(Unit.X),Pack(Unit.Y),Pack(Unit.Z),255);
            }
        });
        auto* Pattern=Texture(Pixels,N,false,nullptr,true);
        if(!Pattern)return false;
        Material->SetTextureParameterValue(TEXT("BaseColorTexture"),Pattern);
        if(FlatTest)Normals.Init(FColor(128,128,255,255),N*N);
        auto* Normal=Texture(Normals,N,true,nullptr,true);
        if(!Normal)return false;
        Material->SetTextureParameterValue(TEXT("NormalTexture"),Normal);
        if(!Packed)
        {
            Material->SetScalarParameterValue(TEXT("SpecularConst"),Loose?.17f:.36f);
            Material->SetScalarParameterValue(TEXT("RoughnessConst"),Roughness);
        }
        UTexture *ColorMap=nullptr,*Bump=nullptr;
        float Rough=0.f;
        const bool ColorOK=Material->GetTextureParameterValue(FMaterialParameterInfo(TEXT("BaseColorTexture")),ColorMap) && ColorMap==Pattern;
        const bool BumpOK=Material->GetTextureParameterValue(FMaterialParameterInfo(TEXT("NormalTexture")),Bump) && Bump==Normal;
        const bool RoughOK=Packed || (Material->GetScalarParameterValue(FMaterialParameterInfo(TEXT("RoughnessConst")),Rough)
            && FMath::IsNearlyEqual(Rough,Roughness));
        if(FParse::Param(FCommandLine::Get(),TEXT("CountyRoadTest")))
        {
            const FString File=FPaths::ProjectSavedDir()/TEXT("CountyTests")/(Loose?TEXT("gravel.txt"):Worn?TEXT("worn.txt"):TEXT("asphalt.txt"));
            FFileHelper::SaveStringToFile(FString::Printf(TEXT("%s color=%d normal=%d roughness=%d scalar=%.2f mips=%d source=%s"),
                ColorOK && BumpOK && RoughOK?TEXT("PASS"):TEXT("FAIL"),ColorOK,BumpOK,RoughOK,Rough,
                Normal->GetPlatformData()->Mips.Num(),*Base->GetPathName()),*File);
        }
        Mesh->SetMaterial(0,Material);
        return true;
    }

    // Parameterize every station with the continuous original road distance.
    // Using a local period avoids loss of UV precision on long regional roads.
    void Strip(FGeometry& Target,const Vec& A,const Vec& B,const Vec& C,const Vec& D,
               double Start,double Length,double Left,double Right,bool Loose)
    {
        const Vec Normal=(C-A).Cross(D-B).GetSafeNormal();
        if(Normal.IsNearlyZero())return;
        const double Along=Loose?9.:17.,Across=Loose?5.:7.3152;
        const double V=FMath::Fmod(Start,Along)/Along;
        const Vec Lateral=((D-A)+(C-B)).GetSafeNormal();
        const FColor Tint=Paint(Loose?0xd5b88a:0x54595d);
        auto Vertex=[&](const Vec& At,double X,double Y)
        {
            int32 I=Target.Add(At,Normal,Tint);
            auto& Point=Target.Section.ProcVertexBuffer[I];
            Point.UV0=FVector2D(X/Across,Y);
            Point.Tangent=FProcMeshTangent(Lateral,true);
            return I;
        };
        const int32 I=Vertex(A,Left,V);
        Vertex(B,Left,V+Length/Along);
        Vertex(C,Right,V+Length/Along);
        Vertex(D,Right,V);
        Target.Index(I,I+1,I+2);
        Target.Index(I,I+2,I+3);
    }
}
