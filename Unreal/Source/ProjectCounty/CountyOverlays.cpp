#include "CountyOverlays.h"
#include "CountyGame.h"

namespace CountyOverlayUI
{
    struct FGroup
    {
        const TCHAR* Name;
        const TCHAR* Title;
        const TCHAR* Glyph;
    };
    constexpr FGroup Groups[]={
        {TEXT("Roads"),TEXT("ROAD OVERLAYS"),TEXT("roads")},
        {TEXT("Farms"),TEXT("FARM OVERLAYS"),TEXT("farms")},
        {TEXT("Boundaries"),TEXT("BOUNDARIES"),TEXT("boundaries")},
        {TEXT("City phases"),TEXT("CITY PHASES"),TEXT("cities")},
        {TEXT("Terrain"),TEXT("TERRAIN OVERLAYS"),TEXT("terrain")},
        {TEXT("Planning"),TEXT("BLOCK PLANNING"),TEXT("layers")},
        {TEXT("Water"),TEXT("WATER OVERLAYS"),TEXT("water")},
        {TEXT("City growth"),TEXT("CITY GROWTH"),TEXT("layers")}
    };
    struct FKey
    {
        int32 RGB;
        const TCHAR* Name;
    };
    struct FLayer
    {
        int32 Group;
        const TCHAR* Id;
        const TCHAR* Name;
        const TCHAR* Hint;
        FKey Key[6]={};
    };
    // Swatches mirror the sRGB inks emitted by the simulation bridge.
    constexpr FLayer Items[]={
        {0,TEXT("roadnet"),TEXT("Road network"),TEXT("Select a road for its class, length and grade."),
            {{0xff8b73,TEXT("Highway")},{0xffe292,TEXT("County road")},{0xffb268,TEXT("Arterial")},
             {0xa1c7ff,TEXT("Collector")},{0xddb090,TEXT("Gravel / lane")},{0xf1f5fc,TEXT("Local street")}}},
        {0,TEXT("structures"),TEXT("Bridges and tunnels"),TEXT("Select a route to inspect its structure."),
            {{0x65deff,TEXT("Bridge")},{0xff9266,TEXT("Tunnel")}}},
        {0,TEXT("streets"),TEXT("City street plans"),TEXT("Zoom to 25 km or closer to see proposed routes."),
            {{0x66e5ac,TEXT("Next candidate")},{0x336e93,TEXT("Reserved width")},{0xf5735d,TEXT("Arterial")},
             {0xe9a94e,TEXT("Collector")},{0xd6d6ab,TEXT("Local street")}}},
        {1,TEXT("parcels"),TEXT("Farm parcels"),TEXT("Colors group one farm's parcels. Zoom to 45 km or closer.")},
        {2,TEXT("counties"),TEXT("County lines"),TEXT("Pick a county to inspect its seat and population."),{{0xfccc7a,TEXT("County border")}}},
        {2,TEXT("states"),TEXT("States"),TEXT("State lines follow county borders on generated maps."),{{0xa3e2ff,TEXT("State border")}}},
        {2,TEXT("cities"),TEXT("Settlements"),TEXT("Select a settlement to see its founding county."),{{0x8cfadb,TEXT("Town limits")}}},
        {2,TEXT("ownership"),TEXT("Land ownership"),TEXT("Zoom in for titles. Bright colors show owners, gray shows unclaimed land.")},
        {3,TEXT("phases"),TEXT("City phases"),TEXT("Target lot sizes change from the center to the fringe."),
            {{0xdd304f,TEXT("Center   0.2-1 ac")},{0xe9a02f,TEXT("Suburban   1-2 ac")},
             {0xa1e571,TEXT("Edge   4-6 ac")},{0x25ce68,TEXT("Fringe   8-12 ac")}}},
        {4,TEXT("contours"),TEXT("Contour lines"),TEXT(""),{{0x515f44,TEXT("Elevation")},{0x354036,TEXT("Every fifth line")}}},
        {4,TEXT("fertility"),TEXT("Fertility"),TEXT("Select a site for a soil score out of 100."),
            {{0xbb6131,TEXT("Low fertility")},{0x189343,TEXT("High fertility")}}},
        {4,TEXT("survey"),TEXT("Land survey  \u00b7  L"),TEXT("Select a site to read elevation, slope, soil and drainage.")},
        {5,TEXT("blocks"),TEXT("Block identification"),TEXT("Pastel fills identify closed road blocks."),
            {{0x54ff9c,TEXT("Junction")},{0xffd44f,TEXT("Near miss")}}},
        {5,TEXT("properties"),TEXT("Planned properties"),TEXT("Zoom to 12 km or closer to see lot fills."),
            {{0xd0d0d0,TEXT("Planned lot")},{0x949494,TEXT("Existing lot")}}},
        {5,TEXT("utilization"),TEXT("Land utilization"),TEXT("Zoom to 12 km or closer for property details."),
            {{0x54ff9c,TEXT("In use")},{0x59bdff,TEXT("Planned")},{0xffd44f,TEXT("Unallocated")},
             {0xff852b,TEXT("Limited frontage")},{0xff4a4a,TEXT("Invalid / no access")}}},
        {5,TEXT("access"),TEXT("Property access"),TEXT("Shows driveway connections to public roads."),
            {{0x54ff9c,TEXT("Existing")},{0x59bdff,TEXT("Planned")},{0xff4a4a,TEXT("Missing or blocked")}}},
        {5,TEXT("validation"),TEXT("Geometry validation"),TEXT("Highlights property conflicts within 12 km."),
            {{0xff4a4a,TEXT("Overlap / invalid")},{0xffd44f,TEXT("Isolated remnant")}}},
        {5,TEXT("compliance"),TEXT("Phase compliance"),TEXT("Compares plot acreage with local targets."),
            {{0x54ff9c,TEXT("Within target")},{0x59bdff,TEXT("Oversized")},{0xff4a4a,TEXT("Undersized")},{0xadc9cc,TEXT("Outside city")}}},
        {5,TEXT("history"),TEXT("Replanning history"),TEXT("Recent changes cover the last game minute."),
            {{0x59bdff,TEXT("First plan")},{0xffd44f,TEXT("Recent revision")},{0x87e6c4,TEXT("Older revision")}}},
        {6,TEXT("depth"),TEXT("Water depth"),TEXT("Pick the water surface to measure its depth."),
            {{0x65a59b,TEXT("0-1 m")},{0x40848c,TEXT("1-3 m")},{0x316e82,TEXT("3-15 m")},{0x26546a,TEXT("Over 15 m")}}},
        {6,TEXT("shoreline"),TEXT("Shorelines"),TEXT("Water edges reflect current river levels and flooding."),
            {{0xffdb68,TEXT("Dry bank")}}},
        {7,TEXT("arterials"),TEXT("Arterial master plan"),TEXT("Dashed routes are unbuilt."),
            {{0xff755f,TEXT("Arterial")},{0x63e1ee,TEXT("Collector")}}},
        {7,TEXT("neighborhoods"),TEXT("Neighborhoods"),TEXT("Colors repeat every six districts."),
            {{0x4bd4d4,TEXT("N1")},{0xfdbe5e,TEXT("N2")},{0xaa9dff,TEXT("N3")},
             {0x8ed76d,TEXT("N4")},{0xf897b6,TEXT("N5")},{0x69affb,TEXT("N6")}}},
        {7,TEXT("subdivisions"),TEXT("Subdivisions"),TEXT("Zoom to 3.2 km to see occupied lots."),
            {{0xb9a1ff,TEXT("Planned")},{0x4daeff,TEXT("Approved")},{0xffc34b,TEXT("Building")},
             {0x5aee9d,TEXT("Vacant")},{0x3bbcbc,TEXT("Occupied")},{0xff7676,TEXT("Unavailable")}}},
        {7,TEXT("localplans"),TEXT("Neighborhood street plans"),TEXT("Solid streets are complete. Zoom to 25 km or closer."),
            {{0xffd44f,TEXT("Future street")},{0x63e1ee,TEXT("Collector")},{0xb9a1ff,TEXT("Planned")},
             {0x4daeff,TEXT("Approved")},{0xffc34b,TEXT("Building")},{0x5aee9d,TEXT("Open")}}},
        {7,TEXT("pressure"),TEXT("Development pressure"),TEXT("Additional homes needed in each district."),
            {{0x68a8d4,TEXT("Covered")},{0x6bd7ac,TEXT("1-3 homes")},{0xffc95e,TEXT("4-8 homes")},{0xff6c53,TEXT("9 or more")}}},
        {7,TEXT("widening"),TEXT("Traffic and widening"),TEXT("Point to a road to compare daily trips and capacity."),
            {{0x336e93,TEXT("Within capacity")},{0xffc34b,TEXT("Under review")},{0xf4eee0,TEXT("Added width")}}}
    };

