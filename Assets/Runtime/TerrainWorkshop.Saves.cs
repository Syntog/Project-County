using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        enum SaveMenu { Closed, Save, Load }
        SaveMenu saveMenu;
        int? menuSpeed;
        GameSaves saves;
        List<GameSaves.Entry> saveList;
        GameSaves.Entry confirmSave,pendingLoad;
        Vector2 saveScroll;
        string saveName="",saveError="";
        bool focusSaveName;
        (string name,GameSaves.Entry target,bool quick)? saveRequest;
        int? savePreparationSpeed;
        Task saveJob;
        GUIStyle saveLabel,saveNote,saveErrorStyle,saveStatus;

        bool HandleSaveShortcuts()
        {
            if(saveRequest.HasValue&&saveMenu!=SaveMenu.Closed)return true;
            if(saveMenu!=SaveMenu.Closed)
            {
                if(Input.GetKeyDown(KeyCode.Escape))
                {
                    if(confirmSave!=null)confirmSave=null;
                    else CloseSaveMenu();
                }
                return true;
            }
            if(debugOptions||uiTextFocused||editingHeightText)return false;
            bool ctrl=Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.RightControl);
            if(ctrl&&Input.GetKeyDown(KeyCode.L))OpenSaveMenu(SaveMenu.Load);
            else if(tiles!=null&&ctrl&&Input.GetKeyDown(KeyCode.S))OpenSaveMenu(SaveMenu.Save);
            else if(tiles!=null&&Input.GetKeyDown(KeyCode.F5))SaveGame(quick:true);
            else return false;
            return true;
        }

        void OpenSaveMenu(SaveMenu mode)
        {
            if(saveRequest.HasValue){Notify("A save is in progress");return;}
            if(session?.IsGuest==true){Notify("Only the host can save or load the shared game");return;}
            if(tiles!=null)
            {
                FinishStroke();
                if(!session.IsHost)
                {
                    // Browsing is temporary. Keep the player's actual session speed in the save.
                    menuSpeed=Clock.Speed;
                    Clock.SetSpeed(0);
                }
                ring.enabled=false;
                HideRoadPreview();
                waterView.Marker(default,origin,0,0,false);
            }
            saveMenu=mode;
            confirmSave=null;
            saveName=saveError="";
            saveScroll=Vector2.zero;
            focusSaveName=mode==SaveMenu.Save;
            RefreshSaves();
        }

        void RefreshSaves()
        {
            saveError="";
            try
            {
                saveList=saves.List();
                if(saveMenu==SaveMenu.Save)saveList.RemoveAll(row=>!row.CanOverwrite);
            }
            catch(Exception error)
            {
                saveList=new List<GameSaves.Entry>();
                ReportSaveError("Could not list saves",error);
            }
        }

        void CloseSaveMenu()
        {
            if(menuSpeed.HasValue)Clock.SetSpeed(menuSpeed.Value);
            menuSpeed=null;
            saveMenu=SaveMenu.Closed;
            confirmSave=pendingLoad=null;
            saveList=null;
            focusSaveName=editingHeightText=uiTextFocused=false;
            GUIUtility.keyboardControl=0;
        }

        void SaveGame(GameSaves.Entry target=null,bool quick=false)
        {
            if(session.IsGuest){Notify("Only the host can save the shared game");return;}
            if(saveRequest.HasValue)return;
            FinishStroke();
            session.CloseStroke();
            string name=target?.Name??saveName.Trim();
            if(name.Length==0)name=(map.World?.Recipe.TypeName??"Cedar Coast")+" · "+DateTime.Now.ToString("MMM d, HH:mm:ss");
            saveError="";
            savePreparationSpeed=Clock.Speed;
            Clock.SetSpeed(0);
            saveRequest=(name,target,quick);
            if(quick)Notify("Preparing quicksave…");
        }

        void UpdateSave()
        {
            if(!saveRequest.HasValue)return;
            var (name,target,quick)=saveRequest.Value;
            try
            {
                if(saveJob==null)
                {
                    if(!water.SaveTerrainReady)return;
                    var game=new GameState{seconds=Clock.Seconds,speed=menuSpeed??savePreparationSpeed.Value,resumeSpeed=previousSpeed,
                        focusX=focus.X,focusZ=focus.Z,
                        range=range,heading=heading,pitch=pitch,framingRegion=framingRegion,contours=contours,
                        boundaries=boundaries.Visible,roadOverlay=roadOverlay,streetPlanOverlay=streetPlanOverlay,farmOverlay=farmOverlay,
                        stateLines=boundaries.StateLines,settlementLines=boundaries.SettlementLines,
                        cityPhases=cityPhases.enabled,showFertility=map.IsProcedural&&showFertility,structureOverlay=structureOverlay,
                        waterDepthOverlay=waterDepthOverlay,shorelineOverlay=shorelineOverlay,
                        planningMask=planningMask,legendIndex=legendIndex,growthMask=growthMask,growthLegend=growthLegend};
                    saveJob=water.WriteSave(saves.PrepareWrite(map,game,name,target,quick));
                    EndSavePreparation();
                    if(quick)Notify("Writing quicksave…");
                    return;
                }
                if(!saveJob.IsCompleted)return;
                saveJob.GetAwaiter().GetResult();
                session.RecordDebugAction(quick?"Game quicksaved":"Game saved");
                if(!quick)CloseSaveMenu();
                Notify(quick?"Quicksave complete":"Saved · "+name);
            }
            catch(Exception error)
            {
                EndSavePreparation();
                ReportSaveError("Save failed",error);
            }
            saveRequest=null;
            saveJob=null;
        }

        void EndSavePreparation()
        {
            if(!savePreparationSpeed.HasValue)return;
            Clock.SetSpeed(savePreparationSpeed.Value);
            savePreparationSpeed=null;
        }

        void LoadGame(GameSaves.Entry entry)
        {
            if(session?.IsGuest==true){Notify("Only the host can load the shared game");return;}
            try
            {
                // Parse and validate before leaving the title screen or replacing the active game.
                var file=saves.Read(entry,map);
                if(tiles==null)
                {
                    pendingWorld=file.validatedWorld;
                    EnterWorkshop();
                }
                FinishStroke();
                session.LoadSave(file);
                menuSpeed=null;
                var game=file.game;
                previousSpeed=game?.resumeSpeed??1;
                focus=game==null?map.StartingPoint:new MapPoint(game.focusX,game.focusZ);
                previousFocus=new MapPoint(double.NaN,double.NaN);
                range=game?.range??5400;
                heading=game?.heading??-8;
                pitch=game?.pitch??54;
                framingRegion=game?.framingRegion??false;
                contours=game?.contours??false;
                boundaries.Visible=game?.boundaries??true;
                boundaries.StateLines=game?.stateLines??true;
                boundaries.SettlementLines=game?.settlementLines??true;
                inspectedState=null;
                roadOverlay=game?.roadOverlay??false;
                streetPlanOverlay=game?.streetPlanOverlay??false;
                farmOverlay=game?.farmOverlay??false;
                cityPhases.enabled=game?.cityPhases??false;
                showFertility=map.IsProcedural&&game?.showFertility==true;
                tiles.Fertility=SoilVisible;
                structureOverlay=game?.structureOverlay??false;
                waterDepthOverlay=game?.waterDepthOverlay??false;
                shorelineOverlay=game?.shorelineOverlay??false;
                planningMask=game?.planningMask??0;
                legendIndex=game?.legendIndex??0;
                growthMask=game?.growthMask??0;
                growthLegend=game?.growthLegend??0;
                CollapseTools();
                cancelingRoad=false;
                CloseMenus();
                boundaries.Select(null);
                townListScroll=areaScroll=Vector2.zero;
                currentCounty=currentCity=null;
                hoverOnMap=false;
                hoveredFarm=null;
                hoverDirty=true;
                UpdateCamera();
                CloseSaveMenu();
                Notify("Loaded · "+entry.Name);
            }
            catch(Exception error){ReportSaveError("Load failed",error);}
        }

        void ReportSaveError(string actionName,Exception error)
        {
            confirmSave=null;
            string reason=error switch {
                FileNotFoundException=>"File missing. Refresh the list.",
                UnauthorizedAccessException=>"Check access to the save folder.",
                InvalidDataException or ArgumentException when actionName=="Load failed"=>
                    "Damaged or incompatible file. Try a previous copy.",
                IOException=>"Check disk space and access to the save folder.",
                _=>error.Message
            };
            saveError=actionName+" · "+reason;
            if(saveMenu==SaveMenu.Closed)Notify(saveError);
            Debug.LogWarning(actionName+" · "+error);
        }

        void DrawSaveMenu()
        {
            saveLabel??=new GUIStyle(Skin(16,Color.white,true)){clipping=TextClipping.Clip,richText=false};
            saveNote??=new GUIStyle(Skin(13,Muted)){clipping=TextClipping.Clip};
            saveErrorStyle??=new GUIStyle(Skin(13,Warm)){clipping=TextClipping.Clip,richText=false};
            saveStatus??=new GUIStyle(caption){alignment=TextAnchor.MiddleRight};
            float scale=Mathf.Min(Mathf.Max(1,Screen.height/1080f),Screen.width/820f,Screen.height/590f);
            float w=Screen.width/scale,h=Screen.height/scale;
            Matrix4x4 previous=GUI.matrix;
            GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1))*previous;
            Color color=GUI.color;
            GUI.color=new Color(.02f,.05f,.07f,.64f);
            GUI.DrawTexture(new Rect(0,0,w,h),Texture2D.whiteTexture);
            GUI.color=color;
            bool saving=saveMenu==SaveMenu.Save;
            float width=650,height=confirmSave!=null?222:482;
            var box=new Rect((w-width)*.5f,(h-height)*.5f,width,height);
            Frame(box);
            GUI.BeginGroup(box);
            if(saveRequest.HasValue)
            {
                GUI.Label(new Rect(24,18,600,42),"Saving game",title);
                GUI.Label(new Rect(26,72,596,28),saveJob==null?"Preparing terrain and water…":"Writing the save archive…",body);
            }
            else if(confirmSave!=null)DrawSaveConfirmation(saving);
            else DrawSaveList(saving);
            GUI.EndGroup();
            GUI.matrix=previous;
        }

        void DrawSaveConfirmation(bool saving)
        {
            GUI.Label(new Rect(24,18,600,42),saving?"Overwrite game?":"Load game?",title);
            GUI.Label(new Rect(26,68,596,23),confirmSave.Name,saveLabel);
            GUI.Label(new Rect(26,95,596,24),confirmSave.Saved.ToLocalTime().ToString("MMM d, yyyy   HH:mm:ss"),saveNote);
            GUI.Label(new Rect(26,124,596,23),saving?"The previous copy will remain available in Load game.":
                session.IsHost?"This will replace the shared map for everyone. Unsaved changes will be lost.":
                "This will replace the current game. Unsaved changes will be lost.",body);
            if(GUI.Button(new Rect(383,166,105,32),"Cancel",action))confirmSave=null;
            else if(GUI.Button(new Rect(498,166,126,32),saving?"Overwrite":"Load game",activeAction))
            {
                if(saving)SaveGame(confirmSave);
                else pendingLoad=confirmSave;
            }
        }

        void DrawSaveList(bool saving)
        {
            GUI.Label(new Rect(22,15,360,43),saving?"Save game":"Load game",title);
            bool close=GUI.Button(new Rect(532,21,94,31),"Close",action);
            bool create=false;
            if(saving)
            {
                GUI.SetNextControlName("save-name");
                saveName=GUI.TextField(new Rect(24,72,470,32),saveName,GameSaves.NameLimit,field);
                if(focusSaveName){GUI.FocusControl("save-name");focusSaveName=false;}
                if(saveName.Length==0)GUI.Label(new Rect(32,77,452,23),"Name this save or use the current date and time",saveNote);
                create=GUI.Button(new Rect(504,72,122,32),"New save",activeAction);
                var key=Event.current;
                if(key.type==EventType.KeyDown&&key.keyCode is KeyCode.Return or KeyCode.KeypadEnter)
                {create=true;key.Use();}
            }
            float top=saving?152:100;
            GUI.Label(new Rect(24,top-32,380,21),saving?"NAMED SAVES":"SAVED GAMES",caption);
            if(saveList.Count>1)GUI.Label(new Rect(516,top-32,110,21),"NEWEST FIRST",saveStatus);
            var list=new Rect(24,top,602,399-top);
            GameSaves.Entry chosen=null;
            if(saveList.Count==0)
                GUI.Label(new Rect(24,top+10,600,24),saving?"Your named saves will appear here.":
                    "No saved games yet. Enter the workshop and choose Save or press F5.",body);
            else
            {
                const float stride=62;
                float rowWidth=list.width-(saveList.Count*stride>list.height?18:0);
                saveScroll=GUI.BeginScrollView(list,saveScroll,new Rect(0,0,rowWidth,saveList.Count*stride));
                for(int i=0;i<saveList.Count;i++)
                {
                    float y=i*stride;
                    if(y+stride<saveScroll.y||y>saveScroll.y+list.height)continue;
                    var row=saveList[i];
                    Fill(new Rect(0,y,rowWidth,56),Hover);
                    GUI.Label(new Rect(11,y+5,rowWidth-(row.Backup?226:122),23),row.Name,saveLabel);
                    GUI.Label(new Rect(11,y+30,rowWidth-135,21),row.Unreadable?row.Details:
                        row.Saved.ToLocalTime().ToString("MMM d, yyyy   HH:mm:ss")+"     ·     "+row.Details,saveNote);
                    if(row.Backup)GUI.Label(new Rect(rowWidth-207,y+7,105,22),"Previous copy",saveErrorStyle);
                    if(!row.Unreadable&&GUI.Button(new Rect(rowWidth-97,y+12,86,32),saving?"Overwrite":"Load",activeAction))
                        chosen=row;
                }
                GUI.EndScrollView();
            }
            if(!string.IsNullOrEmpty(saveError))GUI.Label(new Rect(24,401,604,23),saveError,saveErrorStyle);
            else GUI.Label(new Rect(24,401,602,23),saving?"F5 saves to a separate quicksave slot.":
                "Only saves made with this build can be loaded.",saveNote);
            if(GUI.Button(new Rect(24,433,158,30),"Open save folder",action))
            {
                try
                {
                    Directory.CreateDirectory(saves.Folder);
                    Application.OpenURL(new Uri(saves.Folder).AbsoluteUri);
                }
                catch(Exception error){ReportSaveError("Cannot open folder",error);}
            }
            if(GUI.Button(new Rect(192,433,95,30),"Refresh",action))RefreshSaves();
            GUI.Label(new Rect(301,436,325,23),tiles==null?"Esc   Back to title":
                session.IsHost?"Multiplayer remains live":"Simulation paused",saveStatus);
            if(close)CloseSaveMenu();
            else if(create)SaveGame();
            else if(chosen!=null)
            {
                if(tiles==null)pendingLoad=chosen;
                else confirmSave=chosen;
            }
        }
    }
}
