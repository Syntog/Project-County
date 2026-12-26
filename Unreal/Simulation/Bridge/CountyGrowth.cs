using System;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    static readonly int[] DistrictInk=[0x4bd4d4,0xfdbe5e,0xaa9dff,0x8ed76d,0xf897b6,0x69affb];
    static readonly int[] ProjectInk=[0xb9a1ff,0x4daeff,0xffc34b,0x5aee9d,0x3bbcbc,0xff7676];
    static int PressureInk(int count)=>count switch {0=>0x68a8d4,<4=>0x6bd7ac,<9=>0xffc95e,_=>0xff6c53};

    static string DistrictReading(TownSimulation.Town town,NeighborhoodPlan d,TownSimulation.NeighborhoodArea area)=>
        $"{town.Name} | N{d.id} | {area.developedAcres:N1} ac\n"+
        $"{d.homes+d.ruralHomes} buildings | {d.households} households\n"+
        $"{d.jobs} job-supported homes | {d.forecast} forecast\n"+
        $"{d.committed} queued | {d.pressure} lots needed\n"+
        $"Phase {d.minimumLot:0.##}-{d.maximumLot:0.##} ac | Target {d.lotAcres:0.##} ac\n"+
        $"{area.vacant} vacant | {area.planned} planned | {area.blocked} unavailable";

    static string ProjectReading(TownSimulation.Town town,SubdivisionPlan project,MapPoint point)
    {
        string text=$"{town.Name} | N{project.district} | Subdivision {project.id}\n"+
            $"{project.stage} | {project.occupied}/{project.capacity} lots occupied | {project.acres:N2} ac\n"+
            $"Survey range {project.minimumLot:0.##}-{project.maximumLot:0.##} ac | Target {project.lotAcres:0.##} ac";
        if(project.capacity>0)text+=$"\nAverage {project.acres/project.capacity:0.##} ac per lot";
        var lot=Array.Find(project.lots,l=>FarmPlotGeometry.Contains(l.Shape,point));
        if(lot==null)return text;
        string state=!project.Built?project.stage.ToString():lot.occupied?"Occupied":
            string.IsNullOrEmpty(lot.unavailable)?"Vacant":"Unavailable";
        text+=$"\nLot {lot.site.parcel.lotId} | {lot.acres:N2} ac | {state}";
        string reason=string.IsNullOrEmpty(lot.unavailable)?lot.exception:lot.unavailable;
        return string.IsNullOrEmpty(reason)?text:text+"\n"+reason;
    }

    string GrowthSurvey(Snapshot s,Window view,MapPoint point,string mode,bool readingOnly=false)
    {
        var current=Map.Towns.At(point);
        string report=null;
        int marks=0;
        double nearest=Math.Pow(Math.Max(12,s.span*.012),2);
        foreach(var town in Map.Towns.Towns.Values)
        {
            if(readingOnly && town!=current && mode is not ("arterials" or "widening"))continue;
            var limits=town.Limits;
            if(town!=current&&(limits.minX>view.East+600||limits.maxX<view.West-600||
                limits.minZ>view.North+600||limits.maxZ<view.South-600))continue;
            var city=town.Development;
            if(city==null)continue;
            if(mode is "pressure" or "neighborhoods")
            {
                foreach(var area in Map.Towns.NeighborhoodAreas(town))
                {
                    var d=city.districts.Find(a=>a.id==area.neighborhood);
                    if(d==null)continue;
                    if(area.Contains(point))report=DistrictReading(town,d,area);
                    if(readingOnly)continue;
                    var box=area.Bounds;
                    if(!Visible(box))continue;
                    int color=mode=="pressure"?PressureInk(d.pressure):DistrictInk[(d.id-1)%DistrictInk.Length];
                    DrawLand(area.Shape,color,s.shapes);
                    marks++;
                }
            }
            else if(mode is "subdivisions" or "streets")
            {
                foreach(var project in city.subdivisions)
                {
                    if(project.stage==SubdivisionStage.Deferred)continue;
                    if(project.Contains(point))report=ProjectReading(town,project,point);
                    if(readingOnly||mode=="streets"||!Visible(project.Bounds))continue;
                    marks++;
                    if(!project.Built||s.span>3200||project.lots.Length==0)
                        DrawLand(project.Shape,ProjectInk[(int)project.stage],s.shapes);
                    else foreach(var lot in project.lots)
                    {
                        if(!Visible(FarmPlotGeometry.Bounds(lot.Shape)))continue;
                        int color=lot.occupied?4:string.IsNullOrEmpty(lot.unavailable)?3:5;
                        DrawLand(lot.Shape,ProjectInk[color],s.shapes);
                    }
                }
            }
            else foreach(var corridor in city.corridors)
            {
                var line=corridor.line;
                bool open=corridor.stage==CorridorStage.Established;
                bool staged=open&&Map.Roads.Roads.TryGetValue(line.builtId,out var road)&&road.Road.stagedArterial;
                bool widen=mode=="widening";
                if(widen&&(line.type!=RoadType.Arterial||!(staged||corridor.stage==CorridorStage.Reserved)))continue;
                int color=widen?(open?0xf4eee0:0xffc34b):line.type==RoadType.Arterial?0xff755f:0x63e1ee;
                bool visible=false;
                foreach(var (a,b) in StreetLegs(line))
                {
                    double dx=b.X-a.X,dz=b.Z-a.Z;
                    double t=Math.Clamp(((point.X-a.X)*dx+(point.Z-a.Z)*dz)/Math.Max(.0001,dx*dx+dz*dz),0,1);
                    double x=a.X+t*dx-point.X,z=a.Z+t*dz-point.Z;
                    if(x*x+z*z<nearest)
                    {
                        nearest=x*x+z*z;
                        report=$"{town.Name} | {line.type} | {corridor.stage}\n{corridor.purpose}";
                        report+=line.width>0&&corridor.stage is CorridorStage.Established or CorridorStage.Reserved?
                            $"\n{line.width:N1} m corridor":"\nLong-range guidance only";
                    }
                    if(!readingOnly&&view.Crosses(a,b))
                    {
                        double width=Math.Max(4,s.span*.0016);
                        if(open || widen)
                            DrawStreetBand(view,s.shapes,a,b,width,color,widen?2*RoadProfile.ArterialSetback:0);
                        else
                        {
                            // Keep planned corridors visually distinct from roads already in use.
                            int pieces=Math.Clamp((int)Math.Round(Math.Sqrt(dx*dx+dz*dz)/(width*4)),1,18);
                            MapPoint At(double f)=>new(a.X+dx*f/pieces,a.Z+dz*f/pieces);
                            for(int piece=0;piece<pieces;piece++)
                                DrawStreetBand(view,s.shapes,At(piece),At(piece+.60),width*.76,color);
                        }
                        visible=true;
                    }
                }
                if(visible)marks++;
            }
        }
        if(report==null && current?.Development!=null && mode is "subdivisions" or "streets")
            foreach(var area in Map.Towns.NeighborhoodAreas(current))
                if(area.Contains(point)&&current.Development.districts.Find(d=>d.id==area.neighborhood) is {} district)
                    return DistrictReading(current,district,area);
        if(report!=null)return report;
        if(readingOnly)return mode is "arterials" or "widening"?"Point to a planned or existing corridor.":
            "Point to a developed district to read its lot sizes and housing demand.";
        string count=mode=="streets"?"Select a project to see lot details.":
            marks==0?"No matching plans in view.":$"{marks} in view. Select a colored area or route.";
        return current==null?count:$"{MunicipalReport(current)} | {count}";

        bool Visible(FarmBounds box)=>box.Left<=view.East&&box.Right>=view.West&&box.Bottom<=view.North&&box.Top>=view.South;
    }
}
