#include "CountyGame.h"

namespace
{
    struct FCountySurveyLayer
    {
        const TCHAR* Label;
        const TCHAR* Id;
    };
    const FCountySurveyLayer SurveyLand[]={
        {TEXT("Natural"),TEXT("")},{TEXT("Fertility"),TEXT("fertility")},
        {TEXT("Elevation"),TEXT("elevation")},{TEXT("Slope"),TEXT("slope")},
        {TEXT("Water"),TEXT("water")},{TEXT("Forest"),TEXT("forest")}
    };
    const FCountySurveyLayer SurveyDiagnostics[]={
        {TEXT("Road classes"),TEXT("roadnet")},{TEXT("Structures"),TEXT("structures")},
        {TEXT("Farm parcels"),TEXT("parcels")},{TEXT("City phases"),TEXT("phases")},
        {TEXT("Water depth"),TEXT("depth")},{TEXT("Shorelines"),TEXT("shoreline")}
    };
    const FCountySurveyLayer SurveyUses[]={
        {TEXT("Agriculture"),TEXT("agriculture")},{TEXT("Housing"),TEXT("housing")},
        {TEXT("Commerce"),TEXT("commerce")},{TEXT("Industry"),TEXT("industry")},
        {TEXT("Settlement"),TEXT("settlement")},{TEXT("Transport"),TEXT("transportation")}
    };
    const FCountySurveyLayer SurveyGovernment[]={
        {TEXT("Authority"),TEXT("government")},{TEXT("Town limits"),TEXT("city")},
        {TEXT("County"),TEXT("county")},{TEXT("Rural areas"),TEXT("rural")},
        {TEXT("State"),TEXT("state")},{TEXT("Nation"),TEXT("nation")}
    };
    const FCountySurveyLayer SurveyGrowth[]={
        {TEXT("Pressure"),TEXT("pressure")},{TEXT("Districts"),TEXT("neighborhoods")},
        {TEXT("Subdivisions"),TEXT("subdivisions")},{TEXT("Street plans"),TEXT("streets")},
        {TEXT("Arterials"),TEXT("arterials")},{TEXT("Widening"),TEXT("widening")}
    };
}

