#include "CountyCouncil.h"
#include "CountyGame.h"
#include "CanvasItem.h"
#include "Dom/JsonObject.h"
#include "Engine/Canvas.h"
#include "GlobalRenderResources.h"
#include "Serialization/JsonSerializer.h"

namespace CountyCivic
{
    using EView=FCountyCouncil::EView;
    const auto Accent=FLinearColor::FromSRGBColor(FColor(255,190,64));
    const auto Paper=FLinearColor::FromSRGBColor(FColor(242,243,245));
    const auto Quiet=FLinearColor::FromSRGBColor(FColor(185,194,204));
    const auto Dark=FLinearColor::FromSRGBColor(FColor(25,26,30));
    const auto Edge=FLinearColor::FromSRGBColor(FColor(68,73,80));

    double Side(FVector2D A,FVector2D B,FVector2D P)
    {
        return (B.X-A.X)*(P.Y-A.Y)-(P.X-A.X)*(B.Y-A.Y);
    }
}

void FCountyCouncil::Receive(FCountyFrame& Frame)
{
    bDirty=false;
    Error.Reset();
    TSharedPtr<FJsonObject> Data;
    if(!Frame.Ok || !FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(Frame.Detail),Data)||!Data.IsValid())
    {
        Error=Frame.Ok?TEXT("Unable to read this city survey."):Frame.Status;
        return;
    }
    bManage=Data->GetBoolField(TEXT("manage"));
    if(Data->GetBoolField(TEXT("changed"))||!bManage)
    {
        View=EView::Policy;
        Mask=0;Boundary.Reset();
    }
    TownId=Data->GetIntegerField(TEXT("townId"));
    Revision=Data->GetIntegerField(TEXT("revision"));
    Name=Data->GetStringField(TEXT("name"));
    Stage=Data->GetStringField(TEXT("stage"));
    Progress=Data->GetStringField(TEXT("progress"));
    Guidance=Data->GetStringField(TEXT("guidance"));
    Residents=Data->GetIntegerField(TEXT("residents"));
    Capacity=Data->GetIntegerField(TEXT("capacity"));
    Acres=Data->GetNumberField(TEXT("acres"));
    bClaimed=Data->GetBoolField(TEXT("claimed"));
    bRestricted=Data->GetBoolField(TEXT("restricted"));
    bDeferred=Data->GetBoolField(TEXT("deferred"));
    Added=Data->GetNumberField(TEXT("added"));
    SketchError=Data->GetStringField(TEXT("error"));
    Target=FVector2D(Frame.CX,Frame.CY);Width=Frame.Span;
    Parcels.Reset();
    for(const auto& Row:Data->GetArrayField(TEXT("parcels")))
    {
        const auto Fields=Row->AsObject();
        auto& Parcel=Parcels.AddDefaulted_GetRef();
        Parcel.Name=Fields->GetStringField(TEXT("name"));
        Parcel.Properties=Fields->GetIntegerField(TEXT("properties"));
        Parcel.Farms=Fields->GetIntegerField(TEXT("farms"));
        Parcel.Homes=Fields->GetIntegerField(TEXT("homes"));
        Parcel.Acres=Fields->GetNumberField(TEXT("acres"));
    }
    Geometry=MoveTemp(Frame.Shapes);
    // A triangle centroid lies inside the plot even for concave parcels.
    for(const auto& Shape:Geometry)
    {
        if(Shape.Type!=TEXT("parcel")||!Parcels.IsValidIndex(Shape.Color-1))continue;
        auto& Parcel=Parcels[Shape.Color-1];
        const FVector2D A(Shape.X,Shape.Y),B(Shape.X2,Shape.Y2),C(Shape.Width,Shape.Depth);
        const double Area=FMath::Abs(CountyCivic::Side(A,B,C));
        if(Area>Parcel.LabelArea){Parcel.LabelArea=Area;Parcel.LabelPoint=(A+B+C)/3.;}
    }
    if(bReviewNext&&bManage&&!Parcels.IsEmpty())
    {
        View=EView::Review;Mask=(1<<Parcels.Num())-1;bFocusReview=true;
        bReviewNext=false;
    }
}

