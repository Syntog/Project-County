using System;
using System.Linq;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // Use the rendered water surface, including local edits and flooding. The
    // Unreal water mesh already shades depth at 1, 3 and 15 metres.
    int[] DiagnosticColors(Snapshot s,string mode)
    {
        int n=s.grid;
        int[] pixels=new int[colors.Length];
        bool Wet(int index)=>water[index]>heights[index];
        for(int j=0;j<n;j++)
        for(int i=0;i<n;i++)
        {
            int at=j*n+i;
            pixels[at]=Blend(colors[at],0x858d80,.75);
            if(Wet(at))pixels[at]=Blend(0x65a59b,0x26546a,(water[at]-heights[at])/15);
            else if(mode=="shoreline"&&(i>0&&Wet(at-1)||i<n-1&&Wet(at+1)||j>0&&Wet(at-n)||j<n-1&&Wet(at+n)))
                pixels[at]=0xffdb68;
        }
        return pixels;
    }

    string PhaseAt(MapPoint point)
    {
        var city=Map.Jurisdictions.CityAt(point);
        if(city==null)return "Outside a municipal boundary. Point to a town to see its local development phase.";
        float phase=city.SettlementPhase(point);
        var lots=TownSimulation.AcreRange(phase);
        var town=Map.Towns.InArea(city.Id);
        return $"{city.Name} | Local phase {phase:P0} | Target lot {lots.x:N2} to {lots.y:N2} ac | "+
            (town==null?"Surveyed, unincorporated":$"{town.Stage} | {town.Residents:N0} residents");
    }

    string DiagnosticReport(Snapshot s,Window view,MapPoint point,string mode)
    {
        switch(mode)
        {
            case "phases":return PhaseAt(point);
            case "depth" or "shoreline":
            {
                float level=TerrainSession.SurfaceAt(Map,game.Water.Surfaces,point,true);
                float height=Map.Height(point);
                if(!float.IsFinite(level)||level<=height)return $"Dry land | {height:N1} m elevation";
                string source=Map.WaterKind(point.X,point.Z) switch {1=>"Sea",0=>"Surface water",_=>"Fresh water"};
                return $"{source} | {level-height:N2} m deep | {level:N2} m surface | {height:N2} m bed";
            }
            case "parcels":
            {
                AgricultureParcels(s,view,point);
                var farm=Map.Farms.At(point);
                if(farm!=null)return Inspect(point);
                return $"{s.farms:N0} farms | "+(s.span>45000?"Zoom in for parcel boundaries.":"Select a farm to see its operator and acreage.");
            }
            default:
            {
                var path=Map.Roads.Pick(point,(float)Math.Clamp(s.span*.012,6,60),out _);
                if(path==null)return $"{s.roads:N0} roads | Select a road to inspect its grade and structure.";
                return $"Road {path.Road.id} | {path.Profile.Name} | {path.Length:N0} m | "+
                    $"{path.GradePercent:F1}% grade | Structure {path.Road.structure}"+TrafficDescription(path.Road.id);
            }
        }
    }

    string TrafficDescription(int road)
    {
        foreach(var town in Map.Towns.Towns.Values)
        {
            if(!town.Roads.Contains(road))continue;
            var reading=Array.Find(Map.Towns.TrafficFor(town),t=>t.Road==road);
            if(reading==null)continue;
            return $"\n{reading.Surface} | {reading.Trips:N0} trips/day | Capacity {reading.Capacity:N0}"+
                $"\nForecast {reading.Forecast:N0} | {reading.Decision}"+
                (reading.ExtraWidth>0?$" | {reading.ExtraWidth} m added on the {(reading.Side<0?"left":"right")}":"");
        }
        return "";
    }

    string TrafficSurvey(Snapshot s,Window view,MapPoint point,bool readingOnly)
    {
        var selected=Map.Roads.Pick(point,(float)Math.Clamp(s.span*.012,8,60),out _);
        string description=selected==null?"":TrafficDescription(selected.Road.id);
        string report=description.Length==0?"Point to a road with a traffic estimate.":
            $"Road {selected.Road.id} | {selected.Profile.Name}"+description;
        if(readingOnly)return report;
        int limit=s.shapes.Count+18000;
        foreach(var town in Map.Towns.Towns.Values)
        foreach(var reading in Map.Towns.TrafficFor(town))
        {
            if(s.shapes.Count>=limit)return report;
            if(!Map.Roads.Roads.TryGetValue(reading.Road,out var path))continue;
            var bounds=path.LabCorridorBounds;
            if(bounds.Left>view.East||bounds.Right<view.West||bounds.Bottom>view.North||bounds.Top<view.South)continue;
            bool concern=reading.Trips>=reading.Capacity||reading.Decision is "Under review" or "Monitoring overload"||
                reading.Decision.StartsWith("Deferred")||reading.Decision.StartsWith("Land conflict");
            int color=concern?0xffc34b:0x336e93;
            double width=Math.Min(Math.Max(s.span*.0016,4),2*path.LandHalfWidth);
            int steps=path.Road.curved?Math.Clamp((int)Math.Ceiling(path.Length/12),2,160):1;
            var a=path.Stations[0].Point;
            for(int i=1;i<=steps;i++)
            {
                var b=path.At(path.Length*i/steps).Point;
                DrawStreetBand(view,s.shapes,a,b,width,color);
                a=b;
            }
            // Show the strip that was actually purchased on the chosen side.
            if(reading.ExtraWidth>0&&reading.Side!=0&&path.Length>16)
                DrawLand(TownSimulation.FrontStrip(path,reading.Side,8,path.Length-8,reading.ExtraWidth),0xf4eee0,s.shapes);
        }
        return report;
    }

    void RoadDiagnostic(Snapshot s,Window view,string mode)
    {
        int count=s.shapes.Count;
        double width=OverlayPixel(s)*(mode=="structures"?3.5:3);
        for(int i=0;i<count;i++)
        {
            var segment=s.shapes[i];
            if(segment.type is not ("road" or "bridge" or "tunnel"))continue;
            if(mode=="structures"&&segment.type=="road")continue;
            if(!view.Crosses(new(segment.x,segment.y),new(segment.x2,segment.y2),width*.5))continue;
            int ink=mode=="structures"?(segment.type=="bridge"?0x65deff:0xff9266):
                (RoadType)segment.depth switch
                {
                    RoadType.Interstate or RoadType.DividedHighway or RoadType.RegionalHighway=>0xff8b73,
                    RoadType.PavedCounty=>0xffe292,RoadType.Arterial=>0xffb268,RoadType.Collector=>0xa1c7ff,
                    RoadType.RuralGravel or RoadType.NarrowLane=>0xddb090,_=>0xf1f5fc
                };
            // Height=1 tells the draper to clear the engineered grade,
            // including bridge decks.
            s.shapes.Add(new Shape{type="stroke",x=segment.x,y=segment.y,z=segment.z,
                x2=segment.x2,y2=segment.y2,z2=segment.z2,height=1,width=width,color=ink,
                yaw=mode=="structures"?8:7});
        }
    }
}
