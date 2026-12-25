#include "CountyGame.h"
#include "GameFramework/PlayerController.h"
#include "HAL/FileManager.h"
#include "HAL/PlatformProcess.h"
#include "Misc/DateTime.h"
#include "Misc/Paths.h"

void ACountyHUD::PauseModal()
{
    if(bStroke){bStroke=false;Action(TEXT("finishbrush"));}
    if(ModalSpeed<0 && County.Network.IsEmpty())
    {
        ModalSpeed=Speed;
        Speed=0;
        TicksDue=0;
    }
}

void ACountyHUD::CloseModal()
{
    if(ModalSpeed>=0){Speed=ModalSpeed;ModalSpeed=-1;}
    if(bBackToTitle)bTitle=true;
    bSaveWindow=bSaving=bBackToTitle=bReplaceConfirm=bOverwriteConfirm=false;
    Editing=Panel=Page=0;
    bClick=false;
}

void ACountyHUD::OpenSaves(bool Save)
{
    if(bSaveWindow || bReplay)return;
    if(Link.Pending==TEXT("save") || Queue.ContainsByPredicate([](const FCountyOrder& O){return O.Action==TEXT("save");}))
    {
        Message=TEXT("Finishing your save...");ShowUntil=Elapsed+2;return;
    }
    if(County.Network.StartsWith(TEXT("Guest")))
    {
        Message=TEXT("Only the host can save or load the shared game.");
        bFail=true;
        ShowUntil=Elapsed+5;
        return;
    }
    SwitchPanel(6);
    PauseModal();
    bBackToTitle=bTitle;
    bTitle=bMenu=bTray=bExpandedMap=bInspector=Layers.bOpen=false;
    bSaving=Save;
    bSaveWindow=true;
    SaveScroll=0;SaveGrab=-1;
    Page=0;
    Editing=Save?2:0;
    Slot.Reset();
    Message.Reset();
    bClick=false;
    Action(TEXT("refresh"));
}

