#if COUNTY_CAPTURE_SMOKE
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // -landSurveySmoke -surveyReplay <absolute .county file> [-surveyCamera X Z pitch heading]
    internal static class SurveyReplay
    {
        static readonly string[] Args=Environment.GetCommandLineArgs();
        static readonly int Index=Array.IndexOf(Args,"-surveyReplay");
        internal static bool Requested=>Index>=0;

        internal static IEnumerator Run(TerrainWorkshop workshop,Action<string> shot)
        {
            if(!Requested||Index+1>=Args.Length||!Path.IsPathFullyQualified(Args[Index+1])||
                !Args[Index+1].EndsWith(".county",StringComparison.OrdinalIgnoreCase)||!File.Exists(Args[Index+1]))
                throw new ArgumentException("Pass an existing .county archive to -surveyReplay.");
            int camera=Array.IndexOf(Args,"-surveyCamera");
            GameState view=null;
            if(camera>=0)
            {
                if(camera+4>=Args.Length)throw new ArgumentException("Expected -surveyCamera X Z pitch heading.");
                double Number(int offset)=>double.Parse(Args[camera+offset],CultureInfo.InvariantCulture);
                view=new GameState{focusX=Number(1),focusZ=Number(2),pitch=(float)Number(3),heading=(float)Number(4),range=8500};
            }
            return workshop.ReplaySurvey(Args[Index+1],view,shot);
        }
    }

    public sealed partial class TerrainWorkshop
    {
        internal IEnumerator ReplaySurvey(string path,GameState view,Action<string> shot)
        {
            LoadGame(new GameSaves.Entry{Path=path,Name="Survey replay"});
            if(!string.IsNullOrEmpty(saveError)||map?.IsProcedural!=true)
                throw new InvalidOperationException("Survey replay requires a generated world. "+saveError);
            session.SetSimulationSpeed(0);
            double paused=Clock.Seconds;
            framingRegion=false;
            if(view!=null)
            {
                if(!view.Valid(map.ExtentMetres))throw new ArgumentException("Invalid survey camera.");
                SetFocus(view.focusX,view.focusZ);
                pitch=view.pitch;
                heading=view.heading;
            }
            var site=focus;
            ToggleLandSurvey();
            PinSurvey(site);
            var overlay=tiles.SurveyOverlay;
            foreach(var use in new[]{LandUse.Housing,LandUse.Commerce})
            {
                surveyUse=use;
                int expected=-1,property=map.Suitability.At(site.X,site.Z).Score(use);
                foreach(var (mode,distance) in new[]{(SurveyMode.Combined,8500f),(SurveyMode.Combined,2451.63f),
                    (SurveyMode.Combined,880f),(SurveyMode.Combined,225f),(SurveyMode.Area,2451.63f),
                    (SurveyMode.Property,2451.63f),(SurveyMode.Combined,8500f)})
                {
                    surveyMode=mode;
                    range=distance;
                    // Allow terrain and building meshes to catch up with each camera change.
                    for(int i=0;i<24;i++)yield return null;
                    while(tiles.VisibleCount==0||!overlay.Ready||distance<=880&&(!overlay.LocalReady||overlay.DetailBlend<1))
                        yield return null;
                    if(Clock.Seconds!=paused||focus.X!=site.X||focus.Z!=site.Z||range!=distance)
                        throw new InvalidOperationException("Survey replay camera or simulation changed during capture.");
                    int score=overlay.AreaScore(site);
                    if(score<0||score>100||expected>=0&&score!=expected)
                        throw new InvalidOperationException($"{use} area changed from {expected} to {score} at {distance} m.");
                    expected=score;
                    if(!hasSurvey||surveyReading.Score(use)!=property)
                        throw new InvalidOperationException($"{use} pin disagrees with the live survey at {distance} m.");
                    Debug.Log($"Survey replay {use} {mode} at {distance} m: area {score}, property {surveyReading.Score(use)}.");
                    shot($"{use}-{mode}-{Mathf.RoundToInt(distance)}");
                }
            }
        }
    }
}
#endif
