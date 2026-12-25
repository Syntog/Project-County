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
    if(County.Network.StartsWith(TEXT("Guest")) || (!Save && !County.Network.IsEmpty()))
    {
        Message=County.Network.StartsWith(TEXT("Guest"))?
            TEXT("Only the host can save the shared game. Disconnect to open a local save."):
            TEXT("Disconnect before loading a different county.");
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
    if(bReplaceConfirm||bExitConfirm)return;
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
    auto Frame=[&](float Top,float H)
    {
        Box(X+4,Top+6,Width,H,FLinearColor(0,0,0,.25f));
        Box(X,Top,Width,H,Line);
        Box(X+1,Top+1,Width-2,H-2,Surface);
    };
    const bool bWriting=Link.Pending==TEXT("save") ||
        Queue.ContainsByPredicate([](const FCountyOrder& O){return O.Action==TEXT("save");});
    const bool bReading=Link.Pending==TEXT("load") ||
        Queue.ContainsByPredicate([](const FCountyOrder& O){return O.Action==TEXT("load");});
    if(bWriting||bReading)
    {
        const float Top=(ScreenH-134)*.5f;
        Frame(Top,134);
        Label(bWriting?TEXT("Saving game"):TEXT("Loading game"),L,Top+20,25,White);
        Label(Slot,L,Top+60,15,Accent,600);
        Label(bWriting?TEXT("Preparing terrain and water for the archive."):TEXT("Restoring terrain and simulation."),
            L,Top+89,14,Muted,600);
        bClick=false;
        return;
    }

    Frame(Y,Height);
    Icon(bSaving?TEXT("save"):TEXT("load"),L,Y+24,24,Accent);
    Label(bSaving?TEXT("Save game"):TEXT("Load game"),L+36,Y+17,28,White);
    if(Button(TEXT("Close"),X+532,Y+21,94,31)){CloseModal();return;}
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
        if(Button(TEXT("New save"),X+504,Y+70,122,34,true)||Press(EKeys::Enter))
        {
            Editing=0;
            Slot.TrimStartAndEndInline();
            if(Slot.IsEmpty())Slot=TEXT("County ")+FDateTime::Now().ToString(TEXT("%Y-%m-%d %H-%M-%S"));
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
        if(Button(bClassic?TEXT("Hide Unity originals"):TEXT("Show Unity originals"),L,Y+70,178,32,bClassic))
        {
            Page=0;
            Action(TEXT("unitysaves"));
        }
        Label(TEXT("Unity originals and imported files open read-only."),L+192,Y+79,13,Muted,410);
    }

    constexpr int32 PerPage=4;
    const int32 Pages=FMath::Max(1,(Rows.Num()+PerPage-1)/PerPage);
    if(Press(EKeys::MouseScrollUp)||Press(EKeys::PageUp))Page--;
    if(Press(EKeys::MouseScrollDown)||Press(EKeys::PageDown))Page++;
    if(Pages>1)
    {
        if(Button(TEXT("Previous"),X+392,Y+113,84,26))Page--;
        if(Button(TEXT("Next"),X+564,Y+113,62,26))Page++;
    }
    Page=FMath::Clamp(Page,0,Pages-1);
    if(Pages>1)Label(FString::Printf(TEXT("%d / %d"),Page+1,Pages),X+488,Y+119,12,Muted,72);
    Label(FString::Printf(TEXT("%s     /     %d"),bSaving?TEXT("NAMED SAVES"):TEXT("SAVED GAMES"),Rows.Num()),
        L,Y+120,12,Accent,350);
    if(Rows.IsEmpty())
        Label(bSaving?TEXT("Your named saves will appear here."):TEXT("No saved games yet. Choose Save or press F5 in the workshop."),
            L,Y+165,14,Muted,598);
    for(int32 I=0;I<PerPage&&Rows.IsValidIndex(Page*PerPage+I);I++)
    {
        const int32 Index=Rows[Page*PerPage+I];
        const FString& Entry=County.Saves[Index];
        const bool bBackup=Entry.StartsWith(TEXT("Previous: "));
        const bool bDamaged=Entry.StartsWith(TEXT("Unreadable: "));
        const float Top=Y+147+61*I;
        Box(L,Top,602,56,Well);
        if(bDamaged||bBackup||IsImport(Entry))Box(L,Top,3,56,bDamaged?Warning:Accent);
        Label(Entry,L+12,Top+6,16,bDamaged?Warning:White,467);
        if(County.SaveDetails.IsValidIndex(Index))
            Label(County.SaveDetails[Index],L+12,Top+30,13,Muted,470);
        if(bDamaged)
        {
            Label(TEXT("Try previous"),L+493,Top+20,13,Warning,104);
            continue;
        }
        if(Button(bSaving?TEXT("Overwrite"):IsImport(Entry)?TEXT("Import"):TEXT("Load"),L+492,Top+12,100,32,true))
        {
            Slot=Entry;
            Editing=0;
            if(!bSaving&&bBackToTitle)Action(TEXT("load"),TEXT(""),0,Slot);
            else {bReplaceConfirm=true;bOverwriteConfirm=bSaving;}
            return;
        }
    }
    const bool bNotice=ShowUntil>Elapsed&&!Message.IsEmpty();
    const TCHAR* Help=bSaving?TEXT("F5 saves to a separate quicksave slot."):
        TEXT("Previous copies stay available after an overwrite.");
    Label(bNotice?Message:FString(Help),L,Y+397,13,bNotice&&bFail?Warning:Muted,602);
    Box(L,Y+422,602,1,Line);
    auto OpenFolder=[&](const TCHAR* Child)
    {
        const FString Root=FPaths::ProjectSavedDir()/(bTest?TEXT("TestCounties"):TEXT("Counties"));
        const FString Path=FPaths::ConvertRelativePathToFull(Root/Child);
        if(IFileManager::Get().MakeDirectory(*Path,true))FPlatformProcess::ExploreFolder(*Path);
        else Error(TEXT("Cannot open the folder. Check access to the game's save directory."));
    };
    if(Button(TEXT("Open save folder"),L,Y+434,149,31))OpenFolder(TEXT("SaveGames"));
    if(Button(TEXT("Open import folder"),L+155,Y+434,160,31))OpenFolder(TEXT("Import"));
    if(Button(TEXT("Refresh"),L+321,Y+434,88,31))Action(TEXT("refresh"));
    Label(bBackToTitle?TEXT("Esc   Back to title"):County.Network.IsEmpty()?TEXT("Simulation paused"):TEXT("Multiplayer remains live"),
        L+432,Y+442,13,Muted,168);
    bClick=false;
}
