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

    bool Bind(UMaterialInterface* Base,UProceduralMeshComponent* Mesh,bool Loose,bool Packed)
    {
        if(!Base||!Mesh)return false;
        auto* Material=UMaterialInstanceDynamic::Create(Base,Mesh);
        if(!Material)return false;
        constexpr int32 N=512;
        TArray<FColor> Pixels,Normals;
        Pixels.SetNumUninitialized(N*N);
        if(Packed)Normals.SetNumUninitialized(N*N);
        // The standard cook has a lit texture input. The dedicated pavement
        // graph additionally takes the tint from vertices and roughness from A.
        const FVector3f Color=Packed?FVector3f(196,196,196):
            Loose?FVector3f(166,144,110):FVector3f(68,72,75);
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
                const float Shine=Loose?.93f:.79f+.08f*Fine-.21f*Repair+.03f*Stone;
                Pixels[Y*N+X]=FColor(Byte(Color.X*Factor),Byte(Color.Y*Factor),Byte(Color.Z*Factor),Byte(255*Shine));
                if(Packed)
                {
                    float Scale=Loose?38.f:21.f;
                    Normals[Y*N+X]=FColor(Byte(128+Scale*(Fleck-Stone)),Byte(128+Scale*(Fine+Stone)),255,255);
                }
            }
        });
        auto* Pattern=Texture(Pixels,N,false,nullptr,true);
        if(!Pattern)return false;
        Material->SetTextureParameterValue(TEXT("BaseColorTexture"),Pattern);
        if(Packed)
        {
            auto* Normal=Texture(Normals,N,true,nullptr,true);
            if(!Normal)return false;
            Material->SetTextureParameterValue(TEXT("NormalTexture"),Normal);
        }
        else
        {
            Material->SetScalarParameterValue(TEXT("SpecularConst"),Loose?.13f:.25f);
            Material->SetScalarParameterValue(TEXT("RoughnessConst"),Loose?.94f:.81f);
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
