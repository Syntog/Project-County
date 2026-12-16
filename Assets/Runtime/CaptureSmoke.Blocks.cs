#if COUNTY_CAPTURE_SMOKE
using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class CaptureSmoke
    {
        static IEnumerator BlockSmoke(TerrainWorkshop workshop,Action<string,bool,Vector2?> shot)
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var type=typeof(TerrainWorkshop);
            T Read<T>(string name)=>(T)type.GetField(name,flags).GetValue(workshop);
            void Write(string name,object value)=>type.GetField(name,flags).SetValue(workshop,value);
            void Call(string name,params object[] args)=>type.GetMethod(name,flags).Invoke(workshop,args);

            Write("openWorkshop",true);
            while(Read<TerrainMap>("map")==null)yield return null;
            var map=Read<TerrainMap>("map");
            var session=Read<TerrainSession>("session");
            session.SetSimulationSpeed(0);
            int fixture=Array.IndexOf(Environment.GetCommandLineArgs(),"-large")>=0?2:
                Array.IndexOf(Environment.GetCommandLineArgs(),"-curved")>=0?1:3;
            var center=BlockPlanningCheck.SetUp(map,fixture);
            Call("SetFocus",center.X,center.Z);
            Write("range",fixture==2?935f:fixture==1?610f:790f);
            Write("pitch",90f);Write("heading",0f);
            Write("selectedBlockPoint",center);
            Call("TogglePlanning",2);
            int frames=0;
            var sim=map.Towns;
            while(!sim.CurrentBlocks||sim.Blocks.Count!=1||!sim.Blocks[0].Ready)
            {
                if(++frames>900)throw new InvalidOperationException("Planner did not finish.");
                yield return null;
            }
            var block=sim.Blocks[0];
            Debug.Log($"Planned {block.Lots.Count} lots in {frames} frames.");
            if(block.Lots.Count<3)throw new InvalidOperationException("No usable block plan.");
            Call("TogglePlanning",1);
            for(int i=0;i<90;i++)yield return null;
            string name=fixture==2?"large":fixture==1?"curved":"deep";
            shot("block-"+name,false,null);
            var homes=block.Lots.ConvertAll(l=>l.home);
            sim.Receive(new TownRecord{id=1,x=center.X,z=center.Z,roads=new[]{1,2,3,4},homes=homes.ToArray()});
            Call("TogglePlanning",1);Call("TogglePlanning",2);
            for(int i=0;i<150;i++)yield return null;
            shot("block-"+name+"-built",false,null);
        }
    }
}
#endif