void ACountyHUD::SurveyTools()
{
    static const FLinearColor Accent(.91f,.56f,.16f,1);
    static const FLinearColor Muted(.62f,.72f,.73f,1);
    static const TCHAR* Pages[]={TEXT("Land"),TEXT("Use"),TEXT("Gov"),TEXT("Growth")};
    static const TCHAR* DefaultLayers[]={TEXT(""),TEXT("housing"),TEXT("government"),TEXT("pressure")};
    static const TCHAR* Titles[]={TEXT("TERRAIN"),TEXT("LAND SUITABILITY"),TEXT("GOVERNMENT"),TEXT("CITY GROWTH"),TEXT("MAP DIAGNOSTICS")};
    auto Activate=[this](const FString& Id)
    {
        Select(TEXT("inspect"));
        Overlay=Id;
        bView=true;
    };
    float X=26;
    for(int32 I=0;I<4;I++)
    {
        const float Width=I==3?71.f:54.f;
        if(Button(Pages[I],X,131,Width,29,SurveyPage==I || (I==0 && SurveyPage==4)))
        {
            SurveyPage=I;
            Activate(DefaultLayers[I]);
        }
        X+=Width+4;
    }
    Label(Titles[SurveyPage],26,171,12,Accent);
    const FCountySurveyLayer* SurveyChoices=SurveyPage==0?SurveyLand:SurveyPage==1?SurveyUses:
        SurveyPage==2?SurveyGovernment:SurveyPage==3?SurveyGrowth:SurveyDiagnostics;
    const FString Suffix=Overlay.EndsWith(TEXT("-area"))?TEXT("-area"):
        Overlay.EndsWith(TEXT("-site"))?TEXT("-site"):TEXT("");
    for(int32 I=0;I<6;I++)
    {
        FString Id=SurveyChoices[I].Id;
        if(SurveyPage==1)Id+=Suffix;
        if(Button(SurveyChoices[I].Label,I%2?151:26,190+(I/2)*34,120,29,Overlay==Id))Activate(Id);
    }
    float Y=304;
    if(SurveyPage==0)
    {
        if(Button(TEXT("More layers"),26,292,120,29))
        {
            SurveyPage=4;
            Activate(TEXT("roadnet"));
        }
        if(Button(TEXT("Inspect"),151,292,120,29,Tool==TEXT("inspect")))Select(TEXT("inspect"));
        if(Button(TEXT("Distance"),26,326,120,29,Tool==TEXT("measure")))
        {
            Overlay.Empty(); bView=true; Select(TEXT("measure"));
        }
        if(Button(TEXT("Area"),151,326,120,29,Tool==TEXT("area")))
        {
            Overlay.Empty(); bView=true; Select(TEXT("area"));
        }
        Y=368;
    }
    else if(SurveyPage==1)
    {
        const TCHAR* ViewNames[]={TEXT("Blend"),TEXT("Area"),TEXT("Site")};
        const TCHAR* Endings[]={TEXT(""),TEXT("-area"),TEXT("-site")};
        for(int32 I=0;I<3;I++)
        {
            if(Button(ViewNames[I],26+83*I,292,79,29,Suffix==Endings[I]))
                Activate(Overlay.LeftChop(Suffix.Len())+Endings[I]);
        }
        const FColor Ramp[]={FColor(221,48,79),FColor(255,127,38),FColor(255,222,75),FColor(101,239,139),FColor(0,202,226)};
        for(int32 I=0;I<5;I++)Box(26+49*I,332,49,6,FLinearColor::FromSRGBColor(Ramp[I]));
        Label(TEXT("0    Low"),26,343,12,Muted);
        Label(TEXT("High   100"),213,343,12,Muted);
        Label(TEXT("Blend uses 65% area and 35% site."),26,363,12,Muted,245);
        Y=385;
    }
    else
    {
        const TCHAR* Hint=TEXT("Click the map to pin an address and see the responsible authorities.");
        if(Overlay==TEXT("pressure"))Hint=TEXT("Lots needed by district. Blue covers demand, green needs 1-3, gold 4-8 and red 9 or more.");
        if(Overlay==TEXT("neighborhoods"))Hint=TEXT("Colors separate districts. Click one to compare jobs and housing demand.");
        if(Overlay==TEXT("subdivisions"))Hint=TEXT("Purple is planned, blue approved, gold building, green open and teal filled. Zoom in for individual lots.");
        if(Overlay==TEXT("streets"))Hint=TEXT("Click a subdivision to inspect its street plan and lots.");
        if(Overlay==TEXT("arterials"))Hint=TEXT("Red arterials, cyan collectors. Dashed routes are planned. Click a route to inspect its stage.");
        if(Overlay==TEXT("widening"))Hint=TEXT("Blue shows future road width. Gold marks reserved routes and white marks established ones.");
        if(Overlay==TEXT("rural"))Hint=TEXT("Totals cover land outside incorporated towns in the selected county. Gray marks incorporated areas.");
        if(Overlay==TEXT("state"))Hint=TEXT("State boundaries follow county lines on generated maps.");
        if(Overlay==TEXT("nation"))Hint=TEXT("National totals include every county and homes beyond county limits.");
        if(Overlay==TEXT("roadnet"))Hint=TEXT("Red highways, yellow county roads, orange arterials, blue collectors, tan gravel and white local streets.");
        if(Overlay==TEXT("structures"))Hint=TEXT("Blue marks bridges. Orange marks tunnels. Click a road for details.");
        if(Overlay==TEXT("parcels"))Hint=TEXT("Each color groups parcels on the same farm. Click a field for its use and acreage.");
        if(Overlay==TEXT("phases"))Hint=TEXT("Local development runs from red to cyan. Click a town for its current lot sizes.");
        if(Overlay==TEXT("depth"))Hint=TEXT("Darker blues show deeper water. Depth bands begin at 1, 3 and 15 meters.");
        if(Overlay==TEXT("shoreline"))Hint=TEXT("Gold marks the dry edge of surface water at this zoom. Click the water to measure depth.");
        Paragraph(Hint,26,Y,245,4,12);
        Y+=70;
    }
    Label(Tool==TEXT("measure")?TEXT("DISTANCE AND GRADE"):Tool==TEXT("area")?TEXT("AREA"):TEXT("SURVEY READING"),26,Y,12,Accent);
    const TCHAR* Prompt=Tool==TEXT("area")?TEXT("Mark opposite corners of a rectangle."):
        Tool==TEXT("measure")?TEXT("Mark two points for distance, elevation change and grade."):
        TEXT("Click a site for land and development details.");
    const bool AwaitingPoints=(Tool==TEXT("area") || Tool==TEXT("measure")) && !bMeasured;
    Paragraph(AwaitingPoints || County.Detail.IsEmpty()?FString(Prompt):County.Detail,26,Y+21,245,8,13);
}