int32 FCountyCouncil::ParcelAt(FVector2D Point) const
{
    for(const auto& Shape:Geometry)
    {
        if(Shape.Type!=TEXT("parcel")||!Parcels.IsValidIndex(Shape.Color-1))continue;
        const FVector2D A(Shape.X,Shape.Y),B(Shape.X2,Shape.Y2),C(Shape.Width,Shape.Depth);
        const double U=CountyCivic::Side(A,B,Point),V=CountyCivic::Side(B,C,Point),W=CountyCivic::Side(C,A,Point);
        if((U>=0 && V>=0 && W>=0)||(U<=0 && V<=0 && W<=0))return Shape.Color-1;
    }
    return INDEX_NONE;
}

void ACountyHUD::OpenCouncil(FVector2D Pin)
{
    SwitchPanel(5);
    Council.Pin=Pin;Council.bDirty=true;
    ShowUntil=0;
}

void ACountyHUD::UpdateSketch()
{
    // Ignore older answers if another corner was placed while waiting.
    ++CouncilSequence;
    Council.Added=0;Council.SketchError.Reset();
    Council.bDirty=true;
}

void ACountyHUD::CouncilPick()
{
    using namespace CountyCivic;
    auto& C=Council;
    if(C.View==EView::Policy||!C.Error.IsEmpty()){OpenCouncil(Point);return;}
    if(C.View==EView::Review)
    {
        const int32 Index=C.ParcelAt(Point);
        if(Index!=INDEX_NONE&&!C.bDirty)C.Mask^=1<<Index;
        return;
    }
    if(C.Boundary.Num()>=64 || C.Boundary.ContainsByPredicate([this](FVector2D V){return FVector2D::Distance(V,Point)<1.;}))
    {
        Message=C.Boundary.Num()>=64?TEXT("Use up to 64 corners per expansion."):TEXT("The outline closes automatically.");
        ShowUntil=Elapsed+2;
        return;
    }
    C.Boundary.Add(Point);
    UpdateSketch();
}

void ACountyHUD::CouncilMap()
{
    using namespace CountyCivic;
    const auto& C=Council;
    auto Project=[&](FVector2D P,FVector2D& Out)
    {
        return GetOwningPlayerController()->ProjectWorldLocationToScreen(GamePosition(P,2.),Out);
    };
    auto LineOnLand=[&](FVector2D A,FVector2D B,FLinearColor Tint,float Thickness)
    {
        FVector2D P,Q;
        if(Project(A,P)&&Project(B,Q))DrawLine(P.X,P.Y,Q.X,Q.Y,Tint,Thickness*Unit);
    };
    TArray<FCanvasUVTri> Fill;
    for(const auto& S:C.Geometry)
    {
        const bool Land=S.Type==TEXT("addition")&&C.View==EView::Expand&&!C.bDirty;
        if(!Land&&(S.Type!=TEXT("parcel")||C.View!=EView::Review||!C.Parcels.IsValidIndex(S.Color-1)))continue;
        FVector2D A,B,D;
        if(!Project({S.X,S.Y},A)||!Project({S.X2,S.Y2},B)||!Project({S.Width,S.Depth},D))continue;
        const bool Selected=Land||(C.Mask&(1<<(S.Color-1)))!=0;
        auto& T=Fill.AddDefaulted_GetRef();
        T.V0_Pos=A;T.V1_Pos=B;T.V2_Pos=D;
        T.V0_Color=T.V1_Color=T.V2_Color=Selected?Accent.CopyWithNewOpacity(.42f):Dark.CopyWithNewOpacity(.52f);
    }
    if(!Fill.IsEmpty())
    {
        FCanvasTriangleItem Tint(Fill,GWhiteTexture);
        Tint.BlendMode=SE_BLEND_Translucent;
        Canvas->DrawItem(Tint);
    }
    for(const auto& S:C.Geometry)
        if(S.Type==TEXT("limit"))LineOnLand({S.X,S.Y},{S.X2,S.Y2},Paper,2);
    if(C.View==EView::Review)
    {
        for(int32 I=0;I<C.Parcels.Num();++I)
        {
            FVector2D Pos;
            const auto& Parcel=C.Parcels[I];
            if(Parcel.LabelArea<=0||!Project(Parcel.LabelPoint,Pos))continue;
            Pos/=Unit;
            const bool Selected=(C.Mask&(1<<I))!=0;
            Box(Pos.X-11,Pos.Y-11,22,22,Selected?Dark:Paper);
            Box(Pos.X-10,Pos.Y-10,20,20,Selected?Accent:Dark);
            Label(FString::FromInt(I+1),Pos.X-4,Pos.Y-8,14,Selected?Dark:Paper,16,true);
        }
    }
    if(C.View!=EView::Expand || C.Boundary.IsEmpty())return;
    const auto Mark=C.SketchError.IsEmpty()?Accent:FLinearColor(1.f,.18f,.07f);
    if(C.Boundary.Num()>=3)LineOnLand(C.Boundary.Last(),C.Boundary[0],Mark,1);
    if(bMapHit&&!bOver&&C.Boundary.Num()<64)LineOnLand(C.Boundary.Last(),Point,Paper,1);
    for(int32 I=0;I<C.Boundary.Num();++I)
    {
        if(I)LineOnLand(C.Boundary[I-1],C.Boundary[I],Mark,2);
        FVector2D Pos;
        if(!Project(C.Boundary[I],Pos))continue;
        Pos/=Unit;
        Box(Pos.X-5,Pos.Y-5,10,10,Dark);
        Box(Pos.X-3,Pos.Y-3,6,6,Mark);
    }
}

