#if COUNTY_CAPTURE_SMOKE
using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class CaptureSmoke
    {
        static IEnumerator LabSmoke(TerrainWorkshop workshop,RenderTexture target,Action<string,bool,Vector2?> shot)
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var type=typeof(TerrainWorkshop);
            T Read<T>(string name)=>(T)type.GetField(name,flags).GetValue(workshop);
            void Write(string name,object value)=>type.GetField(name,flags).SetValue(workshop,value);
            object Call(string name,params object[] args)=>type.GetMethod(name,flags).Invoke(workshop,args);
            static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
            void Click(float x,float y)
            {
                var p=new Vector2(x,y);
                Check((bool)Call("OnFixedInterface",p),"Unprotected Lab control.");
                PaintHud(workshop,target,p*Read<float>("uiScale"));
                Call("Layout");
            }
            TownSimulation.Block Visible()
            {
                var trial=type.GetProperty("LabVisible",flags).GetValue(workshop);
                return (TownSimulation.Block)trial?.GetType().GetField("Block",flags).GetValue(trial);
            }
            BlockLabSettings Settings()=>Read<BlockLabSettings>("labSettings");
            Write("openWorkshop",true);
            while(Read<TerrainMap>("map")==null)yield return null;
            var map=Read<TerrainMap>("map");
            var session=Read<TerrainSession>("session");
            session.SetSimulationSpeed(0);
            bool curved=Array.IndexOf(Environment.GetCommandLineArgs(),"-curved")>=0;
            var center=BlockPlanningCheck.SetUp(map,curved?1:3);
            var sim=map.Towns;
            while(!sim.StepNetwork()){}
            var source=sim.Blocks.Single();
            int revision=source.Revision;
            bool ready=source.Ready;
            Call("SetFocus",center.X,center.Z);
            Write("range",1100f);Write("pitch",90f);Write("heading",0f);
            Write("selectedBlockPoint",center);
            for(int i=0;i<45;i++)yield return null;
            session.SetSimulationSpeed(3);
            Click(Read<Rect>("menuButton").center.x,20);
            var menu=Read<Rect>("optionsPanel");
            Click(menu.center.x,menu.yMax-17);
            Check(Read<bool>("debugMenu"),"Debug menu missing.");
            shot("lab-menu",false,null);
            Click(menu.center.x,menu.y+114);
            Check(Read<bool>("debugOptions"),"Report options missing.");
            shot("lab-report",false,null);
            var middle=Read<Rect>("banner").width*.5f;
            ClickReportCancel();
            Check(!Read<bool>("debugOptions"),"Report did not close.");
            Click(Read<Rect>("menuButton").center.x,20);
            Click(menu.center.x,menu.yMax-17);
            Click(menu.center.x,menu.y+50);
            Check(Read<bool>("labOpen")&&session.SimulationSpeed==0,"Failed to open and pause.");
            Check(Read<TownSimulation.Block>("labSource")==source,"Selection lost.");
            var panel=Read<Rect>("labPanel");
            float x=panel.x+16,y=panel.y+172;
            void Tab(int index)=>Click(x+42+85*index,panel.y+140);
            while(Visible()==null)yield return null;
            Check(Visible()!=source&&Visible().Lots.Count>=3,"No usable preview.");
            var initial=Visible();
            Click(x+55,panel.yMax-64);
            Click(x+292,y+14);
            Check(!Settings().autoAcres,"Manual switch failed.");
            Click(x+215,y+77);
            Check(Settings().acres!=2,"Area slider failed.");
            Click(x+197,y+185);
            Check(Settings().setback>100,"Setback slider failed.");
            Click(x+186,y+338);
            Check(Settings().seed==2,"Seed did not advance.");
            while(Visible()==null)yield return null;
            for(int i=0;i<65;i++)yield return null;
            var current=Visible();
            Check(current.Lots.Count>0,"No manual proposals.");
            shot("lab-plan",false,null);
            Click(x+167,panel.yMax-64);
            Check(Visible()==initial,"A comparison moved.");
            Click(x+293,panel.yMax-64);
            Check(Visible()==current,"B comparison moved.");
            Tab(1);
            Click(x+52,y+72);
            while(Visible()==null)yield return null;
            Check(Settings().excludedRoads.SequenceEqual(new[]{1})&&Visible().Lots.All(l=>l.home.parcel.roadId!=1),"Road exclusion ignored.");
            shot("lab-roads",false,null);
            Click(x+48,panel.yMax-125);
            while(Visible()==null)yield return null;
            Check(Settings().excludedRoads.Length==0,"Allow all failed.");
            float start=Read<Rect>("banner").width-622;
            Click(start+132,19);Tab(2);
            shot("lab-checks",false,null);
            Click(start+220,19);Tab(0);
            var view=Read<TownView>("townView");
            while(view.LabHousesBuilt<Visible().Lots.Count)yield return null;
            for(int i=0;i<15;i++)yield return null;
            shot("lab-houses",false,null);
            Tab(3);
            Write("labName",curved?"Country bend":"Deep block");
            Click(x+58,y+87);
            var preset=BlockLabFiles.List().First();
            Check(preset.StartsWith("Preset"),"Preset was not saved.");
            Click(x+247,y+87);
            string file=BlockLabFiles.List().First();
            Check(file.StartsWith("Report"),"Report was not saved.");
            shot("lab-files",false,null);
            string snapshot=JsonUtility.ToJson(Settings());
            foreach(string name in new[]{preset,file})
            {
                var settings=BlockLabFiles.Load(name,out string key);
                Check(key==source.Face.Key.ToString("X8")&&JsonUtility.ToJson(settings)==snapshot,"File round trip failed.");
            }
            string json=BlockLabFiles.PresetJson(Settings());
            foreach(string bad in new[]{"{}",json.Replace("schemaVersion\": 1","schemaVersion\": 0"),json.Replace("acres\": ","acres\": -")})
            {
                try {BlockLabFiles.Parse(bad,out _);throw new InvalidOperationException("Imported invalid settings.");}
                catch(InvalidDataException){}
            }
            Write("labSettings",new BlockLabSettings());
            Click(x+60,y+253);
            Check(Read<int>("labTab")==0&&JsonUtility.ToJson(Settings())==snapshot,"Import click failed.");
            while(Visible()==null||view.LabHousesBuilt<Visible().Lots.Count)yield return null;
            var docs=Path.Combine(BlockLabFiles.Folder,"captures-"+Guid.NewGuid().ToString("N"));
            var capture=new WorkshopCapture(CaptureBuild.Current(),docs);
            Write("capture",capture);
            Click(start+428,19);
            yield return null;yield return null;
            while(capture.Busy)yield return null;
            var zip=Directory.GetFiles(docs,"*.zip",SearchOption.AllDirectories).Single();
            using(var archive=ZipFile.OpenRead(zip))
            {
                Check(archive.GetEntry("map-save.json")==null,"Capture included unsolicited world.");
                using var reader=new StreamReader(archive.GetEntry("block-lab.json").Open());
                Check(JsonUtility.ToJson(BlockLabFiles.Parse(reader.ReadToEnd(),out _))==snapshot,"Debug ZIP dropped settings.");
            }
            Click(start+574,18);
            Check(!Read<bool>("labOpen")&&session.SimulationSpeed==3&&view.LabHousesBuilt==0,"Lab exit did not restore play.");
            Check(ready==source.Ready&&source.Revision==revision&&source.Lots.Count==0&&!sim.ClaimsIn(source.Face.Box).Any(),
                "Preview mutated the live block.");
            Debug.Log("Verified Lab UI, pinned comparison, previews, presets, debug ZIP and clean exit.");
            void ClickReportCancel()
            {
                float scale=Read<float>("uiScale");
                PaintHud(workshop,target,new Vector2(middle+14,Screen.height/scale*.5f+120)*scale);
                Call("Layout");
            }
        }
    }
}
#endif
