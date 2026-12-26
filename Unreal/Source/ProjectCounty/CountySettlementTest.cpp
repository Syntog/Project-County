#include "CountyGame.h"
#include "Dom/JsonObject.h"
#include "Engine/GameViewportClient.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"

void ACountyHUD::TestSettlements()
{
    const FString Dir=FPaths::ProjectSavedDir()/TEXT("CountyTests");
    auto Fail=[this](const TCHAR* Why){TestPhase=-1;Message=Why;};
    auto Shot=[&](const TCHAR* Name)
    {
        FScreenshotRequest::RequestScreenshot(Dir/Name,false,false);
        TestWait=Elapsed+.64;
    };
    auto Look=[&](const TCHAR* Name,double Distance,double Pitch)
    {
        for(const auto& S:County.Shapes)
        {
            if(S.Type!=Name)continue;
            Centre=FVector2D(S.X,S.Y);Heading=60.-S.Yaw;Span=Distance;Tilt=Pitch;
            bHidden=true;Action(TEXT("view"));TestWait=Elapsed+.87;return;
        }
        TestPhase=-1;Message=FString(TEXT("Missing site "))+Name;
    };
    auto Wide=[&](){Centre=Origin;Span=1650;Action(TEXT("view"));};
    switch(TestPhase++)
    {
    case 0:
        LightPreset=0;Landscape.SetSun(0);
        SignalClick=FVector2D(94,72);TestWait=Elapsed+.55;break;
    case 1:
        if(!bMarket || !Market.IsValid() || Market->GetArrayField(TEXT("rows")).Num()!=2 ||
            Market->GetNumberField(TEXT("local"))<=0){Fail(TEXT("Market data or navigation missing"));break;}
        Shot(TEXT("LocalMarkets.png"));break;
    case 2:
        SignalClick=FVector2D((ScreenW-1080)*.5+100,(ScreenH-614)*.5+570);TestWait=Elapsed+1.;break;
    case 3:
        if(bMarket||Span!=190 || Landscape.PropCount()<1){Fail(TEXT("Neighborhood visit or residential props missing"));break;}
        FFileHelper::SaveStringToFile(FString::Printf(TEXT("%d neighborhood props, ISM %d"),Landscape.PropCount(),int(Landscape.InstancedProps())),
            *(Dir/TEXT("districts.txt")));
        bHidden=true;TestWait=Elapsed+.4;break;
    case 4:Shot(TEXT("Neighborhood.png"));break;
    case 5:Wide();break;
    case 6:Look(TEXT("grocery"),135,29);break;
    case 7:Shot(TEXT("Grocery.png"));break;
    case 8:Wide();break;
    case 9:Look(TEXT("factory"),166,34);break;
    case 10:Shot(TEXT("Processor.png"));break;
    case 11:Wide();break;
    case 12:
        First=Origin+FVector2D(-120,-500);Point=Origin+FVector2D(500,-500);
        bFirst=true;Action(TEXT("road"),TEXT("4"));bFirst=false;break;
    case 13:Point=Origin+FVector2D(200,-405);Action(TEXT("farm"));break;
    case 14:
        if(County.Farms!=1){Fail(TEXT("Expected one working farm"));break;}
        Look(TEXT("farm"),430,52);break;
    case 15:
        if(!County.Shapes.ContainsByPredicate([](const FCountyShape& S){return S.Type==TEXT("ag-drive");}))
        {Fail(TEXT("Missing farm access"));break;}
        Shot(TEXT("Fields.png"));break;
    case 16:Look(TEXT("farm"),112,31);break;
    case 17:Shot(TEXT("Farmstead.png"));break;
    case 18:Wide();break;
    case 19:
        First=Origin+FVector2D(-480,518);Point=Origin+FVector2D(-90,518);
        bFirst=true;Action(TEXT("road"),TEXT("5"));bFirst=false;break;
    case 20:Point=Origin+FVector2D(-280,553);Action(TEXT("plaza"));break;
    case 21:Look(TEXT("plaza"),250,35);break;
    case 22:Shot(TEXT("Campus.png"));break;
    case 23:
        Wide();Action(TEXT("save"),TEXT(""),0,TEXT("Settlement test"));break;
    case 24:Action(TEXT("load"),TEXT(""),0,TEXT("Settlement test"));break;
    case 25:bHidden=false;bMarket=true;Action(TEXT("market"));break;
    case 26:
        if(County.Farms!=1 || !Market.IsValid() || Market->GetArrayField(TEXT("rows")).Num()!=3 ||
            Market->GetNumberField(TEXT("markets"))!=2 || Market->GetArrayField(TEXT("places")).Num()<2)
        {
            Message=FString::Printf(TEXT("Reloaded %d farms, %d businesses, %d markets, %d destinations"),County.Farms,
                Market.IsValid()?Market->GetArrayField(TEXT("rows")).Num():-1,
                Market.IsValid()?Market->GetIntegerField(TEXT("markets")):-1,
                Market.IsValid()?Market->GetArrayField(TEXT("places")).Num():-1);
            TestPhase=-1;break;
        }
        Shot(TEXT("TradeAreas.png"));break;
    case 27:
        bMarket=false;
        Look(TEXT("house"),950,64);break;
    case 28:
        bHidden=false;OpenCouncil(Centre);Action(TEXT("council"),TEXT(""),CouncilSequence);
        TestWait=Elapsed+.7;break;
    case 29:
        if(Council.TownId<=0 || !Council.bManage || Council.Geometry.IsEmpty() || Council.bDirty)
        {Fail(TEXT("City council missing a manageable boundary"));break;}
        SignalClick=FVector2D(328,101);TestWait=Elapsed+.3;break;
    case 30:
        if(!bView){Fail(TEXT("Council focus control did not open a boundary view"));break;}
        bView=false;Action(TEXT("view"));TestWait=Elapsed+.86;break;
    case 31:
        Shot(TEXT("Council.png"));break;
    case 32:
        SignalClick=FVector2D(93,265);TestWait=Elapsed+.63;break;
    case 33:
        if(Council.bDirty){--TestPhase;TestWait=Elapsed+.17;break;}
        if(!Council.bClaimed){Fail(TEXT("City claim was rejected"));break;}
        SignalClick=FVector2D(94,308);TestWait=Elapsed+.67;break;
    case 34:
        if(Council.bDirty){--TestPhase;TestWait=Elapsed+.17;break;}
        if(Council.View!=FCountyCouncil::EView::Review || Council.Parcels.IsEmpty())
        {Fail(TEXT("No selectable city expansion parcels"));break;}
        bView=false;Action(TEXT("view"));TestWait=Elapsed+.88;break;
    case 35:SignalClick=FVector2D(84,288);TestWait=Elapsed+.45;break;
    case 36:
        if((Council.Mask&1)||!Council.Mask){Fail(TEXT("Could not exclude first parcel"));break;}
        Mouse=FVector2D(5,118);Shot(TEXT("Annexation.png"));break;
    case 37:
        TestGround=Council.Acres;
        for(int32 I=1;I<Council.Parcels.Num();++I)TestGround+=Council.Parcels[I].Acres;
        SignalClick=FVector2D(130,357+30*Council.Parcels.Num());TestWait=Elapsed+.75;break;
    case 38:
        if(Council.bDirty){--TestPhase;TestWait=Elapsed+.17;break;}
        if(FMath::Abs(Council.Acres-TestGround)>.05){Fail(TEXT("Selected annexation acreage disagrees with approved boundary"));break;}
        ChooseTray(-1);
        FFileHelper::SaveStringToFile(FString::Printf(TEXT("PASS roads=%d farms=%d shapes=%d"),County.Roads,County.Farms,County.Shapes.Num()),
            *(Dir/TEXT("settlements.txt")));
        FPlatformMisc::RequestExit(false);break;
    }
}