void ACountyHUD::CouncilTools()
{
    using namespace CountyCivic;
    auto& C=Council;
    const bool Pending=Link.Pending==TEXT("council")||Link.Pending==TEXT("municipal")||
        Queue.ContainsByPredicate([](const FCountyOrder& O){return O.Action==TEXT("council")||O.Action==TEXT("municipal");});
    const bool Refresh=(Speed>0||!County.Network.IsEmpty())&&Elapsed>=C.Refresh&&C.Error.IsEmpty()&&!bView&&Queue.IsEmpty();
    if((C.bDirty||Refresh)&&!Pending&&Link.Ready()&&Queue.Num()<10)
    {
        Action(TEXT("council"),TEXT(""),CouncilSequence);
        C.Refresh=Elapsed+1.5;
    }
    const bool Review=C.View==EView::Review,Expand=C.View==EView::Expand;
    const bool Ready=!C.bDirty&&C.TownId>0&&C.Error.IsEmpty();
    const int32 Count=C.Parcels.Num(),All=(1<<Count)-1;
    const float X=16,Y=Layers.bOpen?90:56,L=X+12,W=316,R=L+W;
    const float H=!C.Error.IsEmpty()?166:!C.TownId?104:Review?334+Count*30:Expand?339:398;
    bOver|=Hover(X,Y,W+24,H);
    if(C.TownId&&C.Error.IsEmpty())CouncilMap();
    FrameBox(X,Y,W+24,H);
    Label(Review?TEXT("OPTIONAL LAND SURVEY"):Expand?TEXT("EXPAND CITY"):TEXT("CITY COUNCIL"),L,Y+10,13,Accent,255,true);
    if(Segment(TEXT(""),TEXT("close"),R-20,Y+3,28,27)){ChooseTray(-1);return;}
    if(!C.Error.IsEmpty())
    {
        Paragraph(C.Error,L,Y+52,W,3,14);
        if(Button(TEXT("City directory"),L,Y+114,W,32))ChooseTray(3);
        return;
    }
    if(!C.TownId){Label(TEXT("Reading city limits..."),L,Y+51,14,Quiet);return;}
    auto FocusCity=[&]()
    {
        Centre=C.Target;
        // SetView uses a horizontal field of view. Leave space for the
        // council panel and both the north and south edges of the survey.
        Span=FMath::Clamp(C.Width*FMath::Max(1.5f,ScreenW/ScreenH*1.42f),300.,County.Extent);
        Tilt=80;Heading=-90;bView=true;
    };
    // A newly generated proposal has a wider survey than the original town.
    if(C.bFocusReview){FocusCity();C.bFocusReview=false;}
    Label(C.Name,L,Y+36,20,Paper,W-42,true);
    if(Segment(TEXT(""),TEXT("target"),R-32,Y+31,32,30))FocusCity();
    Box(L,Y+64,W,1,Edge);
    auto Right=[&](const FString& Text,float Top,FLinearColor Tint)
    {
        Label(Text,R-FMath::Min(TextWidth(Text,13,true),172.f),Y+Top,13,Tint,172,true);
    };
    auto Metric=[&](float Top,const TCHAR* Caption,const FString& Text)
    {
        Label(Caption,L,Y+Top,13,Quiet);
        Right(Text,Top,Paper);
    };
    auto Acres=[](double Area){return FString::Printf(TEXT("%.1f ac"),Area);};
    auto Decide=[&](const TCHAR* Decision,int32 Mask=0)
    {
        if(!Ready||!C.bManage||!Link.Ready()||Queue.Num()>=10)return;
        ++CouncilSequence;
        Action(TEXT("municipal"),Decision,Mask);
        C.bDirty=true;
        C.bReviewNext=FCString::Strcmp(Decision,TEXT("Request"))==0;
    };
    auto Back=[&]()
    {
        C.View=EView::Policy;C.Boundary.Reset();C.bReviewNext=false;
        UpdateSketch();
    };
    Metric(73,TEXT("Current city area"),Acres(C.Acres));
    if(Expand)
    {
        Metric(97,TEXT("Land to add"),C.bDirty?FString(TEXT("Checking...")):Acres(C.Added));
        Metric(121,TEXT("New city area"),Acres(C.Acres+C.Added));
        Box(L,Y+148,W,1,Edge);
        Label(FString::Printf(TEXT("CORNERS   %d / 64"),C.Boundary.Num()),L,Y+159,12,Accent,140,true);
        Right(C.Boundary.Num()<3?TEXT("Place at least three"):TEXT("Closes automatically"),158,Quiet);
        const FString Hint=!C.SketchError.IsEmpty()?C.SketchError:
            C.Added>0?(Count?TEXT("Gold marks the added land. Applying replaces the current survey."):
                TEXT("Gold marks the land that will join the city.")):
                TEXT("Outline the new land. Overlap the white city boundary or share an edge.");
        Paragraph(Hint,L,Y+188,W,3,13);
        if(Button(TEXT("Cancel"),L,Y+247,155,32)){Back();return;}
        if(Button(TEXT("Undo corner"),L+161,Y+247,155,32)&&!C.Boundary.IsEmpty())
        {
            C.Boundary.Pop();UpdateSketch();return;
        }
        if(Ready&&C.Added>0)
        {
            if(Button(TEXT("Apply expansion"),L,Y+287,W,35,true))Decide(TEXT("ManualExpansion"));
        }
        else Label(C.bDirty?TEXT("Checking outline..."):TEXT("Complete a valid outline to apply."),L,Y+297,13,Quiet);
        return;
    }
    if(Review)
    {
        double Added=0;
        int32 Homes=0,Properties=0,Farms=0,Selected=0;
        for(int32 I=0;I<Count;++I)
        {
            if(!(C.Mask&(1<<I)))continue;
            const auto& Parcel=C.Parcels[I];
            ++Selected;Added+=Parcel.Acres;Homes+=Parcel.Homes;
            Farms+=Parcel.Farms;Properties+=Parcel.Properties;
        }
        Metric(95,TEXT("Area after approval"),Acres(C.Acres+Added));
        Metric(117,TEXT("Est. vacant street lots"),FString::FromInt(C.Capacity));
        auto Impacts=[](int32 Lots,int32 Fields)
        {
            return FString::Printf(TEXT("%d %s / %d %s"),Lots,Lots==1?TEXT("property"):TEXT("properties"),
                Fields,Fields==1?TEXT("farm"):TEXT("farms"));
        };
        Metric(139,TEXT("Properties affected"),Impacts(Properties,Farms));
        Metric(161,TEXT("Potential new homes"),FString::FromInt(Homes));
        Label(FString::Printf(TEXT("PARCELS   %d / %d"),Selected,Count),L,Y+193,12,Accent,156,true);
        if(Segment(TEXT("All"),TEXT(""),R-114,Y+186,57,27)&&Ready)C.Mask=All;
        if(Segment(TEXT("None"),TEXT(""),R-57,Y+186,57,27)&&Ready)C.Mask=0;
        for(int32 I=0;I<Count;++I)
        {
            const auto& Parcel=C.Parcels[I];
            const float Top=219+30*I;
            const bool Included=(C.Mask&(1<<I))!=0;
            const bool Hot=Hover(L,Y+Top,W,28);
            Box(L,Y+Top,W,28,Hot?Edge:Dark);
            Box(L+6,Y+Top+8,12,12,Included?Accent:Edge);
            if(!Included)Box(L+8,Y+Top+10,8,8,Dark);
            Label(FString::Printf(TEXT("%d   %s"),I+1,*Parcel.Name),L+26,Y+Top+6,13,Included?Paper:Quiet,W-114);
            Right(Acres(Parcel.Acres),Top+6,Included?Accent:Quiet);
            if(Hot)
            {
                Tip=Impacts(Parcel.Properties,Parcel.Farms)+FString::Printf(TEXT(" / %d potential homes"),Parcel.Homes);
                if(bClick&&Ready){C.Mask^=1<<I;bClick=false;}
            }
        }
        const float Top=219+30*Count;
        Metric(Top+6,TEXT("Selected land"),Acres(Added));
        if(Button(TEXT("Back"),L,Y+Top+30,101,31)){Back();return;}
        if(!C.bDeferred)
        {
            if(Button(TEXT("Defer"),L+107,Y+Top+30,101,31))Decide(TEXT("Defer"));
        }
        else Label(TEXT("Deferred"),L+125,Y+Top+38,13,Quiet);
        if(Button(TEXT("Reject"),L+214,Y+Top+30,102,31))Decide(TEXT("Reject"));
        if(C.Mask&&Ready)
        {
            if(Button(C.Mask==All?TEXT("Approve all"):TEXT("Approve selected land"),L,Y+Top+68,W,35,true))
                Decide(TEXT("Approve"),C.Mask);
        }
        else Label(C.bDirty?TEXT("Updating survey..."):TEXT("Select parcels on the map or in the list."),L,Y+Top+76,13,Quiet);
        return;
    }
    Metric(96,*C.Stage,FString::Printf(TEXT("%d residents"),C.Residents));
    Box(L,Y+122,W,1,Edge);
    Label(TEXT("CITY LIMITS"),L,Y+133,12,Accent,127,true);
    Right(!C.bClaimed?TEXT("Autonomous"):C.bRestricted?TEXT("Surveys off"):
        C.bManage?TEXT("Claimed by you"):TEXT("Claimed"),132,Paper);
    Paragraph(Count?TEXT("A manual survey is ready. City limits still expand automatically."):
        C.bClaimed?TEXT("City limits expand automatically. Manual land surveys are optional."):
        TEXT("City limits expand automatically. Claim the city to review optional land surveys."),L,Y+159,W,2,13);
    if(C.bManage&&Ready)
    {
        if(Button(C.bClaimed?TEXT("Release city"):TEXT("Claim city"),L,Y+198,155,32,!C.bClaimed))
            Decide(C.bClaimed?TEXT("Release"):TEXT("Claim"));
        if(C.bClaimed)
        {
            if(Button(C.bRestricted?TEXT("Allow surveys"):TEXT("Block surveys"),L+161,Y+198,155,32))
                Decide(C.bRestricted?TEXT("Allow"):TEXT("Restrict"));
            if(!C.bRestricted&&Button(Count?(C.bDeferred?TEXT("Resume review"):TEXT("Review parcels")):
                TEXT("Survey new land"),L,Y+236,155,32,Count>0))
            {
                if(Count){C.View=EView::Review;C.Mask=All;FocusCity();}
                else Decide(TEXT("Request"));
                return;
            }
        }
        if(Button(TEXT("Expand city"),L+161,Y+(C.bClaimed?236:198),155,32))
        {
            C.View=EView::Expand;C.bReviewNext=false;C.Boundary.Reset();
            UpdateSketch();FocusCity();return;
        }
    }
    else if(C.bDirty)Label(TEXT("Updating policy..."),L,Y+205,13,Quiet);
    Box(L,Y+277,W,1,Edge);
    Label(C.Progress,L,Y+286,13,Accent,W,true);
    Paragraph(C.Guidance,L,Y+308,W,2,13);
    if(Hover(L,Y+283,W,58))Tip=C.Guidance;
    if(Button(TEXT("Growth target"),L,Y+353,155,32))
    {
        const auto TownPoint=C.Pin;
        OpenDirectory(TEXT("town"));
        Directory.Pin=TownPoint;
        Directory.bGovernment=false;
    }
    if(Button(TEXT("City directory"),L+161,Y+353,155,32))ChooseTray(3);
}
