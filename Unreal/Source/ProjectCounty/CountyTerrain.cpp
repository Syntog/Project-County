#include "CountyGame.h"
#include "Engine/GameViewportClient.h"
#include "HAL/PlatformProcess.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"

const TCHAR* ACountyHUD::AlpineRecipe()
{
    return TEXT("PCW20-MT-360183-50-50-50-50-A085067050050050050050");
}

void ACountyHUD::AlpineVista(int32 Index)
{
    // These are camera bookmarks on one playable world. No terrain, water
    // or simulation edits are needed to travel between them.
    struct FLookout { double East,North,Yaw;const TCHAR* Label; };
    static const FLookout Stops[]={
        {132000,232000,22,TEXT("Alpine pass")},
        {350400,558400,-135,TEXT("River valley")},
        {716800,760000,220,TEXT("High lakes")},
        {338400,30400,-45,TEXT("The bend")}
    };
    VistaIndex=Index%UE_ARRAY_COUNT(Stops);
    const auto& Stop=Stops[VistaIndex];
    Centre=FVector2D(Stop.East,Stop.North);Heading=Stop.Yaw;Span=10000;Tilt=21;
    bExpandedMap=false;bView=false;Overlay.Empty();bFirst=false;
    Action(TEXT("view"));
    Message=FString(Stop.Label)+TEXT(". Press Home for the starting valley.");
}

void ACountyHUD::TerrainSettings()
{
    static const FLinearColor Gold(.91f,.56f,.16f,1),Muted(.61f,.78f,.72f,1);
    static const TCHAR* Lighting[]={TEXT("Day"),TEXT("Morning"),TEXT("Dusk")};
    static const TCHAR* Detail[]={TEXT("Light"),TEXT("High"),TEXT("Ultra")};
    Label(TEXT("SUNLIGHT"),26,138,13,Gold);
    Label(TEXT("TERRAIN DETAIL"),26,238,13,Gold);
    for(int32 I=0;I<3;++I)
    {
        if(Button(Lighting[I],26+83*I,162,79,31,LightPreset==I))
        {
            LightPreset=I;Landscape.SetSun(I);
        }
        if(Button(Detail[I],26+83*I,262,79,31,DetailPreset==I)&&I!=DetailPreset)
        {
            DetailPreset=I;
            Landscape.SetDetail(I==0?1024:2048,County);
            bView=true;
        }
    }
    Label(TEXT("Visual lighting only. Time is unchanged."),26,203,12,Muted,245);
    Paragraph(DetailPreset==0?TEXT("1K surfaces and the standard terrain grid for faster camera movement."):
        DetailPreset==1?TEXT("2K surfaces and the standard grid for towns and regional views."):
        TEXT("2K surfaces and four times the terrain cells. Moving or sculpting may take longer."),26,305,245,4,12);
    Label(PartitionStatus(),26,371,13,Gold,245);
    if(bPartitionCounty)
    {
        if(Button(bNativeEnabled?TEXT("Use editable terrain"):TEXT("Use native Landscape"),26,393,245,30))
        {
            bNativeEnabled=!bNativeEnabled;
            bView=true;
            Message=bNativeEnabled?TEXT("Native Landscape follows the camera and updates after edits."):
                TEXT("Editable terrain follows your camera.");
        }
        Label(TEXT("Export this view as a 505 x 505 tile."),26,429,12,Muted,245);
    }
    else Paragraph(TEXT("Export the current terrain square as a 505 x 505 heightmap with scale settings."),26,402,245,3,12);
    if(Button(TEXT("Export .r16"),26,455,120,30))
    {
        if(County.Network.IsEmpty()&&Link.Pending!=TEXT("heightmap")&&Queue.IsEmpty())
        {
            Action(TEXT("heightmap"));Message=TEXT("Sampling terrain for Landscape...");
        }
        else Message=County.Network.IsEmpty()?TEXT("Wait for the current update, then export."):TEXT("Export is available offline.");
    }
    if(Button(TEXT("Open exports"),151,455,120,30))
    {
        const FString Path=FPaths::ConvertRelativePathToFull(FPaths::ProjectSavedDir()/TEXT("Counties/Landscapes"));
        if(IFileManager::Get().MakeDirectory(*Path,true))FPlatformProcess::ExploreFolder(*Path);
    }
    if(County.Seed==AlpineRecipe() || InNarrows())
    {
        if(Button(TEXT("Back"),26,498,83,32))bViewSettings=false;
        if(Button(TEXT("Next overlook"),114,498,157,32))
        {
            if(InNarrows())CrossingVista(VistaIndex+1);
            else AlpineVista(VistaIndex+1);
        }
    }
    else if(Button(TEXT("Back to terrain tools"),26,498,245,32))bViewSettings=false;
}

