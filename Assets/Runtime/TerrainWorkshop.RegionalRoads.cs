using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        // Keep the draft and the active save intact until the complete network
        // can be handed to the main thread. Nothing from a cancelled task is installed.
        sealed class RegionalPlan
        {
            readonly CancellationTokenSource source=new();
            public readonly Task<TerrainMap> Work;
            public volatile float Progress;
            public volatile string Status="Checking settlements and river crossings…";

            public RegionalPlan(GeneratedWorld world)
            {
                var token=source.Token;
                Work=Task.Run(()=>FarmSimulation.BuildRegion(world,token,(amount,text)=>
                {
                    Progress=amount;
                    Status=text;
                }),token);
            }

            public void Dispose()
            {
                if(!Work.IsCompleted)source.Cancel();
                // The routing worker may still be checking its cancellation
                // token briefly after the player has gone back to setup.
                _=Work.ContinueWith(done=>{
                    if(done.IsFaulted)_=done.Exception;
                    source.Dispose();
                },CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
            }
        }

        RegionalPlan roadPlan;
        string roadPlanError;
        RoadNetwork pendingRoads;
        FarmRecord[] pendingFarms;

        void CancelRegionalPlan()
        {
            roadPlan?.Dispose();
            roadPlan=null;
            roadPlanError=null;
        }

        void UpdateRegionalPlan()
        {
            if(roadPlan==null||!roadPlan.Work.IsCompleted)return;
            var done=roadPlan.Work;
            CancelRegionalPlan();
            if(done.IsCanceled)return;
            if(done.IsFaulted||done.Result==null)
            {
                if(done.Exception!=null)Debug.LogException(done.Exception.GetBaseException());
                roadPlanError="Could not complete the rural survey.";
                return;
            }
            pendingFarms=done.Result.Farms.Export();
            CommitWorldPreview(done.Result.Roads);
        }

        void InstallPendingRoads()
        {
            if(pendingRoads==null)return;
            map.InstallRegionalRoads(pendingRoads);
            map.Farms.Replace(pendingFarms);
            pendingFarms=null;
            pendingRoads=null;
            overviewRoadsDirty=true;
        }

        void DrawRegionalPlan()
        {
            var e=Event.current;
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape)
            {
                e.Use();
                CancelRegionalPlan();
                return;
            }
            float w=Screen.width/uiScale,h=Screen.height/uiScale;
            Fill(new Rect(0,0,w,h),Ink);
            const float size=490;
            var shell=new Rect((w-1028)*.5f,(h-size-32)*.5f,1028,size+32);
            Frame(shell);
            var chart=new Rect(shell.x+16,shell.y+16,size,size);
            GUI.DrawTexture(chart,preview.Terrain);
            if(preview.World.States==null||showBorders)GUI.DrawTexture(chart,preview.Borders);
            if(showStates&&preview.StateBorders)GUI.DrawTexture(chart,preview.StateBorders);
            var start=StartLocation(preview);
            var chosen=new Vector2(chart.x+start.x*size,chart.yMax-start.y*size);
            foreach(var marker in preview.Cities)
            {
                if(!marker.Area.IsCountySeat||preview.World.States!=null&&!showCities)continue;
                var at=new Vector2(chart.x+marker.Center.x*size,chart.yMax-marker.Center.y*size);
                SiteSymbol(at,preview.World.Recipe.counties>48?3:6,true);
            }
            float pulse=12+Mathf.PingPong(Time.unscaledTime*8,6);
            Fill(new Rect(chosen.x-pulse,chosen.y-pulse,2*pulse,2*pulse),new Color(1,.78f,.24f,.38f),pulse);
            Fill(new Rect(chosen.x-10,chosen.y-10,20,20),Ink,10);
            Fill(new Rect(chosen.x-7,chosen.y-7,14,14),Accent,7);
            Fill(new Rect(chosen.x-3,chosen.y-3,6,6),Ink,3);
            Outline(chart,Border);
            float x=chart.xMax+40,y=chart.y+30;
            const int width=442;
            Glyph(new Rect(x,y,32,32),"crest",Accent);
            Text(new Rect(x+44,y,width-44,32),"NEW WORLD   /   "+draft.TypeName.ToUpperInvariant(),15,Accent,bold:true);
            Text(new Rect(x,y+52,width,50),roadPlanError==null?"Building roads and farms":"Survey interrupted",30,Paper,bold:true);
            Text(new Rect(x,y+105,width,24),draft.Code,TextWidth(draft.Code,16)>width?13:16,Muted);
            Fill(new Rect(x,y+159,width,1),Line);
            if(roadPlanError==null)
            {
                float fraction=Mathf.Clamp01(roadPlan.Progress);
                string status=roadPlan.Status;
                Text(new Rect(x,y+186,width-56,35),status,16,Paper);
                Text(new Rect(x+width-54,y+186,54,35),$"{Mathf.FloorToInt(fraction*100)}%",18,Accent,TextAnchor.MiddleRight,true);
                Fill(new Rect(x,y+229,width,7),Well,3);
                Fill(new Rect(x,y+229,width*fraction,7),Accent,3);
                Text(new Rect(x,y+251,width,28),$"{preview.Cities.Count} settlement sites   ·   {preview.World.Recipe.counties} county seats",16,Muted);
                Text(new Rect(x,y+317,width,26),"Gravel lanes link outlying farms to public roads.",16,Paper);
                Text(new Rect(x,y+343,width,26),"Open Farms to visit a holding and inspect its fields.",15,Muted);
            }
            else
            {
                Text(new Rect(x,y+200,width,32),roadPlanError,18,Warm,bold:true);
                Text(new Rect(x,y+239,width,27),"Go back to retry or choose No roads.",16,Paper);
                if(map!=null)Text(new Rect(x,y+266,width,27),"Your current world is unchanged.",16,Muted);
            }
            if(SetupButton(new Rect(x,y+398,186,40),"Back to setup"))CancelRegionalPlan();
            Text(new Rect(x+200,y+398,width-200,40),previewStart?.Name??"Starting view",15,Warm,TextAnchor.MiddleRight,true);
        }
    }
}