void ACountyHUD::SaveBrowser()
{
    bOver=true;
    if(bExitConfirm)return;
    static const auto Surface=FLinearColor::FromSRGBColor(FColor(28,31,36));
    static const auto Well=FLinearColor::FromSRGBColor(FColor(38,42,49));
    static const auto Line=FLinearColor::FromSRGBColor(FColor(68,73,80));
    static const auto Muted=FLinearColor::FromSRGBColor(FColor(185,194,204));
    static const auto Accent=FLinearColor::FromSRGBColor(FColor(255,190,64));
    static const auto Warning=FLinearColor::FromSRGBColor(FColor(255,145,115));
    const auto White=FLinearColor::White;
    if(bBackToTitle)Image(TEXT("CedarCoastSkyline"),0,0,ScreenW,ScreenH,White);
    Box(0,0,ScreenW,ScreenH,FLinearColor(.002f,.005f,.009f,.67f));
    constexpr float Width=650,Height=482;
    const float X=(ScreenW-Width)*.5f,Y=(ScreenH-Height)*.5f,L=X+24;
    auto ActionButton=[&](const FString& Text,float Left,float Top,float W,float H,bool Selected=false)
    {
        const bool Hot=Hover(Left,Top,W,H);
        Box(Left,Top,W,H,Hot||Selected?Accent:Line);
        const float Offset=FMath::Max(3.f,(W-TextWidth(Text,13,true))*.5f);
        Label(Text,Left+Offset,Top+(H-13)*.5f,13,Hot||Selected?Surface:White,W-6,true);
        if(!Hot||!bClick)return false;
        bClick=false;return true;
    };
    const bool bWriting=Link.Pending==TEXT("save") ||
        Queue.ContainsByPredicate([](const FCountyOrder& O){return O.Action==TEXT("save");});
    const bool bReading=Link.Pending==TEXT("load") ||
        Queue.ContainsByPredicate([](const FCountyOrder& O){return O.Action==TEXT("load");});
    if(bReplaceConfirm)
    {
        const float Top=(ScreenH-222)*.5f;
        FrameBox(X,Top,Width,222);
        Label(bSaving?TEXT("Overwrite game?"):TEXT("Load game?"),L,Top+25,24,White,598,true);
        Label(Slot,L+2,Top+70,16,White,596,true);
        const int32 Index=County.Saves.IndexOfByPredicate([&](const FString& Entry){return Entry.Equals(Slot,ESearchCase::IgnoreCase);});
        if(County.SaveDetails.IsValidIndex(Index))Label(County.SaveDetails[Index],L+2,Top+100,13,Muted,596);
        const bool Shared=!County.Network.IsEmpty();
        Label(bSaving?TEXT("The previous copy will remain available in Load game."):
            Shared?TEXT("This will replace the shared map for everyone. Unsaved changes will be lost."):
            TEXT("This will replace the current game. Unsaved changes will be lost."),L+2,Top+127,14,White,596);
        if(ActionButton(TEXT("Cancel"),X+383,Top+166,105,32))bReplaceConfirm=bOverwriteConfirm=false;
        if(ActionButton(bSaving?TEXT("Overwrite"):TEXT("Load game"),X+498,Top+166,126,32,true))
        {
            Action(bSaving?TEXT("save"):TEXT("load"),TEXT(""),0,Slot);
            bReplaceConfirm=bOverwriteConfirm=false;
        }
        return;
    }
    FrameBox(X,Y,Width,Height);
    if(bWriting||bReading)
    {
        Label(bWriting?TEXT("Saving game"):TEXT("Loading game"),L,Y+25,24,White,598,true);
        Label(bWriting?TEXT("Preparing terrain and water."):TEXT("Restoring terrain and simulation."),L+2,Y+76,14,White);
        Label(Slot,L+2,Y+102,15,Muted,600);
        bClick=false;
        return;
    }
    Label(bSaving?TEXT("Save game"):TEXT("Load game"),X+22,Y+22,24,White,360,true);
    if(ActionButton(TEXT("Close"),X+532,Y+21,94,31)){CloseModal();return;}
    auto Error=[&](const TCHAR* Text)
    {
        bFail=true;
        Message=Text;
        ShowUntil=Elapsed+5;
    };
    auto IsImport=[](const FString& Name)
    {
        return Name.StartsWith(TEXT("Unity: "))||Name.StartsWith(TEXT("Classic: "));
    };
    auto Reserved=[&](const FString& Name)
    {
        return IsImport(Name)||Name.StartsWith(TEXT("Previous: "))||Name.StartsWith(TEXT("Unreadable: "))||
            Name.Equals(TEXT("Quicksave"),ESearchCase::IgnoreCase);
    };
    TArray<int32> Rows;
    bool bClassic=false;
    for(int32 I=0;I<County.Saves.Num();I++)
    {
        const FString& Name=County.Saves[I];
        if(Name.StartsWith(TEXT("Classic: ")))bClassic=true;
        if(!bSaving||!Reserved(Name))Rows.Add(I);
    }
    auto* PC=GetOwningPlayerController();
    auto Press=[PC](FKey Key){return PC&&PC->WasInputKeyJustPressed(Key);};
    if(bSaving)
    {
        const bool bHot=Hover(L,Y+70,470,34);
        if(bClick&&bHot){Editing=2;bClick=false;}
        Box(L,Y+70,470,34,Editing==2?Accent:Line);
        Box(L+1,Y+71,468,32,Well);
        Label(Slot.IsEmpty()?TEXT("Name this save or use the current date and time"):Slot+(Editing==2?TEXT("|"):TEXT("")),
            L+10,Y+79,14,Slot.IsEmpty()?Muted:White,448);
        if(ActionButton(TEXT("New save"),X+504,Y+72,122,32,true)||Press(EKeys::Enter))
        {
            Editing=0;
            Slot.TrimStartAndEndInline();
            if(Slot.IsEmpty())Slot=County.Name.Left(18)+TEXT(" - ")+FDateTime::Now().ToString(TEXT("%b %d, %H:%M:%S"));
            if(Reserved(Slot))
            {
                Editing=2;
                Error(TEXT("Use another name. Quicksaves, imports and previous copies are protected."));
            }
            else if(County.Saves.ContainsByPredicate([this](const FString& Name)
                {return Name.Equals(Slot,ESearchCase::IgnoreCase);}))
                bOverwriteConfirm=bReplaceConfirm=true;
            else Action(TEXT("save"),TEXT(""),0,Slot);
            return;
        }
    }
    else
    {
        // Preserve read-only Unity discovery without moving the save list.
        if(ActionButton(bClassic?TEXT("Hide Unity originals"):TEXT("Show Unity originals"),X+341,Y+21,182,31,bClassic))
        {
            SaveScroll=0;SaveGrab=-1;
            Action(TEXT("unitysaves"));return;
        }
    }
    const float ListY=Y+(bSaving?152:100);
    const int32 Visible=bSaving?4:5;
    const int32 End=FMath::Max(0,Rows.Num()-Visible);
    if(Press(EKeys::PageUp))SaveScroll-=Visible;
    if(Press(EKeys::PageDown))SaveScroll+=Visible;
    if(Press(EKeys::MouseScrollUp))SaveScroll--;
    if(Press(EKeys::MouseScrollDown))SaveScroll++;
    const float RowWidth=End>0?584:602;
    Label(bSaving?TEXT("NAMED SAVES"):TEXT("SAVED GAMES"),L,ListY-28,12,Muted,380,true);
    if(Rows.Num()>1)
    {
        const FString Sort=bClassic&&!bSaving?TEXT("UNITY FIRST"):TEXT("NEWEST FIRST");
        Label(Sort,L+602-TextWidth(Sort,12,true),ListY-28,12,Muted,145,true);
    }
    if(End>0)
    {
        const float SX=L+590,SH=Visible*62-6,Thumb=FMath::Max(24.f,SH*Visible/Rows.Num());
        const float Track=SH-Thumb;
        const float Start=FMath::Clamp(SaveScroll/End,0.f,1.f)*Track;
        const bool Hot=Hover(SX-3,ListY,18,SH);
        if(Hot&&bClick)
        {
            bClick=false;
            SaveGrab=Hover(SX-3,ListY+Start,18,Thumb)?float(Mouse.Y)-ListY-Start:Thumb*.5f;
        }
        if(!PC->IsInputKeyDown(EKeys::LeftMouseButton))SaveGrab=-1;
        if(SaveGrab>=0)SaveScroll=(float(Mouse.Y)-ListY-SaveGrab)*End/Track;
        Box(SX,ListY,12,SH,Well);
        Box(SX,ListY+FMath::Clamp(SaveScroll/End,0.f,1.f)*Track,12,Thumb,Hot||SaveGrab>=0?Accent:Line);
    }
    SaveScroll=FMath::Clamp(SaveScroll,0.f,float(End));
    const int32 FirstRow=FMath::RoundToInt(SaveScroll);
    if(Rows.IsEmpty())
        Label(bSaving?TEXT("Your named saves will appear here."):TEXT("No saved games yet. Enter the workshop and choose Save or press F5."),
            L,ListY+12,14,Muted,598);
    for(int32 I=0;I<Visible&&Rows.IsValidIndex(FirstRow+I);I++)
    {
        const int32 Index=Rows[FirstRow+I];
        const FString& Entry=County.Saves[Index];
        const bool bBackup=Entry.StartsWith(TEXT("Previous: "));
        const bool bDamaged=Entry.StartsWith(TEXT("Unreadable: "));
        const float Top=ListY+62*I;
        Box(L,Top,RowWidth,56,FLinearColor::FromSRGBColor(FColor(49,52,57)));
        Label(bBackup?Entry.Mid(10):Entry,L+11,Top+7,16,bDamaged?Warning:White,RowWidth-(bBackup?226:122),true);
        if(bBackup)Label(TEXT("Previous copy"),L+RowWidth-207,Top+9,13,Warning,105);
        if(County.SaveDetails.IsValidIndex(Index))
            Label(County.SaveDetails[Index],L+11,Top+32,13,Muted,RowWidth-115);
        if(bDamaged)continue;
        if(ActionButton(bSaving?TEXT("Overwrite"):IsImport(Entry)?TEXT("Import"):TEXT("Load"),L+RowWidth-97,Top+12,86,32,true))
        {
            Slot=Entry;Editing=0;
            if(!bSaving&&bBackToTitle)Action(TEXT("load"),TEXT(""),0,Slot);
            else {bReplaceConfirm=true;bOverwriteConfirm=bSaving;}
            return;
        }
    }
    const bool bNotice=ShowUntil>Elapsed&&!Message.IsEmpty();
    const TCHAR* Help=bSaving?TEXT("F5 saves to a separate quicksave slot."):
        TEXT("Previous copies stay available after an overwrite.");
    Label(bNotice?Message:FString(Help),L,Y+407,13,bNotice&&bFail?Warning:Muted,602);
    auto OpenFolder=[&](const TCHAR* Child)
    {
        const FString Root=FPaths::ProjectSavedDir()/(bTest?TEXT("TestCounties"):TEXT("Counties"));
        const FString Path=FPaths::ConvertRelativePathToFull(Root/Child);
        if(IFileManager::Get().MakeDirectory(*Path,true))FPlatformProcess::ExploreFolder(*Path);
        else Error(TEXT("Cannot open the folder. Check access to the game's save directory."));
    };
    if(ActionButton(TEXT("Open save folder"),L,Y+433,158,30))OpenFolder(TEXT("SaveGames"));
    if(!bSaving&&ActionButton(TEXT("Open import folder"),L+272,Y+433,157,30))OpenFolder(TEXT("Import"));
    if(ActionButton(TEXT("Refresh"),L+168,Y+433,95,30))Action(TEXT("refresh"));
    Label(bBackToTitle?TEXT("Esc   Back to title"):County.Network.IsEmpty()?TEXT("Simulation paused"):TEXT("Multiplayer remains live"),
        L+438,Y+442,12,Muted,164);
    bClick=false;
}