void ACountyHUD::TestTerrain()
{
    const FString Dir=FPaths::ProjectSavedDir()/TEXT("CountyTests");
    auto Capture=[&](const TCHAR* File)
    {
        FScreenshotRequest::RequestScreenshot(Dir/File,false,false);
        TestWait=Elapsed+.7;
    };
    auto Fail=[this](const TCHAR* Reason){Message=Reason;TestPhase=-1;};
    auto Light=[this](int32 I){LightPreset=I;Landscape.SetSun(I);TestWait=Elapsed+.65;};
    switch(TestPhase++)
    {
    case 0:
        IFileManager::Get().MakeDirectory(*Dir,true);
        SwitchPanel(3);Span=2700;Tilt=21;Heading=0;Action(TEXT("view"));break;
    case 1:
        if(!Landscape.HasDetailedGround() || County.HorizonHeights.Num()!=FCountyFrame::HorizonSamples ||
            County.Grid!=(bPartitionAvailable?169:129)||County.Shapes.Num()<1200){Fail(TEXT("Missing terrain textures, distant terrain or forest."));break;}
        TestWait=Elapsed+.8;break;
    case 2: Capture(TEXT("CedarVista.png"));break;
    case 3: bHidden=true;Light(1);break;
    case 4: Capture(TEXT("Morning.png"));break;
    case 5: Light(2);break;
    case 6: Capture(TEXT("Dusk.png"));break;
    case 7:
        Light(0);DetailPreset=2;Span=465;Tilt=36;Heading=-64;
        Centre=Origin+FVector2D(70,0);Action(TEXT("view"));break;
    case 8:
        if(County.Grid!=(bPartitionAvailable?505:257)){Fail(TEXT("Ultra detail failed."));break;}
        Capture(TEXT("Street.png"));break;
    case 9:
        DetailPreset=1;Action(TEXT("new"),TEXT("alpine"));break;
    case 10:
        if(County.Span!=10000 || County.CX!=132000 || County.CY!=232000){Fail(TEXT("Mountain preset failed."));break;}
        TestWait=Elapsed+.5;break;
    case 11:TestWait=Elapsed+.65;break;
    case 12:Capture(TEXT("Highlands.png"));break;
    case 13:AlpineVista(1);break;
    case 14:Capture(TEXT("Valley.png"));break;
    case 15:AlpineVista(2);break;
    case 16:Capture(TEXT("Lake.png"));break;
    case 17:AlpineVista(3);break;
    case 18:Capture(TEXT("Bend.png"));break;
    case 19:AlpineVista(4);break;
    case 20:
        if(County.CX!=132000 || County.CY!=232000){Fail(TEXT("Overlook cycle failed."));break;}
        break;
    case 21:
        bHidden=false;Panel=3;bViewSettings=true;DetailPreset=0;
        Landscape.SetDetail(1024,County);TestWait=Elapsed+.65;break;
    case 22:
        if(Landscape.DetailSize()!=1024 || !Landscape.HasDetailedGround()){Fail(TEXT("Light detail failed."));break;}
        Capture(TEXT("ViewSettings.png"));break;
    case 23:Action(TEXT("heightmap"));break;
    case 24:
        if(!Message.Contains(TEXT("505 x 505"))){Fail(TEXT("Missing heightmap."));break;}
        Overlay=TEXT("slope");Action(TEXT("view"),Overlay);break;
    case 25:
        if(County.NaturalView || !Landscape.HasGroundMaps()){Fail(TEXT("Missing textured analysis surface."));break;}
        Capture(TEXT("Slope.png"));
        Overlay.Empty();Action(TEXT("view"));break;
    default:
        if(!County.NaturalView || !Landscape.HasDetailedGround()){Fail(TEXT("Natural terrain was not restored."));break;}
        FFileHelper::SaveStringToFile(FString::Printf(TEXT("PASS roads=%d farms=%d shapes=%d"),
            County.Roads,County.Farms,County.Shapes.Num()),*(Dir/TEXT("terrain.txt")));
        FPlatformMisc::RequestExit(false);break;
    }
}
