using System;
using System.Collections.Generic;
using ProjectCounty.Foundation;
using UnityEditor;
using Debug=UnityEngine.Debug;
using Line=System.Collections.Generic.IReadOnlyList<ProjectCounty.Foundation.JurisdictionMap.Vertex>;

public static class BoundaryGeometryCheck
{
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Boundary geometry: "+message);
    }

    [MenuItem("Project County/Verify Boundary Geometry")]
    public static void Verify()
    {
        foreach(int version in new[]{9,10})
        {
            string code=$"PCW{version}-CO-731946-50-50-50-50-300-04-R";
            Require(WorldRecipe.TryParse(code,out var recipe)&&recipe.Code==code,"invalid code "+code);
            var world=GeneratedWorld.Generate(recipe);
            var lines=CheckSurvey(world);
            CheckCrossings(lines);
            ReportCaptures(world,lines);
            Debug.Log($"{code} passed boundary checks with {lines.Count} distinct county arcs.");
        }
    }

    static List<Line> CheckSurvey(GeneratedWorld world)
    {
        var map=world.Counties;
        var states=world.States;
        var owners=new Dictionary<int,int>();
        int counties=0,seats=0;
        foreach(var area in map.Areas)
        {
            if(area.IsCountySeat)seats++;
            if(area.IsCity)continue;
            counties++;
            var seat=map.SeatOf(area);
            var state=states.StateFor(area);
            Require(seat!=null&&state!=null&&map.CountyAt(seat.Label)==area&&map.CityAt(seat.Label)==seat&&
                states.StateAt(seat.Label)==state&&states.StateFor(seat)==state,"wrong seat or parent for "+area.Id);
            foreach(int edge in area.Ring)Require(owners.TryAdd(edge,state.Index),"reused directed edge "+edge);
        }
        Require(counties==300&&seats==300&&states.Areas.Count==4,"incorrect survey counts");
        var lines=new List<Line>();
        var borders=new HashSet<int>();
        foreach(var pair in owners)
        {
            int edge=pair.Key;
            if(owners.TryGetValue(-edge,out int other))
            {
                if(edge<0)continue;
                if(other!=pair.Value)borders.Add(edge-1);
            }
            var line=map.BorderPoints(Math.Abs(edge)-1);
            if(!owners.ContainsKey(-edge))
                foreach(var p in line)
                    Require(p.x==0||p.z==0||p.x==world.ExtentMetres||p.z==world.ExtentMetres,"one-sided interior edge "+edge);
            lines.Add(line);
        }
        Require(borders.Count>0&&borders.Count==states.BorderIds.Count&&borders.SetEquals(states.BorderIds),
            "state lines do not match shared county arcs");
        for(int z=7;z<WorldAtlas.Size;z+=37)
        for(int x=11;x<WorldAtlas.Size;x+=37)
        {
            var p=new MapPoint((x+.5)*world.CellSize,(z+.5)*world.CellSize);
            var owner=map.Find("county-"+world.CountyAt(x,z));
            var picked=map.CountyAt(p);
            // The scanline raster is half open. A click exactly on a shared edge picks the first owner.
            Require(owner!=null&&picked!=null&&(picked==owner||owner.Contains(p)&&!owner.Contains(p,false))&&
                states.StateAt(p)==states.StateFor(picked)&&world.StateAt(x,z)==states.StateFor(owner).Index,
                $"selection disagrees with survey at {x}, {z}");
        }
        return lines;
    }

    static void CheckCrossings(List<Line> lines)
    {
        // Sweep each physical segment once, including pairs within a single arc.
        var segments=new List<(MapPoint a,MapPoint b)>();
        foreach(var line in lines)
        for(int i=1;i<line.Count;i++)
        {
            var a=line[i-1].Point;
            var b=line[i].Point;
            Require(a.X!=b.X||a.Z!=b.Z,"zero-length segment");
            segments.Add(a.X<=b.X?(a,b):(b,a));
        }
        static double Cross(MapPoint a,MapPoint b,MapPoint p)=>(b.X-a.X)*(p.Z-a.Z)-(b.Z-a.Z)*(p.X-a.X);
        segments.Sort((u,v)=>u.a.X.CompareTo(v.a.X));
        for(int i=0;i<segments.Count;i++)
        {
            var (a,b)=segments[i];
            for(int j=i+1;j<segments.Count&&segments[j].a.X<=b.X;j++)
            {
                var (c,d)=segments[j];
                if(Math.Max(a.Z,b.Z)<Math.Min(c.Z,d.Z)||Math.Max(c.Z,d.Z)<Math.Min(a.Z,b.Z))continue;
                if(Cross(a,b,c)*Cross(a,b,d)<0&&Cross(c,d,a)*Cross(c,d,b)<0)
                    throw new InvalidOperationException($"County arcs cross near {a.X:F1}, {a.Z:F1} m.");
            }
        }
    }

    static void ReportCaptures(GeneratedWorld world,List<Line> lines)
    {
        // Circles in atlas cells, in the chronological order of the six debug captures.
        var windows=new[]{(1402,324,6),(1314,434,5),(1335,494,10),(1388,600,15),(1397,853,8),(1515,1242,13)};
        double cell=world.CellSize;
        int capture=0;
        foreach(var (x,z,r) in windows)
        {
            bool Inside(double u,double v)=>(u-x*cell)*(u-x*cell)+(v-z*cell)*(v-z*cell)<=r*r*cell*cell;
            double length=0,wet=0,turn=0,junction=180;
            var arms=new Dictionary<MapPoint,List<double>>();
            foreach(var line in lines)
            {
                double previous=0;
                for(int i=1;i<line.Count;i++)
                {
                    var a=line[i-1];var b=line[i];
                    double dx=b.x-a.x,dz=b.z-a.z;
                    double heading=Math.Atan2(dz,dx);
                    if(i>1&&Inside(a.x,a.z))turn=Math.Max(turn,Angle(heading-previous));
                    previous=heading;
                    if(i==1)Arm(a.Point,heading);
                    if(i==line.Count-1)Arm(b.Point,heading+Math.PI);
                    double distance=Math.Sqrt(dx*dx+dz*dz)/cell;
                    int n=(int)Math.Ceiling(distance*5);
                    for(int k=0;k<n;k++)
                    {
                        double t=(k+.5)/n,u=a.x+t*dx,v=a.z+t*dz;
                        if(!Inside(u,v))continue;
                        length+=distance/n;
                        if(world.Shores.Signed(u,v)>=0)wet+=distance/n;
                    }
                }
            }
            void Arm(MapPoint p,double heading)
            {
                if(!Inside(p.X,p.Z))return;
                if(!arms.TryGetValue(p,out var angles))arms[p]=angles=new List<double>();
                foreach(double a in angles)junction=Math.Min(junction,Angle(heading-a));
                angles.Add(heading);
            }
            static double Angle(double radians)=>Math.Abs(Math.IEEERemainder(radians,2*Math.PI))*180/Math.PI;
            string gap=arms.Count==0?"none":$"{junction:F1} deg";
            Debug.Log($"PCW{world.Recipe.version} capture {++capture}: {length:F1} cells, wet {wet:F1}, "+
                $"max turn {turn:F1} deg, {arms.Count} junctions, min angle {gap}.");
            if(world.Recipe.version<10)continue;
            Require(length>5&&turn<45,"missing border or sharp reversal in capture "+capture);
            if(capture is 3 or 4)
            {
                Require(arms.Count==capture-2&&junction>40,"duplicated river approach in capture "+capture);
                foreach(var arm in arms.Values)Require(arm.Count==3,"broken T-junction in capture "+capture);
            }
            else Require(wet>=.99*length,"border cuts across dry ground in capture "+capture);
        }
    }
}
