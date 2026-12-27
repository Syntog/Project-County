// Inside CountyLandscape. The same four UV pairs drive M_Land and
// M_LabWater in the standalone Lab. World-space textures follow the survey
// origin when a streaming window recentres under the camera.
namespace LabSurface
{
    struct FSite
    {
        uint32 Banks=0,Climate=0,Flow=0;
        float Stage=0;
        FSite()=default;
        FSite(const TArray<uint32>& Layers,int32 I)
        {
            if(Layers.IsValidIndex(I*4+3))
            {
                Banks=Layers[I*4];Climate=Layers[I*4+1];Flow=Layers[I*4+2];
                FMemory::Memcpy(&Stage,&Layers[I*4+3],sizeof(Stage));
            }
        }
        double Depth(double Height,double Water) const
        {
            return Water>-9000.?Water-Height:FMath::Min(-.00001,double(Stage)-Height);
        }
        double Rock() const {return (Banks&255)/255.;}
        double Sediment() const {return ((Banks>>8)&255)/255.;}
        double Flood() const {return ((Climate>>16)&255)/255.;}
        void Ground(FProcMeshVertex& V,double Bend) const
        {
            const double Slope=FMath::Min(100.,V.Normal.Size2D()/FMath::Max(.0001,V.Normal.Z));
            V.UV0=FVector2D(Rock(),Sediment());
            V.UV1=FVector2D(Bend/FMath::Sqrt(.082+.17*Slope*Slope+Bend*Bend),(Climate>>24)/255.);
            V.UV2=FVector2D(Slope,(Banks>>24)/255.);
            V.UV3=FVector2D((Climate&255)/255.,Flood());
            V.Color.A=uint8(Climate>>8);
        }
    };

    // Local convexity over three radii, measured after roads and brush edits.
    double Shoulder(const FCountyFrame& F,int32 X,int32 Y,double Step)
    {
        const int32 N=F.Grid,I=Y*N+X;
        const auto Axis=[&](int32 Radius,int32 At,int32 Stride)
        {
            const int32 L=FMath::Min(At,Radius),R=FMath::Min(N-1-At,Radius);
            return L&&R?((F.Heights[I]-F.Heights[I-L*Stride])/L+
                (F.Heights[I]-F.Heights[I+R*Stride])/R)/Step:0.;
        };
        auto Bend=[&](int32 R){return Axis(R,X,1)+Axis(R,Y,N);};
        return .36*Bend(2)+.41*Bend(6)+.23*Bend(18);
    }

    struct FBank
    {
        Vec Bed;
        double Depth=0.,Incline=0.;
        FSite Site;
        int32 Index=INDEX_NONE;
    };

    // Intersect each water triangle with its actual bed. Shared edges use a
    // single crossing and zero-depth vertices never receive wave displacement.
    struct FShore
    {
        FGeometry& Mesh;
        TArray<FBank> Banks;
        TMap<uint64,int32> Rim;
        uint8 Pitch;
        FShore(FGeometry& InMesh,int32 Count,double Step) : Mesh(InMesh),
            Pitch(uint8(FMath::CeilToInt(FMath::Clamp(Step/8.,0.,1.)*255.)))
        {
            Banks.SetNum(Count);
        }
        int32 Add(const Vec& P,double Depth,const FBank& B)
        {
            const int32 I=Mesh.Add(P,Vec::UpVector,Paint(0x26546a));
            auto& V=Mesh.Section.ProcVertexBuffer[I];
            V.Color.A=Depth>0.?Pitch:255;
            V.UV0=FVector2D(FMath::Min(Depth,8192.),B.Incline);
            V.UV1=FVector2D(int16(B.Site.Flow&65535)/8191.,int16(B.Site.Flow>>16)/8191.);
            V.UV2=FVector2D(B.Site.Sediment(),((B.Site.Banks>>16)&255)/255.);
            V.UV3=FVector2D(B.Site.Rock(),B.Site.Flood());
            return I;
        }
        int32 Endpoint(int32 I)
        {
            auto& B=Banks[I];
            if(B.Index==INDEX_NONE)B.Index=Add(B.Bed+Vec(0.,0.,B.Depth),B.Depth,B);
            return B.Index;
        }
        int32 Crossing(int32 A,int32 B)
        {
            if(Banks[A].Depth<=0.)Swap(A,B);
            const uint64 Key=(uint64(A)<<32)|uint32(B);
            if(const int32* Known=Rim.Find(Key))return *Known;
            const auto& Wet=Banks[A];
            const auto& Dry=Banks[B];
            const double T=Wet.Depth/(Wet.Depth-Dry.Depth);
            const int32 I=Add(FMath::Lerp(Wet.Bed,Dry.Bed,T),0.,Wet);
            Rim.Add(Key,I);
            return I;
        }
        void Face(int32 A,int32 B,int32 C)
        {
            const bool WA=Banks[A].Depth>0.,WB=Banks[B].Depth>0.,WC=Banks[C].Depth>0.;
            if(!WA&&!WB&&!WC)return;
            if(WA&&WB&&WC)
            {
                Mesh.Index(Endpoint(A),Endpoint(B),Endpoint(C));
                return;
            }
            int32 Polygon[4],Count=0,Prev=C;
            for(int32 I:{A,B,C})
            {
                if((Banks[Prev].Depth>0.)!=(Banks[I].Depth>0.))Polygon[Count++]=Crossing(Prev,I);
                if(Banks[I].Depth>0.)Polygon[Count++]=Endpoint(I);
                Prev=I;
            }
            Mesh.Index(Polygon[0],Polygon[1],Polygon[2]);
            if(Count==4)Mesh.Index(Polygon[0],Polygon[2],Polygon[3]);
        }
    };

    void Water(const FCountyFrame& F,FGeometry& Sea)
    {
        const int32 N=F.Grid;
        const double Step=F.Span/(N-1),Half=F.Span*.5;
        FShore Shore(Sea,N*N,Step);
        for(int32 Y=0;Y<N;++Y)
        for(int32 X=0;X<N;++X)
        {
            const int32 I=Y*N+X;
            const double Z=F.Heights[I];
            const double DX=(F.Heights[I+(X+1<N)]-F.Heights[I-(X>0)])/(X>0&&X+1<N?2.*Step:Step);
            const double DY=(F.Heights[I+N*(Y+1<N)]-F.Heights[I-N*(Y>0)])/(Y>0&&Y+1<N?2.*Step:Step);
            const FSite Site(F.LabSurface,I);
            Shore.Banks[I]={Vec(X*Step-Half,Y*Step-Half,Z),Site.Depth(Z,F.Water[I]),
                1.-1./FMath::Sqrt(1.+DX*DX+DY*DY),Site};
            if(!X||!Y)continue;
            Shore.Face(I-N-1,I-N,I-1);
            Shore.Face(I-1,I-N,I);
        }
    }
}
