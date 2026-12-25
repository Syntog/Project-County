using System;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // A hover never changes the session camera or rebuilds the terrain snapshot.
    Snapshot RoadGuide(Order o)
    {
        var s=new Snapshot{grid=3,span=1,extent=Map.ExtentMetres,heights=new float[9],
            water=new float[9],colors=new int[9],name=o.name};
        try
        {
            var plan=Session.PreviewRoad(Road(o,Point(o.x,o.y),Point(o.x2,o.y2)));
            s.ok=plan.CanBuild;
            var path=plan.Path;
            s.status=plan.Error??plan.Warning??"";
            if(path==null)return s;
            s.detail=$"{path.Length:N0} m   /   {path.Length/.3048:N0} ft   /   {path.GradePercent:F1}% grade";
            int stride=Math.Max(1,path.Stations.Length/320);
            for(int i=0;i<path.Stations.Length;i++)
            {
                if(i%stride!=0 && i!=path.Stations.Length-1)continue;
                var at=path.Stations[i];
                s.shapes.Add(new Shape{type="guide",x=at.Point.X,y=at.Point.Z,z=at.Height});
            }
        }
        catch(Exception e){s.ok=false;s.status=e.GetBaseException().Message;}
        return s;
    }
}
