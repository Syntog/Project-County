#include "CountyGame.h"
#include "Camera/CameraActor.h"
#include "Engine/GameViewportClient.h"
#include "HAL/PlatformProcess.h"
#include "Misc/CommandLine.h"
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
    if(FParse::Param(FCommandLine::Get(),TEXT("CountyOverlayViews")))
    {
        // Set a target at the surveyed county seat, then let the road planner
        // establish blocks and occupied parcels before evaluating overlays.
        switch(TestPhase)
        {
        case 0:
            IFileManager::Get().MakeDirectory(*Dir,true);
            bHidden=true;Profile=2;Code=TEXT("360183");bRegional=true;
            Action(TEXT("new"),TEXT("CO"));++TestPhase;return;
        case 1:
            Span=1100.;Tilt=79.;Point=Centre;PlacementGoal=TEXT("125");
            Action(TEXT("town"));++TestPhase;return;
        case 2:case 3:case 4:
            Action(TEXT("tick"),TEXT(""),180.);++TestPhase;return;
        }
        // Leave room for automatic annexation in the comparison shots.
        struct FShot {const TCHAR* File;const TCHAR* Keys;double Width;const TCHAR* Required;};
        static const FShot Shots[]={
            {TEXT("Town.png"),TEXT(""),1100.,TEXT("residence")},
            {TEXT("Blocks.png"),TEXT("blocks"),1100.,TEXT("tint")},
            {TEXT("Properties.png"),TEXT("properties"),1100.,TEXT("tint")},
            {TEXT("Access.png"),TEXT("access"),1100.,TEXT("stroke")},
            {TEXT("Compliance.png"),TEXT("compliance"),1100.,TEXT("tint")},
            {TEXT("History.png"),TEXT("history"),1100.,TEXT("tint")},
            {TEXT("RoadNetwork.png"),TEXT("roadnet"),1100.,TEXT("stroke")},
            {TEXT("City.png"),TEXT(""),9000.,TEXT("tree")},
            {TEXT("Phases.png"),TEXT("phases"),9000.,TEXT("tree")},
            {TEXT("TownLimits.png"),TEXT("cities"),9000.,TEXT("stroke")},
            {TEXT("Fertility.png"),TEXT("fertility"),21500.,nullptr},
            {TEXT("Survey.png"),TEXT("survey"),21500.,nullptr},
            {TEXT("Boundaries.png"),TEXT("counties,states,cities"),185000.,TEXT("stroke")},
            {TEXT("RegionalFertility.png"),TEXT("fertility"),402336.,nullptr}
        };
        const int32 Index=(TestPhase-5)/3;
        if(Index>=UE_ARRAY_COUNT(Shots))
        {
            FFileHelper::SaveStringToFile(FString::Printf(TEXT("PASS roads=%d farms=%d shapes=%d"),
                County.Roads,County.Farms,County.Shapes.Num()),*(Dir/TEXT("overlayviews.txt")));
            FPlatformMisc::RequestExit(false);
            return;
        }
        const FShot& Shot=Shots[Index];
        const int32 Phase=(TestPhase++-5)%3;
        if(Phase==0)
        {
            Layers.Decode(Shot.Keys);
            Overlay=FCString::Strcmp(Shot.Keys,TEXT("survey"))==0?TEXT("agriculture"):TEXT("");
            Span=Shot.Width;
            if(Span==County.Extent)Centre=FVector2D(Span*.5,Span*.5);
            Action(TEXT("view"),Overlay);
            return;
        }
        if(Phase==2){Capture(Shot.File);return;}
        if(County.MoreLayers){--TestPhase;Action(TEXT("view"),Overlay);return;}
        const bool Raster=!Shot.Required || Layers.Active.Contains(TEXT("phases"));
        if(!County.UsesLabTerrain() || County.CameraSpan!=Shot.Width || !County.NaturalView ||
            !Landscape.HasLabScenery() || !County.Towns ||
            Raster!=County.Analysis.ContainsByPredicate([](int32 Pixel){return Pixel!=0;}) ||
            (Shot.Required && !County.Shapes.ContainsByPredicate([&](const FCountyShape& S)
            {
                if(Index==0)return S.Type==TEXT("house")||S.Type==TEXT("building");
                return S.Type==Shot.Required;
            })))
        {
            Fail(*(FString(TEXT("Missing terrain, scenery or overlay in "))+Shot.File));
            return;
        }
        TestWait=Elapsed+.8;
        return;
    }
    if(FParse::Param(FCommandLine::Get(),TEXT("CountyLabViews")))
    {
        // Exercise the generated gameplay scene, including its normal streaming
        // and regional roads. The setup preview alone never touches this mesh.
        if(TestPhase==0)
        {
            IFileManager::Get().MakeDirectory(*Dir,true);
            bHidden=true;Profile=2;Code=TEXT("730521");bRegional=true;
            Action(TEXT("new"),TEXT("CO"));
            ++TestPhase;
            return;
        }
        struct FShot {const TCHAR* File;double Width,Pitch;};
        static const FShot Shots[]={
            {TEXT("Overview.png"),402336.,45.},{TEXT("Headland.png"),245000.,24.},
            {TEXT("Bay.png"),72000.,49.},{TEXT("Shore.png"),8200.,36.},
            {TEXT("Bank.png"),1150.,32.},{TEXT("Grove.png"),275.,23.}
        };
        const int32 Index=(TestPhase-1)/3;
        if(Index>=UE_ARRAY_COUNT(Shots))
        {
            // Switch from the coastal survey to a different field and confirm
            // the terrain material survives a full world change.
            const int32 Phase=TestPhase++-(1+3*UE_ARRAY_COUNT(Shots));
            switch(Phase)
            {
            case 0:
                Code=TEXT("360183");Profile=4;bRegional=false;
                Action(TEXT("new"),TEXT("MT"));return;
            case 1:
                Centre=FVector2D(201168.,201168.);Span=9800.;Tilt=28;Heading=-75.;
                Action(TEXT("view"));return;
            case 2:
                if(County.Seed!=TEXT("PCW21-MT-360183-50-50-50-50") || !Landscape.HasLabScenery() ||
                    County.CameraSpan!=9800.){Fail(TEXT("Could not switch to the generated Mountains field."));return;}
                TestWait=Elapsed+1.;return;
            case 3: Capture(TEXT("Mountains.png"));return;
            case 4:
            {
                // Drive the same orbit, zoom and easing functions as the wheel.
                Orbit(30.,-28.);
                Zoom(.78);Zoom(1./.78);
                if(FMath::Abs(Span-9800.)>.001 || Tilt!=0. || Heading!=-45.)
                    {Fail(TEXT("Reversing zoom changed the horizon or scale."));return;}
                for(int32 I=0;I<40;++I)Zoom(1./.78);
                double Last=VisibleSpan();
                for(int32 I=0;I<240;++I)
                {
                    AdvanceZoom(1./60.);
                    if(VisibleSpan()<Last){Fail(TEXT("Zoom reversed direction."));return;}
                    Last=VisibleSpan();
                }
                if(VisibleSpan()!=County.Extent || Tilt!=0.)
                    {Fail(TEXT("Zoom was blocked by the previous tile."));return;}
                Orbit(360.,45.);
                Action(TEXT("view"));TestWait=Elapsed+.8;return;
            }
            case 5:
            case 7:
            {
                auto* PC=GetOwningPlayerController();
                int32 W=0,H=0;
                PC->GetViewportSize(W,H);
                for(int32 J=0;J<4;++J)
                {
                    const FVector2D Corner(J&1?County.Extent:0.,J&2?County.Extent:0.);
                    FVector2D Pixel;
                    if(!PC->ProjectWorldLocationToScreen(GamePosition(Corner),Pixel) ||
                       Pixel.X<0. || Pixel.Y<0. || Pixel.X>=W || Pixel.Y>=H)
                        {Fail(TEXT("Camera cropped a corner of the full region."));return;}
                }
                FVector Eye,Ray;
                FVector2D Ground;
                if(!PC->DeprojectScreenPositionToWorld(W*.5,H*.5,Eye,Ray) ||
                   !PickTerrain(Eye,Ray,Ground) || FVector2D::Distance(Ground,Centre)>20.)
                    {Fail(TEXT("Full region click missed terrain."));return;}
                Capture(Phase==5?TEXT("Orbit.png"):TEXT("Fit.png"));return;
            }
            case 6:
                FitMap();Action(TEXT("view"));TestWait=Elapsed+.8;return;
            case 8:
                Orbit(360.,-90.);
                for(int32 I=0;I<60;++I)Zoom(.78);
                for(int32 I=0;I<240;++I)AdvanceZoom(1./60.);
                if(VisibleSpan()!=28. || Tilt!=0.){Fail(TEXT("Near zoom kept a pitch or distance lock."));return;}
                Action(TEXT("view"));TestWait=Elapsed+.8;return;
            case 9:
                if(County.Pitch!=0. || FMath::Abs(Viewer->GetActorForwardVector().Z)>.001)
                    {Fail(TEXT("Terrain clearance overrode the horizon."));return;}
                Capture(TEXT("Horizon.png"));return;
            case 10:
                Orbit(45.,-12.);Action(TEXT("view"));TestWait=Elapsed+.8;return;
            case 11:
                if(County.Pitch!=-12. || Viewer->GetActorForwardVector().Z<.2)
                    {Fail(TEXT("Unable to look up from the ground."));return;}
                Capture(TEXT("LookUp.png"));return;
            default:
                FFileHelper::SaveStringToFile(FString::Printf(TEXT("PASS roads=%d farms=%d shapes=%d"),
                    County.Roads,County.Farms,County.Shapes.Num()),*(Dir/TEXT("labviews.txt")));
                FPlatformMisc::RequestExit(false);
                return;
            }
        }
        if(County.Seed!=TEXT("PCW21-CO-730521-50-50-50-50-R") || County.Extent!=402336. ||
            !County.NaturalView || !County.Roads || County.Grid<3 ||
            County.Heights.Num()!=County.Grid*County.Grid || County.Water.Num()!=County.Heights.Num())
        {
            Fail(TEXT("Expected a generated 250-mile Coastal world with regional roads."));
            return;
        }
        const FShot& Shot=Shots[Index];
        const int32 Phase=(TestPhase++-1)%3;
        if(Phase==2){Capture(Shot.File);return;}
        if(Phase==1)
        {
            if(County.CameraSpan!=Shot.Width || !Landscape.HasLabScenery())
            {
                Fail(TEXT("Missing live terrain or unexpected camera span."));
                return;
            }
            TestWait=Elapsed+1.;
            return;
        }
        if(Index<=1)
        {
            Centre=FVector2D(County.Extent*.5,County.Extent*.5);
            Heading=Index==0?-90.:0.;
        }
        else if(Index==UE_ARRAY_COUNT(Shots)-1)
        {
            // Zoom to a real tree on the dry side of the last bank.
            double Best=TNumericLimits<double>::Max();
            FVector2D Grove=Centre;
            for(const auto& Shape:County.Shapes)
            {
                if(Shape.Type!=TEXT("tree"))continue;
                const FVector2D Site(Shape.X,Shape.Y);
                const double Distance=FVector2D::Distance(Site,Centre);
                if(Distance<Best){Best=Distance;Grove=Site;}
            }
            if(Best==TNumericLimits<double>::Max()){Fail(TEXT("No trees in the bank view."));return;}
            Centre=Grove;
        }
        else
        {
            // Rescan the last live window at each zoom. Prefer a continuous
            // coast near the previous focus over an isolated wet pixel.
            const int32 N=County.Grid;
            const double Step=County.Span/(N-1);
            const auto Wet=[this](int32 I){return County.Water[I]>County.Heights[I];};
            const FVector2D Offset(County.CX-County.Span*.5,County.CY-County.Span*.5);
            double Best=TNumericLimits<double>::Max();
            FVector2D Bank=Centre;
            for(int32 Y=6;Y<N-6;++Y)
            for(int32 X=6;X<N-6;++X)
            for(int32 Axis=0;Axis<2;++Axis)
            {
                const int32 I=Y*N+X,D=Axis?N:1;
                if(Wet(I)==Wet(I+D))continue;
                const FVector2D Site=Offset+Step*FVector2D(X+(Axis?0.:.5),Y+(Axis?.5:0.));
                const double Margin=Shot.Width*.5;
                if(Site.X<Margin || Site.Y<Margin || Site.X>County.Extent-Margin || Site.Y>County.Extent-Margin)continue;
                double Score=FVector2D::Distance(Site,Centre);
                for(int32 K=1;K<=5;++K)
                    if(Wet(I-K*D)!=Wet(I) || Wet(I+(1+K)*D)==Wet(I))Score+=Step*8.;
                if(Score>=Best)continue;
                Best=Score; Bank=Site;
                Heading=(Axis?-90.:0.)+(Wet(I)?0.:180.)+60.;
            }
            if(Best==TNumericLimits<double>::Max()){Fail(TEXT("Lost the shore during gameplay zoom."));return;}
            Centre=Bank;
        }
        Span=Shot.Width; Tilt=Shot.Pitch;
        Action(TEXT("view"));
        return;
    }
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
