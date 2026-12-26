#include "Dom/JsonObject.h"
#include "Serialization/JsonSerializer.h"

void ACountyHUD::ReadMarket(const FCountyFrame& Incoming)
{
    Market.Reset();
    if(!Incoming.Ok || !FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(Incoming.Detail),Market))
    {
        bMarket=false;bFail=true;Message=TEXT("Local market report unavailable.");ShowUntil=Elapsed+4;
    }
}

void ACountyHUD::DrawMarket()
{
    const float W=1080,H=614,L=(ScreenW-W)*.5f,T=(ScreenH-H)*.5f;
    Box(0,0,ScreenW,ScreenH,FLinearColor(0,0,0,.40f));
    FrameBox(L,T,W,H);
    Box(L,T,5,76,Gold);
    Label(TEXT("Local markets"),L+24,T+13,25,Paper,420,true);
    Label(TEXT("Monthly activity   /   Connected road networks"),L+25,T+46,14,Quiet);
    if(Segment(TEXT("Close"),TEXT(""),L+W-110,T+20,86,34)){bMarket=false;return;}
    if(!Market.IsValid()){Label(TEXT("Reading employer accounts..."),L+25,T+105,16,Quiet);return;}
    if(!bTest && Elapsed>=NextMarket && !Link.IsBusy() && Queue.IsEmpty())
    {
        NextMarket=Elapsed+2.;
        Action(TEXT("market"));
    }
    const auto& Rows=Market->GetArrayField(TEXT("rows"));
    const auto& Places=Market->GetArrayField(TEXT("places"));
    auto Num=[](double N){return FText::AsNumber(FMath::RoundToInt64(N)).ToString();};
    auto Cash=[&](double N){return (N<0?FString(TEXT("-$")):FString(TEXT("$")))+Num(FMath::Abs(N));};
    auto Metric=[&](int I,const TCHAR* Caption,FString Value)
    {
        float X=L+23+I*174;
        Box(X,T+81,165,70,Control);
        Label(Caption,X+12,T+91,13,Quiet);
        Label(Value,X+12,T+114,19,I==0?Gold:Paper,145,true);
    };
    Metric(0,TEXT("Retail sales"),Cash(Market->GetNumberField(TEXT("retail"))));
    Metric(1,TEXT("Payroll"),Cash(Market->GetNumberField(TEXT("payroll"))));
    Metric(2,TEXT("Net profit"),Cash(Market->GetNumberField(TEXT("profit"))));
    Metric(3,TEXT("Local units"),Num(Market->GetNumberField(TEXT("local"))));
    Metric(4,TEXT("Imports"),Num(Market->GetNumberField(TEXT("imports"))));
    Metric(5,TEXT("Exports"),Num(Market->GetNumberField(TEXT("exports"))));
    auto Visit=[&](const TSharedPtr<FJsonObject>& Place)
    {
        Centre=FVector2D(Place->GetNumberField(TEXT("x")),Place->GetNumberField(TEXT("y")));
        Span=Place->GetNumberField(TEXT("span"));
        Tilt=32;Heading=67.-Place->GetNumberField(TEXT("yaw"));
        bMarket=false;bView=true;bFirst=false;
        Point=Centre;Action(TEXT("view"));
    };
    constexpr int32 N=5;
    const int32 Pages=FMath::Max(1,(Rows.Num()+N-1)/N);
    MarketPage=FMath::Clamp(MarketPage,0,Pages-1);
    const float Columns[]={24,240,315,426,535,644,750,840};
    const TCHAR* Fields[]={TEXT("Business"),TEXT("Jobs"),TEXT("Sales"),TEXT("Wages"),TEXT("Costs"),TEXT("Profit"),TEXT("Local"),TEXT("Trade")};
    for(int I=0;I<8;++I)Label(Fields[I],L+Columns[I],T+169,14,Gold);
    for(int I=0;I<N && Rows.IsValidIndex(N*MarketPage+I);++I)
    {
        const auto& Row=Rows[N*MarketPage+I]->AsObject();
        auto Value=[&](const TCHAR* Key){return Row->GetNumberField(Key);};
        const float Y=T+193+I*58;
        Box(L+20,Y,W-40,1,Line);
        Label(Row->GetStringField(TEXT("name")),L+24,Y+7,16,Paper,205,true);
        const int Network=Row->GetIntegerField(TEXT("network"));
        Label(Network?FString::Printf(TEXT("Area %d   /   %s households"),Network,*Num(Value(TEXT("customers")))):FString(TEXT("Disconnected")),
            L+24,Y+31,12,Quiet,210);
        Label(Num(Value(TEXT("jobs"))),L+Columns[1],Y+17,15,Paper);
        const TCHAR* Keys[]={TEXT("sales"),TEXT("payroll"),TEXT("cost"),TEXT("profit")};
        for(int J=0;J<4;++J)
        {
            double Amount=Value(Keys[J]);
            Label(Cash(Amount),L+Columns[J+2],Y+17,15,Amount<0?Alert:Paper,102);
        }
        Label(Num(Value(TEXT("local"))),L+Columns[6],Y+17,15,Paper,86);
        Label(Num(Value(TEXT("trade"))),L+Columns[7],Y+7,15,Paper,104);
        Label(Row->GetBoolField(TEXT("store"))?TEXT("imported"):TEXT("exported"),L+Columns[7],Y+30,12,Quiet);
        if(Segment(TEXT("Visit"),TEXT("target"),L+W-115,Y+11,90,34)){Visit(Row);return;}
    }
    if(Rows.IsEmpty())
    {
        Label(TEXT("No businesses yet"),L+24,T+232,20,Paper,490,true);
        Label(TEXT("Place a processor and a grocery along connected local roads to start a market."),L+24,T+268,15,Quiet);
    }
    Box(L+20,T+484,W-40,1,Line);
    Label(TEXT("Costs include inputs and overhead. Local units count the transfer once, at the grocery."),L+24,T+501,14,Quiet);
    Label(TEXT("Retail sales exclude wholesale and export revenue. Household counts are shared within each area."),L+24,T+522,14,Quiet);
    for(int I=0;I<Places.Num();++I)
    {
        const auto& P=Places[I]->AsObject();
        if(Segment(P->GetStringField(TEXT("name")),TEXT("target"),L+24+I*170,T+558,164,35)){Visit(P);return;}
    }
    if(Pages>1)
    {
        if(Segment(TEXT("Previous"),TEXT(""),L+760,T+558,103,35))MarketPage=FMath::Max(0,MarketPage-1);
        Label(FString::Printf(TEXT("%d / %d"),MarketPage+1,Pages),L+878,T+566,14,Quiet);
        if(Segment(TEXT("Next"),TEXT(""),L+958,T+558,98,35))MarketPage=FMath::Min(Pages-1,MarketPage+1);
    }
}