    FLinearColor Swatch(int32 RGB)
    {
        return FLinearColor::FromSRGBColor(FColor((RGB>>16)&255,(RGB>>8)&255,RGB&255));
    }
}

void FCountyOverlays::Decode(const FString& Encoded)
{
    Reset();
    TArray<FString> Ids;
    Encoded.ParseIntoArray(Ids,TEXT(","),true);
    for(const FString& Id:Ids)
        for(const auto& Item:CountyOverlayUI::Items)
            if(Id==Item.Id && Id!=TEXT("survey")){Active.AddUnique(Id);break;}
}

void ACountyHUD::OverlayTools()
{
    using namespace CountyOverlayUI;
    static const auto Surface=Swatch(0x1c1f24),Well=Swatch(0x262a31),Line=Swatch(0x444950);
    static const auto Accent=Swatch(0xffbe40),Muted=Swatch(0xb9c2cc),TextColor=FLinearColor::White;
    constexpr int32 GroupsCount=UE_ARRAY_COUNT(Groups);
    constexpr float Top=48.f,Height=36.f;
    const float Width=Layers.Category==2?346.f:(Layers.Category==5||Layers.Category==7)?312.f:Layers.Category==3?286.f:244.f;
    const float Right=ScreenW-16.f;
    const bool Survey=bInspector && (SurveyPage==1 || SurveyPage==2);
    const float Step=FMath::Min(121.f,(ScreenW-24.f)/GroupsCount);
    const float Left=Right-Step*GroupsCount;
    auto Hit=[this](float X,float Y,float W,float H)
    {
        if(!Hover(X,Y,W,H))return false;
        bOver=true;
        if(!bClick)return false;
        bClick=false;
        return true;
    };
    auto Frame=[&](float X,float Y,float W,float H)
    {
        Box(X,Y,W,H,Line);
        Box(X+1,Y+1,W-2,H-2,Surface);
        bOver|=Hover(X,Y,W,H);
    };
    Frame(Left,Top,Right-Left,Height);
    for(int32 I=0;I<GroupsCount;I++)
    {
        const float X=Left+Step*I;
        bool bEnabled=I==4 && Survey;
        for(const auto& Item:Items)
            if(Item.Group==I&&Layers.Active.Contains(Item.Id)){bEnabled=true;break;}
        if(Hit(X,Top,Step,Height))Layers.Category=Layers.Category==I?-1:I;
        const bool bSelected=Layers.Category==I;
        const auto Tint=bSelected?Surface:TextColor;
        if(I)Box(X,Top+1,1,Height-2,Line);
        if(bSelected||Hover(X,Top,Step,Height))Box(X+1,Top+1,Step-1,Height-2,bSelected?Accent:Well);
        Icon(Groups[I].Glyph,X+8,Top+10,16,bSelected?Surface:Muted);
        Label(Groups[I].Name,X+30,Top+10,13,Tint,Step-39,true);
        if(bEnabled)Box(X+Step-10,Top+16,5,5,bSelected?Surface:Accent);
    }
    if(Layers.Category<0||Layers.Category>=GroupsCount)return;
    // Cap the tray above the folded map even at 1160 x 680 logical pixels.
    const float X=Right-Width,Y=Top+Height+6;
    int32 Rows=0,Enabled=0,Last=-1;
    const FLayer* Legend=nullptr;
    for(const auto& Item:Items)
    {
        if(Item.Group!=Layers.Category)continue;
        Rows++;
        const int32 Index=Layers.Active.IndexOfByKey(Item.Id);
        if(Index==INDEX_NONE)continue;
        Enabled++;
        if(Index>Last){Last=Index;Legend=&Item;}
    }
    int32 Entries=0;
    if(Legend)for(const auto& Key:Legend->Key)if(Key.Name)Entries++;
    const bool Growth=Layers.Category==7;
    const bool Follow=Legend && (Layers.Category==3||Growth) && Layers.bLegend && bMapHit && !bOver && !bTest && Panel!=5;
    if(Follow && Elapsed>=NextPhaseRead && Queue.IsEmpty() && !Link.IsBusy() && !bView &&
        (PhaseReading.IsEmpty() || PhaseReadingKind!=Legend->Id || FVector2D::Distance(Point,PhasePoint)>1 || Elapsed>=NextPhaseRead+1.))
    {
        PhasePoint=Point;NextPhaseRead=Elapsed+.15;Action(TEXT("phasehover"),Legend->Id);
    }
    const bool ReadPointer=Follow && PhaseReadingKind==Legend->Id && !PhaseReading.IsEmpty();
    const bool bReading=ReadPointer || (Legend && SurveyPin.IsSet() && Last==Layers.Count()-1 && Overlay.IsEmpty() && !County.Detail.IsEmpty());
    const float ReadingHeight=Growth?116.f:53.f;
    const float LegendHeight=!Legend?36.f:!Layers.bLegend?32.f:
        66.f+19.f*((Entries+1)/2)+(bReading?ReadingHeight:0.f);
    const float Available=ScreenH-MiniWidth()-36-Y-67-LegendHeight;
    const float Row=FMath::Clamp(Available/FMath::Max(1,Rows),24.f,30.f);
    const float Total=33.f+Rows*Row+LegendHeight+34.f;
    Frame(X,Y,Width,Total);
    Box(X+1,Y+1,Width-2,31,Well);
    Label(Groups[Layers.Category].Title,X+13,Y+9,13,Accent,Width-46,true);
    if(Hover(Right-32,Y+2,28,28))Box(Right-32,Y+2,28,28,Line);
    Icon(TEXT("close"),Right-25,Y+9,14,TextColor);
    if(Hit(Right-32,Y+2,28,28)){Layers.Category=-1;return;}
    float Cursor=Y+33;
    for(const auto& Item:Items)
    {
        if(Item.Group!=Layers.Category)continue;
        const bool IsSurvey=FCString::Strcmp(Item.Id,TEXT("survey"))==0;
        const bool bActive=IsSurvey?Survey:Layers.Active.Contains(Item.Id);
        if(Hover(X,Cursor,Width,Row))Box(X+1,Cursor,Width-2,Row,Well);
        Box(X+1,Cursor,Width-2,1,Line);
        if(Item.Key[0].Name)Box(X+13,Cursor+12,14,4,Swatch(Item.Key[0].RGB));
        Label(Item.Name,X+35,Cursor+(Row-15)*.5f,13,TextColor,Width-68);
        Box(Right-28,Cursor+7,14,14,bActive?Accent:Muted);
        if(bActive)Icon(TEXT("check"),Right-27,Cursor+8,12,Surface);
        else Box(Right-27,Cursor+8,12,12,Surface);
        if(Hit(X,Cursor,Width,Row))
        {
            if(IsSurvey)
            {
                ChooseTray(-1);
                if(!Survey){bInspector=true;SurveyPage=1;Overlay=TEXT("agriculture");}
            }
            else if(bActive)Layers.Active.Remove(FString(Item.Id));
            else Layers.Active.Add(FString(Item.Id));
            Layers.bChanged=bView=true;
            return;
        }
        Cursor+=Row;
    }
    Box(X+1,Cursor,Width-2,1,Line);
    if(!Legend)
        Label(TEXT("Choose layers to inspect the map."),X+13,Cursor+10,12,Muted,Width-26);
    else
    {
        Icon(Layers.bLegend?TEXT("arrowUp"):TEXT("arrowDown"),X+13,Cursor+9,14,Accent);
        Label(Legend->Name,X+34,Cursor+8,13,Accent,Width-112);
        if(Hit(X,Cursor,Width-70,31)){Layers.bLegend=!Layers.bLegend;return;}
        if(Enabled>1&&Button(TEXT("Next"),Right-65,Cursor+4,54,23))
        {
            bool bPast=false;
            const FLayer* Next=nullptr;
            for(const auto& Item:Items)
            {
                if(Item.Group!=Layers.Category||!Layers.Active.Contains(Item.Id))continue;
                if(!Next||bPast)Next=&Item;
                if(bPast)break;
                if(&Item==Legend)bPast=true;
            }
            if(Next)
            {
                Layers.Active.Remove(FString(Next->Id));
                Layers.Active.Add(FString(Next->Id));
                Layers.bChanged=bView=true;
            }
            return;
        }
        Cursor+=32;
        if(Layers.bLegend)
        {
            for(int32 I=0;I<Entries;I++)
            {
                const float KX=X+14+(I%2)*(Width-22)*.5f,KY=Cursor+(I/2)*19;
                Box(KX,KY+3,10,10,Swatch(Legend->Key[I].RGB));
                Label(Legend->Key[I].Name,KX+17,KY+1,12,TextColor,(Width-22)*.5f-18);
            }
            Cursor+=19*((Entries+1)/2);
            FString Hint=Legend->Hint;
            if(Hint.IsEmpty())Hint=FString::Printf(TEXT("Interval   %d m     /     Dark line every %d m"),
                Span>23000?200:Span>5000?50:10,Span>23000?1000:Span>5000?250:50);
            Paragraph(Hint,X+13,Cursor+2,Width-26,2,12);
            if(bReading)
            {
                Box(X+1,Cursor+35,Width-2,ReadingHeight-2,Well);
                const auto& Reading=ReadPointer?PhaseReading:County.Detail;
                if(Growth&&Reading.Contains(TEXT("\n")))
                {
                    TArray<FString> Lines;
                    Reading.ParseIntoArrayLines(Lines,true);
                    float YLine=Cursor+38;
                    for(int32 I=0;I<Lines.Num()&&YLine<Cursor+137;++I)
                    {
                        if(TextWidth(Lines[I],12)>Width-26&&YLine<Cursor+121)
                        {
                            Paragraph(Lines[I],X+13,YLine,Width-26,2,12);
                            YLine+=32;
                        }
                        else
                        {
                            Label(Lines[I],X+13,YLine,12,I?TextColor:Accent,Width-26);
                            YLine+=16;
                        }
                    }
                }
                else Paragraph(Reading,X+13,Cursor+37,Width-26,Growth?7:3,12);
            }
        }
    }
    const float Footer=Y+Total-34;
    Box(X+1,Footer,Width-2,1,Line);
    if(Hover(X,Footer+1,Width,32))Box(X+1,Footer+1,Width-2,32,Well);
    const FString Clear=TEXT("Clear all overlays");
    Label(Clear,X+(Width-TextWidth(Clear,12,true))*.5f,Footer+9,12,Layers.Count()||Survey?Accent:Muted,Width-4,true);
    if(Hit(X,Footer+1,Width,32))
    {
        if(Survey)ChooseTray(-1);
        Layers.Active.Reset();Overlay.Reset();SurveyPage=0;Layers.bChanged=bView=true;
    }

}
