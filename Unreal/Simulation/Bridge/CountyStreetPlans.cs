using System;
using System.Collections.Generic;
using System.Linq;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    // This layer reports the planners' current choices. It never queues or
    // constructs a road. Use the same samples for picking and drawing curves.
    IEnumerable<(PlannedStreet line,string place)> StreetPlans()
    {
        foreach(var town in Map.Towns.Towns.Values)
        {
            if(town.Development is not {} city)continue;
            foreach(var d in city.districts)
                foreach(var line in d.streets)
                    if(line.builtId==0)yield return(line,$"{town.Name} / N{d.id} / {d.status}");
            if(city.roadsFirst)continue;
            foreach(var line in town.PlannedStreets)yield return(line,town.Name);
            foreach(var s in city.subdivisions)
            {
                if(s.stage==SubdivisionStage.Deferred||s.Built)continue;
                foreach(var line in s.streets)
                    if(line.builtId==0)yield return(line,$"{town.Name} / Project {s.id}");
            }
        }
    }

    IEnumerable<CityCorridor> StreetCorridors(TownSimulation.Town town)
    {
        var city=town.Development;
        if(!city.roadsFirst)
        {
            foreach(var corridor in city.corridors)yield return corridor;
            yield break;
        }
        foreach(var district in city.districts)
        foreach(var line in district.streets)
        {
            if(line.builtId!=0||line.type is not (RoadType.Arterial or RoadType.Collector))continue;
            yield return new CityCorridor{line=line,district=district.id,purpose=line.reason,
                stage=line.width>0?CorridorStage.Reserved:CorridorStage.Planned};
        }
        foreach(int id in town.Roads)
        {
            if(!Map.Roads.Roads.TryGetValue(id,out var path)||
                !path.CollectorRoute&&path.Road.type is not (RoadType.Collector or RoadType.Arterial))continue;
            var line=PlannedStreet.From(path,"Open to traffic",0);
            line.builtId=id;
            if(path.CollectorRoute&&line.type==RoadType.LocalStreet)line.type=RoadType.Collector;
            yield return new CityCorridor{line=line,purpose=$"Road {id}",stage=CorridorStage.Established};
        }
    }

    static IEnumerable<(MapPoint a,MapPoint b)> StreetLegs(PlannedStreet line)
    {
        if(!line.curved){yield return(line.Start,line.End);yield break;}
        var road=new RoadRecord{x0=line.x0,z0=line.z0,x1=line.x1,z1=line.z1,
            curved=true,bendX=line.bendX,bendZ=line.bendZ};
        var a=line.Start;
        for(int i=1;i<=16;i++)
        {
            var b=RoadNetwork.Center(road,i/16d);
            yield return(a,b);
            a=b;
        }
    }

    void ShowStreetPlans(Window view,List<Shape> shapes)
    {
        if(view.East-view.West>25000)return;
        int limit=shapes.Count+18000;
        foreach(var (line,_) in StreetPlans())
        {
            int color=line.next?0x66e5ac:line.type switch
            {
                RoadType.Arterial=>0xf5735d,
                RoadType.Collector=>0xe9a94e,
                _=>0xd6d6ab
            };
            foreach(var (a,b) in StreetLegs(line))
            {
                if(shapes.Count>=limit)return;
                DrawStreetBand(view,shapes,a,b,line.next?6:4,color,line.width);
            }
        }
    }

    void DrawStreetBand(Window view,List<Shape> shapes,MapPoint a,MapPoint b,double width,int color,
        double reservedWidth=0,int reservedColor=0x336e93)
    {
        if(!view.Crosses(a,b))return;
        double dx=b.X-a.X,dz=b.Z-a.Z,length=Math.Sqrt(dx*dx+dz*dz);
        if(length<.01)return;
        double nx=-dz/length,nz=dx/length;
        MapPoint Offset(MapPoint p,double metres)=>Bound(new(p.X+nx*metres,p.Z+nz*metres));
        void Triangle(MapPoint p,MapPoint q,MapPoint r,int ink)
        {
            shapes.Add(new Shape{type="field",x=p.X,y=p.Z,z=Map.Height(p),x2=q.X,y2=q.Z,z2=Map.Height(q),
                width=r.X,depth=r.Z,height=Map.Height(r),color=ink});
        }
        void Strip(double left,double right,int ink)
        {
            var p=Offset(a,left);var q=Offset(b,left);
            var r=Offset(b,right);var s=Offset(a,right);
            Triangle(p,q,r,ink);
            Triangle(p,r,s,ink);
        }
        Strip(-width*.5,width*.5,color);
        // Non-overlapping shoulders avoid two surfaces fighting at equal depth.
        if(reservedWidth<=width)return;
        Strip(-reservedWidth*.5,-width*.5,reservedColor);
        Strip(width*.5,reservedWidth*.5,reservedColor);
    }

    void InspectStreetPlan(MapPoint point,Snapshot result)
    {
        double radius=Math.Clamp(game.Span*.017,10,70),best=radius*radius;
        PlannedStreet found=null;
        string area="";
        double Distance(MapPoint p)=>Math.Pow(point.X-p.X,2)+Math.Pow(point.Z-p.Z,2);
        foreach(var (line,place) in StreetPlans())
        foreach(var (a,b) in StreetLegs(line))
        {
            double dx=b.X-a.X,dz=b.Z-a.Z;
            double t=Math.Clamp(((point.X-a.X)*dx+(point.Z-a.Z)*dz)/Math.Max(.01,dx*dx+dz*dz),0,1);
            double distance=Distance(new MapPoint(a.X+dx*t,a.Z+dz*t));
            if(distance>best||distance==best&&found?.next==true)continue;
            best=distance;found=line;area=place;
        }
        if(found!=null)
        {
            string reservation=found.width>0?$"{found.width:F1} m reserved":"Suggestion only";
            string priority=found.next?"Next candidate":"Planned";
            lastDetail=$"{area}\n{priority} / {found.type}\n{reservation}\n{found.reason}";
            result.status="Street plan";
            return;
        }
        var existing=Map.Roads.PathsNear(point,radius).OrderBy(p=>Distance(p.Nearest(point).Point)).FirstOrDefault();
        lastDetail=existing!=null&&Distance(existing.Nearest(point).Point)<=best
            ?$"Road #{existing.Road.id} / {existing.Profile.Name}\nExisting road. No proposal nearby."
            :"No street plan here. Look near a growing town.";
        result.status="Street survey";
    }
}
