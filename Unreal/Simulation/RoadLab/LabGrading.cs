using System;
using Lab=RoadLab.Tuning;

namespace ProjectCounty.Foundation;

public sealed partial class RoadNetwork
{
    // A kilometer-long neighborhood street can pass over more than one
    // hill. Use a vertical alignment on the same horizontal centerline.
    // Preserve both tie-in elevations, the dense local-road stations, and
    // the normal max grade, cut, fill and junction checks on the result.
    static Path FitLabProfile(TerrainMap map,Path basis)
    {
        var road=basis.Road;
        int steps=Math.Clamp((int)Math.Ceiling(basis.Length/54),2,255);
        float spacing=basis.Length/steps;
        float rise=spacing*.0096f*Math.Min(Lab.F("gradeLimit"),basis.Profile.RecommendedGrade+1);
        if(Math.Abs(road.y1-road.y0)>=rise*steps)return basis;
        var profile=new float[steps+1];
        profile[0]=road.y0;
        profile[steps]=road.y1;
        for(int i=1;i<steps;i++)
        {
            var s=basis.At(i*spacing);
            profile[i]=map.GroundHeight(s.Point)+.45f;
        }
        // Ease grade breaks, then project the profile into the slope
        // limit from both directions. Never change the two anchor heights.
        float previous=profile[0];
        for(int i=1;i<steps;i++)
        {
            float actual=profile[i];
            profile[i]=.25f*(previous+profile[i+1])+actual*.5f;
            previous=actual;
            profile[i]=Math.Clamp(profile[i],profile[i-1]-rise,profile[i-1]+rise);
        }
        for(int i=steps-1;i>0;i--)
            profile[i]=Math.Clamp(profile[i],profile[i+1]-rise,profile[i+1]+rise);
        road.groundProfile=profile;
        road.labGraded=true;
        return new Path(road);
    }
}
