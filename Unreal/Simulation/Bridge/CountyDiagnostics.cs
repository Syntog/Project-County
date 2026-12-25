using System;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // Use the rendered water surface, including local edits and flooding. The
    // Unreal water mesh already shades depth at 1, 3 and 15 metres.
    int[] DiagnosticColors(Window view,Snapshot s,string mode)
    {
        int n=s.grid;
        int[] pixels=new int[colors.Length];
        bool Wet(int index)=>water[index]>heights[index];
        for(int j=0;j<n;j++)
        for(int i=0;i<n;i++)
        {
            int at=j*n+i;
            pixels[at]=Blend(colors[at],0x858d80,.75);
            if(mode=="phases")
            {
                var point=Bound(new(view.West+s.span*i/(n-1),view.South+s.span*j/(n-1)));
                var city=Map.Jurisdictions.CityAt(point);
                if(city==null)continue;
                float phase=Math.Clamp(city.SettlementPhase(point),0,1)*4;
                int stop=Math.Min((int)phase,3);
                pixels[at]=Blend(ScoreRamp[stop],ScoreRamp[stop+1],phase-stop);
            }
            else if(Wet(at))pixels[at]=Blend(0x65a59b,0x26546a,(water[at]-heights[at])/15);
            else if(mode=="shoreline"&&(i>0&&Wet(at-1)||i<n-1&&Wet(at+1)||j>0&&Wet(at-n)||j<n-1&&Wet(at+n)))
                pixels[at]=0xffdb68;
        }
        return pixels;
    }

    string DiagnosticReport(Snapshot s,Window view,MapPoint point,string mode)
    {
        switch(mode)
        {
            case "phases":
            {
                var city=Map.Jurisdictions.CityAt(point);
                if(city==null)return "Outside a municipal boundary. Select a town to see its local development phase.";
                float phase=city.SettlementPhase(point);
                var lots=TownSimulation.AcreRange(phase);
                var town=Map.Towns.InArea(city.Id);
                return $"{city.Name} | Local phase {phase:P0} | Target lot {lots.x:N2} to {lots.y:N2} ac | "+
                    (town==null?"Surveyed, unincorporated":$"{town.Stage} | {town.Residents:N0} residents");
            }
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
                if(s.span<=45000)
                foreach(var plot in Map.Farms.PlotsIn(view.West,view.South,view.East,view.North))
                {
                    int color=(int)(Hash(plot.Owner.Id,113)&0xffffff);
                    DrawLand(plot.Paths,Blend(color,0xd3d78c,.36),s.shapes);
                }
                var farm=Map.Farms.At(point);
                if(farm!=null)return Inspect(point);
                return $"{s.farms:N0} farms | "+(s.span>45000?"Zoom in for parcel boundaries.":"Select a farm to see its operator and acreage.");
            }
            default:
            {
                var path=Map.Roads.Pick(point,(float)Math.Clamp(s.span*.012,6,60),out _);
                if(path==null)return $"{s.roads:N0} roads | Select a road to inspect its grade and structure.";
                return $"Road {path.Road.id} | {path.Profile.Name} | {path.Length:N0} m | "+
                    $"{path.GradePercent:F1}% grade | Structure {path.Road.structure}";
            }
        }
    }

    void RoadDiagnostic(Snapshot s,Window view,string mode)
    {
        int count=s.shapes.Count;
        for(int i=0;i<count&&s.shapes.Count<count+18000;i++)
        {
            var segment=s.shapes[i];
            if(segment.type is not ("road" or "bridge" or "tunnel"))continue;
            if(mode=="structures"&&segment.type=="road")continue;
            int ink=mode=="structures"?(segment.type=="bridge"?0x65deff:0xff9266):
                (RoadType)segment.depth switch
                {
                    RoadType.Interstate or RoadType.DividedHighway or RoadType.RegionalHighway=>0xff8b73,
                    RoadType.PavedCounty=>0xffe292,RoadType.Arterial=>0xffb268,RoadType.Collector=>0xa1c7ff,
                    RoadType.RuralGravel or RoadType.NarrowLane=>0xddb090,_=>0xf1f5fc
                };
            var start=new MapPoint(segment.x,segment.y);
            var end=new MapPoint(segment.x2,segment.y2);
            DrawStreetBand(view,s.shapes,start,end,segment.width+Math.Max(5,s.span*.005),ink);
        }
    }
}
